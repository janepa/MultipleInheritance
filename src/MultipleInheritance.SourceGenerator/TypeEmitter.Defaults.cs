using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MultipleInheritance.SourceGenerator;

/// <content>What each base is called, and how it's created if nobody passes one in.</content>
internal static partial class TypeEmitter
{
    private sealed partial class Builder
    {
        /// <summary>Decides what the generated part calls each base, and how the base is created.</summary>
        private void PrepareBases(List<BaseInfo> bases, MemberSet existing)
        {
            var usedParameterNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (IParameterSymbol parameter in PrimaryConstructor()?.Parameters ?? Enumerable.Empty<IParameterSymbol>())
            {
                usedParameterNames.Add(parameter.Name);
            }

            usedParameterNames.UnionWith(RealBaseConstructors().SelectMany(c => c.Parameters).Select(p => p.Name));
            foreach (BaseInfo info in bases)
            {
                string simpleName = info.Type.Name;
                bool duplicateName = bases.Count(b => b.Type.Name == simpleName) > 1;
                string suffix = duplicateName ? info.Index.ToString(CultureInfo.InvariantCulture) : "";

                string accessor = $"As{simpleName}{suffix}";
                if (!existing.Contains(accessor))
                {
                    info.AccessorName = accessor;
                    existing.OtherNames.Add(accessor);
                }

                string parameter = char.ToLowerInvariant(simpleName[0]) + simpleName.Substring(1) + suffix;
                while (!usedParameterNames.Add(parameter))
                {
                    parameter += "_";
                }

                info.ParameterName = parameter;
                info.OverridesName = $"{SharedNames.OverridesTypePrefix}{simpleName}{suffix}";
                info.BaseCallsName = $"{SharedNames.BaseCallsTypePrefix}{simpleName}{suffix}";

                ChooseDefault(info);
                ChooseCreatingConstructors(info);
            }
        }

        /// <summary>The field initializer of a base, used by every constructor that does not chain to another one.</summary>
        private void ChooseDefault(BaseInfo info)
        {
            if (info.IsAlwaysSubclass)
            {
                info.HasDefaultInitializer = true; // created on first use, as the subclass
                info.CanBeSubclass = _languageVersion >= LanguageVersion.CSharp12;
            }
            else if (info.IsValueType)
            {
                bool hasExplicitParameterless = info.Type.InstanceConstructors
                    .Any(c => c.Parameters.Length == 0 && !c.IsImplicitlyDeclared);
                if (hasExplicitParameterless && !HasRequiredMembers(info.Type))
                {
                    info.InitializerExpression = $"new {info.Display}()";
                }

                info.HasDefaultInitializer = true;
            }
            else if (IsDefaultConstructible(info.Type))
            {
                info.InitializerExpression = $"new {info.Display}()";
                info.HasDefaultInitializer = true;
            }
            else if (NullArgumentsConstructor(info.Type) is { } constructor)
            {
                // 'new WeakReference(null)': a constructor whose parameters all accept null.
                IEnumerable<string> arguments = constructor.Parameters
                    .Where(p => !p.IsOptional && !p.IsParams)
                    .Select(p => $"default({p.Type.ToDisplayString(TypeFormat)})");
                info.InitializerExpression = $"new {info.Display}({string.Join(", ", arguments)})";
                info.HasDefaultInitializer = true;
            }
            else if (!info.IsOverridden && SharedDefault(info.Type) is { } shared)
            {
                // 'TimeZoneInfo.Utc', 'TimeProvider.System', 'DBNull.Value': the type's own default instance.
                info.InitializerExpression = $"{info.Display}.{Escape(shared.Name)}";
                info.HasDefaultInitializer = true;
                info.IsSharedDefault = true;
            }
            else if (info.IsCreatedAsSubclass || info.IsCreatedAsEmptySubclass)
            {
                info.InitializerExpression = $"new {info.OverridesName}{(info.IsCreatedAsSubclass ? "(owner)" : "()")}";
                info.HasDefaultInitializer = true;
            }
        }

        /// <summary>
        /// Whether a derived class, or a constructor of the target, can have the base created as the generated subclass, and with
        /// which constructors.
        /// </summary>
        private void ChooseCreatingConstructors(BaseInfo info)
        {
            if (info is { IsValueType: false, IsAlwaysSubclass: false, IsSharedDefault: false } && !_targetIsStruct && _languageVersion >= LanguageVersion.CSharp12)
            {
                info.BaseConstructorArguments = info.InitializerExpression is null ? null : SubclassConstructorArguments(info.Type);
                if (info.InitializerExpression is null || info.BaseConstructorArguments is not null)
                {
                    info.CreatingConstructors.AddRange(CreatingConstructors(info.Type));
                }

                info.CanBeSubclass = info.BaseConstructorArguments is not null || info.CreatingConstructors.Count > 0;
            }
        }

        /// <summary>Names of static members that hold a type's default instance, in order of preference.</summary>
        private static readonly string[] SharedDefaultNames = ["Empty", "Default", "Instance", "Value", "Null", "System", "Utc", "Invariant", "InvariantCulture"];

        /// <summary>A non-abstract type's accessible constructor whose required parameters all accept null.</summary>
        private IMethodSymbol? NullArgumentsConstructor(INamedTypeSymbol type)
        {
            if (type.IsAbstract || HasRequiredMembers(type))
            {
                return null;
            }

            return type.InstanceConstructors
                .Where(c => c.Parameters.Length > 0 && !IsObsolete(c) && c.Parameters.All(AcceptsNull))
                .OrderBy(c => c.Parameters.Length)
                .FirstOrDefault(c => _compilation.IsSymbolAccessibleWithin(c, _target));
        }

        private static bool AcceptsNull(IParameterSymbol p) =>
            p.IsOptional || p.IsParams
            || p.RefKind == RefKind.None
                && (p.Type is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.Annotated }
                    || p.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T);

        /// <summary>A static, read-only member of the type that holds an instance of it, like <c>TimeZoneInfo.Utc</c>.</summary>
        private ISymbol? SharedDefault(INamedTypeSymbol type)
        {
            foreach (string name in SharedDefaultNames)
            {
                foreach (ISymbol member in type.GetMembers(name))
                {
                    ITypeSymbol? memberType = member switch
                    {
                        IFieldSymbol { IsStatic: true, IsReadOnly: true } field => field.Type,
                        IPropertySymbol { IsStatic: true, IsIndexer: false, GetMethod: not null, SetMethod: null, ReturnsByRef: false, ReturnsByRefReadonly: false } property => property.Type,
                        _ => null,
                    };
                    if (memberType is not null
                        && memberType.IsSameAs(type)
                        && !IsObsolete(member)
                        && _compilation.IsSymbolAccessibleWithin(member, _target))
                    {
                        return member;
                    }
                }
            }

            return null;
        }

        /// <summary>The constructor that <c>new T()</c> or <c>: base()</c> calls; null if arguments are needed.</summary>
        private IMethodSymbol? ConstructorWithoutArguments(INamedTypeSymbol type) =>
            NeedsBases(type) ? null : type.InstanceConstructors
                .Where(c => c.Parameters.All(p => p.IsOptional || p.IsParams) && !IsObsoleteError(c))
                .OrderBy(c => c.Parameters.Length)
                .FirstOrDefault(c => _compilation.IsSymbolAccessibleWithin(c, _target));

        /// <summary>The types that <see cref="NeedsBases"/> is looking at.</summary>
        private readonly HashSet<INamedTypeSymbol> _needsBases = [with(SymbolEqualityComparer.Default)];

        /// <summary>
        /// Whether a type of this compilation that declares no constructor will get one that takes some of its bases,
        /// because they have no default. It isn't visible here: the type still seems to have C#'s parameterless one.
        /// </summary>
        private bool NeedsBases(INamedTypeSymbol type)
        {
            if (type.TypeKind != TypeKind.Class
                || !type.ContainingAssembly.IsSameAs(_compilation.Assembly)
                || type.InstanceConstructors.Any(c => !c.IsImplicitlyDeclared)
                || !_needsBases.Add(type))
            {
                return false;
            }

            try
            {
                // One with overrides is created as the generated subclass, and so is an abstract one that has all its members.
                return EmbeddedBases(type).Any(b => b.TypeKind == TypeKind.Class
                        && !IsDefaultConstructible(b) && NullArgumentsConstructor(b) is null && SharedDefault(b) is null
                        && !(b.IsAbstract && SubclassConstructorArguments(b) is not null && (type.IsAbstract || UnimplementedMembers(b, []).Count == 0)))
                    && !type.GetMembers().Any(m => m.OverridesNothing);
            }
            finally
            {
                _needsBases.Remove(type);
            }
        }

        /// <summary>
        /// The constructors of the real base class that the generated ones pass arguments to, when it has none without:
        /// <c>class Van(string model)</c>. Empty when <c>: base()</c> works, and for a type with a primary constructor,
        /// which has the arguments in its base list.
        /// </summary>
        private List<IMethodSymbol> RealBaseConstructors()
        {
            if (!RealBaseNeedsArguments() || PrimaryConstructor() is not null)
            {
                return [];
            }

            INamedTypeSymbol type = _target.BaseType!;
            return type.InstanceConstructors
                .Where(c => c.Parameters.Length > 0 && !c.IsVararg && !IsObsoleteError(c)
                    && c.Parameters.All(p => IsForwardable(p.Type))
                    && !CopiesARecord(c)
                    && _compilation.IsSymbolAccessibleWithin(c, _target))
                .ToList();
        }

        private bool RealBaseNeedsArguments() =>
            !_targetIsStruct && _target.BaseType is { TypeKind: TypeKind.Class, SpecialType: not SpecialType.System_Object } type
            && ConstructorWithoutArguments(type) is null;

        private bool IsDefaultConstructible(INamedTypeSymbol type)
        {
            if (type.IsAbstract)
            {
                return false;
            }

            IMethodSymbol? constructor = ConstructorWithoutArguments(type);
            if (constructor is null)
            {
                return false;
            }

            bool setsRequired = constructor.GetAttributes()
                .Any(a => a.AttributeClass?.Name == "SetsRequiredMembersAttribute");
            return setsRequired || !HasRequiredMembers(type);
        }

        private static bool HasRequiredMembers(INamedTypeSymbol type)
        {
            foreach (INamedTypeSymbol current in type.SelfAndBaseTypes)
            {
                foreach (ISymbol member in current.GetMembers())
                {
                    if (member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true })
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
