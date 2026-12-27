using System;
using System.Collections.Generic;

namespace ShippingCompany.Core;

public partial class WorkBoat : object, MotorBoat
{
    protected readonly Stack<string> Tools = new(["rope", "hook"]);

    public sealed override int HorsePower { get => base.HorsePower * 2; set => base.HorsePower = value; }

    public override string Kind => "work " + base.Kind;

    public override void Move(double miles, string by)
    {
        using IDisposable _ = new Scope(this, "engine");
        base.Move(miles + 0.5, by + "+");
    }

    public override WorkBoat Copy() => new() { Name = Name, Draft = Draft };

    public override string this[string text, params ReadOnlySpan<int> decks] => "[" + base[text, decks] + "]";

    public string? NextTool() => Tools.TryPop(out string? tool) ? tool : null;

    public readonly ref struct Lock(WorkBoat boat)
    {
        public string Text => "lock of " + boat.Name;

        public void Dispose() => boat.Log("unlocked");
    }

    private sealed class Scope : IDisposable
    {
        private readonly WorkBoat _boat;
        private readonly string _what;

        public Scope(WorkBoat boat, string what)
        {
            (_boat, _what) = (boat, what);
            boat.Log(what + " on");
        }

        public void Dispose() => _boat.Log(_what + " off");
    }
}
