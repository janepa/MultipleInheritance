using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>What Mono.Cecil can't do itself with types, members and method bodies.</summary>
internal static class CecilExtensions
{
    extension(TypeReference type)
    {
        /// <summary>The definition, or null when its assembly can't be found.</summary>
        public TypeDefinition? TryResolve()
        {
            try
            {
                return type.Resolve();
            }
            catch (AssemblyResolutionException)
            {
                return null;
            }
        }

        /// <summary>With the type arguments of a generic type and method in place of their parameters.</summary>
        public TypeReference Substitute(GenericInstanceType? declaring, GenericInstanceMethod? method = null)
        {
            switch (type)
            {
                case GenericParameter { Type: GenericParameterType.Type } parameter:
                    return declaring is null ? parameter : declaring.GenericArguments[parameter.Position];
                case GenericParameter parameter:
                    return method is null ? parameter : method.GenericArguments[parameter.Position];
                case GenericInstanceType generic:
                    var substituted = new GenericInstanceType(generic.ElementType) { IsValueType = generic.IsValueType };
                    foreach (TypeReference argument in generic.GenericArguments)
                    {
                        substituted.GenericArguments.Add(argument.Substitute(declaring, method));
                    }

                    return substituted;
                case ArrayType { IsVector: true } vector:
                    return new ArrayType(vector.ElementType.Substitute(declaring, method));
                case ArrayType array:
                    return new ArrayType(array.ElementType.Substitute(declaring, method), array.Rank);
                case ByReferenceType reference:
                    return new ByReferenceType(reference.ElementType.Substitute(declaring, method));
                case PointerType pointer:
                    return new PointerType(pointer.ElementType.Substitute(declaring, method));
                case IModifierType modified:
                    return modified.ElementType.Substitute(declaring, method);
                default:
                    return type;
            }
        }

        /// <summary>The full name of the type, with the type arguments of <paramref name="context"/> for that type's parameters.</summary>
        public string SignatureName(TypeReference? context) => type switch
        {
            GenericParameter { Type: GenericParameterType.Type } parameter when context is GenericInstanceType instance => instance.GenericArguments[parameter.Position].SignatureName(null),
            GenericParameter parameter => (parameter.Type == GenericParameterType.Type ? "!" : "!!") + parameter.Position,
            GenericInstanceType generic => $"{generic.ElementType.FullName}<{string.Join(",", generic.GenericArguments.Select(a => a.SignatureName(context)))}>",
            ArrayType array => $"{array.ElementType.SignatureName(context)}[{new string(',', array.Rank - 1)}]",
            ByReferenceType reference => reference.ElementType.SignatureName(context) + "&",
            PointerType pointer => pointer.ElementType.SignatureName(context) + "*",
            IModifierType modified => modified.ElementType.SignatureName(context),
            _ => type.FullName,
        };
    }

    extension(MethodReference method)
    {
        public MethodDefinition? TryResolve()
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

        /// <summary>The same method as a member of <paramref name="declaring"/>, such as its type with type arguments.</summary>
        public MethodReference WithDeclaringType(TypeReference declaring)
        {
            var reference = new MethodReference(method.Name, method.ReturnType, declaring)
            {
                HasThis = method.HasThis,
                ExplicitThis = method.ExplicitThis,
                CallingConvention = method.CallingConvention,
            };
            foreach (GenericParameter parameter in method.GenericParameters)
            {
                reference.GenericParameters.Add(new GenericParameter(parameter.Name, reference));
            }

            foreach (ParameterDefinition parameter in method.Parameters)
            {
                reference.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
            }

            return reference;
        }
    }

    extension(MethodDefinition method)
    {
        /// <summary>Replaces the method's code, and its debug information, by what is written next.</summary>
        public ILProcessor StartNewBody()
        {
            method.Body = new MethodBody(method);
            method.DebugInformation.SequencePoints.Clear();
            method.DebugInformation.Scope = null;
            return method.Body.GetILProcessor();
        }
    }

    extension(FieldReference reference)
    {
        /// <summary>The type of the field in the generic type that it's accessed in.</summary>
        public TypeReference ActualType => reference.FieldType.Substitute(reference.DeclaringType as GenericInstanceType);
    }

    extension(TypeDefinition type)
    {
        /// <summary>The type as its own code refers to it: with its type parameters as type arguments.</summary>
        public TypeReference WithOwnParameters
        {
            get
            {
                if (!type.HasGenericParameters)
                {
                    return type;
                }

                var generic = new GenericInstanceType(type) { IsValueType = type.IsValueType };
                foreach (GenericParameter parameter in type.GenericParameters)
                {
                    generic.GenericArguments.Add(parameter);
                }

                return generic;
            }
        }

        /// <summary>The type and the ones around it.</summary>
        public IEnumerable<TypeDefinition> SelfAndOuterTypes
        {
            get
            {
                for (TypeDefinition? current = type; current is not null; current = current.DeclaringType)
                {
                    yield return current;
                }
            }
        }

        public IEnumerable<TypeDefinition> SelfAndBaseTypes
        {
            get
            {
                for (TypeDefinition? current = type; current is not null; current = current.BaseType?.TryResolve())
                {
                    yield return current;
                }
            }
        }

        /// <summary>The interfaces and the base class that the type itself names.</summary>
        public IEnumerable<TypeReference> DirectBaseTypes =>
            type.Interfaces.Select(i => i.InterfaceType).Concat(type.BaseType is null ? [] : [type.BaseType]);

        public bool DerivesFrom(string fullName) => type.SelfAndBaseTypes.Any(t => t.FullName == fullName);

        public bool Implements(string fullName) => type.SelfAndBaseTypes.SelectMany(t => t.Interfaces).Any(i =>
            i.InterfaceType.GetElementType().FullName == fullName || i.InterfaceType.TryResolve()?.Implements(fullName) == true);

        /// <summary>Whether code of another project can name the type, if only to derive from one around it.</summary>
        public bool IsVisibleOutside => type.DeclaringType is { } outer
            ? outer.IsVisibleOutside && (type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly)
            : type.IsPublic;
    }

    extension(MethodBody body)
    {
        /// <summary>A short branch reaches 127 bytes; one over code that is inserted may have to reach further.</summary>
        public void MakeBranchesLong()
        {
            foreach (Instruction branch in body.Instructions.Where(i => i.OpCode.OperandType == OperandType.ShortInlineBrTarget))
            {
                branch.OpCode = LongBranch(branch.OpCode.Code);
            }
        }
    }

    private static OpCode LongBranch(Code code) => code switch
    {
        Code.Br_S => OpCodes.Br,
        Code.Brfalse_S => OpCodes.Brfalse,
        Code.Brtrue_S => OpCodes.Brtrue,
        Code.Beq_S => OpCodes.Beq,
        Code.Bge_S => OpCodes.Bge,
        Code.Bgt_S => OpCodes.Bgt,
        Code.Ble_S => OpCodes.Ble,
        Code.Blt_S => OpCodes.Blt,
        Code.Bne_Un_S => OpCodes.Bne_Un,
        Code.Bge_Un_S => OpCodes.Bge_Un,
        Code.Bgt_Un_S => OpCodes.Bgt_Un,
        Code.Ble_Un_S => OpCodes.Ble_Un,
        Code.Blt_Un_S => OpCodes.Blt_Un,
        Code.Leave_S => OpCodes.Leave,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "not a short branch"),
    };
}
