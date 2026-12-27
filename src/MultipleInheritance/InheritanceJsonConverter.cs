using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace MultipleInheritance;

/// <summary>
/// Has System.Text.Json treat a multiple-inheritance type as an object with the properties of all its bases. The
/// generator puts it on every such type: they are C# unions, and System.Text.Json refuses unions that it cannot create
/// from one of their case types.
/// </summary>
/// <remarks>
/// A <c>[JsonConverter]</c> on the type, or a converter in <see cref="JsonSerializerOptions.Converters"/>, replaces it.
/// It reads the members through reflection, so it does not work in applications published with trimming or native AOT.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class InheritanceJsonConverter : JsonConverterFactory
{
    /// <inheritdoc/>
    public override bool CanConvert(Type typeToConvert) => true;

    /// <inheritdoc/>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Throws where reflection-based serialization is off.")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Throws where reflection-based serialization is off.")]
    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "Throws where reflection-based serialization is off.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Throws where reflection-based serialization is off.")]
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        if (!JsonSerializer.IsReflectionEnabledByDefault)
        {
            throw new NotSupportedException(
                $"Serializing the multiple-inheritance type '{typeToConvert}' needs reflection, which this application turns off (trimming or native AOT). Give the type its own JsonConverter.");
        }

        Type converter = typeof(Converter<>).MakeGenericType(typeToConvert);
        return (JsonConverter?)converter.GetMethod(nameof(Converter<>.CreateObjectConverter), BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [options])
            ?? (JsonConverter)Activator.CreateInstance(converter, options)!;
    }

    /// <summary>
    /// Creates the converter that System.Text.Json uses for other classes. This one does the same through the public API,
    /// for a .NET version that doesn't have that converter, but it cannot write or read the discriminator of a
    /// <c>[JsonDerivedType]</c>, or references (<see cref="ReferenceHandler.Preserve"/>).
    /// </summary>
    [RequiresUnreferencedCode("Reads the members through reflection.")]
    [RequiresDynamicCode("Reads the members through reflection.")]
    private sealed class Converter<T>(JsonSerializerOptions options) : JsonConverter<T>
        where T : notnull
    {
        private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // Created on first use: the options are still being set up when the converter is.
        private readonly Lazy<JsonTypeInfo<T>> _info = new(() => CreateInfo(options));

        /// <summary>System.Text.Json's own converter for objects, or null if this version of .NET doesn't have it.</summary>
        public static JsonConverter? CreateObjectConverter(JsonSerializerOptions options)
        {
            // System.Text.Json would also count the generated constructors, so the converter is told which one to use.
            PropertyInfo? used = typeof(JsonConverter).GetProperty("ConstructorInfo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            string name = Constructor() is { } constructor && !typeof(T).IsAbstract && constructor.GetParameters().Length > 0
                ? "LargeObjectWithParameterizedConstructorConverterWithReflection`1"
                : "ObjectDefaultConverter`1";
            if (used?.SetMethod is null || typeof(JsonConverter).Assembly.GetType("System.Text.Json.Serialization.Converters." + name) is not { } type)
            {
                return null;
            }

            var converter = (JsonConverter)Activator.CreateInstance(type.MakeGenericType(typeof(T)))!;
            used.SetValue(converter, Constructor());
            return converter;
        }

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions _) =>
            JsonSerializer.Deserialize(ref reader, _info.Value);

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions _) =>
            JsonSerializer.Serialize(writer, value, _info.Value);

        private static JsonTypeInfo<T> CreateInfo(JsonSerializerOptions options)
        {
            ConstructorInfo? constructor = Constructor();
            ParameterInfo[] parameters = constructor?.GetParameters() ?? [];
            bool setsRequired = constructor?.IsDefined(typeof(SetsRequiredMembersAttribute)) == true;
            var values = new JsonObjectInfoValues<T>
            {
                PropertyMetadataInitializer = _ => Properties(options, setsRequired),
                NumberHandling = typeof(T).GetCustomAttribute<JsonNumberHandlingAttribute>()?.Handling ?? default,
                ObjectCreator = parameters.Length > 0 || typeof(T).IsAbstract || (constructor is null && !typeof(T).IsValueType)
                    ? null
                    : () => constructor is null ? default! : (T)constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, null, null),
                ObjectWithParameterizedConstructorCreator = parameters.Length == 0
                    ? null
                    : args => (T)constructor!.Invoke(BindingFlags.DoNotWrapExceptions, null, args[..parameters.Length], null), // a pooled array
                ConstructorParameterMetadataInitializer = parameters.Length == 0 ? null : () => parameters.Select(p => new JsonParameterInfoValues
                {
                    Name = p.Name!,
                    ParameterType = p.ParameterType,
                    Position = p.Position,
                    HasDefaultValue = p.HasDefaultValue,
                    DefaultValue = p.HasDefaultValue ? p.DefaultValue : null,
                    IsNullable = true,
                }).ToArray(),
            };

            return JsonMetadataServices.CreateObjectInfo(options, values);
        }

        /// <summary>
        /// The one System.Text.Json uses: marked, else without parameters, else the only public one. The generated
        /// constructors, which take the bases, don't count.
        /// </summary>
        private static ConstructorInfo? Constructor()
        {
            ConstructorInfo[] all = typeof(T).GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            ConstructorInfo[] open = all.Where(c => c.IsPublic && !TakesBases(c, all)).ToArray();
            return all.FirstOrDefault(c => c.IsDefined(typeof(JsonConstructorAttribute)))
                ?? open.FirstOrDefault(c => c.GetParameters().Length == 0)
                ?? (open.Length == 1 && !typeof(T).IsValueType ? open[0] : null);
        }

        /// <summary>Whether it takes only bases, or bases before the parameters of another constructor (the primary one).</summary>
        private static bool TakesBases(ConstructorInfo constructor, ConstructorInfo[] all)
        {
            var bases = typeof(T).GetCustomAttributes(inherit: false).Select(a => a.GetType())
                .Where(a => a.IsGenericType && a.GetGenericTypeDefinition() == typeof(InheritsAttribute<>))
                .Select(a => a.GenericTypeArguments[0])
                .ToHashSet();
            Type[] parameters = Types(constructor);
            Type[] rest = parameters.SkipWhile(bases.Contains).ToArray();
            return rest.Length < parameters.Length && (rest.Length == 0 || all.Any(c => Types(c).SequenceEqual(rest)));

            static Type[] Types(ConstructorInfo c) => c.GetParameters().Select(p => p.ParameterType).ToArray();
        }

        private static JsonPropertyInfo[] Properties(JsonSerializerOptions options, bool setsRequired)
        {
            var properties = new List<JsonPropertyInfo>();
            var names = new HashSet<string>();
            for (Type? type = typeof(T); type is not null && type != typeof(object) && type != typeof(ValueType); type = type.BaseType)
            {
                IEnumerable<MemberInfo> members = type.GetProperties(Declared).Where(p => p.GetIndexParameters().Length == 0)
                    .Concat<MemberInfo>(type.GetFields(Declared).Where(f => !f.IsDefined(typeof(CompilerGeneratedAttribute))));
                foreach (MemberInfo member in members.Where(m => IsIncluded(m, options)))
                {
                    // A member of a more derived type with the same name hides it, even if that one is ignored.
                    if (names.Add(member.Name) && member.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always)
                    {
                        Type valueType = member is PropertyInfo p ? p.PropertyType : ((FieldInfo)member).FieldType;
                        JsonPropertyInfo property = (JsonPropertyInfo)typeof(Converter<T>)
                            .GetMethod(nameof(Property), BindingFlags.NonPublic | BindingFlags.Static)!
                            .MakeGenericMethod(valueType)
                            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, [member, options], null)!;
                        property.IsRequired = member.IsDefined(typeof(JsonRequiredAttribute))
                            || (!setsRequired && member.IsDefined(typeof(RequiredMemberAttribute)));
                        property.Order = member.GetCustomAttribute<JsonPropertyOrderAttribute>()?.Order ?? 0;
                        if (member.GetCustomAttribute<JsonObjectCreationHandlingAttribute>() is { } creation)
                        {
                            property.ObjectCreationHandling = creation.Handling;
                        }

                        properties.Add(property);
                    }
                }
            }

            return properties.ToArray();
        }

        private static bool IsIncluded(MemberInfo member, JsonSerializerOptions options)
        {
            bool marked = member.IsDefined(typeof(JsonIncludeAttribute));
            return member switch
            {
                PropertyInfo p => !p.PropertyType.IsByRef && !p.PropertyType.IsByRefLike && !p.PropertyType.IsPointer
                    && !p.Name.Contains('.') // an explicit interface implementation
                    && (marked || p.GetMethod?.IsPublic == true || p.SetMethod?.IsPublic == true),
                FieldInfo f => marked || (f.IsPublic && options.IncludeFields),
                _ => false,
            };
        }

        private static JsonPropertyInfo Property<TValue>(MemberInfo member, JsonSerializerOptions options)
        {
            bool marked = member.IsDefined(typeof(JsonIncludeAttribute));
            Func<object, TValue?>? getter;
            Action<object, TValue?>? setter;
            bool isPublic, isVirtual = false;
            if (member is PropertyInfo property)
            {
                MethodInfo? get = property.GetMethod is { } g && (g.IsPublic || marked) ? g : null;
                MethodInfo? set = property.SetMethod is { } s && (s.IsPublic || marked) ? s : null;
                getter = get is null ? null : o => (TValue?)property.GetValue(o, BindingFlags.DoNotWrapExceptions, null, null, null);
                setter = set is null ? null : (o, v) => property.SetValue(o, v, BindingFlags.DoNotWrapExceptions, null, null, null);
                isPublic = get?.IsPublic == true || set?.IsPublic == true;
                isVirtual = (get ?? set)?.IsVirtual == true;
            }
            else
            {
                var field = (FieldInfo)member;
                getter = o => (TValue?)field.GetValue(o);
                setter = field.IsInitOnly ? null : (o, v) => field.SetValue(o, v);
                isPublic = field.IsPublic;
            }

            JsonPropertyInfo info = JsonMetadataServices.CreatePropertyInfo(options, new JsonPropertyInfoValues<TValue>
            {
                IsProperty = member is PropertyInfo,
                IsPublic = isPublic,
                IsVirtual = isVirtual,
                DeclaringType = member.DeclaringType!,
                PropertyName = member.Name,
                JsonPropertyName = member.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name,
                Getter = getter,
                Setter = setter,
                HasJsonInclude = marked,
                IsExtensionData = member.IsDefined(typeof(JsonExtensionDataAttribute)),
                IgnoreCondition = member.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition,
                NumberHandling = member.GetCustomAttribute<JsonNumberHandlingAttribute>()?.Handling,
                AttributeProviderFactory = () => member,
            });
            if (member.GetCustomAttribute<JsonConverterAttribute>() is { } attribute)
            {
                info.CustomConverter = attribute.ConverterType is { } type
                    ? (JsonConverter)Activator.CreateInstance(type)!
                    : attribute.CreateConverter(typeof(TValue));
            }

            return info;
        }
    }
}
