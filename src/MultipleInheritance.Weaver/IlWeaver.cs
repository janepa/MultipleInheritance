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
/// <see cref="InheritedAttributes"/> adds the attributes that a type would inherit from its bases, and
/// <see cref="BaseCreation"/> and <see cref="BaseRegistration"/> complete the constructors.
/// </summary>
public static class IlWeaver
{
    /// <param name="Rewritten">How many instructions were rewritten.</param>
    /// <param name="AlreadyWoven">The assembly was woven before, and nothing was done.</param>
    /// <param name="HasCopiesForOthers">See <see cref="GenericCopies.HasCopiesForOthers"/>.</param>
    public sealed record Result(int Rewritten, bool AlreadyWoven, bool HasCopiesForOthers, IReadOnlyList<WeavingProblem> Warnings);

    private const string MarkerTypeName = "<MultipleInheritance>Woven";

    /// <summary>What <c>key</c> is when the compiler didn't sign the assembly although it has a public key.</summary>
    public const string NotSigned = "none";

    /// <param name="key">The key file to sign the assembly with again, <see cref="NotSigned"/>, or null if unknown.</param>
    /// <exception cref="WeavingException">Code that can't work with multiple inheritance.</exception>
    public static Result Weave(string assemblyPath, string runtimePath, IEnumerable<string> references, string? key)
    {
        using DefaultAssemblyResolver resolver = CreateResolver(assemblyPath, runtimePath, references);
        using ModuleDefinition module = Read(assemblyPath, resolver, out SymbolFormat symbols);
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
            BaseRegistration.Rewrite(type);
        }

        module.Types.Add(new TypeDefinition(
            "",
            MarkerTypeName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            module.TypeSystem.Object));

        Write(module, assemblyPath, symbols, key);
        return new Result(rewritten, AlreadyWoven: false, copies.HasCopiesForOthers, [.. copies.Problems, .. attributes.Problems]);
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

    // ------------------------------------------------------------------ the assembly's files

    private static DefaultAssemblyResolver CreateResolver(string assemblyPath, string runtimePath, IEnumerable<string> references)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(assemblyPath)!);
        resolver.AddSearchDirectory(Path.GetDirectoryName(runtimePath)!);
        foreach (string? directory in references.Where(r => r.Length > 0).Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            resolver.AddSearchDirectory(directory!);
        }

        return resolver;
    }

    /// <summary>Where the debug symbols are. They're written back in the same form.</summary>
    private enum SymbolFormat
    {
        EmbeddedOrNone,
        PortablePdb,
        WindowsPdb,
    }

    private static ModuleDefinition Read(string assemblyPath, IAssemblyResolver resolver, out SymbolFormat symbols)
    {
        string pdbPath = Path.ChangeExtension(assemblyPath, ".pdb");
        symbols = !File.Exists(pdbPath) ? SymbolFormat.EmbeddedOrNone
            : IsWindowsPdb(pdbPath) ? SymbolFormat.WindowsPdb
            : SymbolFormat.PortablePdb;

        // Everything is read into memory so no file handle is held when the result is written back.
        byte[] assemblyBytes = File.ReadAllBytes(assemblyPath);
        try
        {
            return ReadWith(symbols);
        }
        catch (SymbolsNotMatchingException)
        {
            // Left from a build before DebugType became 'none' or 'embedded'.
            symbols = SymbolFormat.EmbeddedOrNone;
            return ReadWith(symbols);
        }

        ModuleDefinition ReadWith(SymbolFormat format) => ModuleDefinition.ReadModule(new MemoryStream(assemblyBytes), new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadingMode = ReadingMode.Immediate,
            ReadSymbols = true,
            SymbolStream = format == SymbolFormat.EmbeddedOrNone ? null : new MemoryStream(File.ReadAllBytes(pdbPath)),
            SymbolReaderProvider = format switch
            {
                SymbolFormat.WindowsPdb => new NativePdbReaderProvider(),
                SymbolFormat.PortablePdb => new PortablePdbReaderProvider(),
                _ => new DefaultSymbolReaderProvider(throwIfNoSymbol: false),
            },
        });
    }

    private static void Write(ModuleDefinition module, string assemblyPath, SymbolFormat symbols, string? key)
    {
        var parameters = new WriterParameters
        {
            DeterministicMvid = true,
            WriteSymbols = module.HasSymbols,
            SymbolWriterProvider = !module.HasSymbols ? null : symbols switch
            {
                SymbolFormat.WindowsPdb => new NativePdbWriterProvider(),
                SymbolFormat.PortablePdb => new PortablePdbWriterProvider(),
                _ => new EmbeddedPortablePdbWriterProvider(),
            },
        };

        if (module.Assembly?.Name.HasPublicKey == true && key != NotSigned && !TrySign(parameters, key))
        {
            Console.WriteLine($"{assemblyPath} : warning MIW005: {Path.GetFileName(assemblyPath)} is strong-named; it is not re-signed after weaving.");
        }

        module.Write(assemblyPath, parameters);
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

    // ------------------------------------------------------------------ the instructions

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

            // A bare TypeRef token does not say whether the type is a value type, but a generic
            // argument must be encoded as one or the other. Leave the instruction alone if unsure.
            if (!EnsureValueTypeKnown(operand))
            {
                Console.WriteLine($"MultipleInheritance.Weaver : warning MIW004: could not resolve '{operand.FullName}' in {method.FullName}; left unchanged.");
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

        method.Body.MakeBranchesLong();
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

        if (type.TryResolve() is not { } definition)
        {
            return false;
        }

        type.IsValueType = definition.IsValueType;
        return true;
    }

    private static bool CanBeGenericArgument(TypeReference type) =>
        type is not (PointerType or FunctionPointerType or ByReferenceType or PinnedType);
}
