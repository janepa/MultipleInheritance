using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>
/// A constructor can create an embedded base for the generated one: <c>: this(new Boat("Anna"))</c>, or <c>: base(…)</c> in
/// a derived class. If the object overrides members of the base, that has to be the generated subclass, which needs the
/// object. C# has no <c>this</c> there, but IL does: <c>new Boat("Anna")</c> becomes <c>__NewBase0From("Anna", this)</c>.
/// Also what the subclass itself needs and C# can't write: its owner before the base's constructor runs, and calls of one
/// exact method of the base.
/// </summary>
internal static class BaseCreation
{

    public static void Rewrite(TypeDefinition type)
    {
        if (type.IsValueType || type.BaseType is null)
        {
            return;
        }

        if (type.Name.StartsWith(SharedNames.OverridesTypePrefix, StringComparison.Ordinal))
        {
            foreach (MethodDefinition method in type.Methods.Where(m => m.Name.StartsWith(SharedNames.BaseCallPrefix, StringComparison.Ordinal) && m.HasBody))
            {
                CallExactBase(method);
            }
        }

        foreach (MethodDefinition constructor in type.Methods.Where(m => m.IsConstructor && !m.IsStatic && m.HasBody))
        {
            if (type.Name.StartsWith(SharedNames.OverridesTypePrefix, StringComparison.Ordinal))
            {
                SetOwnerFirst(constructor);
            }
            else if (FindChainedCall(constructor) is { } call && ((MethodReference)call.Operand).TryResolve() is { } target
                && target.Parameters.Any(IsEmbeddedBase))
            {
                RewriteArguments(constructor, call, target);
            }
        }
    }

    private static bool IsEmbeddedBase(ParameterDefinition parameter) => parameter.CustomAttributes.Any(a => a.AttributeType.FullName == SharedNames.EmbeddedBaseAttribute);

    /// <summary>The call of another constructor of the type, or of its base class, if there is a <c>new</c> before it.</summary>
    private static Instruction? FindChainedCall(MethodDefinition constructor)
    {
        bool creates = false;
        foreach (Instruction instruction in constructor.Body.Instructions)
        {
            creates |= instruction.OpCode == OpCodes.Newobj;
            if (instruction.OpCode == OpCodes.Call && instruction.Operand is MethodReference { Name: ".ctor" } called
                && called.DeclaringType.GetElementType().FullName is { } name
                && (name == constructor.DeclaringType.FullName || name == constructor.DeclaringType.BaseType.GetElementType().FullName))
            {
                return creates ? instruction : null;
            }
        }

        return null;
    }

    private static void RewriteArguments(MethodDefinition constructor, Instruction call, MethodDefinition target)
    {
        if (Sources(constructor.Body, call) is not { } stack)
        {
            return;
        }

        var called = (MethodReference)call.Operand;
        foreach (ParameterDefinition parameter in target.Parameters.Where(IsEmbeddedBase))
        {
            string name = SharedNames.NewBasePrefix + parameter.CustomAttributes.First(a => a.AttributeType.FullName == SharedNames.EmbeddedBaseAttribute).ConstructorArguments[0].Value + SharedNames.NewBaseFromSuffix;
            foreach (Instruction source in stack[stack.Count - target.Parameters.Count + parameter.Index])
            {
                if (source.OpCode == OpCodes.Newobj && source.Operand is MethodReference created
                    && target.DeclaringType.Methods.FirstOrDefault(m => m.Name == name && Creates(m, called.DeclaringType, created)) is { } helper)
                {
                    // Branches may lead to the 'newobj', so that instruction stays the first of the two.
                    constructor.Body.MakeBranchesLong();
                    source.OpCode = OpCodes.Ldarg_0;
                    source.Operand = null;
                    ILProcessor il = constructor.Body.GetILProcessor();
                    il.InsertAfter(source, il.Create(OpCodes.Call, constructor.Module.ImportReference(helper).WithDeclaringType(called.DeclaringType)));
                }
            }
        }
    }

    /// <summary>Whether the helper returns the created type and takes the same arguments, and then the object.</summary>
    private static bool Creates(MethodDefinition helper, TypeReference type, MethodReference created) =>
        helper.Parameters.Count == created.Parameters.Count + 1
        && helper.ReturnType.SignatureName(type) == created.DeclaringType.SignatureName(null)
        && helper.Parameters.Take(created.Parameters.Count).Zip(created.Parameters, (x, y) => x.ParameterType.SignatureName(type) == y.ParameterType.SignatureName(created.DeclaringType)).All(same => same);

    /// <summary>
    /// <c>__Base_Load(int)</c> calls the base's <c>Load(int)</c>. In C#, <c>base.Load(1)</c> would be the <c>Load(object)</c> of
    /// a more derived class.
    /// </summary>
    private static void CallExactBase(MethodDefinition method)
    {
        if (method.Body.Instructions.FirstOrDefault(i => i.Operand is string text && text.StartsWith(SharedNames.ExactBaseCallMarker, StringComparison.Ordinal)) is not { } marker)
        {
            return;
        }

        string name = ((string)marker.Operand)[SharedNames.ExactBaseCallMarker.Length..];
        for (TypeReference? type = method.DeclaringType.BaseType; type?.Resolve() is { } definition; type = definition.BaseType?.Substitute(type as GenericInstanceType))
        {
            if (definition.Methods.FirstOrDefault(m => IsCalled(m, type)) is not { } called)
            {
                continue;
            }

            ModuleDefinition module = method.Module;
            MethodReference reference = module.ImportReference(called).WithDeclaringType(module.ImportReference(type, method));
            if (method.HasGenericParameters)
            {
                var instance = new GenericInstanceMethod(reference);
                foreach (GenericParameter parameter in method.GenericParameters)
                {
                    reference.GenericParameters.Add(new GenericParameter(parameter.Name, reference));
                    instance.GenericArguments.Add(parameter);
                }

                reference = instance;
            }

            method.Body = new MethodBody(method);
            method.DebugInformation.SequencePoints.Clear();
            method.DebugInformation.Scope = null;
            ILProcessor il = method.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            foreach (ParameterDefinition parameter in method.Parameters)
            {
                il.Emit(OpCodes.Ldarg, parameter);
            }

            il.Emit(OpCodes.Call, reference);
            il.Emit(OpCodes.Ret);
            return;
        }

        throw new InvalidOperationException($"{method.DeclaringType.BaseType.FullName} has no '{name}' for {method.FullName}.");

        bool IsCalled(MethodDefinition m, TypeReference type) =>
            m.Name == name && m.IsVirtual && !m.IsAbstract
            && m.Parameters.Count == method.Parameters.Count
            && m.GenericParameters.Count == method.GenericParameters.Count
            && m.Parameters.Zip(method.Parameters, (x, y) => x.ParameterType.SignatureName(type) == y.ParameterType.SignatureName(null)).All(same => same);
    }

    /// <summary>
    /// The instructions that may have put each value on the stack before <paramref name="end"/>; several for
    /// <c>x ? new Boat("a") : new Boat("b")</c>. Null if that can't be told.
    /// </summary>
    private static List<HashSet<Instruction>>? Sources(MethodBody body, Instruction end)
    {
        var states = new Dictionary<Instruction, List<HashSet<Instruction>>> { [body.Instructions[0]] = [] };
        var pending = new Queue<Instruction>([body.Instructions[0]]);
        while (pending.Count > 0)
        {
            Instruction instruction = pending.Dequeue();
            if (instruction == end)
            {
                continue;
            }

            var stack = new List<HashSet<Instruction>>(states[instruction]);
            int popped = IlStack.Popped(instruction, stack.Count);
            if (popped > stack.Count)
            {
                return null;
            }

            HashSet<Instruction>? duplicated = instruction.OpCode == OpCodes.Dup ? stack[^1] : null;
            stack.RemoveRange(stack.Count - popped, popped);
            for (int i = 0; i < IlStack.Pushed(instruction); i++)
            {
                stack.Add(duplicated ?? [instruction]);
            }

            foreach (Instruction next in IlStack.Successors(instruction))
            {
                if (!states.TryGetValue(next, out List<HashSet<Instruction>>? known))
                {
                    states[next] = stack;
                    pending.Enqueue(next);
                }
                else if (known.Count != stack.Count)
                {
                    return null;
                }
                else if (!known.Zip(stack, (x, y) => x.IsSupersetOf(y)).All(contains => contains))
                {
                    states[next] = known.Zip(stack, (x, y) => new HashSet<Instruction>(x.Concat(y))).ToList();
                    pending.Enqueue(next);
                }
            }
        }

        return states.GetValueOrDefault(end);
    }

    /// <summary>
    /// The base constructor may call an overridden member, which needs the owner. C# can only set the field afterwards
    /// (<c>__owner = ownerArgument</c>, <c>__owner = original.__owner</c>), so the same comes first here.
    /// </summary>
    private static void SetOwnerFirst(MethodDefinition constructor)
    {
        Instruction? store = constructor.Body.Instructions.FirstOrDefault(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference { Name: SharedNames.OwnerField });
        Instruction? first = store;
        while (first is not null && first.OpCode != OpCodes.Ldarg_0)
        {
            first = first.Previous;
        }

        if (first is null || first == constructor.Body.Instructions[0])
        {
            return;
        }

        ILProcessor il = constructor.Body.GetILProcessor();
        Instruction start = constructor.Body.Instructions[0];
        for (Instruction current = first; ; current = current.Next)
        {
            il.InsertBefore(start, current.Operand is FieldReference field ? il.Create(current.OpCode, field) : il.Create(current.OpCode));
            if (current == store)
            {
                return;
            }
        }
    }
}
