using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>What an instruction does to the evaluation stack, and where it goes on.</summary>
internal static class IlStack
{
    /// <summary>How many values the instruction takes from a stack of <paramref name="depth"/> values.</summary>
    public static int Popped(Instruction instruction, int depth)
    {
        switch (instruction.OpCode.StackBehaviourPop)
        {
            case StackBehaviour.Pop0:
                return 0;
            case StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref:
                return 1;
            case StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8 or StackBehaviour.Popi_popr4
                or StackBehaviour.Popi_popr8 or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi:
                return 2;
            case StackBehaviour.PopAll:
                return depth;
            case StackBehaviour.Varpop when instruction.OpCode == OpCodes.Ret:
                return depth;
            case StackBehaviour.Varpop:
                var method = (IMethodSignature)instruction.Operand;
                return method.Parameters.Count
                    + (instruction.OpCode != OpCodes.Newobj && method.HasThis && !method.ExplicitThis ? 1 : 0)
                    + (instruction.OpCode == OpCodes.Calli ? 1 : 0);
            default:
                return 3;
        }
    }

    public static int Pushed(Instruction instruction) => instruction.OpCode.StackBehaviourPush switch
    {
        StackBehaviour.Push0 => 0,
        StackBehaviour.Push1_push1 => 2,
        StackBehaviour.Varpush => instruction.Operand is IMethodSignature { ReturnType: { } returned } && !IsVoid(returned) ? 1 : 0,
        _ => 1,
    };

    /// <summary>The instructions that can run right after this one.</summary>
    public static IEnumerable<Instruction> Successors(Instruction instruction)
    {
        IEnumerable<Instruction?> targets = instruction.Operand switch
        {
            Instruction target => [target],
            Instruction[] several => several,
            _ => [],
        };
        if (instruction.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
        {
            targets = targets.Append(instruction.Next);
        }

        return targets.OfType<Instruction>();
    }

    private static bool IsVoid(TypeReference type) => type is IModifierType modified ? IsVoid(modified.ElementType) : type.MetadataType == MetadataType.Void;
}
