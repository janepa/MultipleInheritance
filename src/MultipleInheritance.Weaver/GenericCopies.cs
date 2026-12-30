using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>
/// Makes <c>Repair(amphibian)</c> work, where <c>void Repair&lt;T&gt;(T boat) where T : Boat</c> and an <c>AmphibiousCar</c> only
/// embeds a <c>Boat</c>. .NET checks the constraint itself, so the call goes to a hidden copy of the method,
/// <c>Repair__Embedded&lt;T&gt;(T boat) where T : class</c>, that gets the <c>Boat</c> with a cast wherever the original relies on
/// the constraint. The same for generic types.
/// </summary>
/// <remarks>
/// The original keeps its constraint, and code that uses it with real boats doesn't change. A library also gets copies of
/// what other projects can call, since they can't add anything to it.
/// </remarks>
internal sealed partial class GenericCopies(ModuleDefinition module)
{
    /// <summary>
    /// The copy of a type, as part of the copy of the root, which is the type itself or one that it's nested in: with
    /// <c>Dock&lt;T&gt;.Berth&lt;U&gt;</c>, a <c>Dock&lt;Boat&gt;.Berth&lt;AmphibiousCar&gt;</c> is a copy inside the original <c>Dock</c>.
    /// </summary>
    private readonly Dictionary<(TypeDefinition Root, TypeDefinition Type), TypeDefinition> _types = [];

    /// <summary>The methods of a copied type, which have the names and constraints of the originals.</summary>
    private readonly Dictionary<(TypeDefinition Copy, MethodDefinition Method), MethodDefinition> _members = [];

    /// <summary>The copy of a generic method, next to it.</summary>
    private readonly Dictionary<MethodDefinition, MethodDefinition> _methods = [];
    private readonly Dictionary<MethodDefinition, MethodDefinition> _originals = [];

    /// <summary>The type parameters of copies whose arguments may only embed the class of the original's constraint: that class.</summary>
    private readonly Dictionary<GenericParameter, TypeReference?> _loose = [];

    /// <summary>What is left to copy: method bodies, once every signature exists.</summary>
    private readonly Queue<Action> _work = new();

    private readonly List<WeavingProblem> _problems = [];

    /// <summary>The copies that this project calls. The others are only there for other projects.</summary>
    private readonly HashSet<IMemberDefinition> _needed = [];

    /// <summary>Copies for other projects that can't work, and which copies use which.</summary>
    private readonly HashSet<IMemberDefinition> _broken = [];
    private readonly HashSet<(IMemberDefinition User, IMemberDefinition Used)> _uses = [];

    private bool _forOthers;

    // Where the problem is that comes next.
    private MethodDefinition? _method;
    private Instruction? _instruction;
    private IMemberDefinition? _copy;

    public IReadOnlyList<WeavingProblem> Problems => _problems;

    /// <summary>Whether the assembly has copies that other projects can use.</summary>
    public bool HasCopiesForOthers { get; private set; }

    public void Run()
    {
        List<TypeDefinition> types = [.. module.GetTypes()];
        RedirectReferences(types);
        Finish();
        WarnAboutOpenTypes(types);

        _forOthers = true;
        CopyOverridesOfLibraries(types);
        if (module.Assembly?.CustomAttributes.Any(IsGenericsMark) == true)
        {
            CopyVisible(types);
        }

        Finish();
        KeepInterfaces();

        // The compiler takes a list as a list of the base without a word, so every method that has one is checked.
        foreach (MethodDefinition method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody).ToList())
        {
            if (MentionsCollections(method))
            {
                In(method, CopyThatContains(method), () => new Conversions(this, method, ofCollections: true).Insert());
            }
        }

        RemoveBroken();
        AdaptMethodNames();
        HasCopiesForOthers = _types.Values.Concat<IMemberDefinition>(_methods.Values).Any(c =>
            c is MethodDefinition method ? IsVisibleOutside(method) : ((TypeDefinition)c).IsVisibleOutside);
    }

    private static bool IsGenericsMark(CustomAttribute attribute) =>
        attribute.AttributeType.Name == "AssemblyMetadataAttribute" && attribute.ConstructorArguments is [{ Value: SharedNames.GenericsMetadataKey }, ..];

    private static bool IsVisibleOutside(MethodDefinition method) =>
        method.DeclaringType.IsVisibleOutside && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);

    private void Finish()
    {
        while (_work.TryDequeue(out Action? next))
        {
            next();
        }
    }

    /// <summary>Whatever the project itself uses with a type that needs a copy. Creates those copies.</summary>
    private void RedirectReferences(List<TypeDefinition> types)
    {
        // All of them first: whether a call needs a copy depends on the constraints of what it calls.
        foreach (TypeDefinition type in types)
        {
            foreach (GenericParameterConstraint constraint in type.GenericParameters.Concat(type.Methods.SelectMany(m => m.GenericParameters)).SelectMany(p => p.Constraints))
            {
                constraint.ConstraintType = Map(constraint.ConstraintType);
            }
        }

        foreach (TypeDefinition type in types)
        {
            type.BaseType = type.BaseType is null ? null : Map(type.BaseType);
            foreach (InterfaceImplementation implementation in type.Interfaces)
            {
                implementation.InterfaceType = Map(implementation.InterfaceType);
            }

            foreach (FieldDefinition field in type.Fields)
            {
                field.FieldType = Map(field.FieldType);
                RedirectAttributes(field);
            }

            foreach (PropertyDefinition property in type.Properties)
            {
                property.PropertyType = Map(property.PropertyType);
                RedirectAttributes(property);
            }

            foreach (EventDefinition @event in type.Events)
            {
                @event.EventType = Map(@event.EventType);
                RedirectAttributes(@event);
            }

            foreach (MethodDefinition method in type.Methods.ToList())
            {
                In(method, copy: null, () => RedirectReferences(method));
            }

            RedirectAttributes(type);
        }

        if (module.Assembly is { } assembly)
        {
            RedirectAttributes(assembly);
        }
    }

    private void RedirectReferences(MethodDefinition method)
    {
        RedirectAttributes(method);
        RedirectAttributes(method.MethodReturnType);
        method.ReturnType = Map(method.ReturnType);
        foreach (ParameterDefinition parameter in method.Parameters)
        {
            parameter.ParameterType = Map(parameter.ParameterType);
            RedirectAttributes(parameter);
        }

        // 'int IComparable<Harbor<AmphibiousCar>>.CompareTo(…)'
        for (int i = 0; i < method.Overrides.Count; i++)
        {
            method.Overrides[i] = Map(method.Overrides[i], NoParameters);
        }

        if (!method.HasBody)
        {
            return;
        }

        foreach (VariableDefinition variable in method.Body.Variables)
        {
            variable.VariableType = Map(variable.VariableType);
        }

        foreach (Instruction instruction in method.Body.Instructions)
        {
            _instruction = instruction;
            instruction.Operand = MapOperand(instruction.Operand, NoParameters);
        }

        foreach (ExceptionHandler handler in method.Body.ExceptionHandlers.Where(h => h.CatchType is not null))
        {
            _instruction = handler.HandlerStart;
            handler.CatchType = Map(handler.CatchType);
        }
    }

    /// <summary><c>[Uses(typeof(Harbor&lt;AmphibiousCar&gt;))]</c> and <c>[Uses&lt;Harbor&lt;AmphibiousCar&gt;&gt;]</c>, such as <c>[Inherits&lt;…&gt;]</c>.</summary>
    private void RedirectAttributes(ICustomAttributeProvider provider)
    {
        if (provider.HasCustomAttributes)
        {
            provider.CustomAttributes.ToList().ForEach(Redirect);
        }
    }

    private void Redirect(CustomAttribute attribute)
    {
        if (attribute.HasConstructorArguments || attribute.HasFields || attribute.HasProperties)
        {
            for (int i = 0; i < attribute.ConstructorArguments.Count; i++)
            {
                attribute.ConstructorArguments[i] = Of(attribute.ConstructorArguments[i]);
            }

            foreach (IList<CustomAttributeNamedArgument> named in new[] { attribute.Fields, attribute.Properties })
            {
                for (int i = 0; i < named.Count; i++)
                {
                    named[i] = new CustomAttributeNamedArgument(named[i].Name, Of(named[i].Argument));
                }
            }
        }

        attribute.Constructor = Map(attribute.Constructor, NoParameters);

        CustomAttributeArgument Of(CustomAttributeArgument argument) => argument.Value switch
        {
            TypeReference type => new(argument.Type, Map(type)),
            CustomAttributeArgument inObject => new(argument.Type, Of(inObject)),
            CustomAttributeArgument[] array => new(argument.Type, array.Select(Of).ToArray()),
            _ => argument,
        };
    }

    /// <summary>
    /// <c>typeof(Harbor&lt;&gt;)</c> is the original: a dependency injection container that is told about it, or a comparison
    /// with <c>GetGenericTypeDefinition()</c>, doesn't know the copy that <c>Harbor&lt;AmphibiousCar&gt;</c> is.
    /// </summary>
    private void WarnAboutOpenTypes(List<TypeDefinition> types)
    {
        foreach (MethodDefinition method in types.SelectMany(t => t.Methods).Where(m => m.HasBody))
        {
            foreach (Instruction instruction in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldtoken))
            {
                if (instruction.Operand is TypeReference { HasGenericParameters: true } open && open.TryResolve() is { } definition && _types.Keys.Any(k => k.Type == definition))
                {
                    string name = Display(definition);
                    TypeReference? used = definition.GenericParameters.Select(UsedWith).FirstOrDefault(t => t is not null);
                    string example = used is null ? $"some types '{name}'" : $"'{name}<{Display(used)}>'";
                    _problems.Add(WeavingProblem.At(method, instruction, "MIW010", isError: false,
                        $"'typeof({name}<>)' isn't the definition of {example}: .NET doesn't allow that type, so at run time it's made from a hidden copy of '{name}'"));
                }
            }
        }
    }

    /// <summary>A library that calls its own virtual method with an embedded base has to find the overrides in this project.</summary>
    private void CopyOverridesOfLibraries(List<TypeDefinition> types)
    {
        foreach (MethodDefinition method in types.SelectMany(t => t.Methods).Where(m => m is { IsVirtual: true, HasGenericParameters: true }).ToList())
        {
            if (CopyInLibrary(method) is not null)
            {
                CopyMethod(method);
            }
        }
    }

    private void CopyVisible(List<TypeDefinition> types)
    {
        bool hasFriends = module.Assembly.CustomAttributes.Any(a => a.AttributeType.Name == "InternalsVisibleToAttribute");
        foreach (TypeDefinition type in types.Where(t => t.IsVisibleOutside || hasFriends && !t.Name.StartsWith('<')))
        {
            // A nested type repeats the type parameters of the types around it.
            if (type.GenericParameters.Skip(type.DeclaringType?.GenericParameters.Count ?? 0).Any(HasClass))
            {
                CopyType(type);
            }
        }

        foreach (MethodDefinition method in types.SelectMany(t => t.Methods).ToList())
        {
            if (method.GenericParameters.Any(HasClass)
                && (IsVisibleOutside(method) || hasFriends && !method.IsPrivate && !method.Name.StartsWith('<')))
            {
                CopyMethod(method);
                foreach (MethodDefinition member in _members.Where(m => m.Key.Method == method).Select(m => m.Value).ToList())
                {
                    CopyMethod(member);
                }
            }
        }
    }

    /// <summary>A copy that can't work, or that uses one, is left out: for other projects it's as if the library had none.</summary>
    private void RemoveBroken()
    {
        for (bool found = true; found;)
        {
            found = false;
            foreach ((IMemberDefinition user, IMemberDefinition used) in _uses)
            {
                found |= _broken.Contains(used) && _broken.Add(user);
            }
        }

        foreach (IMemberDefinition copy in _broken)
        {
            if (copy is TypeDefinition type)
            {
                (type.DeclaringType?.NestedTypes ?? module.Types).Remove(type);
                foreach (var part in _types.Where(t => CopyThatContains(t.Value) == type).Select(t => t.Key).ToList())
                {
                    _types.Remove(part);
                }
            }
            else if (copy is MethodDefinition method)
            {
                MethodDefinition original = _originals[method];
                if (CopyInLibrary(original) is not null)
                {
                    // Without an override, the library would run its own method instead.
                    ThrowNotSupported(method, $"'{Display(original)}' can't take a type for a base that it embeds.");
                    continue;
                }

                method.DeclaringType.Methods.Remove(method);
                _methods.Remove(original);
            }
        }
    }

    // ------------------------------------------------------------------ problems

    /// <summary>Has problems reported for the method, or for the copy.</summary>
    private void In(MethodDefinition? method, IMemberDefinition? copy, Action action)
    {
        (MethodDefinition?, Instruction?, IMemberDefinition?) before = (_method, _instruction, _copy);
        (_method, _instruction, _copy) = (method, null, copy);
        action();
        (_method, _instruction, _copy) = before;
    }

    /// <summary>An error where this project needs the code; otherwise other projects can't use the copy.</summary>
    public void Fail(string message, Instruction? instruction = null)
    {
        if (_copy is not null && !_needed.Contains(_copy))
        {
            _broken.Add(_copy);
            return;
        }

        WeavingProblem problem = WeavingProblem.At(_method, instruction ?? _instruction, "MIW009", isError: true, message);
        if (!_problems.Contains(problem))
        {
            _problems.Add(problem);
        }
    }

    /// <summary>The body of the original relies on the constraint in a way that a cast can't replace.</summary>
    public void FailInCopy(TypeReference type, Instruction instruction, string reason)
    {
        GenericParameter? parameter = FindLoose(type);
        string name = parameter?.Name ?? Display(type);
        string required = parameter is not null && _loose[parameter] is { } @class ? Display(@class) : "the class of its constraint";
        string used = parameter is not null && UsedWith(parameter) is { } argument ? $"'{Display(argument)}'" : "a class";
        Fail($"{reason}. That only works if '{name}' derives from '{required}', but the program uses it with {used}, which only embeds it. Use this code with '{required}' instead, or change this line", instruction);

        GenericParameter? FindLoose(TypeReference type) => type switch
        {
            GenericParameter own => IsLoose(own) ? own : null,
            GenericInstanceType generic => generic.GenericArguments.Select(FindLoose).FirstOrDefault(p => p is not null),
            TypeSpecification specification => FindLoose(specification.ElementType),
            _ => null,
        };
    }

    /// <summary>For the type parameters of originals, the first argument that needed a copy, to name in problems.</summary>
    private readonly Dictionary<GenericParameter, TypeReference> _usedWith = [];

    /// <summary>For the type parameters of copies. An original can be a copy too.</summary>
    private readonly Dictionary<GenericParameter, GenericParameter> _originalParameters = [];

    private (GenericParameter? Parameter, TypeReference? Argument) _lastEmbedding;

    /// <summary>
    /// The argument of the type parameter, or else of one that gets the same: the original's, the one that a nested type
    /// repeats from the type around it, or the <c>T</c> of <c>U : T</c>.
    /// </summary>
    private TypeReference? UsedWith(GenericParameter parameter)
    {
        if (_usedWith.TryGetValue(parameter, out TypeReference? used))
        {
            return used;
        }

        GenericParameter? original = _originalParameters.GetValueOrDefault(parameter);
        GenericParameter? outer = (parameter.Owner as TypeDefinition)?.DeclaringType?.GenericParameters.ElementAtOrDefault(parameter.Position);
        return parameter.Constraints.Select(c => c.ConstraintType).Prepend(outer).Prepend(original).OfType<GenericParameter>()
            .Select(UsedWith).FirstOrDefault(t => t is not null);
    }

    /// <summary>The copy that <paramref name="member"/> is, or is a part of.</summary>
    private static IMemberDefinition? CopyThatContains(IMemberDefinition member)
    {
        for (TypeDefinition? type = member as TypeDefinition ?? member.DeclaringType; type is not null; type = type.DeclaringType)
        {
            if (type.Name.Split('`')[0].EndsWith(SharedNames.CopySuffix, StringComparison.Ordinal))
            {
                return type;
            }
        }

        return member.Name.EndsWith(SharedNames.CopySuffix, StringComparison.Ordinal) ? member : null;
    }

    private T Use<T>(T copy)
        where T : IMemberDefinition
    {
        if (_copy is not null && CopyThatContains(copy) is { } used)
        {
            _uses.Add((_copy, used));
        }

        return copy;
    }

    public static string Display(TypeReference type) => type switch
    {
        GenericInstanceType generic => $"{Display(generic.ElementType)}<{string.Join(", ", generic.GenericArguments.Select(Display))}>",
        ArrayType array => Display(array.ElementType) + "[]",
        ByReferenceType reference => Display(reference.ElementType),
        _ => type.Name.Split('`')[0],
    };

    private static string Display(MethodDefinition method) => $"{Display(method.DeclaringType)}.{method.Name}<{string.Join(", ", method.GenericParameters.Select(p => p.Name))}>";
}
