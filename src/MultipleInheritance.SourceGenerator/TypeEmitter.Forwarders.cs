using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.SourceGenerator;

/// <content>The members that call those of a base.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        private static bool IsSwitchGoverningCandidate(ITypeSymbol type) =>
            type.TypeKind == TypeKind.Enum
            || type.SpecialType is SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16
                or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
                or SpecialType.System_Char or SpecialType.System_Boolean;

        // Emitted after the type, one class per accessor of a member that the type cannot use directly.
        private readonly List<string> _accessors = [];

        /// <summary>
        /// What the <c>init</c> accessor of a forwarder does; null if the property has none, or none that can be reached.
        /// C# only lets an object's own initializer call an <c>init</c> accessor, so a class base needs an unsafe accessor.
        /// </summary>
        /// <param name="isTest">Only find out whether there is one, without writing the accessor.</param>
        /// <param name="receiver">The base, where it isn't <c>this.__base0</c>.</param>
        private string? InitStatement(Candidate candidate, IPropertySymbol property, bool isTest = false, string? receiver = null)
        {
            if (property.IsIndexer || Setter(property) is not { IsInitOnly: true } setter || !IsReachable(setter))
            {
                return null;
            }

            BaseInfo b = candidate.Base;
            receiver ??= $"this.{b.FieldName}";
            if (b.IsValueType)
            {
                return $$"""{{receiver}} = {{receiver}} with { {{Escape(property.Name)}} = value }""";
            }

            // The runtime looks for the accessor in exactly this type. In a file of its own scope: an unsafe accessor may
            // not be in a generic type, unless its type parameters are those of the type it reaches into.
            // That's a base class, if the property itself only overrides the 'get'.
            INamedTypeSymbol? generated = candidate.Forwarder ?? TypeThatForwards(b.Type, setter);
            INamedTypeSymbol declaring = generated ?? setter.ContainingType;
            if (!_compilation.IsSymbolAccessibleWithin(declaring, _compilation.Assembly)
                || !_compilation.IsSymbolAccessibleWithin(property.ContainingType, _compilation.Assembly))
            {
                return null;
            }

            INamedTypeSymbol definition = declaring.OriginalDefinition;
            List<ITypeParameterSymbol> parameters = Nesting(definition).SelectMany(t => t.TypeParameters).ToList();
            if (parameters.Select(p => p.Name).Distinct().Count() != parameters.Count)
            {
                return null;
            }

            if (isTest)
            {
                return "";
            }

            // The property as the definition declares it: 'T Value', where the base says 'int Value'.
            ITypeSymbol valueType = generated is null
                ? setter.OriginalDefinition.Parameters[0].Type
                : GeneratedForwarders(definition).FirstOrDefault(c => c.Symbol is IPropertySymbol && c.Name == candidate.Name)?.Symbol is IPropertySymbol p
                    ? p.Type
                    : property.Type;
            string name = "__InitAccessor" + _accessors.Count.ToString(CultureInfo.InvariantCulture);
            _accessors.Add(
                $"file static class {name}{TypeParameterList(parameters)}{Constraints(parameters)}\n"
                + "{\n"
                + $"    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = \"{setter.Name}\")]\n"
                + $"    public static extern void Set({definition.ToDisplayString(KeyFormat)} target, {valueType.ToDisplayString(TypeFormat)} value);\n"
                + "}");

            List<ITypeSymbol> arguments = Nesting(declaring).SelectMany(t => t.TypeArguments).ToList();
            return "global::" + name + TypeArgumentList(arguments)
                + ".Set(" + receiver + ", value)";
        }

        /// <summary>The type and those it is nested in, outermost first.</summary>
        private static IEnumerable<INamedTypeSymbol> Nesting(INamedTypeSymbol type) =>
            type.ContainingType is { } outer ? Nesting(outer).Append(type) : [type];

        /// <summary>A member that an abstract target leaves open: <c>public abstract double Area();</c></summary>
        private void EmitOpenMember(CodeWriter w, ISymbol member, string? indexerName, int priority)
        {
            string head = AccessText(OverrideAccessibility(member)!.Value) + " abstract ";
            w.Line($"""/// <inheritdoc cref="{(member.GetDocumentationCommentId() ?? "")}"/>""");
            EmitAttributes(w, member.GetAttributes().Where(IsObsoleteAttribute), null);
            EmitMetadataAttributes(w, member);
            EmitPriority(w, priority);
            switch (member)
            {
                case IMethodSymbol method:
                    w.Line($"{head}{RefReturnModifier(method.RefKind)}{TypeText(method.ReturnType)} {Escape(method.Name)}{TypeParameterList(method.TypeParameters)}"
                        + "(" + string.Join(", ", method.Parameters.Select(FormatParameter)) + ")" + Constraints(method.TypeParameters) + ";");
                    break;

                case IPropertySymbol property:
                    if (indexerName is not null)
                    {
                        w.Line($"[global::System.Runtime.CompilerServices.IndexerName({SymbolDisplay.FormatLiteral(indexerName, quote: true)})]");
                    }

                    w.Line($"{head}{RefReturnModifier(property.RefKind)}{property.Type.ToDisplayString(TypeFormat)} "
                        + (property.IsIndexer ? $"this[{string.Join(", ", property.Parameters.Select(FormatParameter))}]" : Escape(property.Name)) + " { "
                        + (Getter(property) is { } getter ? AccessorModifier(property, getter) + "get; " : "")
                        + (Setter(property) is { } setter ? AccessorModifier(property, setter) + (setter.IsInitOnly ? "init; " : "set; ") : "") + "}");
                    break;

                case IEventSymbol @event:
                    w.Line($"{head}event {@event.Type.ToDisplayString(TypeFormat)} {Escape(@event.Name)};");
                    break;
            }

            w.Line();
        }

        private void EmitForwarder(CodeWriter w, Candidate candidate, string? indexerName)
        {
            if (candidate.IsLeftOpen)
            {
                EmitOpenMember(w, candidate.Symbol, indexerName, candidate.Priority);
                return;
            }

            BaseInfo b = candidate.Base;
            ISymbol member = candidate.Symbol;
            string @static = member.IsStatic ? "static " : "";
            string receiver = member.IsStatic ? member.ContainingType.ToDisplayString(KeyFormat) : $"this.{b.FieldName}";
            string doc = $"""/// <inheritdoc cref="{(member.GetDocumentationCommentId() ?? "")}"/>""";

            // A virtual one is what the base calls when it isn't overridden further, so it calls the base's own implementation.
            string? subclass = !candidate.IsVirtual ? null
                : b.IsAlwaysSubclass ? $"(({b.OverridesName}){receiver})"
                : $"this.{b.SubclassName}";
            @static += candidate.IsVirtual ? "virtual " : "";

            switch (member)
            {
                case IMethodSymbol method:
                {
                    string access = AccessFor(method, method.Parameters.Select(p => p.Type).Append(method.ReturnType));
                    string typeParameters = TypeParameterList(method.TypeParameters);
                    string arguments = string.Join(", ", method.Parameters.Select(p => FormatArgument(p)));
                    w.Line(doc);
                    EmitAttributes(w, method.GetAttributes(), null);
                    EmitMetadataAttributes(w, method);
                    EmitPermissions(w, b, method);
                    EmitAttributes(w, method.GetReturnTypeAttributes(), "return: ");
                    EmitPriority(w, candidate.Priority);
                    w.Line($"{access} {@static}{ReadOnlyModifier(b, method)}{RefReturnModifier(method.RefKind)}{TypeText(method.ReturnType)} "
                        + Escape(method.Name) + typeParameters
                        + "(" + string.Join(", ", method.Parameters.Select(FormatParameter)) + ")"
                        + Constraints(method.TypeParameters));
                    EmitCall(w, candidate, method, subclass, $"{BaseCallName(method)}{typeParameters}({arguments})",
                        Reach(candidate, method, receiver, $"{receiver}.{Escape(method.Name)}{typeParameters}({arguments})", arguments, typeParameters));
                    break;
                }

                case IPropertySymbol property:
                {
                    string access = AccessFor(property, property.Parameters.Select(p => p.Type).Append(property.Type));
                    string name = property.IsIndexer
                        ? $"this[{string.Join(", ", property.Parameters.Select(FormatParameter))}]"
                        : Escape(property.Name);
                    string arguments = string.Join(", ", property.Parameters.Select(p => FormatArgument(p)));
                    string target = property.IsIndexer ? $"{receiver}[{arguments}]" : $"{receiver}.{Escape(property.Name)}";
                    w.Line(doc);
                    if (indexerName is not null)
                    {
                        w.Line($"[global::System.Runtime.CompilerServices.IndexerName({SymbolDisplay.FormatLiteral(indexerName, quote: true)})]");
                    }

                    EmitAttributes(w, property.GetAttributes(), null);
                    EmitMetadataAttributes(w, property);
                    EmitPriority(w, candidate.Priority);
                    string head = $"{access} {@static}";
                    string type = RefReturnModifier(property.RefKind) + property.Type.ToDisplayString(TypeFormat);
                    IMethodSymbol? getter = Getter(property) is { } g && IsReachable(g) ? g : null;
                    IMethodSymbol? setter = Setter(property) is { IsInitOnly: false } s && IsReachable(s)
                        && (property.IsStatic || (!(b.IsValueType && _targetIsReadOnly) && !candidate.GetOnly))
                            ? s
                            : null;
                    string get = getter is null ? "" : BaseGet(candidate, property, subclass, arguments, Reach(candidate, getter, receiver, target, arguments));
                    if (property.RefKind != RefKind.None)
                    {
                        w.Line($"{head}{type} {name} => {get};");
                        break;
                    }

                    if (getter is not null && InitStatement(candidate, property) is { } initialize)
                    {
                        w.Line($"{head}{type} {name}");
                        w.Open();
                        EmitAttributes(w, getter.GetAttributes().Where(IsObsoleteAttribute), null);
                        w.Line($"{ForwardedAccessorModifier(getter, access)}{ReadOnlyModifier(b, getter)}get => {get};");
                        EmitAttributes(w, Setter(property)!.GetAttributes().Where(IsObsoleteAttribute), null);
                        w.Line($"{ForwardedAccessorModifier(Setter(property)!, access)}init => {initialize};");
                        w.Close();
                        break;
                    }

                    if (getter is not null && setter is null && !IsObsolete(getter))
                    {
                        w.Line($"{head}{ReadOnlyModifier(b, getter)}{type} {name} => {get};");
                        break;
                    }

                    w.Line($"{head}{type} {name}");
                    w.Open();
                    if (getter is not null)
                    {
                        EmitAttributes(w, getter.GetAttributes().Where(IsObsoleteAttribute), null);
                        w.Line($"{(setter is null ? "" : ForwardedAccessorModifier(getter, access))}{ReadOnlyModifier(b, getter)}get => {get};");
                    }

                    if (setter is not null)
                    {
                        EmitAttributes(w, setter.GetAttributes().Where(IsObsoleteAttribute), null);
                        string values = $"{arguments}{(arguments.Length == 0 ? "" : ", ")}value";
                        w.Line((getter is null ? "" : ForwardedAccessorModifier(setter, access))
                            + BaseSet(candidate, property, subclass, values, Reach(candidate, setter, receiver, $"{target} = value", values)));
                    }

                    w.Close();
                    break;
                }

                case IFieldSymbol { IsConst: true } constant:
                {
                    w.Line(doc);
                    EmitAttributes(w, constant.GetAttributes().Where(IsObsoleteAttribute), null);
                    w.Line(AccessFor(constant, [constant.Type]) + " const " + constant.Type.ToDisplayString(KeyFormat) + " " + Escape(constant.Name) + " = "
                        + (IsDirect(constant) ? $"{receiver}.{Escape(constant.Name)}" : FormatDefaultValue(constant.Type, constant.ConstantValue)) + ";");
                    break;
                }

                case IFieldSymbol field:
                {
                    string access = AccessFor(field, [field.Type]);
                    string target = Reach(candidate, field, receiver, $"{receiver}.{Escape(field.Name)}", "");
                    bool canSet = !field.IsReadOnly && (field.IsStatic || (!(b.IsValueType && _targetIsReadOnly) && !candidate.GetOnly));
                    string readOnly = field.IsStatic ? "" : ReadOnlyModifier(b, true);
                    w.Line(doc);
                    EmitAttributes(w, field.GetAttributes().Where(IsObsoleteAttribute), null);
                    EmitMetadataAttributes(w, field);
                    if (!canSet)
                    {
                        w.Line($"{access} {@static}{readOnly}{field.Type.ToDisplayString(TypeFormat)} {Escape(field.Name)} => {target};");
                        break;
                    }

                    w.Line($"{access} {@static}{field.Type.ToDisplayString(TypeFormat)} {Escape(field.Name)}");
                    w.Open();
                    w.Line($"{readOnly}get => {target};");
                    w.Line($"set => {target} = value;");

                    w.Close();
                    break;
                }

                case IEventSymbol @event:
                {
                    string target = $"{receiver}.{Escape(@event.Name)}";
                    w.Line(doc);
                    EmitAttributes(w, @event.GetAttributes().Where(IsObsoleteAttribute), null);
                    w.Line(AccessFor(@event, [@event.Type]) + " " + @static + "event " + @event.Type.ToDisplayString(TypeFormat) + " " + Escape(@event.Name));
                    w.Open();
                    EmitEventAccessors(
                        w, b, @event, implements: null,
                        AccessorBody(candidate, subclass, BaseAdderName(@event) + "(value)", Reach(candidate, @event.AddMethod!, receiver, $"{target} += value", "value")),
                        AccessorBody(candidate, subclass, BaseRemoverName(@event) + "(value)", Reach(candidate, @event.RemoveMethod!, receiver, $"{target} -= value", "value")));
                    w.Close();
                    break;
                }
            }

            w.Line();
        }

        /// <summary>
        /// The code that reaches a member of a base: <paramref name="direct"/>, or for a protected one, which only a real
        /// subclass can use, an accessor that the runtime binds to it (<c>[UnsafeAccessor]</c>, no reflection). The same for
        /// one that C# wouldn't call, because it finds another overload first.
        /// </summary>
        /// <param name="field">The embedded base: <c>this.__base0</c>.</param>
        private string Reach(Candidate candidate, ISymbol member, string field, string direct, string arguments, string typeArguments = "")
        {
            if (IsDirect(member) && !(IsBehindOverload(candidate.Symbol, candidate.Base) && CanUseAccessor(member)))
            {
                return direct;
            }

            // A base that has the member from a base of its own holds the object that has it.
            string receiver = member.IsStatic ? "null!"
                : candidate.Forwarder is null && TypeThatForwards(candidate.Base.Type, member) is null ? field
                : $"{RuntimeName}.GetBase<{member.ContainingType.ToDisplayString(KeyFormat)}>({field})";
            return $"{Accessor(member)}{typeArguments}({receiver}{(arguments.Length == 0 ? "" : ", ")}{arguments})";
        }

        /// <summary>
        /// The class, <paramref name="type"/> or a base class of it, whose generated part has the member; null if the member is
        /// declared by one of them. An override of only the <c>get</c> leads to such a <c>set</c>.
        /// </summary>
        private INamedTypeSymbol? TypeThatForwards(INamedTypeSymbol type, ISymbol member) =>
            type.SelfAndBaseTypes.Any(t => t.IsSameAs(member.ContainingType)) ? null
                : type.BaseTypes.FirstOrDefault(t => EmbeddedBases(t).Any(b => b.SelfAndBaseTypes.Any(x => x.IsSameAs(member.ContainingType)) || TypeThatForwards(b, member) is not null));

        private static string TypeArgumentList(List<ITypeSymbol> arguments) =>
            arguments.Count == 0 ? "" : $"<{string.Join(", ", arguments.Select(a => a.ToDisplayString(KeyFormat)))}>";

        /// <summary>Whether code outside the base's subclasses can use the member.</summary>
        private bool IsDirect(ISymbol member) => OverrideAccessibility(member) is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal;

        /// <summary>
        /// Whether a forwarder can use the member: directly, or through an accessor. That one is in a class of its own
        /// outside all types, so it must be able to name every type the member mentions.
        /// </summary>
        private bool IsReachable(ISymbol member) => IsDirect(member) || CanUseAccessor(member);

        private bool CanUseAccessor(ISymbol member)
        {
            List<string> parameters = Nesting(member.ContainingType.OriginalDefinition).SelectMany(t => t.TypeParameters).Select(p => p.Name).ToList();
            IEnumerable<ITypeSymbol> types = member switch
            {
                IMethodSymbol m => m.Parameters.Select(p => p.Type).Append(m.ReturnType).Concat(m.TypeParameters.SelectMany(t => t.ConstraintTypes)),
                IPropertySymbol p => p.Parameters.Select(x => x.Type).Append(p.Type),
                IFieldSymbol f => [f.Type],
                IEventSymbol e => [e.Type],
                _ => [],
            };
            return OverrideAccessibility(member) is not null
                && !member.ContainingType.IsValueType
                && parameters.Distinct().Count() == parameters.Count
                && types.Append(member.ContainingType).All(t => _compilation.IsSymbolAccessibleWithin(t, _compilation.Assembly));
        }

        /// <summary>Generates the accessor for a method or field and returns its name: <c>global::__Accessor0&lt;int&gt;.Reach</c>.</summary>
        private string Accessor(ISymbol member)
        {
            // An unsafe accessor may not be in a generic type, unless its type parameters are those of the type it reaches into.
            ISymbol definition = member.OriginalDefinition;
            INamedTypeSymbol declaring = definition.ContainingType;
            List<ITypeParameterSymbol> parameters = Nesting(declaring).SelectMany(t => t.TypeParameters).ToList();
            string name = "__Accessor" + _accessors.Count.ToString(CultureInfo.InvariantCulture);
            string kind = (member.IsStatic ? "Static" : "") + (member is IFieldSymbol ? "Field" : "Method");
            string target = $"({declaring.ToDisplayString(KeyFormat)} __target";

            // It repeats the member as declared, not as the forwarder names things.
            Dictionary<string, string>? renamed = _renamed;
            _renamed = null;
            string signature = definition switch
            {
                IMethodSymbol m => $"{RefReturnModifier(m.RefKind)}{TypeText(m.ReturnType)} Reach{TypeParameterList(m.TypeParameters)}{target}"
                    + string.Concat(m.Parameters.Select(p => ", " + CreatingParameter(p))) + ")" + Constraints(m.TypeParameters),
                IFieldSymbol f => $"ref {TypeText(f.Type)} Reach{target})",
                _ => throw new InvalidOperationException(),
            };
            _accessors.Add(
                $"file static {(AllowsUnsafe ? "unsafe " : "")}class {name}{TypeParameterList(parameters)}{Constraints(parameters)}\n"
                + "{\n"
                + $"    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.{kind}, Name = \"{definition.MetadataName}\")]\n"
                + $"    public static extern {signature};\n"
                + "}");
            _renamed = renamed;

            List<ITypeSymbol> arguments = Nesting(member.ContainingType).SelectMany(t => t.TypeArguments).ToList();
            return "global::" + name + TypeArgumentList(arguments) + ".Reach";
        }
    }
}
