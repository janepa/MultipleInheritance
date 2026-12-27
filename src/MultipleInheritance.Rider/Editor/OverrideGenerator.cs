using System;
using JetBrains.Application.Parts;
using JetBrains.ReSharper.Feature.Services.CSharp.Generate;
using JetBrains.ReSharper.Feature.Services.Generate;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.CSharp;
using JetBrains.Threading;
using JetBrains.Util;

namespace MultipleInheritance.Rider.Editor;

/// <summary>Lists the members of embedded bases in <c>Generate | Overriding members</c> (Alt+Insert) too.</summary>
[GeneratorElementProvider(GeneratorStandardKinds.Overrides, typeof(CSharpLanguage), Instantiation.DemandAnyThreadSafe)]
internal sealed class OverrideGenerator : GeneratorProviderBase<CSharpGeneratorContext>
{
    private static readonly ILogger Logger = JetBrains.Util.Logging.Logger.GetLogger(typeof(OverrideGenerator));

    public override void Populate(CSharpGeneratorContext context)
    {
        try
        {
            foreach (OverridableMemberInstance member in EmbeddedOverrides.FindOverridable(context.ClassDeclaration))
            {
                context.ProvidedElements.Add(new GeneratorDeclaredElement<IOverridableMember>(member.Member, member.Substitution) { Emphasize = member.Member.IsAbstract });
            }
        }
        catch (Exception e) when (!e.IsOperationCanceled())
        {
            Logger.Error(e);
        }
    }
}
