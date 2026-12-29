using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MultipleInheritance.SourceGenerator;

/// <content>Which members of its embedded bases the type overrides.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        /// <summary>
        /// Members the target declares with <c>override</c> that override nothing in its real base classes, matched
        /// with the members of its embedded class bases: <c>public override void Write(char value)</c> in a type that
        /// embeds a StringWriter. Like in C++, a member overrides the matching member of every base that has one.
        /// What matches nothing keeps C#'s own error (CS0115).
        /// </summary>
        private void CollectOverrides(List<BaseInfo> bases, MemberSet existing)
        {
            List<ISymbol> members = _target.GetMembers().Where(m => m.OverridesNothing && !OverridesGeneratedMember(m)).ToList();
            _checkedOverrides.AddRange(members.Select(m => m.GetDocumentationCommentId()).OfType<string>());
            List<BaseInfo> classBases = bases.Where(b => !b.IsValueType).ToList();
            if (classBases.Count == 0)
            {
                return;
            }

            MatchOverrides(members, classBases);
            if (_target.IsAbstract)
            {
                LeaveAbstractMembersOpen(classBases, existing);
            }

            ReportHiddenVirtualMembers(classBases);
            HashSet<BaseInfo> rejected = CheckOverriddenBases(classBases);
            DecideAbstractBases(classBases, rejected);
        }

        /// <summary>Finds what each <c>override</c> of the target overrides in its embedded bases.</summary>
        /// <param name="members">Those that override nothing in the real base classes.</param>
        private void MatchOverrides(List<ISymbol> members, List<BaseInfo> classBases)
        {
            foreach (ISymbol member in members)
            {
                foreach (BaseInfo b in classBases)
                {
                    if (FindOverridden(b.Type, member) is not { } inherited)
                    {
                        continue;
                    }

                    string? reason = OverrideProblem(member, inherited);
                    if (reason is null)
                    {
                        b.Overrides.Add(new OverrideInfo(member, inherited));
                    }
                    else
                    {
                        ReportOverride(member, inherited, reason);
                    }
                }

                ReportLostAccessor(member, classBases);
            }

            // One that overrides a member of the real base class leaves the embedded bases alone, except where they have no
            // implementation at all: nothing else could override 'Id' in 'class X : A, B', if both have an abstract 'Id'.
            foreach (ISymbol member in _target.GetMembers().Where(m => IsOverride(m) && !members.Contains(m)))
            {
                foreach (BaseInfo b in classBases)
                {
                    if (FindOverridden(b.Type, member) is { IsAbstract: true } inherited && OverrideProblem(member, inherited) is null)
                    {
                        b.Overrides.Add(new OverrideInfo(member, inherited));
                    }
                }
            }
        }

        /// <summary>
        /// Decides how the bases with overrides are created. Takes back the overrides of one that can't be a subclass, and
        /// reports why. For the others, reports the abstract members that are still missing (MI0013).
        /// </summary>
        /// <returns>The bases whose overrides were taken back.</returns>
        private HashSet<BaseInfo> CheckOverriddenBases(List<BaseInfo> classBases)
        {
            var rejected = new HashSet<BaseInfo>();
            foreach (BaseInfo b in classBases.Where(b => b.IsOverridden))
            {
                string? arguments = SubclassConstructorArguments(b.Type);
                b.IsCreatedByConstructor = arguments is null || (CreatingConstructors(b.Type).Any() && IsCreatedInOwnConstructor(b.Type));
                string? reason = SubclassProblem(b, arguments);
                if (reason is not null)
                {
                    foreach (OverrideInfo o in b.Overrides)
                    {
                        ReportOverride(o.Own, o.Inherited, reason);
                    }

                    b.Overrides.Clear();
                    rejected.Add(b);
                    continue;
                }

                List<ISymbol> missing = UnimplementedMembers(b.Type, b.Overrides);
                foreach (ISymbol member in missing)
                {
                    Report(Diagnostics.AbstractMemberNotOverridden, null, TargetMessageName, b.Type.ToDisplayString(MessageFormat), member.ToDisplayString(MessageFormat));
                }

                // The overrides that are there still count: without them, C# would call the right ones wrong too (CS0115).
                b.LacksOverrides = missing.Count > 0;
                b.BaseConstructorArguments = arguments;
            }

            return rejected;
        }

        /// <summary>Why the base can't be created as a subclass that calls the overrides; null if it can.</summary>
        /// <param name="arguments">Its <see cref="SubclassConstructorArguments"/>.</param>
        private string? SubclassProblem(BaseInfo b, string? arguments) =>
            _targetIsStruct ? $"'{TargetMessageName}' is a struct, so the base cannot call back into it (a struct is copied)"
            : _languageVersion < LanguageVersion.CSharp12 ? "overriding members of an embedded base needs C# 12 or later"
            : arguments is not null || CreatingConstructors(b.Type).Any() ? null
            : HasRequiredMembers(b.Type) ? $"'{b.Type.ToDisplayString(MessageFormat)}' has required members, which only the code that creates it can set"
            : b.Type.IsAbstract ? $"'{b.Type.ToDisplayString(MessageFormat)}' is abstract and has no constructor that a subclass can call without arguments"
            : $"'{b.Type.ToDisplayString(MessageFormat)}' has no constructor that a subclass can call";

        /// <summary>
        /// Decides whether an abstract base of which nothing is overridden can be created anyway, as a subclass that adds
        /// nothing. Reports MI0019 if it can't because of its abstract members.
        /// </summary>
        /// <param name="rejected">The bases that already have an error about their overrides.</param>
        private void DecideAbstractBases(List<BaseInfo> classBases, HashSet<BaseInfo> rejected)
        {
            foreach (BaseInfo b in classBases.Where(b => b.Type.IsAbstract && !b.IsOverridden && !rejected.Contains(b) && SharedDefault(b.Type) is null))
            {
                bool canCreate = SubclassConstructorArguments(b.Type) is not null;
                List<ISymbol> missing = UnimplementedMembers(b.Type, []);
                if (missing.Count == 0)
                {
                    b.IsCreatedAsEmptySubclass = canCreate && _targetIsStruct;
                    b.IsCreatedAsSubclass = canCreate && !_targetIsStruct && _languageVersion >= LanguageVersion.CSharp12;
                }
                else if (canCreate && !_target.IsAbstract && missing.All(m => OverrideAccessibility(m) is not null) && !IsPassedInOwnConstructor(b.Type))
                {
                    string type = b.Type.ToDisplayString(MessageFormat);
                    b.IsReported = true;
                    Report(
                        Diagnostics.AbstractBaseNotCreated,
                        null,
                        TargetMessageName,
                        string.Join(", ", missing.Take(3).Select(m => $"'{m.ToDisplayString(MessageFormat)}'"))
                            + (missing.Count > 3 ? $" and {missing.Count - 3} more" : ""),
                        type,
                        _targetIsStruct
                            ? $"and a struct can't, so the base is null unless you pass a '{type}' to the constructor"
                            : $"so it can't create that base. Override {(missing.Count == 1 ? "it" : "them")}, or pass a '{type}' to the constructor.");
                }
            }
        }

        /// <summary>
        /// An abstract class doesn't have to override the abstract members of its base: <c>abstract class Tile : Car, Shape</c>.
        /// Then the generated part declares them again, abstract, as if the target had <c>public abstract override double Area();</c>.
        /// </summary>
        private void LeaveAbstractMembersOpen(List<BaseInfo> classBases, MemberSet existing)
        {
            foreach (BaseInfo b in classBases.Where(b => b.Type.IsAbstract))
            {
                if (_languageVersion < LanguageVersion.CSharp12
                    || SubclassConstructorArguments(b.Type) is null
                    || (!b.IsOverridden && (SharedDefault(b.Type) is not null || IsPassedInOwnConstructor(b.Type))))
                {
                    continue;
                }

                List<ISymbol> missing = UnimplementedMembers(b.Type, b.Overrides);
                List<ISymbol> open = missing.Where(m => CanBeLeftOpen(m, b, existing)).ToList();
                if (!b.IsOverridden && open.Count < missing.Count)
                {
                    continue;
                }

                foreach (ISymbol member in open)
                {
                    b.Overrides.Add(new OverrideInfo(member, member));
                    if (!_openMembers.Any(o => HasSameSignature(o.Symbol, member)))
                    {
                        _openMembers.Add(CreateCandidate(member, b)! with { IsVirtual = true });
                    }
                }
            }

            foreach (Candidate open in _openMembers)
            {
                existing.Add(open.Symbol);
            }
        }

        /// <summary>The abstract members of embedded bases that the generated part declares again. One can stand for those of several bases.</summary>
        private readonly List<Candidate> _openMembers = [];

        private bool CanBeLeftOpen(ISymbol member, BaseInfo b, MemberSet existing)
        {
            bool isTaken = member switch
            {
                IMethodSymbol { MethodKind: MethodKind.Ordinary } m => existing.MethodKeys.Contains(MethodKey(m)) || existing.OtherNames.Contains(m.Name),
                IPropertySymbol { IsIndexer: true } p => existing.IndexerKeys.Contains(IndexerKey(p)),
                IPropertySymbol or IEventSymbol => existing.Contains(member.Name),
                _ => true,
            };
            return !isTaken
                && OverrideAccessibility(member) is not null
                && !(member is IPropertySymbol property && new[] { property.GetMethod, property.SetMethod }.Any(a => a is not null && OverrideAccessibility(a) is null))
                && !TypesOf(member).Any(IsLessAccessible)
                && CreateCandidate(member, b) is not null
                && _openMembers.All(o => o.Name != member.Name || o.Kind == CandidateKind.Indexer
                    || (o.Symbol.Kind == member.Kind && (!HasSameSignature(o.Symbol, member) || OverrideProblem(o.Symbol, member) is null)));
        }

        /// <summary>Whether a constructor of the target passes on an object that can be the base: <c>: this(new Square())</c>.</summary>
        private bool IsPassedInOwnConstructor(INamedTypeSymbol type) =>
            _target.InstanceConstructors
                .Select(c => c.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(_ct) as ConstructorDeclarationSyntax)
                .Any(c => c?.Initializer is { RawKind: (int)SyntaxKind.ThisConstructorInitializer } initializer
                    && initializer.ArgumentList.Arguments.Any(a =>
                        _compilation.GetSemanticModel(a.SyntaxTree).GetTypeInfo(a.Expression, _ct).Type is { TypeKind: not TypeKind.Error } passed
                        && _compilation.ClassifyConversion(passed, type) is { IsImplicit: true } conversion
                        && (conversion.IsIdentity || conversion.IsReference)));

        /// <summary>
        /// A member without <c>override</c> that has the signature of a virtual member of an embedded base. For a real base
        /// class C# has a warning (CS0114). It has it here too, if the real one has such a member.
        /// </summary>
        private void ReportHiddenVirtualMembers(List<BaseInfo> classBases)
        {
            // Without the compiler extension, nothing of an embedded base can be overridden.
            if (_targetIsStruct || _compilation.SyntaxTrees.FirstOrDefault()?.Options.PreprocessorSymbolNames.Contains(SharedNames.OptOutSymbol) == true)
            {
                return;
            }

            foreach (ISymbol member in _target.GetMembers().Where(m => IsOrdinary(m) && !m.IsOverride && !m.IsStatic && !m.IsImplicitlyDeclared))
            {
                bool isMeant = member.DeclaringSyntaxReferences.Select(r => r.GetSyntax(_ct)).Any(s =>
                    s is ParameterSyntax || s.FirstAncestorOrSelf<MemberDeclarationSyntax>()?.Modifiers.Any(SyntaxKind.NewKeyword) == true);
                if (isMeant || HidesRealMember(member))
                {
                    continue;
                }

                foreach (BaseInfo b in classBases)
                {
                    if (FindOverridden(b.Type, member) is { IsSealed: false } inherited
                        && (inherited.IsVirtual || inherited.IsAbstract || inherited.IsOverride)
                        && !inherited.IsRecordEquality
                        && OverrideAccessibility(inherited) is not null
                        && (SubclassConstructorArguments(b.Type) is not null || CreatingConstructors(b.Type).Any()))
                    {
                        Report(
                            Diagnostics.HidesVirtualMember,
                            LocationInfo.From(member.Locations.FirstOrDefault()),
                            member.ToDisplayString(MessageFormat),
                            inherited.ToDisplayString(MessageFormat),
                            b.Type.ToDisplayString(MessageFormat));
                        break;
                    }
                }
            }
        }

        private bool HidesRealMember(ISymbol member) =>
            _target.BaseTypes.Any(type =>
                type.GetMembers(member.Name).Any(m => m.DeclaredAccessibility != Accessibility.Private && HasSameSignature(m, member))
                || GeneratedForwarders(type).Any(c => HasSameSignature(c.Symbol, member)));

        /// <summary>
        /// <c>override int Speed { get => … }</c> of a property that also has a setter. With a real base class, C# finds the
        /// setter there. An embedded one is out of its reach, so the target's property has none.
        /// </summary>
        private void ReportLostAccessor(ISymbol member, List<BaseInfo> classBases)
        {
            if (member is not IPropertySymbol own)
            {
                return;
            }

            foreach (IPropertySymbol inherited in classBases.SelectMany(b => b.Overrides).Where(o => o.Own.IsSameAs(own)).Select(o => o.Inherited).OfType<IPropertySymbol>())
            {
                foreach ((IMethodSymbol? declared, IMethodSymbol? lost) in new[] { (own.GetMethod, Getter(inherited)), (own.SetMethod, Setter(inherited)) })
                {
                    if (declared is null && lost is { IsAbstract: false } && OverrideAccessibility(lost) is not null)
                    {
                        string name = lost.MethodKind == MethodKind.PropertyGet ? "get" : lost.IsInitOnly ? "init" : "set";
                        string target = own.IsIndexer ? $"base[{string.Join(", ", own.Parameters.Select(p => p.Name))}]" : $"base.{own.Name}";
                        Report(
                            Diagnostics.OverrideLosesAccessor,
                            LocationInfo.From(own.Locations.FirstOrDefault()),
                            own.ToDisplayString(MessageFormat),
                            inherited.ToDisplayString(MessageFormat),
                            name,
                            TargetMessageName,
                            $"{name} => {target}{(name == "get" ? ";" : " = value;")}");
                        return;
                    }
                }
            }
        }

        /// <summary>The <c>get</c> of a property. If it overrides only the <c>set</c>, the one it inherits, as in C#.</summary>
        private IMethodSymbol? Getter(IPropertySymbol property) => FindAccessor(property, p => p.GetMethod);

        /// <summary>The <c>set</c> or <c>init</c> of a property. If it overrides only the <c>get</c>, the one it inherits, as in C#.</summary>
        private IMethodSymbol? Setter(IPropertySymbol property) => FindAccessor(property, p => p.SetMethod);

        private IMethodSymbol? FindAccessor(IPropertySymbol property, Func<IPropertySymbol, IMethodSymbol?> accessor)
        {
            for (IPropertySymbol? current = property; current is not null; current = Overridden(current))
            {
                if (accessor(current) is { } found)
                {
                    return found;
                }
            }

            return null;

            // Also a property that the generated part of its base class will have.
            IPropertySymbol? Overridden(IPropertySymbol current) => !current.IsOverride ? null
                : current.OverriddenProperty ?? current.ContainingType.BaseTypes.SelectMany(GeneratedForwarders).Select(c => c.Symbol).OfType<IPropertySymbol>()
                    .FirstOrDefault(p => HasSameSignature(p, current));
        }

        private static bool IsOrdinary(ISymbol member) => member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IEventSymbol;

        private static bool IsOverride(ISymbol member) => IsOrdinary(member) && member.IsOverride;

        private void ReportOverride(ISymbol own, ISymbol inherited, string reason) =>
            Report(
                Diagnostics.InvalidOverride,
                LocationInfo.From(own.Locations.FirstOrDefault()),
                own.ToDisplayString(MessageFormat),
                inherited.ToDisplayString(MessageFormat),
                reason);

        /// <summary>
        /// Whether the member overrides one that the generated part of a real base class will have, which C# doesn't see here.
        /// </summary>
        private bool OverridesGeneratedMember(ISymbol member) =>
            _target.BaseTypes.ExceptObject.Any(type => GeneratedForwarders(type).Any(c => c.IsVirtual && HasSameSignature(c.Symbol, member)));

        /// <summary>The member with the same signature in <paramref name="type"/> or the nearest of its ancestors.</summary>
        private ISymbol? FindOverridden(INamedTypeSymbol type, ISymbol member)
        {
            foreach (INamedTypeSymbol current in type.SelfAndBaseTypes.ExceptObject)
            {
                // Its own members, then those its generated part will have from its own bases.
                ISymbol? found = current.GetMembers(member.Name).FirstOrDefault(c => HasSameSignature(c, member))
                    ?? GeneratedForwarders(current).FirstOrDefault(c => c.IsVirtual && HasSameSignature(c.Symbol, member))?.Symbol;
                if (found is not null)
                {
                    return found;
                }
            }

            return null;
        }

        private static bool HasSameSignature(ISymbol candidate, ISymbol member) => !candidate.IsStatic && candidate.Name == member.Name && (candidate, member) switch
        {
            (IMethodSymbol x, IMethodSymbol y) => x.MethodKind == MethodKind.Ordinary && MethodKey(x) == MethodKey(y),
            (IPropertySymbol x, IPropertySymbol y) => x.IsIndexer == y.IsIndexer && (!x.IsIndexer || IndexerKey(x) == IndexerKey(y)),
            (IEventSymbol, IEventSymbol) => true,
            _ => false,
        };

        /// <summary>Why <paramref name="own"/> cannot override <paramref name="inherited"/>, in C#'s terms; null if it can.</summary>
        private string? OverrideProblem(ISymbol own, ISymbol inherited)
        {
            if (inherited.IsSealed)
            {
                return "it is sealed";
            }

            if (inherited.IsRecordEquality)
            {
                return "C# writes that member of a record itself";
            }

            if (!inherited.IsVirtual && !inherited.IsAbstract && !inherited.IsOverride)
            {
                return "it is not marked virtual, abstract, or override";
            }

            if (OverrideAccessibility(inherited) is not { } access)
            {
                return "it is not accessible";
            }

            if (own.DeclaredAccessibility != access)
            {
                return $"the override must be '{AccessText(access)}', like the member it overrides";
            }

            switch (own, inherited)
            {
                case (IMethodSymbol m, IMethodSymbol i):
                    if (m.RefKind != i.RefKind || (TypeKey(m.ReturnType) != TypeKey(i.ReturnType) && !(m.RefKind == RefKind.None && IsMoreSpecific(m.ReturnType, i.ReturnType))))
                    {
                        return $"its return type is '{RefReturnModifier(i.RefKind)}{i.ReturnType.ToDisplayString(MessageFormat)}'";
                    }

                    if (m.Parameters.Zip(i.Parameters, (x, y) => x.RefKind != y.RefKind).Any(differs => differs))
                    {
                        return "its parameters are passed differently (ref, out, in)";
                    }

                    return null;

                case (IPropertySymbol p, IPropertySymbol i):
                    if (p.RefKind != i.RefKind || (TypeKey(p.Type) != TypeKey(i.Type) && !(p.RefKind == RefKind.None && Setter(i) is null && IsMoreSpecific(p.Type, i.Type))))
                    {
                        return $"its type is '{RefReturnModifier(i.RefKind)}{i.Type.ToDisplayString(MessageFormat)}'";
                    }

                    if (p.Parameters.Zip(i.Parameters, (x, y) => x.RefKind != y.RefKind).Any(differs => differs))
                    {
                        return "its parameters are passed differently (ref, out, in)";
                    }

                    if (p.GetMethod is not null && Getter(i) is null)
                    {
                        return "it has no get accessor";
                    }

                    if (p.SetMethod is { } setter && Setter(i) is var set && (set is null || set.IsInitOnly != setter.IsInitOnly || (setter.IsInitOnly && i.IsIndexer)))
                    {
                        return set is null ? "it has no set accessor"
                            : !set.IsInitOnly ? "it has a set accessor, not init"
                            : i.IsIndexer ? "the init accessor of an indexer cannot be overridden"
                            : "it has an init accessor, not set";
                    }

                    return null;

                case (IEventSymbol e, IEventSymbol i):
                    return TypeKey(e.Type) != TypeKey(i.Type) ? $"its type is '{i.Type.ToDisplayString(MessageFormat)}'" : null;

                default:
                    return "it is a different kind of member";
            }
        }

        /// <summary>
        /// Whether an override may return <paramref name="own"/> although the member returns <paramref name="inherited"/>: a class
        /// derived from it, or one that embeds it.
        /// </summary>
        private bool IsMoreSpecific(ITypeSymbol own, ITypeSymbol inherited) =>
            _compilation.ClassifyConversion(own, inherited) is { IsImplicit: true, IsReference: true }
            || own is INamedTypeSymbol { TypeKind: TypeKind.Class } type && inherited is INamedTypeSymbol { TypeKind: TypeKind.Class } @class && Embeds(type, @class, exactly: true);

        /// <summary>The accessibility an override of <paramref name="inherited"/> has in this assembly; null if it cannot be overridden here.</summary>
        private Accessibility? OverrideAccessibility(ISymbol inherited) => inherited.OverrideAccessibility(_compilation);

        private static string AccessText(Accessibility accessibility) => accessibility switch
        {
            Accessibility.Public => "public",
            Accessibility.Protected => "protected",
            Accessibility.ProtectedOrInternal => "protected internal",
            Accessibility.Internal => "internal",
            Accessibility.ProtectedAndInternal => "private protected",
            _ => "private",
        };

        /// <summary>
        /// The arguments of a constructor of <paramref name="type"/> that a subclass can call: one without required
        /// parameters, or one whose parameters all accept null. Null if there is none.
        /// </summary>
        private string? SubclassConstructorArguments(INamedTypeSymbol type)
        {
            if (HasRequiredMembers(type))
            {
                return null;
            }

            List<IMethodSymbol> callable = type.InstanceConstructors
                .Where(c => !IsObsolete(c) && OverrideAccessibility(c) is not null && !CopiesARecord(c))
                .OrderBy(c => c.Parameters.Length)
                .ToList();
            if (callable.Any(c => c.Parameters.All(p => p.IsOptional || p.IsParams)))
            {
                return "";
            }

            IMethodSymbol? constructor = callable.FirstOrDefault(c => c.Parameters.All(AcceptsNull));
            return constructor is null
                ? null
                : string.Join(", ", constructor.Parameters
                    .Where(p => !p.IsOptional && !p.IsParams)
                    .Select(p => $"default({p.Type.ToDisplayString(TypeFormat)})"));
        }

        /// <summary>The constructors that a constructor of the target can call to create the base, and a subclass too.</summary>
        private IEnumerable<IMethodSymbol> CreatingConstructors(INamedTypeSymbol type) =>
            type.IsAbstract || HasRequiredMembers(type)
                ? []
                : type.InstanceConstructors.Where(c => !IsObsolete(c) && !c.IsVararg && OverrideAccessibility(c) is not null
                    && !CopiesARecord(c)
                    && c.Parameters.All(p => IsForwardable(p.Type))
                    && _compilation.IsSymbolAccessibleWithin(c, _target));

        /// <summary>
        /// Whether a constructor of the target has a <c>new Boat(…)</c> in its <c>: this(…)</c> that no other constructor of
        /// the target can be meant to take, so that it needs a generated one.
        /// </summary>
        private bool IsCreatedInOwnConstructor(INamedTypeSymbol type)
        {
            foreach (IMethodSymbol constructor in _target.InstanceConstructors.Where(c => !c.IsImplicitlyDeclared))
            {
                if (constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(_ct)
                    is not ConstructorDeclarationSyntax { Initializer: { RawKind: (int)SyntaxKind.ThisConstructorInitializer } initializer })
                {
                    continue;
                }

                SeparatedSyntaxList<ArgumentSyntax> arguments = initializer.ArgumentList.Arguments;
                for (int i = 0; i < arguments.Count; i++)
                {
                    if (Creates(arguments[i].Expression) && !_target.InstanceConstructors.Any(c => !c.IsImplicitlyDeclared
                        && !c.IsSameAs(constructor)
                        && c.Parameters.Skip(arguments.Count).All(p => p.IsOptional || p.IsParams)
                        && (arguments[i].NameColon is not null
                            ? c.Parameters.Any(Takes)
                            : c.Parameters.Length > i ? Takes(c.Parameters[i]) : c.Parameters.LastOrDefault() is { IsParams: true })))
                    {
                        return true;
                    }
                }
            }

            return false;

            bool Takes(IParameterSymbol parameter) => parameter.IsParams || _compilation.HasImplicitConversion(type, parameter.Type);

            // Not one that is only an argument of something else.
            bool Creates(ExpressionSyntax expression) => expression
                .DescendantNodesAndSelf(n => n is ExpressionSyntax and not (BaseObjectCreationExpressionSyntax or InvocationExpressionSyntax or AnonymousFunctionExpressionSyntax))
                .OfType<ObjectCreationExpressionSyntax>().Any(created => NameOf(created.Type) == type.Name);
        }

        private static string? NameOf(TypeSyntax type) => type switch
        {
            SimpleNameSyntax name => name.Identifier.ValueText,
            QualifiedNameSyntax name => name.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax name => name.Name.Identifier.ValueText,
            _ => null,
        };

        private static bool CopiesARecord(IMethodSymbol constructor) =>
            constructor.ContainingType.IsRecord && constructor.Parameters.Length == 1
            && constructor.Parameters[0].Type.IsSameAs(constructor.ContainingType);

        /// <summary>The abstract members of a base that neither it nor the target overrides.</summary>
        private List<ISymbol> UnimplementedMembers(INamedTypeSymbol baseType, IReadOnlyCollection<OverrideInfo> overrides)
        {
            var implemented = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            var missing = new List<ISymbol>();
            foreach (OverrideInfo o in overrides)
            {
                implemented.Add(o.Inherited);
                AddOverridden(o.Inherited, implemented);

                // Only one accessor of an abstract property.
                if (o is { Own: IPropertySymbol own, Inherited: IPropertySymbol { IsAbstract: true } inherited })
                {
                    missing.AddRange(new[] { own.GetMethod is null ? Getter(inherited) : null, own.SetMethod is null ? Setter(inherited) : null }.OfType<IMethodSymbol>());
                }
            }

            var overriding = new List<ISymbol>();
            foreach (INamedTypeSymbol type in baseType.SelfAndBaseTypes)
            {
                foreach (ISymbol member in type.GetMembers())
                {
                    // C# itself overrides the hidden method behind 'with' in a derived record.
                    if (member.IsStatic || member is INamedTypeSymbol or IMethodSymbol { MethodKind: not MethodKind.Ordinary } || member.Name == "<Clone>$")
                    {
                        continue;
                    }

                    // Derived types come first, so what they override is known before their bases are looked at.
                    AddOverridden(member, implemented);
                    if (member.IsAbstract && !implemented.Contains(member))
                    {
                        missing.Add(member);
                    }
                }

                // Those that its generated part leaves open. What overrides them doesn't show it: the part isn't there yet.
                missing.AddRange(GeneratedForwarders(type)
                    .Where(c => c.IsLeftOpen && !implemented.Contains(c.Symbol) && !overriding.Any(o => HasSameSignature(c.Symbol, o)))
                    .Select(c => c.Symbol));
                overriding.AddRange(type.GetMembers().Where(IsOverride));
            }

            return missing;

            static void AddOverridden(ISymbol member, HashSet<ISymbol> set)
            {
                for (ISymbol? overridden = member.OverriddenMember; overridden is not null; overridden = overridden.OverriddenMember)
                {
                    set.Add(overridden);
                }
            }
        }

        private static bool InheritsFrom(INamedTypeSymbol type, INamedTypeSymbol candidateBase) =>
            type.BaseTypes.Any(current => current.IsSameAs(candidateBase));

        /// <summary>
        /// Finds what <c>base.Dive()</c> means in a type with a <c>Dive</c> of its own. For any other name, it's the forwarder.
        /// </summary>
        private void CollectHiddenMembers(List<BaseInfo> bases)
        {
            if (_targetIsStruct)
            {
                return;
            }

            bool ownIndexer = _target.GetMembers().Any(m => m is IPropertySymbol { IsIndexer: true });
            foreach (BaseInfo b in bases.Where(b => !b.IsValueType))
            {
                HashSet<string> overridden = [with(StringComparer.Ordinal), .. b.Overrides.Select(o => KeyOf(o.Inherited))];
                b.HiddenMembers.AddRange(b.Members
                    .Where(c => (c.Kind == CandidateKind.Indexer ? ownIndexer : !_target.GetMembers(c.Name).IsEmpty)
                        && !c.Symbol.IsAbstract
                        && !overridden.Contains(KeyOf(c.Symbol)))
                    // A public member can hide one of the base's base that isn't.
                    .GroupBy(IdOf)
                    .Select(same => same.OrderBy(c => RankOf(c.Symbol, b)).First()));
            }

            static string KeyOf(ISymbol member) => member switch
            {
                IMethodSymbol m => MethodKey(m),
                IPropertySymbol { IsIndexer: true } p => IndexerKey(p),
                _ => member.Name,
            };
        }
    }
}
