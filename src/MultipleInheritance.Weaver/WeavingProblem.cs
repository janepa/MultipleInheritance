using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>An error or warning about the user's code, in the form that MSBuild and the IDEs read.</summary>
public sealed record WeavingProblem(string Code, bool IsError, string Message, string? File, int Line, int Column)
{
    /// <summary>At the line of the instruction, or the nearest one before it.</summary>
    internal static WeavingProblem At(MethodDefinition? method, Instruction? instruction, string code, bool isError, string message)
    {
        IEnumerable<SequencePoint> lines = method?.DebugInformation.SequencePoints.Where(p => !p.IsHidden) ?? [];
        SequencePoint? line = lines.LastOrDefault(p => instruction is null || p.Offset <= instruction.Offset) ?? lines.FirstOrDefault();
        return new WeavingProblem(code, isError, message, line?.Document.Url, line?.StartLine ?? 0, line?.StartColumn ?? 0);
    }

    public override string ToString() =>
        $"{(File is null ? "MultipleInheritance.Weaver" : $"{File}({Line},{Column})")} : {(IsError ? "error" : "warning")} {Code}: {Message}";
}

/// <summary>The assembly can't be woven because of errors in the user's code. It was left as it is.</summary>
public sealed class WeavingException(IReadOnlyList<WeavingProblem> problems) : Exception(string.Join(Environment.NewLine, problems))
{
    public IReadOnlyList<WeavingProblem> Problems { get; } = problems;
}
