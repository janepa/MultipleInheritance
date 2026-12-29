using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MultipleInheritance.CompilerExtension;

/// <content>Members that override or hide those of an embedded base, and <c>base.Write(value)</c>.</content>
internal static partial class Patches
{
    private static MethodInfo _updateBase = null!;
    private static PropertyInfo _containingType = null!;
    private static ConstructorInfo _symbolInfo = null!;

    private static Patch[] OverridePatches()
    {
        Type binder = CSharpType("Binder");
        _updateBase = Overload(CSharpType("BoundBaseReference"), "Update", [CSharpType("Symbols.TypeSymbol")]);
        _containingType = Property(binder, "ContainingType");
        _symbolInfo = typeof(SymbolInfo).GetConstructor(Instance, null, [typeof(ISymbol), typeof(ImmutableArray<ISymbol>), typeof(CandidateReason)], null)
            ?? throw Missing("SymbolInfo(ISymbol, ImmutableArray<ISymbol>, CandidateReason)");
        return
        [
            // 'public override void Write(char value)' (CS0115) and 'base.Write(value)'.
            PrefixAndPostfix(Method(CSharpType("Symbols.SourceMemberContainerTypeSymbol"), "CheckMembersAgainstBaseType"), nameof(CountDiagnostics), nameof(OverridesPostfix)),
            Postfix(Method(binder, "BindBase"), nameof(BasePostfix)),

            // What the IDE shows for 'base.Write' (hover, go to definition): the embedded base's own member.
            Postfix(Overload(CSharpType("CSharpSemanticModel"), "GetSymbolInfo", [typeof(ExpressionSyntax), typeof(CancellationToken)]), nameof(SymbolInfoPostfix)),

            // The constraints of 'public override T Get<T>()', which C# takes from the overridden method.
            Postfix(Method(CSharpType("Symbols.OverriddenMethodTypeParameterMap"), "GetOverriddenMethod"), nameof(ConstraintsPostfix)),
        ];
    }

    /// <summary>
    /// Removes CS0115 (no suitable method found to override) from a member that overrides a member of an embedded
    /// base: <c>public override void Write(char value)</c> in a type that embeds a StringWriter. The generator
    /// decides that it can (virtual, not sealed, same signature…) and then overrides it in the subclass the base is
    /// created as, so that subclass having the override is the test. A member it rejects keeps the error, next to
    /// the generator's explanation (MI0012).
    /// Also removes CS0109 (<c>new</c> isn't needed) from a member that hides one of an embedded base.
    /// </summary>
    private static void OverridesPostfix(object __instance, object? diagnostics, int __state)
    {
        try
        {
            if (__state < 0 || Bag(diagnostics) is not { } bag
                || _publicSymbol.GetValue(__instance) is not INamedTypeSymbol { TypeKind: TypeKind.Class } target
                || _declaringCompilation.GetValue(__instance) is not CSharpCompilation compilation
                || !CompilerExtension.IsEnabled(compilation))
            {
                return;
            }

            RemoveErrors(bag, __state, d => IsEmbeddedOverrideError(d, target));
        }
        catch
        {
            // never break the compiler: the errors stay
        }
    }

    private static bool IsEmbeddedOverrideError(Diagnostic diagnostic, INamedTypeSymbol target)
    {
        if (diagnostic.Id is not ("CS0115" or "CS0109") || IsLazy(diagnostic) || _arguments.GetValue(diagnostic) is not IReadOnlyList<object?> { Count: > 0 } args)
        {
            return false;
        }

        ISymbol? member = AsSymbol(args[0]);
        if (member is null || !member.ContainingType.IsSameAs(target))
        {
            return false;
        }

        return diagnostic.Id == "CS0109" ? HidesEmbeddedMember(member, target) : target.GetTypeMembers()
            .Where(t => t.TypeKind == TypeKind.Class && t.Name.StartsWith(SharedNames.OverridesTypePrefix, StringComparison.Ordinal))
            .SelectMany(t => t.GetMembers(member.Name))
            .Any(m => m.IsOverride && SameSignature(m, member));
    }

    private static bool HidesEmbeddedMember(ISymbol member, INamedTypeSymbol target)
    {
        foreach (INamedTypeSymbol embedded in DeclaredBases.Of(target))
        {
            foreach (INamedTypeSymbol type in embedded.SelfAndBaseTypes.ExceptRootTypes)
            {
                if (type.GetMembers(member.Name).Any(m => m.DeclaredAccessibility != Accessibility.Private && (m.Kind != member.Kind || m is IFieldSymbol || SameSignature(m, member))))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The methods whose constraints this thread is looking up.</summary>
    [ThreadStatic]
    private static HashSet<object>? _constraintsOf;

    /// <summary>
    /// The method that an override of a generic method of an embedded base takes its constraints from: <c>where T : class</c>
    /// cannot always be repeated on an override, and <c>base.Get&lt;T&gt;()</c> needs it.
    /// </summary>
    /// <remarks>
    /// The signatures are compared as documentation ids. Looking at the parameter types would ask whether a type parameter
    /// is a value type, so for its constraints, and get here again; the compiler would keep that inner answer. The guard
    /// is there because endless recursion would end the process, the IDE's too.
    /// </remarks>
    private static void ConstraintsPostfix(object overridingMethod, ref object? __result)
    {
        if (__result is not null || !(_constraintsOf ??= []).Add(overridingMethod))
        {
            return;
        }

        try
        {
            if (_publicSymbol.GetValue(overridingMethod) is not IMethodSymbol { ContainingType: { TypeKind: TypeKind.Class } type } method
                || _declaringCompilation.GetValue(overridingMethod) is not CSharpCompilation compilation
                || !CompilerExtension.IsEnabled(compilation)
                || SignatureId(method) is not { } signature)
            {
                return;
            }

            IMethodSymbol? inherited = type.GetTypeMembers()
                .Where(t => t.TypeKind == TypeKind.Class && t.Name.StartsWith(SharedNames.OverridesTypePrefix, StringComparison.Ordinal))
                .SelectMany(t => t.GetMembers(method.Name))
                .OfType<IMethodSymbol>()
                .FirstOrDefault(m => m.IsOverride && SignatureId(m) == signature)?.OverriddenMethod;
            while (inherited is { IsOverride: true, OverriddenMethod: { } next })
            {
                inherited = next;
            }

            // One that overrides it again, in a derived class: C# stops at the first override, which overrides nothing for it.
            if (inherited is null)
            {
                for (IMethodSymbol? next = method.OverriddenMethod; next is not null; next = next.OverriddenMethod)
                {
                    inherited = next;
                }
            }

            __result = inherited is null ? null : _underlying.GetValue(inherited);
        }
        catch
        {
            // never break the compiler: the override has no constraints
        }
        finally
        {
            _constraintsOf.Remove(overridingMethod);
        }

        // 'Get``1(``0)'
        static string? SignatureId(IMethodSymbol m) =>
            m.GetDocumentationCommentId() is { } id && m.ContainingType.GetDocumentationCommentId() is { } container && id.Length > container.Length
                ? id.Substring(container.Length)
                : null;
    }

    private static bool SameSignature(ISymbol a, ISymbol b) => (a, b) switch
    {
        (IMethodSymbol x, IMethodSymbol y) => x.Arity == y.Arity
            && x.Parameters.Length == y.Parameters.Length
            && x.Parameters.Zip(y.Parameters, (p, q) => p.RefKind == q.RefKind && SameType(p.Type, q.Type)).All(same => same),
        (IPropertySymbol x, IPropertySymbol y) => x.IsIndexer == y.IsIndexer
            && x.Parameters.Length == y.Parameters.Length
            && x.Parameters.Zip(y.Parameters, (p, q) => p.RefKind == q.RefKind && SameType(p.Type, q.Type)).All(same => same),
        (IEventSymbol, IEventSymbol) => true,
        _ => false,
    };

    /// <summary>The same type, a method type parameter matching by position.</summary>
    private static bool SameType(ITypeSymbol a, ITypeSymbol b) => (a, b) switch
    {
        (ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } x, ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } y) => x.Ordinal == y.Ordinal,
        (IArrayTypeSymbol x, IArrayTypeSymbol y) => x.Rank == y.Rank && SameType(x.ElementType, y.ElementType),
        (INamedTypeSymbol { IsGenericType: true } x, INamedTypeSymbol { IsGenericType: true } y) =>
            x.OriginalDefinition.IsSameAs(y.OriginalDefinition)
            && x.TypeArguments.Zip(y.TypeArguments, SameType).All(same => same),
        _ => a.IsSameAs(b),
    };

    /// <summary>
    /// <c>base.Write(value)</c> in a type that overrides or hides <c>Write</c> of an embedded base: when no real base class has
    /// a member of that name, <c>base</c> becomes the generated interface whose default method calls the embedded
    /// base's own <c>Write</c>. The call is then a non-virtual call to that method on <c>this</c>, which implements the
    /// interface: valid IL, with or without the other build steps. The same for <c>base[i]</c> and an indexer, and
    /// <c>base.Changed += handler</c> and an event. A member the type has none of its own for is forwarded, so there
    /// <c>base</c> becomes the type itself: <c>base.Draft</c> means the generated <c>Draft</c>.
    /// </summary>
    private static void BasePostfix(object __instance, SyntaxNode? node, ref object? __result)
    {
        try
        {
            string? name = node?.Parent switch
            {
                MemberAccessExpressionSyntax access when access.Expression == node => access.Name.Identifier.ValueText,
                ElementAccessExpressionSyntax element when element.Expression == node => WellKnownMemberNames.Indexer,
                _ => null,
            };
            if (__result is null
                || name is null
                || _publicSymbol.GetValue(_containingType.GetValue(__instance)!) is not INamedTypeSymbol { TypeKind: TypeKind.Class } type
                || _binderCompilation.GetValue(__instance) is not CSharpCompilation compilation
                || !CompilerExtension.IsEnabled(compilation))
            {
                return;
            }

            var real = new List<ISymbol>();
            foreach (INamedTypeSymbol ancestor in type.BaseTypes)
            {
                if (!ancestor.GetMembers(name).IsEmpty)
                {
                    real.AddRange(ancestor.GetMembers(name));
                }
            }

            // A real base class has the name: standard C#, except for a call that only an overload of the embedded base fits.
            if (real.Count > 0 && !(node!.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } && CallsEmbeddedOverload(call, type, real)))
            {
                return;
            }

            INamedTypeSymbol? baseCalls = type.GetTypeMembers()
                .FirstOrDefault(t => t.TypeKind == TypeKind.Interface && t.Name.StartsWith(SharedNames.BaseCallsTypePrefix, StringComparison.Ordinal) && !t.GetMembers(name).IsEmpty);
            if ((baseCalls ?? (type.GetMembers(name).Any(IsForwarder) ? type : null)) is { } reached && _underlying.GetValue(reached) is { } internalType)
            {
                __result = _updateBase.Invoke(__result, [internalType]);
            }
        }
        catch
        {
            // never break the compiler: 'base' stays the real base class
        }
    }

    /// <summary>Whether the generator wrote the member: it stands for one of an embedded base.</summary>
    private static bool IsForwarder(ISymbol member) =>
        member.DeclaringSyntaxReferences.Any(r => r.SyntaxTree.FilePath.EndsWith(SharedNames.GeneratedFileSuffix, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether <c>base.GetType(name, true)</c> means the embedded base's overload although a real base class has methods
    /// of that name (<c>object.GetType()</c>). The arguments aren't bound yet, so their number decides: no method of the
    /// real base classes takes it. If one does, the call goes to the embedded base when it passes on exactly the
    /// parameters of the override it is in, <c>override void Write(char c) => base.Write(c)</c>: no real base class has
    /// that signature, or the member would override it. Rider's plugin has the same rule.
    /// </summary>
    private static bool CallsEmbeddedOverload(InvocationExpressionSyntax call, INamedTypeSymbol type, List<ISymbol> real)
    {
        SeparatedSyntaxList<ArgumentSyntax> arguments = call.ArgumentList.Arguments;
        if (real.Any(m => m is not IMethodSymbol))
        {
            return false;
        }

        if (!real.Cast<IMethodSymbol>().Any(m => m.Parameters.Count(p => !p.IsOptional && !p.IsParams) <= arguments.Count
            && (arguments.Count <= m.Parameters.Length || m.Parameters.Any(p => p.IsParams))))
        {
            return true;
        }

        return call.FirstAncestorOrSelf<MemberDeclarationSyntax>() is MethodDeclarationSyntax method
            && method.Modifiers.Any(SyntaxKind.OverrideKeyword)
            && method.Identifier.ValueText == ((MemberAccessExpressionSyntax)call.Expression).Name.Identifier.ValueText
            && method.ParameterList.Parameters.Select(p => p.Identifier.ValueText)
                .SequenceEqual(arguments.Select(a => a.NameColon is null && a.Expression is IdentifierNameSyntax argument ? argument.Identifier.ValueText : null))
            && type.GetMembers(method.Identifier.ValueText).OfType<IMethodSymbol>()
                .Any(m => m is { IsOverride: true, OverriddenMethod: null } && m.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == method.SyntaxTree && r.Span == method.Span));
    }

    /// <summary>
    /// <c>base.Write</c> of an embedded base binds to the generated interface's <c>Write</c>; what the IDE shows for
    /// it (hover, go to definition, find references) is the embedded base's own <c>Write</c> instead, the member the
    /// call reaches, like <c>base.Write</c> of a real base class. Only the public symbol API changes: the code
    /// compiles as before.
    /// </summary>
    private static void SymbolInfoPostfix(ref SymbolInfo __result)
    {
        try
        {
            ISymbol? symbol = __result.Symbol;
            ImmutableArray<ISymbol> candidates = __result.CandidateSymbols;
            if (symbol is null && candidates.IsDefaultOrEmpty)
            {
                return;
            }

            ISymbol? mapped = symbol is null ? null : EmbeddedMember(symbol);
            ImmutableArray<ISymbol> mappedCandidates = candidates.IsDefaultOrEmpty ? candidates : candidates.Select(c => EmbeddedMember(c) ?? c).ToImmutableArray();
            if (mapped is not null || (!candidates.IsDefaultOrEmpty && !mappedCandidates.SequenceEqual(candidates)))
            {
                __result = (SymbolInfo)_symbolInfo.Invoke([mapped ?? symbol, mappedCandidates, __result.CandidateReason]);
            }
        }
        catch
        {
            // never break the compiler: the generated interface's member stays
        }
    }

    /// <summary>
    /// The member of the embedded base that a member of the generated <c>__BaseOf…</c> interface calls: the member that
    /// the matching override in the generated <c>__OverridesOf…</c> subclass overrides. Null for any other symbol.
    /// </summary>
    internal static ISymbol? EmbeddedMember(ISymbol symbol)
    {
        ISymbol definition = symbol.OriginalDefinition;
        if (definition.ContainingType is not { TypeKind: TypeKind.Interface, ContainingType: { } owner } proxy
            || !proxy.Name.StartsWith(SharedNames.BaseCallsTypePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        string overridesName = SharedNames.OverridesTypePrefix + proxy.Name.Substring(SharedNames.BaseCallsTypePrefix.Length);
        ISymbol? inherited = owner.GetTypeMembers(overridesName)
            .SelectMany(t => t.GetMembers(definition.Name))
            .Where(m => m.IsOverride && SameSignature(m, definition))
            .Select(m => m.OverriddenMember)
            .FirstOrDefault(m => m is not null)
            ?? HiddenMember(owner, proxy.Name.Substring(SharedNames.BaseCallsTypePrefix.Length), definition);
        return inherited is IMethodSymbol { IsGenericMethod: true } generic && symbol is IMethodSymbol { IsGenericMethod: true } used && !used.IsSameAs(used.OriginalDefinition)
            ? generic.Construct(used.TypeArguments.ToArray())
            : inherited;
    }

    /// <summary>The member of the embedded base called <paramref name="baseName"/> (and a number, if several are) that <paramref name="owner"/> only hides.</summary>
    private static ISymbol? HiddenMember(INamedTypeSymbol owner, string baseName, ISymbol member)
    {
        // The longest name first: 'CarPart' also starts with 'Car'.
        foreach (INamedTypeSymbol embedded in DeclaredBases.Of(owner)
            .Where(b => baseName.StartsWith(b.Name, StringComparison.Ordinal)).OrderByDescending(b => b.Name.Length))
        {
            foreach (INamedTypeSymbol type in embedded.SelfAndBaseTypes)
            {
                if (type.GetMembers(member.Name).FirstOrDefault(m => !m.IsStatic && (m is IFieldSymbol || SameSignature(m, member))) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }
}
