using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MultipleInheritance.CodeFixes;

/// <summary>
/// Has the IDE run the generator again when a type's bases or its overrides of embedded-base members change. With Visual
/// Studio's "Balanced" setting for source generators, it runs them again only on save or build. Until then, the members
/// of a new base don't exist, and an override just written or completed has CS0115 (no suitable method found to
/// override), because the generated code doesn't override it in the embedded base yet. The generated code has attributes
/// for the bases in the base list and names the overrides it decided on. When the type differs, this asks for a run, as
/// the IDE's own command for running generators does.
/// </summary>
internal static class GeneratorRefresh
{
    /// <summary>Starts the generator's comment naming an override it decided on (its CheckedOverrideMarker).</summary>
    private const string Marker = "// checked override: ";

    private const string GeneratedSuffix = ".Inherits.g.cs";

    /// <summary>
    /// Roslyn's own request, <c>Workspace.EnqueueUpdateSourceGeneratorVersion(ProjectId?, bool)</c>, which is internal.
    /// Without it (another Roslyn version), nothing is requested: the generator runs on save, as before.
    /// </summary>
    private static readonly MethodInfo? Enqueue = typeof(Workspace).GetMethod(
        "EnqueueUpdateSourceGeneratorVersion", BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(ProjectId), typeof(bool)], null);

    /// <summary>
    /// The bases and overrides each type was last requested for, when, and how often: not one request per check while the
    /// generator runs. But the generator may have run when the code was different for a moment, so a few more after that.
    /// </summary>
    private static readonly ConcurrentDictionary<(ProjectId Project, string Type), (string State, DateTime Time, int Count)> Requested = new();

    private const int MaxRequests = 3;

    /// <summary>The IDE handles a request after 1.5 seconds.</summary>
    private static readonly TimeSpan TimeToRun = TimeSpan.FromSeconds(2);

    public static bool IsAvailable => Enqueue is not null;

    /// <summary>Asks the IDE to run the project's generators again (soon: it batches requests).</summary>
    public static void Request(Project project)
    {
        try
        {
            // Not the workspace of the out-of-process host: it only mirrors the IDE's solution.
            if (Enqueue is not null && project.Solution.Workspace is { Kind: not "RemoteWorkspace" } workspace)
            {
                Enqueue.Invoke(workspace, [project.Id, false]);
            }
        }
        catch (Exception)
        {
            // Never break the IDE: the generator runs on save, as before.
        }
    }

    /// <summary>Requests a run when a partial type of <paramref name="document"/> has other bases or overrides than its generated code.</summary>
    public static async Task RequestIfStaleAsync(Document document, CancellationToken ct)
    {
        if (Enqueue is null || await document.GetSyntaxRootAsync(ct).ConfigureAwait(false) is not { } root)
        {
            return;
        }

        TypeDeclarationSyntax[] partialTypes = root
            .DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
            .OfType<TypeDeclarationSyntax>()
            .Where(t => t is ClassDeclarationSyntax or RecordDeclarationSyntax or StructDeclarationSyntax && t.Modifiers.Any(SyntaxKind.PartialKeyword))
            .ToArray();
        if (partialTypes.Length == 0 || await document.GetSemanticModelAsync(ct).ConfigureAwait(false) is not { } model)
        {
            return;
        }

        foreach (TypeDeclarationSyntax declaration in partialTypes)
        {
            if (model.GetDeclaredSymbol(declaration, ct) is not INamedTypeSymbol type)
            {
                continue;
            }

            (string generated, string current) = ListedBases(type, model.Compilation, ct);
            if (Overrides(type) is { } overrides)
            {
                generated += $"\n{overrides.Checked}";
                current += $"\n{overrides.Current}";
            }

            var key = (document.Project.Id, type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
            if (generated == current)
            {
                Requested.TryRemove(key, out _); // the same change can come again, after an undo for example
                continue;
            }

            int count = 0;
            if (Requested.TryGetValue(key, out var last) && last.State == current)
            {
                if (last.Count >= MaxRequests || DateTime.UtcNow - last.Time < TimeToRun)
                {
                    continue; // already asked for this state
                }

                count = last.Count;
            }

            Requested[key] = (current, DateTime.UtcNow, count + 1);
            Request(document.Project);
            return;
        }
    }

    /// <summary>
    /// The embedded bases in the base lists of <paramref name="type"/>: those its generated code has attributes for, and
    /// those there are now. A base that can't be one stays a difference, which costs a few runs.
    /// </summary>
    internal static (string Generated, string Current) ListedBases(INamedTypeSymbol type, Compilation compilation, CancellationToken ct)
    {
        SyntaxTree? generated = GeneratedPart(type);
        var written = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        foreach (AttributeData attribute in type.GetAttributes())
        {
            if (attribute.ApplicationSyntaxReference?.SyntaxTree != generated && attribute.AttributeClass is { Name: "InheritsAttribute", Arity: 1 } inherits)
            {
                written.Add(inherits.TypeArguments[0]);
            }
        }

        IEnumerable<ITypeSymbol> current = type.DeclaringSyntaxReferences
            .Where(r => r.SyntaxTree != generated && compilation.ContainsSyntaxTree(r.SyntaxTree))
            .Select(r => (r.SyntaxTree, (r.GetSyntax(ct) as TypeDeclarationSyntax)?.BaseList))
            .SelectMany(d => d.BaseList?.Types.Select(b => compilation.GetSemanticModel(d.SyntaxTree).GetTypeInfo(b.Type, ct).Type) ?? [])
            .OfType<ITypeSymbol>()
            .Where(b => b.TypeKind is TypeKind.Class or TypeKind.Struct && b.SpecialType != SpecialType.System_Object && !b.IsSameAs(type.BaseType));
        return (Names(DeclaredBases.Of(type)), Names(current));

        string Names(IEnumerable<ITypeSymbol> bases) => Join(bases
            .Where(b => !written.Contains(b))
            .Select(b => b.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
            .Distinct());
    }

    private static SyntaxTree? GeneratedPart(INamedTypeSymbol type) => type.DeclaringSyntaxReferences
        .Select(r => r.SyntaxTree)
        .FirstOrDefault(t => t.FilePath.EndsWith(GeneratedSuffix, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The overrides of <paramref name="type"/> that C# matches with nothing (so they may override members of embedded
    /// bases): those its generated code decided on, and those it has now. Null without generated code.
    /// </summary>
    internal static (string Checked, string Current)? Overrides(INamedTypeSymbol type)
    {
        if (GeneratedPart(type) is not { } generated)
        {
            return null;
        }

        var decided = new List<string>();
        string text = generated.GetText().ToString();
        for (int at = text.IndexOf(Marker, StringComparison.Ordinal); at >= 0; at = text.IndexOf(Marker, at + Marker.Length, StringComparison.Ordinal))
        {
            int start = at + Marker.Length;
            int end = text.IndexOfAny(['\r', '\n'], start);
            decided.Add(text.Substring(start, (end < 0 ? text.Length : end) - start));
        }

        IEnumerable<string> current = type.GetMembers().Where(m => m.OverridesNothing).Select(m => m.GetDocumentationCommentId()).OfType<string>();
        return (Join(decided), Join(current));
    }

    private static string Join(IEnumerable<string> ids) => string.Join("\n", ids.OrderBy(id => id, StringComparer.Ordinal));
}
