using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static MultipleInheritance.Signatures;

namespace MultipleInheritance.SourceGenerator;

/// <content>The constructors that take or create the bases.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        private IMethodSymbol? PrimaryConstructor() =>
            _target.InstanceConstructors.FirstOrDefault(c =>
                c.DeclaringSyntaxReferences.Any(r => r.GetSyntax(_ct) is TypeDeclarationSyntax));

        private void CheckConstructors(List<BaseInfo> bases)
        {
            List<BaseInfo> uninitialized = bases.Where(b => !b.HasDefaultInitializer && !b.IsReported).ToList();
            if (uninitialized.Count == 0)
            {
                return;
            }

            string names = string.Join(", ", uninitialized.Select(b => $"'{b.Type.ToDisplayString(MessageFormat)}'"));
            if (!_targetIsStruct && PrimaryConstructor() is null && _target.InstanceConstructors.All(c => c.IsImplicitlyDeclared)
                && !RealBaseNeedsArguments()) // then it's C#'s own CS7036, and the type needs a constructor
            {
                // Explains the CS7036/CS1729 on 'new T()': which bases have to be passed in.
                string arguments = uninitialized.Count < bases.Count
                    ? string.Join(", ", uninitialized.Select(b => Escape(b.ParameterName)))
                    : "one instance per base";
                string advice = uninitialized.Any(b => b.IsOverridden)
                    ? $"Write a constructor that creates them: {_target.Name}() : this("
                        + string.Join(", ", uninitialized.Select(b => $"new {b.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}(…)")) + ")"
                    : $"Pass them to a generated constructor: new {TargetMessageName}({arguments})";
                Report(Diagnostics.NoParameterlessConstructor, null, TargetMessageName, names, advice);
            }

            foreach (IMethodSymbol constructor in _target.InstanceConstructors)
            {
                foreach (SyntaxReference reference in constructor.DeclaringSyntaxReferences)
                {
                    SyntaxNode syntax = reference.GetSyntax(_ct);
                    if (syntax is ConstructorDeclarationSyntax declaration
                        && declaration.Initializer?.ThisOrBaseKeyword.IsKind(SyntaxKind.ThisKeyword) != true)
                    {
                        Report(Diagnostics.BaseNotInitialized, LocationInfo.From(declaration.Identifier.GetLocation()), TargetMessageName, names);
                    }
                    else if (syntax is TypeDeclarationSyntax typeDeclaration)
                    {
                        Report(Diagnostics.BaseNotInitialized, LocationInfo.From(typeDeclaration.ParameterList?.GetLocation()), TargetMessageName, names);
                    }
                }
            }
        }

        private void EmitConstructors(CodeWriter w, List<BaseInfo> bases)
        {
            IMethodSymbol? primary = PrimaryConstructor();
            List<IMethodSymbol> explicitConstructors = _target.InstanceConstructors.Where(c => !c.IsImplicitlyDeclared).ToList();
            HashSet<string> declared = [with(StringComparer.Ordinal), .. explicitConstructors.Select(c => ConstructorSignature([], c.Parameters))];
            if (primary is null && RealBaseNeedsArguments())
            {
                // Without a constructor of its own, the type gets C#'s error for that (CS7036), as with only this base class.
                if (explicitConstructors.Count > 0)
                {
                    EmitConstructorsWithArguments(w, bases, declared);
                }

                return;
            }

            // A base with overrides is always the generated subclass, so it is only passed in if the type can't create it.
            List<BaseInfo> passed = bases.Where(b => !b.IsAlwaysSubclass).ToList();
            ImmutableArray<IParameterSymbol> primaryParameters = primary?.Parameters ?? [];
            if (passed.Count > 0 && !declared.Contains(ConstructorSignature(passed, primaryParameters)))
            {
                EmitBaseConstructor(
                    w, "Creates an instance from explicit base instances (the multiple-inheritance equivalent of <c>: base(...)</c>).",
                    ConstructorAccess(passed, []), passed, primaryParameters, primary is null ? null : "this");
            }

            // Some bases have no default: a constructor that takes only those, and the others keep their defaults.
            List<BaseInfo> required = bases.Where(b => !b.HasDefaultInitializer).ToList();
            if (required.Count > 0 && required.Count < bases.Count && primary is null
                && (_targetIsStruct || explicitConstructors.Count == 0)
                && !declared.Contains(ConstructorSignature(required, [])))
            {
                EmitBaseConstructor(
                    w, "Creates an instance from the bases that have no default value; the other bases are default-constructed.",
                    ConstructorAccess(required, []), required, [], null);
            }

            bool hasParameterless = explicitConstructors.Any(c => c.Parameters.Length == 0);
            if (required.Count == 0 && primary is null && (_targetIsStruct ? !hasParameterless : explicitConstructors.Count == 0))
            {
                string parameterlessAccess = _target.IsAbstract ? "protected" : "public";
                w.Line("/// <summary>Creates an instance whose bases are default-constructed.</summary>");
                w.Line($"{parameterlessAccess} {Escape(_target.Name)}()");
                w.Open();
                w.Close();
                w.Line();
            }
        }

        /// <summary>A constructor that takes <paramref name="passed"/> and stores them, and passes <paramref name="others"/> on.</summary>
        /// <param name="chained"><c>this</c> or <c>base</c>, whose constructor gets the others; null if it calls none.</param>
        private void EmitBaseConstructor(
            CodeWriter w, string summary, string access, List<BaseInfo> passed, ImmutableArray<IParameterSymbol> others, string? chained)
        {
            string parameters = string.Join(", ", passed.Select(BaseParameter).Concat(others.Select(FormatParameter)));
            string initializer = chained is null ? "" : $" : {chained}({string.Join(", ", others.Select(p => FormatArgument(p)))})";
            w.Line($"/// <summary>{summary}</summary>");
            w.Line($"{access} {Escape(_target.Name)}({parameters}){initializer}");
            w.Open();
            foreach (BaseInfo b in passed)
            {
                string value = Escape(b.ParameterName);
                w.Line($"this.{b.FieldName} = {value}"
                    + (b.IsValueType ? "" : $" ?? throw new global::System.ArgumentNullException(nameof({value}))") + ";");
            }

            w.Close();
            w.Line();
        }

        /// <summary>What tells a constructor with these parameters from another one.</summary>
        private static string ConstructorSignature(IEnumerable<BaseInfo> passed, IEnumerable<IParameterSymbol> others) =>
            string.Join("|", passed.Select(b => TypeKey(b.Type)).Concat(others.Select(ParameterKey)));

        /// <summary>
        /// The accessibility of a generated constructor that takes bases. A framework that creates the objects itself and
        /// accepts one public constructor only gets to see the type's own.
        /// </summary>
        private string ConstructorAccess(List<BaseInfo> passed, IEnumerable<IParameterSymbol> parameters)
        {
            bool isLessAccessible = passed.Select(b => (ITypeSymbol)b.Type).Concat(parameters.Select(p => p.Type)).Any(IsLessAccessible);

            // Only a constructor can create a base with overrides, so nothing else has a use for this one.
            return passed.Any(b => b.IsOverridden) ? (_target.IsSealed ? "private" : isLessAccessible ? "private protected" : "protected")
                : _target.IsAbstract ? (isLessAccessible ? "internal" : "protected")
                : isLessAccessible || IsCreatedByFramework() ? "internal"
                : "public";
        }

        private static string BaseParameter(BaseInfo b) =>
            (b.HasSubclass ? $"[global::MultipleInheritance.EmbeddedBase({b.Index})] " : "")
            + b.Display + " " + Escape(b.ParameterName);

        // ASP.NET Core and Blazor use the only public constructor of these, and fail when there are two.
        private static readonly HashSet<string> FrameworkBases =
        [
            with(StringComparer.Ordinal),
            "Microsoft.AspNetCore.Mvc.ControllerBase", "Microsoft.AspNetCore.Mvc.RazorPages.PageModel", "Microsoft.AspNetCore.Mvc.ViewComponent",
            "Microsoft.AspNetCore.SignalR.Hub", "Microsoft.AspNetCore.Razor.TagHelpers.ITagHelper", "Microsoft.AspNetCore.Components.IComponent",
        ];

        private bool IsCreatedByFramework()
        {
            if (_target.AllInterfaces.Concat(_addedInterfaces).Any(i => FrameworkBases.Contains(i.ToDisplayString())))
            {
                return true;
            }

            foreach (INamedTypeSymbol type in _target.SelfAndBaseTypes)
            {
                if (FrameworkBases.Contains(type.ToDisplayString()) || type.GetMembers().Any(IsXunitTest))
                {
                    return true;
                }

                // A gRPC service: its base class is generated from the .proto file.
                if (type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Grpc.Core.BindServiceMethodAttribute"))
                {
                    return true;
                }
            }

            return _forwardsTests;
        }

        private bool _forwardsTests;

        private static bool IsXunitTest(ISymbol member) =>
            member is IMethodSymbol { MethodKind: MethodKind.Ordinary } method
            && method.GetAttributes().Any(a => a.AttributeClass is { } attribute
                && (attribute.SelfAndBaseTypes.Any(t => t.Name == "FactAttribute" && t.ContainingNamespace?.ToDisplayString() == "Xunit")
                    || attribute.AllInterfaces.Any(i => i.ToDisplayString() == "Xunit.v3.IFactAttribute")));

        /// <summary>
        /// For <c>class Camper : Van, Boat</c> with <c>class Van(string model)</c>:
        /// <c>Camper(Boat boat, string model) : base(model)</c>, for each constructor of the real base class.
        /// </summary>
        /// <param name="signatures">Those of the constructors that the type has already.</param>
        private void EmitConstructorsWithArguments(CodeWriter w, List<BaseInfo> bases, HashSet<string> signatures)
        {
            List<BaseInfo> passed = bases.Where(b => !b.IsAlwaysSubclass).ToList();
            if (passed.Count == 0)
            {
                return;
            }

            foreach (IMethodSymbol constructor in RealBaseConstructors())
            {
                if (signatures.Add(ConstructorSignature(passed, constructor.Parameters)))
                {
                    EmitBaseConstructor(
                        w, "Creates an instance from explicit base instances and the arguments of the real base class's constructor.",
                        ConstructorAccess(passed, constructor.Parameters), passed, constructor.Parameters, "base");
                }
            }
        }
    }
}
