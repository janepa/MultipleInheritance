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
/// </summary>
internal static class BaseCreation
{
    private const string ParameterAttribute = "MultipleInheritance.EmbeddedBaseAttribute";

    public static void Rewrite(TypeDefinition type)
    {
        if (type.IsValueType || type.BaseType is null)
        {
            return;
        }

        if (type.Name.StartsWith("__OverridesOf", StringComparison.Ordinal))
        {
            foreach (MethodDefinition method in type.Methods.Where(m => m.Name.StartsWith("__Base_", StringComparison.Ordinal) && m.HasBody))
            {
                CallExactBase(method);
            }
        }

        foreach (MethodDefinition constructor in type.Methods.Where(m => m.IsConstructor && !m.IsStatic && m.HasBody))
        {
            if (type.Name.StartsWith("__OverridesOf", StringComparison.Ordinal))
            {
                SetOwnerFirst(constructor);
            }
            else if (FindChainedCall(constructor) is { } call && Definition((MethodReference)call.Operand) is { } target
                && target.Parameters.Any(IsEmbeddedBase))
            {
                RewriteArguments(constructor, call, target);
            }
        }
    }

    private static bool IsEmbeddedBase(ParameterDefinition parameter) => parameter.CustomAttributes.Any(a => a.AttributeType.FullName == ParameterAttribute);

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

    private static MethodDefinition? Definition(MethodReference method)
    {
        try
        {
            return method.Resolve();
        }
        catch (AssemblyResolutionException)
        {
            return null;
        }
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
            string name = "__NewBase" + parameter.CustomAttributes.First(a => a.AttributeType.FullName == ParameterAttribute).ConstructorArguments[0].Value + "From";
            foreach (Instruction source in stack[stack.Count - target.Parameters.Count + parameter.Index])
            {
                if (source.OpCode == OpCodes.Newobj && source.Operand is MethodReference created
                    && target.DeclaringType.Methods.FirstOrDefault(m => m.Name == name && Creates(m, called.DeclaringType, created)) is { } helper)
                {
                    // Branches may lead to the 'newobj', so that instruction stays the first of the two.
                    IlWeaver.MakeBranchesLong(constructor.Body);
                    source.OpCode = OpCodes.Ldarg_0;
                    source.Operand = null;
                    ILProcessor il = constructor.Body.GetILProcessor();
                    il.InsertAfter(source, il.Create(OpCodes.Call, Reference(constructor.Module, helper, called.DeclaringType)));
                }
            }
        }
    }

    /// <summary>Whether the helper returns the created type and takes the same arguments, and then the object.</summary>
    private static bool Creates(MethodDefinition helper, TypeReference type, MethodReference created) =>
        helper.Parameters.Count == created.Parameters.Count + 1
        && Name(helper.ReturnType, type) == Name(created.DeclaringType, null)
        && helper.Parameters.Take(created.Parameters.Count).Zip(created.Parameters, (x, y) => Name(x.ParameterType, type) == Name(y.ParameterType, created.DeclaringType)).All(same => same);

    /// <summary>The full name of the type, with the type arguments of <paramref name="context"/> for that type's parameters.</summary>
    internal static string Name(TypeReference type, TypeReference? context) => type switch
    {
        GenericParameter { Type: GenericParameterType.Type } parameter when context is GenericInstanceType instance => Name(instance.GenericArguments[parameter.Position], null),
        GenericParameter parameter => (parameter.Type == GenericParameterType.Type ? "!" : "!!") + parameter.Position,
        GenericInstanceType generic => $"{generic.ElementType.FullName}<{string.Join(",", generic.GenericArguments.Select(a => Name(a, context)))}>",
        ArrayType array => $"{Name(array.ElementType, context)}[{new string(',', array.Rank - 1)}]",
        ByReferenceType reference => Name(reference.ElementType, context) + "&",
        PointerType pointer => Name(pointer.ElementType, context) + "*",
        IModifierType modified => Name(modified.ElementType, context),
        _ => type.FullName,
    };

    private static MethodReference Reference(ModuleDefinition module, MethodDefinition helper, TypeReference type)
    {
        MethodReference imported = module.ImportReference(helper);
        var reference = new MethodReference(helper.Name, imported.ReturnType, type) { HasThis = false };
        foreach (ParameterDefinition parameter in imported.Parameters)
        {
            reference.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
        }

        return reference;
    }

    /// <summary>What the generator throws where C# can't write the call.</summary>
    private const string ExactBaseCallMarker = "base call: ";

    /// <summary>
    /// <c>__Base_Load(int)</c> calls the base's <c>Load(int)</c>. In C#, <c>base.Load(1)</c> would be the <c>Load(object)</c> of
    /// a more derived class.
    /// </summary>
    private static void CallExactBase(MethodDefinition method)
    {
        if (method.Body.Instructions.FirstOrDefault(i => i.Operand is string text && text.StartsWith(ExactBaseCallMarker, StringComparison.Ordinal)) is not { } marker)
        {
            return;
        }

        string name = ((string)marker.Operand)[ExactBaseCallMarker.Length..];
        for (TypeReference? type = method.DeclaringType.BaseType; type?.Resolve() is { } definition; type = definition.BaseType is { } next ? Substitute(next, type) : null)
        {
            if (definition.Methods.FirstOrDefault(m => IsCalled(m, type)) is not { } called)
            {
                continue;
            }

            ModuleDefinition module = method.Module;
            MethodReference imported = module.ImportReference(called);
            var reference = new MethodReference(called.Name, imported.ReturnType, module.ImportReference(type, method)) { HasThis = true };
            foreach (ParameterDefinition parameter in imported.Parameters)
            {
                reference.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
            }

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
            && m.Parameters.Zip(method.Parameters, (x, y) => Name(x.ParameterType, type) == Name(y.ParameterType, null)).All(same => same);
    }

    /// <summary>The type, a base class of <paramref name="context"/>'s definition, with the type arguments of <paramref name="context"/>.</summary>
    private static TypeReference Substitute(TypeReference type, TypeReference context)
    {
        switch (type)
        {
            case GenericParameter { Type: GenericParameterType.Type } parameter when context is GenericInstanceType instance:
                return instance.GenericArguments[parameter.Position];
            case GenericInstanceType generic:
                var substituted = new GenericInstanceType(generic.ElementType);
                foreach (TypeReference argument in generic.GenericArguments)
                {
                    substituted.GenericArguments.Add(Substitute(argument, context));
                }

                return substituted;
            case ArrayType { IsVector: true } vector:
                return new ArrayType(Substitute(vector.ElementType, context));
            case ArrayType array:
                return new ArrayType(Substitute(array.ElementType, context), array.Rank);
            default:
                return type;
        }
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
        Instruction? store = constructor.Body.Instructions.FirstOrDefault(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference { Name: "__owner" });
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
