using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using static MultipleInheritance.Signatures;

namespace MultipleInheritance.SourceGenerator;

/// <content>What the steps pass on to each other.</content>
internal static partial class TypeEmitter
{
    private sealed class BaseInfo(INamedTypeSymbol type, int index)
    {
        public INamedTypeSymbol Type { get; } = type;

        public int Index { get; } = index;

        public string FieldName { get; } = SharedNames.BaseFieldPrefix + index.ToString(CultureInfo.InvariantCulture);

        public string ParameterName { get; set; } = "";

        public string? AccessorName { get; set; }

        public bool IsValueType => Type.IsValueType;

        /// <summary>A class base whose instance belongs to this object, so it can be linked back to it.</summary>
        public bool HasOwner => !Type.IsValueType;

        public bool HasDefaultInitializer { get; set; }

        public string? InitializerExpression { get; set; }

        /// <summary>The default is a static instance of the base (<c>TimeZoneInfo.Utc</c>) that other objects share, so it is never linked back to this one.</summary>
        public bool IsSharedDefault { get; set; }

        /// <summary>Named in the base list (<c>class AmphibiousCar : Car, Boat</c>), not by <c>[Inherits&lt;T&gt;]</c>.</summary>
        public bool FromBaseList { get; set; }

        public string Display => Type.ToDisplayString(TypeFormat);

        /// <summary>Members of this (class) base that the target overrides: <c>public override void Write(char value)</c>.</summary>
        public List<OverrideInfo> Overrides { get; } = [];

        /// <summary>Whether the target overrides a member, so that the base has to be a generated subclass that calls the overrides.</summary>
        public bool IsOverridden => Overrides.Count > 0;

        /// <summary>
        /// The target creates the overridden base itself, always as the subclass, lazily (a field initializer cannot pass
        /// <c>this</c>). Otherwise the base can also be a plain object, which was passed in.
        /// </summary>
        public bool IsAlwaysSubclass => IsOverridden && !IsCreatedByConstructor;

        /// <summary>
        /// The target's own constructors create the overridden base, <c>: this(new Boat("Anna"))</c>: it always needs
        /// arguments, or one of them does that.
        /// </summary>
        public bool IsCreatedByConstructor { get; set; }

        /// <summary>
        /// The constructors with which a constructor of the target, or of a class derived from it, can create the base:
        /// <c>: this(new Boat("Anna"))</c>. The IL weaver has them create the subclass instead, if the object needs it.
        /// </summary>
        public List<IMethodSymbol> CreatingConstructors { get; } = [];

        /// <summary>
        /// The virtual members of the base that the target doesn't override. Their forwarders are virtual too, and the
        /// generated subclass sends them to the target, so that a class derived from the target can override them.
        /// </summary>
        public List<Candidate> VirtualForwarders { get; } = [];

        /// <summary>Whether the base can be created as a generated subclass although the target overrides none of its members.</summary>
        public bool CanBeSubclass { get; set; }

        /// <summary>
        /// Whether there is a generated subclass. When the target overrides a member, the base always is one. Otherwise only
        /// in an object of a derived class that overrides one: elsewhere it's a plain object, as is one that was passed in.
        /// </summary>
        public bool HasSubclass => IsOverridden || VirtualForwarders.Count > 0 || IsCreatedAsSubclass;

        /// <summary>
        /// An abstract base that has all its members, so nothing has to be overridden. C# can only create a subclass of it, so
        /// the default is always the generated one. Another object can still be passed in.
        /// </summary>
        public bool IsCreatedAsSubclass { get; set; }

        /// <summary>The same in a struct, which no base can call back into: the subclass is empty.</summary>
        public bool IsCreatedAsEmptySubclass { get; set; }

        /// <summary>Whether MI0019 already says why the target can't create the base.</summary>
        public bool IsReported { get; set; }

        /// <summary>The field that holds the base.</summary>
        public string StorageName => IsAlwaysSubclass ? LazyFieldName : FieldName;

        /// <summary>Creates the base as a plain object or as the subclass, whichever the object needs. The weaver passes the object.</summary>
        public string NewMethodName => SharedNames.NewBasePrefix + Index.ToString(CultureInfo.InvariantCulture);

        /// <summary>The same with the arguments of one of <see cref="CreatingConstructors"/>. The weaver and MI0015 look for the name.</summary>
        public string NewFromMethodName => NewMethodName + SharedNames.NewBaseFromSuffix;

        /// <summary>The base as the subclass, null if it's a plain object.</summary>
        public string SubclassName => "__subclass" + Index.ToString(CultureInfo.InvariantCulture);

        /// <summary>Whether an abstract member is not overridden yet (MI0013), so the code can't compile.</summary>
        public bool LacksOverrides { get; set; }

        /// <summary>The members of the base, forwarded or not, that need an object of it (so not the static ones).</summary>
        public List<Candidate> Members { get; } = [];

        /// <summary>
        /// The members that <c>base.</c> reaches, other than overridden ones, although the target has a member of that name:
        /// one that hides them, or another overload.
        /// </summary>
        public List<Candidate> HiddenMembers { get; } = [];

        /// <summary>Whether the target overrides or hides members of the base, so that <c>base.</c> needs the interface <see cref="BaseCallsName"/>.</summary>
        public bool HasBaseCalls => IsOverridden || HiddenMembers.Count > 0;

        /// <summary>The generated subclass of the base that holds the overrides.</summary>
        public string OverridesName { get; set; } = "";

        /// <summary>
        /// The generated interface whose default methods call the base's own implementations. The compiler extension
        /// binds <c>base.Write(c)</c> to it, so the call is valid IL: <c>this</c> implements the interface.
        /// </summary>
        public string BaseCallsName { get; set; } = "";

        /// <summary>The arguments of the base constructor the subclass calls; null if the base always needs some.</summary>
        public string? BaseConstructorArguments { get; set; }

        public string CreateMethodName => "__CreateBase" + Index.ToString(CultureInfo.InvariantCulture);

        /// <summary>The field that holds an overridden base once created; <see cref="FieldName"/> is then a property.</summary>
        public string LazyFieldName => $"{FieldName}Value";
    }

    /// <summary>A member the target declares with <c>override</c> and the member of an embedded base it overrides.</summary>
    /// <param name="IsForwarder">The target doesn't declare it: a class derived from the target can override it.</param>
    private sealed record OverrideInfo(ISymbol Own, ISymbol Inherited, bool IsForwarder = false);

    private enum CandidateKind
    {
        Method,
        Indexer,
        Other,
    }

    /// <param name="GetOnly">Forwarded by a readonly struct base, whose own forwarder has no setter.</param>
    /// <param name="Forwarder">The base (or its base class) whose generated part forwards the member, if it isn't its own.</param>
    /// <param name="ForwarderIsVirtual">Whether that generated member is virtual.</param>
    /// <param name="IsVirtual">
    /// Whether the target's forwarder is virtual (known once the forwarded members are selected). It's abstract if the member is.
    /// </param>
    private sealed record Candidate(
        ISymbol Symbol, BaseInfo Base, string Key, string Name, CandidateKind Kind, bool GetOnly = false, INamedTypeSymbol? Forwarder = null,
        bool ForwarderIsVirtual = false, bool IsVirtual = false)
    {
        /// <summary>Its <c>[OverloadResolutionPriority]</c> among the target's members of that name, if it is a method or an indexer.</summary>
        public int Priority { get; init; }

        /// <summary>The priority that it has in <see cref="Forwarder"/>.</summary>
        public int ForwarderPriority { get; init; }

        /// <summary>An abstract member of the base that an abstract target leaves to the classes derived from it.</summary>
        public bool IsLeftOpen => IsVirtual && Symbol.IsAbstract;
    }

    /// <summary>Names and signatures the target already has, so forwarders never clash with them.</summary>
    private sealed class MemberSet
    {
        public MemberSet()
        {
        }

        public MemberSet(MemberSet other)
        {
            MethodKeys.UnionWith(other.MethodKeys);
            MethodNames.UnionWith(other.MethodNames);
            OtherNames.UnionWith(other.OtherNames);
            IndexerKeys.UnionWith(other.IndexerKeys);
        }

        public HashSet<string> MethodKeys { get; } = [with(StringComparer.Ordinal)];

        public HashSet<string> MethodNames { get; } = [with(StringComparer.Ordinal)];

        public HashSet<string> OtherNames { get; } = [with(StringComparer.Ordinal)];

        public HashSet<string> IndexerKeys { get; } = [with(StringComparer.Ordinal)];

        public static readonly string[] AccessorPrefixes = ["get_", "set_", "add_", "remove_"];

        public bool Contains(string name) => MethodNames.Contains(name) || OtherNames.Contains(name);

        /// <summary>Whether C# would accept the candidate next to these members, or it would hide one of them.</summary>
        public bool ClashesWith(Candidate candidate) => candidate.Kind switch
        {
            // A property 'Speed' is also the methods 'get_Speed' and 'set_Speed' (CS0082).
            CandidateKind.Method => MethodKeys.Contains(candidate.Key) || OtherNames.Contains(candidate.Name)
                || AccessorPrefixes.Any(p => candidate.Name.StartsWith(p, StringComparison.Ordinal) && OtherNames.Contains(candidate.Name.Substring(p.Length))),
            CandidateKind.Indexer => IndexerKeys.Contains(candidate.Key),
            _ => Contains(candidate.Name) || AccessorPrefixes.Any(p => MethodNames.Contains(p + candidate.Name)),
        };

        public void Add(ISymbol member)
        {
            switch (member)
            {
                case IMethodSymbol { MethodKind: MethodKind.Ordinary } method:
                    MethodKeys.Add(MethodKey(method));
                    MethodNames.Add(method.Name);
                    break;
                case IMethodSymbol:
                    break; // constructors, operators, accessors: handled separately
                case IPropertySymbol { IsIndexer: true } indexer:
                    IndexerKeys.Add(IndexerKey(indexer));
                    OtherNames.Add(indexer.MetadataName); // an indexer is a member called 'Item' (CS0102)
                    break;
                default:
                    OtherNames.Add(member.Name);
                    break;
            }
        }
    }
}
