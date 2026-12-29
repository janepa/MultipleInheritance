using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.SourceGenerator;

/// <content>The order in which C# looks for overloads.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        // C# looks for overloads in the most derived class first, and only goes on to its base class if none of them takes the
        // arguments: 'Load(object)' of the Boat comes before 'Load(int)' of its base class. An override counts for the class
        // that first declared the member. The target has all of them next to each other, so they get priorities that say so.

        /// <summary>Where C# looks for a member of a base: the number of classes it passes before, and its priority there.</summary>
        private readonly record struct Rank(int Level, int Priority) : IComparable<Rank>
        {
            /// <summary>What comes first is smaller.</summary>
            public int CompareTo(Rank other) => Level != other.Level ? Level.CompareTo(other.Level) : other.Priority.CompareTo(Priority);
        }

        /// <summary>The names of overloads that the target has with several priorities. A call by name may end up in another one.</summary>
        private readonly HashSet<string> _rankedNames = [with(StringComparer.Ordinal)];

        private bool CanRankOverloads =>
            _languageVersion >= LanguageVersion.CSharp13
            && _compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.OverloadResolutionPriorityAttribute") is not null;

        private void RankOverloads(List<Candidate> selected, List<BaseInfo> bases)
        {
            if (!CanRankOverloads)
            {
                return;
            }

            foreach (IGrouping<string, int> name in Enumerable.Range(0, selected.Count).Where(i => selected[i].Kind != CandidateKind.Other).GroupBy(i => selected[i].Name).ToList())
            {
                bool isIndexer = name.Key == "this[]";
                List<(ISymbol Member, BaseInfo Base)> overridden = bases
                    .SelectMany(b => b.Overrides.Select(o => (o.Inherited, Base: b, o.Own)))
                    .Where(o => !ReferenceEquals(o.Own, o.Inherited)
                        && (isIndexer ? o.Inherited is IPropertySymbol { IsIndexer: true } : o.Inherited is IMethodSymbol && o.Inherited.Name == name.Key))
                    .Select(o => (o.Inherited, o.Base))
                    .ToList();

                // What the target declares itself comes before everything it inherits, except for overrides.
                bool isDeclared = _target.GetMembers().Any(m => !m.IsOverride && !m.IsImplicitlyDeclared
                    && (isIndexer ? m is IPropertySymbol { IsIndexer: true, ExplicitInterfaceImplementations.IsEmpty: true } : m is IMethodSymbol { MethodKind: MethodKind.Ordinary } && m.Name == name.Key));

                // Neither of two bases comes first.
                bool isOfOneBase = name.Select(i => selected[i].Base).Concat(overridden.Select(o => o.Base)).Distinct().Count() == 1;
                Rank Of(ISymbol member, BaseInfo b) => RankOf(member, b) is var rank && isOfOneBase ? rank : new Rank(0, rank.Priority);

                List<Rank> own = overridden.Select(o => Of(o.Member, o.Base)).ToList();
                List<Rank> ranks = name.Select(i => Of(selected[i].Symbol, selected[i].Base)).Concat(own).Distinct().OrderBy(r => r).ToList();
                if (ranks.Count == 1 && !isDeclared)
                {
                    continue;
                }

                // An override can't have a priority, so it stays at 0.
                int first = isDeclared ? -1 : own.Count > 0 ? ranks.IndexOf(own.Min()) : 0;
                _rankedNames.Add(name.Key);
                foreach (int i in name)
                {
                    selected[i] = selected[i] with { Priority = first - ranks.IndexOf(Of(selected[i].Symbol, selected[i].Base)) };
                }
            }
        }

        private Rank RankOf(ISymbol member, BaseInfo b)
        {
            Candidate? candidate = b.Members.FirstOrDefault(c => c.Symbol.IsSameAs(member));
            (INamedTypeSymbol declaring, int priority) = candidate?.Forwarder is { } forwarder ? (forwarder, candidate.ForwarderPriority) : FirstDeclaration(member);
            int level = 0;
            foreach (INamedTypeSymbol type in b.Type.SelfAndBaseTypes.TakeWhile(t => !t.IsSameAs(declaring)))
            {
                level++;
            }

            return new Rank(level, priority);
        }

        /// <summary>The class that first declared the member, which <paramref name="member"/> may override, and the priority it has there.</summary>
        private (INamedTypeSymbol Type, int Priority) FirstDeclaration(ISymbol member)
        {
            while (member.OverriddenMember is { } overridden)
            {
                member = overridden;
            }

            if (member.OverridesNothing)
            {
                foreach (INamedTypeSymbol type in member.ContainingType.BaseTypes.ExceptObject)
                {
                    if (GeneratedForwarders(type).FirstOrDefault(c => c.IsVirtual && HasSameSignature(c.Symbol, member)) is { } forwarder)
                    {
                        return (type, forwarder.Priority);
                    }
                }
            }

            return (member.ContainingType, DeclaredPriority(member));
        }

        private static int DeclaredPriority(ISymbol member) =>
            member.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "OverloadResolutionPriorityAttribute") is { ConstructorArguments: { Length: 1 } arguments }
            && arguments[0].Value is int priority
                ? priority
                : 0;

        /// <summary>Whether a call of the member on an object of its base may end up in another overload, which C# finds first.</summary>
        private bool IsBehindOverload(ISymbol member, BaseInfo b)
        {
            if (member is not (IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol { IsIndexer: true }) || member.IsStatic)
            {
                return false;
            }

            Rank rank = RankOf(member, b);
            int level = 0;
            for (INamedTypeSymbol? type = b.Type; type is not null && level <= rank.Level; type = type.BaseType, level++)
            {
                if (type.GetMembers(member.Name).Any(m => m.Kind == member.Kind && (!m.IsOverride || m.OverridesNothing)
                        && FirstDeclaration(m) is var first && first.Type.IsSameAs(type) && new Rank(level, first.Priority).CompareTo(rank) < 0)
                    || GeneratedForwarders(type).Any(c => c.Symbol.Kind == member.Kind && c.Symbol.Name == member.Name && new Rank(level, c.Priority).CompareTo(rank) < 0))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The priorities of the members that <c>base.</c> reaches, which are next to each other too.</summary>
        private Dictionary<ISymbol, int> RankBaseCalls(BaseInfo b)
        {
            var priorities = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
            if (CanRankOverloads)
            {
                IEnumerable<ISymbol> members = b.Overrides.Select(o => o.Inherited).Where(m => !m.IsAbstract).Concat(b.HiddenMembers.Select(c => c.Symbol))
                    .Where(m => m is IMethodSymbol or IPropertySymbol { IsIndexer: true });
                foreach (IGrouping<string, ISymbol> name in members.GroupBy(m => m is IPropertySymbol ? "this[]" : m.Name))
                {
                    List<(ISymbol Member, Rank Rank)> ranked = name.Select(m => (m, RankOf(m, b))).ToList();
                    List<Rank> ranks = ranked.Select(m => m.Rank).Distinct().OrderBy(r => r).ToList();
                    foreach ((ISymbol member, Rank rank) in ranked)
                    {
                        priorities[member] = -ranks.IndexOf(rank);
                    }
                }
            }

            return priorities;
        }

        private static void EmitPriority(CodeWriter w, int priority)
        {
            if (priority != 0)
            {
                w.Line($"[global::System.Runtime.CompilerServices.OverloadResolutionPriority({priority.ToString(CultureInfo.InvariantCulture)})]");
            }
        }
    }
}
