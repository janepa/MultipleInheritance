using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MultipleInheritance.Shared;

namespace MultipleInheritance.SourceGenerator;

/// <content>Types, parameters and attributes as C# text.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        /// <summary>The type parameters that the member being emitted gets under another name.</summary>
        private Dictionary<string, string>? _renamed;

        /// <summary>
        /// A generic method can use the name of a type parameter of the target: <c>Map&lt;U&gt;(U a, T b)</c> of
        /// <c>Mapper&lt;T&gt;</c>, forwarded into <c>class X&lt;U&gt; : Mapper&lt;U&gt;</c>, needs both. The method's own one is renamed.
        /// </summary>
        private Renames Renaming(ISymbol member)
        {
            _renamed = null;
            if (member is IMethodSymbol { IsGenericMethod: true } method)
            {
                HashSet<string> taken = [with(StringComparer.Ordinal), .. method.TypeParameters.Select(t => t.Name)];
                foreach (INamedTypeSymbol type in _target.SelfAndContainingTypes)
                {
                    taken.UnionWith(type.TypeParameters.Select(t => t.Name));
                }

                foreach (ITypeParameterSymbol parameter in method.TypeParameters)
                {
                    if (!method.Parameters.Select(p => p.Type).Append(method.ReturnType)
                            .Concat(method.TypeParameters.SelectMany(t => t.ConstraintTypes))
                            .Any(t => Uses(t, parameter.Name)))
                    {
                        continue;
                    }

                    string name = parameter.Name;
                    do
                    {
                        name += "_";
                    }
                    while (!taken.Add(name));

                    (_renamed ??= [with(StringComparer.Ordinal)]).Add(parameter.Name, name);
                }
            }

            return new Renames(this);

            // A type parameter of a type, not of the method.
            static bool Uses(ITypeSymbol type, string name) => type switch
            {
                ITypeParameterSymbol t => t.TypeParameterKind == TypeParameterKind.Type && t.Name == name,
                IArrayTypeSymbol array => Uses(array.ElementType, name),
                INamedTypeSymbol named => named.TypeArguments.Any(a => Uses(a, name)) || (named.ContainingType is { } outer && Uses(outer, name)),
                _ => false,
            };
        }

        private readonly struct Renames(Builder builder) : IDisposable
        {
            public void Dispose() => builder._renamed = null;
        }

        private string TypeText(ITypeSymbol type) =>
            _renamed is null
                ? type.ToDisplayString(TypeFormat)
                : string.Concat(type.ToDisplayParts(TypeFormat).Select(part =>
                    part.Symbol is ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } parameter ? TypeParameterName(parameter) : part.ToString()));

        private string TypeParameterName(ITypeParameterSymbol parameter) =>
            Escape(parameter.TypeParameterKind == TypeParameterKind.Method && _renamed is not null && _renamed.TryGetValue(parameter.Name, out string? name) ? name : parameter.Name);

        /// <summary>Marks struct-target members readonly when they cannot mutate the embedded base.</summary>
        private string ReadOnlyModifier(BaseInfo b, IMethodSymbol member) =>
            member.IsStatic ? "" : ReadOnlyModifier(b, member.IsReadOnly);

        /// <inheritdoc cref="ReadOnlyModifier(BaseInfo, IMethodSymbol)"/>
        private string ReadOnlyModifier(BaseInfo b, bool memberIsReadOnly) =>
            _targetIsStruct && (!b.IsValueType || memberIsReadOnly || b.Type.IsReadOnly) ? "readonly " : "";

        /// <summary>
        /// The accessibility a forwarder of the member has: the member's, unless it mentions a type that fewer can see.
        /// Nothing derives from a struct or a sealed class, so what is protected in the base is private there.
        /// </summary>
        private string AccessFor(ISymbol member, IEnumerable<ITypeSymbol> types)
        {
            bool hidden = types.Any(IsLessAccessible);
            bool derivable = !_targetIsStruct && !_target.IsSealed;
            return OverrideAccessibility(member) switch
            {
                Accessibility.Public => hidden ? "internal" : "public",
                Accessibility.ProtectedOrInternal => hidden || !derivable ? "internal" : "protected internal",
                Accessibility.Internal => "internal",
                Accessibility.Protected when derivable && !hidden => "protected",
                Accessibility.Protected or Accessibility.ProtectedAndInternal when derivable => "private protected",
                _ => "private",
            };
        }

        /// <summary>The modifier of a forwarded accessor (<c>protected set</c>) in a property that is <paramref name="access"/>; C# wants it stricter than that.</summary>
        private string ForwardedAccessorModifier(IMethodSymbol accessor, string access)
        {
            string own = AccessFor(accessor, []);
            if (own == access || Strictness(own) < Strictness(access))
            {
                return "";
            }

            // Neither 'protected' nor 'internal' is stricter than the other.
            return (Strictness(own) == Strictness(access) ? "private protected" : own) + " ";

            static int Strictness(string access) => access switch
            {
                "public" => 0,
                "protected internal" => 1,
                "protected" or "internal" => 2,
                "private protected" => 3,
                _ => 4,
            };
        }

        /// <summary>
        /// Whether a public member of the target cannot mention the type. 'protected' and 'internal' hide a type from
        /// different code, so for a protected nested target an internal type is less accessible too.
        /// </summary>
        private bool IsLessAccessible(ITypeSymbol type) =>
            EffectiveRank(type) < _targetRank || (IsInternal(type) && !IsInternal(_target));

        /// <summary>Whether other assemblies can't see the type at all.</summary>
        private static bool IsInternal(ITypeSymbol type) => type switch
        {
            IArrayTypeSymbol array => IsInternal(array.ElementType),
            INamedTypeSymbol named => named.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedAndInternal or Accessibility.Private
                || named.TypeArguments.Any(IsInternal)
                || (named.ContainingType is { } outer && IsInternal(outer)),
            _ => false,
        };

        /// <summary>The attributes of a method, property or field that its forwarder repeats for libraries that read them by reflection.</summary>
        private void EmitMetadataAttributes(CodeWriter w, ISymbol member)
        {
            AttributeTargets target = member is IMethodSymbol ? AttributeTargets.Method : AttributeTargets.Property;
            foreach (AttributeData attribute in member.GetAttributes())
            {
                if (attribute.AttributeClass is { } type
                    && IsForLibraries(attribute)
                    && IsAccessible(attribute)
                    && type.Name != "EditorBrowsableAttribute" // copied for every kind of member
                    && IsFor(type, target))
                {
                    w.Line($"[{Format(attribute, type)}]");
                }
            }

            // The weaver can repeat the others. A generated member in a reference assembly still has the mark.
            IEnumerable<AttributeData> onParameters = member is IMethodSymbol method ? method.Parameters.SelectMany(p => p.GetAttributes()) : [];
            if ((member.GetAttributes().Concat(onParameters).Any(a => IsForLibraries(a) && !IsAccessible(a)) || member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == RepeatAttributesName))
                && member.ContainingType is { } declaring && _compilation.IsSymbolAccessibleWithin(declaring, _target))
            {
                w.Line($"[global::{RepeatAttributesName}(typeof({(declaring.IsGenericType ? declaring.ConstructUnboundGenericType() : declaring).ToDisplayString(KeyFormat)}))]");
            }
        }

        private const string RepeatAttributesName = "MultipleInheritance.RepeatAttributesAttribute";

        /// <summary>
        /// The attributes of the base itself that lift a restriction from its methods (see <see cref="AttributeRules.IsPermission"/>).
        /// The weaver adds all others to the target.
        /// </summary>
        private void EmitPermissions(CodeWriter w, BaseInfo b, IMethodSymbol method)
        {
            if (method is not { DeclaredAccessibility: Accessibility.Public, IsStatic: false })
            {
                return;
            }

            foreach (AttributeData attribute in b.Type.SelfAndBaseTypes.SelectMany(t => t.GetAttributes()))
            {
                if (attribute.AttributeClass is { } type
                    && AttributeRules.IsPermission(type.SelfAndBaseTypes.Concat(type.AllInterfaces).Select(t => t.ToDisplayString()))
                    && IsAccessible(attribute)
                    && IsFor(type, AttributeTargets.Method)
                    && !method.GetAttributes().Any(a => a.AttributeClass.IsSameAs(type)))
                {
                    w.Line($"[{Format(attribute, type)}]");
                }
            }
        }

        private static bool IsForLibraries(AttributeData attribute) =>
            attribute.AttributeClass is { } type
            && AttributeRules.IsForLibraries(type.ContainingNamespace is { IsGlobalNamespace: false } space ? space.ToDisplayString() : "");

        private bool IsAccessible(AttributeData attribute) =>
            attribute is { AttributeClass: { } type, AttributeConstructor: { } constructor }
            && _compilation.IsSymbolAccessibleWithin(type, _target)
            && _compilation.IsSymbolAccessibleWithin(constructor, _target)
            && attribute.ConstructorArguments.Concat(attribute.NamedArguments.Select(a => a.Value)).All(IsAccessible);

        private bool IsAccessible(TypedConstant constant) => constant.Kind switch
        {
            TypedConstantKind.Error => false,
            TypedConstantKind.Array => constant.IsNull || constant.Values.All(IsAccessible),
            TypedConstantKind.Type => constant.Value is not ITypeSymbol type || _compilation.IsSymbolAccessibleWithin(type, _target),
            _ => true,
        };

        private static bool IsFor(INamedTypeSymbol attribute, AttributeTargets target)
        {
            foreach (INamedTypeSymbol type in attribute.SelfAndBaseTypes)
            {
                if (type.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "AttributeUsageAttribute") is { ConstructorArguments: { Length: 1 } usage })
                {
                    return usage[0].Value is int targets && (targets & (int)target) != 0;
                }
            }

            return true;
        }

        private readonly HashSet<string> _forwardedNames = [with(StringComparer.Ordinal)];

        private void EmitAttributes(CodeWriter w, IEnumerable<AttributeData> attributes, string? target)
        {
            foreach (AttributeData attribute in attributes)
            {
                string? text = FormatAttribute(attribute);
                if (text is not null)
                {
                    w.Line($"[{target}{text}]");
                }
            }
        }

        private string? FormatAttribute(AttributeData attribute)
        {
            INamedTypeSymbol? type = attribute.AttributeClass;
            if (type is null)
            {
                return null;
            }

            string ns = type.ContainingNamespace?.ToDisplayString() ?? "";
            // [Obsolete] too: a forwarder of an obsolete member is obsolete, so it warns its callers, not itself.
            bool copy = (ns == "System.Diagnostics.CodeAnalysis" && !ExcludedCodeAnalysisAttributes.Contains(type.Name))
                || (ns == "System.Runtime.CompilerServices" && CopiedCompilerServicesAttributes.Contains(type.Name))
                || IsObsoleteAttribute(attribute)
                // Calls stay out of builds without the symbol, and what the base hides from IntelliSense stays hidden.
                || (ns == "System.Diagnostics" && type.Name == "ConditionalAttribute")
                || (ns == "System.ComponentModel" && type.Name == "EditorBrowsableAttribute");
            if (!copy)
            {
                return null;
            }

            // [MemberNotNull(nameof(Name))] is about the members of the base that the target has too.
            if (type.Name is "MemberNotNullAttribute" or "MemberNotNullWhenAttribute"
                && !attribute.ConstructorArguments.SelectMany(a => a.Kind == TypedConstantKind.Array ? a.Values.AsEnumerable() : [a])
                    .All(a => a.Value is not string name || _forwardedNames.Contains(name)))
            {
                return null;
            }

            return Format(attribute, type);
        }

        private static string Format(AttributeData attribute, INamedTypeSymbol type)
        {
            IEnumerable<string> arguments = attribute.ConstructorArguments.Select(FormatConstant)
                .Concat(attribute.NamedArguments.Select(a => $"{a.Key} = {FormatConstant(a.Value)}"));
            string argumentList = string.Join(", ", arguments);
            return type.ToDisplayString(KeyFormat) + (argumentList.Length > 0 ? $"({argumentList})" : "");
        }

        private static string FormatConstant(TypedConstant constant) =>
            // ToCSharpString doesn't write 'global::', and a member called System may be in scope.
            constant is { Kind: TypedConstantKind.Enum, IsNull: false } ? FormatDefaultValue(constant.Type!, constant.Value)
            : constant is { Kind: TypedConstantKind.Type, Value: INamedTypeSymbol { IsUnboundGenericType: false } type } ? $"typeof({type.ToDisplayString(KeyFormat)})"
            : constant is { Kind: TypedConstantKind.Array, IsNull: false }
                ? $$"""new {{constant.Type!.ToDisplayString(KeyFormat)}} { {{string.Join(", ", constant.Values.Select(FormatConstant))}} }"""
                : constant.ToCSharpString();

        private string FormatParameter(IParameterSymbol parameter)
        {
            var builder = new StringBuilder();
            foreach (AttributeData attribute in parameter.GetAttributes())
            {
                string? text = FormatAttribute(attribute);
                if (text is null && attribute.AttributeClass is { } type && IsForLibraries(attribute) && IsAccessible(attribute) && IsFor(type, AttributeTargets.Parameter))
                {
                    text = Format(attribute, type);
                }

                if (text is not null)
                {
                    builder.Append('[').Append(text).Append("] ");
                }
            }

            // params spans are implicitly scoped and may not repeat the keyword.
            if (!parameter.IsParams && parameter.ScopedKind is ScopedKind.ScopedRef or ScopedKind.ScopedValue)
            {
                builder.Append("scoped ");
            }

            if (parameter.IsParams)
            {
                builder.Append("params ");
            }

            builder.Append(parameter.RefKind switch
            {
                RefKind.Ref => "ref ",
                RefKind.Out => "out ",
                RefKind.In => "in ",
                RefKind.RefReadOnlyParameter => "ref readonly ",
                _ => "",
            });

            builder.Append(TypeText(parameter.Type)).Append(' ').Append(Escape(parameter.Name));
            if (parameter.HasExplicitDefaultValue)
            {
                builder.Append(" = ").Append(FormatDefaultValue(parameter.Type, parameter.ExplicitDefaultValue));
            }

            return builder.ToString();
        }

        /// <param name="name">What the parameter is called in the generated code, if not as in the original.</param>
        private static string FormatArgument(IParameterSymbol parameter, string? name = null) =>
            parameter.RefKind switch
            {
                RefKind.Ref => "ref ",
                RefKind.Out => "out ",
                RefKind.In or RefKind.RefReadOnlyParameter => "in ",

                // As dynamic, C# would only choose the member when the call runs, perhaps another overload. It can't do that for 'base'.
                _ => parameter.Type.TypeKind == TypeKind.Dynamic ? "(object)" : "",
            } + (name ?? Escape(parameter.Name));

        private static string FormatDefaultValue(ITypeSymbol type, object? value)
        {
            if (value is null)
            {
                return "default";
            }

            ITypeSymbol valueType = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
                ? nullable.TypeArguments[0]
                : type;

            switch (value)
            {
                case string s:
                    return SymbolDisplay.FormatLiteral(s, quote: true);
                case char c:
                    return SymbolDisplay.FormatLiteral(c, quote: true);
                case bool b:
                    return b ? "true" : "false";
                case double d when double.IsNaN(d):
                    return "double.NaN";
                case double d when double.IsPositiveInfinity(d):
                    return "double.PositiveInfinity";
                case double d when double.IsNegativeInfinity(d):
                    return "double.NegativeInfinity";
                case float f when float.IsNaN(f):
                    return "float.NaN";
                case float f when float.IsPositiveInfinity(f):
                    return "float.PositiveInfinity";
                case float f when float.IsNegativeInfinity(f):
                    return "float.NegativeInfinity";
            }

            string literal = value switch
            {
                double d => d.ToString("R", CultureInfo.InvariantCulture) + "D",
                float f => f.ToString("R", CultureInfo.InvariantCulture) + "F",
                decimal m => m.ToString(CultureInfo.InvariantCulture) + "M",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? "default",
            };

            // A constant cast keeps the literal a compile-time constant of the right type (enums too).
            return $"({valueType.ToDisplayString(KeyFormat)})({literal})";
        }

        private static string RefReturnModifier(RefKind kind) => kind switch
        {
            RefKind.Ref => "ref ",
            RefKind.RefReadOnly => "ref readonly ",
            _ => "",
        };

        private static string RefReturnPrefix(RefKind kind) => kind == RefKind.None ? "" : "ref ";

        private string TypeParameterList(IEnumerable<ITypeParameterSymbol> typeParameters)
        {
            List<string> names = typeParameters.Select(TypeParameterName).ToList();
            return names.Count == 0 ? "" : $"<{string.Join(", ", names)}>";
        }

        /// <summary>
        /// An override inherits its constraints. It only repeats what <c>T?</c> means: a nullable reference, or
        /// (<c>default</c>) whatever T is; without that it would be <c>Nullable&lt;T&gt;</c>.
        /// </summary>
        private string OverrideConstraints(IEnumerable<ITypeParameterSymbol> typeParameters) =>
            string.Concat(typeParameters.Select(t => (Own: t, Constrained: Constrained(t))).Where(t => !t.Constrained.IsValueType)
                .Select(t => $" where {TypeParameterName(t.Own)} : {(t.Constrained.IsReferenceType ? "class" : "default")}"));

        /// <summary>
        /// The type parameter that has the constraints: an override of a member of an embedded base takes them from there, but
        /// C# doesn't know yet what it overrides.
        /// </summary>
        private ITypeParameterSymbol Constrained(ITypeParameterSymbol typeParameter) =>
            typeParameter.DeclaringMethod is { IsOverride: true } method ? ConstrainedMethod(method).TypeParameters[typeParameter.Ordinal] : typeParameter;

        private IMethodSymbol ConstrainedMethod(IMethodSymbol method)
        {
            while (method.OverriddenMethod is { } overridden)
            {
                method = overridden;
            }

            return !method.OverridesNothing ? method
                : method.ContainingType.SelfAndBaseTypes.ExceptObject.SelectMany(EmbeddedBases)
                    .Select(b => FindOverridden(b, method)).OfType<IMethodSymbol>().FirstOrDefault() is { } inherited ? ConstrainedMethod(inherited)
                : method;
        }

        /// <summary>A constraint in terms of the type parameters that are written: an override can give them other names.</summary>
        private string ConstraintText(ITypeSymbol constraint, ITypeParameterSymbol constrained, ITypeParameterSymbol own)
        {
            if (ReferenceEquals(constrained, own))
            {
                return TypeText(constraint);
            }

            Dictionary<string, string>? renamed = _renamed;
            Dictionary<string, string> names = [with(StringComparer.Ordinal)];
            foreach ((ITypeParameterSymbol from, ITypeParameterSymbol to) in constrained.DeclaringMethod!.TypeParameters.Zip(own.DeclaringMethod!.TypeParameters, (a, b) => (a, b)))
            {
                names[from.Name] = renamed is not null && renamed.TryGetValue(to.Name, out string? name) ? name : to.Name;
            }

            _renamed = names;
            string text = TypeText(constraint);
            _renamed = renamed;
            return text;
        }

        /// <summary>C# doesn't allow <c>class, Boat</c>, which is what <c>class, T</c> becomes for <c>Tug&lt;Boat&gt;</c>.</summary>
        private static bool HasTwoClassConstraints(ITypeParameterSymbol typeParameter) =>
            typeParameter.HasReferenceTypeConstraint && typeParameter.ConstraintTypes.Any(t => t.TypeKind == TypeKind.Class);

        private string Constraints(IEnumerable<ITypeParameterSymbol> typeParameters)
        {
            var builder = new StringBuilder();
            foreach (ITypeParameterSymbol own in typeParameters)
            {
                ITypeParameterSymbol typeParameter = Constrained(own);
                var constraints = new List<string>();
                if (HasTwoClassConstraints(typeParameter))
                {
                    // Only the class itself, below.
                }
                else if (typeParameter.HasReferenceTypeConstraint)
                {
                    constraints.Add(typeParameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
                }
                else if (typeParameter.HasUnmanagedTypeConstraint)
                {
                    constraints.Add("unmanaged");
                }
                else if (typeParameter.HasValueTypeConstraint)
                {
                    constraints.Add("struct");
                }
                else if (typeParameter.HasNotNullConstraint)
                {
                    constraints.Add("notnull");
                }

                constraints.AddRange(typeParameter.ConstraintTypes.Select(t => ConstraintText(t, typeParameter, own)).Distinct());
                if (typeParameter.HasConstructorConstraint && !typeParameter.HasValueTypeConstraint)
                {
                    constraints.Add("new()");
                }

                if (typeParameter.AllowsRefLikeType)
                {
                    constraints.Add("allows ref struct");
                }

                if (constraints.Count > 0)
                {
                    builder.Append(" where ").Append(TypeParameterName(own)).Append(" : ").Append(string.Join(", ", constraints));
                }
            }

            return builder.ToString();
        }

        private static string Cref(ITypeSymbol type) =>
            type.GetDocumentationCommentId() ?? type.ToDisplayString(KeyFormat);

        /// <summary>Contextual keywords too: <c>class @record</c>, or <c>field</c> inside a property.</summary>
        private static string Escape(string name) =>
            SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None ? $"@{name}" : name;
    }
}
