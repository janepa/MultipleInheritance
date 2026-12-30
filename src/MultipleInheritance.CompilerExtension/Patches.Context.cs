using System;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MultipleInheritance.CompilerExtension;

/// <content>Which compilation is compiled, and what the compiler is doing when it asks one of the patched checks.</content>
internal static partial class Patches
{
    private static PropertyInfo _binderCompilation = null!;
    private static FieldInfo _rewriterCompilation = null!;
    private static PropertyInfo _conversionsCompilation = null!;

    private static FieldInfo _binderFlags = null!;
    private static ulong _inExpressionTree;

    [ThreadStatic]
    private static CSharpCompilation? _current;

    /// <summary>
    /// The compilation this thread last bound or lowered code of, kept after that returns. Used when nothing
    /// else tells which compilation a check belongs to: the decision DAG of a pattern is built right after
    /// the binder checked that pattern, on the same thread, and its entry points can be inlined (the JIT of
    /// .NET Framework, which Visual Studio runs the compiler on, does), so their hooks don't always run.
    /// Weak, so that an idle thread of an IDE doesn't keep an old compilation in memory.
    /// </summary>
    [ThreadStatic]
    private static WeakReference<CSharpCompilation>? _last;

    private static CSharpCompilation? Last => _last is not null && _last.TryGetTarget(out CSharpCompilation? last) ? last : null;

    /// <summary>What the compiler is doing when a patched check runs.</summary>
    private enum Mode
    {
        /// <summary>Building a decision DAG, lowering patterns: their tests have passed the binder's checks.</summary>
        Other,

        /// <summary>Binding or lowering an <c>is</c> or <c>as</c> operator (<c>x is T</c>, <c>x as T</c>).</summary>
        Operator,

        /// <summary>The binder checks a type pattern the code spells out (CS8121).</summary>
        PatternCheck,
    }

    [ThreadStatic]
    private static Mode _mode;

    /// <summary>The type of that pattern.</summary>
    [ThreadStatic]
    private static SyntaxNode? _patternSyntax;

    /// <summary>What an entry point replaced, restored when it returns.</summary>
    private struct Context
    {
        public CSharpCompilation? Compilation;
        public SyntaxNode? PatternSyntax;
        public Mode Mode;
    }

    /// <summary>The entry points of binding, lowering and building decision DAGs: they say which compilation is compiled.</summary>
    private static Patch[] ContextPatches()
    {
        Type binder = CSharpType("Binder");
        Type rewriter = CSharpType("LocalRewriter");
        _binderCompilation = Property(binder, "Compilation");
        _rewriterCompilation = Field(rewriter, "_compilation");
        _conversionsCompilation = Property(CSharpType("ConversionsBase"), "Compilation");
        _binderFlags = Field(binder, "Flags");
        _inExpressionTree = Enum.IsDefined(_binderFlags.FieldType, "InExpressionTree")
            ? Convert.ToUInt64(Enum.Parse(_binderFlags.FieldType, "InExpressionTree"))
            : throw Missing(_binderFlags.FieldType.Name + ".InExpressionTree");

        MethodInfo[] dagEntries = CSharpType("DecisionDagBuilder").GetMethods(Static | BindingFlags.DeclaredOnly)
            .Where(m => m.Name.StartsWith("CreateDecisionDagFor", StringComparison.Ordinal)
                && m.GetParameters().Any(p => p.Name == "compilation" && p.ParameterType == typeof(CSharpCompilation)))
            .ToArray();
        if (dagEntries.Length == 0)
        {
            throw Missing("DecisionDagBuilder.CreateDecisionDagFor*");
        }

        return
        [
            EntryPoint(Method(binder, "CheckValidPatternType"), nameof(EnterPatternCheck)),
            EntryPoint(Method(binder, "BindIsOperator"), nameof(EnterBinder)),
            EntryPoint(Method(binder, "BindAsOperator"), nameof(EnterBinder)),
            EntryPoint(Method(rewriter, "VisitIsOperator"), nameof(EnterRewriter)),
            EntryPoint(Method(rewriter, "VisitAsOperator"), nameof(EnterRewriter)),
            EntryPoint(Method(rewriter, "Rewrite"), nameof(EnterCompilation)),
            .. dagEntries.Select(m => EntryPoint(m, nameof(EnterCompilation))),
        ];

        static Patch EntryPoint(MethodInfo original, string enter) =>
            new(original) { Prefix = PatchMethod(enter, original), Finalizer = OwnMethod(nameof(Exit)) };
    }

    /// <summary>Returns what it replaced. Without a <paramref name="compilation"/>, the last one stays.</summary>
    private static Context Enter(CSharpCompilation? compilation, Mode mode, SyntaxNode? patternSyntax = null)
    {
        var replaced = new Context { Compilation = _current, PatternSyntax = _patternSyntax, Mode = _mode };
        _current = compilation ?? _current;
        if (_current is not null && _current != Last)
        {
            _last = new WeakReference<CSharpCompilation>(_current);
        }

        _patternSyntax = patternSyntax;
        _mode = mode;
        return replaced;
    }

    private static void EnterBinder(object __instance, out Context __state) =>
        __state = Enter(_binderCompilation.GetValue(__instance) as CSharpCompilation, Mode.Operator);

    private static void EnterPatternCheck(object __instance, SyntaxNode? typeSyntax, out Context __state) =>
        __state = Enter(_binderCompilation.GetValue(__instance) as CSharpCompilation, Mode.PatternCheck, typeSyntax);

    private static void EnterRewriter(object __instance, out Context __state) =>
        __state = Enter(_rewriterCompilation.GetValue(__instance) as CSharpCompilation, Mode.Operator);

    private static void EnterCompilation(CSharpCompilation? compilation, out Context __state) => __state = Enter(compilation, Mode.Other);

    private static void Exit(Context __state)
    {
        _current = __state.Compilation;
        _patternSyntax = __state.PatternSyntax;
        _mode = __state.Mode;
    }

    /// <summary>
    /// Whether the value tested is the object the pattern started from, only narrowed by the compiler: the
    /// right side of <c>and</c> (<c>amphibian is DateTime d and Engine e</c>). A struct base it was
    /// narrowed to is then not a copy, and every test that the original object allows can succeed.
    /// </summary>
    private static bool TestsTheSameObject()
    {
        // Elsewhere (decision DAG, lowering of patterns) every test has passed the binder's check already. That
        // includes the DAG reaching GetIsOperatorConstantResult directly: the SDK's precompiled compiler may
        // inline the methods between, so no hook there is relied on.
        switch (_mode)
        {
            case Mode.Operator:
                return false; // 'x is T' and 'x as T' test the value as it is
            case Mode.Other:
                return true;
        }

        // From the type to the pattern that holds it ('DateTime dt', 'DateTime { Day: 1 }', 'DateTime')...
        SyntaxNode? node = _patternSyntax;
        while (node?.Parent is TypeSyntax)
        {
            node = node.Parent;
        }

        node = node?.Parent as PatternSyntax;

        // ...then out through the combinators that pass their input on unchanged ('or', 'not', parentheses).
        while (node?.Parent is BinaryPatternSyntax or UnaryPatternSyntax or ParenthesizedPatternSyntax)
        {
            if (node.Parent is BinaryPatternSyntax binary && binary.IsKind(SyntaxKind.AndPattern) && binary.Right == node)
            {
                return true;
            }

            node = node.Parent;
        }

        return false;
    }

    private static bool InExpressionTree(object? binder) =>
        binder is not null && (Convert.ToUInt64(_binderFlags.GetValue(binder)) & _inExpressionTree) != 0;

    /// <summary>The compilation that the compiler's <c>Conversions</c> belong to. The types don't tell if they're from a library.</summary>
    private static CSharpCompilation? CompiledBy(object? conversions) =>
        _conversionsCompilation.DeclaringType!.IsInstanceOfType(conversions) ? _conversionsCompilation.GetValue(conversions) as CSharpCompilation : null;

    /// <summary>
    /// Whether the extended rules hold where the compiler asks for a conversion of the <paramref name="type"/>. They do if nothing
    /// tells which compilation asks.
    /// </summary>
    private static bool IsEnabledFor(object conversions, object type) =>
        (CompiledBy(conversions) ?? _declaringCompilation.GetValue(type) as CSharpCompilation ?? Last) is not { } compilation || CompilerExtension.IsEnabled(compilation);

    private static bool Related(object source, object target, CSharpCompilation? compilation, bool sameObject = false)
    {
        try
        {
            // The value tested must be a class: a struct is a copy, with nothing to go back to, only its own bases (unless
            // 'and' only narrowed the original object to it). The type it is tested for may also be a struct base
            // (`boat is Engine e`, `amphibian as Engine?`). Either side may be an interface that the type that
            // inherits implements (`amphibian is Engine e and IAmphibious a`, `amphibious is Engine e`).
            if ((PublicSymbol(source) as ITypeSymbol)?.WithoutNullable is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } sourceType
                || (PublicSymbol(target) as ITypeSymbol)?.WithoutNullable is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } targetType
                || sourceType.TypeKind == TypeKind.Interface && targetType.TypeKind == TypeKind.Interface)
            {
                return false;
            }

            compilation ??= _current
                ?? _declaringCompilation.GetValue(source) as CSharpCompilation
                ?? _declaringCompilation.GetValue(target) as CSharpCompilation
                ?? Last;
            if (compilation is not null && !CompilerExtension.IsEnabled(compilation))
            {
                return false;
            }

            return sourceType.TypeKind == TypeKind.Struct && !sameObject
                ? TypeRelations.Inherits(sourceType, targetType)
                : TypeRelations.Related(sourceType, targetType, compilation, sameObject);
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            return false; // never break the compiler: fall back to the standard rules
        }
    }
}
