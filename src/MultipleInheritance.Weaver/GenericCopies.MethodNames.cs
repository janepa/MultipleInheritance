using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>
/// The name of a method as a delegate: <c>amphibians.ForEach(Moor)</c>, where <c>void Moor(Boat boat)</c>. .NET would hand the
/// method the amphibious car as if it were its boat. So the delegate gets another method, next to <c>Moor</c>:
/// <c>static void Moor(AmphibiousCar boat) =&gt; Moor((Boat)boat)</c>. There is one for all places that need the same, since
/// <c>-= Moor</c> has to find what <c>+= Moor</c> added.
/// </summary>
internal sealed partial class GenericCopies
{
    private readonly Dictionary<string, MethodDefinition> _adapters = [];
    private TypeDefinition? _sharedAdapters;

    /// <summary>A use of a method's name.</summary>
    /// <param name="Constrained">The <c>T</c> of <c>T.Moor</c>, for a static method of an interface.</param>
    /// <param name="Taken">What the delegate takes.</param>
    /// <param name="Returned">What the delegate returns.</param>
    private sealed record MethodName(MethodReference Method, bool IsVirtualCall, TypeReference? Constrained, List<TypeReference> Taken, TypeReference Returned)
    {
        /// <summary>Whether the delegate has an object that the method belongs to, or that is the first argument of an extension method.</summary>
        public bool HasTarget => Method.HasThis || Method.Parameters.Count > Taken.Count;

        public List<TypeReference> Expected => [.. Method.Parameters.Skip(Method.Parameters.Count - Taken.Count).Select(p => Actual(p.ParameterType))];

        public TypeReference Result => Actual(Method.ReturnType);

        public TypeReference Actual(TypeReference type) => type.Substitute(Method.DeclaringType as GenericInstanceType, Method as GenericInstanceMethod);
    }

    private void AdaptMethodNames()
    {
        foreach (MethodDefinition method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody).ToList())
        {
            foreach (Instruction create in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Newobj).ToList())
            {
                if (create.Previous is { OpCode.Code: Code.Ldftn or Code.Ldvirtftn, Operand: MethodReference named } load
                    // A lambda has the parameters of the delegate.
                    && !named.Name.Contains(">b__")
                    && Describe(load, named, ((MethodReference)create.Operand).DeclaringType) is { } use
                    && (use.Taken.Zip(use.Expected).Any(p => NeedsCast(p.First, p.Second)) || NeedsCast(use.Result, use.Returned)))
                {
                    Replace(method.Body, load, use, AdapterFor(use, method.DeclaringType));
                }
            }
        }
    }

    private MethodName? Describe(Instruction load, MethodReference named, TypeReference type)
    {
        if (type.TryResolve() is not { } definition || definition.Methods.FirstOrDefault(m => m.Name == "Invoke") is not { } invoke)
        {
            return null;
        }

        return new MethodName(
            named,
            load.OpCode == OpCodes.Ldvirtftn,
            load.Previous is { OpCode.Code: Code.Constrained } prefix ? (TypeReference)prefix.Operand : null,
            [.. invoke.Parameters.Select(p => Actual(p.ParameterType))],
            Actual(invoke.ReturnType));

        TypeReference Actual(TypeReference part) =>
            (definition.Module == module ? part : module.ImportReference(part, type)).Substitute(type as GenericInstanceType);
    }

    private bool NeedsCast(TypeReference type, TypeReference target)
    {
        if (type.FullName == target.FullName || type is ByReferenceType or PointerType || target is GenericParameter || Conversions.IsObject(target))
        {
            return false;
        }

        return type is GenericParameter parameter
            ? IsLoose(parameter) ? !Conversions.Meets(parameter, target)
                // 'where T : Barge', which embeds a Boat itself.
                : IsClass(target) && Embeds(parameter) && !Conversions.IsA(ClassOf(parameter)!, target)
            : (MentionsLoose(type) || Embeds(type) || IsCollectionOfEmbedding(type)) && !Conversions.IsA(type, target);
    }

    private static void Replace(MethodBody body, Instruction load, MethodName use, MethodReference adapter)
    {
        if (use.Constrained is not null)
        {
            (load.Previous.OpCode, load.Previous.Operand) = (OpCodes.Nop, null);
        }

        if (!use.Method.HasThis || use.Method.DeclaringType.IsValueType)
        {
            load.Operand = adapter;
            return;
        }

        // 'ldvirtftn' stays for its test for null: the adapter is only called later. The first instruction stays the same
        // object, since a branch may end there.
        IlWeaver.MakeBranchesLong(body);
        ILProcessor il = body.GetILProcessor();
        Instruction last = load;
        if (load.OpCode == OpCodes.Ldftn)
        {
            (load.OpCode, load.Operand) = (OpCodes.Dup, null);
            Add(il.Create(OpCodes.Ldvirtftn, use.Method));
        }

        Add(il.Create(OpCodes.Pop));
        Add(il.Create(OpCodes.Ldftn, adapter));

        void Add(Instruction instruction)
        {
            il.InsertAfter(last, instruction);
            last = instruction;
        }
    }

    private MethodReference AdapterFor(MethodName use, TypeDefinition user)
    {
        // Static, so an object that the method belongs to is the first argument, as in a delegate for an extension method.
        var adapter = new MethodDefinition($"<{use.Method.Name}>ForDelegate", MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Void);

        // The type parameters of the code around the use become its own.
        List<GenericParameter> parameters = TypeParameters(use);
        var map = new Parameters([]);
        foreach (GenericParameter parameter in parameters)
        {
            var own = new GenericParameter($"T{map.Map.Count}", adapter) { Attributes = parameter.Attributes & ~GenericParameterAttributes.VarianceMask };
            adapter.GenericParameters.Add(own);
            map.Map.Add(parameter, own);
        }

        foreach (GenericParameter parameter in parameters)
        {
            foreach (GenericParameterConstraint constraint in parameter.Constraints)
            {
                map.Map[parameter].Constraints.Add(new GenericParameterConstraint(Map(constraint.ConstraintType, map)));
            }
        }

        TypeDefinition owner = OwnerFor(use, user);
        MethodReference method = Map(use.Method, map);
        adapter.ReturnType = Map(use.Returned, map);
        if (use.HasTarget)
        {
            TypeReference target = !use.Method.HasThis ? use.Actual(use.Method.Parameters[0].ParameterType)
                : use.Method.DeclaringType.IsValueType ? module.TypeSystem.Object
                : use.Method.DeclaringType;
            adapter.Parameters.Add(new ParameterDefinition("target", ParameterAttributes.None, Map(target, map)));
        }

        foreach (TypeReference type in use.Taken)
        {
            adapter.Parameters.Add(new ParameterDefinition($"arg{adapter.Parameters.Count}", ParameterAttributes.None, Map(type, map)));
        }

        string constraints = string.Join(';', adapter.GenericParameters.Select(p => $"{p.Attributes} {string.Join(',', p.Constraints.Select(c => c.ConstraintType.FullName))}"));
        string key = $"{adapter.FullName}|{owner.FullName}|{method.FullName}|{use.IsVirtualCall}|{(use.Constrained is null ? "" : Map(use.Constrained, map).FullName)}|{constraints}";
        if (!_adapters.TryGetValue(key, out MethodDefinition? existing))
        {
            WriteAdapter(adapter, use, method, map);
            AddAttribute(adapter, "System.Runtime.CompilerServices", "CompilerGeneratedAttribute");
            AddAttribute(adapter, "System.Diagnostics", "DebuggerStepThroughAttribute");
            owner.Methods.Add(adapter);
            _adapters.Add(key, existing = adapter);
        }

        MethodReference reference = Reference(existing, owner == user ? owner.WithOwnParameters : owner == _sharedAdapters ? owner : use.Method.DeclaringType);
        if (parameters.Count == 0)
        {
            return reference;
        }

        var instance = new GenericInstanceMethod(reference);
        parameters.ForEach(instance.GenericArguments.Add);
        return instance;
    }

    private void WriteAdapter(MethodDefinition adapter, MethodName use, MethodReference method, Parameters map)
    {
        ILProcessor il = adapter.Body.GetILProcessor();
        int first = use.HasTarget ? 1 : 0;
        if (use.HasTarget)
        {
            il.Emit(OpCodes.Ldarg_0);
            if (use.Method.HasThis && use.Method.DeclaringType.IsValueType)
            {
                il.Emit(OpCodes.Unbox, method.DeclaringType);
            }
        }

        foreach ((int i, (TypeReference taken, TypeReference expected)) in use.Taken.Zip(use.Expected).Index())
        {
            il.Emit(OpCodes.Ldarg, adapter.Parameters[first + i]);
            Convert(taken, expected);
        }

        if (use.Constrained is not null)
        {
            il.Emit(OpCodes.Constrained, Map(use.Constrained, map));
        }

        il.Emit(use.IsVirtualCall ? OpCodes.Callvirt : OpCodes.Call, method);
        Convert(use.Result, use.Returned);
        il.Emit(OpCodes.Ret);

        // The weaver has the cast done by the runtime library, like all others.
        void Convert(TypeReference type, TypeReference target)
        {
            if (type is GenericParameter && type != target)
            {
                il.Emit(OpCodes.Box, Map(type, map));
            }

            if (NeedsCast(type, target))
            {
                il.Emit(OpCodes.Castclass, Map(target, map));
            }
        }
    }

    /// <summary>
    /// Next to the method, or in a class of the weaver's own if it's one of a library or interface. In the type that uses it
    /// if only that can see everything.
    /// </summary>
    private TypeDefinition OwnerFor(MethodName use, TypeDefinition user)
    {
        TypeDefinition? declaring = use.Method.DeclaringType.TryResolve();
        MethodDefinition? definition = use.Method.TryResolve();
        if (declaring is { IsInterface: false } && declaring.Module == module && Sees(declaring))
        {
            return declaring;
        }

        TypeDefinition shared = _sharedAdapters ?? new TypeDefinition("", "<MultipleInheritance.Delegates>",
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, module.TypeSystem.Object);
        if (!Sees(shared))
        {
            return user;
        }

        if (_sharedAdapters is null)
        {
            module.Types.Add(_sharedAdapters = shared);
        }

        return shared;

        bool Sees(TypeDefinition owner)
        {
            HashSet<TypeDefinition> around = [.. owner.SelfAndOuterTypes];
            return (definition is null or { IsPublic: true } or { IsAssembly: true } or { IsFamilyOrAssembly: true } || around.Contains(definition.DeclaringType))
                && use.Expected.Append(use.Returned).Append(use.Method.DeclaringType).Concat((use.Method as GenericInstanceMethod)?.GenericArguments ?? [])
                    .Concat(use.Constrained is null ? [] : [use.Constrained])
                    .SelectMany(Parts)
                    .SelectMany(t => t.TryResolve()?.SelfAndOuterTypes ?? [])
                    .All(t => !(t.IsNestedPrivate || t.IsNestedFamily || t.IsNestedFamilyAndAssembly) || around.Contains(t.DeclaringType));
        }
    }

    /// <summary>The type parameters that the use mentions, and those that their constraints mention.</summary>
    private static List<GenericParameter> TypeParameters(MethodName use)
    {
        var found = new List<GenericParameter>();
        Add(use.Method.DeclaringType);
        ((use.Method as GenericInstanceMethod)?.GenericArguments ?? []).ToList().ForEach(Add);
        use.Taken.ForEach(Add);
        Add(use.Returned);
        if (use.Constrained is not null)
        {
            Add(use.Constrained);
        }

        for (int i = 0; i < found.Count; i++)
        {
            found[i].Constraints.Select(c => c.ConstraintType).ToList().ForEach(Add);
        }

        return found;

        void Add(TypeReference type) => found.AddRange(Parts(type).OfType<GenericParameter>().Distinct().Except(found).ToList());
    }

    /// <summary>The type and all that it's made of.</summary>
    private static IEnumerable<TypeReference> Parts(TypeReference type) => type switch
    {
        GenericInstanceType generic => generic.GenericArguments.SelectMany(Parts).Prepend(generic.ElementType),
        FunctionPointerType pointer => pointer.Parameters.Select(p => p.ParameterType).Append(pointer.ReturnType).SelectMany(Parts),
        TypeSpecification specification => Parts(specification.ElementType),
        _ => [type],
    };

    private void AddAttribute(ICustomAttributeProvider member, string @namespace, string name)
    {
        var attribute = new TypeReference(@namespace, name, module, module.TypeSystem.CoreLibrary);
        member.CustomAttributes.Add(new CustomAttribute(new MethodReference(".ctor", module.TypeSystem.Void, attribute) { HasThis = true }));
    }
}
