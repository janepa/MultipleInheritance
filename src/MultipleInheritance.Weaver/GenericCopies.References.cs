using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>Which types and methods are used with a type that needs a copy, and the references to the copies.</summary>
internal sealed partial class GenericCopies
{
    /// <summary>The type parameters of an original, and those of its copy.</summary>
    private sealed record Parameters(Dictionary<GenericParameter, GenericParameter> Map);

    private static readonly Parameters NoParameters = new([]);

    // ------------------------------------------------------------------ constraints

    /// <summary>Whether a constraint asks for a class: the only kind that an embedded base doesn't meet for .NET.</summary>
    private bool HasClass(GenericParameter parameter) => ClassOf(parameter) is not null;

    /// <summary>
    /// The class that a type parameter is constrained to, also through another one (<c>where T : U where U : Boat</c>), which
    /// may be of a copy that no longer says so.
    /// </summary>
    private TypeReference? ClassOf(GenericParameter parameter) => parameter.Constraints
        .Select(c => c.ConstraintType is GenericParameter other ? _loose.GetValueOrDefault(other) ?? ClassOf(other) : IsClass(c.ConstraintType) ? c.ConstraintType : null)
        .FirstOrDefault(c => c is not null);

    public static bool IsClass(TypeReference type) =>
        type is not GenericParameter && type.TryResolve() is { IsInterface: false, IsValueType: false } definition
        && definition.FullName is not ("System.Object" or "System.ValueType" or "System.Enum" or "System.Delegate" or "System.MulticastDelegate");

    /// <summary>Whether .NET would refuse the type argument. The compiler accepted it, so it embeds the class.</summary>
    private bool OnlyEmbeds(GenericParameter parameter, TypeReference argument, Func<GenericParameter, TypeReference?> argumentOf)
    {
        if (!HasClass(parameter))
        {
            return false;
        }

        if (argument is GenericParameter own)
        {
            if (_loose.ContainsKey(own))
            {
                return true;
            }

            // 'where T : Barge', which embeds a Boat itself.
            if (ClassOf(own) is not { } @class)
            {
                return false;
            }

            argument = @class;
        }

        if (argument is ArrayType || argument.TryResolve() is not { } definition)
        {
            return false;
        }

        return parameter.Constraints.Select(c => c.ConstraintType is GenericParameter other ? argumentOf(other) : c.ConstraintType).Any(required => required switch
        {
            null => false,
            GenericParameter other => _loose.ContainsKey(other),
            _ => IsClass(required) && !definition.DerivesFrom(required.GetElementType().FullName),
        });
    }

    private bool NeedsCopy(TypeDefinition type, IList<TypeReference> arguments) =>
        NeedsCopy(type.GenericParameters, p => p.Position < arguments.Count ? arguments[p.Position] : null);

    private bool NeedsCopy(MethodDefinition method, IList<TypeReference> arguments, TypeReference declaring) =>
        NeedsCopy(method.GenericParameters, p => p.Type == GenericParameterType.Method
            ? arguments[p.Position]
            : (declaring as GenericInstanceType)?.GenericArguments[p.Position]);

    /// <summary>Also remembers the arguments, to name them in problems.</summary>
    private bool NeedsCopy(IEnumerable<GenericParameter> parameters, Func<GenericParameter, TypeReference?> argumentOf)
    {
        List<GenericParameter> embedding = [.. parameters.Where(p => argumentOf(p) is { } argument && OnlyEmbeds(p, argument, argumentOf))];
        foreach (GenericParameter parameter in embedding)
        {
            TypeReference? used = argumentOf(parameter) is not GenericParameter own ? argumentOf(parameter)
                : IsLoose(own) ? UsedWith(own)
                : ClassOf(own);
            if (used is not null && !_forOthers)
            {
                _usedWith.TryAdd(parameter, used);
            }

            _lastEmbedding = (parameter, used);
        }

        return embedding.Count > 0;
    }

    public bool IsLoose(GenericParameter parameter) => _loose.ContainsKey(parameter);

    public bool MentionsLoose(TypeReference? type) => type switch
    {
        GenericParameter parameter => IsLoose(parameter),
        GenericInstanceType generic => generic.GenericArguments.Any(MentionsLoose),
        TypeSpecification specification => MentionsLoose(specification.ElementType),
        _ => false,
    };

    public TypeReference? ClassOfLoose(GenericParameter parameter) => _loose[parameter];

    // ------------------------------------------------------------------ lists and delegates

    private readonly Dictionary<string, bool> _embeds = [];

    /// <summary>Whether the type, or one of its type arguments, has embedded bases.</summary>
    public bool Embeds(TypeReference type)
    {
        switch (type)
        {
            case GenericParameter parameter:
                // Not its type arguments: 'where T : Node<T>'.
                return ClassOf(parameter) is { } @class && Embeds(@class.GetElementType());
            case FunctionPointerType:
                return false;
            case GenericInstanceType generic when generic.GenericArguments.Any(Embeds):
                return true;
            case TypeSpecification specification:
                return Embeds(specification.ElementType);
        }

        if (!_embeds.TryGetValue(type.FullName, out bool embeds))
        {
            embeds = type.TryResolve()?.Implements("MultipleInheritance.IMultipleInheritance") == true;
            _embeds.Add(type.FullName, embeds);
        }

        return embeds;
    }

    /// <summary>Whether the runtime library can make the type out of the same one of other type arguments.</summary>
    public static bool IsView(TypeReference type) => type is GenericInstanceType { ElementType: var definition }
        && (definition.Namespace == GenericViews.Namespace && GenericViews.Includes(definition.Name.Split('`')[0])
            || definition.TryResolve()?.BaseType?.FullName == "System.MulticastDelegate");

    /// <summary>A list, array or delegate of a type that has embedded bases.</summary>
    public bool IsCollectionOfEmbedding(TypeReference? type) => type switch
    {
        ArrayType array => Embeds(array.ElementType),
        GenericInstanceType generic => generic.GenericArguments.Any(Embeds),
        IModifierType modified => IsCollectionOfEmbedding(modified.ElementType),
        null or TypeSpecification or GenericParameter => false,
        // 'class Fleet : List<AmphibiousCar>'
        _ => type.TryResolve() is { } definition
            && (definition.BaseType is GenericInstanceType baseType && IsCollectionOfEmbedding(baseType)
                || definition.Interfaces.Any(i => IsView(i.InterfaceType) && IsCollectionOfEmbedding(i.InterfaceType))),
    };

    private bool MentionsCollections(MethodDefinition method) =>
        IsCollectionOfEmbedding(method.ReturnType)
        || method.Parameters.Any(p => IsCollectionOfEmbedding(p.ParameterType))
        || method.Body.Variables.Any(v => IsCollectionOfEmbedding(v.VariableType))
        || method.Body.Instructions.Any(i => i.Operand switch
        {
            FieldReference field => IsCollectionOfEmbedding(field.FieldType) || IsCollectionOfEmbedding(field.DeclaringType),
            // The name of an extension method.
            MethodReference { HasThis: false, Parameters.Count: > 0 } when i.OpCode == OpCodes.Ldftn && i.Previous?.OpCode != OpCodes.Ldnull => true,
            GenericInstanceMethod generic => generic.GenericArguments.Any(Embeds),
            MethodReference called => IsCollectionOfEmbedding(called.ReturnType) || IsCollectionOfEmbedding(called.DeclaringType)
                || called.Parameters.Any(p => IsCollectionOfEmbedding(p.ParameterType)),
            TypeReference type => i.OpCode.Code is Code.Newarr or Code.Castclass or Code.Isinst && Embeds(type),
            _ => false,
        });

    // ------------------------------------------------------------------ references

    private TypeReference Map(TypeReference type) => Map(type, NoParameters);

    private object? MapOperand(object? operand, Parameters parameters) => operand switch
    {
        TypeReference type => Map(type, parameters),
        MethodReference method => Map(method, parameters),
        FieldReference field => Map(field, parameters),
        CallSite site => Map(site, parameters),
        _ => operand,
    };

    /// <summary>The signature of a function pointer that is called.</summary>
    private CallSite Map(CallSite site, Parameters parameters)
    {
        var mapped = new CallSite(Map(site.ReturnType, parameters)) { HasThis = site.HasThis, ExplicitThis = site.ExplicitThis, CallingConvention = site.CallingConvention };
        foreach (ParameterDefinition parameter in site.Parameters)
        {
            mapped.Parameters.Add(new ParameterDefinition(parameter.Name, parameter.Attributes, Map(parameter.ParameterType, parameters)));
        }

        return mapped;
    }

    private TypeReference Map(TypeReference type, Parameters parameters)
    {
        switch (type)
        {
            case GenericParameter parameter:
                return parameters.Map.TryGetValue(parameter, out GenericParameter? copy) ? copy : parameter;
            case GenericInstanceType generic:
                List<TypeReference> arguments = [.. generic.GenericArguments.Select(a => Map(a, parameters))];
                TypeReference definition = generic.ElementType.TryResolve() is { } original && original.GenericParameters.Any(HasClass) && NeedsCopy(original, arguments)
                    ? CopyFor(original, arguments)
                    : generic.ElementType;
                if (definition == generic.ElementType && arguments.SequenceEqual(generic.GenericArguments))
                {
                    return type;
                }

                var mapped = new GenericInstanceType(definition) { IsValueType = generic.IsValueType };
                arguments.ForEach(mapped.GenericArguments.Add);
                return mapped;
            case FunctionPointerType pointer:
                var signature = new FunctionPointerType
                {
                    ReturnType = Map(pointer.ReturnType, parameters), HasThis = pointer.HasThis, ExplicitThis = pointer.ExplicitThis, CallingConvention = pointer.CallingConvention,
                };
                foreach (ParameterDefinition parameter in pointer.Parameters)
                {
                    signature.Parameters.Add(new ParameterDefinition(Map(parameter.ParameterType, parameters)));
                }

                return signature;
            case ArrayType array:
                return Again(array, e => array.IsVector ? new ArrayType(e) : new ArrayType(e, array.Rank));
            case ByReferenceType reference:
                return Again(reference, e => new ByReferenceType(e));
            case PointerType pointer:
                return Again(pointer, e => new PointerType(e));
            case PinnedType pinned:
                return Again(pinned, e => new PinnedType(e));
            case RequiredModifierType modified:
                return Again(modified, e => new RequiredModifierType(modified.ModifierType, e));
            case OptionalModifierType modified:
                return Again(modified, e => new OptionalModifierType(modified.ModifierType, e));
            default:
                return type;
        }

        TypeReference Again(TypeSpecification specification, Func<TypeReference, TypeReference> create) =>
            Map(specification.ElementType, parameters) is var element && element == specification.ElementType ? specification : create(element);
    }

    private MethodReference Map(MethodReference method, Parameters parameters)
    {
        if (method is GenericInstanceMethod generic)
        {
            List<TypeReference> arguments = [.. generic.GenericArguments.Select(a => Map(a, parameters))];
            TypeReference owner = Map(generic.DeclaringType, parameters);
            MethodReference definition = generic.ElementMethod.TryResolve() is { } original && original.GenericParameters.Any(HasClass) && NeedsCopy(original, arguments, owner)
                ? Reference(CopyFor(original, owner), owner)
                : Map(generic.ElementMethod, parameters);
            if (definition == generic.ElementMethod && arguments.SequenceEqual(generic.GenericArguments))
            {
                return method;
            }

            var mapped = new GenericInstanceMethod(definition);
            arguments.ForEach(mapped.GenericArguments.Add);
            return mapped;
        }

        // The signature of a reference has the type parameters of the original, whatever it's used with.
        if (method is not MethodDefinition)
        {
            method.ReturnType = Map(method.ReturnType);
            foreach (ParameterDefinition parameter in method.Parameters)
            {
                parameter.ParameterType = Map(parameter.ParameterType);
            }
        }

        TypeReference declaring = Map(method.DeclaringType, parameters);
        if (declaring == method.DeclaringType)
        {
            return method;
        }

        if (declaring.TryResolve() is { } type && method.TryResolve() is { } resolved && resolved.DeclaringType != type)
        {
            return Reference(MemberOf(type, resolved), declaring);
        }

        return Reference(method, declaring);
    }

    /// <summary>The same method in a copy of its type.</summary>
    private MethodDefinition MemberOf(TypeDefinition copy, MethodDefinition method) =>
        copy == method.DeclaringType ? method
        : _members.TryGetValue((copy, method), out MethodDefinition? member) ? member
        // 'Moor<T>__Embedded', which the original type got before its own body was copied.
        : _originals.TryGetValue(method, out MethodDefinition? original) ? CopyMethod(MemberOf(copy, original))
        : method.Name.EndsWith(SharedNames.CopySuffix, StringComparison.Ordinal) ? copy.Methods.First(m => IsSame(m, method))
        : copy.Methods[method.DeclaringType.Methods.IndexOf(method)]; // of a library: it has the same place

    private FieldReference Map(FieldReference field, Parameters parameters)
    {
        if (field is not FieldDefinition)
        {
            field.FieldType = Map(field.FieldType);
        }

        TypeReference declaring = Map(field.DeclaringType, parameters);
        if (declaring == field.DeclaringType)
        {
            return field;
        }

        FieldReference source = declaring.TryResolve() is { } type && field.Resolve() is { } resolved && resolved.DeclaringType != type
            ? type.Fields.First(f => f.Name == resolved.Name)
            : field;
        return new FieldReference(source.Name, source.Module == module ? source.FieldType : module.ImportReference(source.FieldType, declaring), declaring);
    }

    private MethodReference Reference(MethodReference method, TypeReference declaring)
    {
        if (method is MethodDefinition && declaring is not GenericInstanceType && method.Module == module)
        {
            return method;
        }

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

        bool isImported = method.Module != module;
        foreach (ParameterDefinition parameter in method.Parameters)
        {
            reference.Parameters.Add(new ParameterDefinition(isImported ? module.ImportReference(parameter.ParameterType, reference) : parameter.ParameterType));
        }

        if (isImported)
        {
            reference.ReturnType = module.ImportReference(method.ReturnType, reference);
        }

        return reference;
    }

    // ------------------------------------------------------------------ the copy to refer to

    private TypeReference CopyFor(TypeDefinition type, List<TypeReference> arguments)
    {
        TypeDefinition root = type;
        for (TypeDefinition? outer = type.DeclaringType; outer is not null; outer = outer.DeclaringType)
        {
            if (outer.HasGenericParameters && NeedsCopy(outer, arguments))
            {
                root = outer;
            }
        }

        if (type.Module != module)
        {
            // A nested type keeps its name in the copy of the type around it.
            TypeDefinition? there = type.Module.GetType(CopyName(root.FullName) + type.FullName[root.FullName.Length..]);
            if (there is null)
            {
                FailForLibrary(type, Display(type));
            }

            _usesLibraryCopies |= there is not null;
            return module.ImportReference(there ?? type);
        }

        CopyType(root);
        return Use(_types[(root, type)]);
    }

    /// <param name="method">The original.</param>
    /// <param name="declaring">Its type, or the copy of that.</param>
    private MethodDefinition CopyFor(MethodDefinition method, TypeReference declaring)
    {
        TypeDefinition type = declaring.TryResolve() ?? method.DeclaringType;
        if (method.Module != module)
        {
            MethodDefinition? there = type.Methods.FirstOrDefault(m => IsCopyOf(m, method));
            if (there is null)
            {
                FailForLibrary(method, Display(method));
            }

            _usesLibraryCopies |= there is not null;
            return there ?? method;
        }

        return Use(CopyMethod(MemberOf(type, method)));
    }

    private static string CopyName(string name) => name.IndexOf('`') is >= 0 and var arity ? name.Insert(arity, SharedNames.CopySuffix) : name + SharedNames.CopySuffix;

    private void FailForLibrary(IGenericParameterProvider member, string name)
    {
        (GenericParameter? parameter, TypeReference? used) = _lastEmbedding;
        string required = Display(member.GenericParameters.OrderBy(p => p != parameter).Select(ClassOf).First(c => c is not null)!);
        string type = _copy is null && used is not null ? $"'{Display(used)}', which only embeds it" : "ones that only embed it";
        Fail($"'{name}' of the library '{member.Module.Assembly.Name.Name}' only works with classes that derive from '{required}', not with {type}. Use it with '{required}' instead");
    }

    private static bool IsCopyOf(MethodDefinition candidate, MethodDefinition method) =>
        candidate.Name == method.Name + SharedNames.CopySuffix && HasSameSignature(candidate, method);

    /// <summary>Whether it's the same method in a copy of the type.</summary>
    private static bool IsSame(MethodDefinition candidate, MethodDefinition method) =>
        candidate.Name == method.Name && HasSameSignature(candidate, method);

    private static bool HasSameSignature(MethodDefinition candidate, MethodDefinition method) =>
        candidate.GenericParameters.Count == method.GenericParameters.Count
        && candidate.Parameters.Count == method.Parameters.Count
        && candidate.Parameters.Zip(method.Parameters, (x, y) => IsSameButCopied(x.ParameterType, y.ParameterType)).All(same => same);

    /// <summary>Whether a parameter type is that of the original. In a copy, its type parameters have another owner, but the same names.</summary>
    private static bool IsSameButCopied(TypeReference copy, TypeReference original) => copy.FullName.Replace(SharedNames.CopySuffix, "") == original.FullName;

    /// <summary>The copy, in another library, of a method that this one overrides or implements.</summary>
    private MethodDefinition? CopyInLibrary(MethodDefinition method)
    {
        return Above(method.DeclaringType).Where(t => t.Module != module).SelectMany(t => t.Methods).FirstOrDefault(m =>
            m.Name.EndsWith(SharedNames.CopySuffix, StringComparison.Ordinal) && m.IsVirtual
            && (m.Name == method.Name + SharedNames.CopySuffix || method.Overrides.Any(o => m.Name == o.Name + SharedNames.CopySuffix))
            && m.GenericParameters.Count == method.GenericParameters.Count && m.Parameters.Count == method.Parameters.Count);

        static IEnumerable<TypeDefinition> Above(TypeDefinition type) =>
            type.DirectBaseTypes.Select(t => t.TryResolve()).OfType<TypeDefinition>().SelectMany(t => Above(t).Prepend(t));
    }
}
