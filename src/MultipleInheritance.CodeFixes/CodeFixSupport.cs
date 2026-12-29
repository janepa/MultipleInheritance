using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

namespace MultipleInheritance.CodeFixes;

/// <summary>What the quick fixes have in common.</summary>
internal static class CodeFixSupport
{
    /// <summary>The syntax and the semantic model of the document to fix. Null if its project doesn't use the package.</summary>
    public static async Task<(SyntaxNode Root, SemanticModel Model)?> LoadAsync(CodeFixContext context)
    {
        CancellationToken ct = context.CancellationToken;
        SyntaxNode? root = await context.Document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        SemanticModel? model = await context.Document.GetSemanticModelAsync(ct).ConfigureAwait(false);
        return root is null || model?.Compilation.GetTypeByMetadataName(SharedNames.InheritsAttribute) is null ? null : (root, model);
    }

    /// <summary>A quick fix that changes the text of one document.</summary>
    /// <param name="key">The same for fixes that <c>Fix all</c> may apply together.</param>
    public static CodeAction Edit(Document document, string title, string key, params TextChange[] changes) => CodeAction.Create(
        title,
        async ct => document.WithText((await document.GetTextAsync(ct).ConfigureAwait(false)).WithChanges(changes)),
        key);
}
