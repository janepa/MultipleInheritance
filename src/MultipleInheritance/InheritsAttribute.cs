using System;

namespace MultipleInheritance;

/// <summary>
/// Declares that the annotated <c>partial</c> class or struct inherits from <typeparamref name="TBase"/>.
/// Apply it several times to inherit from several classes and/or structs.
/// </summary>
/// <remarks>
/// The source generator embeds one instance of every base in the derived type, forwards the
/// public instance members of each base, adds implicit conversions to each base and implements
/// <see cref="IMultipleInheritance"/>. The IL weaver then makes <c>is</c>, <c>as</c>, casts and
/// <c>switch</c> type patterns see those bases at run time.
/// </remarks>
/// <typeparam name="TBase">A class or struct to inherit from.</typeparam>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class InheritsAttribute<TBase> : Attribute
{
}
