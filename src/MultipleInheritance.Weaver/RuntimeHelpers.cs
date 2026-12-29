using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;

namespace MultipleInheritance.Weaver;

/// <summary>References to the generic helpers on <c>MultipleInheritance.InheritanceRuntime</c>.</summary>
internal sealed class RuntimeHelpers
{
    private const string RuntimeNamespace = "MultipleInheritance";
    private const string RuntimeTypeName = "InheritanceRuntime";
    private const string ExpressionsTypeName = "InheritanceExpressions";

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
