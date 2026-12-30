using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using static MultipleInheritance.Signatures;

namespace MultipleInheritance.SourceGenerator;

/// <content>Events of embedded bases that have to come from the target.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        private const string EventsName = "__Events";

        /// <summary>The events that go through an <c>EventRelay</c>, in the order of their names.</summary>
        private readonly List<(BaseInfo Base, ISymbol Event, string Declaration)> _relays = [];

        /// <param name="implements">The member of an interface that is implemented explicitly.</param>
        /// <param name="add">The statement that adds <c>value</c> to the event of the base.</param>
        private void EmitEventAccessors(CodeWriter w, BaseInfo b, IEventSymbol @event, IEventSymbol? implements, string add, string remove)
        {
            if (!NeedsSender(b, @event, implements))
            {
                w.Line(Accessor("add", add));
                w.Line(Accessor("remove", remove));
                return;
            }

            // 'base.PropertyChanged += …' and the forwarder reach the same event.
            int index = _relays.FindIndex(r => r.Base == b && r.Event.IsSameAs(@event));
            if (index < 0)
            {
                string type = $"global::MultipleInheritance.EventRelay<{@event.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(KeyFormat)}>";
                index = _relays.Count;
                _relays.Add((b, @event, $"internal static readonly {type} E{index.ToString(CultureInfo.InvariantCulture)} = new("
                    + $"static handlers => (sender, e) => handlers.Handlers?.Invoke(handlers.Sender(sender)!, e), {OnTarget(add)}, {OnTarget(remove)});"));
            }

            string relay = $"{EventsName}.E{index.ToString(CultureInfo.InvariantCulture)}";
            w.Line($"add => {relay}.Add(this, value);");
            w.Line($"remove => {relay}.Remove(this, value);");

            // The same outside the object, where it isn't 'this'.
            string OnTarget(string statement) =>
                $"static (owner, value) => {{ var __self = ({TargetSelfName})owner; "
                + statement.Replace($"(({TargetSelfName})this).", "__self.").Replace("this.__", "__self.__") + " }";
        }

        /// <summary>
        /// Whether somebody who listens to the event may look for the object by the <c>sender</c>: the events with which
        /// .NET's own interfaces report changes, <c>PropertyChanged</c> and the like. Any other event stays the one of the
        /// base, where <c>sender is AmphibiousCar</c> is true as well.
        /// </summary>
        private bool NeedsSender(BaseInfo b, IEventSymbol @event, IEventSymbol? implements) =>
            !_targetIsStruct && !b.IsValueType && !b.IsSharedDefault && !@event.IsStatic
            && @event.Type is INamedTypeSymbol { DelegateInvokeMethod: { ReturnsVoid: true, Parameters: { Length: 2 } parameters } }
            && parameters[0].Type.SpecialType == SpecialType.System_Object && parameters.All(p => p.RefKind == RefKind.None)
            && (implements is not null ? ReportsChanges(implements.ContainingType)
                : @event.ContainingType.AllInterfaces.Where(ReportsChanges).SelectMany(i => i.GetMembers(@event.Name)).OfType<IEventSymbol>().Any(e => TypeKey(e.Type) == TypeKey(@event.Type)));

        private static bool ReportsChanges(INamedTypeSymbol type) =>
            type.ContainingNamespace.ToDisplayString() is "System.ComponentModel" or "System.Collections.Specialized";

        /// <summary>Has a copy of the object, whose base is a copy too, call the handlers itself.</summary>
        private IEnumerable<string> CopyRelays(BaseInfo b) =>
            _relays.Select((r, i) => (r.Base, Name: $"{EventsName}.E{i.ToString(CultureInfo.InvariantCulture)}")).Where(r => r.Base == b).Select(r => $"{r.Name}.Copy(original, this);");

        private void EmitRelays(CodeWriter w)
        {
            if (_relays.Count == 0)
            {
                return;
            }

            // A class of its own, so that they exist before any static field of the target needs one.
            w.Line("private static class " + EventsName);
            w.Open();
            foreach ((_, _, string declaration) in _relays)
            {
                w.Line(declaration);
            }

            w.Close();
            w.Line();
        }
    }
}
