using System;
using System.ComponentModel;

namespace MultipleInheritance;

/// <summary>
/// Used by the MultipleInheritance source generator; not meant to be written by hand. Marks a generated member that should
/// have an attribute of the base's member that C# can't repeat, because it mentions an internal type of another project:
/// <c>[JsonConverter(typeof(InternalConverter))]</c>. The IL weaver adds the attribute and removes this one.
/// </summary>
/// <param name="declaringType">The type that declares the base's member.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property)]
public sealed class RepeatAttributesAttribute(Type declaringType) : Attribute
{
    /// <summary>The type that declares the base's member.</summary>
    public Type DeclaringType { get; } = declaringType;
}
