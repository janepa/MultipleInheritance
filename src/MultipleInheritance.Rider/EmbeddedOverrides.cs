using System;
using System.Collections.Generic;
using System.Linq;
using JetBrains.ReSharper.Psi;
using JetBrains.ReSharper.Psi.CSharp;
using JetBrains.ReSharper.Psi.CSharp.Tree;
using JetBrains.ReSharper.Psi.Modules;
using JetBrains.ReSharper.Psi.Resolve;
using JetBrains.ReSharper.Psi.Tree;
using JetBrains.ReSharper.Psi.Util;

namespace MultipleInheritance.Rider;

/// <summary>
/// Overrides of members of an embedded base. The generator decides which are valid and overrides those in a nested class,
/// <c>__OverridesOf{Base}</c>, that derives from the base. As in the compiler extension, a member having its override
/// there is the test; what the generator rejects keeps its error, next to the generator's explanation (MI0012).
/// </summary>
internal static class EmbeddedOverrides
{
    /// <summary>
    /// Whether <paramref name="member"/>, an <c>override</c>, overrides a member of an embedded base. Rider has one error
    /// for both "nothing to override" (CS0115, wrong here) and "the real base class has something else of that name"
    /// (CS0505, CS0544…, still right).
    /// </summary>
    public static bool Contains(IOverridableMember member) =>
        member.ContainingType is { } type
        && OverrideClasses(type).Any(c => Overrides(c, member))
        && !RealBases(type).SelectMany(c => c.GetMembers()).Any(m => m.ShortName == member.ShortName && m.GetElementType() != member.GetElementType())
        && Package.IsUsedBy(member.Module);

    /// <summary>
    /// Whether <paramref name="access"/> is <c>base.Number</c> of an embedded base, where C# lets a class set an init-only
    /// property of its base class: in a constructor or an <c>init</c> accessor.
    /// </summary>
    public static bool CanInitialize(ITreeNode access) =>
        access is IReferenceExpression { QualifierExpression: IBaseExpression, NameIdentifier.Name: { } name }
        && access.GetContainingNode<ICSharpFunctionDeclaration>() is IAccessorDeclaration { IsInitOnly: true } or IConstructorDeclaration { IsStatic: false }
        && FindBase(access, name) is not null;

    /// <summary>
    /// The type parameter whose constraints <paramref name="parameter"/> has: the one of the embedded base's method. Not that of
    /// the generated override, where Rider would only see what C# lets an override repeat (<c>where T : class</c> or
    /// <c>default</c>). Null if <paramref name="method"/> doesn't override such a method.
    /// </summary>
    public static DeclaredElementInstance<ITypeParameter>? FindInherited(ITypeParameter parameter, IMethod method)
    {
        IList<ITypeParameter> to = method.TypeParameters;
        int index = to.IndexOf(parameter);
        if (index < 0 || method.ContainingType is not { } type
            || OverrideClasses(type).FirstOrDefault(c => Overrides(c, method))?.GetBaseClassType() is not { } embedded
            || !Package.IsUsedBy(method.Module))
        {
            return null;
        }

        // The declaration that has the constraints: overrides of it, in the base or its ancestors, only inherit them.
        OverridableMemberInstance? declared = Members(embedded, withObject: false)
            .FirstOrDefault(m => !m.Member.IsOverride && HasSameSignature(m.Member, method, m.Substitution));
        if (declared is not { Member: IMethod inherited })
        {
            return null;
        }

        IList<ITypeParameter> from = inherited.TypeParameters;
        return new DeclaredElementInstance<ITypeParameter>(from[index], declared.Substitution.Extend(from, to.Select(t => (IType)TypeFactory.CreateType(t)).ToList()));
    }

    /// <summary>Whether a member declared with <c>new</c> hides one of an embedded base.</summary>
    public static bool HidesEmbeddedMember(ICSharpModifiersOwnerDeclaration declaration)
    {
        // 'new int Width, Height;' is one declaration of several members.
        IEnumerable<ITypeMember> members = ((declaration as IMultipleDeclaration)?.DeclaratorsEnumerable.OfType<ITypeMemberDeclaration>()
                ?? new[] { declaration }.OfType<ITypeMemberDeclaration>())
            .Select(d => d.DeclaredElement).OfType<ITypeMember>();
        return Package.IsUsedBy(declaration.GetPsiModule()) && members.Any(member => member.ContainingType is { } type
            && TypeRelations.EmbeddedClasses(type).Select(b => b.GetTypeElement()).OfType<IClass>().SelectMany(AllMembers).Any(m => Hides(member, m)));

        // Two members of the same kind can be overloads of each other.
        static bool Hides(ITypeMember member, ITypeMember other) =>
            other.ShortName == member.ShortName && other.GetAccessRights() != AccessRights.PRIVATE
            && (other is not IOverridableMember x || member is not IOverridableMember y || x.GetElementType() != y.GetElementType() || HasSameSignature(x, y));
    }

    /// <summary>
    /// The members of embedded bases that the class can override and doesn't yet: the rules of <c>EmbeddedBases</c> in
    /// MultipleInheritance.CodeFixes, which lists them in Visual Studio.
    /// </summary>
    public static List<OverridableMemberInstance> FindOverridable(ITypeDeclaration declaration)
    {
        var found = new List<OverridableMemberInstance>();
        if (declaration.DeclaredElement is not IClass type || !Package.IsUsedBy(declaration.GetPsiModule()))
        {
            return found;
        }

        // The base list too: the generator adds the attributes a moment after a base is typed.
        IEnumerable<IDeclaredType> typed = type.GetDeclarations().OfType<IClassLikeDeclaration>()
            .SelectMany(d => d.ExtendsList is { } list ? list.ExtendedTypes : []).Select(t => CSharpTypeFactory.CreateType(t.TypeUsage)).OfType<IDeclaredType>()
            .Where(b => b.GetTypeElement() is IClass c && !Equals(c, type.GetSuperClass()));
        List<IOverridableMember> overridden = Overridden(type);
        foreach (OverridableMemberInstance member in Overridable(type, TypeRelations.EmbeddedClasses(type).Concat(typed)))
        {
            if (!overridden.Any(m => HasSameSignature(member.Member, m, member.Substitution)) && !found.Any(m => HasSameSignature(member, m)))
            {
                found.Add(member);
            }
        }

        return found;
    }

    /// <summary>
    /// The members of embedded bases that <c>base.</c> reaches, for the completion list: those that the class overrides,
    /// unless a real base class has a member of that name.
    /// </summary>
    public static IEnumerable<OverridableMemberInstance> FindCallable(ITreeNode access)
    {
        if (access.GetContainingNode<IClassLikeDeclaration>()?.DeclaredElement is not IClass type || !Package.IsUsedBy(access.GetPsiModule()))
        {
            return [];
        }

        List<IOverridableMember> overridden = Overridden(type);
        HashSet<string> real = RealBases(type).SelectMany(c => c.GetMembers()).Select(m => m.ShortName).ToHashSet();
        return Overridable(type, TypeRelations.EmbeddedClasses(type))
            .Where(member => !real.Contains(member.Member.ShortName) && !IsIndexer(member.Member)
                && overridden.Any(m => HasSameSignature(member.Member, m, member.Substitution)));
    }

    private static List<IOverridableMember> Overridden(IClass type) => type.GetMembers().OfType<IOverridableMember>().Where(m => m.IsOverride).ToList();

    /// <summary>
    /// The members of embedded bases that an <c>override</c> in <paramref name="type"/> overrides. One of the real base class
    /// comes first.
    /// </summary>
    private static IEnumerable<OverridableMemberInstance> Overridable(IClass type, IEnumerable<IDeclaredType> embedded)
    {
        List<OverridableMemberInstance> real = type.GetBaseClassType() is { } baseClass ? Members(baseClass, withObject: true).ToList() : [];
        foreach (IDeclaredType embeddedBase in embedded)
        {
            var seen = new List<OverridableMemberInstance>();
            foreach (OverridableMemberInstance member in Members(embeddedBase, withObject: false))
            {
                // The most derived declaration decides: a sealed override hides the virtual member below it.
                if (seen.Any(m => HasSameSignature(member, m)))
                {
                    continue;
                }

                seen.Add(member);
                if (member.Member is { IsSealed: false } candidate && (candidate.IsVirtual || candidate.IsAbstract || candidate.IsOverride)
                    && IsAccessible(candidate, type.Module) && !real.Any(m => HasSameSignature(member, m)))
                {
                    yield return member;
                }
            }
        }
    }

    /// <summary>The methods, properties and events of a class and its base classes, from the most derived one down.</summary>
    private static IEnumerable<OverridableMemberInstance> Members(IDeclaredType type, bool withObject)
    {
        for (IDeclaredType? current = type; current?.GetTypeElement() is IClass definition && (withObject || !definition.IsObjectClass());)
        {
            ISubstitution substitution = current.GetSubstitution();
            foreach (IOverridableMember member in definition.GetMembers().OfType<IOverridableMember>())
            {
                if (member is not IAccessor and (IMethod { ShortName: not "Finalize" } or IProperty or IEvent) && !member.IsStatic && !member.IsExplicitImplementation)
                {
                    yield return new OverridableMemberInstance(member, substitution);
                }
            }

            current = definition.GetBaseClassType() is { } next ? substitution[next] as IDeclaredType : null;
        }
    }

    private static bool IsAccessible(IOverridableMember member, IPsiModule module) => member.GetAccessRights() switch
    {
        AccessRights.PRIVATE => false,
        AccessRights.INTERNAL or AccessRights.PROTECTED_AND_INTERNAL => AccessUtil.IsInternalSymbolAccessible(member, module),
        _ => true,
    };

    /// <summary>
    /// The embedded base that <c>base</c> stands for in <c>base.Member</c>, or in <c>base[index]</c> when
    /// <paramref name="memberName"/> is null. Null when it is the real base class, as in plain C#.
    /// </summary>
    public static IDeclaredType? FindBase(ITreeNode access, string? memberName)
    {
        if (access.GetContainingNode<IClassLikeDeclaration>()?.DeclaredElement is not IClass type)
        {
            return null;
        }

        // The base whose member is overridden comes first; else the first that has one, as in the generated code.
        IDeclaredType? embedded = OverrideClasses(type).FirstOrDefault(c => c.GetMembers().OfType<IOverridableMember>().Any(m => m.IsOverride && Matches(m)))?.GetBaseClassType()
            ?? TypeRelations.EmbeddedClasses(type).FirstOrDefault(b => b.GetTypeElement() is IClass c
                && AllMembers(c).Any(m => Matches(m) && !m.IsStatic && m.GetAccessRights() != AccessRights.PRIVATE));
        if (embedded is null || !Package.IsUsedBy(access.GetPsiModule()))
        {
            return null;
        }

        // The real base class wins, if it has a member that the call can mean.
        List<ITypeMember> real = RealBases(type).SelectMany(c => c.GetMembers()).Where(Matches).ToList();
        return real.Count == 0 || CallsEmbeddedOverload(access, type, real) ? embedded : null;

        bool Matches(ITypeMember m) => memberName is null ? IsIndexer(m) : m.ShortName == memberName && !IsIndexer(m);
    }

    /// <summary>
    /// Whether <c>base.Write(…)</c> means the embedded base's overload although a real base class has methods of that name:
    /// the rule of <c>CallsEmbeddedOverload</c> in MultipleInheritance.CompilerExtension, which explains it.
    /// </summary>
    private static bool CallsEmbeddedOverload(ITreeNode access, ITypeElement type, List<ITypeMember> real)
    {
        if (access.Parent is not IInvocationExpression call || real.Any(m => m is not IMethod))
        {
            return false;
        }

        IList<ICSharpArgument> arguments = call.Arguments;
        if (!real.Cast<IMethod>().Any(m => m.Parameters.Count(p => !p.IsOptional && !p.IsParams) <= arguments.Count
            && (arguments.Count <= m.Parameters.Count || m.Parameters.Any(p => p.IsParams))))
        {
            return true;
        }

        return access.GetContainingNode<IMethodDeclaration>() is { IsOverride: true, DeclaredElement: { } method }
            && method.ShortName == real[0].ShortName
            && method.Parameters.Select(p => p.ShortName)
                .SequenceEqual(arguments.Select(a => a.NameIdentifier is null && a.Value is IReferenceExpression { QualifierExpression: null } value ? value.NameIdentifier?.Name : null))
            && OverrideClasses(type).Any(c => Overrides(c, method));
    }

    private static IEnumerable<IClass> RealBases(ITypeElement type)
    {
        for (IClass? ancestor = (type as IClass)?.GetSuperClass(); ancestor is not null; ancestor = ancestor.GetSuperClass())
        {
            yield return ancestor;
        }
    }

    /// <summary>The members of a class and its base classes, except those of <c>object</c>.</summary>
    private static IEnumerable<ITypeMember> AllMembers(IClass type) =>
        RealBases(type).Prepend(type).Where(c => !c.IsObjectClass()).SelectMany(c => c.GetMembers());

    /// <summary>The generated subclasses of the embedded bases, <c>__OverridesOfBoat</c>.</summary>
    private static IEnumerable<IClass> OverrideClasses(ITypeElement type) =>
        type.NestedTypes.OfType<IClass>().Where(c => c.ShortName.StartsWith(SharedNames.OverridesTypePrefix, StringComparison.Ordinal));

    private static bool Overrides(IClass overrideClass, IOverridableMember member) =>
        overrideClass.GetMembers().OfType<IOverridableMember>().Any(m => m.IsOverride && HasSameSignature(m, member));

    private static bool IsIndexer(ITypeMember member) => member is IProperty { Parameters.Count: > 0 };

    private static bool HasSameSignature(OverridableMemberInstance a, OverridableMemberInstance b) =>
        HasSameSignature(a.Member, b.Member, a.Substitution, b.Substitution);

    /// <param name="ofA">The type arguments of the class that <paramref name="a"/> is from.</param>
    /// <param name="ofB">The type arguments of the class that <paramref name="b"/> is from.</param>
    private static bool HasSameSignature(IOverridableMember a, IOverridableMember b, ISubstitution? ofA = null, ISubstitution? ofB = null)
    {
        if (a.ShortName != b.ShortName || a.GetElementType() != b.GetElementType())
        {
            return false;
        }

        IList<IParameter> x = (a as IParametersOwner)?.Parameters ?? [];
        IList<IParameter> y = (b as IParametersOwner)?.Parameters ?? [];
        IList<ITypeParameter> from = (a as IMethod)?.TypeParameters ?? [];
        IList<ITypeParameter> to = (b as IMethod)?.TypeParameters ?? [];
        if (x.Count != y.Count || from.Count != to.Count)
        {
            return false;
        }

        // A generic method's own type parameters match by position.
        ISubstitution substitution = (ofA ?? EmptySubstitution.INSTANCE).Extend(from, to.Select(t => (IType)TypeFactory.CreateType(t)).ToList());
        return x.Zip(y, (p, q) => p.Kind == q.Kind && TypeEqualityComparer.Default.Equals(substitution[p.Type], ofB is null ? q.Type : ofB[q.Type])).All(same => same);
    }
}

/// <summary><c>base</c> as the embedded base: its members, looked up as <c>base</c> does (protected ones too).</summary>
internal sealed class EmbeddedBaseQualifier(IDeclaredType type, IPsiModule module) : IQualifierWithTypeElement
{
    public ISymbolTable GetSymbolTable(SymbolTableMode mode) => type.GetSymbolTable(module);

    public QualifierKind GetKind() => QualifierKind.BASE;

    public bool Resolved => true;

    public ITypeElement? GetQualifierTypeElement() => type.GetTypeElement();
}
