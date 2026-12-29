using Microsoft.CodeAnalysis;

namespace MultipleInheritance.SourceGenerator;

/// <summary>The errors and warnings of the generator and its analyzers, by number.</summary>
internal static class Diagnostics
{
    private const string Category = "MultipleInheritance";

    public static readonly DiagnosticDescriptor MustBePartial = new(
        "MI0001",
        "Type must be partial",
        "'{0}' must be declared partial, together with every type that contains it, to inherit from several classes or structs",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AmbiguousMember = new(
        "MI0002",
        "Ambiguous inherited member",
        "'{0}' is inherited from both '{1}' and '{2}', so it is not forwarded. Declare '{0}' in '{3}' to pick one, or go through the generated As… accessors.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidBase = new(
        "MI0003",
        "Invalid base type",
        "'{0}' cannot be inherited by '{1}': {2}",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateBase = new(
        "MI0004",
        "Duplicate base type",
        "'{0}' is listed more than once on '{1}'; the duplicate is ignored",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor BaseNotInitialized = new(
        "MI0005",
        "Base is not initialized",
        "This constructor of '{0}' does not chain to the generated constructor with ': this(…)', so base(s) {1} (no accessible parameterless constructor) will be null",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedTarget = new(
        "MI0006",
        "Unsupported type",
        "'{0}' cannot use [Inherits<T>]: {1}",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnionsUnavailable = new(
        "MI0007",
        "Union types are not available",
        "Type tests such as '{0} is <base>' need C# 15 union types (LangVersion 15 or later and .NET 11), so they will not compile on '{0}'. Members, conversions and tests on 'object' still work.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ImplicitDowncast = new(
        "MI0008",
        "Base-to-derived conversion needs a cast",
        "Cannot implicitly convert type '{0}' to '{1}'; an explicit conversion exists, so add a cast",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // MI0009 is the DiagnosticId of an [Obsolete] in the generated code (see EmitUnionMembers), and MI0010 is reported by the
    // compiler extension's ExtensionLoader.

    public static readonly DiagnosticDescriptor NoParameterlessConstructor = new(
        "MI0011",
        "No parameterless constructor",
        "'{0}' has no parameterless constructor because base(s) {1} have no default value. {2}.",
        Category, DiagnosticSeverity.Info, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidOverride = new(
        "MI0012",
        "Cannot override a member of an embedded base",
        "'{0}' cannot override '{1}': {2}",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AbstractMemberNotOverridden = new(
        "MI0013",
        "Abstract member of an embedded base is not overridden",
        "'{0}' overrides members of its abstract base '{1}', so it must also override '{2}'",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ChangesCopy = new(
        "MI0014",
        "Call changes a copy of a base's field",
        "'{0}' changes a copy of '{1}', a field of '{2}' that '{3}' has as a property; {4}",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor PassedBaseIgnoresOverride = new(
        "MI0015",
        "Base that is passed in doesn't call the override",
        "'{0}' overrides '{1}', but the '{2}' passed in here is an object of its own: calls on it don't run the override. If you can, create it here: 'new {2}(…)'.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor BaseNotDisposed = new(
        "MI0016",
        "Embedded base is not disposed",
        "Disposing '{0}' disposes its base class '{1}', but not its base '{2}'. Declare '{3}' in '{0}' and call it on both.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AmbiguousInterface = new(
        "MI0017",
        "Ambiguous inherited interface",
        "'{0}' is implemented by both '{1}' and '{2}', so '{3}' does not inherit it. Declare its members in '{3}' to decide what they do.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InterfaceNotInherited = new(
        "MI0018",
        "Interface is not inherited",
        "'{0}' does not inherit {1} from '{2}': {3}",
        Category, DiagnosticSeverity.Info, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AbstractBaseNotCreated = new(
        "MI0019",
        "Abstract members of an embedded base are not overridden",
        "'{0}' does not override {1} of its abstract base '{2}', {3}",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor HidesVirtualMember = new(
        "MI0020",
        "Member hides a virtual member of an embedded base",
        "'{0}' hides '{1}' of the embedded base '{2}'. Add 'override' to override it, or 'new' if you mean to hide it.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor OverrideLosesAccessor = new(
        "MI0021",
        "Override leaves out an accessor",
        "'{0}' overrides '{1}' without its '{2}' accessor, so '{3}' has none. Add '{4}' to keep it.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor RiderPluginMissing = new(
        "MI0022",
        "Rider has to be restarted",
        "Restart Rider and choose 'Accept' when it asks about the MultipleInheritance plugin. Until then, Rider shows errors in types with several bases such as '{0}', although they compile. If that doesn't help, build the project: error MIW008 says more.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor SharedBaseClass = new(
        "MI0023",
        "Two bases have the same base class",
        "'{0}' contains '{1}' twice, from '{2}' and from '{3}'. Members such as '{4}' only use the one from '{2}'. To use both, declare them in '{0}', with '{5}' for the other one.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);
}
