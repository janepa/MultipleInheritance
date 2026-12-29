using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.CodeFixes;

/// <summary>
/// Writes the override that completion inserts: with a call to the base implementation, or an exception if that is
/// abstract. The first line has no indentation, as the caret is there already.
/// </summary>
internal sealed class OverrideWriter(SemanticModel model, int position, string indent, string newLine)
{
    private const string NotImplemented = "throw new System.NotImplementedException();";

    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.MinimallyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly SymbolDisplayFormat ParameterFormat = TypeFormat
        .WithParameterOptions(SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName
            | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue);

    public string Write(Overridable chosen, bool isSealed)
    {
        string modifiers = AccessText(chosen.Access) + (isSealed ? " sealed" : "") + (HasPointers(chosen.Member) ? " unsafe" : "") + " override";
        return chosen.Member switch
        {
            IMethodSymbol method => Method(method, modifiers),
            IPropertySymbol property => Property(property, modifiers, chosen.Access),
            IEventSymbol @event => Event(@event, modifiers),
            _ => chosen.Member.Name,
        };
    }

    private string Method(IMethodSymbol method, string modifiers)
    {
        string name = Escape(method.Name) + (method.TypeParameters.Length == 0 ? "" : $"<{string.Join(", ", method.TypeParameters.Select(t => t.Name))}>");
        string returns = method.ReturnsVoid ? "void" : RefModifier(method.RefKind) + TypeName(method.ReturnType);
        string arguments = string.Join(", ", method.Parameters.Select(p => p.RefKind switch
        {
            RefKind.Ref => "ref ",
            RefKind.Out => "out ",
            RefKind.In or RefKind.RefReadOnlyParameter => "in ",
            _ => ObjectCast(p), // C# can't choose what 'base' calls when it runs
        } + Escape(p.Name)));
        string result = method.ReturnsVoid ? "" : method.RefKind == RefKind.None ? "return " : "return ref ";
        return Block(
            $"{modifiers} {returns} {name}({Parameters(method.Parameters)}){Constraints(method)}",
            [method.IsAbstract ? NotImplemented : $"{result}base.{name}({arguments});"]);
    }

    private string Property(IPropertySymbol property, string modifiers, Accessibility access)
    {
        string name = property.IsIndexer ? $"this[{Parameters(property.Parameters)}]" : Escape(property.Name);
        string reached = property.IsIndexer
            ? $"base[{string.Join(", ", property.Parameters.Select(p => ObjectCast(p) + Escape(p.Name)))}]"
            : "base." + Escape(property.Name);
        string head = $"{modifiers} {RefModifier(property.RefKind)}{TypeName(property.Type)} {name}";
        string read = property.IsAbstract || property.GetMethod?.IsAbstract == true
            ? NotImplemented
            : (property.RefKind == RefKind.None ? "" : "ref ") + reached + ";";

        // Null: there is no such accessor, or none that can be overridden here.
        Accessibility? getAccess = property.GetMethod?.OverrideAccessibility(model.Compilation);
        Accessibility? setAccess = property is { IsIndexer: true, SetMethod.IsInitOnly: true } ? null : property.SetMethod?.OverrideAccessibility(model.Compilation);
        if (property.GetMethod is not null && setAccess is null)
        {
            return $"{head} => {read}";
        }

        var accessors = new List<string>();
        if (getAccess is not null)
        {
            accessors.Add($"{AccessorModifier(getAccess.Value, access)}get => {read}");
        }

        if (setAccess is not null && property.SetMethod is { } setter)
        {
            string write = setter.IsAbstract ? NotImplemented : $"{reached} = value;";
            accessors.Add($"{AccessorModifier(setAccess.Value, access)}{(setter.IsInitOnly ? "init" : "set")} => {write}");
        }

        return Block(head, accessors);
    }

    private string Event(IEventSymbol @event, string modifiers)
    {
        string name = Escape(@event.Name);
        string add = @event.IsAbstract ? NotImplemented : $"base.{name} += value;";
        string remove = @event.IsAbstract ? NotImplemented : $"base.{name} -= value;";
        return Block($"{modifiers} event {TypeName(@event.Type)} {name}", [$"add => {add}", $"remove => {remove}"]);
    }

    private string Block(string head, IEnumerable<string> lines) =>
        head + newLine
        + indent + "{" + newLine
        + string.Concat(lines.Select(line => $"{indent}    {line}{newLine}"))
        + indent + "}";

    private string TypeName(ITypeSymbol type) => type.ToMinimalDisplayString(model, position, TypeFormat);

    private string Parameters(IEnumerable<IParameterSymbol> parameters) =>
        string.Join(", ", parameters.Select(p => p.ToMinimalDisplayString(model, position, ParameterFormat)));

    private static string AccessText(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => "public",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.Internal => "internal",
        _ => "private protected",
    };

    private static string RefModifier(RefKind kind) => kind == RefKind.Ref ? "ref " : kind == RefKind.RefReadOnly ? "ref readonly " : "";

    /// <summary>Without them, C# reads <c>T?</c> as <c>Nullable&lt;T&gt;</c>: an override only inherits what the constraints allow, not what they mean.</summary>
    private static string Constraints(IMethodSymbol method) => string.Concat(method.TypeParameters
        .Where(t => !t.IsValueType && method.Parameters.Select(p => p.Type).Append(method.ReturnType).Any(type => type.MentionsNullable(t)))
        .Select(t => $" where {t.Name} : {(t.IsReferenceType ? "class" : "default")}"));

    private static string ObjectCast(IParameterSymbol parameter) => parameter.Type.TypeKind == TypeKind.Dynamic ? "(object)" : "";

    private static bool HasPointers(ISymbol member) => member switch
    {
        IMethodSymbol method => method.Parameters.Select(p => p.Type).Append(method.ReturnType),
        IPropertySymbol property => property.Parameters.Select(p => p.Type).Append(property.Type),
        _ => [],
    } is var types && types.Any(IsPointer);

    private static bool IsPointer(ITypeSymbol type) =>
        type is IPointerTypeSymbol or IFunctionPointerTypeSymbol || type is IArrayTypeSymbol array && IsPointer(array.ElementType);

    private static string AccessorModifier(Accessibility accessor, Accessibility property) =>
        accessor == property ? "" : AccessText(accessor) + " ";

    private static string Escape(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? $"@{name}" : name;
}
