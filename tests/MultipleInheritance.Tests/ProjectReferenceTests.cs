using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// In Visual Studio, a project sees the source code of the projects it refers to, not their assemblies. So symbols from
/// there have syntax too, but it isn't part of the project's own compilation.
/// </summary>
public sealed class ProjectReferenceTests : ProgramTests
{
    // lang=c#-test
    [Theory]
    [InlineData("public partial class Ferry : Car, Amphibian { public override string Name => base.Name + Draft; }")]
    [InlineData("public partial class Ferry : object, Barge { public override string Name => base.Name + Draft + Load; }")]
    [InlineData("public partial class Ferry : object, Crate<Amphibian> { public int Total => Content!.Draft + Draft + Weight; }")]
    [InlineData("public partial class Ferry : Amphibian, Radio { public string Text => Name + Draft + Channel; }")]
    [InlineData("public partial class Ferry : Car, Marked { public int Sum => Draft + Channel; }")]
    [InlineData("public partial struct Ferry : Point, Spot { public int Sum => X + Y + Z; }")]
    [InlineData("public class Ferry { public static bool Test(Harbor<Amphibian> harbor) => harbor.First is Radio; }")]
    [InlineData("public class Ferry { public static int Dock(Amphibian amphibian) => Tools.Moor(amphibian) + Tools.Moor<Barge>(new()); }")]
    public async Task ATypeOfAnotherProject_CanBeABase(string code)
    {
        CompilerExtension.CompilerExtension.Apply();
        CSharpCompilation library = Create("Library", """
            public class Car { public virtual string Name => "car"; }
            public class Boat { public int Draft { get; set; } public virtual string Name => "boat"; }
            public class Radio { public int Channel; }
            public partial class Amphibian : object, Boat { public override string Name => "amphibian " + base.Name; }
            public partial class Barge : Amphibian, Radio { public int Load; }
            public partial class Crate<T> : Radio, Boat { public T? Content; public int Weight; }
            [Inherits<Boat>, Inherits<Radio>]
            public partial class Marked { }
            public struct Point { public int X; }
            public struct Line { public int Y; }
            public partial struct Spot : Line { public int Z; }
            public class Harbor<T> where T : Boat { public T? First; }
            public static class Tools { public static int Moor<T>(T boat) where T : Boat => boat.Draft; }
            """, GeneratorTests.References.Value);
        (Compilation asWritten, List<Diagnostic> diagnostics) = await Check(library);
        Assert.Empty(diagnostics);

        (_, diagnostics) = await Check(Create("App", code, GeneratorTests.References.Value.Append(asWritten.ToMetadataReference())));

        Assert.Empty(diagnostics);
    }

    private static CSharpCompilation Create(string name, [StringSyntax(Language.CSharp)] string code, IEnumerable<MetadataReference> references) => CSharpCompilation.Create(
        name,
        [
            Parse("using MultipleInheritance;\n" + code, name + ".cs"),
            Parse($"[assembly: System.Reflection.AssemblyMetadata(\"{CompilerExtension.CompilerExtension.GenericsMetadataKey}\", \"true\")]", "Mark.cs"), // as the package's targets add it
        ],
        references,
        new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable,
            specificDiagnosticOptions: [new("CS1591", ReportDiagnostic.Suppress)])); // the code has no documentation
}
