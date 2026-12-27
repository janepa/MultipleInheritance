using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.SourceGenerator;

/// <content>The operators of the embedded bases.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        /// <summary>An operator that a type has for its callers. <see cref="Declaring"/> is the type its operands of "its own" type have.</summary>
        private sealed record OperatorInfo(string Name, INamedTypeSymbol Declaring, ITypeSymbol[] Parameters, ITypeSymbol Return, IMethodSymbol Symbol);

        // Without == and != (the target has its own identity, or a record's equality), and without the static ++ and --,
        // which would have to return the target.
        private static readonly Dictionary<string, string> OperatorTokens = new(StringComparer.Ordinal)
        {
            ["op_Addition"] = "+", ["op_Subtraction"] = "-", ["op_Multiply"] = "*", ["op_Division"] = "/", ["op_Modulus"] = "%",
            ["op_BitwiseAnd"] = "&", ["op_BitwiseOr"] = "|", ["op_ExclusiveOr"] = "^",
            ["op_LeftShift"] = "<<", ["op_RightShift"] = ">>", ["op_UnsignedRightShift"] = ">>>",
            ["op_LessThan"] = "<", ["op_GreaterThan"] = ">", ["op_LessThanOrEqual"] = "<=", ["op_GreaterThanOrEqual"] = ">=",
            ["op_UnaryPlus"] = "+", ["op_UnaryNegation"] = "-", ["op_LogicalNot"] = "!", ["op_OnesComplement"] = "~", ["op_True"] = "true", ["op_False"] = "false",
            ["op_CheckedAddition"] = "+", ["op_CheckedSubtraction"] = "-", ["op_CheckedMultiply"] = "*", ["op_CheckedDivision"] = "/", ["op_CheckedUnaryNegation"] = "-",
            ["op_AdditionAssignment"] = "+=", ["op_SubtractionAssignment"] = "-=", ["op_MultiplicationAssignment"] = "*=", ["op_DivisionAssignment"] = "/=", ["op_ModulusAssignment"] = "%=",
            ["op_BitwiseAndAssignment"] = "&=", ["op_BitwiseOrAssignment"] = "|=", ["op_ExclusiveOrAssignment"] = "^=",
            ["op_LeftShiftAssignment"] = "<<=", ["op_RightShiftAssignment"] = ">>=", ["op_UnsignedRightShiftAssignment"] = ">>>=",
            ["op_IncrementAssignment"] = "++", ["op_DecrementAssignment"] = "--",
            ["op_CheckedAdditionAssignment"] = "+=", ["op_CheckedSubtractionAssignment"] = "-=", ["op_CheckedMultiplicationAssignment"] = "*=", ["op_CheckedDivisionAssignment"] = "/=",
            ["op_CheckedIncrementAssignment"] = "++", ["op_CheckedDecrementAssignment"] = "--",
        };

        /// <summary>The operators that must be declared together, or that replace each other, count as one.</summary>
        private static string OperatorGroup(string name) => name.Replace("Checked", "") switch
        {
            "op_LessThan" or "op_GreaterThan" => "<>",
            "op_LessThanOrEqual" or "op_GreaterThanOrEqual" => "<=>=",
            "op_True" or "op_False" => "truth",
            var other => other,
        };

        /// <summary>
        /// The operators of the bases, for the target: C# only looks for them in the operands' own types and base classes,
        /// so without these 'amphibian * 2' would not find the one of its base. The target's own operators, and those of its
        /// real base class, come first; one that two bases have is left out.
        /// </summary>
        private void EmitOperators(CodeWriter w, List<BaseInfo> bases)
        {
            foreach ((BaseInfo b, OperatorInfo source, OperatorInfo own) in TargetOperators(bases))
            {
                string token = OperatorTokens[source.Name];
                bool isChecked = source.Name.Contains("Checked");
                w.Line($"""/// <inheritdoc cref="{(source.Symbol.GetDocumentationCommentId() ?? "")}"/>""");
                EmitAttributes(w, source.Symbol.GetAttributes(), null);
                if (!source.Symbol.IsStatic)
                {
                    // In place, on the embedded object: 'counter += 5' keeps being the same counter.
                    string operand = source.Parameters.Length == 0 ? token : $"{token} value";
                    string body = b.IsValueType ? $"this.{b.FieldName} {operand};" : $"var target = this.{b.FieldName}; target {operand};";
                    w.Line($"public void operator {(isChecked ? "checked " : "")}{token}"
                        + "(" + (source.Parameters.Length == 0 ? "" : source.Parameters[0].ToDisplayString(TypeFormat) + " value") + ") { " + (isChecked ? $$"""checked { {{body}} }""" : body) + " }");
                    w.Line();
                    continue;
                }

                string[] operands = own.Parameters.Select((type, i) =>
                {
                    string name = i == 0 ? "left" : "right";
                    return type.IsSameAs(_target)
                        ? $"({source.Declaring.ToDisplayString(KeyFormat)})" + (_targetIsStruct ? $"{name}.{b.FieldName}" : $"({name}?.{b.FieldName})")
                        : name;
                }).ToArray();
                if (!_targetIsStruct && b.IsValueType)
                {
                    operands = operands.Select(o => o.Replace("?.", ".")).ToArray();
                }

                string call = token switch
                {
                    "true" => operands[0] + " ? true : false",
                    "false" => operands[0] + " ? false : true",
                    _ => operands.Length == 1 ? $"{token}({operands[0]})" : $"{operands[0]} {token} {operands[1]}",
                };
                w.Line($"public static {source.Return.ToDisplayString(TypeFormat)} operator {(isChecked ? "checked " : "")}{token}("
                    + string.Join(", ", own.Parameters.Select((type, i) => type.ToDisplayString(TypeFormat) + (AcceptsNull(type, i) ? "?" : "") + (i == 0 ? " left" : " right"))) + ") => "
                    + (isChecked ? $"checked({call})" : call) + ";");
                w.Line();

                // Where the base's operator does.
                bool AcceptsNull(ITypeSymbol type, int i) =>
                    !_targetIsStruct && type.IsSameAs(_target) && source.Parameters[i].NullableAnnotation == NullableAnnotation.Annotated;
            }
        }

        /// <summary>The operators of the bases as the target has them, with <c>Boat operator +(Boat, Boat)</c> as (X, X), (X, Boat) and (Boat, X).</summary>
        private List<(BaseInfo Base, OperatorInfo Source, OperatorInfo Own)> TargetOperators(List<BaseInfo> bases)
        {
            var result = new List<(BaseInfo Base, OperatorInfo Source, OperatorInfo Own)>();
            var taken = new HashSet<string>(
                _target.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.UserDefinedOperator).Select(m => OperatorGroup(m.Name)),
                StringComparer.Ordinal);
            if (_target.BaseType is { } realBase)
            {
                taken.UnionWith(OperatorsOf(realBase).Select(o => OperatorGroup(o.Name)));
            }

            var signatures = new Dictionary<string, OperatorInfo>(StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            foreach (BaseInfo b in bases)
            {
                List<OperatorInfo> operators = OperatorsOf(b.Type);

                // 'x && y' needs an operator & that returns the type it's for. Only the base's can: 'x && boat' uses that one,
                // if there's none for the target and a base. For 'x & y', there is one.
                bool shortCircuits = operators.Any(o => o.Name == "op_True");
                foreach (OperatorInfo source in operators)
                {
                    if (taken.Contains(OperatorGroup(source.Name))
                        || (!source.Symbol.IsStatic && ((b.IsValueType && _targetIsReadOnly) || _languageVersion < LanguageVersion.CSharp14))
                        || source.Parameters.Append(source.Return).Any(t => IsLessAccessible(t) || !IsForwardable(t)))
                    {
                        continue;
                    }

                    foreach (ITypeSymbol[] parameters in Variants(source, onlyOwn: shortCircuits && source.Name is "op_BitwiseAnd" or "op_BitwiseOr"))
                    {
                        string key = $"{source.Name}({string.Join(",", parameters.Select(TypeKey))})";
                        if (signatures.TryGetValue(key, out OperatorInfo? other))
                        {
                            // The first base wins where both have it from the same ancestor, like for conversions.
                            if (!other.Symbol.IsSameAs(source.Symbol) && !result.Any(r => r.Base == b && r.Source == other))
                            {
                                ambiguous.Add(OperatorGroup(source.Name));
                            }

                            continue;
                        }

                        signatures.Add(key, source);
                        result.Add((b, source, source with { Declaring = _target, Parameters = parameters }));
                    }
                }
            }

            result.RemoveAll(r => ambiguous.Contains(OperatorGroup(r.Source.Name)));
            return result;

            IEnumerable<ITypeSymbol[]> Variants(OperatorInfo source, bool onlyOwn)
            {
                bool[] own = source.Parameters.Select(p => p.IsSameAs(source.Declaring)).ToArray();
                if (!source.Symbol.IsStatic)
                {
                    yield return source.Parameters;
                }
                else if (own.Length == 2 && own[0] && own[1])
                {
                    yield return new ITypeSymbol[] { _target, _target };
                    if (onlyOwn)
                    {
                        yield break;
                    }

                    yield return new[] { _target, source.Parameters[1] };
                    yield return new[] { source.Parameters[0], _target };
                }
                else if (own.Any(o => o))
                {
                    yield return source.Parameters.Select((p, i) => own[i] ? _target : p).ToArray();
                }
            }
        }

        /// <summary>The operators C# finds for a type, those that its generated part will have included.</summary>
        private List<OperatorInfo> OperatorsOf(INamedTypeSymbol type)
        {
            var result = new List<OperatorInfo>();
            for (INamedTypeSymbol? current = type; current is { SpecialType: SpecialType.None or SpecialType.System_DateTime }; current = current.BaseType)
            {
                result.AddRange(current.GetMembers().OfType<IMethodSymbol>()
                    .Where(m => m.MethodKind == MethodKind.UserDefinedOperator && m.DeclaredAccessibility == Accessibility.Public && OperatorTokens.ContainsKey(m.Name)
                        && m.Parameters.All(p => p.RefKind == RefKind.None))
                    .Select(m => new OperatorInfo(m.Name, current, m.Parameters.Select(p => p.Type).ToArray(), m.ReturnType, m)));

                if (current.ContainingAssembly.IsSameAs(_compilation.Assembly)
                    && !_visiting.Contains(current.OriginalDefinition)
                    && EmbeddedBases(current).Any())
                {
                    var nested = new Builder(current, _compilation, _inherits, _unions, _ct, _visiting);
                    result.AddRange(nested.TargetOperators(EmbeddedBases(current).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).Select((b, i) => new BaseInfo(b, i)).ToList())
                        .Select(o => o.Own));
                    _visiting.Remove(current.OriginalDefinition);
                }
            }

            return result;
        }
    }
}
