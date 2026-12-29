using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace MultipleInheritance.SourceGenerator;

/// <content>What <c>base.</c> reaches.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        /// <summary>
        /// The interface that <c>base.Member(…)</c> in the target binds to (through the compiler extension), whose default
        /// methods call the base's own implementations.
        /// </summary>
        private void EmitBaseCalls(CodeWriter w, BaseInfo b)
        {
            string self = TargetSelfName;
            string field = $"(({self})this).{b.FieldName}";
            string subclass = b.IsAlwaysSubclass ? $"(({b.OverridesName}){field})" : $"(({self})this).{b.SubclassName}";
            w.Line($"""/// <summary>What <c>base.</c> reaches for the members of <see cref="{Cref(b.Type)}"/> that <see cref="{Cref(_target)}"/> overrides or hides. Used by the compiler; not meant to be called.</summary>""");
            w.Line(EditorHidden);
            w.Line($"private interface {b.BaseCallsName}");
            w.Open();
            Dictionary<ISymbol, int> priorities = RankBaseCalls(b);
            int PriorityOf(ISymbol member) => priorities.TryGetValue(member, out int priority) ? priority : 0;
            foreach (OverrideInfo o in b.Overrides.Where(o => !o.Inherited.IsAbstract))
            {
                using (Renaming(o.Inherited))
                {
                    if (b.IsAlwaysSubclass)
                    {
                        EmitPriority(w, PriorityOf(o.Inherited));
                        EmitBaseCall(w, b, o, subclass);
                    }
                    else if (b.Members.FirstOrDefault(c => c.Symbol.IsSameAs(o.Inherited)) is { } candidate)
                    {
                        EmitPriority(w, PriorityOf(o.Inherited));
                        EmitHiddenBaseCall(w, candidate, field, subclass, InitOnlySetter(o));
                    }
                }
            }

            foreach (Candidate hidden in b.HiddenMembers)
            {
                using (Renaming(hidden.Symbol))
                {
                    // A plain call to a virtual one would end up in the override of a derived class.
                    bool isVirtual = b.VirtualForwarders.Any(c => c.Symbol.IsSameAs(hidden.Symbol));
                    EmitPriority(w, PriorityOf(hidden.Symbol));
                    EmitHiddenBaseCall(w, hidden, field, isVirtual ? subclass : null);
                }
            }

            w.Close();
            w.Line();
            foreach (OverrideInfo o in b.Overrides.Where(o => o.Inherited is IMethodSymbol { IsAbstract: false } method && method.TypeParameters.Any(t => HasTwoClassConstraints(Constrained(t)))))
            {
                using (Renaming(o.Inherited))
                {
                    EmitUnusedBaseCall(w, b, (IMethodSymbol)o.Inherited);
                }
            }
        }

        /// <summary>
        /// The interface can't repeat the constraints of the target's override exactly, so C# mustn't take that one as its
        /// implementation (CS0425). It takes this one, which nothing calls: <c>base.Member(…)</c> runs the interface's own code.
        /// </summary>
        private void EmitUnusedBaseCall(CodeWriter w, BaseInfo b, IMethodSymbol method)
        {
            w.Line(MethodSignature(method, $"{b.BaseCallsName}.{Escape(method.Name)}") + OverrideConstraints(method.TypeParameters));
            w.Line("    => throw new global::System.NotSupportedException();");
            w.Line();
        }

        /// <summary>A member of the interface for one that the target overrides: calls the base's own implementation in the subclass.</summary>
        private void EmitBaseCall(CodeWriter w, BaseInfo b, OverrideInfo o, string subclass)
        {
            switch (o.Inherited)
            {
                case IMethodSymbol method:
                {
                    string typeParameters = TypeParameterList(method.TypeParameters);
                    w.Line(MethodSignature(method, Escape(method.Name)) + Constraints(method.TypeParameters));
                    w.Line($"    => {RefReturnPrefix(method.RefKind)}{subclass}.{BaseCallName(method)}{typeParameters}({ArgumentList(method.Parameters)});");
                    break;
                }

                case IPropertySymbol { IsIndexer: true } indexer:
                {
                    string arguments = ArgumentList(indexer.Parameters);
                    w.Line($"{RefReturnModifier(indexer.RefKind)}{indexer.Type.ToDisplayString(TypeFormat)} {PropertyName(indexer)}");
                    w.Open();
                    if (CallableGetter(indexer) is not null)
                    {
                        w.Line($"get => {RefReturnPrefix(indexer.RefKind)}{subclass}.{BaseGetterName}({arguments});");
                    }

                    if (CallableSetter(indexer) is not null)
                    {
                        w.Line($"set => {subclass}.{BaseSetterName}({arguments}{(arguments.Length == 0 ? "" : ", ")}value);");
                    }

                    w.Close();
                    break;
                }

                case IPropertySymbol property:
                {
                    w.Line($"{RefReturnModifier(property.RefKind)}{property.Type.ToDisplayString(TypeFormat)} {Escape(property.Name)}");
                    w.Open();
                    if (CallableGetter(property) is not null)
                    {
                        w.Line($"get => {RefReturnPrefix(property.RefKind)}{subclass}.{BaseCallName(property)};");
                    }

                    if (CallableSetter(property) is not null)
                    {
                        w.Line($"set => {subclass}.{BaseCallName(property)} = value;");
                    }

                    if (InitOnlySetter(o) is { IsAbstract: false })
                    {
                        w.Line($"init => {b.OverridesName}.{BaseInitializerName(property)}({subclass}, value);");
                    }

                    w.Close();
                    break;
                }

                case IEventSymbol @event:
                {
                    w.Line($"event {@event.Type.ToDisplayString(TypeFormat)} {Escape(@event.Name)}");
                    w.Open();
                    EmitEventAccessors(w, b, @event, implements: null, $"{subclass}.{BaseAdderName(@event)}(value);", $"{subclass}.{BaseRemoverName(@event)}(value);");
                    w.Close();
                    break;
                }
            }
        }

        /// <summary>
        /// The same where the base may not be the subclass, because the target doesn't override the member or the base can be
        /// passed in: a call to the base as it is. <c>sealed</c>, so that the target's member of that name doesn't implement
        /// it (and gets no warnings about it).
        /// </summary>
        /// <param name="subclass">For a member that derived classes can override: the base as the generated subclass.</param>
        /// <param name="initializer">The <c>init</c> accessor that the target overrides, if there is one.</param>
        private void EmitHiddenBaseCall(CodeWriter w, Candidate candidate, string field, string? subclass, IMethodSymbol? initializer = null)
        {
            switch (candidate.Symbol)
            {
                case IMethodSymbol method:
                {
                    string typeParameters = TypeParameterList(method.TypeParameters);
                    string arguments = ArgumentList(method.Parameters);
                    w.Line($"sealed {MethodSignature(method, Escape(method.Name))}{Constraints(method.TypeParameters)}");
                    EmitCall(w, candidate, method, subclass, $"{BaseCallName(method)}{typeParameters}({arguments})",
                        Reach(candidate, method, field, $"{field}.{Escape(method.Name)}{typeParameters}({arguments})", arguments, typeParameters));
                    break;
                }

                case IPropertySymbol property:
                {
                    string arguments = ArgumentList(property.Parameters);
                    string target = field + (property.IsIndexer ? $"[{arguments}]" : "." + Escape(property.Name));
                    IMethodSymbol? getter = Getter(property) is { } g && IsReachable(g) ? g : null;
                    IMethodSymbol? setter = Setter(property) is { IsInitOnly: false } s && IsReachable(s) && !candidate.GetOnly ? s : null;
                    w.Line($"sealed {RefReturnModifier(property.RefKind)}{property.Type.ToDisplayString(TypeFormat)} {PropertyName(property)}");
                    w.Open();
                    if (getter is not null)
                    {
                        w.Line("get => " + BaseGet(candidate, property, subclass, arguments, Reach(candidate, getter, field, target, arguments)) + ";");
                    }

                    if (setter is not null)
                    {
                        string values = $"{arguments}{(arguments.Length == 0 ? "" : ", ")}value";
                        w.Line(BaseSet(candidate, property, subclass, values, Reach(candidate, setter, field, $"{target} = value", values)));
                    }

                    if (initializer is not null)
                    {
                        w.Line($$"""init { if ({{subclass}} is { } __subclass) { {{candidate.Base.OverridesName}}.{{BaseInitializerName(property)}}(__subclass, value); } else { """
                            + (InitStatement(candidate, property, receiver: field) ?? "throw new global::System.NotSupportedException()") + "; } }");
                    }

                    w.Close();
                    break;
                }

                case IFieldSymbol member:
                {
                    string target = Reach(candidate, member, field, $"{field}.{Escape(member.Name)}", "");
                    w.Line($"sealed {member.Type.ToDisplayString(TypeFormat)} {Escape(member.Name)}");
                    w.Open();
                    w.Line($"get => {target};");
                    if (!member.IsReadOnly && !candidate.GetOnly)
                    {
                        w.Line($"set => {target} = value;");
                    }

                    w.Close();
                    break;
                }

                case IEventSymbol @event:
                {
                    string target = $"{field}.{Escape(@event.Name)}";
                    w.Line($"sealed event {@event.Type.ToDisplayString(TypeFormat)} {Escape(@event.Name)}");
                    w.Open();
                    EmitEventAccessors(
                        w, candidate.Base, @event, implements: null,
                        AccessorBody(candidate, subclass, BaseAdderName(@event) + "(value)", Reach(candidate, @event.AddMethod!, field, $"{target} += value", "value")),
                        AccessorBody(candidate, subclass, BaseRemoverName(@event) + "(value)", Reach(candidate, @event.RemoveMethod!, field, $"{target} -= value", "value")));
                    w.Close();
                    break;
                }
            }
        }

        // A member that derived classes can override is called on the subclass without its own dispatch. A base that isn't the
        // subclass (in an object of the target itself, or passed in) is called as usual.

        /// <summary>The body of a method that calls the base's own implementation.</summary>
        private static void EmitCall(CodeWriter w, Candidate candidate, IMethodSymbol method, string? subclass, string own, string plain)
        {
            string prefix = RefReturnPrefix(method.RefKind);
            if (subclass is null || candidate.Base.IsAlwaysSubclass)
            {
                w.Line($"    => {prefix}" + (subclass is null ? plain : $"{subclass}.{own}") + ";");
                return;
            }

            w.Open();
            w.Line($$"""if ({{subclass}} is { } __subclass)""");
            w.Open();
            w.Line((method.ReturnsVoid ? "" : $"return {prefix}") + "__subclass." + own + ";");
            if (method.ReturnsVoid)
            {
                w.Line("return;");
            }

            w.Close();
            w.Line();
            w.Line((method.ReturnsVoid ? "" : $"return {prefix}") + plain + ";");
            w.Close();
        }

        private static string BaseGet(Candidate candidate, IPropertySymbol property, string? subclass, string arguments, string plain)
        {
            string prefix = RefReturnPrefix(property.RefKind);
            string own = property.IsIndexer ? $"{BaseGetterName}({arguments})" : BaseCallName(property);
            return prefix + (subclass is null ? plain
                : candidate.Base.IsAlwaysSubclass ? $"{subclass}.{own}"
                : $$"""({{subclass}} is { } __subclass ? {{prefix}}__subclass.{{own}} : {{prefix}}{{plain}})""");
        }

        private static string BaseSet(Candidate candidate, IPropertySymbol property, string? subclass, string values, string plain) =>
            Accessor("set", AccessorBody(candidate, subclass, property.IsIndexer ? $"{BaseSetterName}({values})" : BaseCallName(property) + " = value", plain));

        /// <summary>The statement of an accessor that returns nothing.</summary>
        private static string AccessorBody(Candidate candidate, string? subclass, string own, string plain) =>
            subclass is null ? $"{plain};"
            : candidate.Base.IsAlwaysSubclass ? $"{subclass}.{own};"
            : $$"""if ({{subclass}} is { } __subclass) { __subclass.{{own}}; } else { {{plain}}; }""";

        private static string Accessor(string accessor, string body) =>
            body.StartsWith("if (", StringComparison.Ordinal) ? $$"""{{accessor}} { {{body}} }""" : $"{accessor} => {body}";

        private static string BaseCallName(ISymbol member) => SharedNames.BaseCallPrefix + member.Name;

        private const string BaseGetterName = SharedNames.BaseCallPrefix + "get_Item";

        private const string BaseSetterName = SharedNames.BaseCallPrefix + "set_Item";

        private static string BaseAdderName(IEventSymbol @event) => $"{SharedNames.BaseCallPrefix}add_{@event.Name}";

        private static string BaseRemoverName(IEventSymbol @event) => $"{SharedNames.BaseCallPrefix}remove_{@event.Name}";
    }
}
