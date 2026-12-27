using System;
using System.Collections.Generic;
using System.Linq;

namespace MultipleInheritance.Shared;

/// <summary>
/// Which attributes of an embedded base its type gets too. The generator repeats those of members, and the build tool
/// adds what C# can't express or what the user's own code would have to repeat.
/// </summary>
internal static class AttributeRules
{
    // What serializers, validation and property grids read from a property.
    private static readonly HashSet<string> MetadataNamespaces = new(StringComparer.Ordinal)
    {
        "System.Text.Json.Serialization", "System.Runtime.Serialization", "System.Xml.Serialization",
        "System.ComponentModel", "System.ComponentModel.DataAnnotations", "System.ComponentModel.DataAnnotations.Schema",
    };

    // The compiler's and the runtime's attributes, and those that only a source generator reads.
    private static readonly string[] IgnoredNamespaces = ["System", "Microsoft.CodeAnalysis", "Microsoft.VisualStudio", "CommunityToolkit.Mvvm", "JetBrains.Annotations", "MultipleInheritance"];

    // They say what the base itself is, or name code that only handles the base.
    private static readonly HashSet<string> AboutTheBaseItself = new(StringComparer.Ordinal)
    {
        "Microsoft.AspNetCore.Mvc.ControllerAttribute", "Microsoft.AspNetCore.Mvc.NonControllerAttribute",
        "Newtonsoft.Json.JsonConverterAttribute", "MessagePack.MessagePackFormatterAttribute",
    };

    private static readonly HashSet<string> Permissions = new(StringComparer.Ordinal)
    {
        "Microsoft.AspNetCore.Authorization.IAllowAnonymous", "Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute",
        "Microsoft.AspNetCore.Mvc.IgnoreAntiforgeryTokenAttribute",
        "Microsoft.AspNetCore.Cors.EnableCorsAttribute", "Microsoft.AspNetCore.RateLimiting.DisableRateLimitingAttribute",
        "Microsoft.AspNetCore.Mvc.DisableRequestSizeLimitAttribute",
    };

    /// <summary>
    /// Implemented by the attributes that define routes. In a class hierarchy, those of the most derived class or method
    /// replace the others.
    /// </summary>
    public const string RouteInterface = "Microsoft.AspNetCore.Mvc.Routing.IRouteTemplateProvider";

    /// <summary>
    /// Whether libraries read the attributes of the namespace by reflection, as they would find them on an inherited member:
    /// a test, a route, an injected property. .NET's own attributes are mostly about the member they are on.
    /// </summary>
    public static bool IsForLibraries(string ns) => MetadataNamespaces.Contains(ns) || !IsIgnored(ns);

    /// <summary>Whether a type gets this attribute from the class it embeds. Not .NET's own, such as a converter for the base.</summary>
    public static bool IsForDerivedTypes(string ns, string fullName) => !IsIgnored(ns) && !AboutTheBaseItself.Contains(fullName);

    /// <summary>
    /// Whether an overriding property gets it. Serializers don't look at the overridden one; validation does.
    /// </summary>
    public static bool IsForOverridingProperties(string ns) => !IsIgnored(ns) || ns.StartsWith("System.ComponentModel", StringComparison.Ordinal);

    /// <summary>
    /// Whether the attribute lifts a restriction, such as [AllowAnonymous]. On a type with several bases, that of one base
    /// would open up the members of the others too. So only the methods of its own base get it.
    /// </summary>
    /// <param name="selfBasesAndInterfaces">The full names of the attribute's class, its base classes and its interfaces.</param>
    public static bool IsPermission(IEnumerable<string> selfBasesAndInterfaces) => selfBasesAndInterfaces.Any(Permissions.Contains);

    private static bool IsIgnored(string ns) => IgnoredNamespaces.Any(i => ns == i || ns.StartsWith(i + ".", StringComparison.Ordinal));
}
