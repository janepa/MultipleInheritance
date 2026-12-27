namespace MultipleInheritance;

/// <summary>
/// The interfaces that <c>InheritanceRuntime</c> has a view for: a <c>List&lt;AmphibiousCar&gt;</c> can be used as an
/// <c>IEnumerable&lt;Boat&gt;</c>. Delegates work too. The compiler extension, the weaver and Rider's plugin all read this list.
/// </summary>
internal static class GenericViews
{
    public const string Namespace = "System.Collections.Generic";

    /// <param name="name">Without the number of type parameters: <c>IEnumerable</c>.</param>
    public static bool Includes(string name) =>
        name is "IEnumerable" or "IReadOnlyCollection" or "IReadOnlyList" or "IAsyncEnumerable" or "IComparer" or "IEqualityComparer";
}
