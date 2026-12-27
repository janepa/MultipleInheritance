using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Collections.Generic;
using MultipleInheritance.Shared;

namespace MultipleInheritance.Weaver;

/// <summary>
/// Gives a type the attributes that .NET would find on it if its embedded bases were real base classes. A library that
/// looks for them, such as ASP.NET Core for <c>[Authorize]</c>, asks .NET, which knows nothing about embedded bases:
/// <list type="bullet">
/// <item>those of the base itself;</item>
/// <item>those of a method or property that the type overrides;</item>
/// <item>those of a generated member that C# can't repeat, because they mention an internal type of another project.</item>
/// </list>
/// </summary>
internal sealed class InheritedAttributes(ModuleDefinition module)
{
    private const string InheritsAttribute = "MultipleInheritance.InheritsAttribute`1";
    private const string RepeatAttribute = "MultipleInheritance.RepeatAttributesAttribute";

    private readonly HashSet<TypeDefinition> _done = [];
    private readonly List<WeavingProblem> _problems = [];

    public IReadOnlyList<WeavingProblem> Problems => _problems;

    public void AddTo(TypeDefinition type)
    {
        if (!_done.Add(type))
        {
            return;
        }

        // The bases first: their members may get attributes too.
        List<TypeDefinition> bases = EmbeddedBases(type).ToList();
        foreach (TypeDefinition @base in bases.Concat(type.SelfAndBaseTypes.Skip(1)).Where(b => b.Module == module))
        {
            AddTo(@base);
        }

        foreach (IMemberDefinition member in type.Methods.Concat<IMemberDefinition>(type.Properties).ToList())
        {
            if (RepeatedFrom(member) is { } source)
            {
                Repeat(source, member);
            }
        }

        if (bases.Count == 0)
        {
            return;
        }

        AddThoseOfBases(type, bases);
        foreach (TypeDefinition subclass in type.NestedTypes.Where(t => t.Name.StartsWith("__OverridesOf", StringComparison.Ordinal)))
        {
            AddThoseOfOverridden(type, subclass);
        }
    }

    private void AddThoseOfBases(TypeDefinition type, List<TypeDefinition> bases)
    {
        var own = new HashSet<string>(type.CustomAttributes.Select(Kind));
        List<TypeDefinition> real = type.IsValueType ? [] : type.BaseType?.TryResolve() is { } baseType ? Ancestors(baseType).ToList() : [];
        List<(CustomAttribute Attribute, TypeDefinition From)> found = real.SelectMany(t => t.CustomAttributes.Where(a => Usage(a).IsInherited).Select(a => (a, t))).ToList();
        foreach (TypeDefinition @base in bases.Where(b => !b.IsValueType))
        {
            var ofThisBase = new HashSet<string>();
            foreach (TypeDefinition ancestor in Ancestors(@base).Where(t => !real.Contains(t)))
            {
                // Not until the end: one class can have two routes.
                var ofThisClass = new HashSet<string>();
                foreach (CustomAttribute attribute in ancestor.CustomAttributes)
                {
                    string name = attribute.AttributeType.GetElementType().FullName;
                    if (!AttributeRules.IsForDerivedTypes(Namespace(attribute), name) || IsPermission(attribute) || !Usage(attribute).IsInherited)
                    {
                        continue;
                    }

                    // The type's own one replaces it, as does one of a class that is closer to the base.
                    string kind = Kind(attribute);
                    bool isExclusive = IsExclusive(attribute);
                    if (isExclusive && (own.Contains(kind) || ofThisBase.Contains(kind)))
                    {
                        continue;
                    }

                    if (type.CustomAttributes.Concat(found.Select(f => f.Attribute)).Any(a => Text(a) == Text(attribute)))
                    {
                        ofThisClass.Add(kind);
                        continue;
                    }

                    if (isExclusive && found.FirstOrDefault(f => f.From != @base && Kind(f.Attribute) == kind) is { From: { } other })
                    {
                        Report(type, attribute, $"its base '{@base.Name}'", $"its base '{other.Name}' has another one, and a type can only have one", type.Name);
                        continue;
                    }

                    if (Copy(attribute, type, $"its base '{@base.Name}'", type.Name))
                    {
                        found.Add((attribute, @base));
                        ofThisClass.Add(kind);
                    }
                }

                ofThisBase.UnionWith(ofThisClass);
            }
        }
    }

    /// <summary>The generated subclass overrides the same members of the base that the type does.</summary>
    private void AddThoseOfOverridden(TypeDefinition type, TypeDefinition subclass)
    {
        if (subclass.BaseType?.TryResolve() is not { } @base)
        {
            return;
        }

        foreach (MethodDefinition method in subclass.Methods.Where(m => m is { IsVirtual: true, IsNewSlot: false, IsSpecialName: false }))
        {
            if (Find(type, method) is { } own)
            {
                AddThoseOfOverridden(own, @base.SelfAndBaseTypes.Select(t => Find(t, method)).OfType<MethodDefinition>().Where(m => m.IsVirtual), ns => AttributeRules.IsForLibraries(ns));
            }
        }

        foreach (PropertyDefinition property in subclass.Properties.Where(p => (p.GetMethod ?? p.SetMethod) is { IsVirtual: true, IsNewSlot: false }))
        {
            if (Find(type, property) is { } own)
            {
                AddThoseOfOverridden(own, @base.SelfAndBaseTypes.Select(t => Find(t, property)).OfType<PropertyDefinition>().Where(p => (p.GetMethod ?? p.SetMethod).IsVirtual), AttributeRules.IsForOverridingProperties);
            }
        }
    }

    private void AddThoseOfOverridden(IMemberDefinition own, IEnumerable<IMemberDefinition> overridden, Func<string, bool> isWanted)
    {
        foreach (IMemberDefinition member in overridden.ToList())
        {
            // Read first: one method can have two routes.
            var kinds = new HashSet<string>(own.CustomAttributes.Select(Kind));
            foreach (CustomAttribute attribute in AttributesOf(member).Where(a => isWanted(Namespace(a)) && Usage(a).IsInherited).ToList())
            {
                if (!IsExclusive(attribute) || !kinds.Contains(Kind(attribute)))
                {
                    AddIfMissing(attribute, own, member);
                }
            }
        }
    }

    /// <summary>What C# couldn't write on a generated member, and on its parameters.</summary>
    private void Repeat(IMemberDefinition source, IMemberDefinition member)
    {
        member.CustomAttributes.Remove(member.CustomAttributes.First(a => a.AttributeType.FullName == RepeatAttribute));
        AttributeTargets target = member is MethodDefinition ? AttributeTargets.Method : AttributeTargets.Property;
        foreach (CustomAttribute attribute in AttributesOf(source).Where(a => AttributeRules.IsForLibraries(Namespace(a)) && Usage(a).Targets.HasFlag(target)).ToList())
        {
            AddIfMissing(attribute, member, source);
        }

        if (source is MethodDefinition from && member is MethodDefinition to)
        {
            foreach ((ParameterDefinition parameter, ParameterDefinition own) in from.Parameters.Zip(to.Parameters))
            {
                foreach (CustomAttribute attribute in parameter.CustomAttributes.Where(a => AttributeRules.IsForLibraries(Namespace(a)) && own.CustomAttributes.All(o => Text(o) != Text(a))))
                {
                    Copy(attribute, own, $"'{source.DeclaringType.Name}.{source.Name}'", $"{member.DeclaringType.Name}.{member.Name}");
                }
            }
        }
    }

    private void AddIfMissing(CustomAttribute attribute, IMemberDefinition own, IMemberDefinition source)
    {
        if (own.CustomAttributes.All(o => Text(o) != Text(attribute)))
        {
            Copy(attribute, own, $"'{source.DeclaringType.Name}.{source.Name}'", $"{own.DeclaringType.Name}.{own.Name}");
        }
    }

    /// <summary>Those of the member, with those that a generated one in a reference assembly couldn't repeat.</summary>
    private static IEnumerable<CustomAttribute> AttributesOf(IMemberDefinition member) =>
        RepeatedFrom(member) is { } source ? member.CustomAttributes.Concat(AttributesOf(source)) : member.CustomAttributes;

    /// <summary>The member of the base that the generator named in <c>[RepeatAttributes(typeof(Boat))]</c>.</summary>
    private static IMemberDefinition? RepeatedFrom(IMemberDefinition member)
    {
        if (member.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == RepeatAttribute) is not { ConstructorArguments: [{ Value: TypeReference declaring }] }
            || declaring.TryResolve() is not { } type)
        {
            return null;
        }

        return member switch
        {
            MethodDefinition method => Find(type, method),
            PropertyDefinition property => Find(type, property) ?? (IMemberDefinition?)type.Fields.FirstOrDefault(f => f.Name == property.Name),
            _ => null,
        };
    }

    /// <summary>The bases that the type embeds. Those that mention a type parameter are in a generated interface.</summary>
    private static IEnumerable<TypeDefinition> EmbeddedBases(TypeDefinition type) =>
        type.CustomAttributes.Where(a => a.AttributeType.GetElementType().FullName == InheritsAttribute)
            .Select(a => ((GenericInstanceType)a.AttributeType).GenericArguments[0])
            .Concat(type.NestedTypes.Where(t => t.Name == DeclaredBases.GenericBasesName).SelectMany(t => t.Methods).SelectMany(m => m.Parameters).Select(p => p.ParameterType))
            .Select(t => t.TryResolve()).OfType<TypeDefinition>();

    /// <summary>The class, what it embeds, and its base classes, closest first. A reference assembly isn't woven, so the bases are asked too.</summary>
    private static IEnumerable<TypeDefinition> Ancestors(TypeDefinition type) =>
        type.SelfAndBaseTypes.SelectMany(t => EmbeddedBases(t).Where(b => !b.IsValueType).SelectMany(Ancestors).Prepend(t)).Distinct();

    /// <summary>The type's method with the signature of the other one.</summary>
    private static MethodDefinition? Find(TypeDefinition type, MethodDefinition other) =>
        Find(type.Methods.Where(m => m.Name == other.Name && m.GenericParameters.Count == other.GenericParameters.Count), m => m.Parameters, other.Parameters);

    private static PropertyDefinition? Find(TypeDefinition type, PropertyDefinition other) =>
        Find(type.Properties.Where(p => p.Name == other.Name), p => p.Parameters, other.Parameters);

    /// <summary>
    /// A type parameter of a base stands for any type: the other member has its type argument there. But of
    /// <c>M(T)</c> and <c>M(string)</c>, the second one is meant if the other member has a string.
    /// </summary>
    private static T? Find<T>(IEnumerable<T> members, Func<T, Collection<ParameterDefinition>> parametersOf, Collection<ParameterDefinition> others) where T : class
    {
        List<T> candidates = members.Where(m => parametersOf(m).Count == others.Count).ToList();
        return candidates.FirstOrDefault(m => Pairs(m).All(IsSame))
            ?? candidates.FirstOrDefault(m => Pairs(m).All(p => IsSame(p) || p.First.ContainsGenericParameter || p.Second.ContainsGenericParameter));

        IEnumerable<(TypeReference First, TypeReference Second)> Pairs(T member) => parametersOf(member).Select(p => p.ParameterType).Zip(others.Select(p => p.ParameterType));

        static bool IsSame((TypeReference First, TypeReference Second) pair) => pair.First.FullName == pair.Second.FullName;
    }

    /// <summary>Adds the attribute, or reports why .NET wouldn't find it.</summary>
    private bool Copy(CustomAttribute attribute, ICustomAttributeProvider target, string source, string name)
    {
        if (attribute.AttributeType.TryResolve() is not { } type)
        {
            Report(target, attribute, source, "its type wasn't found", name);
            return false;
        }

        if (!IsVisible(type))
        {
            // Other projects can only look for it by a public base class or interface. .NET's own only help its designers.
            if (!type.Namespace.StartsWith("System", StringComparison.Ordinal) && (type.SelfAndBaseTypes.Skip(1).TakeWhile(t => t.FullName != "System.Attribute").Any(t => t.IsVisibleOutside)
                || type.Interfaces.Any(i => i.InterfaceType.TryResolve()?.IsVisibleOutside == true)))
            {
                Report(target, attribute, source, $"it's internal to '{type.Module.Assembly.Name.Name}', so .NET would ignore it here", name);
            }

            return false;
        }

        // Empty if it mentions an enum of an assembly that isn't there.
        if (attribute.ConstructorArguments.Count != attribute.Constructor.Parameters.Count)
        {
            Report(target, attribute, source, "an assembly that it mentions wasn't found", name);
            return false;
        }

        try
        {
            var copy = new CustomAttribute(module.ImportReference(attribute.Constructor));
            foreach (CustomAttributeArgument argument in attribute.ConstructorArguments)
            {
                copy.ConstructorArguments.Add(Import(argument));
            }

            foreach (CustomAttributeNamedArgument field in attribute.Fields)
            {
                copy.Fields.Add(new CustomAttributeNamedArgument(field.Name, Import(field.Argument)));
            }

            foreach (CustomAttributeNamedArgument property in attribute.Properties)
            {
                copy.Properties.Add(new CustomAttributeNamedArgument(property.Name, Import(property.Argument)));
            }

            target.CustomAttributes.Add(copy);
            return true;
        }
        catch (Exception exception) when (exception is AssemblyResolutionException or ResolutionException)
        {
            Report(target, attribute, source, exception.Message, name);
            return false;
        }
    }

    private CustomAttributeArgument Import(CustomAttributeArgument argument)
    {
        // The writer needs the definition of an enum.
        if (argument.Type is { IsValueType: true, IsPrimitive: false } && argument.Type.Resolve() is null)
        {
            throw new ResolutionException(argument.Type);
        }

        return new CustomAttributeArgument(module.ImportReference(argument.Type), argument.Value switch
        {
            TypeReference type => module.ImportReference(type),
            CustomAttributeArgument boxed => Import(boxed),
            CustomAttributeArgument[] items => items.Select(Import).ToArray(),
            object value => value,
            null => null,
        });
    }

    private bool IsVisible(TypeDefinition type) =>
        type.Module == module || type.IsVisibleOutside
        || (type.SelfAndOuterTypes.All(t => t.IsPublic || t.IsNotPublic || t.IsNestedPublic || t.IsNestedAssembly || t.IsNestedFamilyOrAssembly)
            && type.Module.Assembly.CustomAttributes.Any(a => a is { AttributeType.Name: "InternalsVisibleToAttribute", ConstructorArguments: [{ Value: string friend }] }
                && friend.Split(',')[0].Trim().Equals(module.Assembly.Name.Name, StringComparison.OrdinalIgnoreCase)));

    private static string Namespace(CustomAttribute attribute)
    {
        TypeReference type = attribute.AttributeType.GetElementType();
        while (type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type.Namespace;
    }

    /// <summary>What <c>[AttributeUsage]</c> says, which attributes inherit from their base classes.</summary>
    private static (bool IsInherited, bool AllowsMultiple, AttributeTargets Targets) Usage(CustomAttribute attribute)
    {
        CustomAttribute? usage = attribute.AttributeType.TryResolve()?.SelfAndBaseTypes
            .Select(t => t.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == "System.AttributeUsageAttribute")).FirstOrDefault(a => a is not null);
        return (Setting("Inherited") ?? true, Setting("AllowMultiple") ?? false, usage?.ConstructorArguments is [{ Value: int targets }] ? (AttributeTargets)targets : AttributeTargets.All);

        bool? Setting(string name) => usage?.Properties.Where(p => p.Name == name).Select(p => (bool?)p.Argument.Value).FirstOrDefault();
    }

    /// <summary>Whether the closest one replaces the others.</summary>
    private static bool IsExclusive(CustomAttribute attribute) => !Usage(attribute).AllowsMultiple || IsRoute(attribute);

    private static bool IsPermission(CustomAttribute attribute) =>
        attribute.AttributeType.TryResolve() is { } type
        && AttributeRules.IsPermission(type.SelfAndBaseTypes.SelectMany(t => t.Interfaces.Select(i => i.InterfaceType.FullName).Prepend(t.FullName)));

    private static bool IsRoute(CustomAttribute attribute) => attribute.AttributeType.TryResolve()?.Implements(AttributeRules.RouteInterface) == true;

    /// <summary>Attributes of the same kind replace each other.</summary>
    private static string Kind(CustomAttribute attribute) => IsRoute(attribute) ? AttributeRules.RouteInterface : attribute.AttributeType.FullName;

    private static string Text(CustomAttribute attribute)
    {
        return attribute.AttributeType.FullName
            + "(" + string.Join(", ", attribute.ConstructorArguments.Select(Value)
                .Concat(attribute.Fields.Concat(attribute.Properties).OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => $"{p.Name} = {Value(p.Argument)}"))) + ")";

        static string Value(CustomAttributeArgument argument) => argument.Value switch
        {
            TypeReference type => type.FullName,
            CustomAttributeArgument boxed => Value(boxed),
            CustomAttributeArgument[] items => $"[{string.Join(", ", items.Select(Value))}]",
            string text => $"\"{text}\"",
            object value => $"{value}",
            null => "null",
        };
    }

    private void Report(ICustomAttributeProvider target, CustomAttribute attribute, string source, string reason, string name)
    {
        MethodDefinition? place = target switch
        {
            MethodDefinition method => method,
            PropertyDefinition property => property.GetMethod ?? property.SetMethod,
            TypeDefinition type => type.Methods.FirstOrDefault(m => !m.IsStatic && m.DebugInformation.SequencePoints.Any(p => !p.IsHidden && !p.Document.Url.EndsWith(".g.cs", StringComparison.Ordinal))),
            _ => null,
        };
        string text = attribute.AttributeType.Name.EndsWith("Attribute", StringComparison.Ordinal) ? attribute.AttributeType.Name[..^"Attribute".Length] : attribute.AttributeType.Name;
        _problems.Add(WeavingProblem.At(place, null, "MIW011", isError: false,
            $"'{name}' doesn't get the attribute [{text}] of {source}: {reason}. If something depends on it, such as security, validation or serialization, add an attribute with the same effect to '{name}'."));
    }
}
