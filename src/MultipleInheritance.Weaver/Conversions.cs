using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>
/// Adds the casts that a method needs because .NET doesn't see embedded bases. Follows the type of each value from where it
/// comes from to where it's used, in one of two kinds of method:
/// <list type="bullet">
/// <item>A copy made by <see cref="GenericCopies"/>. The original is correct with <c>where T : Boat</c>, so without it only a
/// value whose type mentions <c>T</c> can be wrong, where something else is expected: <c>boat.Draft</c> becomes
/// <c>((Boat)(object)boat).Draft</c>. Or the other way around, for a delegate or comparer of boats: an <c>Action&lt;Boat&gt;</c>
/// where an <c>Action&lt;T&gt;</c> is expected.</item>
/// <item>Any method, for lists and delegates. The compiler takes a <c>List&lt;AmphibiousCar&gt;</c> as an
/// <c>IEnumerable&lt;Boat&gt;</c> and generates nothing for it. The cast makes a view of the list.</item>
/// </list>
/// The weaver has these casts done by the runtime library, like all others.
/// </summary>
internal sealed class Conversions(GenericCopies copies, MethodDefinition method, bool ofCollections)
{
    /// <param name="Source">The instruction that made the value; null for a caught exception.</param>
    /// <param name="IsObject">Whether a value of a type parameter is already on the stack as an object.</param>
    private sealed record Value(Instruction? Source, TypeReference? Type, bool IsObject);

    /// <param name="Depth">How many values are above it on the stack.</param>
    /// <param name="Through">The value is an address, for a <c>constrained.</c> call.</param>
    /// <param name="IsExtended">The value is what an extension method gets that a delegate is made of.</param>
    private sealed record Demand(Value Value, TypeReference? Target, Instruction Consumer, int Depth, bool Through, bool IsExtended = false);

    private readonly MethodBody _body = method.Body;
    private readonly List<Demand> _demands = [];
    private Dictionary<Instruction, List<HashSet<Value>>> _states = [];

    public void Insert()
    {
        // An 'extern' method, such as an [UnsafeAccessor], has an empty body.
        if (_body.Instructions.Count == 0)
        {
            return;
        }

        if (!ofCollections && UsesTypeParameterInExpressionTree())
        {
            return;
        }

        if (FollowValues() is not { } states)
        {
            if (!ofCollections)
            {
                copies.Fail("The weaver can't follow what this method does with its type parameter. Use it with the class of the constraint instead");
            }

            return;
        }

        _states = states;
        foreach (Instruction instruction in _body.Instructions)
        {
            if (states.TryGetValue(instruction, out List<HashSet<Value>>? stack))
            {
                int popped = IlStack.Popped(instruction, stack.Count);
                List<HashSet<Value>> taken = stack.GetRange(stack.Count - popped, popped);
                if (taken.Any(values => values.Any(v => v.Type is not null)))
                {
                    Consume(instruction, taken);
                }
            }
        }

        Apply();
    }

    private bool IsLoose(TypeReference? type) => type is GenericParameter parameter && copies.IsLoose(parameter);

    /// <summary>
    /// The use of a value decides as well: a <c>BoatComparer</c> may be passed as an <c>IComparer&lt;AmphibiousCar&gt;</c>, or as an
    /// <c>IComparer&lt;T&gt;</c>.
    /// </summary>
    private bool Concerns(TypeReference? type, TypeReference? target) => ofCollections ? type is not null and not ByReferenceType
        : copies.MentionsLoose(type) || type is not null && target is not null && GenericCopies.IsView(target) && copies.MentionsLoose(target);

    /// <summary><c>Expression&lt;Func&lt;T, int&gt;&gt; e = boat =&gt; boat.Draft</c> is data that .NET checks itself: there's no place for a cast.</summary>
    private bool UsesTypeParameterInExpressionTree()
    {
        if (!_body.Instructions.Any(i => i.Operand is MethodReference { DeclaringType.FullName: "System.Linq.Expressions.Expression" })
            || _body.Instructions.FirstOrDefault(i => i.OpCode == OpCodes.Ldtoken && i.Operand is TypeReference type && copies.MentionsLoose(type) && !IsTypeOf(i)) is not { } use)
        {
            return false;
        }

        copies.FailInCopy((TypeReference)use.Operand, use, $"An expression tree uses '{GenericCopies.Display((TypeReference)use.Operand)}'");
        return true;

        // A 'typeof(T)' of the code itself, which the tree doesn't get.
        static bool IsTypeOf(Instruction token) => token.Next is { Operand: MethodReference { Name: "GetTypeFromHandle" } } type
            && !IsOfTree(type.Next) && !(type.Next?.OpCode == OpCodes.Ldstr && IsOfTree(type.Next.Next));

        static bool IsOfTree(Instruction? next) => next?.Operand is MethodReference { DeclaringType.FullName: "System.Linq.Expressions.Expression" };
    }

    // ------------------------------------------------------------------ following the values

    /// <summary>What may be on the stack before each instruction. Null if the stack can't be followed.</summary>
    private Dictionary<Instruction, List<HashSet<Value>>>? FollowValues()
    {
        var states = new Dictionary<Instruction, List<HashSet<Value>>> { [_body.Instructions[0]] = [] };
        var pending = new Queue<Instruction>([_body.Instructions[0]]);
        foreach ((Instruction start, List<HashSet<Value>> caught) in HandlerStarts())
        {
            states[start] = caught;
            pending.Enqueue(start);
        }

        while (pending.TryDequeue(out Instruction? instruction))
        {
            var stack = new List<HashSet<Value>>(states[instruction]);
            int popped = IlStack.Popped(instruction, stack.Count);
            if (popped > stack.Count)
            {
                return null;
            }

            List<HashSet<Value>> taken = stack.GetRange(stack.Count - popped, popped);
            stack.RemoveRange(stack.Count - popped, popped);
            if (instruction.OpCode == OpCodes.Dup)
            {
                stack.Add(taken[0]);
                stack.Add(taken[0]);
            }
            else if (IlStack.Pushed(instruction) > 0)
            {
                stack.Add([Result(instruction, taken)]);
            }

            if (instruction.OpCode.Code is Code.Leave or Code.Leave_S)
            {
                stack.Clear();
            }

            foreach (Instruction next in IlStack.Successors(instruction))
            {
                if (!states.TryGetValue(next, out List<HashSet<Value>>? known))
                {
                    states[next] = [.. stack.Select(values => new HashSet<Value>(values))];
                    pending.Enqueue(next);
                    continue;
                }

                if (known.Count != stack.Count)
                {
                    return null;
                }

                if (AddValues(known, stack))
                {
                    pending.Enqueue(next);
                }
            }
        }

        return states;
    }

    /// <summary>Where the code of <c>catch</c>, <c>when</c> and <c>finally</c> starts, and what is on the stack there: the exception, if any.</summary>
    private IEnumerable<(Instruction Start, List<HashSet<Value>> Stack)> HandlerStarts()
    {
        var unknown = new Value(null, null, IsObject: false);
        foreach (ExceptionHandler handler in _body.ExceptionHandlers)
        {
            if (handler.FilterStart is { } filter)
            {
                yield return (filter, [[unknown]]);
            }

            yield return (handler.HandlerStart, handler.HandlerType switch
            {
                ExceptionHandlerType.Catch => [[new Value(null, handler.CatchType, IsObject: true)]],
                ExceptionHandlerType.Filter => [[unknown]],
                _ => [],
            });
        }
    }

    /// <summary>Adds the values that another way to the same instruction brings. Returns whether any of them is new.</summary>
    private static bool AddValues(List<HashSet<Value>> known, List<HashSet<Value>> stack)
    {
        bool hasMore = false;
        foreach ((HashSet<Value> before, HashSet<Value> values) in known.Zip(stack))
        {
            int count = before.Count;
            before.UnionWith(values);
            hasMore |= before.Count > count;
        }

        return hasMore;
    }

    private Value Result(Instruction instruction, List<HashSet<Value>> taken)
    {
        TypeReference? type = instruction.OpCode.Code switch
        {
            Code.Ldarg_0 => Argument(0),
            Code.Ldarg_1 => Argument(1),
            Code.Ldarg_2 => Argument(2),
            Code.Ldarg_3 => Argument(3),
            Code.Ldarg or Code.Ldarg_S => TypeOf((ParameterDefinition)instruction.Operand),
            Code.Ldarga or Code.Ldarga_S => new ByReferenceType(TypeOf((ParameterDefinition)instruction.Operand)),
            Code.Ldloc_0 or Code.Ldloc_1 or Code.Ldloc_2 or Code.Ldloc_3 => _body.Variables[instruction.OpCode.Code - Code.Ldloc_0].VariableType,
            Code.Ldloc or Code.Ldloc_S => ((VariableDefinition)instruction.Operand).VariableType,
            Code.Ldloca or Code.Ldloca_S => new ByReferenceType(((VariableDefinition)instruction.Operand).VariableType),
            Code.Ldfld or Code.Ldsfld => ((FieldReference)instruction.Operand).ActualType,
            Code.Ldflda or Code.Ldsflda => new ByReferenceType(((FieldReference)instruction.Operand).ActualType),
            Code.Call or Code.Callvirt => ActualType(((MethodReference)instruction.Operand).ReturnType, (MethodReference)instruction.Operand),
            Code.Calli => ((CallSite)instruction.Operand).ReturnType,
            Code.Newobj => ((MethodReference)instruction.Operand).DeclaringType,
            Code.Ldelem_Any or Code.Ldobj or Code.Unbox_Any or Code.Castclass or Code.Isinst or Code.Box => (TypeReference)instruction.Operand,
            Code.Ldelema or Code.Unbox => new ByReferenceType((TypeReference)instruction.Operand),
            Code.Newarr => new ArrayType((TypeReference)instruction.Operand),
            Code.Ldelem_Ref or Code.Ldind_Ref => ElementType(taken[0]),
            _ => null,
        };
        return new Value(instruction, type, IsObject: instruction.OpCode.Code is Code.Box or Code.Isinst && IsLoose(type));
    }

    private TypeReference Argument(int index) => !method.HasThis ? method.Parameters[index].ParameterType
        : index == 0 ? This()
        : method.Parameters[index - 1].ParameterType;

    private TypeReference TypeOf(ParameterDefinition parameter) => parameter == _body.ThisParameter ? This() : parameter.ParameterType;

    private TypeReference This()
    {
        TypeReference type = method.DeclaringType.WithOwnParameters;
        return method.DeclaringType.IsValueType ? new ByReferenceType(type) : type;
    }

    private static TypeReference? ElementType(HashSet<Value> values) => ElementType(values.FirstOrDefault(v => v.Type is not null)?.Type);

    private static TypeReference? ElementType(TypeReference? type) => type is ArrayType or ByReferenceType or PointerType ? ((TypeSpecification)type).ElementType : null;

    /// <summary>A type in the signature of the method, with the type arguments of the call.</summary>
    private static TypeReference ActualType(TypeReference type, MethodReference called) =>
        type.Substitute(called.DeclaringType as GenericInstanceType, called as GenericInstanceMethod);

    // ------------------------------------------------------------------ what each use expects

    private void Consume(Instruction instruction, List<HashSet<Value>> taken)
    {
        switch (instruction.OpCode.Code)
        {
            case Code.Call or Code.Callvirt or Code.Newobj:
                ConsumeCall(instruction, (MethodReference)instruction.Operand, taken);
                break;
            case Code.Calli:
                var site = (CallSite)instruction.Operand;
                for (int i = 0; i < site.Parameters.Count; i++)
                {
                    Expect(taken.Count - 1 - site.Parameters.Count + i, site.Parameters[i].ParameterType);
                }

                break;
            case Code.Ldvirtftn:
                Expect(0, ((MethodReference)instruction.Operand).DeclaringType);
                break;
            case Code.Ldfld or Code.Ldflda:
                ExpectOwner(((FieldReference)instruction.Operand).DeclaringType);
                break;
            case Code.Stfld:
                ExpectOwner(((FieldReference)instruction.Operand).DeclaringType);
                Expect(1, ((FieldReference)instruction.Operand).ActualType);
                break;
            case Code.Stsfld:
                Expect(0, ((FieldReference)instruction.Operand).ActualType);
                break;
            case Code.Stloc_0 or Code.Stloc_1 or Code.Stloc_2 or Code.Stloc_3:
                Expect(0, _body.Variables[instruction.OpCode.Code - Code.Stloc_0].VariableType);
                break;
            case Code.Stloc or Code.Stloc_S:
                Expect(0, ((VariableDefinition)instruction.Operand).VariableType);
                break;
            case Code.Starg or Code.Starg_S:
                Expect(0, TypeOf((ParameterDefinition)instruction.Operand));
                break;
            case Code.Ret:
                Expect(0, method.ReturnType);
                break;
            case Code.Throw:
                foreach (Value value in taken[0].Where(v => IsLoose(v.Type)))
                {
                    _demands.Add(new Demand(value, copies.ClassOfLoose((GenericParameter)value.Type!), instruction, 0, Through: false));
                }

                break;
            case Code.Stelem_Any:
                ExpectAnything(0);
                Expect(2, (TypeReference)instruction.Operand);
                break;
            case Code.Stelem_Ref:
                ExpectAnything(0);
                Expect(2, ElementType(taken[0]));
                break;
            case Code.Stobj:
                ExpectAnything(0);
                Expect(1, (TypeReference)instruction.Operand);
                break;
            case Code.Stind_Ref:
                ExpectAnything(0);
                Expect(1, ElementType(taken[0]));
                break;
            case Code.Ceq or Code.Beq or Code.Beq_S or Code.Bne_Un or Code.Bne_Un_S or Code.Cgt_Un:
                // 'boat == other', where the other one is a Boat.
                ExpectSame(0, 1);
                ExpectSame(1, 0);
                break;
            case Code.Dup:
                break; // each of the two is followed on its own
            case Code.Pop or Code.Box or Code.Unbox_Any or Code.Castclass or Code.Isinst or Code.Brtrue or Code.Brtrue_S or Code.Brfalse or Code.Brfalse_S
                or Code.Ldobj or Code.Initobj or Code.Ldelem_Any or Code.Ldelem_Ref or Code.Ldelema or Code.Ldlen or Code.Ldind_Ref or Code.Cpobj or Code.Switch:
                for (int i = 0; i < taken.Count; i++)
                {
                    ExpectAnything(i);
                }

                break;
            default:
                if (!ofCollections && taken.SelectMany(v => v).FirstOrDefault(v => v.Type is not ByReferenceType && copies.MentionsLoose(v.Type)) is { } unexpected)
                {
                    copies.FailInCopy(unexpected.Type!, instruction, $"'{GenericCopies.Display(unexpected.Type!)}' is used in a way that the weaver doesn't support");
                }

                break;
        }

        void Expect(int index, TypeReference? type) => AddDemands(instruction, taken, index, type);

        void ExpectSame(int index, int other)
        {
            TypeReference? type = taken[other].Select(v => v.Type).FirstOrDefault(t => t is not null && !IsLoose(t));
            if (type is null || !taken[index].Any(v => v.Type is not null && IsA(type, v.Type)))
            {
                Expect(index, type);
            }
        }

        void ExpectAnything(int index) => Expect(index, null);

        void ExpectOwner(TypeReference type) => Expect(0, taken[0].Any(v => v.Type is ByReferenceType) ? null : type);
    }

    private void ConsumeCall(Instruction instruction, MethodReference called, List<HashSet<Value>> taken)
    {
        int receiver = called.HasThis && instruction.OpCode.Code != Code.Newobj ? 1 : 0;
        if (receiver == 1)
        {
            // No cast if the constraints that are left are enough, or if it's the address of a struct.
            GenericParameter? constrained = instruction.Previous is { OpCode.Code: Code.Constrained, Operand: GenericParameter parameter } && IsLoose(parameter) ? parameter : null;
            bool isFine = constrained is not null ? Meets(constrained, called.DeclaringType) : taken[0].Any(v => v.Type is ByReferenceType);
            AddDemands(instruction, taken, 0, isFine ? null : called.DeclaringType, isAddress: constrained is not null);
        }

        TypeReference? target = DelegateTarget(instruction, called);
        for (int i = 0; i < called.Parameters.Count; i++)
        {
            bool isExtended = i == 0 && target is not null;
            AddDemands(instruction, taken, receiver + i, isExtended ? target : ActualType(called.Parameters[i].ParameterType, called), isExtended: isExtended);
        }
    }

    /// <summary>
    /// <c>new Action(boat.Sail)</c> takes an object, but the method belongs to a class, or extends one: that class. Null for
    /// any other call.
    /// </summary>
    private static TypeReference? DelegateTarget(Instruction instruction, MethodReference called)
    {
        if (instruction.OpCode.Code != Code.Newobj || called.Parameters.Count != 2
            || instruction.Previous is not { OpCode.Code: Code.Ldftn or Code.Ldvirtftn, Operand: MethodReference bound })
        {
            return null;
        }

        if (bound.HasThis)
        {
            return bound.DeclaringType;
        }

        return bound.Parameters.Count > 0 ? ActualType(bound.Parameters[0].ParameterType, bound) : null;
    }

    /// <param name="index">Which of the values that the instruction takes.</param>
    /// <param name="type">What it's used as; null if any type will do.</param>
    private void AddDemands(Instruction instruction, List<HashSet<Value>> taken, int index, TypeReference? type, bool isAddress = false, bool isExtended = false)
    {
        foreach (Value value in taken[index].Where(v => Concerns(v.Type, type)))
        {
            _demands.Add(new Demand(value, type, instruction, taken.Count - 1 - index, isAddress, isExtended));
        }
    }

    /// <summary>Whether the constraints that the type parameter still has are enough.</summary>
    public static bool Meets(GenericParameter parameter, TypeReference type) => IsObject(type)
        || parameter.Constraints.Any(c => c.ConstraintType.FullName == type.FullName || c.ConstraintType.TryResolve()?.Implements(type.GetElementType().FullName) == true);

    public static bool IsObject(TypeReference type) => type.FullName == "System.Object" || type is IModifierType { ElementType: var modified } && IsObject(modified);

    /// <summary>The type that the value has to be cast to; null if it can be used as it is.</summary>
    private TypeReference? CastFor(Demand demand)
    {
        TypeReference type = demand.Value.Type!;
        if (demand.Target is not { } target || IsObject(target))
        {
            return null;
        }

        return ofCollections ? CastOfCollection(demand, type, target) : CastInCopy(demand, type, target);
    }

    private TypeReference? CastOfCollection(Demand demand, TypeReference type, TypeReference target)
    {
        // 'Action moor = amphibian.Moor', where 'static void Moor(this Boat boat)'.
        bool isExtended = demand.IsExtended && copies.Embeds(type) && GenericCopies.IsClass(target);
        bool isView = GenericCopies.IsView(target) && (copies.IsCollectionOfEmbedding(target) || copies.IsCollectionOfEmbedding(type));
        return (isExtended || isView) && !IsA(type, target) ? target : null;
    }

    private TypeReference? CastInCopy(Demand demand, TypeReference type, TypeReference target)
    {
        if (demand.Through)
        {
            return target;
        }

        if (IsLoose(type))
        {
            if (target is GenericParameter)
            {
                return target != type && demand.Value.IsObject ? target : null;
            }

            if (Meets((GenericParameter)type, target))
            {
                return null;
            }

            // Only a value that is on the stack as an object can be cast to a struct, or to a type that may be one.
            return demand.Value.IsObject || target.TryResolve() is { IsValueType: false } ? target : null;
        }

        if (type is ByReferenceType || IsA(type, target))
        {
            return null;
        }

        if (GenericCopies.IsView(target))
        {
            return target;
        }

        copies.FailInCopy(type, demand.Consumer, $"'{GenericCopies.Display(type)}' is used as '{GenericCopies.Display(target)}'");
        return null;
    }

    public static bool IsA(TypeReference type, TypeReference target)
    {
        if (type.FullName == target.FullName
            || target.FullName is "System.Array" or "System.Collections.IEnumerable" or "System.Delegate" or "System.MulticastDelegate")
        {
            return true;
        }

        if (type is ArrayType array)
        {
            return target is GenericInstanceType { GenericArguments: [var element] }
                ? element.FullName == array.ElementType.FullName
                : target is not ArrayType && target.TryResolve() is { IsInterface: true };
        }

        return type.TryResolve() is { } definition
            && definition.DirectBaseTypes.Any(t => IsA(t.Substitute(type as GenericInstanceType), target));
    }

    // ------------------------------------------------------------------ the casts

    private void Apply()
    {
        List<(Demand Demand, TypeReference? Cast)> uses = [.. _demands.Select(d => (d, CastFor(d)))];
        if (uses.All(u => u.Cast is null))
        {
            return;
        }

        _body.MakeBranchesLong();
        ILProcessor il = _body.GetILProcessor();
        var atConsumer = new List<(Demand Demand, TypeReference Cast)>();
        foreach (var group in uses.GroupBy(u => u.Demand.Value.Source))
        {
            // The simple case is one cast right where the value comes from. A test for null doesn't mind.
            string[] kinds = [.. group.Where(u => u.Cast is not null || u.Demand.Consumer.OpCode.Code is not (Code.Brtrue or Code.Brtrue_S or Code.Brfalse or Code.Brfalse_S or Code.Pop))
                .Select(u => u.Cast?.FullName ?? "").Distinct()];
            bool isShared = group.Key is null || group.Any(u => uses.Any(other =>
                other.Demand.Consumer == u.Demand.Consumer && other.Demand.Depth == u.Demand.Depth && other.Demand.Value.Source != group.Key));
            if (kinds.Length == 1 && !isShared && group.All(u => !u.Demand.Through))
            {
                if (group.Select(u => u.Cast).FirstOrDefault(c => c is not null) is { } cast)
                {
                    il.InsertAfter(group.Key, il.Create(OpCodes.Castclass, cast));
                }

                continue;
            }

            atConsumer.AddRange(group.Where(u => u.Cast is not null).Select(u => (u.Demand, u.Cast!)));
        }

        foreach (var consumer in atConsumer.GroupBy(u => u.Demand.Consumer))
        {
            CastBefore(il, consumer.Key, [.. consumer.DistinctBy(u => u.Demand.Depth)]);
        }
    }

    /// <summary>Casts values right before the instruction that uses them. Those above them on the stack wait in variables.</summary>
    private void CastBefore(ILProcessor il, Instruction consumer, List<(Demand Demand, TypeReference Cast)> uses)
    {
        List<HashSet<Value>> stack = _states[consumer];
        int popped = IlStack.Popped(consumer, stack.Count);
        var code = new List<Instruction>();
        var waiting = new Stack<VariableDefinition>();
        int deepest = uses.Max(u => u.Demand.Depth);
        for (int depth = 0; depth <= deepest; depth++)
        {
            (Demand? demand, TypeReference? cast) = uses.FirstOrDefault(u => u.Demand.Depth == depth);
            if (cast is not null)
            {
                if (demand!.Through)
                {
                    TypeReference type = ElementType(demand.Value.Type)!;
                    code.Add(il.Create(OpCodes.Ldobj, type));
                    code.Add(il.Create(OpCodes.Box, type));
                }

                code.Add(il.Create(OpCodes.Castclass, cast));
            }

            if (depth == deepest)
            {
                break;
            }

            if ((cast ?? TypeOnStack(consumer, popped - 1 - depth, stack[^(depth + 1)])) is not { } waitingType)
            {
                copies.FailInCopy(uses[0].Demand.Value.Type!, consumer, $"'{GenericCopies.Display(uses[0].Demand.Value.Type!)}' is used in a way that the weaver doesn't support");
                return;
            }

            var variable = new VariableDefinition(waitingType);
            _body.Variables.Add(variable);
            waiting.Push(variable);
            code.Add(il.Create(OpCodes.Stloc, variable));
        }

        code.AddRange(waiting.Select(v => il.Create(OpCodes.Ldloc, v)));
        InsertBefore(il, consumer, code, dropConstrained: uses.Any(u => u.Demand.Through));
    }

    /// <summary>
    /// Inserts the code before the instruction and its prefixes. The first instruction stays the same object: a branch, a line
    /// or a <c>try</c> may start there.
    /// </summary>
    /// <param name="dropConstrained">The code has made an object of the address that <c>constrained.</c> is for.</param>
    private static void InsertBefore(ILProcessor il, Instruction consumer, List<Instruction> code, bool dropConstrained)
    {
        Instruction first = consumer;
        while (first.Previous is { OpCode.OpCodeType: OpCodeType.Prefix } prefix)
        {
            first = prefix;
        }

        for (Instruction? current = first; ; current = current.Next)
        {
            if (current.OpCode.Code != Code.Constrained || !dropConstrained)
            {
                Instruction same = Instruction.Create(OpCodes.Nop);
                (same.OpCode, same.Operand) = (current.OpCode, current.Operand);
                code.Add(same);
            }

            if (current == consumer)
            {
                break;
            }
        }

        while (first != consumer && first.Next is { } next)
        {
            il.Remove(next);
            if (next == consumer)
            {
                break;
            }
        }

        (first.OpCode, first.Operand) = (code[0].OpCode, code[0].Operand);
        Instruction last = first;
        foreach (Instruction instruction in code.Skip(1))
        {
            il.InsertAfter(last, instruction);
            last = instruction;
        }
    }

    /// <summary>The type of an operand: from the signature of what is called, or from where the value comes from.</summary>
    private static TypeReference? TypeOnStack(Instruction consumer, int index, HashSet<Value> values)
    {
        if (consumer.Operand is MethodReference called)
        {
            int parameter = index - (called.HasThis && consumer.OpCode.Code != Code.Newobj ? 1 : 0);
            return parameter >= 0 ? ActualType(called.Parameters[parameter].ParameterType, called) : null;
        }

        return values.Select(v => v.Type).FirstOrDefault(t => t is not null)
            // 'boat.Draft + 1', which is stored in the field.
            ?? (index == 1 && consumer.OpCode.Code == Code.Stfld ? ((FieldReference)consumer.Operand).ActualType : null);
    }
}
