using System;
using System.Runtime.CompilerServices;
using JetBrains.Application.Parts;
using JetBrains.ReSharper.Feature.Services.CodeCompletion;
using JetBrains.ReSharper.Feature.Services.CodeCompletion.Infrastructure;
using JetBrains.ReSharper.Feature.Services.CodeCompletion.Infrastructure.AspectLookupItems.BaseInfrastructure;
using JetBrains.ReSharper.Feature.Services.CodeCompletion.Infrastructure.AspectLookupItems.Info;
using JetBrains.ReSharper.Feature.Services.CodeCompletion.Infrastructure.LookupItems;
using JetBrains.ReSharper.Feature.Services.CSharp.CodeCompletion.Infrastructure;
using JetBrains.ReSharper.Features.Intellisense.CodeCompletion.CSharp.Rules.Generate;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.CSharp;
using JetBrains.Threading;
using JetBrains.Util;

namespace MultipleInheritance.Rider.Editor;

/// <summary>
/// After <c>override</c>, lists the members of embedded bases that the class can override, next to Rider's own list for
/// the real base class. Rider writes the chosen one as it does any other.
/// </summary>
[Language(typeof(CSharpLanguage), Instantiation.DemandAnyThreadSafe)]
public sealed class OverrideItems : ItemsProviderOfSpecificContextWithSharedData<CSharpCodeCompletionContext, MemberGenerationContext>
{
    /// <summary>What fills Rider's own list.</summary>
    private static readonly ICodeCompletionItemsProvider Rule = new OverrideRule();
    private static readonly ILogger Logger = JetBrains.Util.Logging.Logger.GetLogger(typeof(OverrideItems));

    public override EvaluationMode SupportedEvaluationMode => Rule.SupportedEvaluationMode;

    protected override MemberGenerationContext? IsAvailable(CSharpCodeCompletionContext context) => Rule.IsAvailable(context) as MemberGenerationContext;

    protected override bool AddLookupItems(CSharpCodeCompletionContext context, IItemsCollector collector, MemberGenerationContext generationContext)
    {
        try
        {
            bool any = false;
            foreach (OverridableMemberInstance member in EmbeddedOverrides.FindOverridable(generationContext.PhysicalTypeDeclaration))
            {
                if (TryAddGenerateItem(null, context, member, generationContext, GenerateMemberImplementationKind.Override) is { } item)
                {
                    collector.Add(item);
                    any = true;
                }
            }

            return any;
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
            return false;
        }
    }

    /// <summary>Rider's own item for a member that can be overridden, or null if it doesn't fit the modifiers already typed.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod)]
    private static extern LookupItem<GenerateMemberInfo>? TryAddGenerateItem(
        OverrideRule? rule, CSharpCodeCompletionContext context, OverridableMemberInstance memberInstance,
        MemberGenerationContext memberGenerationContext, GenerateMemberImplementationKind implementationKind);
}
