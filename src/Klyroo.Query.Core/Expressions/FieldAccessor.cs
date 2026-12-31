using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Klyroo.Query;

/// <summary>
/// A field of the row type as an expression (<c>e =&gt; e.Department.Name</c>). It can be bound to any parameter in its exact declared CLR type
/// (without runtime <c>Nullable&lt;&gt;.MakeGenericType</c> lifting), generate null-checks for intermediate hops and nullable leaves, and guard
/// in-memory predicate and getter evaluation along member chains.
/// </summary>
internal sealed class FieldAccessor
{
    private FieldAccessor(LambdaExpression lambda, Expression body, MemberInfo[]? chain, bool guardRoot)
    {
        GuardRoot = guardRoot;
        Lambda = lambda;
        Body = body;
        Chain = chain;
        Type = body.Type;
        UnderlyingType = Nullable.GetUnderlyingType(Type) ?? Type;
        IsLeafNullable = !Type.IsValueType || Nullable.GetUnderlyingType(Type) is not null;
        Path = chain is null ? null : string.Join('.', chain.Select(m => m.Name));
    }

    /// <summary>Whether the root of the chain (the lambda parameter) is null-checked too: true for the elements of a collection, which can be null.</summary>
    public bool GuardRoot { get; }

    public LambdaExpression Lambda { get; }

    /// <summary>The body without a boxing or lifting conversion around a member access.</summary>
    public Expression Body { get; }

    /// <summary>The property or field chain from the row to the value, or <see langword="null"/> when the body is something else (a call, an operator).</summary>
    public MemberInfo[]? Chain { get; }

    /// <summary>The exact CLR type of <see cref="Body"/>.</summary>
    public Type Type { get; }

    /// <summary>The type without <see cref="Nullable{T}"/>.</summary>
    public Type UnderlyingType { get; }

    /// <summary>Whether <see cref="Type"/> itself can hold <see langword="null"/> (a reference type or <see cref="Nullable{T}"/>).</summary>
    public bool IsLeafNullable { get; }

    /// <summary>The members joined with dots (<c>Department.Name</c>), or <see langword="null"/>.</summary>
    public string? Path { get; }

    /// <summary>The default stable key: the path with each segment in camelCase (<c>department.name</c>), or <see langword="null"/> when the body is not a member chain.</summary>
    public string? DefaultKey => Path is null ? null : string.Join('.', Path.Split('.').Select(CamelCase));

    public static FieldAccessor Create(LambdaExpression lambda, bool guardRoot = false)
    {
        ArgumentNullException.ThrowIfNull(lambda);
        var body = lambda.Body;
        // A boxing or lifting conversion around a member access (e => (object)e.Age) is dropped so comparisons use the member's real type.
        while (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } u && u.Operand is MemberExpression)
            body = u.Operand;

        MemberInfo[]? chain = null;
        var members = new List<MemberInfo>();
        var current = body;
        while (current is MemberExpression member)
        {
            members.Add(member.Member);
            current = member.Expression;
        }
        if (members.Count > 0 && current == lambda.Parameters[0])
        {
            members.Reverse();
            chain = [.. members];
        }
        return new FieldAccessor(lambda, body, chain, guardRoot);
    }

    /// <summary>The raw expression of the field bound to <paramref name="parameter"/> in its declared <see cref="Type"/>.</summary>
    public Expression BindRaw(Expression parameter) =>
        new ParameterReplacer(Lambda.Parameters[0], parameter).Visit(Body);

    /// <summary>The expression of the field boxed to <see cref="object"/>, null-safe along the chain when <paramref name="nullSafe"/> is set.</summary>
    public Expression BindBoxed(Expression parameter, bool nullSafe)
    {
        if (nullSafe && Chain is not null) return GuardBoxed(parameter, 0);
        var raw = BindRaw(parameter);
        return raw.Type == typeof(object) ? raw : Expression.Convert(raw, typeof(object));
    }

    /// <summary>
    /// A short-circuiting <c>hop0 != null &amp;&amp; hop1 != null</c> guard covering every nullable intermediate hop (and the root if <see cref="GuardRoot"/>),
    /// or <see langword="null"/> when no parent hop can be null.
    /// </summary>
    public Expression? ParentNotNullCheck(Expression parameter)
    {
        if (Chain is null) return null;
        Expression? guard = null;
        var current = parameter;
        for (var i = 0; i < Chain.Length; i++)
        {
            if ((i > 0 || GuardRoot) && IsNullableType(current.Type))
            {
                var notNull = Expression.NotEqual(current, Expression.Constant(null, current.Type));
                guard = guard is null ? notNull : Expression.AndAlso(guard, notNull);
            }
            current = Expression.MakeMemberAccess(current, Chain[i]);
        }
        return guard;
    }

    /// <summary>
    /// A short-circuiting <c>hop0 == null || hop1 == null</c> check covering every nullable intermediate hop (and the root if <see cref="GuardRoot"/>),
    /// or <see langword="null"/> when no parent hop can be null.
    /// </summary>
    public Expression? ParentNullCheck(Expression parameter)
    {
        if (Chain is null) return null;
        Expression? check = null;
        var current = parameter;
        for (var i = 0; i < Chain.Length; i++)
        {
            if ((i > 0 || GuardRoot) && IsNullableType(current.Type))
            {
                var isNull = Expression.Equal(current, Expression.Constant(null, current.Type));
                check = check is null ? isNull : Expression.OrElse(check, isNull);
            }
            current = Expression.MakeMemberAccess(current, Chain[i]);
        }
        return check;
    }

    /// <summary>
    /// An expression that evaluates to <see langword="true"/> when the field value is null (either via a null intermediate hop or a null leaf),
    /// or <see langword="null"/> when the field can never be null (e.g. a single-hop non-nullable value type).
    /// </summary>
    public Expression? IsNullExpression(Expression parameter, bool nullSafe)
    {
        var parentNull = ParentNullCheck(parameter);
        if (!IsLeafNullable) return parentNull;
        var leafNull = Expression.Equal(BindRaw(parameter), Expression.Constant(null, Type));
        if (parentNull is null) return leafNull;
        // In memory, parentNull must precede leafNull to avoid NullReferenceException; in SQL, parentNull || leafNull also translates cleanly.
        return nullSafe ? Expression.OrElse(parentNull, leafNull) : leafNull;
    }

    /// <summary>Evaluates <paramref name="perValue"/> on the raw field expression, guarded against null intermediate hops when <paramref name="nullSafe"/> is set.</summary>
    public Expression GuardPredicate(Expression parameter, bool nullSafe, Func<Expression, Expression> perValue)
    {
        var raw = BindRaw(parameter);
        var body = perValue(raw);
        if (!nullSafe) return body;
        var parentNotNull = ParentNotNullCheck(parameter);
        return parentNotNull is null ? body : Expression.AndAlso(parentNotNull, body);
    }

    private Expression GuardBoxed(Expression current, int index)
    {
        var chain = Chain!;
        if (index == chain.Length)
            return current.Type == typeof(object) ? current : Expression.Convert(current, typeof(object));
        if ((index > 0 || GuardRoot) && IsNullableType(current.Type))
        {
            var next = Expression.MakeMemberAccess(current, chain[index]);
            return Expression.Condition(
                Expression.Equal(current, Expression.Constant(null, current.Type)),
                Expression.Constant(null, typeof(object)),
                GuardBoxed(next, index + 1));
        }
        return GuardBoxed(Expression.MakeMemberAccess(current, chain[index]), index + 1);
    }

    private static bool IsNullableType(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

    internal static string CamelCase(string name) =>
        name.Length == 0 || char.IsLower(name[0]) ? name : char.ToLowerInvariant(name[0]) + name[1..];

    internal sealed class ParameterReplacer(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        [return: NotNullIfNotNull(nameof(node))]
        public override Expression? Visit(Expression? node) => base.Visit(node);

        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
