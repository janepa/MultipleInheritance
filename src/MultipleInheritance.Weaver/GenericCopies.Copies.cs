using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MultipleInheritance.Weaver;

/// <summary>The copies themselves.</summary>
internal sealed partial class GenericCopies
{
    private void CopyType(TypeDefinition root)
    {
        if (_types.ContainsKey((root, root)))
        {
            return;
        }

        var copies = new List<(TypeDefinition Original, TypeDefinition Copy, Parameters Parameters)>();
        Declare(root, root.DeclaringType, CopyName(root.Name));
        TypeDefinition rootCopy = copies[0].Copy;
        Need(rootCopy);
        In(null, CopyThatContains(rootCopy), Fill);

        // All types first, then all signatures, then the bodies: each refers to the ones before.
        void Declare(TypeDefinition original, TypeDefinition? outer, string name)
        {
            var copy = new TypeDefinition(original.Namespace, name, original.Attributes) { PackingSize = original.PackingSize, ClassSize = original.ClassSize };
            (outer?.NestedTypes ?? module.Types).Add(copy);
            _types.Add((root, original), copy);
            var parameters = new Parameters([]);
            CopyTypeParameters(original, copy, parameters, loosen: true);
            copies.Add((original, copy, parameters));
            foreach (TypeDefinition nested in original.NestedTypes.Where(t => CopyThatContains(t) is null).ToList())
            {
                Declare(nested, copy, nested.Name);
            }
        }

        void Fill()
        {
            foreach ((TypeDefinition original, TypeDefinition copy, Parameters parameters) in copies)
            {
                CopyConstraints(original, parameters, loosen: true);
                foreach (FieldDefinition field in original.Fields)
                {
                    var newField = new FieldDefinition(field.Name, field.Attributes, Map(field.FieldType, parameters)) { InitialValue = field.InitialValue };
                    if (field.HasConstant)
                    {
                        newField.Constant = field.Constant;
                    }

                    copy.Fields.Add(newField);
                    CopyAttributes(field, newField);
                }
            }

            foreach ((TypeDefinition original, TypeDefinition copy, Parameters parameters) in copies)
            {
                foreach (MethodDefinition method in original.Methods.Where(m => !m.Name.EndsWith(Suffix, StringComparison.Ordinal)).ToList())
                {
                    CopyMember(method, copy, parameters);
                }
            }

            foreach ((TypeDefinition original, TypeDefinition copy, Parameters parameters) in copies)
            {
                copy.BaseType = original.BaseType is null ? null : Map(original.BaseType, parameters);
                foreach (InterfaceImplementation implementation in original.Interfaces)
                {
                    copy.Interfaces.Add(new InterfaceImplementation(Map(implementation.InterfaceType, parameters)));
                }

                foreach (PropertyDefinition property in original.Properties)
                {
                    var newProperty = new PropertyDefinition(property.Name, property.Attributes, Map(property.PropertyType, parameters))
                    {
                        GetMethod = property.GetMethod is null ? null : _members[(copy, property.GetMethod)],
                        SetMethod = property.SetMethod is null ? null : _members[(copy, property.SetMethod)],
                    };
                    copy.Properties.Add(newProperty);
                    CopyAttributes(property, newProperty);
                }

                foreach (EventDefinition @event in original.Events)
                {
                    copy.Events.Add(new EventDefinition(@event.Name, @event.Attributes, Map(@event.EventType, parameters))
                    {
                        AddMethod = _members[(copy, @event.AddMethod)],
                        RemoveMethod = _members[(copy, @event.RemoveMethod)],
                    });
                }

                CopyAttributes(original, copy);

                // It has to be public for other projects, but code that looks through an assembly for types to register
                // usually leaves out those of the compiler.
                if (original.CustomAttributes.All(a => a.AttributeType.FullName != "System.Runtime.CompilerServices.CompilerGeneratedAttribute"))
                {
                    AddAttribute(copy, "System.Runtime.CompilerServices", "CompilerGeneratedAttribute");
                }
            }
        }
    }

    /// <summary>A method of a copied type. Its own type parameters keep their constraints, which must be the same in an override.</summary>
    private void CopyMember(MethodDefinition original, TypeDefinition type, Parameters typeParameters)
    {
        MethodDefinition copy = NewMethod(original, original.Name);
        type.Methods.Add(copy);
        _members.Add((type, original), copy);
        Parameters parameters = CopySignature(original, copy, typeParameters, loosen: false);
        _work.Enqueue(() => In(original, CopyThatContains(copy), () =>
        {
            foreach (MethodReference overridden in original.Overrides)
            {
                copy.Overrides.Add(Map(overridden, parameters));
            }

            CopyBody(original, copy, parameters);
        }));
    }

    /// <summary>The copy of a generic method. If it's virtual, everything that overrides or implements it gets one too.</summary>
    private MethodDefinition CopyMethod(MethodDefinition original)
    {
        if (_methods.TryGetValue(original, out MethodDefinition? existing))
        {
            return existing;
        }

        MethodDefinition copy = NewMethod(original, original.Name + Suffix);
        original.DeclaringType.Methods.Add(copy);
        _methods.Add(original, copy);
        _originals.Add(copy, original);
        Need(copy);
        In(original, CopyThatContains(copy), () =>
        {
            Parameters parameters = CopySignature(original, copy, NoParameters, loosen: true);
            _work.Enqueue(() => In(original, CopyThatContains(copy), () =>
            {
                foreach (MethodReference overridden in original.Overrides)
                {
                    TypeReference declaring = Map(overridden.DeclaringType, parameters);
                    copy.Overrides.Add(overridden.TryResolve() is { } definition && definition.GenericParameters.Any(HasClass)
                        ? Reference(CopyFor(definition, declaring), declaring)
                        : Map(overridden, parameters));
                }

                CopyBody(original, copy, parameters);
            }));
        });

        if (original.IsVirtual)
        {
            foreach (MethodDefinition related in SameVirtualMethod(original).ToList())
            {
                // Without one of them, a call would end up in the wrong class.
                MethodDefinition other = CopyMethod(related);
                _uses.Add((CopyThatContains(copy)!, CopyThatContains(other)!));
                _uses.Add((CopyThatContains(other)!, CopyThatContains(copy)!));
            }

            if (OverridesLibraryWithoutCopy(original))
            {
                In(original, CopyThatContains(copy), () => Fail($"'{Display(original)}' overrides a method of a library that only works with classes that derive from '{Display(original.GenericParameters.Select(ClassOf).First(c => c is not null)!)}', not with ones that embed it"));
            }

            // A project without the package can derive from the class, and has no override for the copy.
            if (copy.IsAbstract && original.DeclaringType.IsVisibleOutside)
            {
                copy.IsAbstract = false;
                ThrowNotSupported(copy, $"The class that overrides '{Display(original)}' was built without the MultipleInheritance package.");
            }
        }

        return copy;
    }

    /// <summary>What this project calls first is needed; what is only for others may be left out.</summary>
    private void Need(IMemberDefinition copy)
    {
        IMemberDefinition whole = CopyThatContains(copy)!;
        if (!_forOthers)
        {
            _needed.Add(whole);
            if (_lastEmbedding is not null)
            {
                _madeFor.TryAdd(whole, _lastEmbedding);
            }
        }
    }

    /// <summary>The methods of this project that override or implement the method, or that it overrides or implements.</summary>
    private IEnumerable<MethodDefinition> SameVirtualMethod(MethodDefinition method)
    {
        TypeDefinition declaring = method.DeclaringType;
        foreach (TypeDefinition type in module.GetTypes().ToList())
        {
            bool isRelated = IsAbove(declaring, type) || IsAbove(type, declaring)
                // 'class Yard : Shipyard, IRepairer', where the method of Shipyard implements the one of IRepairer.
                || declaring.IsInterface && module.GetTypes().Any(t => IsAbove(declaring, t) && t.DerivesFrom(type.FullName))
                || type.IsInterface && module.GetTypes().Any(t => IsAbove(type, t) && t.DerivesFrom(declaring.FullName));
            if (type == declaring || !isRelated)
            {
                continue;
            }

            foreach (MethodDefinition other in type.Methods.Where(m => m.IsVirtual && IsSame(m)).ToList())
            {
                yield return other;
            }
        }

        static bool IsAbove(TypeDefinition ancestor, TypeDefinition type) =>
            ancestor.IsInterface ? type.Implements(ancestor.FullName) : type.DerivesFrom(ancestor.FullName);

        bool IsSame(MethodDefinition other) =>
            !other.Name.EndsWith(Suffix, StringComparison.Ordinal)
            && (other.Name == method.Name || other.Overrides.Any(o => o.Name == method.Name) || method.Overrides.Any(o => o.Name == other.Name))
            && other.GenericParameters.Count == method.GenericParameters.Count && other.Parameters.Count == method.Parameters.Count
            && other.Parameters.Zip(method.Parameters, (x, y) => IsSameParameter(x.ParameterType, y.ParameterType)).All(same => same);

        // In a class that derives from 'Yard<Boat>', a parameter of type T is a Boat.
        static bool IsSameParameter(TypeReference x, TypeReference y)
        {
            string first = BaseCreation.Name(x, null), second = BaseCreation.Name(y, null);
            return first == second || MentionsParameterOfType(first) || MentionsParameterOfType(second);
        }

        static bool MentionsParameterOfType(string name) => name.Replace("!!", "").Contains('!');
    }

    private bool OverridesLibraryWithoutCopy(MethodDefinition method) =>
        CopyInLibrary(method) is null
        && (method.Overrides.Any(o => o.TryResolve() is { } overridden && overridden.Module != module)
            || !method.IsNewSlot && method.DeclaringType.SelfAndBaseTypes.Any(t => t.Module != module
                && t.Methods.Any(m => m.IsVirtual && m.Name == method.Name && m.GenericParameters.Count == method.GenericParameters.Count && m.Parameters.Count == method.Parameters.Count)));

    // ------------------------------------------------------------------ signatures

    private static MethodDefinition NewMethod(MethodDefinition original, string name) => new(name, original.Attributes, original.ReturnType)
    {
        ImplAttributes = original.ImplAttributes,
        SemanticsAttributes = original.SemanticsAttributes,
        CallingConvention = original.CallingConvention,
    };

    private Parameters CopySignature(MethodDefinition original, MethodDefinition copy, Parameters typeParameters, bool loosen)
    {
        var parameters = new Parameters(new(typeParameters.Map));
        CopyTypeParameters(original, copy, parameters, loosen);
        CopyConstraints(original, parameters, loosen);
        copy.ReturnType = Map(original.ReturnType, parameters);
        CopyAttributes(original.MethodReturnType, copy.MethodReturnType);
        foreach (ParameterDefinition parameter in original.Parameters)
        {
            var newParameter = new ParameterDefinition(parameter.Name, parameter.Attributes, Map(parameter.ParameterType, parameters));
            if (parameter.HasConstant)
            {
                newParameter.Constant = parameter.Constant;
            }

            copy.Parameters.Add(newParameter);
            CopyAttributes(parameter, newParameter);
        }

        CopyAttributes(original, copy);
        return parameters;
    }

    private void CopyTypeParameters(IGenericParameterProvider original, IGenericParameterProvider copy, Parameters parameters, bool loosen)
    {
        foreach (GenericParameter parameter in original.GenericParameters)
        {
            var newParameter = new GenericParameter(parameter.Name, copy) { Attributes = parameter.Attributes };
            copy.GenericParameters.Add(newParameter);
            parameters.Map[parameter] = newParameter;
            CopyAttributes(parameter, newParameter);
            if (loosen && HasClass(parameter))
            {
                newParameter.HasReferenceTypeConstraint = true;
                _loose.Add(newParameter, null);
            }
        }
    }

    private void CopyConstraints(IGenericParameterProvider original, Parameters parameters, bool loosen)
    {
        foreach (GenericParameter parameter in original.GenericParameters)
        {
            GenericParameter copy = parameters.Map[parameter];
            bool isLoose = loosen && HasClass(parameter);
            foreach (TypeReference constraint in parameter.Constraints.Select(c => c.ConstraintType))
            {
                if (isLoose && (constraint is GenericParameter || IsClass(constraint)))
                {
                    continue;
                }

                TypeReference mapped = Map(constraint, parameters);
                copy.Constraints.Add(new GenericParameterConstraint(mapped));

                // 'U : T', where T is a type parameter of the copied type.
                isLoose |= mapped is GenericParameter other && _loose.ContainsKey(other);
            }

            if (isLoose)
            {
                _loose[copy] = Map(ClassOf(parameter)!, parameters);
            }
        }
    }

    /// <summary>
    /// Last, because <c>[AsyncStateMachine(typeof(…))]</c> names a type that is only copied with the body. Debuggers and stack
    /// traces read it.
    /// </summary>
    private void CopyAttributes(ICustomAttributeProvider original, ICustomAttributeProvider copy)
    {
        if (!original.HasCustomAttributes)
        {
            return;
        }

        _work.Enqueue(() => _work.Enqueue(() =>
        {
            foreach (CustomAttribute attribute in original.CustomAttributes)
            {
                // Those that InheritedAttributes added have no bytes yet.
                if (attribute.GetBlob() is { Length: > 0 } bytes
                    && !attribute.ConstructorArguments.Concat(attribute.Fields.Concat(attribute.Properties).Select(n => n.Argument)).Any(HasType))
                {
                    var same = new CustomAttribute(attribute.Constructor, bytes);
                    copy.CustomAttributes.Add(same);
                    same.Constructor = Map(same.Constructor, NoParameters);
                    continue;
                }

                var newAttribute = new CustomAttribute(attribute.Constructor);
                foreach (CustomAttributeArgument argument in attribute.ConstructorArguments)
                {
                    bool isCopied = argument.Value is TypeReference { HasGenericParameters: true } type && type.TryResolve() is { } definition && _types.ContainsKey((definition, definition));
                    newAttribute.ConstructorArguments.Add(isCopied
                        ? new CustomAttributeArgument(argument.Type, _types[(((TypeReference)argument.Value).Resolve(), ((TypeReference)argument.Value).Resolve())])
                        : argument);
                }

                foreach (CustomAttributeNamedArgument property in attribute.Properties)
                {
                    newAttribute.Properties.Add(property);
                }

                foreach (CustomAttributeNamedArgument field in attribute.Fields)
                {
                    newAttribute.Fields.Add(field);
                }

                copy.CustomAttributes.Add(newAttribute);
                Redirect(newAttribute);
            }
        }));
    }

    private static bool HasType(CustomAttributeArgument argument) => argument.Value switch
    {
        TypeReference => true,
        CustomAttributeArgument inObject => HasType(inObject),
        CustomAttributeArgument[] array => array.Any(HasType),
        _ => false,
    };

    // ------------------------------------------------------------------ bodies

    private void CopyBody(MethodDefinition original, MethodDefinition copy, Parameters parameters)
    {
        if (!original.HasBody || copy.HasBody && copy.Body.Instructions.Count > 0)
        {
            return;
        }

        MethodBody body = copy.Body;
        body.InitLocals = original.Body.InitLocals;
        body.MaxStackSize = original.Body.MaxStackSize;
        foreach (VariableDefinition variable in original.Body.Variables)
        {
            body.Variables.Add(new VariableDefinition(Map(variable.VariableType, parameters)));
        }

        var instructions = new Dictionary<Instruction, Instruction>();
        foreach (Instruction instruction in original.Body.Instructions)
        {
            Instruction newInstruction = Instruction.Create(OpCodes.Nop);
            newInstruction.OpCode = instruction.OpCode;
            newInstruction.Offset = instruction.Offset;
            instructions.Add(instruction, newInstruction);
        }

        foreach (Instruction instruction in original.Body.Instructions)
        {
            _instruction = instruction;
            instructions[instruction].Operand = instruction.Operand switch
            {
                Instruction target => instructions[target],
                Instruction[] targets => targets.Select(t => instructions[t]).ToArray(),
                VariableDefinition variable => body.Variables[variable.Index],
                ParameterDefinition parameter => parameter == original.Body.ThisParameter ? body.ThisParameter : copy.Parameters[parameter.Index],
                _ => MapOperand(instruction.Operand, parameters),
            };
            body.Instructions.Add(instructions[instruction]);
        }

        _instruction = null;
        foreach (ExceptionHandler handler in original.Body.ExceptionHandlers)
        {
            body.ExceptionHandlers.Add(new ExceptionHandler(handler.HandlerType)
            {
                TryStart = instructions[handler.TryStart],
                TryEnd = instructions[handler.TryEnd],
                HandlerStart = instructions[handler.HandlerStart],
                HandlerEnd = handler.HandlerEnd is null ? null : instructions[handler.HandlerEnd],
                FilterStart = handler.FilterStart is null ? null : instructions[handler.FilterStart],
                CatchType = handler.CatchType is null ? null : Map(handler.CatchType, parameters),
            });
        }

        CopyDebugInformation(original, copy);
        new Conversions(this, copy, ofCollections: false).Insert();
    }

    /// <summary>The lines, the names of the variables, and what a debugger needs to step over an <c>await</c>.</summary>
    private void CopyDebugInformation(MethodDefinition original, MethodDefinition copy)
    {
        MethodDebugInformation from = original.DebugInformation, to = copy.DebugInformation;

        // The original may be a copy itself, with casts that have no offset yet. The instructions before them do.
        var byOffset = new Dictionary<int, Instruction>();
        foreach ((Instruction before, Instruction after) in original.Body.Instructions.Zip(copy.Body.Instructions))
        {
            byOffset.TryAdd(before.Offset, after);
        }

        foreach (SequencePoint line in from.SequencePoints)
        {
            if (byOffset.TryGetValue(line.Offset, out Instruction? instruction))
            {
                to.SequencePoints.Add(new SequencePoint(instruction, line.Document)
                {
                    StartLine = line.StartLine,
                    StartColumn = line.StartColumn,
                    EndLine = line.EndLine,
                    EndColumn = line.EndColumn,
                });
            }
        }

        to.Scope = from.Scope is null ? null : CopyScope(from.Scope);
        if (from.StateMachineKickOffMethod is { } start && copy.DeclaringType.DeclaringType is { } outer)
        {
            MethodDefinition? member = outer == start.DeclaringType ? start : _members.GetValueOrDefault((outer, start));
            to.StateMachineKickOffMethod = member is null ? null : _methods.GetValueOrDefault(member) ?? (member == start ? null : member);
        }

        foreach (CustomDebugInformation information in original.CustomDebugInformations)
        {
            switch (information)
            {
                case StateMachineScopeDebugInformation scopes:
                    var newScopes = new StateMachineScopeDebugInformation();
                    foreach (StateMachineScope scope in scopes.Scopes)
                    {
                        if (byOffset.TryGetValue(scope.Start.Offset, out Instruction? first))
                        {
                            newScopes.Scopes.Add(new StateMachineScope(first, scope.End.IsEndOfMethod ? null : byOffset.GetValueOrDefault(scope.End.Offset)));
                        }
                    }

                    copy.CustomDebugInformations.Add(newScopes);
                    break;
                case AsyncMethodBodyDebugInformation async:
                    var newAsync = async.CatchHandler.Offset >= 0 && byOffset.TryGetValue(async.CatchHandler.Offset, out Instruction? handler)
                        ? new AsyncMethodBodyDebugInformation(handler)
                        : new AsyncMethodBodyDebugInformation();
                    foreach ((InstructionOffset yield, InstructionOffset resume) in async.Yields.Zip(async.Resumes))
                    {
                        newAsync.Yields.Add(new InstructionOffset(byOffset[yield.Offset]));
                        newAsync.Resumes.Add(new InstructionOffset(byOffset[resume.Offset]));
                        newAsync.ResumeMethods.Add(copy);
                    }

                    copy.CustomDebugInformations.Add(newAsync);
                    break;
            }
        }

        ScopeDebugInformation CopyScope(ScopeDebugInformation scope)
        {
            var newScope = new ScopeDebugInformation(byOffset[scope.Start.Offset], scope.End.IsEndOfMethod ? null : byOffset.GetValueOrDefault(scope.End.Offset)) { Import = scope.Import };
            foreach (VariableDebugInformation variable in scope.Variables)
            {
                newScope.Variables.Add(new VariableDebugInformation(copy.Body.Variables[variable.Index], variable.Name) { Attributes = variable.Attributes });
            }

            foreach (ConstantDebugInformation constant in scope.Constants)
            {
                newScope.Constants.Add(constant);
            }

            foreach (ScopeDebugInformation nested in scope.Scopes)
            {
                newScope.Scopes.Add(CopyScope(nested));
            }

            return newScope;
        }
    }

    private void ThrowNotSupported(MethodDefinition method, string message)
    {
        var exception = new TypeReference("System", "NotSupportedException", module, module.TypeSystem.CoreLibrary);
        var constructor = new MethodReference(".ctor", module.TypeSystem.Void, exception) { HasThis = true };
        constructor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));

        method.Body = new MethodBody(method);
        method.DebugInformation.SequencePoints.Clear();
        method.DebugInformation.Scope = null;
        ILProcessor il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldstr, message);
        il.Emit(OpCodes.Newobj, constructor);
        il.Emit(OpCodes.Throw);
    }
}
