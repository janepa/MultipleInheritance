using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Simplification;

namespace MultipleInheritance.CodeFixes;

/// <summary>
/// For projects where the base-list syntax is an error (the compiler extension is off or could not be
/// applied): <c>class AmphibiousCar : Car, Boat, Engine</c> (CS1721, CS0527, CS0509) becomes
/// <c>[Inherits&lt;Boat&gt;, Inherits&lt;Engine&gt;] partial class AmphibiousCar : Car</c>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(BaseListCodeFixProvider)), Shared]
public sealed class BaseListCodeFixProvider : CodeFixProvider
{
    private const string InheritsAttributeMetadataName = "MultipleInheritance.InheritsAttribute`1";

    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["CS1721", "CS0527", "CS0509"];

    public override FixAllProvider? GetFixAllProvider() => null; // one fix moves every embedded base of the declaration

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        CancellationToken ct = context.CancellationToken;
        SyntaxNode? root = await context.Document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        SemanticModel? model = await context.Document.GetSemanticModelAsync(ct).ConfigureAwait(false);
        if (root is null || model?.Compilation.GetTypeByMetadataName(InheritsAttributeMetadataName) is null)
        {
            return;
        }

        foreach (Diagnostic diagnostic in context.Diagnostics)
        {
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true).FirstAncestorOrSelf<BaseTypeSyntax>() is not { } entry
                || entry.Parent?.Parent is not TypeDeclarationSyntax declaration
                || model.GetDeclaredSymbol(declaration, ct) is not { TypeKind: TypeKind.Class or TypeKind.Struct } target)
            {
                continue;
            }

            List<BaseTypeSyntax> embedded = EmbeddedEntries(declaration, target, model, ct);
            if (!embedded.Contains(entry))
            {
                continue; // a sealed class, an enum…: C# is right
            }

            string names = string.Join(", ", embedded.Select(e => e.Type.ToString()));
            Document document = context.Document;
            context.RegisterCodeFix(
                CodeAction.Create(
                    $"Inherit {names} with [Inherits<T>]",
                    token => MoveAsync(document, declaration, embedded, token),
                    $"{nameof(BaseListCodeFixProvider)}:{declaration.SpanStart}"),
                diagnostic);
        }
    }

    /// <summary>The classes and structs of the base list that multiple inheritance embeds: all but the real base class.</summary>
    private static List<BaseTypeSyntax> EmbeddedEntries(TypeDeclarationSyntax declaration, INamedTypeSymbol target, SemanticModel model, CancellationToken ct)
    {
        var entries = new List<BaseTypeSyntax>();
        foreach (BaseTypeSyntax entry in declaration.BaseList?.Types ?? default)
        {
            if (model.GetTypeInfo(entry.Type, ct).Type is INamedTypeSymbol type
                && !type.IsSameAs(target.BaseType)
                && !type.IsSameAs(target)
                && type.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum)
                && (type is { TypeKind: TypeKind.Class, IsSealed: false, IsStatic: false } || type is { TypeKind: TypeKind.Struct, IsRefLikeType: false }))
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    private static async Task<Document> MoveAsync(Document document, TypeDeclarationSyntax declaration, List<BaseTypeSyntax> embedded, CancellationToken ct)
    {
        SyntaxNode? root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        if (root is null)
        {
            return document;
        }

        SyntaxTrivia newLine = SyntaxFactory.EndOfLine(root.ToFullString().Contains("\r\n") ? "\r\n" : "\n");
        TypeDeclarationSyntax updated = declaration;

        // 1. Out of the base list, keeping what followed it (a space, or the line break before '{').
        BaseListSyntax baseList = declaration.BaseList!;
        SyntaxTriviaList after = baseList.GetTrailingTrivia();
        SeparatedSyntaxList<BaseTypeSyntax> remaining = baseList.Types;
        foreach (int index in embedded.Select(e => baseList.Types.IndexOf(e)).OrderByDescending(i => i))
        {
            remaining = remaining.RemoveAt(index);
        }

        if (remaining.Count == 0)
        {
            SyntaxToken before = baseList.GetFirstToken().GetPreviousToken();
            updated = updated.ReplaceToken(before, before.WithTrailingTrivia(after)).WithBaseList(null);
        }
        else
        {
            remaining = remaining.Replace(remaining.Last(), remaining.Last().WithTrailingTrivia(after));
            updated = updated.WithBaseList(baseList.WithTypes(remaining));
        }

        // 2. The generator needs a partial type.
        if (!updated.Modifiers.Any(SyntaxKind.PartialKeyword))
        {
            SyntaxToken keyword = updated.Keyword;
            updated = updated.Modifiers.Count == 0
                ? updated
                    .WithKeyword(keyword.WithLeadingTrivia())
                    .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(keyword.LeadingTrivia, SyntaxKind.PartialKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space))))
                : updated.AddModifiers(SyntaxFactory.Token(SyntaxKind.PartialKeyword).WithTrailingTrivia(SyntaxFactory.Space));
        }

        // 3. [Inherits<T>, …] on its own line, first: it takes over the comments and indentation before the declaration.
        SyntaxTriviaList leading = updated.GetLeadingTrivia();
        SyntaxTriviaList indentation = leading.Count > 0 && leading.Last().IsKind(SyntaxKind.WhitespaceTrivia)
            ? SyntaxFactory.TriviaList(leading.Last())
            : SyntaxFactory.TriviaList();
        AttributeListSyntax attributes = SyntaxFactory.AttributeList(SyntaxFactory.SeparatedList(
                embedded.Select(e => SyntaxFactory.Attribute(SyntaxFactory.QualifiedName(
                    SyntaxFactory.AliasQualifiedName(SyntaxFactory.IdentifierName(SyntaxFactory.Token(SyntaxKind.GlobalKeyword)), SyntaxFactory.IdentifierName("MultipleInheritance")),
                    SyntaxFactory.GenericName(SyntaxFactory.Identifier("Inherits"), SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList(e.Type.WithoutTrivia()))))))))
            .WithAdditionalAnnotations(Simplifier.Annotation)
            .WithLeadingTrivia(leading)
            .WithTrailingTrivia(newLine);

        updated = updated.WithoutLeadingTrivia();
        SyntaxToken first = updated.GetFirstToken();
        updated = updated.ReplaceToken(first, first.WithLeadingTrivia(indentation));
        updated = updated.WithAttributeLists(updated.AttributeLists.Insert(0, attributes));

        return document.WithSyntaxRoot(root.ReplaceNode(declaration, updated));
    }
}
