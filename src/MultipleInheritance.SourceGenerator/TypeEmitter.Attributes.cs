using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MultipleInheritance.Shared;

namespace MultipleInheritance.SourceGenerator;

/// <content>The attributes that the generated members repeat.</content>
internal static partial class TypeEmitter
{
    // Attributes copied from a base member to its forwarder: nullable-analysis and caller-info
    // attributes (the forwarder would otherwise produce bogus warnings or wrong caller info) and
    // trimming/AOT requirements (so they keep propagating to callers).
    private static readonly HashSet<string> ExcludedCodeAnalysisAttributes =
    [
        with(StringComparer.Ordinal),
        "UnscopedRefAttribute",
        "SetsRequiredMembersAttribute", "SuppressMessageAttribute", "UnconditionalSuppressMessageAttribute",
        "FeatureGuardAttribute", "FeatureSwitchDefinitionAttribute",
    ];

    private static readonly HashSet<string> CopiedCompilerServicesAttributes =
    [
        with(StringComparer.Ordinal),
        "CallerMemberNameAttribute", "CallerFilePathAttribute", "CallerLineNumberAttribute", "CallerArgumentExpressionAttribute",
        "InterpolatedStringHandlerArgumentAttribute",
    ];

    private sealed partial class Builder
    {
        /// <summary>The attributes that every kind of generated member repeats: for the compiler and the IDE, and for libraries.</summary>
        private void EmitMemberAttributes(CodeWriter w, ISymbol member)
        {
            EmitAttributes(w, member.GetAttributes(), null);
            EmitMetadataAttributes(w, member);
        }

        /// <summary>The attributes that a member repeats for libraries that read them by reflection. A field is a property in the target.</summary>
        private void EmitMetadataAttributes(CodeWriter w, ISymbol member)
        {
            AttributeTargets target = member switch
            {
                IMethodSymbol => AttributeTargets.Method,
                IEventSymbol => AttributeTargets.Event,
                _ => AttributeTargets.Property,
            };
            foreach (AttributeData attribute in member.GetAttributes())
            {
                if (attribute.AttributeClass is { } type
                    && IsForLibraries(attribute)
                    && IsAccessible(attribute)
                    && type.Name != "EditorBrowsableAttribute" // EmitAttributes repeats it
                    && IsFor(type, target))
                {
                    w.Line($"[{Format(attribute, type)}]");
                }
            }

            if (member is IEventSymbol)
            {
                return;
            }

            // The weaver can repeat the others. A generated member in a reference assembly still has the mark.
            IEnumerable<AttributeData> onParameters = member is IMethodSymbol method ? method.Parameters.SelectMany(p => p.GetAttributes()) : [];
            if ((member.GetAttributes().Concat(onParameters).Any(a => IsForLibraries(a) && !IsAccessible(a)) || member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == SharedNames.RepeatAttributesAttribute))
                && member.ContainingType is { } declaring && _compilation.IsSymbolAccessibleWithin(declaring, _target))
            {
                w.Line($"[global::{SharedNames.RepeatAttributesAttribute}(typeof({(declaring.IsGenericType ? declaring.ConstructUnboundGenericType() : declaring).ToDisplayString(KeyFormat)}))]");
            }
        }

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
    }
}
