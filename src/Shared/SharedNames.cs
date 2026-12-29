namespace MultipleInheritance;

/// <summary>
/// The names that one component writes and another looks for. A name that differs in one of them causes no error: the other
/// component just finds nothing. This file is compiled into every component that uses one of them, Rider's plugin included.
/// </summary>
/// <remarks>The package's .targets files define the two symbols and the metadata key, and can't use these constants.</remarks>
internal static class SharedNames
{
    public const string InheritsAttribute = "MultipleInheritance.InheritsAttribute`1";

    /// <summary>On a constructor's parameter that takes an embedded base.</summary>
    public const string EmbeddedBaseAttribute = "MultipleInheritance.EmbeddedBaseAttribute";

    /// <summary>Asks the weaver to repeat attributes that C# doesn't let the generator write.</summary>
    public const string RepeatAttributesAttribute = "MultipleInheritance.RepeatAttributesAttribute";

    /// <summary>Defined by the package's targets in projects that turn the compiler extension off.</summary>
    public const string OptOutSymbol = "MULTIPLE_INHERITANCE_NO_COMPILER_EXTENSION";

    /// <summary>Defined by the package's targets where the weaver makes generic code work for embedded bases.</summary>
    public const string GenericsSymbol = "MULTIPLE_INHERITANCE_GENERICS";

    /// <summary>The same for a compiled library: <c>[assembly: AssemblyMetadata("MultipleInheritance.Generics", "true")]</c>.</summary>
    public const string GenericsMetadataKey = "MultipleInheritance.Generics";

    /// <summary>How the names of the generated files end.</summary>
    public const string GeneratedFileSuffix = ".Inherits.g.cs";

    /// <summary>Starts the names of the fields that hold the bases: <c>__base0</c>.</summary>
    public const string BaseFieldPrefix = "__base";

    /// <summary>Starts the names of the subclasses that override a base's members: <c>__OverridesOfBoat</c>.</summary>
    public const string OverridesTypePrefix = "__OverridesOf";

    /// <summary>In such a subclass, the field that holds the whole object.</summary>
    public const string OwnerField = "__owner";

    /// <summary>In such a subclass, starts the names of the methods that call the base's own implementation: <c>__Base_Sail</c>.</summary>
    public const string BaseCallPrefix = "__Base_";

    /// <summary>Starts the names of the interfaces that <c>base.Sail()</c> goes through: <c>__BaseOfBoat</c>.</summary>
    public const string BaseCallsTypePrefix = "__BaseOf";

    /// <summary>Starts the names of the methods that create a base: <c>__NewBase0</c> and, with arguments, <c>__NewBase0From</c>.</summary>
    public const string NewBasePrefix = "__NewBase";
    public const string NewBaseFromSuffix = "From";

    /// <summary>Registers the bases that exist from the start. The weaver calls it as soon as a constructor has stored them.</summary>
    public const string LinkBasesMethod = "__LinkBases";

    /// <summary>The weaver calls it at the end of every constructor.</summary>
    public const string RegisterBasesMethod = "__RegisterBases";

    /// <summary>Copies the bases a type embeds itself. The weaver has a record's copy constructor call it.</summary>
    public const string CopyBasesMethod = "__CopyBases";

    /// <summary>
    /// The nested interface that names the bases which mention a type parameter (<c>class Crate&lt;T&gt; : Car, Stack&lt;T&gt;</c>):
    /// C# doesn't accept those as <c>[Inherits&lt;Stack&lt;T&gt;&gt;]</c> (CS8968). Its one method has a parameter for each of
    /// them, so on <c>Crate&lt;int&gt;</c> it says <c>Stack&lt;int&gt;</c>.
    /// </summary>
    public const string GenericBasesInterface = "__GenericBases";

    /// <summary>Ends the names of the weaver's copies of generic code for embedded bases.</summary>
    public const string CopySuffix = "__Embedded";

    /// <summary>Starts the text that the generator throws where C# can't write a call of the base. The weaver replaces it.</summary>
    public const string ExactBaseCallMarker = "base call: ";

    /// <summary>Starts a comment line naming an override the generator decided on.</summary>
    public const string CheckedOverrideMarker = "// checked override: ";
}
