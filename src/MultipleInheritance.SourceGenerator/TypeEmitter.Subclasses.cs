using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.SourceGenerator;

/// <content>The hidden subclasses of overridden bases.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        private const string OwnerName = "__Owner";

        /// <summary>The object, on which an override calls the member of the same name.</summary>
        private const string OwnerAccess = "this." + OwnerName + ".";

        private const string IsCopyName = "__IsCopy";

        private const string IfCopy = "this." + IsCopyName + " ? ";

        private const string CopyForMethodName = "__CopyFor";

        /// <summary>
        /// A base with overrides is created on first use, as the generated subclass: a field initializer cannot pass
        /// <c>this</c>, and the constructors written by hand don't create bases. Its constructor runs at the latest
        /// when the object is registered at the end of its constructor.
        /// </summary>
        private void EmitOverriddenStorage(CodeWriter w, BaseInfo b)
        {
            w.Line(Hidden);
            w.Line($"private {b.Display}? {b.LazyFieldName};");
            w.Line();
            w.Line(Hidden);
            w.Line($"private {b.Display} {b.FieldName} => this.{b.LazyFieldName} ?? this.{b.CreateMethodName}();");
            w.Line();
            w.Line($"private {b.Display} {b.CreateMethodName}()");
            w.Open();
            w.Line($"{b.Display} created = {(b.LacksOverrides ? "null!" : $"new {b.OverridesName}(this)")};");
            w.Line($"created = global::System.Threading.Interlocked.CompareExchange(ref this.{b.LazyFieldName}, created, null) ?? created;");
            w.Line(RuntimeName + ".SetOwner(created, this);");
            w.Line("return created;");
            w.Close();
            w.Line();
        }

        /// <summary>
        /// A base that a derived class overrides members of is created as the subclass there. A field initializer cannot
        /// pass <c>this</c>, so it passes null, which the IL weaver replaces: the base is created before any other code runs,
        /// like one without a subclass. The same for <c>new Boat("Anna")</c> in <c>: this(…)</c> or <c>: base(…)</c>, which
        /// the weaver replaces with a call that has the same arguments, and the object.
        /// </summary>
        private void EmitNewBase(CodeWriter w, BaseInfo b)
        {
            string self = TargetSelfName;
            string isPlain = "owner is null" + (b.IsOverridden ? ""
                : $" || !{RuntimeName}.OverridesBase(owner, typeof({self}), {b.Index}, \""
                    + string.Join(",", OverridableMethods(b, _targetIndexerName)) + "\")");
            if (b.InitializerExpression is not null)
            {
                w.Line(EditorHidden);
                w.Line($"private static {b.Display} {b.NewMethodName}({self} owner) =>");
                w.Line("    " + (b.IsCreatedAsSubclass ? "" : $"{isPlain} ? {b.InitializerExpression} : ") + "new " + b.OverridesName + "(owner);");
                w.Line();
            }

            foreach (IMethodSymbol constructor in b.CreatingConstructors)
            {
                string access = _target.IsSealed ? "private"
                    : constructor.Parameters.Select(p => p.Type).Append(b.Type).Any(IsLessAccessible) ? "private protected"
                    : "protected";
                w.Line(EditorHidden);
                w.Line($"{access} static {b.Display} {b.NewFromMethodName}(" + string.Concat(constructor.Parameters.Select(p => CreatingParameter(p) + ", ")) + self + " owner) =>");
                w.Line($"    {isPlain} ? new {b.Display}({string.Join(", ", constructor.Parameters.Select(CreatingArgument))})"
                    + " : new " + b.OverridesName + "(" + string.Join(", ", constructor.Parameters.Select(CreatingArgument).Prepend("owner")) + ");");
                w.Line();
            }

            w.Line(Hidden);
            w.Line($"private {b.OverridesName}? {b.SubclassName} => {b.OverridesName}.Of(this.{b.FieldName}, this);");
            w.Line();
        }

        /// <summary>The metadata names of the methods and accessors with which a derived class overrides a member of the base.</summary>
        private static IEnumerable<string> OverridableMethods(BaseInfo b, string indexerName) =>
            b.VirtualForwarders.SelectMany(c => c.Symbol switch
            {
                IMethodSymbol method => [method.MetadataName],
                IPropertySymbol property => new[] { "get_", "set_" }.Select(prefix => prefix + (property.IsIndexer ? indexerName : property.MetadataName)),
                IEventSymbol @event => [$"add_{@event.MetadataName}", $"remove_{@event.MetadataName}"],
                _ => [],
            }).Distinct();

        /// <summary>A parameter of a method that only generated code calls, without what other callers need (names, default values).</summary>
        /// <param name="name">Its own name, if others may use it.</param>
        private string CreatingParameter(IParameterSymbol parameter, string? name = null) =>
            (parameter.ScopedKind is ScopedKind.ScopedRef or ScopedKind.ScopedValue ? "scoped " : "")
            + ParameterModifier(parameter.RefKind) + TypeText(parameter.Type) + " " + (name ?? CreatingName(parameter));

        private static string CreatingArgument(IParameterSymbol parameter) => FormatArgument(parameter, CreatingName(parameter));

        private static string CreatingName(IParameterSymbol parameter) => "argument" + parameter.Ordinal.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// The constructors of a subclass that can't have a primary one, because it's a record (which would make a property
        /// of the parameter) or has several. C# only lets them set the owner after the base constructor has run, which may
        /// call an overridden member, so the IL weaver moves that to the start.
        /// </summary>
        private void EmitSubclassConstructors(CodeWriter w, BaseInfo b)
        {
            void Constructor(string access, string parameters, string arguments, string owner)
            {
                w.Line($"{access} {b.OverridesName}({parameters}) : base({arguments})");
                w.Open();
                w.Line($"this.{SharedNames.OwnerField} = {owner};");
                w.Close();
                w.Line();
            }

            string self = $"{TargetSelfName} ownerArgument";
            if (b.BaseConstructorArguments is not null)
            {
                Constructor("internal", self, b.BaseConstructorArguments, "ownerArgument");
            }

            // The one without parameters is the same as the one above.
            foreach (IMethodSymbol constructor in b.CreatingConstructors.Where(c => c.Parameters.Length > 0))
            {
                Constructor("internal", string.Join(", ", constructor.Parameters.Select(p => CreatingParameter(p)).Prepend(self)),
                    string.Join(", ", constructor.Parameters.Select(CreatingArgument)), "ownerArgument");
            }

            if (b.Type.IsRecord)
            {
                Constructor(b.LacksOverrides ? "protected" : "private", $"{b.OverridesName} original", "original", "original." + SharedNames.OwnerField);

                // As the base has them: the owner isn't one of its values, and nobody knows the name of the subclass.
                w.Line($"public {(b.LacksOverrides ? "virtual " : "")}bool Equals({b.OverridesName} other) => base.Equals(({b.Display})other);");
                w.Line();
                w.Line("public override int GetHashCode() => base.GetHashCode();");
                w.Line();
                if (!HasSealedToString(b.Type))
                {
                    w.Line("public override string ToString() => base.ToString();");
                    w.Line();
                }
            }
        }

        private static bool HasSealedToString(INamedTypeSymbol type) =>
            type.SelfAndBaseTypes.ExceptObject.Any(current => current.GetMembers("ToString").Any(m => m is IMethodSymbol { Parameters.Length: 0, IsSealed: true }));

        /// <summary>
        /// For each base with overrides: the subclass it is created as, whose overrides call the target's members,
        /// and the interface that <c>base.Member(…)</c> in the target binds to (through the compiler extension),
        /// whose default methods call the base's own implementations.
        /// </summary>
        private void EmitOverrideTypes(CodeWriter w, List<BaseInfo> bases)
        {
            foreach (BaseInfo b in bases.Where(b => b.IsCreatedAsEmptySubclass))
            {
                EmitPlainSubclass(w, b);
            }

            List<BaseInfo> reached = bases.Where(b => b.HasSubclass || b.HasBaseCalls).ToList();
            if (reached.Count == 0)
            {
                return;
            }

            // Overrides restate the base's signatures, so the target's own annotations may differ from them.
            w.Line("#nullable disable warnings");
            foreach (BaseInfo b in reached.Where(b => b.HasSubclass))
            {
                EmitSubclass(w, b);
            }

            foreach (BaseInfo b in reached.Where(b => b.HasBaseCalls))
            {
                EmitBaseCalls(w, b);
            }

            w.Line("#nullable restore warnings");
            w.Line();
        }

        /// <summary>The empty subclass that stands for an abstract base in a struct.</summary>
        private void EmitPlainSubclass(CodeWriter w, BaseInfo b)
        {
            w.Line($"""/// <summary>The embedded <see cref="{Cref(b.Type)}"/>, which is abstract.</summary>""");
            w.Line(EditorHidden);
            w.Line($"private sealed {(b.Type.IsRecord ? "record " : "class ")}{b.OverridesName} : {b.Display}");
            w.Open();
            w.Line($"public {b.OverridesName}() : base({SubclassConstructorArguments(b.Type)})");
            w.Open();
            w.Close();
            w.Close();
            w.Line();
        }

        /// <summary>The subclass, whose overrides call the members of the object that the base belongs to.</summary>
        private void EmitSubclass(CodeWriter w, BaseInfo b)
        {
            string self = TargetSelfName;
            w.Line($"""/// <summary>The embedded <see cref="{Cref(b.Type)}"/>, with the members that <see cref="{Cref(_target)}"/> or a class derived from it overrides.</summary>""");
            w.Line(EditorHidden);
            bool hasPrimaryConstructor = b.IsAlwaysSubclass && !b.Type.IsRecord;
            w.Line($"private {(b.LacksOverrides ? "abstract" : "sealed")}{(b.Type.IsRecord ? " record " : " class ")}{b.OverridesName}"
                + (hasPrimaryConstructor ? $"({self} ownerArgument) : {b.Display}({b.BaseConstructorArguments})" : $" : {b.Display}"));
            w.Open();
            w.Line("// Set before the base constructor runs, which may call an overridden member.");
            w.Line($"private {self} {SharedNames.OwnerField}{(hasPrimaryConstructor ? " = ownerArgument;" : ";")}");
            w.Line();
            if (!hasPrimaryConstructor)
            {
                EmitSubclassConstructors(w, b);
            }

            EmitOwnerProperty(w, b);
            if (b.VirtualForwarders.Count > 0 || b.Type.IsRecord)
            {
                w.Line("/// <summary>Whether this is a copy that the base made of itself: it isn't part of the object, and has values of its own.</summary>");
                w.Line(Hidden);
                w.Line($"private bool {IsCopyName} => !global::System.Object.ReferenceEquals(this.{OwnerName}.{b.StorageName}, this);");
                w.Line();
            }

            if (!b.IsAlwaysSubclass)
            {
                EmitSubclassOf(w, b);
            }

            EmitCopyFor(w, b);
            foreach (OverrideInfo o in b.Overrides)
            {
                w.Line();
                using (Renaming(o.Inherited))
                {
                    // 'with' makes copies of a record that aren't part of the object. They have values of their own.
                    EmitOverride(w, b, o, ownCopies: b.Type.IsRecord && !o.Inherited.IsAbstract);
                }
            }

            foreach (Candidate c in b.VirtualForwarders)
            {
                w.Line();
                using (Renaming(c.Symbol))
                {
                    EmitOverride(w, b, new OverrideInfo(c.Symbol, c.Symbol, IsForwarder: true), ownCopies: true);
                }
            }

            w.Close();
            w.Line();
        }

        /// <summary>The property that all overrides reach the object through.</summary>
        private void EmitOwnerProperty(CodeWriter w, BaseInfo b)
        {
            w.Line("/// <summary>The object. While the base constructor runs, this is its base already: 'base.Member()' must not create another one.</summary>");
            w.Line(Hidden);
            w.Line($"private {TargetSelfName} {OwnerName}");
            w.Open();
            w.Line("get");
            w.Open();
            w.Line($"if (this.{SharedNames.OwnerField}.{b.StorageName} is null && global::System.Threading.Interlocked.CompareExchange(ref this.{SharedNames.OwnerField}.{b.StorageName}, this, null) is null)");
            w.Open();
            w.Line(RuntimeName + ".SetOwner(this, this." + SharedNames.OwnerField + ");");
            w.Close();
            w.Line();
            w.Line("return this." + SharedNames.OwnerField + ";");
            w.Close();
            w.Close();
            w.Line();
        }

        /// <summary>The method <c>Of</c>: finds out whether a base is the subclass or a plain object.</summary>
        private void EmitSubclassOf(CodeWriter w, BaseInfo b)
        {
            w.Line("/// <summary><paramref name=\"value\"/> as the subclass that belongs to <paramref name=\"owner\"/>; null for another object, which was passed in.</summary>");
            w.Line($"internal static {b.OverridesName}? Of({b.Display} value, {TargetSelfName} owner)");
            w.Open();
            w.Line($"if (value is null || value.GetType() != typeof({b.OverridesName}))");
            w.Open();
            w.Line("return null;");
            w.Close();
            w.Line();
            w.Line($"var subclass = global::System.Runtime.CompilerServices.Unsafe.As<{b.OverridesName}>(value);");
            w.Line("return global::System.Object.ReferenceEquals(subclass." + SharedNames.OwnerField + ", owner) ? subclass : null;");
            w.Close();
            w.Line();
        }

        /// <summary>The method that gives a copy of the object its own base (see <see cref="EmitCopyBases"/>).</summary>
        private void EmitCopyFor(CodeWriter w, BaseInfo b)
        {
            w.Line("/// <summary>The base for a copy of the object that <paramref name=\"original\"/> belongs to.</summary>");
            w.Line($"internal static {b.Display} {CopyForMethodName}({b.Display} original, {TargetSelfName} owner)");
            w.Open();

            // An overridden Clone() belongs to the target: it would copy the target, which is what is happening here.
            // The base's own one is fine, but only when called directly: a derived class may override it.
            bool ownClone = b.VirtualForwarders.Any(c => c.Symbol is IMethodSymbol { Name: "Clone", Parameters.Length: 0, IsGenericMethod: false, ReturnsVoid: false, RefKind: RefKind.None });
            string copied = RuntimeName + ".CopyBase(original" + (ownClone || b.Overrides.Any(o => o.Inherited.Name == "Clone") ? ", useClone: false" : "") + ")";
            w.Line("var copy = " + (b.Type.IsRecord ? "original is null ? null : original with { };"
                : (ownClone
                ? $"original is global::System.ICloneable and {b.OverridesName} source && (object)source.{SharedNames.BaseCallPrefix}Clone() is {b.OverridesName} clone ? clone : "
                : "") + copied + ";"));
            w.Line($"if (!global::System.Object.ReferenceEquals(copy, original) && copy is {b.OverridesName} created)");
            w.Open();
            w.Line("created." + SharedNames.OwnerField + " = owner;");
            w.Close();
            w.Line();
            w.Line("return copy;");
            w.Close();
        }

        /// <summary>An override in the subclass, and a member that calls the base's own implementation.</summary>
        /// <param name="ownCopies">Whether a copy that the base makes of itself keeps the base's own implementation.</param>
        private void EmitOverride(CodeWriter w, BaseInfo b, OverrideInfo o, bool ownCopies)
        {
            string access = AccessText(OverrideAccessibility(o.Inherited)!.Value);
            switch (o.Inherited)
            {
                case IMethodSymbol method:
                    EmitMethodOverride(w, b, o, method, access, ownCopies);
                    break;

                case IPropertySymbol { IsIndexer: true } indexer:
                    EmitIndexerOverride(w, b, o, indexer, access, ownCopies);
                    break;

                case IPropertySymbol property:
                    EmitPropertyOverride(w, b, o, property, access, ownCopies);
                    break;

                case IEventSymbol @event:
                    EmitEventOverride(w, @event, access, ownCopies);
                    break;
            }
        }

        private void EmitMethodOverride(CodeWriter w, BaseInfo b, OverrideInfo o, IMethodSymbol method, string access, bool ownCopies)
        {
            string typeParameters = TypeParameterList(method.TypeParameters);
            string arguments = ArgumentList(method.Parameters);
            string prefix = RefReturnPrefix(method.RefKind);
            w.Line($"{access} override {MethodSignature(method, Escape(method.Name))}{OverrideConstraints(method.TypeParameters)}");
            bool isBehind = IsBehindOverload(method, b);
            bool isRanked = _rankedNames.Contains(method.Name);
            string call = $"{Escape(method.Name)}{typeParameters}({arguments})";
            string baseCall = isBehind ? $"this.{BaseCallName(method)}{typeParameters}({arguments})" : $"base.{call}";
            string ownCall = isRanked ? $"{OwnCallName(method)}{typeParameters}(this.{OwnerName}{(arguments.Length == 0 ? "" : ", ")}{arguments})" : OwnerAccess + call;
            if (ownCopies && method.ReturnsVoid)
            {
                w.Open();
                w.Line("if (this." + IsCopyName + ")");
                w.Open();
                w.Line($"{baseCall};");
                w.Line("return;");
                w.Close();
                w.Line();
                w.Line($"{ownCall};");
                w.Close();
            }
            else
            {
                w.Line($"    => {prefix}" + (ownCopies ? $"({IfCopy}{prefix}{baseCall} : {prefix}{ownCall})" : ownCall) + ";");
            }

            if (isRanked)
            {
                // An override may return something more specific.
                ITypeSymbol returned = ((IMethodSymbol)o.Own).ReturnType is var own && TypeKey(own) != TypeKey(method.ReturnType) ? own : method.ReturnType;
                EmitOwnCall(w, OwnCallName(method) + typeParameters, method.MetadataName, RefReturnModifier(method.RefKind) + TypeText(returned), method.Parameters, Constraints(method.TypeParameters));
            }

            if (!method.IsAbstract)
            {
                w.Line();
                w.Line($"internal {MethodSignature(method, BaseCallName(method))}{Constraints(method.TypeParameters)}");
                w.Line("    => " + (isBehind ? ExactBaseCall(method) : $"{prefix}base.{Escape(method.Name)}{typeParameters}({arguments})") + ";");
            }
        }

        private void EmitIndexerOverride(CodeWriter w, BaseInfo b, OverrideInfo o, IPropertySymbol indexer, string access, bool ownCopies)
        {
            var own = (IPropertySymbol)o.Own;
            string type = RefReturnModifier(indexer.RefKind) + indexer.Type.ToDisplayString(TypeFormat);
            string prefix = RefReturnPrefix(indexer.RefKind);
            string arguments = ArgumentList(indexer.Parameters);
            bool isBehind = IsBehindOverload(indexer, b);
            bool isRanked = _rankedNames.Contains("this[]");
            string baseGet = isBehind ? $"this.{BaseGetterName}({arguments})" : $"base[{arguments}]";
            string baseSet = isBehind ? $"this.{BaseSetterName}({arguments}, value)" : $"base[{arguments}] = value";
            string ownGet = isRanked ? $"{OwnGetterName}(this.{OwnerName}, {arguments})" : $"this.{OwnerName}[{arguments}]";
            string ownSet = isRanked ? $"{OwnSetterName}(this.{OwnerName}, {arguments}, value)" : $"this.{OwnerName}[{arguments}] = value";
            IMethodSymbol? overriddenGetter = own.GetMethod is not null && IsUsable(Getter(indexer)) ? Getter(indexer) : null;
            IMethodSymbol? overriddenSetter = own.SetMethod is not null && IsUsable(Setter(indexer)) ? Setter(indexer) : null;
            w.Line($"{access} override {type} {PropertyName(indexer)}");
            w.Open();
            if (overriddenGetter is not null)
            {
                w.Line($"{AccessorModifier(indexer, overriddenGetter)}get => {prefix}" + (ownCopies ? $"({IfCopy}{prefix}{baseGet} : {prefix}{ownGet})" : ownGet) + ";");
            }

            if (overriddenSetter is not null)
            {
                w.Line(AccessorModifier(indexer, overriddenSetter) + "set" + (ownCopies ? $$""" { if (this.{{IsCopyName}}) { {{baseSet}}; } else { {{ownSet}}; } }""" : $" => {ownSet};"));
            }

            w.Close();
            if (isRanked)
            {
                if (overriddenGetter is not null)
                {
                    EmitOwnCall(w, OwnGetterName, $"get_{_targetIndexerName}", RefReturnModifier(indexer.RefKind) + TypeText(own.Type), indexer.Parameters, "");
                }

                if (overriddenSetter is not null)
                {
                    EmitOwnCall(w, OwnSetterName, $"set_{_targetIndexerName}", "void", indexer.Parameters, "", $", {TypeText(indexer.Type)} value");
                }
            }

            // An indexer has no name to call it by: its base accessors are methods.
            if (CallableGetter(indexer) is { } getter)
            {
                w.Line();
                w.Line($"internal {type} {BaseGetterName}({ParameterList(indexer.Parameters)}) => " + (isBehind ? ExactBaseCall(getter) : $"{prefix}base[{arguments}]") + ";");
            }

            if (CallableSetter(indexer) is { } setter)
            {
                w.Line();

                // The value comes last, so the others can't have default values or 'params'.
                w.Line($"internal void {BaseSetterName}({string.Concat(indexer.Parameters.Select(p => CreatingParameter(p, Escape(p.Name)) + ", "))}{type} value) => " + (isBehind ? ExactBaseCall(setter) : $"base[{arguments}] = value") + ";");
            }
        }

        private void EmitPropertyOverride(CodeWriter w, BaseInfo b, OverrideInfo o, IPropertySymbol property, string access, bool ownCopies)
        {
            var own = (IPropertySymbol)o.Own;
            string type = RefReturnModifier(property.RefKind) + property.Type.ToDisplayString(TypeFormat);
            string prefix = RefReturnPrefix(property.RefKind);
            string name = Escape(property.Name);
            w.Line($"{access} override {type} {name}");
            w.Open();
            if (own.GetMethod is not null && IsUsable(Getter(property)))
            {
                w.Line($"{AccessorModifier(property, Getter(property)!)}get => {prefix}" + (ownCopies ? $"({IfCopy}{prefix}base.{name} : {prefix}{OwnerAccess}{name})" : OwnerAccess + name) + ";");
            }

            if (own.SetMethod is not null && IsUsable(Setter(property)))
            {
                w.Line(AccessorModifier(property, Setter(property)!) + "set => " + (ownCopies ? $"_ = {IfCopy}base.{name} = value : " : "") + OwnerAccess + name + " = value;");
            }

            IMethodSymbol? initializer = InitOnlySetter(o);
            if (initializer is not null)
            {
                string initialize = $"{InitializerName(property)}(this.{OwnerName}, value);";
                w.Line(AccessorModifier(property, initializer) + "init" + (ownCopies ? $$""" { if (this.{{IsCopyName}}) { base.{{name}} = value; } else { {{initialize}} } }""" : $" => {initialize}"));
            }

            w.Close();
            if (initializer is not null)
            {
                // C# only lets an object's own code call an 'init' accessor.
                EmitInitializer("private", InitializerName(property), own.SetMethod!.Name, TargetSelfName);
                if (!initializer.IsAbstract)
                {
                    EmitInitializer("internal", BaseInitializerName(property), "set_" + BaseCallName(property), b.OverridesName);
                }
            }

            void EmitInitializer(string access, string method, string setter, string target)
            {
                w.Line();
                w.Line($"[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = {SymbolDisplay.FormatLiteral(setter, quote: true)})]");
                w.Line($"{access} static extern void {method}({target} target, {type} value);");
            }

            if (!property.IsAbstract)
            {
                w.Line();
                w.Line($"internal {type} {BaseCallName(property)}");
                w.Open();
                if (CallableGetter(property) is not null)
                {
                    w.Line($"get => {prefix}base.{name};");
                }

                if (CallableSetter(property) is not null)
                {
                    w.Line($"set => base.{name} = value;");
                }

                if (initializer is { IsAbstract: false })
                {
                    w.Line($"init => base.{name} = value;");
                }

                w.Close();
            }
        }

        private static void EmitEventOverride(CodeWriter w, IEventSymbol @event, string access, bool ownCopies)
        {
            string type = @event.Type.ToDisplayString(TypeFormat);
            string name = Escape(@event.Name);
            w.Line($"{access} override event {type} {name}");
            w.Open();
            foreach ((string accessor, string token) in new[] { ("add", " += value;"), ("remove", " -= value;") })
            {
                w.Line(accessor + (ownCopies ? $$""" { if (this.{{IsCopyName}}) { base.{{name}}{{token}} } else { {{OwnerAccess}}{{name}}{{token}} } }""" : $" => {OwnerAccess}{name}{token}"));
            }

            w.Close();
            if (!@event.IsAbstract)
            {
                w.Line();
                w.Line($"internal void {BaseAdderName(@event)}({type} value) => base.{name} += value;");
                w.Line();
                w.Line($"internal void {BaseRemoverName(@event)}({type} value) => base.{name} -= value;");
            }
        }

        /// <summary>Calls the target's own overload of exactly these parameters.</summary>
        private void EmitOwnCall(CodeWriter w, string name, string method, string returns, IEnumerable<IParameterSymbol> parameters, string constraints, string more = "")
        {
            w.Line();
            w.Line($"[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = {SymbolDisplay.FormatLiteral(method, quote: true)})]");
            w.Line($"private static extern {returns} {name}({TargetSelfName} target{string.Concat(parameters.Select(p => ", " + CreatingParameter(p)))}{more}){constraints};");
        }

        /// <summary>
        /// The body of a method that calls the base's implementation of one with the same parameters. C# has no way to write
        /// that if <c>base.Load(1)</c> means another overload, so the IL weaver replaces it, which looks for the text.
        /// </summary>
        private static string ExactBaseCall(IMethodSymbol method) =>
            "throw new global::System.NotSupportedException(" + SymbolDisplay.FormatLiteral(SharedNames.ExactBaseCallMarker + method.MetadataName, quote: true) + ")";

        private static string OwnCallName(ISymbol member) => $"__Own_{member.Name}";

        private const string OwnGetterName = "__Own_get_Item";

        private const string OwnSetterName = "__Own_set_Item";

        // What the target calls its indexers, known once the generated part of it is written.
        private string _targetIndexerName = "Item";

        /// <summary>An accessor's own modifier (<c>protected set</c>), when it differs from its property's.</summary>
        private string AccessorModifier(IPropertySymbol property, IMethodSymbol accessor) =>
            OverrideAccessibility(accessor) is { } access && access != OverrideAccessibility(property) ? AccessText(access) + " " : "";

        /// <summary>Whether a subclass here can call and override the accessor (not a <c>private set</c>).</summary>
        private bool IsUsable(IMethodSymbol? accessor) => accessor is { IsInitOnly: false } && OverrideAccessibility(accessor) is not null;

        /// <summary>
        /// The <c>get</c> of the base that the subclass can call. The subclass then has a member that does so, and what
        /// <c>base.</c> reaches calls that one.
        /// </summary>
        private IMethodSymbol? CallableGetter(IPropertySymbol property) => Getter(property) is { IsAbstract: false } getter && IsUsable(getter) ? getter : null;

        /// <summary>The same for the <c>set</c>.</summary>
        private IMethodSymbol? CallableSetter(IPropertySymbol property) => Setter(property) is { IsAbstract: false } setter && IsUsable(setter) ? setter : null;

        /// <summary>The <c>init</c> accessor of the base that the target overrides; null if there is none.</summary>
        private IMethodSymbol? InitOnlySetter(OverrideInfo o) =>
            o is { IsForwarder: false, Own: IPropertySymbol { SetMethod.IsInitOnly: true }, Inherited: IPropertySymbol { IsIndexer: false } inherited }
            && Setter(inherited) is { IsInitOnly: true } setter
            && OverrideAccessibility(setter) is not null
                ? setter
                : null;

        private static string InitializerName(ISymbol property) => $"__Init_{property.Name}";

        private static string BaseInitializerName(ISymbol property) => $"__BaseInit_{property.Name}";

        /// <summary>
        /// Whether a base class has the generated method too: compiled elsewhere, it shows; of this compilation, its
        /// generated part will declare it.
        /// </summary>
        private bool InheritsFromMultipleInheritance(string method) =>
            _target.BaseTypes.Any(type =>
                type.GetMembers(method).OfType<IMethodSymbol>().Any(m => m.DeclaredAccessibility == Accessibility.Protected)
                || (type.ContainingAssembly.IsSameAs(_compilation.Assembly) && !type.IsSealed && InheritedBases(type).Any()));
    }
}
