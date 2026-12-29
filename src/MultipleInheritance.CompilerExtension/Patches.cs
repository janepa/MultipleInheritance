using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MultipleInheritance.CompilerExtension;

/// <summary>
/// The patched compiler internals (Roslyn 5.x). Each check that decides "a <c>T</c> can never be a
/// <c>U</c>" is patched to answer "it can" for types multiple inheritance relates:
/// <list type="bullet">
/// <item><c>Binder.ExpressionOfTypeMatchesPatternType</c>: type patterns (CS8121) and what the decision DAG learns from them (CS8518, pruned arms).</item>
/// <item><c>Binder.GetIsOperatorConstantResult</c>: <c>x is T</c> (CS0184) and its lowering to <c>false</c>.</item>
/// <item><c>Binder.BindIsOperator</c>: <c>x is T</c> is a pattern for a union, which an expression tree can't have (CS8122).</item>
/// <item><c>Binder.GetAsOperatorConstantResult</c>: lowering of <c>x as T</c> to <c>null</c>.</item>
/// <item><c>Binder.ReportAsOperatorConversionDiagnostics</c>: <c>x as T</c> (CS0039).</item>
/// <item><c>ConversionsBase.AnalyzeImplicitUnionConversions</c>: a base doesn't convert implicitly to a type that inherits it.</item>
/// <item><c>MethodTypeInferrer.LowerBoundClassInference</c>, <c>ConstraintsHelper.CheckConstraintType</c> and
/// <c>ConversionsBase.ClassifyImplicitBuiltInConversionSlow</c>: generic code accepts a type for its embedded bases.</item>
/// <item><c>Binder.MethodIsCompatibleWithDelegateOrFunctionPointer</c> (CS0123) and <c>Binder.ResolveMethodGroupInternal</c>
/// (CS0407): a method that takes a <c>Boat</c> can be an <c>Action&lt;AmphibiousCar&gt;</c>.</item>
/// </list>
/// The entry points of binding, decision-DAG building and lowering record which compilation is being
/// compiled, so the checks honour that compilation's opt-out.
/// </summary>
internal static class Patches
{
    private const string HarmonyId = "MultipleInheritance.CompilerExtension";
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static readonly Assembly Roslyn = typeof(CSharpCompilation).Assembly;

    private static PropertyInfo _publicSymbol = null!;
    private static PropertyInfo _declaringCompilation = null!;
    private static PropertyInfo _binderCompilation = null!;
    private static FieldInfo _rewriterCompilation = null!;
    private static object _false = null!;
    private static object _true = null!;

    [ThreadStatic]
    private static CSharpCompilation? _current;

    /// <summary>
    /// The compilation this thread last bound or lowered code of, kept after that returns. Used when nothing
    /// else tells which compilation a check belongs to: the decision DAG of a pattern is built right after
    /// the binder checked that pattern, on the same thread, and its entry points can be inlined (the JIT of
    /// .NET Framework, which Visual Studio runs the compiler on, does), so their hooks don't always run.
    /// </summary>
    [ThreadStatic]
    private static CSharpCompilation? _last;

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

    /// <summary>
    /// Applies every patch, or none. Returns why not, or null on success. <paramref name="replace"/>: another
    /// build of this assembly patched the compiler before; its patches (same Harmony id) are removed first.
    /// </summary>
    public static string? Apply(bool replace = false)
    {
        Type? binder = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Binder");
        Type? symbol = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Symbol");
        Type? dagBuilder = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.DecisionDagBuilder");
        Type? rewriter = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.LocalRewriter");
        Type? constantValue = typeof(Compilation).Assembly.GetType("Microsoft.CodeAnalysis.ConstantValue");
        if (binder is null || symbol is null || dagBuilder is null || rewriter is null || constantValue is null)
        {
            return "a compiler type was not found";
        }

        PropertyInfo? publicSymbol = symbol.GetProperty("ISymbol", BindingFlags.NonPublic | BindingFlags.Instance);
        PropertyInfo? declaringCompilation = symbol.GetProperty("DeclaringCompilation", BindingFlags.NonPublic | BindingFlags.Instance);
        PropertyInfo? binderCompilation = binder.GetProperty("Compilation", BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo? rewriterCompilation = rewriter.GetField("_compilation", BindingFlags.NonPublic | BindingFlags.Instance);
        object? constantFalse = constantValue.GetField("False", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
            ?? constantValue.GetProperty("False", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        object? constantTrue = constantValue.GetField("True", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
            ?? constantValue.GetProperty("True", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        if (publicSymbol is null || declaringCompilation is null || binderCompilation is null || rewriterCompilation is null || constantFalse is null || constantTrue is null)
        {
            return "a compiler member was not found";
        }

        // Every patched method, with the parameters the patches bind to by name.
        var plan = new List<(MethodInfo? Original, string Patch, string Kind, string[] Parameters)>
        {
            (Single(binder, "ExpressionOfTypeMatchesPatternType"), nameof(PatternPostfix), "postfix", ["expressionType", "patternType"]),
            (Single(binder, "GetIsOperatorConstantResult"), nameof(ConstantPostfix), "postfix", ["operandType", "targetType"]),
            (Single(binder, "GetAsOperatorConstantResult"), nameof(ConstantPostfix), "postfix", ["operandType", "targetType"]),
            (Single(binder, "ReportAsOperatorConversionDiagnostics"), nameof(AsPrefix), "prefix", ["compilation", "operandType", "targetType"]),
            (Single(binder, "CheckValidPatternType"), nameof(EnterPatternCheck), "context", ["typeSyntax"]),
            (Single(binder, "BindIsOperator"), nameof(EnterBinder), "context", []),
            (Single(binder, "BindIsOperator"), nameof(IsOperatorTranspiler), "transpiler", []),
            (Single(binder, "BindAsOperator"), nameof(EnterBinder), "context", []),
            (Single(rewriter, "VisitIsOperator"), nameof(EnterRewriter), "context", []),
            (Single(rewriter, "VisitAsOperator"), nameof(EnterRewriter), "context", []),
            (Single(rewriter, "Rewrite"), nameof(EnterCompilation), "context", ["compilation"]),
        };

        List<MethodInfo> dagEntries = dagBuilder.GetMethods(All)
            .Where(m => m.IsStatic && m.Name.StartsWith("CreateDecisionDagFor", StringComparison.Ordinal)
                && m.GetParameters().Any(p => p.Name == "compilation" && p.ParameterType == typeof(CSharpCompilation)))
            .ToList();
        if (dagEntries.Count == 0)
        {
            return "DecisionDagBuilder.CreateDecisionDagFor* was not found";
        }

        plan.AddRange(dagEntries.Select(m => ((MethodInfo?)m, nameof(EnterCompilation), "context", new[] { "compilation" })));

        // The base list: 'class AmphibiousCar : Car, Boat, Engine'.
        Type? sourceNamedType = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Symbols.SourceNamedTypeSymbol");
        MethodInfo? declaredBases = sourceNamedType is null ? null : Single(sourceNamedType, "MakeOneDeclaredBases");
        plan.Add((declaredBases, nameof(BasesPrefix), "bases", ["diagnostics"]));
        Type? diagnosticBag = typeof(Compilation).Assembly.GetType("Microsoft.CodeAnalysis.DiagnosticBag");
        FieldInfo? bindingBag = declaredBases?.GetParameters().FirstOrDefault(p => p.Name == "diagnostics")?.ParameterType is { } bagType
            ? FindField(bagType, "DiagnosticBag")
            : null;
        MethodInfo? toReadOnly = diagnosticBag?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "ToReadOnly" && !m.IsGenericMethodDefinition && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(bool));
        MethodInfo? clear = diagnosticBag?.GetMethod("Clear", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
        MethodInfo? add = diagnosticBag?.GetMethod("Add", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(Diagnostic)], null);
        PropertyInfo? arguments = typeof(Diagnostic).GetProperty("Arguments", BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo? diagnosticInfo = FindField(typeof(Compilation).Assembly.GetType("Microsoft.CodeAnalysis.DiagnosticWithInfo"), "_info");
        Type? lazyInfo = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.LazyDiagnosticInfo");
        if (bindingBag is null || toReadOnly is null || clear is null || add is null || arguments is null || diagnosticInfo is null || lazyInfo is null)
        {
            return "a compiler member for the base list was not found";
        }

        // Overrides of members of embedded bases: 'public override void Write(char value)' (CS0115) and 'base.Write(value)'.
        Type? memberContainer = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Symbols.SourceMemberContainerTypeSymbol");
        MethodInfo? checkAgainstBase = memberContainer is null ? null : Single(memberContainer, "CheckMembersAgainstBaseType");
        plan.Add((checkAgainstBase, nameof(OverridesPrefix), "overrides", ["diagnostics"]));
        plan.Add((Single(binder, "BindBase"), nameof(BasePostfix), "postfix", ["node"]));
        Type? boundBase = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.BoundBaseReference");
        Type? typeSymbol = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Symbols.TypeSymbol");
        MethodInfo? updateBase = boundBase?.GetMethod("Update", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, typeSymbol is null ? Type.EmptyTypes : [typeSymbol], null);
        PropertyInfo? boundType = boundBase?.GetProperty("Type", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        PropertyInfo? containingType = binder.GetProperty("ContainingType", BindingFlags.NonPublic | BindingFlags.Instance);
        PropertyInfo? underlying = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Symbols.PublicModel.Symbol")
            ?.GetProperty("UnderlyingSymbol", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        // What the IDE shows for 'base.Write' (hover, go to definition): the embedded base's own member.
        plan.Add((Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.CSharpSemanticModel")?.GetMethod("GetSymbolInfo", BindingFlags.Public | BindingFlags.Instance, null, [typeof(ExpressionSyntax), typeof(System.Threading.CancellationToken)], null), nameof(SymbolInfoPostfix), "postfix", []));
        ConstructorInfo? symbolInfo = typeof(SymbolInfo).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(ISymbol), typeof(ImmutableArray<ISymbol>), typeof(CandidateReason)], null);
        // The constraints of 'public override T Get<T>()', which C# takes from the overridden method.
        plan.Add((Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Symbols.OverriddenMethodTypeParameterMap") is { } constraintMap ? Single(constraintMap, "GetOverriddenMethod") : null, nameof(ConstraintsPostfix), "postfix", ["overridingMethod"]));
        if (updateBase is null || boundType is null || containingType is null || underlying is null || symbolInfo is null)
        {
            return "a compiler member for overrides was not found";
        }

        // Casts between types that only an object with several bases has in common, and extension methods of embedded bases.
        Type? conversions = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.ConversionsBase");
        plan.Add((conversions is null ? null : Single(conversions, "ClassifyExplicitBuiltInOnlyConversion"), nameof(CastPostfix), "postfix", ["source", "destination", "forCast"]));
        plan.Add((conversions is null ? null : Single(conversions, "ClassifyImplicitExtensionMethodThisArgConversion"), nameof(ReceiverPostfix), "postfix", ["sourceType", "destination", "isMethodGroupConversion"]));
        plan.Add((conversions is null ? null : Single(conversions, "IsValidExtensionMethodThisArgConversion"), nameof(ValidReceiverPostfix), "postfix", ["conversion"]));
        // '==' between such types.
        plan.Add((Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.BuiltInOperators") is { } operators ? Single(operators, "IsValidObjectEquality") : null, nameof(ObjectEqualityPostfix), "postfix", ["leftType", "rightType"]));
        MethodInfo? unionConversion = conversions is null ? null : Single(conversions, "AnalyzeImplicitUnionConversions");
        plan.Add((unionConversion, nameof(UnionConversionPostfix), "postfix", ["source", "target"]));
        object? noConversion = typeof(Conversion).GetProperty("NoConversion", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
            ?? typeof(Conversion).GetField("NoConversion", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        MethodInfo? implicitConversion = conversions is null ? null : Single(conversions, "ClassifyImplicitConversionFromType");
        object? explicitReference = typeof(Conversion).GetProperty("ExplicitReference", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
            ?? typeof(Conversion).GetField("ExplicitReference", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        if (implicitConversion?.GetParameters().LastOrDefault()?.ParameterType is not { IsByRef: true } useSiteInfo || explicitReference is null || noConversion is null)
        {
            return "a compiler member for conversions was not found";
        }

        // Whether code is in an expression tree.
        FieldInfo? conversionsBinder = FindField(Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Conversions"), "_binder");
        FieldInfo? binderFlags = FindField(binder, "Flags");
        if (conversionsBinder is null || binderFlags is null || !Enum.IsDefined(binderFlags.FieldType, "InExpressionTree"))
        {
            return "a compiler member for expression trees was not found";
        }

        // Generic code: finding T, 'where T : Boat', and a List<AmphibiousCar> as an IEnumerable<Boat>.
        Type? inferrer = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.MethodTypeInferrer");
        Type? constraints = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Symbols.ConstraintsHelper");
        MethodInfo? checkConstraint = constraints is null ? null : Single(constraints, "CheckConstraintType");
        plan.Add((inferrer is null ? null : Single(inferrer, "LowerBoundClassInference"), nameof(InferencePostfix), "postfix", ["source", "target"]));
        plan.Add((checkConstraint, nameof(ConstraintPrefix), "prefix", ["containingSymbol", "args", "typeArgument", "constraintType"]));
        plan.Add((conversions is null ? null : Single(conversions, "ClassifyImplicitBuiltInConversionSlow"), nameof(ViewPostfix), "postfix", ["source", "destination"]));
        MethodInfo? exactInference = inferrer is null ? null : Single(inferrer, "ExactTypeArgumentInference");
        FieldInfo? inferrerCompilation = FindField(inferrer, "_compilation");
        FieldInfo? constraintCompilation = FindField(checkConstraint?.GetParameters().FirstOrDefault(p => p.Name == "args")?.ParameterType.GetElementType(), "CurrentCompilation");
        PropertyInfo? conversionsCompilation = conversions?.GetProperty("Compilation", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        PropertyInfo? annotatedType = Roslyn.GetType("Microsoft.CodeAnalysis.CSharp.Symbols.TypeWithAnnotations")
            ?.GetProperty("Type", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        object? implicitReference = typeof(Conversion).GetProperty("ImplicitReference", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
            ?? typeof(Conversion).GetField("ImplicitReference", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
        if (exactInference?.GetParameters().Length != 3 || inferrerCompilation is null || constraintCompilation is null || conversionsCompilation is null
            || annotatedType is null || implicitReference is null)
        {
            return "a compiler member for generic code was not found";
        }

        // The name of a method as a delegate: 'amphibians.ForEach(Moor)'.
        MethodInfo? resolveGroup = Single(binder, "ResolveMethodGroupInternal");
        plan.Add((Single(binder, "MethodIsCompatibleWithDelegateOrFunctionPointer"), nameof(MethodNamePrefix), "prefix", ["isExtensionMethod", "method", "delegateType"]));
        plan.Add((resolveGroup, nameof(MethodGroupPostfix), "postfix", ["returnType"]));
        FieldInfo? overloadResult = FindField(resolveGroup?.ReturnType, "OverloadResolutionResult");
        PropertyInfo? overloadSucceeded = overloadResult?.FieldType.GetProperty("Succeeded", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        PropertyInfo? validResult = overloadResult?.FieldType.GetProperty("ValidResult", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        PropertyInfo? overloadMember = validResult?.PropertyType.GetProperty("Member", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (overloadResult is null || overloadSucceeded is null || validResult is null || overloadMember is null)
        {
            return "a compiler member for method names was not found";
        }

        foreach (var (original, patch, _, parameters) in plan)
        {
            if (original is null)
            {
                return $"a compiler method for '{patch}' was not found";
            }

            string[] names = original.GetParameters().Select(p => p.Name ?? "").ToArray();
            string? missing = parameters.FirstOrDefault(p => !names.Contains(p));
            if (missing is not null)
            {
                return $"'{original.DeclaringType?.Name}.{original.Name}' has no parameter '{missing}'";
            }
        }

        _publicSymbol = publicSymbol;
        _declaringCompilation = declaringCompilation;
        _binderCompilation = binderCompilation;
        _rewriterCompilation = rewriterCompilation;
        _false = constantFalse;
        _true = constantTrue;
        _bindingBag = bindingBag;
        _toReadOnly = toReadOnly;
        _clear = clear;
        _add = add;
        _arguments = arguments;
        _diagnosticInfo = diagnosticInfo;
        _lazyInfo = lazyInfo;
        _updateBase = updateBase;
        _boundType = boundType;
        _containingType = containingType;
        _underlying = underlying;
        _symbolInfo = symbolInfo;
        _implicitConversion = implicitConversion;
        _useSiteInfo = useSiteInfo.GetElementType()!;
        _explicitReference = (Conversion)explicitReference;
        _unionConversion = unionConversion!;
        _noConversion = (Conversion)noConversion;
        _conversionsBinder = conversionsBinder;
        _binderFlags = binderFlags;
        _inExpressionTree = Convert.ToUInt64(Enum.Parse(binderFlags.FieldType, "InExpressionTree"));
        _exactInference = exactInference;
        _inferrerCompilation = inferrerCompilation;
        _constraintCompilation = constraintCompilation;
        _conversionsCompilation = conversionsCompilation;
        _annotatedType = annotatedType;
        _implicitReference = (Conversion)implicitReference;
        _overloadResult = overloadResult;
        _overloadSucceeded = overloadSucceeded;
        _validResult = validResult;
        _overloadMember = overloadMember;
        _returnTypeIndex = resolveGroup!.GetParameters().Single(p => p.Name == "returnType").Position;

        var harmony = new Harmony(HarmonyId);
        if (replace)
        {
            // Harmony keeps its patch state per process, shared by every copy of Harmony, so this also
            // removes patches made through another build's copy. Were it to miss some, those would only add
            // their own, older rules to these: each patch can only widen what the compiler accepts.
            harmony.UnpatchAll(HarmonyId);
        }

        try
        {
            var exit = new HarmonyMethod(typeof(Patches).GetMethod(nameof(Exit), BindingFlags.NonPublic | BindingFlags.Static));
            foreach (var (original, patch, kind, _) in plan)
            {
                var method = new HarmonyMethod(typeof(Patches).GetMethod(patch, BindingFlags.NonPublic | BindingFlags.Static));
                switch (kind)
                {
                    case "postfix":
                        harmony.Patch(original, postfix: method);
                        break;
                    case "prefix":
                        harmony.Patch(original, prefix: method);
                        break;
                    case "transpiler":
                        harmony.Patch(original, transpiler: method);
                        break;
                    case "bases":
                        harmony.Patch(original, prefix: method, postfix: new HarmonyMethod(typeof(Patches).GetMethod(nameof(BasesPostfix), BindingFlags.NonPublic | BindingFlags.Static)));
                        break;
                    case "overrides":
                        harmony.Patch(original, prefix: method, postfix: new HarmonyMethod(typeof(Patches).GetMethod(nameof(OverridesPostfix), BindingFlags.NonPublic | BindingFlags.Static)));
                        break;
                    default:
                        harmony.Patch(original, prefix: method, finalizer: exit);
                        break;
                }
            }
        }
        catch (Exception e)
        {
            harmony.UnpatchAll(HarmonyId);
            return $"{e.GetType().Name}: {e.Message}";
        }

        return null;
    }

    private static FieldInfo? FindField(Type? type, string name)
    {
        for (; type is not null; type = type.BaseType)
        {
            if (type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { } field)
            {
                return field;
            }
        }

        return null;
    }

    private static MethodInfo? Single(Type type, string name)
    {
        MethodInfo[] methods = type.GetMethods(All).Where(m => m.Name == name).ToArray();
        return methods.Length == 1 ? methods[0] : null;
    }

    // ------------------------------------------------------------------ which compilation is compiled

    private static Context Save() => new() { Compilation = _current, PatternSyntax = _patternSyntax, Mode = _mode };

    private static void EnterBinder(object __instance, out Context __state)
    {
        __state = Save();
        _current = _binderCompilation.GetValue(__instance) as CSharpCompilation ?? _current;
        _last = _current ?? _last;
        _patternSyntax = null;
        _mode = Mode.Operator;
    }

    private static void EnterPatternCheck(object __instance, SyntaxNode? typeSyntax, out Context __state)
    {
        EnterBinder(__instance, out __state);
        _patternSyntax = typeSyntax;
        _mode = Mode.PatternCheck;
    }

    private static void EnterRewriter(object __instance, out Context __state)
    {
        __state = Save();
        _current = _rewriterCompilation.GetValue(__instance) as CSharpCompilation ?? _current;
        _last = _current ?? _last;
        _patternSyntax = null;
        _mode = Mode.Operator;
    }

    private static void EnterCompilation(CSharpCompilation? compilation, out Context __state)
    {
        __state = Save();
        _current = compilation ?? _current;
        _last = _current ?? _last;
        _patternSyntax = null;
        _mode = Mode.Other;
    }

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

    // ------------------------------------------------------------------ the extended rules

    private static void PatternPostfix(object expressionType, object patternType, ref object? __result)
    {
        if (ReferenceEquals(__result, _false) && Related(expressionType, patternType, null, TestsTheSameObject()))
        {
            __result = null; // "decided at run time"
        }
    }

    /// <summary>
    /// "Always true" stays: multiple inheritance only adds types a value can have, it takes none away. The decision DAG
    /// asks this too, and finds arms that an earlier one makes unreachable with it (CS8510, CS8120).
    /// </summary>
    private static void ConstantPostfix(object operandType, object targetType, ref object? __result)
    {
        if (__result is not null && !ReferenceEquals(__result, _true) && Related(operandType, targetType, null, TestsTheSameObject()))
        {
            __result = null; // not always false / always null
        }
    }

    private const string IsUnionMatchingGetter = "get_IsUnionMatching";

    /// <summary>
    /// The compiler binds <c>amphibian is Boat</c> as a pattern, because the generator makes the type a union, and goes on with
    /// the operator if the pattern isn't about one. This has <see cref="IsUnionPattern"/> decide that. A compiler without
    /// unions has nothing to change.
    /// </summary>
    private static IEnumerable<CodeInstruction> IsOperatorTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo decide = typeof(Patches).GetMethod(nameof(IsUnionPattern), BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.operand is MethodInfo { Name: IsUnionMatchingGetter })
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0) { labels = instruction.labels };
                yield return new CodeInstruction(OpCodes.Call, decide);
            }
            else
            {
                yield return instruction;
            }
        }
    }

    /// <summary>
    /// Not in an expression tree, which can only have the operator, nor for a test that can't succeed: like any other class,
    /// <c>amphibian is string</c> gets a warning (CS0184), not an error (CS8121). A union that the code declares keeps C#'s rules.
    /// </summary>
    private static bool IsUnionPattern(object pattern, object binder)
    {
        const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        Type type = pattern.GetType();
        if (type.GetProperty("IsUnionMatching", Members)?.GetValue(pattern) is not true)
        {
            return false;
        }

        try
        {
            return !((InExpressionTree(binder) || type.GetProperty("HasErrors", Members)?.GetValue(pattern) is true)
                && type.GetProperty("InputType", Members)?.GetValue(pattern) is { } input
                && _publicSymbol.GetValue(input) is INamedTypeSymbol tested
                && TypeRelations.HasBases(tested)
                && _binderCompilation.GetValue(binder) is CSharpCompilation compilation
                && CompilerExtension.IsEnabled(compilation));
        }
        catch
        {
            return true; // never break the compiler: fall back to the standard rules
        }
    }

    private static FieldInfo _conversionsBinder = null!;
    private static FieldInfo _binderFlags = null!;
    private static ulong _inExpressionTree;

    private static bool InExpressionTree(object? binder) =>
        binder is not null && (Convert.ToUInt64(_binderFlags.GetValue(binder)) & _inExpressionTree) != 0;

    private static bool AsPrefix(CSharpCompilation compilation, object operandType, object targetType, ref bool __result)
    {
        if (Related(operandType, targetType, compilation)
            && _publicSymbol.GetValue(operandType) is ITypeSymbol source
            && _publicSymbol.GetValue(targetType) is ITypeSymbol target
            && compilation.ClassifyConversion(source, target) is not ({ IsReference: true } or { IsBoxing: true } or { IsUnboxing: true } or { IsIdentity: true } or { IsNullable: true }))
        {
            __result = false; // no CS0039
            return false;
        }

        return true;
    }

    // ------------------------------------------------------------------ casts and extension methods

    private static MethodInfo _implicitConversion = null!;
    private static Type _useSiteInfo = null!;
    private static Conversion _explicitReference;
    private static MethodInfo _unionConversion = null!;
    private static Conversion _noConversion;

    /// <summary>Set while <see cref="CastPostfix"/> asks for the conversion that <see cref="UnionConversionPostfix"/> hides.</summary>
    [ThreadStatic]
    private static bool _forCast;

    /// <summary>
    /// The generator makes a type a C# union of its bases, and a union converts implicitly from each of its case types.
    /// Between classes that is a downcast, which needs a cast. Without this, C# also counts the conversion where nobody
    /// asked for it: <c>flag ? amphibian : boat</c> has no type then, because each converts to the other, and an overload that
    /// takes an AmphibiousCar wins over the one that takes the Boat passed in. Where the extension is off, MI0008 reports
    /// the assignments.
    /// </summary>
    private static void UnionConversionPostfix(object __instance, object? source, object target, ref Conversion __result)
    {
        if (_forCast || !__result.IsUnion || source is null)
        {
            return;
        }

        try
        {
            if (_publicSymbol.GetValue(source) is INamedTypeSymbol from
                && _publicSymbol.GetValue(target) is INamedTypeSymbol to
                && TypeRelations.IsDowncast(from, to)
                && ((CompiledBy(__instance) ?? _declaringCompilation.GetValue(target) as CSharpCompilation ?? _last) is not { } compilation || CompilerExtension.IsEnabled(compilation)))
            {
                __result = _noConversion;
            }
        }
        catch
        {
            // never break the compiler: MI0008 reports it
        }
    }

    private static Conversion UnionConversion(object conversions, object source, object destination)
    {
        _forCast = true;
        try
        {
            return (Conversion)_unionConversion.Invoke(conversions, [null, source, destination, Activator.CreateInstance(_useSiteInfo)])!;
        }
        finally
        {
            _forCast = false;
        }
    }

    /// <summary>
    /// <c>(AmphibiousTruck)boat</c>, where <c>AmphibiousTruck : AmphibiousCar</c>, or <c>(Car)boat</c>: C# knows no conversion
    /// (CS0030), but the object the boat belongs to can be one. It becomes a cast between classes, which the IL weaver
    /// has the runtime do. Casts to a type that embeds the base itself have a conversion in the generated code.
    /// </summary>
    private static void CastPostfix(object __instance, object source, object destination, bool forCast, ref Conversion __result)
    {
        if (__result.Exists)
        {
            return;
        }

        try
        {
            if (_publicSymbol.GetValue(source) is INamedTypeSymbol { IsReferenceType: true, SpecialType: not SpecialType.System_Object }
                && _publicSymbol.GetValue(destination) is INamedTypeSymbol { IsReferenceType: true }
                && Related(source, destination, CompiledBy(__instance)))
            {
                // The cast that the generated code has. Without one written, it only tells C# that a cast would do (CS0266),
                // or that 'foreach (AmphibiousCar car in boats)' can. An expression tree can only have a cast between classes.
                Conversion union = UnionConversion(__instance, source, destination);
                if (union.Exists)
                {
                    bool inExpressionTree = _conversionsBinder.DeclaringType!.IsInstanceOfType(__instance) && InExpressionTree(_conversionsBinder.GetValue(__instance));
                    __result = forCast && !inExpressionTree ? union : _explicitReference;
                }
                else if (forCast && !ImplicitConversion(__instance, source, destination).Exists)
                {
                    __result = _explicitReference;
                }
            }
            else if (HasView(__instance, destination, source))
            {
                __result = _explicitReference; // (AmphibiousCar[])boats, the way back from a view
            }
        }
        catch
        {
            // never break the compiler: the error stays
        }
    }

    /// <summary>
    /// <c>amphibian == boat</c>: C# compares two objects when one of their types can be cast to the other. The rewriter has
    /// them compared as whole objects, because the boat is another object than the one that embeds it. Two records with the
    /// same base can be compared too, with the operator of that base. Records of different types are never equal.
    /// </summary>
    /// <param name="__0">The compiler's <c>Conversions</c>.</param>
    private static void ObjectEqualityPostfix(object? __0, object? leftType, object? rightType, ref bool __result)
    {
        if (__result || leftType is null || rightType is null)
        {
            return;
        }

        try
        {
            __result = _publicSymbol.GetValue(leftType) is ITypeSymbol { IsReferenceType: true } left
                && _publicSymbol.GetValue(rightType) is ITypeSymbol { IsReferenceType: true } right
                && (Related(leftType, rightType, CompiledBy(__0))
                    || left is INamedTypeSymbol a && right is INamedTypeSymbol b && TypeRelations.ShareRecord(a, b)
                        && (CompiledBy(__0) ?? _last) is { } compilation && CompilerExtension.IsEnabled(compilation));
        }
        catch
        {
            // never break the compiler: the error stays
        }
    }

    /// <summary>
    /// <c>amphibian.Moor()</c>, where <c>static void Moor(this Boat boat)</c>: for the receiver of an extension method, C# only
    /// accepts conversions that keep the object. This adds the generated one from a type to its embedded base. For the name of
    /// such a method, as in <c>Action moor = amphibian.Moor</c>, the compiler generates no conversion: the weaver adds it.
    /// </summary>
    private static void ReceiverPostfix(object __instance, object? sourceType, object destination, bool isMethodGroupConversion, ref Conversion __result)
    {
        if (__result.Exists || sourceType is null)
        {
            return;
        }

        try
        {
            if (isMethodGroupConversion && !(_conversionsCompilation.GetValue(__instance) is CSharpCompilation current && CompilerExtension.HasGenerics(current)))
            {
                return;
            }

            // 'fleet.Sail()', where 'static void Sail(this IEnumerable<Boat> boats)'.
            if (HasView(__instance, sourceType, destination))
            {
                __result = _implicitReference;
                return;
            }

            if (_publicSymbol.GetValue(sourceType) is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } source
                && _publicSymbol.GetValue(destination) is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } target
                && TypeRelations.Inherits(source, target)
                && ((CompiledBy(__instance) ?? _declaringCompilation.GetValue(sourceType) as CSharpCompilation ?? _last) is not { } compilation || CompilerExtension.IsEnabled(compilation))
                && ImplicitConversion(__instance, sourceType, destination) is { IsUserDefined: true } conversion
                && !(isMethodGroupConversion && target.IsValueType))
            {
                __result = isMethodGroupConversion ? _implicitReference : conversion;
            }
        }
        catch
        {
            // never break the compiler: the extension method stays unavailable
        }
    }

    /// <summary>Only <see cref="ReceiverPostfix"/> comes up with a conversion operator here.</summary>
    private static void ValidReceiverPostfix(Conversion conversion, ref bool __result) => __result |= conversion is { IsUserDefined: true, IsImplicit: true };

    private static Conversion ImplicitConversion(object conversions, object source, object destination) =>
        (Conversion)_implicitConversion.Invoke(conversions, [source, destination, Activator.CreateInstance(_useSiteInfo)])!;

    // ------------------------------------------------------------------ generic code

    private static MethodInfo _exactInference = null!;
    private static FieldInfo _inferrerCompilation = null!;
    private static FieldInfo _constraintCompilation = null!;
    private static PropertyInfo _conversionsCompilation = null!;
    private static PropertyInfo _annotatedType = null!;
    private static Conversion _implicitReference;

    /// <summary>
    /// <c>Launch(toolBox)</c>, where <c>void Launch&lt;T&gt;(Crate&lt;T&gt; crate)</c> and <c>class ToolBox : Car, Crate&lt;int&gt;</c>:
    /// C# looks for <c>T</c> in the base classes, and this in the embedded ones.
    /// </summary>
    private static void InferencePostfix(object __instance, object source, object target, ref bool __result)
    {
        if (__result)
        {
            return;
        }

        try
        {
            if (_inferrerCompilation.GetValue(__instance) is CSharpCompilation compilation && CompilerExtension.IsEnabled(compilation)
                && _publicSymbol.GetValue(source) is ITypeSymbol from
                && _publicSymbol.GetValue(target) is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } to
                && TypeRelations.OnlyBase(from, to) is { } found)
            {
                _exactInference.Invoke(__instance, [_underlying.GetValue(found), target, Activator.CreateInstance(_useSiteInfo)]);
                __result = true;
            }
        }
        catch
        {
            // never break the compiler: T stays unknown
        }
    }

    [ThreadStatic]
    private static bool _checksConstraint;

    /// <summary>
    /// <c>Repair(amphibian)</c>, where <c>void Repair&lt;T&gt;(T boat) where T : Boat</c>. .NET checks the constraint too, so this is
    /// only for generic code that gets a version for embedded bases from the weaver: in this project or a library that is
    /// woven. False skips the check.
    /// </summary>
    private static bool ConstraintPrefix(object containingSymbol, object args, object typeArgument, object constraintType)
    {
        // 'class Leaf : Car, Node<Leaf>', where 'Node<T> where T : Node<T>', asks again while its bases are read. The first check decides.
        if (_checksConstraint)
        {
            return false;
        }

        _checksConstraint = true;
        try
        {
            return !(_constraintCompilation.GetValue(args) is CSharpCompilation compilation && CompilerExtension.HasGenerics(compilation)
                && _publicSymbol.GetValue(_annotatedType.GetValue(constraintType)) is INamedTypeSymbol { TypeKind: TypeKind.Class } constraint
                && _publicSymbol.GetValue(_annotatedType.GetValue(typeArgument)) is ITypeSymbol argument
                && TypeRelations.ClassOf(argument) is { } type
                && TypeRelations.Embeds(type, constraint)
                && !type.SelfAndBaseTypes.Any(t => t.IsSameAs(constraint))
                && (_declaringCompilation.GetValue(containingSymbol) is CSharpCompilation declaring
                    ? CompilerExtension.HasGenerics(declaring)
                    : _publicSymbol.GetValue(containingSymbol) is ISymbol { ContainingAssembly: { } library } && CompilerExtension.HasGenerics(library)));
        }
        catch
        {
            return true; // never break the compiler: the error stays
        }
        finally
        {
            _checksConstraint = false;
        }
    }

    /// <summary>
    /// <c>IEnumerable&lt;Boat&gt; boats = fleet</c>, where <c>fleet</c> is a <c>List&lt;AmphibiousCar&gt;</c>. For the compiler this is
    /// one more variant conversion, for which it generates no code. The weaver adds the cast that makes a view of the list.
    /// </summary>
    private static void ViewPostfix(object __instance, object? source, object destination, ref Conversion __result)
    {
        if (__result.Exists || source is null)
        {
            return;
        }

        try
        {
            if (HasView(__instance, source, destination))
            {
                __result = _implicitReference;
            }
        }
        catch
        {
            // never break the compiler: the error stays
        }
    }

    private static bool HasView(object conversions, object source, object destination) =>
        _publicSymbol.GetValue(destination) is INamedTypeSymbol { IsGenericType: true, TypeKind: TypeKind.Interface or TypeKind.Delegate } to
        && _publicSymbol.GetValue(source) is ITypeSymbol from
        && _conversionsCompilation.GetValue(conversions) is CSharpCompilation compilation && CompilerExtension.HasGenerics(compilation)
        && TypeRelations.HasView(from, to);

    private static FieldInfo _overloadResult = null!;
    private static PropertyInfo _overloadSucceeded = null!;
    private static PropertyInfo _validResult = null!;
    private static PropertyInfo _overloadMember = null!;
    private static int _returnTypeIndex;

    /// <summary>
    /// <c>amphibians.ForEach(Moor)</c>, where <c>void Moor(Boat boat)</c>: C# only takes a method whose parameters are the same
    /// object. The weaver puts a method in between that converts them.
    /// </summary>
    private static bool MethodNamePrefix(object __instance, bool isExtensionMethod, object method, object delegateType, ref bool __result)
    {
        try
        {
            if (_publicSymbol.GetValue(delegateType) is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke }
                || _publicSymbol.GetValue(method) is not IMethodSymbol named
                || _binderCompilation.GetValue(__instance) is not CSharpCompilation compilation || !CompilerExtension.HasGenerics(compilation))
            {
                return true;
            }

            // The receiver of an extension method was checked before.
            ImmutableArray<IParameterSymbol> parameters = isExtensionMethod ? named.Parameters.RemoveAt(0) : named.Parameters;
            if (parameters.Length != invoke.Parameters.Length || named.RefKind != invoke.RefKind || named.ReturnsVoid != invoke.ReturnsVoid)
            {
                return true;
            }

            List<bool?> converts = [named.ReturnsVoid ? false : Converts(compilation, named.ReturnType, invoke.ReturnType, named.RefKind)];
            converts.AddRange(parameters.Zip(invoke.Parameters, (parameter, given) =>
                parameter.RefKind == given.RefKind ? Converts(compilation, given.Type, parameter.Type, parameter.RefKind) : null));
            if (!converts.Contains(null) && converts.Contains(true))
            {
                __result = true;
            }

            return !__result;
        }
        catch
        {
            return true; // never break the compiler: the error stays
        }
    }

    /// <summary>
    /// <c>Func&lt;Boat&gt; make = Make</c>, where <c>AmphibiousCar Make()</c>: C# leaves out the methods with another return type
    /// before it looks for the best one. If that leaves none, this looks again among all of them. The methods that do the
    /// work are too small for a patch: the SDK's compiler has them inlined.
    /// </summary>
    private static void MethodGroupPostfix(object __instance, MethodBase __originalMethod, object?[] __args, object? returnType, ref object __result)
    {
        try
        {
            if (returnType is null || Found(__result) is not null || _publicSymbol.GetValue(returnType) is not ITypeSymbol wanted
                || _binderCompilation.GetValue(__instance) is not CSharpCompilation compilation || !CompilerExtension.HasGenerics(compilation))
            {
                return;
            }

            object?[] arguments = [.. __args];
            arguments[_returnTypeIndex] = null;
            if (__originalMethod.Invoke(__instance, arguments) is { } resolution && Found(resolution) is { } method
                && Converts(compilation, method.ReturnType, wanted, method.RefKind) == true)
            {
                __result = resolution;
            }
        }
        catch
        {
            // never break the compiler: the error stays
        }

        static IMethodSymbol? Found(object resolution) =>
            _overloadResult.GetValue(resolution) is { } result && _overloadSucceeded.GetValue(result) is true
                ? _publicSymbol.GetValue(_overloadMember.GetValue(_validResult.GetValue(result))) as IMethodSymbol
                : null;
    }

    /// <summary>Whether one type can be the other: false if it is in C# itself, true if only by its embedded bases, null if it can't.</summary>
    private static bool? Converts(CSharpCompilation compilation, ITypeSymbol source, ITypeSymbol destination, RefKind refKind)
    {
        if (refKind == RefKind.None && destination is INamedTypeSymbol target
            && (TypeRelations.ClassOf(source) is { } type && TypeRelations.Embeds(type, target) && !type.SelfAndBaseTypes.Any(t => t.IsSameAs(target)) || TypeRelations.HasView(source, target)))
        {
            return true;
        }

        Conversion conversion = compilation.ClassifyConversion(source, destination);
        return conversion.IsIdentity || refKind == RefKind.None && conversion is { IsImplicit: true, IsReference: true } ? false : null;
    }

    // ------------------------------------------------------------------ the base list

    private static FieldInfo _bindingBag = null!;
    private static MethodInfo _toReadOnly = null!;
    private static MethodInfo _clear = null!;
    private static MethodInfo _add = null!;
    private static PropertyInfo _arguments = null!;
    private static FieldInfo _diagnosticInfo = null!;
    private static Type _lazyInfo = null!;

    /// <summary>What C# reports for a second class, or a struct, in a base list.</summary>
    private static readonly HashSet<string> BaseListErrors =
    [
        "CS1721", // cannot have multiple base classes
        "CS0527", // type in interface list is not an interface
        "CS1722", // base class must come before any interfaces
        "CS0509", // cannot derive from sealed type (a struct; a sealed class stays an error)
    ];

    private static void BasesPrefix(object? diagnostics, out int __state) =>
        __state = Bag(diagnostics) is { } bag ? Diagnostics(bag).Length : -1;

    /// <summary>
    /// Removes the errors for classes and structs in the base list that multiple inheritance embeds:
    /// <c>class AmphibiousCar : Car, Boat, Engine</c>. C# keeps the first class as the real base and drops the
    /// others; the generator embeds them. Sealed classes, static classes, ref structs and so on keep their error.
    /// </summary>
    private static void BasesPostfix(object __instance, object? diagnostics, int __state)
    {
        try
        {
            if (__state < 0 || Bag(diagnostics) is not { } bag
                || _publicSymbol.GetValue(__instance) is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } target
                || _declaringCompilation.GetValue(__instance) is not CSharpCompilation compilation
                || compilation.GetTypeByMetadataName("MultipleInheritance.InheritsAttribute`1") is null
                || !CompilerExtension.IsEnabled(compilation))
            {
                return;
            }

            ImmutableArray<Diagnostic> all = Diagnostics(bag);
            if (!all.Skip(__state).Any(d => IsEmbeddedBaseError(d, target)))
            {
                return;
            }

            _clear.Invoke(bag, null);
            for (int i = 0; i < all.Length; i++)
            {
                if (i < __state || !IsEmbeddedBaseError(all[i], target))
                {
                    _add.Invoke(bag, [all[i]]);
                }
            }
        }
        catch
        {
            // never break the compiler: the errors stay
        }
    }

    private static bool IsEmbeddedBaseError(Diagnostic diagnostic, INamedTypeSymbol target) =>
        !IsLazy(diagnostic) && BaseListErrors.Contains(diagnostic.Id) && Offending(diagnostic)?.IsEmbeddableIn(target) == true && !NamesTheBaseClassAgain(diagnostic);

    /// <summary><c>class AmphibiousCar : Car, Car</c>: the second one adds nothing, so C#'s error stays (CS1721: class, base class, second class).</summary>
    private static bool NamesTheBaseClassAgain(Diagnostic diagnostic) =>
        diagnostic.Id == "CS1721"
        && _arguments.GetValue(diagnostic) is IReadOnlyList<object?> { Count: 3 } args
        && AsSymbol(args[1]) is { } baseClass
        && baseClass.IsSameAs(AsSymbol(args[2]));

    private static ISymbol? AsSymbol(object? argument) =>
        argument as ISymbol ?? (argument is not null && _publicSymbol.DeclaringType!.IsInstanceOfType(argument) ? _publicSymbol.GetValue(argument) as ISymbol : null);

    /// <summary>
    /// A diagnostic resolved later (an obsolete check): resolving it now would look at attributes, which may need
    /// the base list being bound. The base-list errors are never lazy.
    /// </summary>
    private static bool IsLazy(Diagnostic diagnostic) =>
        _diagnosticInfo.DeclaringType!.IsInstanceOfType(diagnostic) && _lazyInfo.IsInstanceOfType(_diagnosticInfo.GetValue(diagnostic));

    private static object? Bag(object? diagnostics) => diagnostics is null ? null : _bindingBag.GetValue(diagnostics);

    private static ImmutableArray<Diagnostic> Diagnostics(object bag) => (ImmutableArray<Diagnostic>)_toReadOnly.Invoke(bag, [false])!;

    /// <summary>The base type an error is about: its last type argument.</summary>
    private static INamedTypeSymbol? Offending(Diagnostic diagnostic)
    {
        if (_arguments.GetValue(diagnostic) is not IReadOnlyList<object?> args)
        {
            return null;
        }

        for (int i = args.Count - 1; i >= 0; i--)
        {
            if (AsSymbol(args[i]) is INamedTypeSymbol type)
            {
                return type;
            }
        }

        return null;
    }

    // ------------------------------------------------------------------ overrides of embedded bases

    private static MethodInfo _updateBase = null!;
    private static PropertyInfo _boundType = null!;
    private static PropertyInfo _containingType = null!;
    private static PropertyInfo _underlying = null!;
    private static ConstructorInfo _symbolInfo = null!;

    /// <summary>The prefixes of the types the generator emits for a base whose members the type overrides.</summary>
    private const string OverridesTypePrefix = "__OverridesOf";
    private const string BaseCallsPrefix = "__BaseOf";

    private static void OverridesPrefix(object? diagnostics, out int __state) => BasesPrefix(diagnostics, out __state);

    /// <summary>
    /// Removes CS0115 (no suitable method found to override) from a member that overrides a member of an embedded
    /// base: <c>public override void Write(char value)</c> in a type that embeds a StringWriter. The generator
    /// decides that it can (virtual, not sealed, same signature…) and then overrides it in the subclass the base is
    /// created as, so that subclass having the override is the test. A member it rejects keeps the error, next to
    /// the generator's explanation (MI0012).
    /// Also removes CS0109 (<c>new</c> isn't needed) from a member that hides one of an embedded base.
    /// </summary>
    private static void OverridesPostfix(object __instance, object? diagnostics, int __state)
    {
        try
        {
            if (__state < 0 || Bag(diagnostics) is not { } bag
                || _publicSymbol.GetValue(__instance) is not INamedTypeSymbol { TypeKind: TypeKind.Class } target
                || _declaringCompilation.GetValue(__instance) is not CSharpCompilation compilation
                || !CompilerExtension.IsEnabled(compilation))
            {
                return;
            }

            ImmutableArray<Diagnostic> all = Diagnostics(bag);
            if (!all.Skip(__state).Any(d => IsEmbeddedOverrideError(d, target)))
            {
                return;
            }

            _clear.Invoke(bag, null);
            for (int i = 0; i < all.Length; i++)
            {
                if (i < __state || !IsEmbeddedOverrideError(all[i], target))
                {
                    _add.Invoke(bag, [all[i]]);
                }
            }
        }
        catch
        {
            // never break the compiler: the errors stay
        }
    }

    private static bool IsEmbeddedOverrideError(Diagnostic diagnostic, INamedTypeSymbol target)
    {
        if (diagnostic.Id is not ("CS0115" or "CS0109") || IsLazy(diagnostic) || _arguments.GetValue(diagnostic) is not IReadOnlyList<object?> { Count: > 0 } args)
        {
            return false;
        }

        ISymbol? member = AsSymbol(args[0]);
        if (member is null || !member.ContainingType.IsSameAs(target))
        {
            return false;
        }

        return diagnostic.Id == "CS0109" ? HidesEmbeddedMember(member, target) : target.GetTypeMembers()
            .Where(t => t.TypeKind == TypeKind.Class && t.Name.StartsWith(OverridesTypePrefix, StringComparison.Ordinal))
            .SelectMany(t => t.GetMembers(member.Name))
            .Any(m => m.IsOverride && SameSignature(m, member));
    }

    private static bool HidesEmbeddedMember(ISymbol member, INamedTypeSymbol target)
    {
        foreach (INamedTypeSymbol embedded in DeclaredBases.Of(target))
        {
            foreach (INamedTypeSymbol type in embedded.SelfAndBaseTypes.ExceptRootTypes)
            {
                if (type.GetMembers(member.Name).Any(m => m.DeclaredAccessibility != Accessibility.Private && (m.Kind != member.Kind || m is IFieldSymbol || SameSignature(m, member))))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The methods whose constraints this thread is looking up.</summary>
    [ThreadStatic]
    private static HashSet<object>? _constraintsOf;

    /// <summary>
    /// The method that an override of a generic method of an embedded base takes its constraints from: <c>where T : class</c>
    /// cannot always be repeated on an override, and <c>base.Get&lt;T&gt;()</c> needs it.
    /// </summary>
    /// <remarks>
    /// The signatures are compared as documentation ids. Looking at the parameter types would ask whether a type parameter
    /// is a value type, so for its constraints, and get here again; the compiler would keep that inner answer. The guard
    /// is there because endless recursion would end the process, the IDE's too.
    /// </remarks>
    private static void ConstraintsPostfix(object overridingMethod, ref object? __result)
    {
        if (__result is not null || !(_constraintsOf ??= []).Add(overridingMethod))
        {
            return;
        }

        try
        {
            if (_publicSymbol.GetValue(overridingMethod) is not IMethodSymbol { ContainingType: { TypeKind: TypeKind.Class } type } method
                || _declaringCompilation.GetValue(overridingMethod) is not CSharpCompilation compilation
                || !CompilerExtension.IsEnabled(compilation)
                || SignatureId(method) is not { } signature)
            {
                return;
            }

            IMethodSymbol? inherited = type.GetTypeMembers()
                .Where(t => t.TypeKind == TypeKind.Class && t.Name.StartsWith(OverridesTypePrefix, StringComparison.Ordinal))
                .SelectMany(t => t.GetMembers(method.Name))
                .OfType<IMethodSymbol>()
                .FirstOrDefault(m => m.IsOverride && SignatureId(m) == signature)?.OverriddenMethod;
            while (inherited is { IsOverride: true, OverriddenMethod: { } next })
            {
                inherited = next;
            }

            // One that overrides it again, in a derived class: C# stops at the first override, which overrides nothing for it.
            if (inherited is null)
            {
                for (IMethodSymbol? next = method.OverriddenMethod; next is not null; next = next.OverriddenMethod)
                {
                    inherited = next;
                }
            }

            __result = inherited is null ? null : _underlying.GetValue(inherited);
        }
        catch
        {
            // never break the compiler: the override has no constraints
        }
        finally
        {
            _constraintsOf.Remove(overridingMethod);
        }

        // 'Get``1(``0)'
        static string? SignatureId(IMethodSymbol m) =>
            m.GetDocumentationCommentId() is { } id && m.ContainingType.GetDocumentationCommentId() is { } container && id.Length > container.Length
                ? id.Substring(container.Length)
                : null;
    }

    private static bool SameSignature(ISymbol a, ISymbol b) => (a, b) switch
    {
        (IMethodSymbol x, IMethodSymbol y) => x.Arity == y.Arity
            && x.Parameters.Length == y.Parameters.Length
            && x.Parameters.Zip(y.Parameters, (p, q) => p.RefKind == q.RefKind && SameType(p.Type, q.Type)).All(same => same),
        (IPropertySymbol x, IPropertySymbol y) => x.IsIndexer == y.IsIndexer
            && x.Parameters.Length == y.Parameters.Length
            && x.Parameters.Zip(y.Parameters, (p, q) => p.RefKind == q.RefKind && SameType(p.Type, q.Type)).All(same => same),
        (IEventSymbol, IEventSymbol) => true,
        _ => false,
    };

    /// <summary>The same type, a method type parameter matching by position.</summary>
    private static bool SameType(ITypeSymbol a, ITypeSymbol b) => (a, b) switch
    {
        (ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } x, ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } y) => x.Ordinal == y.Ordinal,
        (IArrayTypeSymbol x, IArrayTypeSymbol y) => x.Rank == y.Rank && SameType(x.ElementType, y.ElementType),
        (INamedTypeSymbol { IsGenericType: true } x, INamedTypeSymbol { IsGenericType: true } y) =>
            x.OriginalDefinition.IsSameAs(y.OriginalDefinition)
            && x.TypeArguments.Zip(y.TypeArguments, SameType).All(same => same),
        _ => a.IsSameAs(b),
    };

    /// <summary>
    /// <c>base.Write(value)</c> in a type that overrides or hides <c>Write</c> of an embedded base: when no real base class has
    /// a member of that name, <c>base</c> becomes the generated interface whose default method calls the embedded
    /// base's own <c>Write</c>. The call is then a non-virtual call to that method on <c>this</c>, which implements the
    /// interface: valid IL, with or without the other build steps. The same for <c>base[i]</c> and an indexer, and
    /// <c>base.Changed += handler</c> and an event. A member the type has none of its own for is forwarded, so there
    /// <c>base</c> becomes the type itself: <c>base.Draft</c> means the generated <c>Draft</c>.
    /// </summary>
    private static void BasePostfix(object __instance, SyntaxNode? node, ref object? __result)
    {
        try
        {
            string? name = node?.Parent switch
            {
                MemberAccessExpressionSyntax access when access.Expression == node => access.Name.Identifier.ValueText,
                ElementAccessExpressionSyntax element when element.Expression == node => WellKnownMemberNames.Indexer,
                _ => null,
            };
            if (__result is null
                || name is null
                || _publicSymbol.GetValue(_containingType.GetValue(__instance)!) is not INamedTypeSymbol { TypeKind: TypeKind.Class } type
                || _binderCompilation.GetValue(__instance) is not CSharpCompilation compilation
                || !CompilerExtension.IsEnabled(compilation))
            {
                return;
            }

            var real = new List<ISymbol>();
            foreach (INamedTypeSymbol ancestor in type.BaseTypes)
            {
                if (!ancestor.GetMembers(name).IsEmpty)
                {
                    real.AddRange(ancestor.GetMembers(name));
                }
            }

            // A real base class has the name: standard C#, except for a call that only an overload of the embedded base fits.
            if (real.Count > 0 && !(node!.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } && CallsEmbeddedOverload(call, type, real)))
            {
                return;
            }

            INamedTypeSymbol? baseCalls = type.GetTypeMembers()
                .FirstOrDefault(t => t.TypeKind == TypeKind.Interface && t.Name.StartsWith(BaseCallsPrefix, StringComparison.Ordinal) && !t.GetMembers(name).IsEmpty);
            if ((baseCalls ?? (type.GetMembers(name).Any(IsForwarder) ? type : null)) is { } reached && _underlying.GetValue(reached) is { } internalType)
            {
                __result = _updateBase.Invoke(__result, [internalType]);
            }
        }
        catch
        {
            // never break the compiler: 'base' stays the real base class
        }
    }

    /// <summary>Whether the generator wrote the member: it stands for one of an embedded base.</summary>
    private static bool IsForwarder(ISymbol member) =>
        member.DeclaringSyntaxReferences.Any(r => r.SyntaxTree.FilePath.EndsWith(".Inherits.g.cs", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether <c>base.GetType(name, true)</c> means the embedded base's overload although a real base class has methods
    /// of that name (<c>object.GetType()</c>). The arguments aren't bound yet, so their number decides: no method of the
    /// real base classes takes it. If one does, the call goes to the embedded base when it passes on exactly the
    /// parameters of the override it is in, <c>override void Write(char c) => base.Write(c)</c>: no real base class has
    /// that signature, or the member would override it. Rider's plugin has the same rule.
    /// </summary>
    private static bool CallsEmbeddedOverload(InvocationExpressionSyntax call, INamedTypeSymbol type, List<ISymbol> real)
    {
        SeparatedSyntaxList<ArgumentSyntax> arguments = call.ArgumentList.Arguments;
        if (real.Any(m => m is not IMethodSymbol))
        {
            return false;
        }

        if (!real.Cast<IMethodSymbol>().Any(m => m.Parameters.Count(p => !p.IsOptional && !p.IsParams) <= arguments.Count
            && (arguments.Count <= m.Parameters.Length || m.Parameters.Any(p => p.IsParams))))
        {
            return true;
        }

        return call.FirstAncestorOrSelf<MemberDeclarationSyntax>() is MethodDeclarationSyntax method
            && method.Modifiers.Any(SyntaxKind.OverrideKeyword)
            && method.Identifier.ValueText == ((MemberAccessExpressionSyntax)call.Expression).Name.Identifier.ValueText
            && method.ParameterList.Parameters.Select(p => p.Identifier.ValueText)
                .SequenceEqual(arguments.Select(a => a.NameColon is null && a.Expression is IdentifierNameSyntax argument ? argument.Identifier.ValueText : null))
            && type.GetMembers(method.Identifier.ValueText).OfType<IMethodSymbol>()
                .Any(m => m is { IsOverride: true, OverriddenMethod: null } && m.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == method.SyntaxTree && r.Span == method.Span));
    }

    /// <summary>
    /// <c>base.Write</c> of an embedded base binds to the generated interface's <c>Write</c>; what the IDE shows for
    /// it (hover, go to definition, find references) is the embedded base's own <c>Write</c> instead, the member the
    /// call reaches, like <c>base.Write</c> of a real base class. Only the public symbol API changes: the code
    /// compiles as before.
    /// </summary>
    private static void SymbolInfoPostfix(ref SymbolInfo __result)
    {
        try
        {
            ISymbol? symbol = __result.Symbol;
            ImmutableArray<ISymbol> candidates = __result.CandidateSymbols;
            if (symbol is null && candidates.IsDefaultOrEmpty)
            {
                return;
            }

            ISymbol? mapped = symbol is null ? null : EmbeddedMember(symbol);
            ImmutableArray<ISymbol> mappedCandidates = candidates.IsDefaultOrEmpty ? candidates : candidates.Select(c => EmbeddedMember(c) ?? c).ToImmutableArray();
            if (mapped is not null || (!candidates.IsDefaultOrEmpty && !mappedCandidates.SequenceEqual(candidates)))
            {
                __result = (SymbolInfo)_symbolInfo.Invoke([mapped ?? symbol, mappedCandidates, __result.CandidateReason]);
            }
        }
        catch
        {
            // never break the compiler: the generated interface's member stays
        }
    }

    /// <summary>
    /// The member of the embedded base that a member of the generated <c>__BaseOf…</c> interface calls: the member that
    /// the matching override in the generated <c>__OverridesOf…</c> subclass overrides. Null for any other symbol.
    /// </summary>
    internal static ISymbol? EmbeddedMember(ISymbol symbol)
    {
        ISymbol definition = symbol.OriginalDefinition;
        if (definition.ContainingType is not { TypeKind: TypeKind.Interface, ContainingType: { } owner } proxy
            || !proxy.Name.StartsWith(BaseCallsPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        string overridesName = OverridesTypePrefix + proxy.Name.Substring(BaseCallsPrefix.Length);
        ISymbol? inherited = owner.GetTypeMembers(overridesName)
            .SelectMany(t => t.GetMembers(definition.Name))
            .Where(m => m.IsOverride && SameSignature(m, definition))
            .Select(m => m switch
            {
                IMethodSymbol method => method.OverriddenMethod,
                IPropertySymbol property => property.OverriddenProperty,
                IEventSymbol @event => (ISymbol?)@event.OverriddenEvent,
                _ => null,
            })
            .FirstOrDefault(m => m is not null)
            ?? HiddenMember(owner, proxy.Name.Substring(BaseCallsPrefix.Length), definition);
        return inherited is IMethodSymbol { IsGenericMethod: true } generic && symbol is IMethodSymbol { IsGenericMethod: true } used && !used.IsSameAs(used.OriginalDefinition)
            ? generic.Construct(used.TypeArguments.ToArray())
            : inherited;
    }

    /// <summary>The member of the embedded base called <paramref name="baseName"/> (and a number, if several are) that <paramref name="owner"/> only hides.</summary>
    private static ISymbol? HiddenMember(INamedTypeSymbol owner, string baseName, ISymbol member)
    {
        // The longest name first: 'CarPart' also starts with 'Car'.
        foreach (INamedTypeSymbol embedded in DeclaredBases.Of(owner)
            .Where(b => baseName.StartsWith(b.Name, StringComparison.Ordinal)).OrderByDescending(b => b.Name.Length))
        {
            foreach (INamedTypeSymbol type in embedded.SelfAndBaseTypes)
            {
                if (type.GetMembers(member.Name).FirstOrDefault(m => !m.IsStatic && (m is IFieldSymbol || SameSignature(m, member))) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    /// <summary>The compilation that the compiler's <c>Conversions</c> belong to. The types don't tell if they're from a library.</summary>
    private static CSharpCompilation? CompiledBy(object? conversions) =>
        _conversionsCompilation.DeclaringType!.IsInstanceOfType(conversions) ? _conversionsCompilation.GetValue(conversions) as CSharpCompilation : null;

    private static object? Unwrap(object? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type;

    private static bool Related(object source, object target, CSharpCompilation? compilation, bool sameObject = false)
    {
        try
        {
            // The value tested must be a class: a struct is a copy, with nothing to go back to, only its own bases (unless
            // 'and' only narrowed the original object to it). The type it is tested for may also be a struct base
            // (`boat is Engine e`, `amphibian as Engine?`). Either side may be an interface that the type that
            // inherits implements (`amphibian is Engine e and IAmphibious a`, `amphibious is Engine e`).
            if (Unwrap(_publicSymbol.GetValue(source)) is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } sourceType
                || Unwrap(_publicSymbol.GetValue(target)) is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } targetType
                || sourceType.TypeKind == TypeKind.Interface && targetType.TypeKind == TypeKind.Interface)
            {
                return false;
            }

            compilation ??= _current
                ?? _declaringCompilation.GetValue(source) as CSharpCompilation
                ?? _declaringCompilation.GetValue(target) as CSharpCompilation
                ?? _last;
            if (compilation is not null && !CompilerExtension.IsEnabled(compilation))
            {
                return false;
            }

            return sourceType.TypeKind == TypeKind.Struct && !sameObject
                ? TypeRelations.Inherits(sourceType, targetType)
                : TypeRelations.Related(sourceType, targetType, compilation, sameObject);
        }
        catch
        {
            return false; // never break the compiler: fall back to the standard rules
        }
    }
}
