using System.Collections.Generic;
using System.Linq;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.CSharp;
using JetBrains.ReSharper.Psi.CSharp.Tree;
using JetBrains.ReSharper.Psi.CSharp.Util;
using JetBrains.ReSharper.Psi.Util;

namespace MultipleInheritance.Rider;

/// <summary>Which types in a base list are embedded: <c>Boat</c> and <c>Engine</c> in <c>class AmphibiousCar : Car, Boat, Engine</c>.</summary>
internal static class BaseList
{
    /// <summary>
    /// Marks the embedded types: every class or struct except the first class, which is the real base class (a struct has
    /// none). Null when there are none, as in every ordinary type.
    /// </summary>
    public static bool[]? FindEmbedded(IReadOnlyList<ITypeElement?> types, bool ownerIsStruct)
    {
        bool[]? embedded = null;
        bool hasBaseClass = ownerIsStruct;
        for (int i = 0; i < types.Count; i++)
        {
            if (types[i] is IClass && !hasBaseClass)
            {
                hasBaseClass = true;
            }
            else if (IsEmbeddable(types[i]))
            {
                embedded ??= new bool[types.Count];
                embedded[i] = true;
            }
        }

        return embedded;
    }

    /// <summary>
    /// The base class in a base list where it isn't first: <c>class Seahorse : IThing, Horse</c>. C# wants it before the
    /// interfaces, and Rider only looks for it there; the compiler extension accepts it anywhere.
    /// </summary>
    public static IDeclaredType? FindBaseClass(IEnumerable<IDeclaredType> superTypes) =>
        superTypes.FirstOrDefault(t => t.GetTypeElement() is IClass) is { } first && IsEmbeddable(first.GetTypeElement()) ? first : null;

    /// <summary>
    /// Whether an error on this entry of a base list is wrong: the type is embedded, or it is the base class and only not
    /// in the first place.
    /// </summary>
    public static bool IsAccepted(ITypeUsage usage)
    {
        if (usage.GetContainingNode<IExtendsList>()?.GetContainingNode<ICSharpTypeDeclaration>()?.DeclaredElement is not { } owner
            || owner is not (IClass or IStruct))
        {
            return false;
        }

        return IsEmbeddable(CSharpTypeFactory.CreateType(usage).GetTypeElement()) && Package.IsUsedBy(usage.GetPsiModule());
    }

    /// <summary>What <c>[Inherits&lt;T&gt;]</c> accepts: a class that isn't sealed or static, or a struct that isn't a ref struct.</summary>
    private static bool IsEmbeddable(ITypeElement? type) => type switch
    {
        IClass c => !c.IsSealed && !c.IsStaticClass() && !c.IsObjectClass() && c.GetClrName().FullName is not ("System.ValueType" or "System.Enum"),
        IStruct s => !s.IsByRefLike,
        _ => false,
    };
}
