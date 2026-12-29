using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Pdb;

namespace MultipleInheritance.Weaver;

/// <summary>
/// Rewrites every <c>isinst</c>, <c>castclass</c>, <c>unbox.any</c> and <c>unbox</c> in an assembly
/// into a call to <c>MultipleInheritance.InheritanceRuntime</c>, so type tests also see the bases
/// embedded by <c>[Inherits&lt;T&gt;]</c>. The same for <c>catch</c>, and for calls to .NET's own code that tests or copies
/// such objects: <c>Enumerable.OfType</c>, <c>Enumerable.Cast</c>, <c>MemberwiseClone</c>, and what compiles expression trees. Before that,
/// <see cref="GenericCopies"/> makes generic code work with a type that only embeds what a constraint asks for.
/// <see cref="InheritedAttributes"/> adds the attributes that a type would inherit from its bases.
/// </summary>
public static class IlWeaver
{
    /// <param name="Rewritten">How many instructions were rewritten.</param>
    /// <param name="AlreadyWoven">The assembly was woven before, and nothing was done.</param>
    /// <param name="HasCopiesForOthers">See <see cref="GenericCopies.HasCopiesForOthers"/>.</param>
    public sealed record Result(int Rewritten, bool AlreadyWoven, bool HasCopiesForOthers, IReadOnlyList<WeavingProblem> Warnings);

    private const string MarkerTypeName = "<MultipleInheritance>Woven";
    private const string RuntimeNamespace = "MultipleInheritance";
    private const string RuntimeTypeName = "InheritanceRuntime";
    private const string ExpressionsTypeName = "InheritanceExpressions";

    /// <summary>What <c>key</c> is when the compiler didn't sign the assembly although it has a public key.</summary>
    public const string NotSigned = "none";

    /// <param name="key">The key file to sign the assembly with again, <see cref="NotSigned"/>, or null if unknown.</param>
    /// <exception cref="WeavingException">Code that can't work with multiple inheritance.</exception>
    public static Result Weave(string assemblyPath, string runtimePath, IEnumerable<string> references, string? key)
    {
        string pdbPath = Path.ChangeExtension(assemblyPath, ".pdb");
        bool hasPdbFile = File.Exists(pdbPath);
        bool isWindowsPdb = hasPdbFile && IsWindowsPdb(pdbPath);

        // Everything is read into memory so no file handle is held when the result is written back.
        byte[] assemblyBytes = File.ReadAllBytes(assemblyPath);
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(assemblyPath)!);
        resolver.AddSearchDirectory(Path.GetDirectoryName(runtimePath)!);
        foreach (string? directory in references.Where(r => r.Length > 0).Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            resolver.AddSearchDirectory(directory!);
        }

        ModuleDefinition Read() => ModuleDefinition.ReadModule(new MemoryStream(assemblyBytes), new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadingMode = ReadingMode.Immediate,
            ReadSymbols = true,
            SymbolStream = hasPdbFile ? new MemoryStream(File.ReadAllBytes(pdbPath)) : null,
            SymbolReaderProvider = isWindowsPdb ? new NativePdbReaderProvider()
                : hasPdbFile ? new PortablePdbReaderProvider()
                : new DefaultSymbolReaderProvider(throwIfNoSymbol: false),
        });

        ModuleDefinition read;
        try
        {
            read = Read();
        }
        catch (SymbolsNotMatchingException)
        {
            // Left from a build before DebugType became 'none' or 'embedded'.
            hasPdbFile = isWindowsPdb = false;
            read = Read();
        }

        using ModuleDefinition module = read;
        if (module.Types.Any(t => t.Name == MarkerTypeName))
        {
            return new Result(0, AlreadyWoven: true, HasCopiesForOthers: false, []);
        }

        // First, so that the copies of generic types and methods get them too.
        var attributes = new InheritedAttributes(module);
        foreach (TypeDefinition type in AllTypes(module))
        {
            attributes.AddTo(type);
        }

        // Before the rest, since the casts that this adds are rewritten too.
        var copies = new GenericCopies(module);
        copies.Run();
        if (copies.Problems.Any(p => p.IsError))
        {
            throw new WeavingException(copies.Problems);
        }

        var helpers = new RuntimeHelpers(module, runtimePath);
        int rewritten = 0;
        foreach (TypeDefinition type in AllTypes(module))
        {
            foreach (MethodDefinition method in type.Methods.Where(m => m.HasBody))
            {
                rewritten += Rewrite(method, helpers);
            }

            BaseCreation.Rewrite(type);
            RegisterBasesInConstructors(type, except: CopyBasesInCopyConstructor(type));
        }

        module.Types.Add(new TypeDefinition(
            "",
            MarkerTypeName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            module.TypeSystem.Object));

        var writerParameters = new WriterParameters
        {
            DeterministicMvid = true,
            WriteSymbols = module.HasSymbols,
            SymbolWriterProvider = !module.HasSymbols ? null
                : isWindowsPdb ? new NativePdbWriterProvider()
                : hasPdbFile ? new PortablePdbWriterProvider()
                : new EmbeddedPortablePdbWriterProvider(),
        };

        if (module.Assembly?.Name.HasPublicKey == true && key != NotSigned && !TrySign(writerParameters, key))
        {
            Console.WriteLine($"{assemblyPath} : warning MIW005: {Path.GetFileName(assemblyPath)} is strong-named; it is not re-signed after weaving.");
        }

        module.Write(assemblyPath, writerParameters);
        return new Result(rewritten, AlreadyWoven: false, copies.HasCopiesForOthers, [.. copies.Problems, .. attributes.Problems]);
    }

    /// <summary>The format before portable PDBs, which DebugType <c>full</c> and <c>pdbonly</c> still give on Windows.</summary>
    private static bool IsWindowsPdb(string path)
    {
        using FileStream stream = File.OpenRead(path);
        Span<byte> start = stackalloc byte[15];
        return stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length && start.SequenceEqual("Microsoft C/C++"u8);
    }

    /// <summary>Has the assembly signed with the key pair in the file; false when it has none that can be read (a .pfx file).</summary>
    private static bool TrySign(WriterParameters parameters, string? key)
    {
        if (string.IsNullOrEmpty(key) || !File.Exists(key))
        {
            return false;
        }

        // PRIVATEKEYBLOB, version 2; a public key alone (or another format) starts differently.
        byte[] blob = File.ReadAllBytes(key);
        if (blob is not [7, 2, ..])
        {
            return false;
        }

        parameters.StrongNameKeyBlob = blob;
        return true;
    }

    private static IEnumerable<TypeDefinition> AllTypes(ModuleDefinition module)
    {
        var stack = new Stack<TypeDefinition>(module.Types);
        while (stack.Count > 0)
        {
            TypeDefinition type = stack.Pop();
            yield return type;
            foreach (TypeDefinition nested in type.NestedTypes)
            {
                stack.Push(nested);
            }
        }
    }

    private static int Rewrite(MethodDefinition method, RuntimeHelpers helpers)
    {
        int count = 0;
        foreach (Instruction instruction in method.Body.Instructions)
        {
            if (instruction.Operand is MethodReference called && helpers.Replacement(called) is { } replacement
                && instruction.OpCode.Code is Code.Call or Code.Callvirt or Code.Ldftn)
            {
                // Same arguments and result, so nothing else changes.
                instruction.OpCode = instruction.OpCode.Code == Code.Callvirt ? OpCodes.Call : instruction.OpCode;
                instruction.Operand = replacement;
                count++;
                continue;
            }

            if (instruction.Operand is not TypeReference operand || !CanBeGenericArgument(operand))
            {
                continue;
            }

            if (instruction.OpCode.Code is not (Code.Isinst or Code.Castclass or Code.Unbox_Any or Code.Unbox))
            {
                continue;
            }

            // A bare TypeRef token does not say whether the type is a value type, but a generic
            // argument must be encoded as one or the other. Leave the instruction alone if unsure.
            if (!EnsureValueTypeKnown(operand))
            {
                Console.WriteLine($"MultipleInheritance.Weaver : warning MIW004: could not resolve '{operand.FullName}' in {method.FullName}; left unchanged.");
                continue;
            }

            MethodReference? helper = instruction.OpCode.Code switch
            {
                Code.Isinst => helpers.IsInst,
                Code.Castclass => helpers.CastClass,
                Code.Unbox_Any => helpers.UnboxAny,
                Code.Unbox => helpers.Unbox,
                _ => null,
            };

            if (helper is null)
            {
                continue;
            }

            // Same stack shape (object in, one value out), so branch targets and maxstack still hold.
            var instance = new GenericInstanceMethod(helper);
            instance.GenericArguments.Add(operand);
            instruction.OpCode = OpCodes.Call;
            instruction.Operand = instance;
            count++;
        }

        return count + CatchEmbeddedBases(method, helpers);
    }

    /// <summary>
    /// The runtime decides itself which <c>catch (T)</c> an exception belongs to, and it doesn't know about embedded bases.
    /// A filter can decide: this makes it <c>catch (object e) when (e is T)</c>, followed by a cast to <c>T</c>.
    /// </summary>
    private static int CatchEmbeddedBases(MethodDefinition method, RuntimeHelpers helpers)
    {
        // Every exception is an Exception (or object) already.
        List<ExceptionHandler> handlers = [.. method.Body.ExceptionHandlers.Where(h =>
            h.HandlerType == ExceptionHandlerType.Catch && h.CatchType.FullName is not ("System.Exception" or "System.Object")
            && (h.CatchType is not GenericInstanceType || EnsureValueTypeKnown(h.CatchType)))];
        if (handlers.Count == 0)
        {
            return 0;
        }

        MakeBranchesLong(method.Body);
        ILProcessor il = method.Body.GetILProcessor();
        foreach (ExceptionHandler handler in handlers)
        {
            // The filter comes right before the handler, so whatever ended there ends before the filter now.
            TypeReference type = handler.CatchType!;
            Instruction start = handler.HandlerStart;
            Instruction filter = il.Create(OpCodes.Call, Of(helpers.IsInst));
            il.InsertBefore(start, filter);
            il.InsertBefore(start, il.Create(OpCodes.Ldnull));
            il.InsertBefore(start, il.Create(OpCodes.Cgt_Un));
            il.InsertBefore(start, il.Create(OpCodes.Endfilter));
            foreach (ExceptionHandler other in method.Body.ExceptionHandlers)
            {
                other.TryEnd = other.TryEnd == start ? filter : other.TryEnd;
                other.HandlerEnd = other.HandlerEnd == start ? filter : other.HandlerEnd;
            }

            // The debugger must not take the filter for the end of the 'try' block, the last line before it.
            Mono.Collections.Generic.Collection<SequencePoint> lines = method.DebugInformation.SequencePoints;
            int next = lines.TakeWhile(l => l.Offset < start.Offset).Count();
            if (next > 0)
            {
                lines.Insert(next, new SequencePoint(filter, lines[next - 1].Document) { StartLine = HiddenLine, EndLine = HiddenLine });
            }

            // The handler gets the exception that was thrown. The instruction stays its first one, with its line; what it
            // did comes after the cast.
            Instruction first = il.Create(OpCodes.Nop);
            (first.OpCode, first.Operand) = (start.OpCode, start.Operand);
            il.InsertAfter(start, first);
            (start.OpCode, start.Operand) = (OpCodes.Call, Of(helpers.CastClass));

            handler.HandlerType = ExceptionHandlerType.Filter;
            handler.FilterStart = filter;

            GenericInstanceMethod Of(MethodReference helper) => new(helper) { GenericArguments = { type } };
        }

        return handlers.Count;
    }

    /// <summary>A line number that debuggers skip.</summary>
    private const int HiddenLine = 0xfeefee;

    /// <summary>A short branch reaches 127 bytes; one over code that is inserted may have to reach further.</summary>
    internal static void MakeBranchesLong(MethodBody body)
    {
        foreach (Instruction branch in body.Instructions.Where(i => i.OpCode.OperandType == OperandType.ShortInlineBrTarget))
        {
            branch.OpCode = LongBranch(branch.OpCode.Code);
        }
    }

    /// <summary>
    /// Makes every constructor of a multiple-inheritance class end with a call to the generated
    /// <c>__RegisterBases()</c>, which links the embedded bases back to the object for downcasts.
    /// Hand-written constructors are covered too; a constructor that chains to another one registers
    /// twice, which is harmless.
    /// </summary>
    private static void RegisterBasesInConstructors(TypeDefinition type, MethodDefinition? except)
    {
        MethodDefinition? register = type.Methods.FirstOrDefault(m =>
            m.Name == "__RegisterBases" && !m.IsStatic && m.Parameters.Count == 0 && m.ReturnType.MetadataType == MetadataType.Void);
        if (register is null || type.IsValueType)
        {
            return;
        }

        MethodReference target = InsideItsType(register);
        foreach (MethodDefinition constructor in type.Methods.Where(m => m != except && m.IsConstructor && !m.IsStatic && m.HasBody))
        {
            MakeBranchesLong(constructor.Body);
            ILProcessor il = constructor.Body.GetILProcessor();

            // C# has no 'this' in a field initializer: 'Boat __base0 = __NewBase0(null)' gets the object here.
            foreach (Instruction create in constructor.Body.Instructions.Where(i =>
                i is { Operand: MethodReference called, Previous: { } argument } && i.OpCode == OpCodes.Call && argument.OpCode == OpCodes.Ldnull
                && called.Name.StartsWith("__NewBase", StringComparison.Ordinal) && called.DeclaringType.Resolve() == type))
            {
                create.Previous.OpCode = OpCodes.Ldarg_0;
            }

            // Field initializers and the generated constructors store the bases before any code written by hand runs, so
            // that code already finds the object from a base ('(AmphibiousCar)(Boat)this', an event, an override).
            MethodDefinition? link = type.Methods.FirstOrDefault(m => m.Name == "__LinkBases" && !m.IsStatic && m.Parameters.Count == 0);
            Instruction? stored = constructor.Body.Instructions.LastOrDefault(i =>
                i.OpCode == OpCodes.Stfld && i.Operand is FieldReference field && field.Name.StartsWith("__base", StringComparison.Ordinal)
                && field.DeclaringType.Resolve() == type);
            if (link is not null && stored is not null)
            {
                Instruction call = il.Create(OpCodes.Call, InsideItsType(link));
                il.InsertAfter(stored, call);
                il.InsertAfter(stored, il.Create(OpCodes.Ldarg_0));
            }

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
        MethodDefinition? copy = type.Methods.FirstOrDefault(m => m.Name == "__CopyBases" && !m.IsStatic && m.Parameters.Count == 1);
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
    private static MethodReference InsideItsType(MethodDefinition method)
    {
        TypeDefinition type = method.DeclaringType;
        if (!type.HasGenericParameters)
        {
            return method;
        }

        var self = new GenericInstanceType(type);
        foreach (GenericParameter parameter in type.GenericParameters)
        {
            self.GenericArguments.Add(parameter);
        }

        var reference = new MethodReference(method.Name, method.ReturnType, self) { HasThis = true };
        foreach (ParameterDefinition parameter in method.Parameters)
        {
            reference.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
        }

        return reference;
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

    private static bool EnsureValueTypeKnown(TypeReference type)
    {
        switch (type)
        {
            case GenericParameter or TypeDefinition:
                return true;
            case GenericInstanceType generic:
                return EnsureValueTypeKnown(generic.ElementType) && generic.GenericArguments.All(EnsureValueTypeKnown);
            case TypeSpecification specification:
                return EnsureValueTypeKnown(specification.ElementType);
        }

        if (type.MetadataType != MetadataType.Class && type.MetadataType != MetadataType.ValueType)
        {
            return true; // primitives, string, object: Cecil already encodes these correctly
        }

        TypeDefinition? definition;
        try
        {
            definition = type.Resolve();
        }
        catch (AssemblyResolutionException)
        {
            definition = null;
        }

        if (definition is null)
        {
            return false;
        }

        type.IsValueType = definition.IsValueType;
        return true;
    }

    private static bool CanBeGenericArgument(TypeReference type) =>
        type is not (PointerType or FunctionPointerType or ByReferenceType or PinnedType);

    /// <summary>References to the generic helpers on <c>MultipleInheritance.InheritanceRuntime</c>.</summary>
    private sealed class RuntimeHelpers
    {
        public RuntimeHelpers(ModuleDefinition module, string runtimePath)
        {
            System.Reflection.AssemblyName runtimeName = System.Reflection.AssemblyName.GetAssemblyName(runtimePath);
            AssemblyNameReference? scope = module.AssemblyReferences.FirstOrDefault(r => r.Name == runtimeName.Name);
            if (scope is null)
            {
                // The compiler drops unused references; add it back so objects from other assemblies work too.
                scope = AssemblyNameReference.Parse(runtimeName.FullName);
                module.AssemblyReferences.Add(scope);
            }

            var runtimeType = new TypeReference(RuntimeNamespace, RuntimeTypeName, module, scope);
            TypeReference obj = module.TypeSystem.Object;
            _module = module;
            _runtimeType = runtimeType;
            _expressionsType = new TypeReference(RuntimeNamespace, ExpressionsTypeName, module, scope);
            _memberwiseClone = new MethodReference("MemberwiseClone", obj, runtimeType) { HasThis = false };
            _memberwiseClone.Parameters.Add(new ParameterDefinition(obj));

            IsInst = Create(module, runtimeType, "IsInst", _ => obj);
            CastClass = Create(module, runtimeType, "CastClass", _ => obj);
            UnboxAny = Create(module, runtimeType, "UnboxAny", t => t);
            Unbox = Create(module, runtimeType, "Unbox", t => new ByReferenceType(t));
        }

        private readonly ModuleDefinition _module;
        private readonly TypeReference _runtimeType;
        private readonly TypeReference _expressionsType;
        private readonly MethodReference _memberwiseClone;
        private readonly Dictionary<string, MethodReference> _sequenceHelpers = [with(StringComparer.Ordinal)];

        /// <summary>The runtime's version of a .NET method that tests or copies objects itself; null for any other method.</summary>
        public MethodReference? Replacement(MethodReference called)
        {
            if (called.Name is "Compile" or "AsQueryable" or "Convert" or "ConvertChecked")
            {
                return ExpressionReplacement(called);
            }

            if (called is { Name: "MemberwiseClone", HasParameters: false } && called.DeclaringType.FullName == "System.Object")
            {
                return _memberwiseClone;
            }

            if (called is not GenericInstanceMethod { GenericArguments: [var argument], ElementMethod: { Parameters: [var parameter], ReturnType: GenericInstanceType returned } } instance
                || instance.Name is not ("OfType" or "Cast")
                || instance.DeclaringType.FullName != "System.Linq.Enumerable")
            {
                return null;
            }

            if (!_sequenceHelpers.TryGetValue(instance.Name, out MethodReference? helper))
            {
                helper = new MethodReference(instance.Name, _module.TypeSystem.Void, _runtimeType) { HasThis = false };
                var t = new GenericParameter("T", helper);
                helper.GenericParameters.Add(t);
                helper.ReturnType = new GenericInstanceType(returned.ElementType) { GenericArguments = { t } };
                helper.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
                _sequenceHelpers.Add(instance.Name, helper);
            }

            return new GenericInstanceMethod(helper) { GenericArguments = { argument } };
        }

        /// <summary><c>expression.Compile()</c>, <c>list.AsQueryable()</c>, and what makes a cast of an expression tree.</summary>
        private MethodReference? ExpressionReplacement(MethodReference called)
        {
            TypeReference declaring = called.DeclaringType.GetElementType();
            if (called.Name == "Compile" && called.HasThis && declaring.FullName == "System.Linq.Expressions.LambdaExpression" && HasKnownParameters())
            {
                var helper = new MethodReference(called.Name, called.ReturnType, _expressionsType) { HasThis = false };
                helper.Parameters.Add(new ParameterDefinition(declaring));
                AddParameters(helper);
                return helper;
            }

            if (called.Name == "Compile" && called.HasThis && called.DeclaringType is GenericInstanceType { GenericArguments: [var type] }
                && declaring.FullName == "System.Linq.Expressions.Expression`1" && HasKnownParameters())
            {
                return Generic(type, (helper, t) =>
                {
                    helper.ReturnType = t;
                    helper.Parameters.Add(new ParameterDefinition(new GenericInstanceType(declaring) { GenericArguments = { t } }));
                    AddParameters(helper);
                });
            }

            if (called is GenericInstanceMethod { GenericArguments: [var element], ElementMethod: { Parameters: [{ ParameterType: GenericInstanceType source }], ReturnType: GenericInstanceType returned } }
                && called.Name == "AsQueryable" && declaring.FullName == "System.Linq.Queryable")
            {
                return Generic(element, (helper, t) =>
                {
                    helper.ReturnType = new GenericInstanceType(returned.ElementType) { GenericArguments = { t } };
                    helper.Parameters.Add(new ParameterDefinition(new GenericInstanceType(source.ElementType) { GenericArguments = { t } }));
                });
            }

            if (called is { Name: "Convert" or "ConvertChecked", HasThis: false, Parameters.Count: 2 } && declaring.FullName == "System.Linq.Expressions.Expression")
            {
                var helper = new MethodReference(called.Name, called.ReturnType, _expressionsType) { HasThis = false };
                AddParameters(helper);
                return helper;
            }

            return null;

            // Compile() and Compile(bool preferInterpretation).
            bool HasKnownParameters() => called.Parameters.Count == 0 || called.Parameters is [{ ParameterType.MetadataType: MetadataType.Boolean }];

            void AddParameters(MethodReference helper)
            {
                foreach (ParameterDefinition parameter in called.Parameters)
                {
                    helper.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
                }
            }

            GenericInstanceMethod Generic(TypeReference argument, Action<MethodReference, GenericParameter> complete)
            {
                var helper = new MethodReference(called.Name, _module.TypeSystem.Void, _expressionsType) { HasThis = false };
                var t = new GenericParameter("T", helper);
                helper.GenericParameters.Add(t);
                complete(helper, t);
                return new GenericInstanceMethod(helper) { GenericArguments = { argument } };
            }
        }

        public MethodReference IsInst { get; }

        public MethodReference CastClass { get; }

        public MethodReference UnboxAny { get; }

        public MethodReference Unbox { get; }

        private static MethodReference Create(ModuleDefinition module, TypeReference declaringType, string name, Func<GenericParameter, TypeReference> returnType)
        {
            var method = new MethodReference(name, module.TypeSystem.Void, declaringType) { HasThis = false };
            var t = new GenericParameter("T", method);
            method.GenericParameters.Add(t);
            method.ReturnType = returnType(t);
            method.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
            return method;
        }
    }
}
