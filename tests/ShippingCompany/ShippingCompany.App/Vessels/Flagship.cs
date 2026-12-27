using System;
using ShippingCompany.Core;

namespace ShippingCompany.App;

public class Flagship : PolarTug
{
    protected sealed override void OnLogged(LogEventArgs e)
    {
        Signals += e.Text.Length;
        base.OnLogged(e);
    }

    public int Signals { get; private set; }

    public override string this[string text, params ReadOnlySpan<int> decks] => base[text.ToUpperInvariant(), decks].Replace("-", "");

    public override string Rescued => "flagship " + base.Rescued;
}
