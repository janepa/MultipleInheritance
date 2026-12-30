using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.SourceGenerator;

/// <content>The state for one type, and the order of the steps.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        private readonly INamedTypeSymbol _target;

        private readonly Compilation _compilation;

        private readonly CancellationToken _ct;

        private readonly List<DiagnosticInfo> _diagnostics = [];

        private readonly LocationInfo? _targetLocation;

        private readonly int _targetRank;

        private readonly bool _targetIsStruct;

        private readonly bool _targetIsReadOnly;

        private readonly bool _unions;

        // The types whose forwarders are being worked out, outermost first: guards against cycles.
        private readonly HashSet<INamedTypeSymbol> _visiting;

        // What EmbeddedBases found. It's asked for the same types again and again, and has C# bind their base lists.
        private readonly Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> _embeddedBases;

        // What GeneratedPart found. Shared too: in a chain of base classes, each would otherwise ask for all those below it again.
        private readonly Dictionary<INamedTypeSymbol, GeneratedMembers> _generatedParts;

        public Builder(INamedTypeSymbol target, Compilation compilation, bool unions, CancellationToken ct)
            : this(
                target, compilation, unions, ct, [with(SymbolEqualityComparer.Default), target.OriginalDefinition],
                [with(SymbolEqualityComparer.IncludeNullability)], [with(SymbolEqualityComparer.IncludeNullability)])
        {
        }

        private Builder(
            INamedTypeSymbol target, Compilation compilation, bool unions, CancellationToken ct,
            HashSet<INamedTypeSymbol> visiting, Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> embeddedBases,
            Dictionary<INamedTypeSymbol, GeneratedMembers> generatedParts)
        {
            _visiting = visiting;
            _embeddedBases = embeddedBases;
            _generatedParts = generatedParts;
            _target = target;
            _compilation = compilation;
            _unions = unions;
            _ct = ct;
            _targetLocation = LocationInfo.From(target.Locations.FirstOrDefault());
            _targetRank = EffectiveRank(target);
            _targetIsStruct = target.IsValueType;
            _targetIsReadOnly = target.IsReadOnly;
            _languageVersion = (target.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.Options as CSharpParseOptions)?.LanguageVersion
                ?? LanguageVersion.Latest;
        }

        private readonly LanguageVersion _languageVersion;

        // The documentation ids of the target's overrides that C# matched with nothing: the ones this run decided on.
        private readonly List<string> _checkedOverrides = [];

        private string TargetMessageName => _target.ToDisplayString(MessageFormat);

        public GenerationResult Run(List<BaseEntry> entries)
        {
            if (SelectMembers(entries) is not ({ } bases, { } existing, { } forwarded))
            {
                return Result(null, null);
            }

            CollectHiddenMembers(bases);
            ReportSharedBaseClasses(bases);
            CheckConstructors(bases);
            if (!_unions)
            {
                Report(Diagnostics.UnionsUnavailable, null, TargetMessageName);
            }

            List<INamedTypeSymbol> cases = CollectCaseTypes(bases);
            string source = Emit(bases, forwarded, existing, cases);
            string hintName = HintName();
            return Result(hintName, source);
        }

        /// <summary>
        /// Decides what the target gets from its bases, in steps that each need what the ones before found out. The interfaces
        /// are in <see cref="_addedInterfaces"/>. Null if the target can't have bases, or none of them can be one.
        /// </summary>
        private (List<BaseInfo> Bases, MemberSet Existing, List<Candidate> Forwarded)? SelectMembers(List<BaseEntry> entries)
        {
            if (!ValidateTarget())
            {
                return null;
            }

            List<BaseInfo> bases = CollectBases(entries);
            if (bases.Count == 0)
            {
                return null;
            }

            _ct.ThrowIfCancellationRequested();

            MemberSet existing = CollectExistingMembers();
            CollectOverrides(bases, existing);
            PrepareBases(bases, existing);
            List<Candidate> forwarded = SelectForwardedMembers(bases, existing);
            SelectInterfaces(bases, forwarded);
            return (bases, existing, forwarded);
        }

        /// <summary>
        /// The members the generator forwards into <paramref name="type"/>, a type of this compilation that uses
        /// multiple inheritance itself. Its generated part isn't visible on the symbol yet (<c>struct Engine : int</c>
        /// gets <c>int.TryFormat</c>), so they are worked out here the same way.
        /// </summary>
        private List<Candidate> GeneratedForwarders(INamedTypeSymbol type) => GeneratedPart(type).Forwarders;

        private GeneratedMembers GeneratedPart(INamedTypeSymbol type)
        {
            // Not remembered: once that type is worked out, the answer is another one.
            if (_visiting.Contains(type.OriginalDefinition))
            {
                return GeneratedMembers.None;
            }

            if (!_generatedParts.TryGetValue(type, out GeneratedMembers? part))
            {
                part = FindGeneratedPart(type);
                _generatedParts.Add(type, part);
            }

            return part;
        }

        /// <summary>What the generated part of another type of this compilation adds to it.</summary>
        private sealed record GeneratedMembers(List<Candidate> Forwarders, List<INamedTypeSymbol> Interfaces)
        {
            public static readonly GeneratedMembers None = new([], []);
        }

        private GeneratedMembers FindGeneratedPart(INamedTypeSymbol type)
        {
            if (!type.ContainingAssembly.IsSameAs(_compilation.Assembly))
            {
                return GeneratedMembers.None;
            }

            List<BaseEntry> entries = RequestedBases(type, _compilation, _ct);
            return entries.Count == 0 ? GeneratedMembers.None : AskFor(type, nested => nested.FindMembers(entries));
        }

        /// <summary>
        /// Asks a builder of its own for another type of this compilation. Until it answers, <see cref="_visiting"/> has the type:
        /// two types that embed each other would ask for each other without end.
        /// </summary>
        private T AskFor<T>(INamedTypeSymbol type, Func<Builder, T> question)
        {
            _visiting.Add(type.OriginalDefinition);
            try
            {
                return question(new Builder(type, _compilation, _unions, _ct, _visiting, _embeddedBases, _generatedParts));
            }
            finally
            {
                _visiting.Remove(type.OriginalDefinition);
            }
        }

        /// <summary>
        /// The embedded bases of a type whose generated part isn't visible yet, to ask what it will have from them. None if the
        /// type is of another project, where the part is visible, or if it's being worked out already.
        /// </summary>
        private List<BaseInfo> BasesToAskFor(INamedTypeSymbol type) =>
            !type.ContainingAssembly.IsSameAs(_compilation.Assembly) || _visiting.Contains(type.OriginalDefinition)
                ? []
                : EmbeddedBases(type).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).Select((b, i) => new BaseInfo(b, i)).ToList();

        /// <summary>The members <see cref="Run"/> forwards and the interfaces it adds, without emitting anything or reporting diagnostics.</summary>
        private GeneratedMembers FindMembers(List<BaseEntry> entries) =>
            SelectMembers(entries) is (_, _, { } forwarded) ? new GeneratedMembers(forwarded, _addedInterfaces) : GeneratedMembers.None;

        private GenerationResult Result(string? hintName, string? source) =>
            new(hintName, source, new EquatableArray<DiagnosticInfo>(_diagnostics));

        private void Report(DiagnosticDescriptor descriptor, LocationInfo? location, params string[] args) =>
            _diagnostics.Add(new DiagnosticInfo(descriptor, location ?? _targetLocation, new EquatableArray<string>(args)));
    }
}
