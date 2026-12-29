using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>
/// Has the constructors of a multiple-inheritance class call what the generator wrote for them: the methods that link the
/// embedded bases back to the object, for downcasts, and the one that gives the copy of a record its own bases.
/// </summary>
internal static class BaseRegistration
{
    public static void Rewrite(TypeDefinition type)
    {
        MethodDefinition? copyConstructor = CopyBasesInCopyConstructor(type);
        MethodDefinition? register = type.Methods.FirstOrDefault(m =>
            m.Name == SharedNames.RegisterBasesMethod && !m.IsStatic && m.Parameters.Count == 0 && m.ReturnType.MetadataType == MetadataType.Void);
        if (register is null || type.IsValueType)
        {
            return;
        }

        MethodDefinition? link = type.Methods.FirstOrDefault(m => m.Name == SharedNames.LinkBasesMethod && !m.IsStatic && m.Parameters.Count == 0);
        foreach (MethodDefinition constructor in type.Methods.Where(m => m != copyConstructor && m.IsConstructor && !m.IsStatic && m.HasBody))
        {
            constructor.Body.MakeBranchesLong();
            PassObjectToNewBases(constructor);
            if (link is not null)
            {
                LinkStoredBases(constructor, link);
            }

            RegisterAtEnd(constructor, register);
        }
    }

    /// <summary>C# has no <c>this</c> in a field initializer: <c>Boat __base0 = __NewBase0(null)</c> gets the object here.</summary>
    private static void PassObjectToNewBases(MethodDefinition constructor)
    {
        foreach (Instruction create in constructor.Body.Instructions.Where(i =>
            i is { Operand: MethodReference called, Previous: { } argument } && i.OpCode == OpCodes.Call && argument.OpCode == OpCodes.Ldnull
            && called.Name.StartsWith(SharedNames.NewBasePrefix, StringComparison.Ordinal) && called.DeclaringType.Resolve() == constructor.DeclaringType))
        {
            create.Previous.OpCode = OpCodes.Ldarg_0;
        }
    }

    /// <summary>
    /// Field initializers and the generated constructors store the bases before any code written by hand runs. With the
    /// call right after that, such code already finds the object from a base (<c>(AmphibiousCar)(Boat)this</c>, an event, an override).
    /// </summary>
    private static void LinkStoredBases(MethodDefinition constructor, MethodDefinition link)
    {
        Instruction? stored = constructor.Body.Instructions.LastOrDefault(i =>
            i.OpCode == OpCodes.Stfld && i.Operand is FieldReference field && field.Name.StartsWith(SharedNames.BaseFieldPrefix, StringComparison.Ordinal)
            && field.DeclaringType.Resolve() == constructor.DeclaringType);
        if (stored is not null)
        {
            ILProcessor il = constructor.Body.GetILProcessor();
            Instruction call = il.Create(OpCodes.Call, InsideItsType(link));
            il.InsertAfter(stored, call);
            il.InsertAfter(stored, il.Create(OpCodes.Ldarg_0));
        }
    }

    /// <summary>
    /// Makes the constructor end with a call to the generated <c>__RegisterBases()</c>, which links the embedded bases back
    /// to the object. Hand-written constructors are covered too; a constructor that chains to another one registers twice,
    /// which is harmless.
    /// </summary>
    private static void RegisterAtEnd(MethodDefinition constructor, MethodDefinition register)
    {
        MethodReference target = InsideItsType(register);
        ILProcessor il = constructor.Body.GetILProcessor();
        foreach (Instruction ret in constructor.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList())
        {
            // Reuse the 'ret' instruction object as the first new instruction, so branches and
            // exception-handler boundaries that point at it now run the registration first.
            ret.OpCode = OpCodes.Ldarg_0;
            ret.Operand = null;
            Instruction call = il.Create(OpCodes.Call, target);
            il.InsertAfter(ret, call);
            il.InsertAfter(call, il.Create(OpCodes.Ret));
        }
    }

    /// <summary>
    /// <c>with</c> copies a record with its copy constructor, field by field, so the copy would share its embedded bases
    /// with the original. The generated <c>__CopyBases(original)</c> gives it its own. In a copy constructor of the
    /// compiler this comes last, over the fields it copied. In one written by hand it comes right after the base
    /// class's, so that the rest of the constructor can still change the bases. Returns that constructor: the copied
    /// bases are linked to the new object by <c>__CopyBases</c>, and one that stays shared keeps its owner.
    /// </summary>
    private static MethodDefinition? CopyBasesInCopyConstructor(TypeDefinition type)
    {
        MethodDefinition? copy = type.Methods.FirstOrDefault(m => m.Name == SharedNames.CopyBasesMethod && !m.IsStatic && m.Parameters.Count == 1);
        MethodDefinition? constructor = copy is null || !type.Methods.Any(m => m.Name == "<Clone>$")
            ? null
            : type.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic && m.HasBody
                && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == copy.Parameters[0].ParameterType.FullName);
        if (constructor is null)
        {
            return null;
        }

        ILProcessor il = constructor.Body.GetILProcessor();
        bool synthesized = constructor.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");
        Instruction? baseCall = constructor.Body.Instructions.FirstOrDefault(i =>
            i.OpCode == OpCodes.Call && i.Operand is MethodReference { Name: ".ctor" } called && called.DeclaringType.FullName == type.BaseType.FullName);
        Instruction? at = synthesized ? constructor.Body.Instructions.LastOrDefault(i => i.OpCode == OpCodes.Ret)?.Previous : baseCall;
        if (at is null)
        {
            return null;
        }

        Instruction call = il.Create(OpCodes.Call, InsideItsType(copy!));
        il.InsertAfter(at, call);
        il.InsertAfter(at, il.Create(OpCodes.Ldarg_1));
        il.InsertAfter(at, il.Create(OpCodes.Ldarg_0));
        return constructor;
    }

    /// <summary>The method as code in the same type calls it: <c>Type&lt;T0, T1, …&gt;::Method</c> in a generic type.</summary>
    private static MethodReference InsideItsType(MethodDefinition method) =>
        method.DeclaringType.HasGenericParameters ? method.WithDeclaringType(method.DeclaringType.WithOwnParameters) : method;
}
