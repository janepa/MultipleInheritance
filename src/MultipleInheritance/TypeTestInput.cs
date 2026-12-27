using System.ComponentModel;

namespace MultipleInheritance;

/// <summary>
/// Used by the MultipleInheritance source rewriter; not meant to be written by hand.
/// </summary>
/// <remarks>
/// The C# compiler turns a <c>switch</c> or an <c>is … or …</c> into one decision tree and assumes
/// that a value which passed a type test for one class cannot also pass a test for an unrelated
/// class, so it removes such tests. With multiple inheritance that assumption is wrong. The rewriter
/// therefore gives every type test its own input (<c>{ Value: Car }</c>, <c>{ Next.Value: Boat }</c>,
/// …): the compiler sees different properties and keeps every test.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct TypeTestInput(object? value)
{
    /// <summary>The value being tested.</summary>
    public object? Value { get; } = value;

    /// <summary>The same input under a different name, so each type test is evaluated independently.</summary>
    public TypeTestInput Next => this;
}
