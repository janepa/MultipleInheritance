using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>What an instruction does to the evaluation stack, and where it goes on.</summary>
internal static class IlStack
{
    /// <summary>What may be on the stack before each instruction that can run. Null if the stack can't be followed.</summary>
    /// <typeparam name="T">What to know about a value. There are several for one that <c>x ? a : b</c> put there.</typeparam>
    /// <param name="handlers">Where the code of <c>catch</c>, <c>when</c> and <c>finally</c> starts, and what is on the stack there.</param>
    /// <param name="result">Describes what an instruction puts on the stack, given what it takes from there.</param>
    /// <param name="end">Where to stop, if what comes after it doesn't matter.</param>
    public static Dictionary<Instruction, List<HashSet<T>>>? Follow<T>(
        MethodBody body, IEnumerable<(Instruction Start, List<HashSet<T>> Stack)> handlers, Func<Instruction, List<HashSet<T>>, T> result, Instruction? end = null)
    {
        var states = new Dictionary<Instruction, List<HashSet<T>>> { [body.Instructions[0]] = [] };
        var pending = new Queue<Instruction>([body.Instructions[0]]);
        foreach ((Instruction start, List<HashSet<T>> caught) in handlers)
        {
            states[start] = caught;
            pending.Enqueue(start);
        }

        while (pending.TryDequeue(out Instruction? instruction))
        {
            if (instruction == end)
            {
                continue;
            }

            var stack = new List<HashSet<T>>(states[instruction]);
            int popped = Popped(instruction, stack.Count);
            if (popped > stack.Count)
            {
                return null;
            }

            List<HashSet<T>> taken = stack.GetRange(stack.Count - popped, popped);
            stack.RemoveRange(stack.Count - popped, popped);
            if (instruction.OpCode == OpCodes.Dup)
            {
                stack.AddRange([taken[0], taken[0]]);
            }
            else if (Pushed(instruction) > 0)
            {
                stack.Add([result(instruction, taken)]);
            }

            foreach (Instruction next in Successors(instruction))
            {
                if (!states.TryGetValue(next, out List<HashSet<T>>? known))
                {
                    states[next] = [.. stack.Select(values => new HashSet<T>(values))];
                    pending.Enqueue(next);
                }
                else if (known.Count != stack.Count)
                {
                    return null;
                }
                else if (AddValues(known, stack))
                {
                    pending.Enqueue(next);
                }
            }
        }

        return states;
    }

    /// <summary>Adds the values that another way to the same instruction brings. Returns whether any of them is new.</summary>
    private static bool AddValues<T>(List<HashSet<T>> known, List<HashSet<T>> stack)
    {
        bool hasMore = false;
        foreach ((HashSet<T> before, HashSet<T> values) in known.Zip(stack))
        {
            int count = before.Count;
            before.UnionWith(values);
            hasMore |= before.Count > count;
        }

        return hasMore;
    }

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
