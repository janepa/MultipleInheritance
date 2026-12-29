using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.SourceGenerator;

/// <content>The hidden subclasses of overridden bases, and what <c>base.</c> reaches.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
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
        private void EmitNewBase(CodeWriter w, BaseInfo b, List<Candidate> forwarded, MemberSet existing)
        {
            string self = TargetSelfName;
            string isPlain = "owner is null" + (b.IsOverridden ? ""
                : $" || !{RuntimeName}.OverridesBase(owner, typeof({self}), {b.Index}, \""
                    + string.Join(",", OverridableMethods(b, IndexerName(forwarded, existing) ?? "Item")) + "\")");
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
            + parameter.RefKind switch
            {
                RefKind.Ref => "ref ",
                RefKind.Out => "out ",
                RefKind.In => "in ",
                RefKind.RefReadOnlyParameter => "ref readonly ",
                _ => "",
            } + TypeText(parameter.Type) + " " + (name ?? CreatingName(parameter));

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
                w.Line($"this.{OwnerField} = {owner};");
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
                Constructor(b.LacksOverrides ? "protected" : "private", $"{b.OverridesName} original", "original", "original." + OwnerField);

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
            foreach (BaseInfo b in bases.Where(b => b.IsCreatedAsPlainSubclass))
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

            List<BaseInfo> reached = bases.Where(b => b.HasSubclass || b.HiddenMembers.Count > 0).ToList();
            if (reached.Count == 0)
            {
                return;
            }

            string self = TargetSelfName;

            // Overrides restate the base's signatures, so the target's own annotations may differ from them.
            w.Line("#nullable disable warnings");
            foreach (BaseInfo b in reached.Where(b => b.HasSubclass))
            {
                w.Line($"""/// <summary>The embedded <see cref="{Cref(b.Type)}"/>, with the members that <see cref="{Cref(_target)}"/> or a class derived from it overrides.</summary>""");
                w.Line(EditorHidden);
                bool hasPrimaryConstructor = b.IsAlwaysSubclass && !b.Type.IsRecord;
                w.Line($"private {(b.LacksOverrides ? "abstract" : "sealed")}{(b.Type.IsRecord ? " record " : " class ")}{b.OverridesName}"
                    + (hasPrimaryConstructor ? $"({self} ownerArgument) : {b.Display}({b.BaseConstructorArguments})" : $" : {b.Display}"));
                w.Open();
                w.Line("// Set before the base constructor runs, which may call an overridden member.");
                w.Line($"private {self} {OwnerField}{(hasPrimaryConstructor ? " = ownerArgument;" : ";")}");
                w.Line();
                if (!hasPrimaryConstructor)
                {
                    EmitSubclassConstructors(w, b);
                }

                w.Line("/// <summary>The object. While the base constructor runs, this is its base already: 'base.Member()' must not create another one.</summary>");
                w.Line(Hidden);
                w.Line($"private {self} {OwnerName}");
                w.Open();
                w.Line("get");
                w.Open();
                w.Line($"if (this.{OwnerField}.{b.StorageName} is null && global::System.Threading.Interlocked.CompareExchange(ref this.{OwnerField}.{b.StorageName}, this, null) is null)");
                w.Open();
                w.Line(RuntimeName + ".SetOwner(this, this." + OwnerField + ");");
                w.Close();
                w.Line();
                w.Line("return this." + OwnerField + ";");
                w.Close();
                w.Close();
                w.Line();
                if (b.VirtualForwarders.Count > 0 || b.Type.IsRecord)
                {
                    w.Line("/// <summary>Whether this is a copy that the base made of itself: it isn't part of the object, and has values of its own.</summary>");
                    w.Line(Hidden);
                    w.Line($"private bool {IsCopyName} => !global::System.Object.ReferenceEquals(this.{OwnerName}.{b.StorageName}, this);");
                    w.Line();
                }

                if (!b.IsAlwaysSubclass)
                {
                    w.Line("/// <summary><paramref name=\"value\"/> as the subclass that belongs to <paramref name=\"owner\"/>; null for another object, which was passed in.</summary>");
                    w.Line($"internal static {b.OverridesName}? Of({b.Display} value, {self} owner)");
                    w.Open();
                    w.Line($"if (value is null || value.GetType() != typeof({b.OverridesName}))");
                    w.Open();
                    w.Line("return null;");
                    w.Close();
                    w.Line();
                    w.Line($"var subclass = global::System.Runtime.CompilerServices.Unsafe.As<{b.OverridesName}>(value);");
                    w.Line("return global::System.Object.ReferenceEquals(subclass." + OwnerField + ", owner) ? subclass : null;");
                    w.Close();
                    w.Line();
                }

                w.Line("/// <summary>The base for a copy of the object that <paramref name=\"original\"/> belongs to.</summary>");
                w.Line($"internal static {b.Display} {CopyForMethodName}({b.Display} original, {self} owner)");
                w.Open();

                // An overridden Clone() belongs to the target: it would copy the target, which is what is happening here.
                // The base's own one is fine, but only when called directly: a derived class may override it.
                bool ownClone = b.VirtualForwarders.Any(c => c.Symbol is IMethodSymbol { Name: "Clone", Parameters.Length: 0, IsGenericMethod: false, ReturnsVoid: false, RefKind: RefKind.None });
                string copied = RuntimeName + ".CopyBase(original" + (ownClone || b.Overrides.Any(o => o.Inherited.Name == "Clone") ? ", useClone: false" : "") + ")";
                w.Line("var copy = " + (b.Type.IsRecord ? "original is null ? null : original with { };"
                    : (ownClone
                    ? $"original is global::System.ICloneable and {b.OverridesName} source && (object)source.__Base_Clone() is {b.OverridesName} clone ? clone : "
                    : "") + copied + ";"));
                w.Line($"if (!global::System.Object.ReferenceEquals(copy, original) && copy is {b.OverridesName} created)");
                w.Open();
                w.Line("created." + OwnerField + " = owner;");
                w.Close();
                w.Line();
                w.Line("return copy;");
                w.Close();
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

            foreach (BaseInfo b in reached.Where(b => b.IsOverridden || b.HiddenMembers.Count > 0))
            {
                string field = $"(({self})this).{b.FieldName}";
                string subclass = b.IsAlwaysSubclass ? $"(({b.OverridesName}){field})" : $"(({self})this).{b.SubclassName}";
                w.Line($"""/// <summary>What <c>base.</c> reaches for the members of <see cref="{Cref(b.Type)}"/> that <see cref="{Cref(_target)}"/> overrides or hides. Used by the compiler; not meant to be called.</summary>""");
                w.Line(EditorHidden);
                w.Line($"private interface {b.BaseCallsName}");
                w.Open();
                Dictionary<ISymbol, int> priorities = RankBaseCalls(b);
                int PriorityOf(ISymbol member) => priorities.TryGetValue(member, out int priority) ? priority : 0;
                foreach (OverrideInfo o in b.Overrides.Where(o => !o.Inherited.IsAbstract))
                {
                    using (Renaming(o.Inherited))
                    {
                        if (b.IsAlwaysSubclass)
                        {
                            EmitPriority(w, PriorityOf(o.Inherited));
                            EmitBaseCall(w, b, o, subclass);
                        }
                        else if (b.Members.FirstOrDefault(c => c.Symbol.IsSameAs(o.Inherited)) is { } candidate)
                        {
                            EmitPriority(w, PriorityOf(o.Inherited));
                            EmitHiddenBaseCall(w, candidate, field, subclass, InitOnlySetter(o));
                        }
                    }
                }

                foreach (Candidate hidden in b.HiddenMembers)
                {
                    using (Renaming(hidden.Symbol))
                    {
                        // A plain call to a virtual one would end up in the override of a derived class.
                        bool isVirtual = b.VirtualForwarders.Any(c => c.Symbol.IsSameAs(hidden.Symbol));
                        EmitPriority(w, PriorityOf(hidden.Symbol));
                        EmitHiddenBaseCall(w, hidden, field, isVirtual ? subclass : null);
                    }
                }

                w.Close();
                w.Line();
                foreach (OverrideInfo o in b.Overrides.Where(o => o.Inherited is IMethodSymbol { IsAbstract: false } method && method.TypeParameters.Any(t => HasTwoClassConstraints(Constrained(t)))))
                {
                    using (Renaming(o.Inherited))
                    {
                        EmitUnusedBaseCall(w, b, (IMethodSymbol)o.Inherited);
                    }
                }
            }

            w.Line("#nullable restore warnings");
            w.Line();
        }

        /// <param name="ownCopies">Whether a copy that the base makes of itself keeps the base's own implementation.</param>
        private void EmitOverride(CodeWriter w, BaseInfo b, OverrideInfo o, bool ownCopies)
        {
            const string IfCopy = "this." + IsCopyName + " ? ";
            string access = AccessText(OverrideAccessibility(o.Inherited)!.Value);
            string owner = "this." + OwnerName + ".";
            switch (o.Inherited)
            {
                case IMethodSymbol method:
                {
                    string typeParameters = TypeParameterList(method.TypeParameters);
                    string parameters = string.Join(", ", method.Parameters.Select(FormatParameter));
                    string arguments = string.Join(", ", method.Parameters.Select(p => FormatArgument(p)));
                    string returns = RefReturnModifier(method.RefKind) + TypeText(method.ReturnType);
                    string prefix = RefReturnPrefix(method.RefKind);
                    w.Line($"{access} override {returns} {Escape(method.Name)}{typeParameters}({parameters}){OverrideConstraints(method.TypeParameters)}");
                    bool isBehind = IsBehindOverload(method, b);
                    bool isRanked = _rankedNames.Contains(method.Name);
                    string call = $"{Escape(method.Name)}{typeParameters}({arguments})";
                    string baseCall = isBehind ? $"this.{BaseCallName(method)}{typeParameters}({arguments})" : $"base.{call}";
                    string ownCall = isRanked ? $"{OwnCallName(method)}{typeParameters}(this.{OwnerName}{(arguments.Length == 0 ? "" : ", ")}{arguments})" : owner + call;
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
                        EmitOwnCall(OwnCallName(method) + typeParameters, method.MetadataName, RefReturnModifier(method.RefKind) + TypeText(returned), method.Parameters, Constraints(method.TypeParameters));
                    }

                    if (!method.IsAbstract)
                    {
                        w.Line();
                        w.Line($"internal {returns} {BaseCallName(method)}{typeParameters}({parameters}){Constraints(method.TypeParameters)}");
                        w.Line("    => " + (isBehind ? ExactBaseCall(method) : $"{prefix}base.{Escape(method.Name)}{typeParameters}({arguments})") + ";");
                    }

                    break;
                }

                case IPropertySymbol { IsIndexer: true } indexer:
                {
                    var own = (IPropertySymbol)o.Own;
                    string type = RefReturnModifier(indexer.RefKind) + indexer.Type.ToDisplayString(TypeFormat);
                    string prefix = RefReturnPrefix(indexer.RefKind);
                    string parameters = string.Join(", ", indexer.Parameters.Select(FormatParameter));
                    string arguments = string.Join(", ", indexer.Parameters.Select(p => FormatArgument(p)));
                    bool isBehind = IsBehindOverload(indexer, b);
                    bool isRanked = _rankedNames.Contains("this[]");
                    string baseGet = isBehind ? $"this.{BaseGetterName}({arguments})" : $"base[{arguments}]";
                    string baseSet = isBehind ? $"this.{BaseSetterName}({arguments}, value)" : $"base[{arguments}] = value";
                    string ownGet = isRanked ? $"{OwnGetterName}(this.{OwnerName}, {arguments})" : $"this.{OwnerName}[{arguments}]";
                    string ownSet = isRanked ? $"{OwnSetterName}(this.{OwnerName}, {arguments}, value)" : $"this.{OwnerName}[{arguments}] = value";
                    w.Line($"{access} override {type} this[{parameters}]");
                    w.Open();
                    if (own.GetMethod is not null && IsUsable(Getter(indexer)))
                    {
                        w.Line($"{AccessorModifier(indexer, Getter(indexer)!)}get => {prefix}" + (ownCopies ? $"({IfCopy}{prefix}{baseGet} : {prefix}{ownGet})" : ownGet) + ";");
                    }

                    if (own.SetMethod is not null && IsUsable(Setter(indexer)))
                    {
                        w.Line(AccessorModifier(indexer, Setter(indexer)!) + "set" + (ownCopies ? $$""" { if (this.{{IsCopyName}}) { {{baseSet}}; } else { {{ownSet}}; } }""" : $" => {ownSet};"));
                    }

                    w.Close();
                    if (isRanked)
                    {
                        if (own.GetMethod is not null && IsUsable(Getter(indexer)))
                        {
                            EmitOwnCall(OwnGetterName, $"get_{_targetIndexerName}", RefReturnModifier(indexer.RefKind) + TypeText(own.Type), indexer.Parameters, "");
                        }

                        if (own.SetMethod is not null && IsUsable(Setter(indexer)))
                        {
                            EmitOwnCall(OwnSetterName, $"set_{_targetIndexerName}", "void", indexer.Parameters, "", $", {TypeText(indexer.Type)} value");
                        }
                    }

                    // An indexer has no name to call it by: its base accessors are methods.
                    if (Getter(indexer) is { IsAbstract: false } && IsUsable(Getter(indexer)))
                    {
                        w.Line();
                        w.Line($"internal {type} {BaseGetterName}({parameters}) => " + (isBehind ? ExactBaseCall(Getter(indexer)!) : $"{prefix}base[{arguments}]") + ";");
                    }

                    if (Setter(indexer) is { IsAbstract: false } && IsUsable(Setter(indexer)))
                    {
                        w.Line();

                        // The value comes last, so the others can't have default values or 'params'.
                        w.Line($"internal void {BaseSetterName}({string.Concat(indexer.Parameters.Select(p => CreatingParameter(p, Escape(p.Name)) + ", "))}{type} value) => " + (isBehind ? ExactBaseCall(Setter(indexer)!) : $"base[{arguments}] = value") + ";");
                    }

                    break;
                }

                case IPropertySymbol property:
                {
                    var own = (IPropertySymbol)o.Own;
                    string type = RefReturnModifier(property.RefKind) + property.Type.ToDisplayString(TypeFormat);
                    string prefix = RefReturnPrefix(property.RefKind);
                    string name = Escape(property.Name);
                    w.Line($"{access} override {type} {name}");
                    w.Open();
                    if (own.GetMethod is not null && IsUsable(Getter(property)))
                    {
                        w.Line($"{AccessorModifier(property, Getter(property)!)}get => {prefix}" + (ownCopies ? $"({IfCopy}{prefix}base.{name} : {prefix}{owner}{name})" : owner + name) + ";");
                    }

                    if (own.SetMethod is not null && IsUsable(Setter(property)))
                    {
                        w.Line(AccessorModifier(property, Setter(property)!) + "set => " + (ownCopies ? $"_ = {IfCopy}base.{name} = value : " : "") + owner + name + " = value;");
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
                        if (Getter(property) is { IsAbstract: false } && IsUsable(Getter(property)))
                        {
                            w.Line($"get => {prefix}base.{name};");
                        }

                        if (Setter(property) is { IsAbstract: false } && IsUsable(Setter(property)))
                        {
                            w.Line($"set => base.{name} = value;");
                        }

                        if (initializer is { IsAbstract: false })
                        {
                            w.Line($"init => base.{name} = value;");
                        }

                        w.Close();
                    }

                    break;
                }

                case IEventSymbol @event:
                {
                    string type = @event.Type.ToDisplayString(TypeFormat);
                    string name = Escape(@event.Name);
                    w.Line($"{access} override event {type} {name}");
                    w.Open();
                    foreach ((string accessor, string token) in new[] { ("add", " += value;"), ("remove", " -= value;") })
                    {
                        w.Line(accessor + (ownCopies ? $$""" { if (this.{{IsCopyName}}) { base.{{name}}{{token}} } else { {{owner}}{{name}}{{token}} } }""" : $" => {owner}{name}{token}"));
                    }

                    w.Close();
                    if (!@event.IsAbstract)
                    {
                        w.Line();
                        w.Line($"internal void {BaseAdderName(@event)}({type} value) => base.{name} += value;");
                        w.Line();
                        w.Line($"internal void {BaseRemoverName(@event)}({type} value) => base.{name} -= value;");
                    }

                    break;
                }
            }

            // Calls the target's own overload of exactly these parameters.
            void EmitOwnCall(string name, string method, string returns, IEnumerable<IParameterSymbol> parameters, string constraints, string more = "")
            {
                w.Line();
                w.Line($"[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = {SymbolDisplay.FormatLiteral(method, quote: true)})]");
                w.Line($"private static extern {returns} {name}({TargetSelfName} target{string.Concat(parameters.Select(p => ", " + CreatingParameter(p)))}{more}){constraints};");
            }
        }

        /// <summary>
        /// The body of a method that calls the base's implementation of one with the same parameters. C# has no way to write
        /// that if <c>base.Load(1)</c> means another overload, so the IL weaver replaces it, which looks for the text.
        /// </summary>
        private static string ExactBaseCall(IMethodSymbol method) =>
            "throw new global::System.NotSupportedException(" + SymbolDisplay.FormatLiteral(ExactBaseCallMarker + method.MetadataName, quote: true) + ")";

        private const string ExactBaseCallMarker = "base call: ";

        private static string OwnCallName(ISymbol member) => $"__Own_{member.Name}";

        private const string OwnGetterName = "__Own_get_Item";

        private const string OwnSetterName = "__Own_set_Item";

        private string _targetIndexerName = "Item";

        /// <summary>An accessor's own modifier (<c>protected set</c>), when it differs from its property's.</summary>
        private string AccessorModifier(IPropertySymbol property, IMethodSymbol accessor) =>
            OverrideAccessibility(accessor) is { } access && access != OverrideAccessibility(property) ? AccessText(access) + " " : "";

        /// <summary>Whether a subclass here can call and override the accessor (not a <c>private set</c>).</summary>
        private bool IsUsable(IMethodSymbol? accessor) => accessor is { IsInitOnly: false } && OverrideAccessibility(accessor) is not null;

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
        /// The interface can't repeat the constraints of the target's override exactly, so C# mustn't take that one as its
        /// implementation (CS0425). It takes this one, which nothing calls: <c>base.Member(…)</c> runs the interface's own code.
        /// </summary>
        private void EmitUnusedBaseCall(CodeWriter w, BaseInfo b, IMethodSymbol method)
        {
            string typeParameters = TypeParameterList(method.TypeParameters);
            w.Line($"{RefReturnModifier(method.RefKind)}{TypeText(method.ReturnType)} {b.BaseCallsName}.{Escape(method.Name)}{typeParameters}"
                + "(" + string.Join(", ", method.Parameters.Select(FormatParameter)) + ")" + OverrideConstraints(method.TypeParameters));
            w.Line("    => throw new global::System.NotSupportedException();");
            w.Line();
        }

        private void EmitBaseCall(CodeWriter w, BaseInfo b, OverrideInfo o, string subclass)
        {
            switch (o.Inherited)
            {
                case IMethodSymbol method:
                {
                    string typeParameters = TypeParameterList(method.TypeParameters);
                    w.Line($"{RefReturnModifier(method.RefKind)}{TypeText(method.ReturnType)} {Escape(method.Name)}{typeParameters}"
                        + "(" + string.Join(", ", method.Parameters.Select(FormatParameter)) + ")" + Constraints(method.TypeParameters));
                    w.Line($"    => {RefReturnPrefix(method.RefKind)}{subclass}.{BaseCallName(method)}{typeParameters}"
                        + "(" + string.Join(", ", method.Parameters.Select(p => FormatArgument(p))) + ");");
                    break;
                }

                case IPropertySymbol { IsIndexer: true } indexer:
                {
                    string arguments = string.Join(", ", indexer.Parameters.Select(p => FormatArgument(p)));
                    w.Line($"{RefReturnModifier(indexer.RefKind)}{indexer.Type.ToDisplayString(TypeFormat)} this[{string.Join(", ", indexer.Parameters.Select(FormatParameter))}]");
                    w.Open();
                    if (Getter(indexer) is { IsAbstract: false } && IsUsable(Getter(indexer)))
                    {
                        w.Line($"get => {RefReturnPrefix(indexer.RefKind)}{subclass}.{BaseGetterName}({arguments});");
                    }

                    if (Setter(indexer) is { IsAbstract: false } && IsUsable(Setter(indexer)))
                    {
                        w.Line($"set => {subclass}.{BaseSetterName}({arguments}{(arguments.Length == 0 ? "" : ", ")}value);");
                    }

                    w.Close();
                    break;
                }

                case IPropertySymbol property:
                {
                    w.Line($"{RefReturnModifier(property.RefKind)}{property.Type.ToDisplayString(TypeFormat)} {Escape(property.Name)}");
                    w.Open();
                    if (Getter(property) is { IsAbstract: false } && IsUsable(Getter(property)))
                    {
                        w.Line($"get => {RefReturnPrefix(property.RefKind)}{subclass}.{BaseCallName(property)};");
                    }

                    if (Setter(property) is { IsAbstract: false } && IsUsable(Setter(property)))
                    {
                        w.Line($"set => {subclass}.{BaseCallName(property)} = value;");
                    }

                    if (InitOnlySetter(o) is { IsAbstract: false })
                    {
                        w.Line($"init => {b.OverridesName}.{BaseInitializerName(property)}({subclass}, value);");
                    }

                    w.Close();
                    break;
                }

                case IEventSymbol @event:
                {
                    w.Line($"event {@event.Type.ToDisplayString(TypeFormat)} {Escape(@event.Name)}");
                    w.Open();
                    EmitEventAccessors(w, b, @event, implements: null, $"{subclass}.{BaseAdderName(@event)}(value);", $"{subclass}.{BaseRemoverName(@event)}(value);");
                    w.Close();
                    break;
                }
            }
        }

        /// <summary>
        /// The same for a member that isn't overridden: a call to the base as it is. <c>sealed</c>, so that the target's
        /// member of that name doesn't implement it (and gets no warnings about it).
        /// </summary>
        /// <param name="subclass">For a member that derived classes can override: the base as the generated subclass.</param>
        /// <param name="initializer">The <c>init</c> accessor that the target overrides, if there is one.</param>
        private void EmitHiddenBaseCall(CodeWriter w, Candidate candidate, string field, string? subclass, IMethodSymbol? initializer = null)
        {
            switch (candidate.Symbol)
            {
                case IMethodSymbol method:
                {
                    string typeParameters = TypeParameterList(method.TypeParameters);
                    string arguments = string.Join(", ", method.Parameters.Select(p => FormatArgument(p)));
                    w.Line($"sealed {RefReturnModifier(method.RefKind)}{TypeText(method.ReturnType)} {Escape(method.Name)}{typeParameters}"
                        + "(" + string.Join(", ", method.Parameters.Select(FormatParameter)) + ")" + Constraints(method.TypeParameters));
                    EmitCall(w, candidate, method, subclass, $"{BaseCallName(method)}{typeParameters}({arguments})",
                        Reach(candidate, method, field, $"{field}.{Escape(method.Name)}{typeParameters}({arguments})", arguments, typeParameters));
                    break;
                }

                case IPropertySymbol property:
                {
                    string arguments = string.Join(", ", property.Parameters.Select(p => FormatArgument(p)));
                    string target = field + (property.IsIndexer ? $"[{arguments}]" : "." + Escape(property.Name));
                    IMethodSymbol? getter = Getter(property) is { } g && IsReachable(g) ? g : null;
                    IMethodSymbol? setter = Setter(property) is { IsInitOnly: false } s && IsReachable(s) && !candidate.GetOnly ? s : null;
                    w.Line($"sealed {RefReturnModifier(property.RefKind)}{property.Type.ToDisplayString(TypeFormat)} "
                        + (property.IsIndexer ? $"this[{string.Join(", ", property.Parameters.Select(FormatParameter))}]" : Escape(property.Name)));
                    w.Open();
                    if (getter is not null)
                    {
                        w.Line("get => " + BaseGet(candidate, property, subclass, arguments, Reach(candidate, getter, field, target, arguments)) + ";");
                    }

                    if (setter is not null)
                    {
                        string values = $"{arguments}{(arguments.Length == 0 ? "" : ", ")}value";
                        w.Line(BaseSet(candidate, property, subclass, values, Reach(candidate, setter, field, $"{target} = value", values)));
                    }

                    if (initializer is not null)
                    {
                        w.Line($$"""init { if ({{subclass}} is { } __subclass) { {{candidate.Base.OverridesName}}.{{BaseInitializerName(property)}}(__subclass, value); } else { """
                            + (InitStatement(candidate, property, receiver: field) ?? "throw new global::System.NotSupportedException()") + "; } }");
                    }

                    w.Close();
                    break;
                }

                case IFieldSymbol member:
                {
                    string target = Reach(candidate, member, field, $"{field}.{Escape(member.Name)}", "");
                    w.Line($"sealed {member.Type.ToDisplayString(TypeFormat)} {Escape(member.Name)}");
                    w.Open();
                    w.Line($"get => {target};");
                    if (!member.IsReadOnly && !candidate.GetOnly)
                    {
                        w.Line($"set => {target} = value;");
                    }

                    w.Close();
                    break;
                }

                case IEventSymbol @event:
                {
                    string target = $"{field}.{Escape(@event.Name)}";
                    w.Line($"sealed event {@event.Type.ToDisplayString(TypeFormat)} {Escape(@event.Name)}");
                    w.Open();
                    EmitEventAccessors(
                        w, candidate.Base, @event, implements: null,
                        AccessorBody(candidate, subclass, BaseAdderName(@event) + "(value)", Reach(candidate, @event.AddMethod!, field, $"{target} += value", "value")),
                        AccessorBody(candidate, subclass, BaseRemoverName(@event) + "(value)", Reach(candidate, @event.RemoveMethod!, field, $"{target} -= value", "value")));
                    w.Close();
                    break;
                }
            }
        }

        // A member that derived classes can override is called on the subclass without its own dispatch. A base that isn't the
        // subclass (in an object of the target itself, or passed in) is called as usual.

        /// <summary>The body of a method that calls the base's own implementation.</summary>
        private static void EmitCall(CodeWriter w, Candidate candidate, IMethodSymbol method, string? subclass, string own, string plain)
        {
            string prefix = RefReturnPrefix(method.RefKind);
            if (subclass is null || candidate.Base.IsAlwaysSubclass)
            {
                w.Line($"    => {prefix}" + (subclass is null ? plain : $"{subclass}.{own}") + ";");
                return;
            }

            w.Open();
            w.Line($$"""if ({{subclass}} is { } __subclass)""");
            w.Open();
            w.Line((method.ReturnsVoid ? "" : $"return {prefix}") + "__subclass." + own + ";");
            if (method.ReturnsVoid)
            {
                w.Line("return;");
            }

            w.Close();
            w.Line();
            w.Line((method.ReturnsVoid ? "" : $"return {prefix}") + plain + ";");
            w.Close();
        }

        private static string BaseGet(Candidate candidate, IPropertySymbol property, string? subclass, string arguments, string plain)
        {
            string prefix = RefReturnPrefix(property.RefKind);
            string own = property.IsIndexer ? $"{BaseGetterName}({arguments})" : BaseCallName(property);
            return prefix + (subclass is null ? plain
                : candidate.Base.IsAlwaysSubclass ? $"{subclass}.{own}"
                : $$"""({{subclass}} is { } __subclass ? {{prefix}}__subclass.{{own}} : {{prefix}}{{plain}})""");
        }

        private static string BaseSet(Candidate candidate, IPropertySymbol property, string? subclass, string values, string plain) =>
            BaseAccessor("set", candidate, subclass, property.IsIndexer ? $"{BaseSetterName}({values})" : BaseCallName(property) + " = value", plain);

        private static string BaseAccessor(string accessor, Candidate candidate, string? subclass, string own, string plain) =>
            Accessor(accessor, AccessorBody(candidate, subclass, own, plain));

        /// <summary>The statement of an accessor that returns nothing.</summary>
        private static string AccessorBody(Candidate candidate, string? subclass, string own, string plain) =>
            subclass is null ? $"{plain};"
            : candidate.Base.IsAlwaysSubclass ? $"{subclass}.{own};"
            : $$"""if ({{subclass}} is { } __subclass) { __subclass.{{own}}; } else { {{plain}}; }""";

        private static string Accessor(string accessor, string body) =>
            body.StartsWith("if (", System.StringComparison.Ordinal) ? $$"""{{accessor}} { {{body}} }""" : $"{accessor} => {body}";

        private static string BaseCallName(ISymbol member) => $"__Base_{member.Name}";

        /// <summary>Starts a comment line naming an override this run decided on; the compiler extension looks for it.</summary>
        private const string CheckedOverrideMarker = "// checked override: ";

        private const string BaseGetterName = "__Base_get_Item";

        private const string BaseSetterName = "__Base_set_Item";

        private static string BaseAdderName(IEventSymbol @event) => $"__Base_add_{@event.Name}";

        private static string BaseRemoverName(IEventSymbol @event) => $"__Base_remove_{@event.Name}";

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
