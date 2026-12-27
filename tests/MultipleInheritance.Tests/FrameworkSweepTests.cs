using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MultipleInheritance.SourceGenerator;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// Inherits every public .NET class and struct that can be inherited, in a class and in a struct: whatever its members
/// look like, the generated code must compile without a warning.
/// </summary>
public sealed class FrameworkSweepTests
{
    // Said about the declaration, not about the generated code: ambiguous members, and bases without a default constructor.
    private static readonly string[] Expected = ["MI0002", "MI0005"];

    /// <summary>All of .NET, without the test project's own packages.</summary>
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(path => Path.GetDirectoryName(path) == Path.GetDirectoryName(typeof(object).Assembly.Location))
        .Append(typeof(InheritsAttribute<>).Assembly.Location)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    private static readonly SymbolDisplayFormat Format = SymbolDisplayFormat.FullyQualifiedFormat
        .WithGenericsOptions(SymbolDisplayGenericsOptions.None)
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.ExpandNullable | SymbolDisplayMiscellaneousOptions.ExpandValueTuple);

    [Fact]
    public void EveryInheritableFrameworkType_CompilesAsABase()
    {
        CompilerExtension.CompilerExtension.Apply();
        CSharpCompilation empty = Compile([]);
        List<string> declarations = References
            .Select(empty.GetAssemblyOrModuleSymbol)
            .OfType<IAssemblySymbol>()
            .Where(a => a.Name != "MultipleInheritance")
            .SelectMany(a => PublicTypes(a.GlobalNamespace))
            .Where(IsInheritable)
            .SelectMany(Declarations)
            .ToList();
        Assert.True(declarations.Count > 2000);

        List<string> problems = declarations.Chunk(80).AsParallel().SelectMany(Problems).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(20)));
    }

    private static IEnumerable<string> Problems(string[] declarations)
    {
        CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()])
            .RunGeneratorsAndUpdateCompilation(Compile(declarations), out Compilation generated, out ImmutableArray<Diagnostic> reported);
        return generated.GetDiagnostics().Concat(reported)
            .Where(d => d.Severity >= DiagnosticSeverity.Warning && !Expected.Contains(d.Id))
            .Select(d => d.ToString());
    }

    private static CSharpCompilation Compile(string[] declarations) => CSharpCompilation.Create(
        "Sweep",
        declarations.Prepend("public class Car { public int Gear { get; set; } public virtual int Turbo(int x) => x; }")
            .Select((text, i) => CSharpSyntaxTree.ParseText(text, path: $"{i}.cs")),
        References,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, warningLevel: 9999));

    private static IEnumerable<INamedTypeSymbol> PublicTypes(INamespaceOrTypeSymbol container) => container.GetMembers()
        .OfType<INamespaceOrTypeSymbol>()
        .Where(m => m is INamespaceSymbol || m.DeclaredAccessibility == Accessibility.Public)
        .SelectMany(m => m is INamedTypeSymbol type ? PublicTypes(type).Prepend(type) : PublicTypes(m));

    private static bool IsInheritable(INamedTypeSymbol type) =>
        type is { TypeKind: TypeKind.Class, IsSealed: false, IsStatic: false } or { TypeKind: TypeKind.Struct, IsRefLikeType: false }
        && type.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum
            or SpecialType.System_Delegate or SpecialType.System_MulticastDelegate or SpecialType.System_Void)
        && type.ContainingType is null or { IsGenericType: false }
        && !Nesting(type).SelectMany(t => t.GetAttributes()).Any(a =>
            a.AttributeClass!.Name is "ObsoleteAttribute" or "ExperimentalAttribute" or "RequiresPreviewFeaturesAttribute")
        // Only the runtime itself can derive from these: abstract members or constructors that are internal.
        && (type.IsValueType || type.InstanceConstructors.Any(c =>
            c.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
        && !Nesting(type).Concat(BaseClasses(type)).SelectMany(t => t.GetMembers()).Any(m => m.IsAbstract && m is not INamedTypeSymbol);

    private static IEnumerable<INamedTypeSymbol> Nesting(INamedTypeSymbol? type)
    {
        for (; type is not null; type = type.ContainingType)
        {
            yield return type;
        }
    }

    private static IEnumerable<INamedTypeSymbol> BaseClasses(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    /// <summary><c>class C : Car, Base&lt;T&gt;</c> and <c>struct S : Base&lt;T&gt;, Car</c>. Generic bases with constraints are left out.</summary>
    private static IEnumerable<string> Declarations(INamedTypeSymbol type)
    {
        if (type.TypeParameters.Any(p => p.HasConstructorConstraint || p.HasNotNullConstraint || p.HasReferenceTypeConstraint
            || p.HasUnmanagedTypeConstraint || p.HasValueTypeConstraint || !p.ConstraintTypes.IsEmpty))
        {
            yield break;
        }

        string parameters = type.Arity == 0 ? "" : "<" + string.Join(", ", type.TypeParameters.Select((_, i) => "P" + i)) + ">";
        string name = type.ToDisplayString(Format) + parameters;
        string target = type.GetDocumentationCommentId()!.Aggregate("", (s, c) => s + (char.IsLetterOrDigit(c) ? c : '_')) + parameters;
        yield return $"public partial class C{target} : Car, {name} {{ }}";
        yield return $"public partial struct S{target} : {name}, Car {{ }}";
    }
}
