using System;
using System.ComponentModel;

namespace MultipleInheritance;

/// <summary>
/// Used by the MultipleInheritance source generator; not meant to be written by hand. Marks a parameter of a generated
/// constructor that becomes an embedded base, so that <c>: this(new Boat("Anna"))</c> creates a boat with the overrides.
/// </summary>
/// <param name="index">Which of the type's embedded bases it is.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class EmbeddedBaseAttribute(int index) : Attribute
{
    /// <summary>Which of the type's embedded bases it is.</summary>
    public int Index { get; } = index;
}
