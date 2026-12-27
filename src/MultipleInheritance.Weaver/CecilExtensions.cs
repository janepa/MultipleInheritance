using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;

namespace MultipleInheritance.Weaver;

/// <summary>Questions about types that Mono.Cecil doesn't answer itself.</summary>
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

        public bool DerivesFrom(string fullName) => type.SelfAndBaseTypes.Any(t => t.FullName == fullName);

        public bool Implements(string fullName) => type.SelfAndBaseTypes.SelectMany(t => t.Interfaces).Any(i =>
            i.InterfaceType.GetElementType().FullName == fullName || i.InterfaceType.TryResolve()?.Implements(fullName) == true);

        /// <summary>Whether code of another project can name the type, if only to derive from one around it.</summary>
        public bool IsVisibleOutside => type.DeclaringType is { } outer
            ? outer.IsVisibleOutside && (type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly)
            : type.IsPublic;
    }
}
