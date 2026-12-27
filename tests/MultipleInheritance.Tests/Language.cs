using System.Diagnostics.CodeAnalysis;

namespace MultipleInheritance.Tests;

internal static class Language
{
    /// <summary>
    /// With <see cref="StringSyntaxAttribute"/> on a parameter or a constant, the IDE shows the text as C#. For other strings,
    /// such as those in an <c>[InlineData]</c>, a comment does it: <c>lang=c#-test</c>, above the test or before the string.
    /// </summary>
    public const string CSharp = "C#-test";
}
