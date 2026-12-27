using System.ComponentModel;

namespace MultipleInheritance.Rewriting;

/// <summary>
/// Used by the MultipleInheritance source rewriter inside property sub-patterns
/// (<c>{ Vehicle: { __TypeTests.Value: Boat } or { __TypeTests.Next.Value: Car } }</c>),
/// where there is no expression to wrap in a <see cref="TypeTestInput"/>. Not meant to be written by hand.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class TypeTestInputExtensions
{
    extension(object? value)
    {
        /// <summary>The value as a <see cref="TypeTestInput"/>.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public TypeTestInput __TypeTests => new(value);
    }
}
