using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.SourceGenerator;

/// <content>Which members of the bases the type gets.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        private MemberSet CollectExistingMembers()
        {
            var existing = new MemberSet();
            existing.OtherNames.Add(_target.Name); // CS0542: members cannot share the type's name
            if (_target.IsRecord)
            {
                existing.OtherNames.Add("Clone"); // CS8859: a record cannot have one
            }

            foreach (ITypeParameterSymbol typeParameter in _target.TypeParameters)
            {
                existing.OtherNames.Add(typeParameter.Name);
            }

            foreach (ISymbol member in _target.GetMembers())
            {
                existing.Add(member);
            }

            foreach (INamedTypeSymbol type in _target.BaseTypes)
            {
                foreach (ISymbol member in type.GetMembers())
                {
                    if (member.DeclaredAccessibility != Accessibility.Private)
                    {
                        existing.Add(member);
                    }
                }

                // A real base class wins, also with what its generated part will have.
                foreach (Candidate forwarded in GeneratedForwarders(type))
                {
                    existing.Add(forwarded.Symbol);
                }
            }

            return existing;
        }

        private void AssignBaseNames(List<BaseInfo> bases, MemberSet existing)
        {
            var usedParameterNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (IParameterSymbol parameter in PrimaryConstructor()?.Parameters ?? Enumerable.Empty<IParameterSymbol>())
            {
                usedParameterNames.Add(parameter.Name);
            }

            usedParameterNames.UnionWith(RealBaseConstructors().SelectMany(c => c.Parameters).Select(p => p.Name));
            foreach (BaseInfo info in bases)
            {
                string simpleName = info.Type.Name;
                bool duplicateName = bases.Count(b => b.Type.Name == simpleName) > 1;
                string suffix = duplicateName ? info.Index.ToString(CultureInfo.InvariantCulture) : "";

                string accessor = $"As{simpleName}{suffix}";
                if (!existing.Contains(accessor))
                {
                    info.AccessorName = accessor;
                    existing.OtherNames.Add(accessor);
                }

                string parameter = char.ToLowerInvariant(simpleName[0]) + simpleName.Substring(1) + suffix;
                while (!usedParameterNames.Add(parameter))
                {
                    parameter += "_";
                }

                info.ParameterName = parameter;
                info.OverridesName = $"__OverridesOf{simpleName}{suffix}";
                info.BaseCallsName = $"__BaseOf{simpleName}{suffix}";

                // Field initializer used by every constructor that does not chain to another one.
                if (info.IsAlwaysSubclass)
                {
                    info.HasDefaultInitializer = true; // created on first use, as the subclass
                    info.CanBeSubclass = _languageVersion >= LanguageVersion.CSharp12;
                }
                else if (info.IsValueType)
                {
                    bool hasExplicitParameterless = info.Type.InstanceConstructors
                        .Any(c => c.Parameters.Length == 0 && !c.IsImplicitlyDeclared);
                    if (hasExplicitParameterless && !HasRequiredMembers(info.Type))
                    {
                        info.InitializerExpression = $"new {info.Display}()";
                    }

                    info.HasDefaultInitializer = true;
                }
                else if (IsDefaultConstructible(info.Type))
                {
                    info.InitializerExpression = $"new {info.Display}()";
                    info.HasDefaultInitializer = true;
                }
                else if (NullArgumentsConstructor(info.Type) is { } constructor)
                {
                    // 'new WeakReference(null)': a constructor whose parameters all accept null.
                    IEnumerable<string> arguments = constructor.Parameters
                        .Where(p => !p.IsOptional && !p.IsParams)
                        .Select(p => $"default({p.Type.ToDisplayString(TypeFormat)})");
                    info.InitializerExpression = $"new {info.Display}({string.Join(", ", arguments)})";
                    info.HasDefaultInitializer = true;
                }
                else if (!info.IsOverridden && SharedDefault(info.Type) is { } shared)
                {
                    // 'TimeZoneInfo.Utc', 'TimeProvider.System', 'DBNull.Value': the type's own default instance.
                    info.InitializerExpression = $"{info.Display}.{Escape(shared.Name)}";
                    info.HasDefaultInitializer = true;
                    info.IsSharedDefault = true;
                }
                else if (info.IsCreatedAsSubclass || info.IsCreatedAsPlainSubclass)
                {
                    info.InitializerExpression = $"new {info.OverridesName}{(info.IsCreatedAsSubclass ? "(owner)" : "()")}";
                    info.HasDefaultInitializer = true;
                }

                if (info is { IsValueType: false, IsAlwaysSubclass: false, IsSharedDefault: false } && !_targetIsStruct && _languageVersion >= LanguageVersion.CSharp12)
                {
                    info.BaseConstructorArguments = info.InitializerExpression is null ? null : SubclassConstructorArguments(info.Type);
                    if (info.InitializerExpression is null || info.BaseConstructorArguments is not null)
                    {
                        info.CreatingConstructors.AddRange(CreatingConstructors(info.Type));
                    }

                    info.CanBeSubclass = info.BaseConstructorArguments is not null || info.CreatingConstructors.Count > 0;
                }
            }
        }

        /// <summary>Names of static members that hold a type's default instance, in order of preference.</summary>
        private static readonly string[] SharedDefaultNames = ["Empty", "Default", "Instance", "Value", "Null", "System", "Utc", "Invariant", "InvariantCulture"];

        /// <summary>A non-abstract type's accessible constructor whose required parameters all accept null.</summary>
        private IMethodSymbol? NullArgumentsConstructor(INamedTypeSymbol type)
        {
            if (type.IsAbstract || HasRequiredMembers(type))
            {
                return null;
            }

            return type.InstanceConstructors
                .Where(c => c.Parameters.Length > 0 && !IsObsolete(c) && c.Parameters.All(AcceptsNull))
                .OrderBy(c => c.Parameters.Length)
                .FirstOrDefault(c => _compilation.IsSymbolAccessibleWithin(c, _target));
        }

        private static bool AcceptsNull(IParameterSymbol p) =>
            p.IsOptional || p.IsParams
            || p.RefKind == RefKind.None
                && (p.Type is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.Annotated }
                    || p.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T);

        /// <summary>A static, read-only member of the type that holds an instance of it, like <c>TimeZoneInfo.Utc</c>.</summary>
        private ISymbol? SharedDefault(INamedTypeSymbol type)
        {
            foreach (string name in SharedDefaultNames)
            {
                foreach (ISymbol member in type.GetMembers(name))
                {
                    ITypeSymbol? memberType = member switch
                    {
                        IFieldSymbol { IsStatic: true, IsReadOnly: true } field => field.Type,
                        IPropertySymbol { IsStatic: true, IsIndexer: false, GetMethod: not null, SetMethod: null, ReturnsByRef: false, ReturnsByRefReadonly: false } property => property.Type,
                        _ => null,
                    };
                    if (memberType is not null
                        && memberType.IsSameAs(type)
                        && !IsObsolete(member)
                        && _compilation.IsSymbolAccessibleWithin(member, _target))
                    {
                        return member;
                    }
                }
            }

            return null;
        }

        private static bool IsObsolete(ISymbol symbol) => symbol.GetAttributes().Any(IsObsoleteAttribute);

        /// <summary><c>[Obsolete("…", error: true)]</c>: no code can use the member, not even with the warning turned off.</summary>
        private static bool IsObsoleteError(ISymbol symbol) =>
            symbol.GetAttributes().Any(a => IsObsoleteAttribute(a) && a.ConstructorArguments.Length == 2 && a.ConstructorArguments[1].Value is true);

        private static bool IsObsoleteAttribute(AttributeData attribute) =>
            attribute.AttributeClass is { Name: "ObsoleteAttribute", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };

        /// <summary>The constructor that <c>new T()</c> or <c>: base()</c> calls; null if arguments are needed.</summary>
        private IMethodSymbol? ConstructorWithoutArguments(INamedTypeSymbol type) =>
            NeedsBases(type) ? null : type.InstanceConstructors
                .Where(c => c.Parameters.All(p => p.IsOptional || p.IsParams) && !IsObsoleteError(c))
                .OrderBy(c => c.Parameters.Length)
                .FirstOrDefault(c => _compilation.IsSymbolAccessibleWithin(c, _target));

        /// <summary>The types that <see cref="NeedsBases"/> is looking at.</summary>
        private readonly HashSet<INamedTypeSymbol> _needsBases = [with(SymbolEqualityComparer.Default)];

        /// <summary>
        /// Whether a type of this compilation that declares no constructor will get one that takes some of its bases,
        /// because they have no default. It isn't visible here: the type still seems to have C#'s parameterless one.
        /// </summary>
        private bool NeedsBases(INamedTypeSymbol type)
        {
            if (type.TypeKind != TypeKind.Class
                || !type.ContainingAssembly.IsSameAs(_compilation.Assembly)
                || type.InstanceConstructors.Any(c => !c.IsImplicitlyDeclared)
                || !_needsBases.Add(type))
            {
                return false;
            }

            try
            {
                // One with overrides is created as the generated subclass, and so is an abstract one that has all its members.
                return EmbeddedBases(type).Any(b => b.TypeKind == TypeKind.Class
                        && !IsDefaultConstructible(b) && NullArgumentsConstructor(b) is null && SharedDefault(b) is null
                        && !(b.IsAbstract && SubclassConstructorArguments(b) is not null && (type.IsAbstract || UnimplementedMembers(b, []).Count == 0)))
                    && !type.GetMembers().Any(m => m.OverridesNothing);
            }
            finally
            {
                _needsBases.Remove(type);
            }
        }

        /// <summary>
        /// The constructors of the real base class that the generated ones pass arguments to, when it has none without:
        /// <c>class Van(string model)</c>. Empty when <c>: base()</c> works, and for a type with a primary constructor,
        /// which has the arguments in its base list.
        /// </summary>
        private List<IMethodSymbol> RealBaseConstructors()
        {
            if (!RealBaseNeedsArguments() || PrimaryConstructor() is not null)
            {
                return [];
            }

            INamedTypeSymbol type = _target.BaseType!;
            return type.InstanceConstructors
                .Where(c => c.Parameters.Length > 0 && !c.IsVararg && !IsObsoleteError(c)
                    && c.Parameters.All(p => IsForwardable(p.Type))
                    && !(type.IsRecord && c.Parameters.Length == 1 && c.Parameters[0].Type.IsSameAs(type)) // copies a record
                    && _compilation.IsSymbolAccessibleWithin(c, _target))
                .ToList();
        }

        private bool RealBaseNeedsArguments() =>
            !_targetIsStruct && _target.BaseType is { TypeKind: TypeKind.Class, SpecialType: not SpecialType.System_Object } type
            && ConstructorWithoutArguments(type) is null;

        private bool IsDefaultConstructible(INamedTypeSymbol type)
        {
            if (type.IsAbstract)
            {
                return false;
            }

            IMethodSymbol? constructor = ConstructorWithoutArguments(type);
            if (constructor is null)
            {
                return false;
            }

            bool setsRequired = constructor.GetAttributes()
                .Any(a => a.AttributeClass?.Name == "SetsRequiredMembersAttribute");
            return setsRequired || !HasRequiredMembers(type);
        }

        private static bool HasRequiredMembers(INamedTypeSymbol type)
        {
            foreach (INamedTypeSymbol current in type.SelfAndBaseTypes)
            {
                foreach (ISymbol member in current.GetMembers())
                {
                    if (member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true })
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private List<Candidate> SelectForwardedMembers(List<BaseInfo> bases, MemberSet existing)
        {
            var candidates = new List<Candidate>();
            foreach (BaseInfo info in bases)
            {
                info.Members.AddRange(CollectCandidates(info));
                candidates.AddRange(info.Members);
            }

            // Ambiguity: the same signature from two bases, or a property/field/event name that
            // another base also uses. Like C++, ambiguous members are not usable unqualified.
            var ambiguousKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (IGrouping<string, Candidate> group in candidates.GroupBy(c => $"{c.Kind}:{c.Key}"))
            {
                List<BaseInfo> owners = group.Select(c => c.Base).Distinct().ToList();
                if (owners.Count > 1)
                {
                    ambiguousKeys.Add(group.Key);
                    ReportAmbiguity(group.First(), owners, existing);
                }
            }

            var ambiguousNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (IGrouping<string, Candidate> group in candidates.Where(c => c.Kind != CandidateKind.Indexer).GroupBy(c => c.Name))
            {
                List<BaseInfo> owners = group.Select(c => c.Base).Distinct().ToList();
                bool hasNonMethod = group.Any(c => c.Kind == CandidateKind.Other);
                bool alreadyReported = group.Any(c => ambiguousKeys.Contains($"{c.Kind}:{c.Key}"));
                if (owners.Count > 1 && hasNonMethod)
                {
                    ambiguousNames.Add(group.Key);
                    if (!alreadyReported)
                    {
                        ReportAmbiguity(group.First(), owners, existing);
                    }
                }
            }

            var accessors = new HashSet<string>(
                candidates.Where(c => c.Kind == CandidateKind.Other).Select(c => c.Name).Concat(existing.OtherNames).SelectMany(n => AccessorPrefixes.Select(p => p + n)),
                StringComparer.Ordinal);
            var selected = new List<Candidate>();
            foreach (Candidate candidate in candidates)
            {
                if (ambiguousKeys.Contains($"{candidate.Kind}:{candidate.Key}") || ambiguousNames.Contains(candidate.Name))
                {
                    continue;
                }

                bool clashes = candidate.Kind switch
                {
                    CandidateKind.Method => existing.MethodKeys.Contains(candidate.Key) || existing.OtherNames.Contains(candidate.Name) || accessors.Contains(candidate.Name),
                    CandidateKind.Indexer => existing.IndexerKeys.Contains(candidate.Key),
                    // A property 'Speed' is also the methods 'get_Speed' and 'set_Speed' (CS0082).
                    _ => existing.Contains(candidate.Name) || AccessorPrefixes.Any(p => existing.MethodNames.Contains(p + candidate.Name)),
                };

                if (!clashes)
                {
                    selected.Add(candidate);
                }
            }

            selected.AddRange(SelectRestrictedMembers(bases, existing, candidates));
            selected.AddRange(_openMembers);
            RankOverloads(selected, bases);
            for (int i = 0; i < selected.Count; i++)
            {
                if (!selected[i].IsLeftOpen && CanBeVirtual(selected[i]))
                {
                    selected[i] = selected[i] with { IsVirtual = true };
                    selected[i].Base.VirtualForwarders.Add(selected[i]);
                }
            }

            return selected;
        }

        /// <summary>
        /// Whether the forwarder can be virtual, so that a class derived from the target can override the member: it's virtual
        /// in the base, and the base can be a generated subclass, whose code calls the override too.
        /// </summary>
        private bool CanBeVirtual(Candidate candidate)
        {
            ISymbol member = candidate.Symbol;
            return (candidate.Base.IsOverridden || candidate.Base.CanBeSubclass)
                && !_target.IsSealed
                && member is IMethodSymbol or IPropertySymbol or IEventSymbol
                && !member.IsStatic && !member.IsSealed && !member.IsAbstract
                && (candidate.Forwarder is null ? member.IsVirtual || member.IsOverride : candidate.ForwarderIsVirtual)
                // C# has one 'Item' per class, whatever the base calls its indexer.
                && !(candidate.Kind == CandidateKind.Indexer && candidate.Base.Members.Any(c => c.Name == "Item"))
                && OverrideAccessibility(member) is not null
                && !TypesIn(member).Any(IsLessAccessible) // the forwarder is less accessible than an override has to be
                && !IsObsoleteError(member)
                && !member.IsRecordEquality
                && !(member is IPropertySymbol { GetMethod: { } getter } && IsObsoleteError(getter))
                && !IsHiddenInBase(candidate);
        }

        /// <summary>
        /// Whether a class between the base and the member hides it, with another kind of member or with a <c>new</c> one that
        /// callers don't reach (<c>protected new virtual void Moor()</c>): a subclass can't override it then.
        /// </summary>
        private static bool IsHiddenInBase(Candidate candidate)
        {
            INamedTypeSymbol declaring = candidate.Forwarder ?? candidate.Symbol.ContainingType;
            return candidate.Base.Type.SelfAndBaseTypes.TakeWhile(t => !t.IsSameAs(declaring)).Any(type => type.GetMembers(candidate.Symbol.Name).Any(m => m.DeclaredAccessibility != Accessibility.Private
                && (m.Kind != candidate.Symbol.Kind || (!m.IsOverride && HasSameSignature(m, candidate.Symbol)))));
        }

        /// <summary>
        /// The members that callers don't reach through an object of the base: protected and internal ones, static ones and
        /// constants. Public members take precedence. Two bases often have the same one (<c>Dispose(bool)</c>,
        /// <c>Empty</c>) without anyone wanting it from the target, so one that is ambiguous is left out without MI0002.
        /// </summary>
        private List<Candidate> SelectRestrictedMembers(List<BaseInfo> bases, MemberSet existing, List<Candidate> open)
        {
            var candidates = new List<Candidate>();
            foreach (BaseInfo info in bases)
            {
                List<Candidate> members = CollectRestrictedCandidates(info).ToList();
                info.Members.AddRange(members.Where(c => !c.Symbol.IsStatic));
                candidates.AddRange(members);
            }

            var taken = new MemberSet(existing);
            foreach (Candidate candidate in open)
            {
                taken.Add(candidate.Symbol);
            }

            var selected = new List<Candidate>();
            foreach (IGrouping<string, Candidate> name in candidates.GroupBy(c => c.Name))
            {
                bool onlyMethods = name.All(c => c.Kind != CandidateKind.Other);
                foreach (Candidate candidate in name)
                {
                    // A static member that both bases have from the same ancestor is one member.
                    bool ambiguous = name.Any(c => c.Base != candidate.Base
                        && (!onlyMethods || c.Key == candidate.Key)
                        && !(c.Symbol.IsStatic && c.Symbol.IsSameAs(candidate.Symbol)));
                    bool clashes = candidate.Kind switch
                    {
                        CandidateKind.Method => taken.MethodKeys.Contains(candidate.Key) || taken.OtherNames.Contains(candidate.Name)
                            || AccessorPrefixes.Any(p => candidate.Name.StartsWith(p, StringComparison.Ordinal) && taken.OtherNames.Contains(candidate.Name.Substring(p.Length))),
                        CandidateKind.Indexer => taken.IndexerKeys.Contains(candidate.Key),
                        _ => taken.Contains(candidate.Name) || AccessorPrefixes.Any(p => taken.MethodNames.Contains(p + candidate.Name)),
                    };
                    if (!ambiguous && !clashes)
                    {
                        selected.Add(candidate);
                        taken.Add(candidate.Symbol);
                    }
                }
            }

            return selected;
        }

        /// <summary>Whether <see cref="SelectRestrictedMembers"/> is about the member.</summary>
        private static bool IsRestricted(ISymbol member) => member.IsStatic || member.DeclaredAccessibility != Accessibility.Public;

        private IEnumerable<Candidate> CollectRestrictedCandidates(BaseInfo info)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (INamedTypeSymbol type in info.Type.SelfAndBaseTypes.ExceptRootTypes)
            {
                IEnumerable<Candidate> members = type.GetMembers()
                    .Where(m => IsRestricted(m) && CanForwardRestricted(m) && IsReachable(m))
                    .Select(m => CreateCandidate(m, info))
                    .OfType<Candidate>()
                    .Concat(GeneratedForwarders(type).Where(c => IsRestricted(c.Symbol)).Select(c => ForwardedAgain(c, info, type)));
                foreach (Candidate candidate in members)
                {
                    _ct.ThrowIfCancellationRequested();
                    if (seen.Add($"{candidate.Kind}:{candidate.Key}")
                        && !(_targetIsStruct && info.IsValueType && !candidate.Symbol.IsStatic && ReturnsByRef(candidate.Symbol)))
                    {
                        yield return candidate;
                    }
                }
            }
        }

        /// <summary>
        /// Whether a member that isn't public can be meant for a class that inherits it: not what the compiler or this
        /// generator adds to a class, an entry point (a second one is an error) or a method that only native code can call.
        /// </summary>
        private bool CanForwardRestricted(ISymbol member) =>
            !member.IsImplicitlyDeclared
            // With TimeProvider.System in scope, 'System.Console' in the target would no longer compile.
            && !_compilation.GlobalNamespace.GetMembers(member.Name).Any(n => n is INamespaceSymbol)
            && !(member.IsStatic && member.IsAbstract)
            && !member.Name.StartsWith("__", StringComparison.Ordinal)
            && !(member.ContainingType.IsRecord && member.Name is ("EqualityContract" or "PrintMembers"))
            && !(member is IMethodSymbol { IsStatic: true } method
                && (method.Name == "Main" || method.GetAttributes().Any(a => a.AttributeClass?.Name == "UnmanagedCallersOnlyAttribute")));

        private static readonly string[] AccessorPrefixes = ["get_", "set_", "add_", "remove_"];

        /// <summary>
        /// The name forwarded indexers get with <c>[IndexerName]</c>, null for the usual <c>Item</c>. All indexers of a type
        /// share one name (CS0668), so the target's own one decides, then the bases' if they agree; otherwise it is one that
        /// no member has (CS0102).
        /// </summary>
        private string? IndexerName(List<Candidate> forwarded, MemberSet existing)
        {
            List<IPropertySymbol> indexers = forwarded.Where(c => c.Kind == CandidateKind.Indexer).Select(c => (IPropertySymbol)c.Symbol).ToList();
            if (indexers.Count == 0)
            {
                return null;
            }

            string? own = _target.GetMembers().OfType<IPropertySymbol>()
                .FirstOrDefault(p => p.IsIndexer && p.ExplicitInterfaceImplementations.IsEmpty)?.MetadataName;
            List<string> inherited = indexers.Select(i => i.MetadataName).Distinct().ToList();
            string name = own ?? (inherited.Count == 1 ? inherited.Append("Item") : inherited.Prepend("Item")).Append("Item__")
                .First(n => n == "Item__" || (!existing.MethodNames.Contains(n) && !IsDeclared(n) && !forwarded.Any(c => c.Kind != CandidateKind.Indexer && c.Name == n)));
            return name == "Item" ? null : name;

            // An inherited member of that name is only hidden.
            bool IsDeclared(string n) => n == _target.Name || _target.TypeParameters.Any(t => t.Name == n) || _target.GetMembers(n).Any();
        }

        // The members with an MI0002: the key of a method, otherwise the name.
        private readonly HashSet<string> _reportedAmbiguities = [with(StringComparer.Ordinal)];

        private void ReportAmbiguity(Candidate candidate, List<BaseInfo> owners, MemberSet existing)
        {
            // Users resolve ambiguities by declaring the member themselves; stay quiet once they have.
            bool resolved = candidate.Kind switch
            {
                CandidateKind.Method => existing.MethodKeys.Contains(candidate.Key) || existing.OtherNames.Contains(candidate.Name),
                CandidateKind.Indexer => existing.IndexerKeys.Contains(candidate.Key),
                _ => existing.Contains(candidate.Name),
            };
            if (resolved)
            {
                return;
            }

            _reportedAmbiguities.Add(candidate.Kind == CandidateKind.Method ? candidate.Key : candidate.Name);
            string name = candidate.Kind == CandidateKind.Indexer ? "this[]" : candidate.Name;
            Report(
                Diagnostics.AmbiguousMember,
                null,
                name,
                owners[0].Type.ToDisplayString(MessageFormat),
                owners[1].Type.ToDisplayString(MessageFormat),
                TargetMessageName);
        }

        /// <summary>
        /// The real base class and an embedded base can derive from the same class. The object then has two of it, and
        /// what the target inherits only uses the first: a validator made of two validators would skip the second one's
        /// rules. Quiet once the target declares one of the members, or uses the other base through its accessor. Exceptions
        /// and attributes don't count: those of .NET are bases for what they are, and only the target is thrown.
        /// </summary>
        private void ReportSharedBaseClasses(List<BaseInfo> bases)
        {
            INamedTypeSymbol?[] ignored = [_compilation.GetTypeByMetadataName("System.Exception"), _compilation.GetTypeByMetadataName("System.Attribute")];
            List<INamedTypeSymbol> ofRealBase = Relevant(_target.BaseTypes).ToList();
            foreach (BaseInfo info in bases)
            {
                INamedTypeSymbol? shared = Relevant(info.Type.SelfAndBaseTypes).FirstOrDefault(t => ofRealBase.Any(r => r.IsSameAs(t)));
                if (shared is null)
                {
                    continue;
                }

                List<ISymbol> members = Relevant(shared.SelfAndBaseTypes).SelectMany(t => t.GetMembers()).Where(IsInheritedForUse).ToList();
                ISymbol? example = members.FirstOrDefault(m => m is IMethodSymbol && (m.IsVirtual || m.IsAbstract) && !IsRestricted(m))
                    ?? members.FirstOrDefault(m => m is IMethodSymbol && !IsRestricted(m))
                    ?? members.FirstOrDefault(m => !IsRestricted(m));
                if (example is null || members.Any(m => _target.GetMembers(m.Name).Any(own => !own.IsImplicitlyDeclared)) || UsesAccessor(info))
                {
                    continue;
                }

                Report(
                    Diagnostics.SharedBaseClass, null, TargetMessageName, shared.ToDisplayString(MessageFormat), _target.BaseType!.ToDisplayString(MessageFormat),
                    info.Type.ToDisplayString(MessageFormat), example is IPropertySymbol { IsIndexer: true } ? "this[]" : example.Name,
                    info.AccessorName ?? $"({info.Type.ToDisplayString(MessageFormat)})this");
            }

            IEnumerable<INamedTypeSymbol> Relevant(IEnumerable<INamedTypeSymbol> types) => types.ExceptRootTypes.TakeWhile(t => !ignored.Any(i => t.IsSameAs(i)));
        }

        /// <summary>Not what every object has, such as <c>ToString</c>, nor <c>Dispose</c>, which MI0016 is about.</summary>
        private static bool IsInheritedForUse(ISymbol member)
        {
            if (member.IsStatic || member.IsImplicitlyDeclared || member.DeclaredAccessibility == Accessibility.Private
                || member is not (IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IEventSymbol or IFieldSymbol)
                || member.Name.StartsWith("Dispose", StringComparison.Ordinal) || IsObsolete(member))
            {
                return false;
            }

            IMethodSymbol? method = member as IMethodSymbol;
            while (method?.OverriddenMethod is { } overridden)
            {
                method = overridden;
            }

            return method?.ContainingType.SpecialType != SpecialType.System_Object;
        }

        private bool UsesAccessor(BaseInfo info) =>
            info.AccessorName is { } name && _target.DeclaringSyntaxReferences.Any(r => r.GetSyntax(_ct).DescendantTokens().Any(t => t.ValueText == name));

        private IEnumerable<Candidate> CollectCandidates(BaseInfo info)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (INamedTypeSymbol type in info.Type.SelfAndBaseTypes)
            {
                if (type.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum)
                {
                    break;
                }

                // The type's own members, then those its generated part will forward from its own bases
                // (a readonly struct forwards them without setters).
                IEnumerable<Candidate> members = type.GetMembers()
                    .Select(member => OwnCandidate(member, info))
                    .OfType<Candidate>()
                    .Concat(GeneratedForwarders(type).Where(c => !IsRestricted(c.Symbol)).Select(c => ForwardedAgain(c, info, type)));
                foreach (Candidate candidate in members)
                {
                    _ct.ThrowIfCancellationRequested();

                    // Members first seen on a more derived type hide/override the ones below them.
                    string seenKey = candidate.Kind == CandidateKind.Method ? candidate.Key : $"{candidate.Kind}:{candidate.Key}";
                    if (!seen.Add(seenKey))
                    {
                        continue;
                    }

                    // Ref returns out of a struct field of a struct cannot escape 'this'.
                    if (_targetIsStruct && info.IsValueType && ReturnsByRef(candidate.Symbol))
                    {
                        continue;
                    }

                    yield return candidate;
                }
            }
        }

        /// <summary>A member of the base that the generated part of <paramref name="type"/>, the base or its base class, forwards.</summary>
        private static Candidate ForwardedAgain(Candidate c, BaseInfo info, INamedTypeSymbol type) =>
            new(c.Symbol, info, c.Key, c.Name, c.Kind, c.GetOnly || (type.IsValueType && type.IsReadOnly && c.Base.IsValueType), type, c.IsVirtual) { ForwarderPriority = c.Priority };

        private Candidate? OwnCandidate(ISymbol member, BaseInfo info) =>
            IsRestricted(member) || (member is IPropertySymbol property && !HasPublicAccessor(property)) ? null : CreateCandidate(member, info);

        private Candidate? CreateCandidate(ISymbol member, BaseInfo info)
        {
            return member switch
            {
                IMethodSymbol { MethodKind: MethodKind.Ordinary, CanBeReferencedByName: true, IsVararg: false } m
                    when IsForwardable(m.ReturnType) && m.Parameters.All(p => IsForwardable(p.Type)) =>
                    new Candidate(m, info, MethodKey(m), m.Name, CandidateKind.Method),
                IPropertySymbol { IsIndexer: true } p
                    when IsForwardable(p.Type) && p.Parameters.All(x => IsForwardable(x.Type)) && HasUsableAccessor(p) =>
                    new Candidate(p, info, IndexerKey(p), "this[]", CandidateKind.Indexer),
                IPropertySymbol { CanBeReferencedByName: true } p when IsForwardable(p.Type) && HasUsableAccessor(p) =>
                    new Candidate(p, info, p.Name, p.Name, CandidateKind.Other),
                IFieldSymbol { CanBeReferencedByName: true } f when IsForwardable(f.Type) =>
                    new Candidate(f, info, f.Name, f.Name, CandidateKind.Other),
                IEventSymbol { CanBeReferencedByName: true } e when IsForwardable(e.Type) =>
                    new Candidate(e, info, e.Name, e.Name, CandidateKind.Other),
                _ => null,
            };
        }

        private static bool ReturnsByRef(ISymbol member) => member switch
        {
            IMethodSymbol m => m.RefKind != RefKind.None,
            IPropertySymbol p => p.RefKind != RefKind.None,
            _ => false,
        };

        /// <summary>One that is as accessible as the property, and more than 'init'.</summary>
        private bool HasUsableAccessor(IPropertySymbol property) =>
            Getter(property)?.DeclaredAccessibility == property.DeclaredAccessibility
            || (Setter(property) is { IsInitOnly: false } setter && setter.DeclaredAccessibility == property.DeclaredAccessibility);

        private bool HasPublicAccessor(IPropertySymbol property) =>
            Getter(property)?.DeclaredAccessibility == Accessibility.Public
            || (Setter(property) is { IsInitOnly: false } setter && setter.DeclaredAccessibility == Accessibility.Public);

        private bool AllowsUnsafe => _compilation.Options is CSharpCompilationOptions { AllowUnsafe: true };

        /// <summary>Whether generated code can mention the type: pointers only where the project allows unsafe code, like the callers.</summary>
        private bool IsForwardable(ITypeSymbol type) => type switch
        {
            IPointerTypeSymbol or IFunctionPointerTypeSymbol => AllowsUnsafe,
            IArrayTypeSymbol array => IsForwardable(array.ElementType),
            INamedTypeSymbol named => named.TypeArguments.All(IsForwardable),
            _ => true,
        };
    }
}
