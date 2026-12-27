using System;
using System.Collections.Generic;

namespace ShippingCompany.Core;

public static class Loading
{
    public static T Deepen<T>(this T vessel, double by = 1) where T : Vessel
    {
        vessel.Draft += by;
        return vessel;
    }

    public static T Build<T>(string name) where T : Vessel, IBuildable<T> => T.Build(name).Deepen();

    public static string Origin<T>() where T : IBuildable<T> => T.Motto;

    /// <summary>Calls code with a constraint that this method doesn't have itself.</summary>
    public static string LabelOf<T>(T vessel) where T : Boat
    {
        return Show(vessel) + Local(vessel);

        static string Show<TNamed>(TNamed named) where TNamed : INamed => named.Label;

        static string Local<TOther>(TOther other) where TOther : T => $"{other.Name.Length}";
    }

    public static TResult Handle<T, TResult>(T vessel, Handler<T, TResult> handler) where T : Vessel => handler(vessel);

    public static double Deepest<T>(params ReadOnlySpan<T> vessels) where T : Vessel
    {
        double deepest = 0;
        foreach (T vessel in vessels)
        {
            deepest = Math.Max(deepest, vessel.Draft);
        }

        return deepest;
    }

    public static IEnumerable<Vessel> Both<T, TOther>(IEnumerable<T> first, IEnumerable<TOther> second)
        where T : Vessel
        where TOther : T
    {
        foreach (T vessel in first)
        {
            yield return vessel;
        }

        foreach (T vessel in second)
        {
            yield return vessel;
        }
    }

    extension<T>(T vessel) where T : Vessel
    {
        public string Tag => $"{vessel.Kind[0]}{vessel.Crew}";

        public T Crewed(int crew)
        {
            vessel.Crew = crew;
            return vessel;
        }
    }

    extension(Vessel vessel)
    {
        public char this[bool first] => first ? vessel.Name[0] : vessel.Name[^1];

        public static Vessel Smaller(Vessel a, Vessel b) => a < b ? a : b;
    }
}
