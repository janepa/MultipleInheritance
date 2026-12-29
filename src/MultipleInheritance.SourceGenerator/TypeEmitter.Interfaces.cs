using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace MultipleInheritance.SourceGenerator;

/// <content>The interfaces of the embedded bases.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        // The interfaces that the generated part lists: those of the embedded bases, as with a real base class.
        private readonly List<INamedTypeSymbol> _addedInterfaces = [];

        // The interfaces, listed by the target or added, that a base implements for the target.
        private readonly List<(INamedTypeSymbol Type, BaseInfo Base)> _implementedInterfaces = [];

        /// <summary>
        /// Decides which interfaces of the embedded bases the target gets: those that exactly one base has and that can be
        /// implemented here, and those that the target implements itself. Reports MI0016, MI0017 and MI0018 for others.
        /// </summary>
        private void SelectInterfaces(List<BaseInfo> bases, List<Candidate> forwarded)
        {
            var owners = new Dictionary<string, List<BaseInfo>>(StringComparer.Ordinal);
            var types = new List<(string Key, INamedTypeSymbol Type)>();
            foreach (BaseInfo b in bases)
            {
                foreach (INamedTypeSymbol type in InterfacesOf(b.Type))
                {
                    string key = InterfaceKey(type);
                    if (!owners.TryGetValue(key, out List<BaseInfo>? list))
                    {
                        owners.Add(key, list = []);
                        types.Add((key, type));
                    }

                    if (!list.Contains(b))
                    {
                        list.Add(b);
                    }
                }
            }

            var available = new HashSet<string>(StringComparer.Ordinal);
            var listed = new List<INamedTypeSymbol>();
            foreach (INamedTypeSymbol type in _target.Interfaces.SelectMany(i => i.AllInterfaces.Insert(0, i)))
            {
                if (available.Add(InterfaceKey(type)))
                {
                    listed.Add(type);

                    // A struct is boxed for the call, so what the call changes would be lost.
                    if (owners.TryGetValue(InterfaceKey(type), out List<BaseInfo>? list)
                        && list.Where(b => !b.IsValueType || b.Type.IsReadOnly).ToList() is { Count: 1 } only)
                    {
                        _implementedInterfaces.Add((type, only[0]));
                    }
                }
            }

            var ofRealBase = new HashSet<string>(
                _target.BaseType is { } realBase ? InterfacesOf(realBase).Select(InterfaceKey) : [], StringComparer.Ordinal);
            available.UnionWith(ofRealBase);

            var problems = new Dictionary<string, string?>(StringComparer.Ordinal);
            var ambiguous = new List<(INamedTypeSymbol Type, List<BaseInfo> Owners)>();

            // An interface after those it extends.
            foreach ((string key, INamedTypeSymbol type) in types.OrderBy(t => t.Type.AllInterfaces.Length))
            {
                _ct.ThrowIfCancellationRequested();
                if (ofRealBase.Contains(key))
                {
                    // The real base class implements it, unless the target does ('new void Dispose()'): then it's listed again.
                    if (!listed.Any(i => InterfaceKey(i) == key) && ImplementsAll(type) && type.GetMembers().Any(IsImplementable))
                    {
                        _addedInterfaces.Add(type);
                    }

                    continue;
                }

                if (available.Contains(key))
                {
                    continue;
                }

                List<BaseInfo> having = owners[key];
                if (InterfaceProblem(type, key, having, forwarded, available, problems, ambiguous.Select(a => a.Type), types, listed) is { } problem)
                {
                    problems.Add(key, problem.Reason);
                    if (problem.IsAmbiguous)
                    {
                        ambiguous.Add((type, having));
                    }

                    continue;
                }

                available.Add(key);
                _addedInterfaces.Add(type);
                if (having.Count == 1)
                {
                    _implementedInterfaces.Add((type, having[0]));
                }
            }

            AddComparison(owners, types, listed);
            ReportInterfaces(types, owners, ambiguous, problems);
            ReportUndisposedBases(owners, ofRealBase);
        }

        // The base that compares objects of the target, as what: 'IComparable<Boat>'.
        private (INamedTypeSymbol Type, BaseInfo Base)? _comparison;

        /// <summary>
        /// To sort a list of amphibious cars, .NET asks for an <c>IComparable&lt;AmphibiousCar&gt;</c>. With a real base class, its
        /// <c>IComparable&lt;Boat&gt;</c> is one. For an embedded base, .NET doesn't know that, so the target gets this interface too.
        /// </summary>
        private void AddComparison(Dictionary<string, List<BaseInfo>> owners, List<(string Key, INamedTypeSymbol Type)> types, List<INamedTypeSymbol> listed)
        {
            List<INamedTypeSymbol> comparables = (_target.BaseType is { } realBase ? InterfacesOf(realBase) : []).Concat(listed).Concat(_addedInterfaces)
                .Where(IsComparable).ToList();
            if (comparables.Any(c => IsTarget(c.TypeArguments[0])))
            {
                return;
            }

            // The nearest of a base: 'IComparable<Boat>' before the 'IComparable<Vessel>' of its base class.
            var found = types
                .Where(t => IsComparable(t.Type) && owners[t.Key].Count == 1 && comparables.Any(c => InterfaceKey(c) == t.Key))
                .Select(t => (t.Type, Base: owners[t.Key][0], Level: LevelOf(t.Type.TypeArguments[0], owners[t.Key][0].Type)))
                .Where(t => t.Level >= 0)
                .OrderBy(t => t.Level)
                .ToList();
            if (found.Select(t => t.Base).Distinct().Count() != 1)
            {
                return;
            }

            INamedTypeSymbol added = found[0].Type.OriginalDefinition.Construct(_target);
            if (!comparables.Any(c => MayBeSame(c, added))) // CS0695
            {
                _comparison = (found[0].Type, found[0].Base);
                _addedInterfaces.Add(added);
            }

            static bool IsComparable(INamedTypeSymbol type) =>
                type is { Name: "IComparable", Arity: 1, ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };

            // Then .NET can use it for the target as it is.
            bool IsTarget(ITypeSymbol type) =>
                type.TypeKind == TypeKind.Interface || type.SpecialType == SpecialType.System_Object || _target.SelfAndBaseTypes.Any(t => t.IsSameAs(type));

            // How far the type is from the base, through its base classes and their own embedded bases; -1 if it isn't one of them.
            int LevelOf(ITypeSymbol type, INamedTypeSymbol baseType)
            {
                int level = 0;
                foreach (INamedTypeSymbol current in baseType.SelfAndBaseTypes.ExceptObject)
                {
                    if (current.IsSameAs(type) || EmbeddedBases(current).Any(b => LevelOf(type, b) >= 0))
                    {
                        return level;
                    }

                    level++;
                }

                return -1;
            }
        }

        /// <summary>Why the target can't have the interface; null if it can. Without a reason, there is nothing to tell the user.</summary>
        private (string? Reason, bool IsAmbiguous)? InterfaceProblem(
            INamedTypeSymbol type, string key, List<BaseInfo> owners, List<Candidate> forwarded, HashSet<string> available,
            Dictionary<string, string?> problems, IEnumerable<INamedTypeSymbol> ambiguous, List<(string Key, INamedTypeSymbol Type)> all, List<INamedTypeSymbol> listed)
        {
            if (!_compilation.IsSymbolAccessibleWithin(type, _target) || IsObsoleteError(type))
            {
                return (null, false);
            }

            if (type.AllInterfaces.Select(InterfaceKey).FirstOrDefault(k => !available.Contains(k)) is { } missing)
            {
                return (problems.TryGetValue(missing, out string? reason) ? reason : null, owners.Count > 1 && ambiguous.Any(i => InterfaceKey(i) == missing));
            }

            // CS0695: 'Crate<T>' can't be both an 'IBox<T>' and an 'IBox<int>'.
            if (type.IsGenericType && all.Select(t => t.Type).Concat(listed).FirstOrDefault(other =>
                other.OriginalDefinition.IsSameAs(type.OriginalDefinition) && InterfaceKey(other) != key && MayBeSame(other, type)) is { } same)
            {
                return ($"'{type.ToDisplayString(MessageFormat)}' and '{same.ToDisplayString(MessageFormat)}' can be the same interface", false);
            }

            // CS8140: an interface that this one extends is listed with other tuple names.
            if (type.AllInterfaces.Any(i => listed.Any(l => InterfaceKey(l) == InterfaceKey(i) && !l.IsSameAs(i))))
            {
                return (null, false);
            }

            if (ImplementsAll(type))
            {
                return null;
            }

            if (owners.Count > 1)
            {
                // Without anything to implement, there is nothing to choose between.
                return type.GetMembers().Where(IsImplementable).All(m => IsSameDefault(m, owners)) ? null : (null, true);
            }

            BaseInfo b = owners[0];
            if (TextInterfaces.Contains(type.ToDisplayString()))
            {
                return ($"'{TargetMessageName}' has a 'ToString()' of its own, and interpolated strings would no longer use it. List the interface if you want that", false);
            }

            // 'IParsable<DateTime>' promises a 'Parse' that returns the type itself.
            if (type.GetMembers().Any(m => m.IsStatic && m.IsAbstract) && type.TypeArguments.Any(a => a.IsSameAs(b.Type) || (a is INamedTypeSymbol n && InheritsFrom(b.Type, n))))
            {
                return ($"its static members are only meant for '{b.Type.ToDisplayString(MessageFormat)}' itself", false);
            }

            foreach (ISymbol member in type.GetMembers().Where(IsImplementable))
            {
                if (IsImplementedByTarget(member) || !NeedsImplementation(member, b) || forwarded.Any(c => c.Base == b && IsImplementedBy(member, c)))
                {
                    continue;
                }

                if (member.IsStatic)
                {
                    return ("its static members can't be inherited", false);
                }

                if (b.IsValueType && !b.Type.IsReadOnly)
                {
                    return ($"'{b.Type.ToDisplayString(MessageFormat)}' is a struct that can change, and calls through the interface would change a copy of it", false);
                }

                if (!IsMentionable(member) || IsObsoleteError(member) || !_compilation.IsSymbolAccessibleWithin(member, _target))
                {
                    return ($"'{_target.Name}' can't implement its member '{member.Name}'", false);
                }
            }

            return null;
        }

        /// <summary>
        /// What text formatting asks an object for before it calls <c>ToString()</c>. The target doesn't inherit
        /// <c>ToString()</c> from an embedded base, so <c>$"{x}"</c> must not show the text of one either.
        /// </summary>
        private static readonly HashSet<string> TextInterfaces =
        [
with(StringComparer.Ordinal),             "System.IFormattable", "System.ISpanFormattable", "System.IUtf8SpanFormattable", "System.IConvertible",
        ];

        /// <summary>One message for each reason, and one for each interface that several bases have.</summary>
        private void ReportInterfaces(
            List<(string Key, INamedTypeSymbol Type)> types, Dictionary<string, List<BaseInfo>> owners,
            List<(INamedTypeSymbol Type, List<BaseInfo> Owners)> ambiguous, Dictionary<string, string?> problems)
        {
            foreach ((INamedTypeSymbol type, List<BaseInfo> having) in ambiguous)
            {
                // MI0002 already asks for the members, and an interface comes with those it extends.
                bool isReported = type.AllInterfaces.Insert(0, type).SelectMany(i => i.GetMembers()).Any(m =>
                    _reportedAmbiguities.Contains(m is IMethodSymbol method ? MethodKey(method) : m is IPropertySymbol { IsIndexer: true } ? "this[]" : m.Name));
                if (!isReported && !ambiguous.Any(o => o.Type.AllInterfaces.Contains(type, SymbolEqualityComparer.Default)))
                {
                    Report(
                        Diagnostics.AmbiguousInterface, null, type.ToDisplayString(MessageFormat),
                        having[0].Type.ToDisplayString(MessageFormat), having[1].Type.ToDisplayString(MessageFormat), TargetMessageName);
                }
            }

            foreach (IGrouping<(BaseInfo, string), INamedTypeSymbol> group in types
                .Where(t => problems.TryGetValue(t.Key, out string? reason) && reason is not null)
                .GroupBy(t => (owners[t.Key][0], problems[t.Key]!), t => t.Type))
            {
                List<string> names = group.Select(i => $"'{i.ToDisplayString(MessageFormat)}'").ToList();
                string text = names.Count == 1 ? names[0]
                    : names.Count <= 4 ? $"{string.Join(", ", names.Take(names.Count - 1))} and {names[names.Count - 1]}"
                    : $"{string.Join(", ", names.Take(3))} and {(names.Count - 3)} more interfaces";
                Report(Diagnostics.InterfaceNotInherited, null, TargetMessageName, text, group.Key.Item1.Type.ToDisplayString(MessageFormat), group.Key.Item2);
            }
        }

        /// <summary>
        /// The real base class implements <c>IDisposable</c> for the whole object and doesn't know the embedded bases. A type
        /// with a <c>Dispose</c> of its own, of any kind, takes care of it.
        /// </summary>
        private void ReportUndisposedBases(Dictionary<string, List<BaseInfo>> owners, HashSet<string> ofRealBase)
        {
            if (_target.GetMembers().Any(m => m.Name.Substring(m.Name.LastIndexOf('.') + 1).StartsWith("Dispose", StringComparison.Ordinal)))
            {
                return;
            }

            var reported = new HashSet<BaseInfo>();
            foreach ((string type, string method) in new[] { ("System.IDisposable", "Dispose"), ("System.IAsyncDisposable", "DisposeAsync") })
            {
                string key = _compilation.GetTypeByMetadataName(type) is { } symbol ? InterfaceKey(symbol) : "";
                if (!ofRealBase.Contains(key) || !owners.TryGetValue(key, out List<BaseInfo>? having))
                {
                    continue;
                }

                foreach (BaseInfo b in having.Where(reported.Add))
                {
                    Report(
                        Diagnostics.BaseNotDisposed, null, TargetMessageName, _target.BaseType!.ToDisplayString(MessageFormat),
                        b.Type.ToDisplayString(MessageFormat), method);
                }
            }
        }

        /// <summary>
        /// All interfaces of a type, with those that the generated parts of the type and of its base classes add. Without the
        /// ones that only the generated code uses.
        /// </summary>
        private IEnumerable<INamedTypeSymbol> InterfacesOf(INamedTypeSymbol type)
        {
            var interfaces = new List<INamedTypeSymbol>(type.AllInterfaces);
            foreach (INamedTypeSymbol current in type.SelfAndBaseTypes)
            {
                interfaces.AddRange(GeneratedPart(current).Interfaces);
            }

            return interfaces.Where(i => i.TypeKind == TypeKind.Interface && !IsGeneratedInterface(i)).Select(i => (INamedTypeSymbol)WithoutDynamic(i, tupleNames: true));
        }

        private static bool IsGeneratedInterface(INamedTypeSymbol type) =>
            type.ToDisplayString(KeyFormat) is InterfaceName or "global::" + UnionInterfaceName
            || (type.ContainingType is not null && (type.Name == "IUnionMembers" || type.Name.StartsWith("__BaseOf", StringComparison.Ordinal)));

        /// <summary>Equal for what is one interface at run time: <c>IList&lt;(int A, int B)&gt;</c> and <c>IList&lt;(int, int)&gt;</c>.</summary>
        private static string InterfaceKey(INamedTypeSymbol type) => TypeKey(type);

        /// <summary>The type without <c>dynamic</c> and names of tuple elements, which an attribute can't mention (CS8970).</summary>
        private ITypeSymbol WithoutNames(ITypeSymbol type) => WithoutDynamic(type, tupleNames: false);

        /// <summary>A type can't list <c>IEnumerable&lt;dynamic&gt;</c> (CS1966), but <c>IEnumerable&lt;object&gt;</c> is the same.</summary>
        private ITypeSymbol WithoutDynamic(ITypeSymbol type, bool tupleNames)
        {
            switch (type)
            {
                case IDynamicTypeSymbol:
                    return _compilation.ObjectType.WithNullableAnnotation(type.NullableAnnotation);

                case IArrayTypeSymbol array:
                    return _compilation.CreateArrayTypeSymbol(WithoutDynamic(array.ElementType, tupleNames), array.Rank, array.ElementNullableAnnotation)
                        .WithNullableAnnotation(array.NullableAnnotation);

                case INamedTypeSymbol { IsTupleType: true, TupleElements.Length: > 1 } tuple: // not 'ValueTuple<int>'
                    return _compilation.CreateTupleTypeSymbol(
                        tuple.TupleElements.Select(e => WithoutDynamic(e.Type, tupleNames)).ToImmutableArray(),
                        tuple.TupleElements.Select(e => tupleNames && e.IsExplicitlyNamedTupleElement ? e.Name : null).ToImmutableArray())
                        .WithNullableAnnotation(tuple.NullableAnnotation);

                case INamedTypeSymbol { IsGenericType: true, IsUnboundGenericType: false } named when named.TypeArguments.Length > 0:
                    INamedTypeSymbol definition = named.ContainingType is { IsGenericType: true } outer
                        ? ((INamedTypeSymbol)WithoutDynamic(outer, tupleNames)).GetTypeMembers(named.Name, named.Arity).First()
                        : named.ConstructedFrom;
                    return definition.Construct(named.TypeArguments.Select(a => WithoutDynamic(a, tupleNames)).ToImmutableArray(), named.TypeArgumentNullableAnnotations)
                        .WithNullableAnnotation(named.NullableAnnotation);

                case INamedTypeSymbol { ContainingType: { IsGenericType: true } container } nested:
                    return ((INamedTypeSymbol)WithoutDynamic(container, tupleNames)).GetTypeMembers(nested.Name, 0).First().WithNullableAnnotation(nested.NullableAnnotation);

                default:
                    return type;
            }
        }

        /// <summary>Whether the types are the same for some type arguments.</summary>
        private static bool MayBeSame(ITypeSymbol left, ITypeSymbol right) => (left, right) switch
        {
            (ITypeParameterSymbol, _) or (_, ITypeParameterSymbol) => true,
            (IArrayTypeSymbol a, IArrayTypeSymbol b) => a.Rank == b.Rank && MayBeSame(a.ElementType, b.ElementType),
            (INamedTypeSymbol { IsGenericType: true } a, INamedTypeSymbol { IsGenericType: true } b) =>
                a.OriginalDefinition.IsSameAs(b.OriginalDefinition) && a.TypeArguments.Zip(b.TypeArguments, MayBeSame).All(same => same),
            _ => TypeKey(left) == TypeKey(right),
        };

        /// <summary>Whether it's a member that a type implements, or can: not an accessor, a nested type or a helper method.</summary>
        private static bool IsImplementable(ISymbol member) =>
            (member.IsAbstract || member.IsVirtual)
            && (member is IPropertySymbol or IEventSymbol
                || member is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.UserDefinedOperator or MethodKind.Conversion });

        /// <summary>Whether the target itself declares everything that the interface needs.</summary>
        private bool ImplementsAll(INamedTypeSymbol type) => type.GetMembers().Where(m => IsImplementable(m) && m.IsAbstract).All(IsImplementedByTarget)
            && type.GetMembers().Any(m => IsImplementable(m) && IsImplementedByTarget(m));

        private bool IsImplementedByTarget(ISymbol member)
        {
            string container = TypeKey(member.ContainingType);
            return _target.GetMembers().Any(own => own switch
            {
                IMethodSymbol m => m.ExplicitInterfaceImplementations.Any(IsMember) || CanImplement(m, member),
                IPropertySymbol p => p.ExplicitInterfaceImplementations.Any(IsMember) || CanImplement(p, member),
                IEventSymbol e => e.ExplicitInterfaceImplementations.Any(IsMember) || CanImplement(e, member),
                _ => false,
            });

            bool IsMember(ISymbol implemented) => implemented.Name == member.Name && TypeKey(implemented.ContainingType) == container && (implemented, member) switch
            {
                (IMethodSymbol a, IMethodSymbol b) => MethodKey(a) == MethodKey(b),
                (IPropertySymbol a, IPropertySymbol b) => IndexerKey(a) == IndexerKey(b),
                _ => implemented.Kind == member.Kind,
            };
        }

        /// <summary>Whether the base has an implementation that the target would not get by itself: a default one comes with the interface.</summary>
        private static bool NeedsImplementation(ISymbol member, BaseInfo b) =>
            member.IsAbstract
            || !b.Type.AllInterfaces.Contains(member.ContainingType, SymbolEqualityComparer.Default) // from the base's own generated part
            || b.Type.FindImplementationForInterfaceMember(member)?.ContainingType.TypeKind is not (null or TypeKind.Interface);

        private static bool IsSameDefault(ISymbol member, List<BaseInfo> owners)
        {
            ISymbol? first = owners[0].Type.FindImplementationForInterfaceMember(member);
            return !member.IsAbstract
                && first?.ContainingType.TypeKind == TypeKind.Interface
                && owners.All(b => b.Type.FindImplementationForInterfaceMember(member).IsSameAs(first));
        }

        /// <summary>Whether the forwarder of a member of the base is what the base implements the interface member with.</summary>
        private bool IsImplementedBy(ISymbol member, Candidate candidate)
        {
            if (!Implements(candidate, member))
            {
                return false;
            }

            // 'void IDisposable.Dispose()' next to another, public 'Dispose()', or a 'new' one that hides the implementation.
            ISymbol? implementation = candidate.Base.Type.FindImplementationForInterfaceMember(member);
            return implementation is null || IsOrOverrides(candidate.Symbol, implementation) || IsOrOverrides(implementation, candidate.Symbol);

            static bool IsOrOverrides(ISymbol? symbol, ISymbol other)
            {
                for (; symbol is not null; symbol = symbol.OverriddenMember)
                {
                    if (symbol.IsSameAs(other))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>Whether C# lets the forwarder of a base's member implement the interface member.</summary>
        private bool Implements(Candidate candidate, ISymbol member) =>
            CanImplement(candidate.Symbol, member, candidate.GetOnly)
            && !TypesOf(candidate.Symbol).Any(IsLessAccessible) // then the forwarder isn't public
            && !(candidate.Symbol is IPropertySymbol { SetMethod.IsInitOnly: true } property && InitStatement(candidate, property, isTest: true) is null);

        private static IEnumerable<ITypeSymbol> TypesOf(ISymbol member) => member switch
        {
            IMethodSymbol m => m.Parameters.Select(p => p.Type).Append(m.ReturnType),
            IPropertySymbol p => p.Parameters.Select(x => x.Type).Append(p.Type),
            IEventSymbol e => [e.Type],
            IFieldSymbol f => [f.Type],
            _ => [],
        };

        /// <summary>Whether a member with this declaration, in the target, implements the interface member.</summary>
        private static bool CanImplement(ISymbol symbol, ISymbol member, bool getOnly = false) =>
            symbol.Kind == member.Kind && symbol.DeclaredAccessibility == Accessibility.Public && symbol.IsStatic == member.IsStatic && (symbol, member) switch
            {
                (IMethodSymbol own, IMethodSymbol m) => own.MethodKind == m.MethodKind && MethodKey(own) == MethodKey(m)
                    && own.RefKind == m.RefKind && TypeKey(own.ReturnType) == TypeKey(m.ReturnType),
                (IPropertySymbol own, IPropertySymbol p) => own.IsIndexer == p.IsIndexer
                    && (p.IsIndexer ? IndexerKey(own) == IndexerKey(p) : own.Name == p.Name)
                    && own.RefKind == p.RefKind && TypeKey(own.Type) == TypeKey(p.Type)
                    && (p.GetMethod is null || own.GetMethod?.DeclaredAccessibility == Accessibility.Public)
                    && (p.SetMethod is null || (own.SetMethod?.DeclaredAccessibility == Accessibility.Public && own.SetMethod.IsInitOnly == p.SetMethod.IsInitOnly && !getOnly)),
                (IEventSymbol own, IEventSymbol e) => own.Name == e.Name && TypeKey(own.Type) == TypeKey(e.Type),
                _ => false,
            };

        /// <summary>Whether generated code can repeat the interface member.</summary>
        private bool IsMentionable(ISymbol member) => member switch
        {
            IMethodSymbol m => !m.IsVararg && IsForwardable(m.ReturnType) && m.Parameters.All(p => IsForwardable(p.Type)),
            IPropertySymbol p => IsForwardable(p.Type) && p.Parameters.All(x => IsForwardable(x.Type)),
            IEventSymbol => true,
            _ => false,
        };

        /// <summary>
        /// Writes what public members can't do for an interface, because the base implements it explicitly or returns something
        /// more specific: <c>IEnumerable&lt;Boat&gt;</c> of <c>class Fleet : Company, List&lt;Boat&gt;</c>.
        /// </summary>
        private void EmitInterfaceMembers(CodeWriter w, List<Candidate> forwarded)
        {
            if (_comparison is { } comparison)
            {
                string compared = comparison.Type.TypeArguments[0].WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(KeyFormat);
                string call = $"(({comparison.Type.ToDisplayString(KeyFormat)})this).CompareTo";
                w.Line($"int global::System.IComparable<{TargetSelfName}>.CompareTo({TargetSelfName}{(_targetIsStruct ? "" : "?")} other)");
                w.Line(_targetIsStruct ? $"    => {call}(({compared})other.{comparison.Base.FieldName});"
                    : comparison.Type.TypeArguments[0].IsValueType ? $"    => other is null ? 1 : {call}(({compared})other.{comparison.Base.FieldName});"
                    : $"    => {call}((({compared}?)other?.{comparison.Base.FieldName})!);");
                w.Line();
            }

            foreach ((INamedTypeSymbol type, BaseInfo b) in _implementedInterfaces)
            {
                if (!_compilation.IsSymbolAccessibleWithin(type, _target))
                {
                    continue;
                }

                bool isAdded = _addedInterfaces.Contains(type, SymbolEqualityComparer.Default);
                string receiver = $"(({type.ToDisplayString(KeyFormat)})this.{b.FieldName})";
                foreach (ISymbol member in type.GetMembers().Where(m => !m.IsStatic && IsImplementable(m)))
                {
                    // For an interface that the target lists, members of its real base class and of other bases count too.
                    ISymbol? existing = isAdded ? null : _target.FindImplementationForInterfaceMember(member);
                    if (existing?.ContainingType.TypeKind is not (null or TypeKind.Interface)
                        || IsImplementedByTarget(member)
                        || !NeedsImplementation(member, b)
                        || forwarded.Any(c => c.Base == b ? IsImplementedBy(member, c) : !isAdded && Implements(c, member))
                        || !IsMentionable(member))
                    {
                        continue;
                    }

                    using (Renaming(member))
                    {
                        EmitInterfaceMember(w, b, type.ToDisplayString(KeyFormat) + ".", receiver, member);
                    }
                }
            }
        }

        private void EmitInterfaceMember(CodeWriter w, BaseInfo b, string prefix, string receiver, ISymbol member)
        {
            switch (member)
            {
                case IMethodSymbol method:
                {
                    string typeParameters = TypeParameterList(method.TypeParameters);
                    w.Line($"{RefReturnModifier(method.RefKind)}{TypeText(method.ReturnType)} {prefix}{Escape(method.Name)}{typeParameters}"
                        + "(" + string.Join(", ", method.Parameters.Select(FormatParameter)) + ")" + OverrideConstraints(method.TypeParameters));
                    w.Line($"    => {RefReturnPrefix(method.RefKind)}{receiver}.{Escape(method.Name)}{typeParameters}"
                        + "(" + string.Join(", ", method.Parameters.Select(p => FormatArgument(p))) + ");");
                    break;
                }

                case IPropertySymbol property:
                {
                    string arguments = string.Join(", ", property.Parameters.Select(p => FormatArgument(p)));
                    string target = property.IsIndexer ? $"{receiver}[{arguments}]" : $"{receiver}.{Escape(property.Name)}";
                    w.Line($"{RefReturnModifier(property.RefKind)}{property.Type.ToDisplayString(TypeFormat)} {prefix}"
                        + (property.IsIndexer ? $"this[{string.Join(", ", property.Parameters.Select(FormatParameter))}]" : Escape(property.Name)));
                    w.Open();
                    if (property.GetMethod is not null)
                    {
                        w.Line($"get => {RefReturnPrefix(property.RefKind)}{target};");
                    }

                    if (property.SetMethod is { } setter)
                    {
                        // Through the interface nobody can call 'init' on an object that exists already.
                        w.Line(setter.IsInitOnly ? "init => throw new global::System.NotSupportedException();" : $"set => {target} = value;");
                    }

                    w.Close();
                    break;
                }

                case IEventSymbol @event:
                {
                    string target = $"{receiver}.{Escape(@event.Name)}";
                    w.Line($"event {@event.Type.ToDisplayString(TypeFormat)} {prefix}{Escape(@event.Name)}");
                    w.Open();
                    EmitEventAccessors(w, b, @event, implements: @event, $"{target} += value;", $"{target} -= value;");
                    w.Close();
                    break;
                }
            }

            w.Line();
        }

        private const string Hidden = "[global::System.Diagnostics.DebuggerBrowsable(global::System.Diagnostics.DebuggerBrowsableState.Never)]";

        private const string EditorHidden = "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]";

        private const string OwnerField = "__owner";

        private const string OwnerName = "__Owner";

        private const string IsCopyName = "__IsCopy";

        private const string CopyForMethodName = "__CopyFor";
    }
}
