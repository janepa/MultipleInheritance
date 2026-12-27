using System;
using System.Linq;
using JetBrains.Application.Parts;
using JetBrains.ReSharper.Feature.Services.CodeCompletion;
using JetBrains.ReSharper.Feature.Services.CodeCompletion.Infrastructure;
using JetBrains.ReSharper.Feature.Services.CodeCompletion.Infrastructure.LookupItems;
using JetBrains.ReSharper.Feature.Services.CSharp.CodeCompletion.Infrastructure;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.CSharp;
using JetBrains.Threading;
using JetBrains.Util;

namespace MultipleInheritance.Rider.Editor;

/// <summary>
/// Leaves the helpers that the generator and the package add, such as <c>__CopyBases</c>, out of completion lists. They are
/// marked with <c>[EditorBrowsable(Never)]</c>, but Rider doesn't go by that unless a setting says so.
/// </summary>
[Language(typeof(CSharpLanguage), Instantiation.DemandAnyThreadSafe)]
public sealed class GeneratedHelpers : ItemsProviderOfSpecificContext<CSharpCodeCompletionContext>
{
    private const string HelperPrefix = "__";

    private static readonly ILogger Logger = JetBrains.Util.Logging.Logger.GetLogger(typeof(GeneratedHelpers));

    /// <summary>Also when Rider adds what needs another <c>using</c> directive.</summary>
    public override EvaluationMode SupportedEvaluationMode => EvaluationMode.LightAndFull;

    protected override void TransformItems(CSharpCodeCompletionContext context, IItemsCollector collector)
    {
        try
        {
            collector.RemoveWhere(item => item.GetAllDeclaredElements() is { Count: > 0 } elements && elements.All(e => IsHelper(e.Element)));
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }

    private static bool IsHelper(IDeclaredElement element) =>
        element.ShortName.StartsWith(HelperPrefix, StringComparison.Ordinal)
        && element is ITypeMember member
        && (member.ContainingType is { } type && TypeRelations.HasSeveralBases(type) || Package.Contains(member));
}
