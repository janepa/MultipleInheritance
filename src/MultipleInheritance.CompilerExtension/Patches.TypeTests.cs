using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.CompilerExtension;

/// <content>Type tests: <c>is</c>, <c>as</c> and type patterns.</content>
internal static partial class Patches
{
    private static object _false = null!;
    private static object _true = null!;

    // Null in a compiler without unions, which has nothing to change.
    private static PropertyInfo? _isUnionMatching;
    private static PropertyInfo _patternHasErrors = null!;
    private static PropertyInfo _patternInput = null!;

    private static Patch[] TypeTestPatches()
    {
        Type binder = CSharpType("Binder");
        _false = StaticValue(CommonType("ConstantValue"), "False");
        _true = StaticValue(CommonType("ConstantValue"), "True");
        Type pattern = CSharpType("BoundPattern");
        _isUnionMatching = pattern.GetProperty("IsUnionMatching", Instance);
        _patternHasErrors = Property(pattern, "HasErrors");
        _patternInput = Property(pattern, "InputType");
        return
        [
            // Type patterns (CS8121), and what the decision DAG learns from them (CS8518, pruned arms).
            Postfix(Method(binder, "ExpressionOfTypeMatchesPatternType"), nameof(PatternPostfix)),

            // 'x is T' (CS0184) and its lowering to 'false'.
            Postfix(Method(binder, "GetIsOperatorConstantResult"), nameof(ConstantPostfix)),

            // Lowering of 'x as T' to 'null'.
            Postfix(Method(binder, "GetAsOperatorConstantResult"), nameof(ConstantPostfix)),

            // 'x as T' (CS0039).
            Prefix(Method(binder, "ReportAsOperatorConversionDiagnostics"), nameof(AsPrefix)),

            // 'x is T' is a pattern for a union, which an expression tree can't have (CS8122).
            Transpiler(Method(binder, "BindIsOperator"), nameof(IsOperatorTranspiler)),
        ];
    }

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

    /// <summary>
    /// The compiler binds <c>amphibian is Boat</c> as a pattern, because the generator makes the type a union, and goes on with
    /// the operator if the pattern isn't about one. This has <see cref="IsUnionPattern"/> decide that.
    /// </summary>
    private static IEnumerable<CodeInstruction> IsOperatorTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo decide = typeof(Patches).GetMethod(nameof(IsUnionPattern), BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.operand is MethodInfo called && called.Name == _isUnionMatching?.GetMethod?.Name)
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
        if (_isUnionMatching!.GetValue(pattern) is not true)
        {
            return false;
        }

        try
        {
            return !((InExpressionTree(binder) || _patternHasErrors.GetValue(pattern) is true)
                && PublicSymbol(_patternInput.GetValue(pattern)) is INamedTypeSymbol tested
                && TypeRelations.HasBases(tested)
                && _binderCompilation.GetValue(binder) is CSharpCompilation compilation
                && CompilerExtension.IsEnabled(compilation));
        }
        catch (Exception e) when (CompilerExtension.IsSwallowed(e))
        {
            return true; // never break the compiler: fall back to the standard rules
        }
    }

    private static bool AsPrefix(CSharpCompilation compilation, object operandType, object targetType, ref bool __result)
    {
        if (Related(operandType, targetType, compilation)
            && PublicSymbol(operandType) is ITypeSymbol source
            && PublicSymbol(targetType) is ITypeSymbol target
            && compilation.ClassifyConversion(source, target) is not ({ IsReference: true } or { IsBoxing: true } or { IsUnboxing: true } or { IsIdentity: true } or { IsNullable: true }))
        {
            __result = false; // no CS0039
            return false;
        }

        return true;
    }
}
