using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace MultipleInheritance;

/// <summary>
/// Expression trees: <c>x =&gt; x is Boat</c> as an <see cref="Expression{TDelegate}"/>. .NET compiles them itself, when the
/// program runs, so the IL weaver can't change the tests in them. It has the code that compiles them call this class
/// instead. The trees stay as they were written, because Entity Framework and others translate them.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class InheritanceExpressions
{
    // What .NET's own AsQueryable says.
    private const string Unreferenced = "Enumerating in-memory collections as IQueryable can require unreferenced code because expressions referencing IQueryable extension methods can get rebound to IEnumerable extension methods.";
    private const string Dynamic = "Enumerating in-memory collections as IQueryable can require creating new generic types or methods, which requires creating code at runtime.";

    /// <summary>Replacement for <see cref="Expression{TDelegate}.Compile()"/>.</summary>
    public static TDelegate Compile<TDelegate>(Expression<TDelegate> expression) => WithBases(expression).Compile();

    /// <summary>Replacement for <see cref="Expression{TDelegate}.Compile(bool)"/>.</summary>
    public static TDelegate Compile<TDelegate>(Expression<TDelegate> expression, bool preferInterpretation) => WithBases(expression).Compile(preferInterpretation);

    /// <summary>Replacement for <see cref="LambdaExpression.Compile()"/>.</summary>
    public static Delegate Compile(LambdaExpression expression) => WithBases(expression).Compile();

    /// <summary>Replacement for <see cref="LambdaExpression.Compile(bool)"/>.</summary>
    public static Delegate Compile(LambdaExpression expression, bool preferInterpretation) => WithBases(expression).Compile(preferInterpretation);

    /// <summary>Replacement for <see cref="Queryable.AsQueryable{TElement}(IEnumerable{TElement})"/>.</summary>
    [RequiresUnreferencedCode(Unreferenced)]
    [RequiresDynamicCode(Dynamic)]
    public static IQueryable<T> AsQueryable<T>(IEnumerable<T> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source as IQueryable<T> ?? new Query<T>(source);
    }

    /// <summary>
    /// Replacement for <see cref="Expression.Convert(Expression, Type)"/>. For <c>(AmphibiousCar)boat</c>, where .NET knows no
    /// conversion, the cast goes through <c>object</c>.
    /// </summary>
    public static UnaryExpression Convert(Expression expression, Type type)
    {
        try
        {
            return Expression.Convert(expression, type);
        }
        catch (InvalidOperationException) when (!expression.Type.IsValueType && !type.IsValueType)
        {
            return Expression.Convert(Expression.Convert(expression, typeof(object)), type);
        }
    }

    /// <summary>Replacement for <see cref="Expression.ConvertChecked(Expression, Type)"/>.</summary>
    public static UnaryExpression ConvertChecked(Expression expression, Type type) =>
        expression is { Type.IsValueType: false } && type is { IsValueType: false } ? Convert(expression, type) : Expression.ConvertChecked(expression, type);

    private static T WithBases<T>(T expression)
        where T : Expression => (T)new TypeTests().Visit(expression);

    /// <summary>What <c>value is type</c> and <c>value as type</c> look at.</summary>
    private static object? FindOrNull(object? value, Type type) =>
        value is null || type.IsInstanceOfType(value) ? value : InheritanceRuntime.FindBase(value, type);

    /// <summary>What a cast looks at. If there's no such base, the cast itself throws the usual exception.</summary>
    private static object? FindOrSame(object? value, Type type) => FindOrNull(value, type) ?? value;

    private static readonly MethodInfo FindOrNullMethod = ((Func<object?, Type, object?>)FindOrNull).Method;

    private static readonly MethodInfo FindOrSameMethod = ((Func<object?, Type, object?>)FindOrSame).Method;

    /// <summary>Has every type test and cast of a tree look for embedded bases first.</summary>
    private class TypeTests : ExpressionVisitor
    {
        protected override Expression VisitTypeBinary(TypeBinaryExpression node)
        {
            Expression tested = Visit(node.Expression);
            return node.NodeType == ExpressionType.TypeIs && CanLeadToBase(tested.Type, node.TypeOperand)
                ? Expression.TypeIs(Found(FindOrNullMethod, tested, node.TypeOperand), node.TypeOperand)
                : node.Update(tested);
        }

        protected override Expression VisitUnary(UnaryExpression node)
        {
            if (node is not { NodeType: ExpressionType.TypeAs or ExpressionType.Convert or ExpressionType.ConvertChecked, Method: null } || !CanLeadToBase(node.Operand.Type, node.Type))
            {
                return base.VisitUnary(node);
            }

            Expression operand = Visit(node.Operand);
            return node.NodeType == ExpressionType.TypeAs
                ? Expression.TypeAs(Found(FindOrNullMethod, operand, node.Type), node.Type)
                : Expression.Convert(Found(FindOrSameMethod, operand, node.Type), node.Type);
        }

        private static bool CanLeadToBase(Type source, Type type) => !source.IsValueType && !type.IsAssignableFrom(source);

        private static MethodCallExpression Found(MethodInfo method, Expression value, Type type) => Expression.Call(method, value, Expression.Constant(type, typeof(Type)));
    }

    /// <summary>
    /// What <c>AsQueryable()</c> makes of a list. It is .NET's own query, only that its trees are changed before they run.
    /// </summary>
    [RequiresUnreferencedCode(Unreferenced)]
    [RequiresDynamicCode(Dynamic)]
    private sealed class Query<T> : EnumerableQuery<T>, IOrderedQueryable<T>, IQueryProvider
    {
        private readonly bool _isSource;
        private IQueryable<T>? _changed;

        public Query(IEnumerable<T> source)
            : base(source) => _isSource = true;

        public Query(Expression expression)
            : base(expression)
        {
        }

        IQueryProvider IQueryable.Provider => this;

        IQueryable IQueryProvider.CreateQuery(Expression expression)
        {
            ArgumentNullException.ThrowIfNull(expression);
            Type element = ElementType(expression.Type) ?? throw new ArgumentException("The expression is not a query.", nameof(expression));
            return (IQueryable)Activator.CreateInstance(typeof(Query<>).MakeGenericType(element), expression)!;
        }

        IQueryable<TElement> IQueryProvider.CreateQuery<TElement>(Expression expression)
        {
            ArgumentNullException.ThrowIfNull(expression);
            return expression.Type.IsAssignableTo(typeof(IQueryable<TElement>))
                ? new Query<TElement>(expression)
                : throw new ArgumentException("The expression is not a query of that type.", nameof(expression));
        }

        object? IQueryProvider.Execute(Expression expression) => Plain.Execute(Change(expression));

        TResult IQueryProvider.Execute<TResult>(Expression expression) => Plain.Execute<TResult>(Change(expression));

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => Changed.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => Changed.GetEnumerator();

        // .NET replaces the source in the expression, this object, by the list.
        private IQueryable<T> Changed => _changed ??= Plain.CreateQuery<T>(_isSource ? ((IQueryable)this).Expression : Change(((IQueryable)this).Expression));

        private static IQueryProvider Plain => new EnumerableQuery<T>([]);

        private static Expression Change(Expression expression) => new QueryTypeTests().Visit(expression);
    }

    /// <summary>The same for <c>OfType</c> and <c>Cast</c> of a query, which .NET runs as those of <see cref="Enumerable"/>.</summary>
    [RequiresUnreferencedCode(Unreferenced)]
    [RequiresDynamicCode(Dynamic)]
    private sealed class QueryTypeTests : TypeTests
    {
        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (node is not { Method: { IsGenericMethod: true, Name: nameof(Queryable.OfType) or nameof(Queryable.Cast) } method, Arguments: [var argument] }
                || method.DeclaringType != typeof(Queryable)
                || ElementType(argument.Type) is not { } element
                || element.IsValueType)
            {
                return base.VisitMethodCall(node);
            }

            // source.OfType<Boat>() is source.Where(x => x is Boat).Select(x => (Boat)x).
            Type type = method.GetGenericArguments()[0];
            Expression source = Visit(argument);
            if (method.Name == nameof(Queryable.OfType))
            {
                source = Call(nameof(Queryable.Where), [element], source, x => Expression.TypeIs(x, type));
            }

            return Call(nameof(Queryable.Select), [element, type], source, x => Expression.Convert(Expression.Convert(x, typeof(object)), type));

            Expression Call(string name, Type[] types, Expression source, Func<Expression, Expression> body)
            {
                ParameterExpression x = Expression.Parameter(element, "x");
                return Expression.Call(typeof(Queryable), name, types, source, Expression.Quote(Visit(Expression.Lambda(body(x), x))));
            }
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Only the types of queries, whose interfaces are used.")]
    private static Type? ElementType(Type type) =>
        type.GetInterfaces().Prepend(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQueryable<>))?.GetGenericArguments()[0];
}
