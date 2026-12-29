using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>What a debugger needs in the copies: it steps through them as through the originals.</summary>
internal sealed partial class GenericCopies
{
    /// <summary>The lines, the names of the variables, and what a debugger needs to step over an <c>await</c>.</summary>
    private void CopyDebugInformation(MethodDefinition original, MethodDefinition copy)
    {
        MethodDebugInformation from = original.DebugInformation, to = copy.DebugInformation;

        // The original may be a copy itself, with casts that have no offset yet. The instructions before them do.
        var byOffset = new Dictionary<int, Instruction>();
        foreach ((Instruction before, Instruction after) in original.Body.Instructions.Zip(copy.Body.Instructions))
        {
            byOffset.TryAdd(before.Offset, after);
        }

        CopyLines(from, to, byOffset);
        to.Scope = from.Scope is null ? null : CopyScope(from.Scope, copy, byOffset);
        if (from.StateMachineKickOffMethod is { } start && copy.DeclaringType.DeclaringType is { } outer)
        {
            MethodDefinition? member = outer == start.DeclaringType ? start : _members.GetValueOrDefault((outer, start));
            to.StateMachineKickOffMethod = member is null ? null : _methods.GetValueOrDefault(member) ?? (member == start ? null : member);
        }

        foreach (CustomDebugInformation information in original.CustomDebugInformations)
        {
            switch (information)
            {
                case StateMachineScopeDebugInformation scopes:
                    copy.CustomDebugInformations.Add(CopyStateMachineScopes(scopes, byOffset));
                    break;
                case AsyncMethodBodyDebugInformation async:
                    copy.CustomDebugInformations.Add(CopyAwaits(async, copy, byOffset));
                    break;
            }
        }
    }

    private static void CopyLines(MethodDebugInformation from, MethodDebugInformation to, Dictionary<int, Instruction> byOffset)
    {
        foreach (SequencePoint line in from.SequencePoints)
        {
            if (byOffset.TryGetValue(line.Offset, out Instruction? instruction))
            {
                to.SequencePoints.Add(new SequencePoint(instruction, line.Document)
                {
                    StartLine = line.StartLine,
                    StartColumn = line.StartColumn,
                    EndLine = line.EndLine,
                    EndColumn = line.EndColumn,
                });
            }
        }
    }

    /// <summary>The names of the variables and constants, each in the part of the code where it exists.</summary>
    private static ScopeDebugInformation CopyScope(ScopeDebugInformation scope, MethodDefinition copy, Dictionary<int, Instruction> byOffset)
    {
        var newScope = new ScopeDebugInformation(byOffset[scope.Start.Offset], scope.End.IsEndOfMethod ? null : byOffset.GetValueOrDefault(scope.End.Offset)) { Import = scope.Import };
        foreach (VariableDebugInformation variable in scope.Variables)
        {
            newScope.Variables.Add(new VariableDebugInformation(copy.Body.Variables[variable.Index], variable.Name) { Attributes = variable.Attributes });
        }

        foreach (ConstantDebugInformation constant in scope.Constants)
        {
            newScope.Constants.Add(constant);
        }

        foreach (ScopeDebugInformation nested in scope.Scopes)
        {
            newScope.Scopes.Add(CopyScope(nested, copy, byOffset));
        }

        return newScope;
    }

    /// <summary>Where the variables exist that an iterator or async method keeps in fields.</summary>
    private static StateMachineScopeDebugInformation CopyStateMachineScopes(StateMachineScopeDebugInformation scopes, Dictionary<int, Instruction> byOffset)
    {
        var newScopes = new StateMachineScopeDebugInformation();
        foreach (StateMachineScope scope in scopes.Scopes)
        {
            if (byOffset.TryGetValue(scope.Start.Offset, out Instruction? first))
            {
                newScopes.Scopes.Add(new StateMachineScope(first, scope.End.IsEndOfMethod ? null : byOffset.GetValueOrDefault(scope.End.Offset)));
            }
        }

        return newScopes;
    }

    /// <summary>Where an async method waits, and where it goes on.</summary>
    private static AsyncMethodBodyDebugInformation CopyAwaits(AsyncMethodBodyDebugInformation async, MethodDefinition copy, Dictionary<int, Instruction> byOffset)
    {
        var newAsync = async.CatchHandler.Offset >= 0 && byOffset.TryGetValue(async.CatchHandler.Offset, out Instruction? handler)
            ? new AsyncMethodBodyDebugInformation(handler)
            : new AsyncMethodBodyDebugInformation();
        foreach ((InstructionOffset yield, InstructionOffset resume) in async.Yields.Zip(async.Resumes))
        {
            newAsync.Yields.Add(new InstructionOffset(byOffset[yield.Offset]));
            newAsync.Resumes.Add(new InstructionOffset(byOffset[resume.Offset]));
            newAsync.ResumeMethods.Add(copy);
        }

        return newAsync;
    }
}
