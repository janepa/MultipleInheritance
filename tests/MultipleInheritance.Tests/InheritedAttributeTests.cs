using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using MultipleInheritance.SourceGenerator;
using MultipleInheritance.Weaver;
using Xunit;

namespace MultipleInheritance.Tests;

/// <summary>
/// A library that asks .NET for the attributes of a type or member, such as ASP.NET Core for <c>[Authorize]</c>, has to find
/// those that a real base class would have given it. Otherwise a protected page would be open to everyone.
/// </summary>
public sealed class InheritedAttributeTests : IDisposable
{
    /// <summary>Stand-ins for the attributes of ASP.NET Core, with the same names and rules, and a library with base classes.</summary>
    [StringSyntax(Language.CSharp)]
    private const string Library = """
        using System;
        using System.ComponentModel;
        using System.Text.Json.Serialization;

        namespace Microsoft.AspNetCore.Authorization
        {
            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
            public class AuthorizeAttribute(string policy = "") : Attribute { public string Policy => policy; public string? Roles { get; set; } }

            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
            public class AllowAnonymousAttribute : Attribute, IAllowAnonymous { }

            public interface IAllowAnonymous { }
        }

        namespace Microsoft.AspNetCore.Mvc.Routing { public interface IRouteTemplateProvider { } }

        namespace Microsoft.AspNetCore.Mvc
        {
            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
            public class RouteAttribute(string template) : Attribute, Routing.IRouteTemplateProvider { public string Template => template; }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public class HttpGetAttribute(string template = "") : Attribute, Routing.IRouteTemplateProvider { public string Template => template; }

            [AttributeUsage(AttributeTargets.Class)]
            public class ControllerAttribute : Attribute { }
        }

        public enum Level { Low, High }

        [AttributeUsage(AttributeTargets.All)]
        public class AreaAttribute(string name) : Attribute { public string Name => name; }

        [AttributeUsage(AttributeTargets.All, Inherited = false)]
        public class NotInheritedAttribute : Attribute { }

        [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
        public class DetailsAttribute(object value, Type type, params string[] names) : Attribute
        {
            public Level Level;
            public string Text => $"{value.GetType().Name} {value} {type.Name} {string.Join("+", names)} {Level}";
        }

        [AttributeUsage(AttributeTargets.All)]
        public class RatedAttribute<T>(int stars) : Attribute { public int Stars => stars; }

        internal class Secret { }

        internal class PlainAttribute : Attribute { }

        public abstract class FilterAttribute : Attribute { }

        internal class OnlyOwnersAttribute : FilterAttribute { }

        public class Sealed
        {
            [Details(1, typeof(Secret))] public string Method([Details(2, typeof(Secret))] string text) => text;
            [Details(3, typeof(Secret))] public string? Property { get; set; }
            [Details(4, typeof(Secret))] public string? Field;
            [Plain] public void Unimportant() { }
        }

        public class Guarded { [OnlyOwners] public void Delete() { } }

        [OnlyOwners] public class GuardedClass { }
        """;

    [StringSyntax(Language.CSharp)]
    private const string Program = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Reflection;
        using Microsoft.AspNetCore.Authorization;
        using Microsoft.AspNetCore.Mvc;

        public class Page { }

        public static class Program
        {
            // As ASP.NET Core reads them.
            static string Of(MemberInfo member) => string.Join(" ", member.GetCustomAttributes(inherit: true).Select(Describe).Where(d => d.Length > 0).Order());
            static string Of(ParameterInfo parameter) => string.Join(" ", parameter.GetCustomAttributes(inherit: true).Select(Describe).Where(d => d.Length > 0).Order());

            static string Describe(object attribute) => attribute switch
            {
                AuthorizeAttribute a => $"Authorize({a.Policy}{a.Roles})",
                RouteAttribute r => $"Route({r.Template})",
                HttpGetAttribute g => $"Get({g.Template})",
                AreaAttribute a => $"Area({a.Name})",
                DetailsAttribute d => $"Details({d.Text})",
                AllowAnonymousAttribute or NotInheritedAttribute or ControllerAttribute => attribute.GetType().Name.Replace("Attribute", ""),
                IAllowAnonymous => "Open",
                _ => attribute.GetType().Name == "RatedAttribute`1" ? $"Rated({((dynamic)attribute).Stars} {attribute.GetType().GetGenericArguments()[0].Name})" : "",
            };

            public static string Main() => %;
        }

        """;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mi-attributes");

    public void Dispose() => _folder.Delete(recursive: true);

    /// <summary>The attributes are the same as with real inheritance, where the type has only the one base.</summary>
    // lang=c#-test
    [Theory]
    [InlineData("[Authorize] public class Admin { } public partial class X : Page, Admin { }", "Authorize()")]
    [InlineData("[Authorize(\"a\", Roles = \"b\")] public class Admin { } public partial class X : Page, Admin { }", "Authorize(ab)")]
    [InlineData("[Authorize(\"a\")] public class Admin { } [Authorize(\"b\")] public partial class X : Page, Admin { }", "Authorize(a) Authorize(b)")]
    [InlineData("[Authorize] public class Admin { } public class Users : Admin { } public partial class X : Page, Users { }", "Authorize()")]
    [InlineData("[Area(\"a\")] public class Admin { } [Area(\"x\")] public partial class X : Page, Admin { }", "Area(x)")]
    [InlineData("[Area(\"a\")] public class Admin { } [Area(\"u\")] public class Users : Admin { } public partial class X : Page, Users { }", "Area(u)")]
    [InlineData("[NotInherited] public class Admin { } public partial class X : Page, Admin { }", "")]
    [InlineData("[Details(Level.High, typeof(List<int>), \"a\", \"b\", Level = Level.High)] public class Admin { } public partial class X : Page, Admin { }", "Details(Level High List`1 a+b High)")]
    [InlineData("[Authorize] public class Admin<T> { } public partial class X : Page, Admin<int> { }", "Authorize()")]
    [InlineData("[Authorize] public class Admin<T> { } public partial class Y<T> : Page, Admin<T> { } public class X : Y<int> { }", "Authorize()")]
    [InlineData("[Rated<Page>(3)] public class Admin { } public partial class X : Page, Admin { }", "Rated(3 Page)")]
    [InlineData("[Route(\"a\"), Route(\"b\")] public class Admin { } public partial class X : Page, Admin { }", "Route(a) Route(b)")]
    public void AttributesOfABase(string declarations, string expected) =>
        Assert.Equal(expected, Run("Of(typeof(X))", declarations));

    // lang=c#-test
    [Theory]
    [InlineData("[Authorize(\"1\")] public class A { } [Authorize(\"2\")] public class B { } public partial class X : Page, A, B { }", "Authorize(1) Authorize(2)")]
    [InlineData("[Authorize(\"1\")] public class A { } [Authorize(\"2\")] public class B { } public partial class X : A, B { }", "Authorize(1) Authorize(2)")]
    [InlineData("[Authorize] public class Root { } public class A : Root { } public class B : Root { } public partial class X : A, B { }", "Authorize()")]
    [InlineData("[Area(\"a\")] public class A { } [Area(\"a\")] public class B { } public partial class X : Page, A, B { }", "Area(a)")]
    [InlineData("[Authorize] public class A { } public partial class M : Page, A { } public partial class X : Page, M { }", "Authorize()")]
    [InlineData("[Controller] public class A { } public partial class X : Page, A { }", "")]
    public void AttributesOfSeveralBases(string declarations, string expected) =>
        Assert.Equal(expected, Run("Of(typeof(X))", declarations));

    /// <summary>.NET would only find one of them, so the user has to choose.</summary>
    // lang=c#-test
    [Theory]
    [InlineData("[Area(\"a\")] public class A { } [Area(\"b\")] public class B { } public partial class X : Page, A, B { public void M() { } }", "Area(a)", "Area")]
    [InlineData("[Area(\"a\")] public class A { } [Area(\"b\")] public class B { } public partial class X : A, B { public void M() { } }", "Area(a)", "Area")]
    [InlineData("[Route(\"a\")] public class A { } [Route(\"b\")] public class B { } public partial class X : Page, A, B { public void M() { } }", "Route(a)", "Route")]
    public void BasesWithDifferentOnes_AreAWarning(string declarations, string expected, string name)
    {
        Assert.Equal(expected, Run("Of(typeof(X))", declarations));

        WeavingProblem warning = Assert.Single(_warnings);
        Assert.Equal(("MIW011", false, "Program.cs"), (warning.Code, warning.IsError, warning.File));
        Assert.StartsWith($"'X' doesn't get the attribute [{name}] of its base 'B': its base 'A' has another one, and a type can only have one.", warning.Message);
    }

    /// <summary>[AllowAnonymous] on the whole type would also open the members of the other bases.</summary>
    [Fact]
    public void APermissionIsOnlyForTheMethodsOfItsBase() => Assert.Equal(
        "|Authorize()|AllowAnonymous|",
        Run("Of(typeof(X)) + \"|\" + Of(typeof(X).GetMethod(\"Delete\")!) + \"|\" + Of(typeof(X).GetMethod(\"Read\")!) + \"|\" + Of(typeof(X).GetMethod(\"Own\")!)", /*lang=c#-test*/ """
            public class Admin { [Authorize] public void Delete() { } }
            [AllowAnonymous] public class Public { public void Read() { } }
            public partial class X : Page, Admin, Public { public void Own() { } }
            """));

    [Fact]
    public void AnyAttributeThatLetsEveryoneIn_IsAPermission() => Assert.Equal(
        "|Open|",
        Run("Of(typeof(X)) + \"|\" + Of(typeof(X).GetMethod(\"Read\")!) + \"|\" + Of(typeof(X).GetMethod(\"Own\")!)", /*lang=c#-test*/ """
            public class OpenAttribute : Attribute, IAllowAnonymous { }
            [Open] public class Public { public void Read() { } }
            public partial class X : Page, Public { public void Own() { } }
            """));

    /// <summary>The second overload fits both of the base's methods.</summary>
    [Fact]
    public void AttributesOfOverloads_AreNotMixedUp() => Assert.Equal(
        "Get(t) Get(text)",
        Run("string.Join(\" \", typeof(X).GetMember(\"M\").Select(Of).Order())", /*lang=c#-test*/ """
            public class Admin<T> { [HttpGet("t")] public virtual void M(T t) { } [HttpGet("text")] public virtual void M(string text) { } }
            public partial class X : Page, Admin<int> { public override void M(int t) { } public override void M(string text) { } }
            """));

    // lang=c#-test
    [Theory]
    [InlineData("[Authorize, HttpGet(\"a\")] public virtual void M() { }", "public override void M() { }", "Authorize() Get(a)")]
    [InlineData("[Authorize, HttpGet(\"a\")] public virtual void M() { }", "[HttpGet(\"x\")] public override void M() { }", "Authorize() Get(x)")]
    [InlineData("[HttpGet(\"a\"), HttpGet(\"b\")] public virtual void M() { }", "public override void M() { }", "Get(a) Get(b)")]
    [InlineData("[Authorize(\"a\")] public virtual void M() { }", "[Authorize(\"x\")] public override void M() { }", "Authorize(a) Authorize(x)")]
    [InlineData("[NotInherited] public virtual void M() { }", "public override void M() { }", "")]
    [InlineData("[Authorize] public virtual void M<T>(T t, List<T> l) { }", "public override void M<T>(T t, List<T> l) { }", "Authorize()")]
    [InlineData("[Area(\"a\")] public virtual int M { get; set; }", "public override int M { get; set; }", "Area(a)")]
    [InlineData("[Authorize] public virtual void M(int i) { } public virtual void M(string s) { }", "public override void M(string s) { }", "|Authorize()")]
    public void AttributesOfAnOverriddenMember(string member, string overriding, string expected) => Assert.Equal(expected, Run(
        "string.Join(\"|\", typeof(X).GetMember(\"M\").Select(Of))",
        $"public class Admin {{ {member} }} public partial class X : Page, Admin {{ {overriding} }}"));

    [Fact]
    public void AttributesOfAMemberThatADerivedClassOverrides() => Assert.Equal("Authorize()", Run("Of(typeof(X).GetMethod(\"M\")!)", /*lang=c#-test*/ """
        public class Admin { [Authorize] public virtual void M() { } }
        public partial class Middle : Page, Admin { public override void M() { } }
        public class X : Middle { public override void M() { } }
        """));

    /// <summary>The weaver makes a hidden copy of a generic type for a type that only embeds what its constraint asks for.</summary>
    [Fact]
    public void AttributesOfAHiddenCopy() => Assert.Equal("Authorize(a)|Details(Int32 1 Secret  Low)", Run(
        "Of(typeof(Harbor<Ship>)) + \"|\" + Of(typeof(Harbor<Ship>).GetMethod(\"Method\")!)", /*lang=c#-test*/ """
            [Authorize("a")] public class Admin { }
            public class Boat { }
            public partial class Ship : Page, Boat { }
            public partial class Harbor<T> : Admin, Sealed where T : Boat { }
            """));

    /// <summary>C# can't write <c>typeof(Secret)</c> in another project, but .NET allows it.</summary>
    // lang=c#-test
    [Theory]
    [InlineData("Of(typeof(X).GetMethod(\"Method\")!)", "Details(Int32 1 Secret  Low)")]
    [InlineData("Of(typeof(X).GetMethod(\"Method\")!.GetParameters()[0])", "Details(Int32 2 Secret  Low)")]
    [InlineData("Of(typeof(X).GetProperty(\"Property\")!)", "Details(Int32 3 Secret  Low)")]
    [InlineData("Of(typeof(X).GetProperty(\"Field\")!)", "Details(Int32 4 Secret  Low)")]
    [InlineData("typeof(X).GetMembers().Count(m => m.GetCustomAttributes().Any(a => a.GetType().Name == \"RepeatAttributesAttribute\")).ToString()", "0")]
    public void AttributesThatMentionAnInternalTypeOfALibrary(string expression, string expected)
    {
        Assert.Equal(expected, Run(expression, "public partial class X : Page, Sealed { }"));
        Assert.Empty(_warnings);
    }

    /// <summary>.NET ignores an attribute whose own type isn't accessible, so nothing can keep it.</summary>
    // lang=c#-test
    [Theory]
    [InlineData("public partial class X : Page, Guarded { }", "'X.Delete' doesn't get the attribute [OnlyOwners] of 'Guarded.Delete': it's internal to 'Library', so .NET would ignore it here.")]
    [InlineData("public partial class X : Page, GuardedClass { }", "'X' doesn't get the attribute [OnlyOwners] of its base 'GuardedClass': it's internal to 'Library', so .NET would ignore it here.")]
    public void AnInternalAttributeOfALibrary_IsAWarning(string declaration, string message)
    {
        Run("\"\"", declaration);

        WeavingProblem warning = Assert.Single(_warnings);
        Assert.Equal(("MIW011", false), (warning.Code, warning.IsError));
        Assert.StartsWith(message, warning.Message);
    }

    // ------------------------------------------------------------------ building

    private readonly List<WeavingProblem> _warnings = [];

    private string Run([StringSyntax(Language.CSharp)] string expression, [StringSyntax(Language.CSharp)] string declarations)
    {
        string library = Build("Library", Library, null);
        string program = Build("Program", Program.Replace("%", expression) + declarations, library);
        var context = new AssemblyLoadContext("attributes", isCollectible: true);
        context.Resolving += (c, name) => name.Name == "Library" ? c.LoadFromStream(new MemoryStream(File.ReadAllBytes(library))) : null;
        try
        {
            Type type = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(program))).GetType("Program")!;
            return (string)type.GetMethod("Main")!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, null, null)!;
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>The program is compiled against the reference assembly of the library, as in a real build.</summary>
    private string Build(string name, string code, string? library)
    {
        CompilerExtension.CompilerExtension.Apply();
        var options = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: [CompilerExtension.CompilerExtension.GenericsSymbol]);
        Compilation compilation = CSharpCompilation.Create(
            name,
            [CSharpSyntaxTree.ParseText(code, options, name + ".cs", Encoding.UTF8, TestContext.Current.CancellationToken)],
            library is null ? GeneratorTests.References.Value : GeneratorTests.References.Value.Append(MetadataReference.CreateFromFile(library + ".ref")),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([new InheritsGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out compilation, out _, TestContext.Current.CancellationToken);

        string path = Path.Combine(_folder.FullName, name + ".dll");
        string pdb = Path.ChangeExtension(path, ".pdb");
        using (FileStream assembly = File.Create(path), symbols = File.Create(pdb), reference = File.Create(path + ".ref"))
        {
            EmitResult result = compilation.Emit(
                assembly,
                symbols,
                metadataPEStream: reference,
                options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: pdb, includePrivateMembers: false),
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        }

        _warnings.AddRange(IlWeaver.Weave(path, typeof(InheritanceRuntime).Assembly.Location, GeneratorTests.References.Value.Select(r => r.Display!), null).Warnings);
        return path;
    }
}
