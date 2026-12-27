using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>
/// A <c>T</c> with <c>where T : Boat</c> also has the interfaces of <c>Boat</c>, and code can rely on that:
/// <c>Trip(boat)</c>, where <c>void Trip&lt;T&gt;(T item) where T : IMovable</c>. A copy has no <c>Boat</c> in its constraints, so
/// .NET would refuse it there. This adds the interfaces that a copy needs.
/// </summary>
internal sealed partial class GenericCopies
{
    /// <summary>A type argument, for the type parameter of a type or method.</summary>
    /// <param name="Constraint">Gives a constraint of that parameter with the type arguments in it.</param>
    private sealed record TypeArgument(GenericParameter Parameter, TypeReference Type, Func<TypeReference, TypeReference> Constraint, MethodDefinition? User, IMemberDefinition? Copy, Instruction? Instruction);

    private bool _usesLibraryCopies;

    private void KeepInterfaces()
    {
        if (_loose.Count == 0 && !_usesLibraryCopies)
        {
            return;
        }

        List<TypeArgument> arguments = [.. TypeArguments()];
        List<TypeArgument> loose = [.. arguments.Where(a => a.Type is GenericParameter own && IsLoose(own))];
        for (bool found = true; found;)
        {
            // What one copy needs, those that use it need as well.
            found = false;
            foreach (TypeArgument argument in loose)
            {
                foreach (TypeReference @interface in Missing(argument))
                {
                    found = true;
                    AddConstraint((GenericParameter)argument.Type, @interface);
                }
            }
        }

        foreach (TypeArgument argument in arguments.Where(a => a.Type is not (GenericParameter or ArrayType) && IsInCopy(a.Parameter)))
        {
            if (Missing(argument).FirstOrDefault() is { } @interface)
            {
                In(argument.User, argument.Copy, () => Fail(
                    $"'{Display(argument.Type)}' doesn't implement '{Display(@interface)}', which '{NameOf(argument.Parameter.Owner)}' needs. Its embedded base does, but '{Display(argument.Type)}' doesn't inherit that interface",
                    argument.Instruction));
            }
        }
    }

    private static string NameOf(IGenericParameterProvider copy) =>
        (copy is MethodDefinition method ? Display(method) : Display((TypeReference)copy)).Replace(Suffix, "");

    private static bool IsInCopy(GenericParameter parameter) => parameter.Owner switch
    {
        TypeDefinition type => CopyThatContains(type) is not null,
        MethodDefinition method => CopyThatContains(method) is not null,
        _ => false,
    };

    /// <summary>The interfaces in the constraints that the type argument doesn't have.</summary>
    private static List<TypeReference> Missing(TypeArgument argument) => [.. argument.Parameter.Constraints
        .Where(c => c.ConstraintType.TryResolve() is { IsInterface: true })
        .Select(c => argument.Constraint(c.ConstraintType))
        .Where(i => argument.Type is GenericParameter own ? !own.Constraints.Any(c => Has(c.ConstraintType, i)) : !Has(argument.Type, i))];

    private static bool Has(TypeReference type, TypeReference @interface) => type.FullName == @interface.FullName
        || type.TryResolve() is not { } definition
        || definition.Interfaces.Select(i => i.InterfaceType).Concat(definition.BaseType is null ? [] : [definition.BaseType])
            .Any(t => Has(t.Substitute(type as GenericInstanceType), @interface));

    private void AddConstraint(GenericParameter parameter, TypeReference @interface)
    {
        parameter.Constraints.Add(new GenericParameterConstraint(@interface));
        if (parameter.Owner is not MethodDefinition { IsVirtual: true } method || !_originals.TryGetValue(method, out MethodDefinition? original))
        {
            return;
        }

        // An override has the same constraints.
        foreach (MethodDefinition other in SameVirtualMethod(original).Select(m => _methods.GetValueOrDefault(m)).OfType<MethodDefinition>())
        {
            var own = new GenericInstanceMethod(other);
            other.GenericParameters.ToList().ForEach(own.GenericArguments.Add);
            TypeReference same = @interface.Substitute(null, own);
            GenericParameter there = other.GenericParameters[parameter.Position];
            if (there.Constraints.All(c => c.ConstraintType.FullName != same.FullName))
            {
                there.Constraints.Add(new GenericParameterConstraint(same));
            }
        }

        if (CopyInLibrary(original) is not null)
        {
            In(original, CopyThatContains(method), () => Fail($"'{Display(original)}' overrides a method of a library, and needs '{parameter.Name}' to implement '{Display(@interface)}'. Add that to the constraints in the library"));
        }
    }

    // ------------------------------------------------------------------ all type arguments

    private IEnumerable<TypeArgument> TypeArguments()
    {
        foreach (TypeDefinition type in module.GetTypes().ToList())
        {
            IMemberDefinition? copy = CopyThatContains(type);
            IEnumerable<TypeReference> mentioned = type.Interfaces.Select(i => i.InterfaceType).Concat(type.Fields.Select(f => f.FieldType)).Concat(type.BaseType is null ? [] : [type.BaseType]);
            foreach (TypeArgument argument in mentioned.SelectMany(t => Of(t, null, copy, null)))
            {
                yield return argument;
            }

            foreach (MethodDefinition method in type.Methods)
            {
                IMemberDefinition? part = CopyThatContains(method);
                IEnumerable<TypeReference> signature = method.Parameters.Select(p => p.ParameterType).Append(method.ReturnType)
                    .Concat(method.HasBody ? method.Body.Variables.Select(v => v.VariableType) : []);
                foreach (TypeArgument argument in signature.SelectMany(t => Of(t, method, part, null)))
                {
                    yield return argument;
                }

                foreach (Instruction instruction in method.HasBody ? method.Body.Instructions : [])
                {
                    IEnumerable<TypeArgument> arguments = instruction.Operand switch
                    {
                        TypeReference operand => Of(operand, method, part, instruction),
                        MethodReference operand => OfMethod(operand, method, part, instruction),
                        FieldReference operand => Of(operand.DeclaringType, method, part, instruction),
                        _ => [],
                    };
                    foreach (TypeArgument argument in arguments)
                    {
                        yield return argument;
                    }
                }
            }
        }

        IEnumerable<TypeArgument> Of(TypeReference mentioned, MethodDefinition? user, IMemberDefinition? copy, Instruction? instruction)
        {
            foreach (GenericInstanceType generic in Instances(mentioned))
            {
                if (generic.TryResolve() is { } definition)
                {
                    foreach ((GenericParameter parameter, TypeReference argument) in definition.GenericParameters.Zip(generic.GenericArguments))
                    {
                        yield return new TypeArgument(parameter, argument, c => Import(c, generic).Substitute(generic), user, copy, instruction);
                    }
                }
            }
        }

        IEnumerable<TypeArgument> OfMethod(MethodReference called, MethodDefinition user, IMemberDefinition? copy, Instruction instruction)
        {
            foreach (TypeArgument argument in Of(called.DeclaringType, user, copy, instruction))
            {
                yield return argument;
            }

            if (called is GenericInstanceMethod generic)
            {
                foreach (TypeArgument argument in generic.GenericArguments.SelectMany(a => Of(a, user, copy, instruction)))
                {
                    yield return argument;
                }

                if (generic.TryResolve() is { } definition)
                {
                    foreach ((GenericParameter parameter, TypeReference argument) in definition.GenericParameters.Zip(generic.GenericArguments))
                    {
                        yield return new TypeArgument(parameter, argument, c => Import(c, generic.ElementMethod).Substitute(generic.DeclaringType as GenericInstanceType, generic), user, copy, instruction);
                    }
                }
            }
        }

        TypeReference Import(TypeReference constraint, IGenericParameterProvider user) =>
            constraint.Module == module ? constraint : module.ImportReference(constraint, user);
    }

    private static IEnumerable<GenericInstanceType> Instances(TypeReference type) => type switch
    {
        GenericInstanceType generic => generic.GenericArguments.SelectMany(Instances).Prepend(generic),
        FunctionPointerType pointer => pointer.Parameters.Select(p => p.ParameterType).Append(pointer.ReturnType).SelectMany(Instances),
        TypeSpecification specification => Instances(specification.ElementType),
        _ => [],
    };
}
