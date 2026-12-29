using System.Linq;
using JetBrains.Metadata.Reader.API;
using JetBrains.Metadata.Reader.Impl;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.Modules;
using JetBrains.ReSharper.Psi.Util;

namespace MultipleInheritance.Rider;

/// <summary>Whether a project uses the MultipleInheritance package. The plugin changes nothing in projects that don't.</summary>
internal static class Package
{
    public static readonly IClrTypeName InheritsAttribute = new ClrTypeName(SharedNames.InheritsAttribute);
    private static readonly IClrTypeName AssemblyMetadata = new ClrTypeName("System.Reflection.AssemblyMetadataAttribute");

    /// <summary>The compiler extension's own test: the runtime library is referenced, and the project didn't opt out.</summary>
    public static bool IsUsedBy(IPsiModule? module) =>
        module is not null
        && TypeElementUtil.GetTypeElementByClrName(InheritsAttribute, module) is not null
        && module.GetAllDefines().All(d => d.Name != SharedNames.OptOutSymbol);

    /// <summary>Whether <paramref name="member"/> is from the package's own library.</summary>
    public static bool Contains(ITypeMember member) => member.Module is IAssemblyPsiModule { Assembly.AssemblyName.Name: "MultipleInheritance" };

    /// <summary>Whether generic code of a project or a compiled library accepts a type for a base that it embeds.</summary>
    public static bool HasGenerics(IPsiModule? module) => module switch
    {
        null => false,
        IAssemblyPsiModule => module.GetPsiServices().Symbols.GetModuleAttributes(module).GetAttributeInstances(AssemblyMetadata, inherit: false)
            .Any(a => a.PositionParameter(0).ConstantValue.StringValue == SharedNames.GenericsMetadataKey),
        _ => module.GetAllDefines().Any(d => d.Name == SharedNames.GenericsSymbol) && IsUsedBy(module),
    };
}
