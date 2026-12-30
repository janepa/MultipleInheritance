using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.SourceGenerator;

/// <content>The union cases and the conversions.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        /// <summary>
        /// The bases a type pattern on the target can match directly: every declared base, then the
        /// bases of bases that use multiple inheritance themselves, first occurrence wins.
        /// </summary>
        private List<INamedTypeSymbol> CollectCaseTypes(List<BaseInfo> bases)
        {
            var cases = new List<INamedTypeSymbol>();
            var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default) { _target };
            var pending = new Queue<INamedTypeSymbol>(bases.Select(b => b.Type));
            while (pending.Count > 0)
            {
                INamedTypeSymbol type = pending.Dequeue();
                if (!seen.Add(type))
                {
                    continue;
                }

                // A public Create(T) cannot mention a less accessible T, and a real base class of the
                // target already converts to it.
                if (!IsLessAccessible(type) && !InheritsFrom(_target, type))
                {
                    cases.Add(type);
                }

                foreach (INamedTypeSymbol nested in InheritedBases(type))
                {
                    pending.Enqueue(nested);
                }
            }

            return cases;
        }

        /// <summary>
        /// The multiple-inheritance bases of a type, including those declared on its real base classes. A
        /// type compiled elsewhere has an [Inherits&lt;T&gt;] for each; a type of this compilation may name
        /// them in its base list, whose attributes are generated but not visible here yet.
        /// </summary>
        private IEnumerable<INamedTypeSymbol> InheritedBases(INamedTypeSymbol type) => type.SelfAndBaseTypes.SelectMany(EmbeddedBases);

        /// <summary>The same for the type alone, without its real base classes.</summary>
        private List<INamedTypeSymbol> EmbeddedBases(INamedTypeSymbol type)
        {
            if (!_embeddedBases.TryGetValue(type, out List<INamedTypeSymbol>? bases))
            {
                bases = [.. FindEmbeddedBases(type)];
                _embeddedBases.Add(type, bases);
            }

            return bases;
        }

        private IEnumerable<INamedTypeSymbol> FindEmbeddedBases(INamedTypeSymbol type)
        {
            foreach (INamedTypeSymbol baseType in DeclaredBases.Of(type).Where(b => b.TypeKind is TypeKind.Class or TypeKind.Struct))
            {
                yield return baseType;
            }

            foreach (BaseEntry entry in BaseListEntries(type, _compilation, _ct))
            {
                if (entry.Type is INamedTypeSymbol baseType && baseType.IsEmbeddableIn(type))
                {
                    yield return baseType;
                }
            }
        }

        /// <summary>
        /// Whether a base class also has a nested IUnionMembers (<c>class AmphibiousTank : AmphibiousCar, Turret</c>):
        /// one compiled elsewhere shows it; one of this compilation will get it from its own generated part.
        /// </summary>
        private bool HidesInheritedUnionMembers() =>
            _target.BaseTypes.Any(type =>
                type.GetTypeMembers("IUnionMembers").Any()
                || (type.ContainingAssembly.IsSameAs(_compilation.Assembly) && InheritedBases(type).Any()));

        /// <summary>
        /// Makes the target a C# 15 union whose case types are its bases. Union pattern matching then
        /// accepts <c>x is Boat or Engine</c> on the target itself (in the IDE as well) and asks
        /// <c>TryGetValue</c> for the embedded base. <c>Value</c> is the object itself, so tests for
        /// anything else (ancestors of the bases, interfaces) run on it and see the bases through the
        /// IL weaver. The Create factories are what the language uses to tell the case types; except
        /// for the identity one they are obsolete-as-error, because a base is not a derived instance.
        /// </summary>
        private void EmitUnionMembers(CodeWriter w, List<BaseInfo> bases, List<INamedTypeSymbol> cases)
        {
            string self = TargetSelfName;
            string readOnly = _targetIsStruct ? "readonly " : "";

            w.Line($"""/// <summary>Lets type patterns on <see cref="{Cref(_target)}"/> match its bases. Used by the compiler; not meant to be called.</summary>""");
            w.Line(EditorHidden);
            w.Line($"public {(HidesInheritedUnionMembers() ? "new " : "")}interface IUnionMembers");
            w.Open();
            w.Line($"static {self} Create({self} value) => value;");
            foreach (INamedTypeSymbol type in cases)
            {
                // The explicit downcast '(Derived)base': finds the object that embeds the base. Its
                // implicit use is reported as MI0008 by ImplicitDowncastAnalyzer, like CS0266.
                // Struct bases are copied and a struct target is copied too, so neither has an owner
                // to go back to: those conversions are compile errors.
                if (_targetIsStruct || type.IsValueType)
                {
                    string reason = _targetIsStruct
                        ? $"'{TargetMessageName}' is a struct, so its bases are copied out of it and cannot be converted back"
                        : $"'{type.ToDisplayString(MessageFormat)}' is a struct base, so it is a copy and cannot be converted back to the '{TargetMessageName}' it came from";
                    w.Line($"""[global::System.Obsolete({SymbolDisplay.FormatLiteral(reason, quote: true)}, true, DiagnosticId = "MI0009")]""");
                    w.Line($"static {self} Create({type.ToDisplayString(TypeFormat)} value) => throw new global::System.InvalidCastException();");
                }
                else
                {
                    w.Line($"static {self} Create({type.ToDisplayString(KeyFormat)}? value) => {RuntimeName}.GetOwner<{self}>(value);");
                }
            }

            w.Line("object Value { get; }");
            w.Line("bool HasValue { get; }");
            w.Line($"bool TryGetValue({MaybeNullWhenFalse}out {self} value);");
            foreach (INamedTypeSymbol type in cases)
            {
                w.Line($"bool TryGetValue({MaybeNullWhenFalse}out {type.ToDisplayString(TypeFormat)} value);");
            }

            w.Close();
            w.Line();

            // Compiler plumbing: kept out of the debugger's variable windows (Value is the object itself).
            w.Line(Hidden);
            w.Line($"{readOnly}object global::{UnionInterfaceName}.Value => this;");
            w.Line(Hidden);
            w.Line($"{readOnly}object IUnionMembers.Value => this;");
            w.Line(Hidden);
            w.Line($"{readOnly}bool IUnionMembers.HasValue => true;");
            w.Line($"{readOnly}bool IUnionMembers.TryGetValue({MaybeNullWhenFalse}out {self} value)");
            w.Open();
            w.Line("value = this;");
            w.Line("return true;");
            w.Close();

            foreach (INamedTypeSymbol type in cases)
            {
                w.Line($"{readOnly}bool IUnionMembers.TryGetValue({MaybeNullWhenFalse}out {type.ToDisplayString(TypeFormat)} value)");
                BaseInfo? direct = bases.FirstOrDefault(b => b.Type.IsSameAs(type));
                if (direct is null)
                {
                    w.Line("    => " + RuntimeName + ".TryGetBase(this, out value);");
                    continue;
                }

                w.Open();
                w.Line($"value = this.{direct.FieldName};");
                w.Line(direct.IsValueType ? "return true;" : "return value is not null;");
                w.Close();
            }

            w.Line();
        }

        /// <summary>
        /// Implicit conversions to every type the target inherits through its bases, like the
        /// implicit reference conversion to a real base class: the declared bases, the bases of bases
        /// that use multiple inheritance, and all of their ancestor classes. Diamonds: first base wins.
        /// </summary>
        private void EmitConversions(CodeWriter w, List<BaseInfo> bases, List<INamedTypeSymbol> cases)
        {
            HashSet<string> userConversions = new(
                UserConversions(_target).Select(m => ConversionKey(m.ReturnType)),
                StringComparer.Ordinal);

            var targets = new List<(INamedTypeSymbol Type, BaseInfo? Route)>();
            var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            IEnumerable<INamedTypeSymbol> roots = bases.Select(b => b.Type).Concat(cases);
            foreach (INamedTypeSymbol root in roots)
            {
                foreach (INamedTypeSymbol type in root.SelfAndBaseTypes.ExceptRootTypes)
                {
                    if (!seen.Add(type))
                    {
                        continue;
                    }

                    // Operators must be public, and C# forbids user-defined conversions to a real base class.
                    if (IsLessAccessible(type)
                        || InheritsFrom(_target, type)
                        || type.IsSameAs(_target)
                        || userConversions.Contains(ConversionKey(type)))
                    {
                        continue;
                    }

                    // The first declared base that is (or derives from) the type provides it directly.
                    BaseInfo? route = bases.FirstOrDefault(b => b.Type.IsSameAs(type) || InheritsFrom(b.Type, type));
                    targets.Add((type, route));
                }
            }

            foreach ((INamedTypeSymbol type, BaseInfo? route) in targets)
            {
                userConversions.Add(ConversionKey(type));
            }

            EmitConversionsOfBases(w, bases, userConversions);
            foreach ((INamedTypeSymbol type, BaseInfo? route) in targets)
            {
                string fromBase = route is null
                    ? $"{RuntimeName}.GetBase<{type.ToDisplayString(KeyFormat)}>(value)"
                    : $"value.{route.FieldName}";
                w.Line($"""/// <summary>Converts to the inherited <see cref="{Cref(type)}"/>.</summary>""");
                if (!_targetIsStruct && !type.IsValueType)
                {
                    // Class to class: null converts to null, like a reference conversion would.
                    string body = route is null ? $"value is null ? null : {fromBase}" : $"value?.{route.FieldName}";
                    w.Line("[return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]");
                    w.Line($"public static implicit operator {type.ToDisplayString(KeyFormat)}?({TargetSelfName}? value) => {body};");
                }
                else
                {
                    w.Line($"public static implicit operator {type.ToDisplayString(TypeFormat)}({TargetSelfName} value) => {fromBase};");
                }

                w.Line();

                // A switch statement whose operand has exactly one implicit conversion to an integral,
                // char, bool or enum type switches on that type instead (C# spec, "switch governing
                // type"), and 'case Car:' would no longer compile. The equivalent nullable conversion
                // makes it two, so the statement switches on the derived type like a switch expression.
                if (IsSwitchGoverningCandidate(type) && !userConversions.Contains(type.ToDisplayString(KeyFormat) + "?"))
                {
                    string nullableBody = _targetIsStruct ? fromBase : $"value is null ? null : {fromBase}";
                    w.Line($"""/// <summary>Converts to the inherited <see cref="{Cref(type)}"/>; <see langword="null"/> stays <see langword="null"/>.</summary>""");
                    w.Line($"public static implicit operator {type.ToDisplayString(KeyFormat)}?({TargetSelfName}{(_targetIsStruct ? "" : "?")} value) => {nullableBody};");
                    w.Line();
                }
            }
        }

        /// <summary>
        /// The conversions a base defines to other types (<c>Meters</c> to <c>double</c>), which C# only looks for in the type
        /// itself and its base classes. One that two bases have is left out.
        /// </summary>
        private void EmitConversionsOfBases(CodeWriter w, List<BaseInfo> bases, HashSet<string> taken)
        {
            foreach ((BaseInfo b, INamedTypeSymbol declaring, IMethodSymbol conversion) in ConversionsOfBases(bases, taken))
            {
                ITypeSymbol type = conversion.ReturnType;
                string source = _targetIsStruct || b.IsValueType ? $"value.{b.FieldName}" : $"(value?.{b.FieldName})";
                string body = $"({type.ToDisplayString(KeyFormat)})({declaring.ToDisplayString(KeyFormat)}){source}";
                bool isImplicit = conversion.Name == "op_Implicit";
                w.Line($"""/// <inheritdoc cref="{(conversion.GetDocumentationCommentId() ?? "")}"/>""");
                w.Line($"public static {(isImplicit ? "implicit" : "explicit")} operator {type.ToDisplayString(TypeFormat)}({TargetSelfName} value) => {body};");
                w.Line();

                // See EmitConversions: with two of them, a switch statement keeps switching on the type.
                if (isImplicit && IsSwitchGoverningCandidate(type) && taken.Add($"{type.ToDisplayString(KeyFormat)}?"))
                {
                    w.Line($"""/// <inheritdoc cref="{(conversion.GetDocumentationCommentId() ?? "")}"/>""");
                    w.Line($"public static implicit operator {type.ToDisplayString(KeyFormat)}?({TargetSelfName} value) => {body};");
                    w.Line();
                }
            }
        }

        private List<(BaseInfo Base, INamedTypeSymbol Declaring, IMethodSymbol Symbol)> ConversionsOfBases(List<BaseInfo> bases, HashSet<string> taken)
        {
            var found = new List<(BaseInfo Base, INamedTypeSymbol Declaring, IMethodSymbol Symbol)>();
            foreach (BaseInfo b in bases)
            {
                foreach ((INamedTypeSymbol declaring, IMethodSymbol conversion) in ConversionsOf(b.Type))
                {
                    // The compiler adds those of a base that uses multiple inheritance itself for its own bases.
                    ITypeSymbol result = conversion.ReturnType;
                    if (conversion.Parameters[0].Type.WithNullableAnnotation(NullableAnnotation.None).IsSameAs(declaring)
                        && !result.IsSameAs(declaring)
                        && result.TypeKind is not (TypeKind.Interface or TypeKind.Dynamic)
                        && result.SpecialType is not SpecialType.System_Object
                        // 'switch (x) { case Boat: }' would switch on the string (C# spec, "switch governing type").
                        && !(result.SpecialType == SpecialType.System_String && conversion.Name == "op_Implicit")
                        && !(result is INamedTypeSymbol named && (InheritsFrom(_target, named) || InheritsFrom(named, _target) || named.IsSameAs(_target)))
                        && !IsLessAccessible(result) && IsForwardable(result))
                    {
                        found.Add((b, declaring, conversion));
                    }
                }
            }

            return found.GroupBy(f => ConversionKey(f.Symbol.ReturnType))
                .Where(group => !taken.Contains(group.Key) && group.First() is var first && group.All(f => f.Base == first.Base || f.Symbol.IsSameAs(first.Symbol)))
                .Select(group => group.First())
                .ToList();
        }

        /// <summary>The conversions C# finds for a type, with those that its generated part will have.</summary>
        private List<(INamedTypeSymbol Declaring, IMethodSymbol Symbol)> ConversionsOf(INamedTypeSymbol type)
        {
            var result = new List<(INamedTypeSymbol Declaring, IMethodSymbol Symbol)>();
            for (INamedTypeSymbol? current = type; current is { SpecialType: SpecialType.None }; current = current.BaseType)
            {
                result.AddRange(UserConversions(current).Select(m => (current, m)));
                List<BaseInfo> bases = BasesToAskFor(current);
                if (bases.Count > 0)
                {
                    var taken = new HashSet<string>(UserConversions(current).Select(m => ConversionKey(m.ReturnType)), StringComparer.Ordinal);
                    result.AddRange(AskFor(current, nested => nested.ConversionsOfBases(bases, taken)).Select(c => (c.Declaring, c.Symbol)));
                }
            }

            return result;
        }

        /// <summary>The type as C# compares conversions: without the names in tuples. A nullable one ends with <c>?</c>.</summary>
        private string ConversionKey(ITypeSymbol type) => WithoutNames(type).ToDisplayString(KeyFormat);

        private static IEnumerable<IMethodSymbol> UserConversions(INamedTypeSymbol type) =>
            type.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Conversion);

        private static bool IsSwitchGoverningCandidate(ITypeSymbol type) =>
            type.TypeKind == TypeKind.Enum
            || type.SpecialType is SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16
                or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
                or SpecialType.System_Char or SpecialType.System_Boolean;
    }
}
