using System.Linq.Expressions;
using System.Reflection;

namespace Klyroo.Query;

/// <summary>Typed closure holder so database providers see a member access (and emit a parameter) with no runtime boxing or casts.</summary>
internal sealed class TypedBox<TValue>(TValue value)
{
    public readonly TValue Value = value;

    public static readonly FieldInfo ValueField = typeof(TypedBox<TValue>).GetField(nameof(Value))!;
}

/// <summary>
/// Compile-time generic bridge captured at <c>Field&lt;TProp&gt;</c> / <c>Collection&lt;TElem, TProp&gt;</c> registration,
/// eliminating runtime <c>MakeGenericMethod</c>, <c>MakeGenericType</c>, and <c>Array.CreateInstance</c> calls across
/// <c>OrderBy</c>, <c>GroupBy</c> facets, and <c>Enumerable.Contains</c> (<c>IN</c>) expressions.
/// </summary>
internal interface IQueryableFieldAdapter<T>
{
    /// <summary>Adds an <c>OrderBy</c>/<c>ThenBy</c> (ascending or descending) over <paramref name="rawValue"/> without reflection.</summary>
    IQueryable<T> AddOrder(IQueryable<T> source, ParameterExpression rowParam, Expression rawValue, bool descending, bool first);

    /// <summary>Builds a strongly-typed <c>array.Contains(valueExpression)</c> expression for SQL <c>IN</c> clauses without <c>Array.CreateInstance</c> or <c>MakeGenericMethod</c>.</summary>
    Expression InList(Expression valueExpression, List<object?> values);

    /// <summary>Builds the SQL <c>GROUP BY</c> facet bucket query for a scalar field without reflection.</summary>
    IQueryable<DataListFacetBucket> ScalarBuckets(
        IQueryable<T> rows,
        ParameterExpression rowParam,
        Expression rawValue,
        Expression keepBody,
        int maxBuckets);

    /// <summary>Builds the SQL <c>SelectMany</c> + <c>GROUP BY</c> facet bucket query for a collection field via double dispatch on <paramref name="rowKey"/>.</summary>
    IQueryable<DataListFacetBucket> CollectionBuckets(
        IQueryable<T> rows,
        IRowKeyAdapter<T> rowKey,
        Func<Expression, Expression> keepPredicate,
        int maxBuckets);
}

/// <summary>
/// Compile-time generic bridge captured at <c>RowKey&lt;TKey&gt;</c> registration, providing reflection-free tie-break ordering
/// and double-dispatched collection facet queries over <see cref="FacetPair{TRow, TValue}"/>.
/// </summary>
internal interface IRowKeyAdapter<T>
{
    /// <summary>Adds the row-key tie-break ordering to <paramref name="source"/> without reflection.</summary>
    IQueryable<T> AddOrder(IQueryable<T> source, bool descending, bool first);

    /// <summary>Executes the collection facet bucket query where both <c>TKey</c> and <c>(TElem, TValue)</c> are compile-time generic parameters.</summary>
    IQueryable<DataListFacetBucket> CollectionBuckets<TElem, TValue>(
        IQueryable<T> rows,
        FieldAccessor collectionAccessor,
        FieldAccessor elementAccessor,
        Func<Expression, Expression> keepPredicate,
        int maxBuckets);
}

/// <summary>Factories creating compile-time-specialized adapters for scalar fields, collection fields, and row keys.</summary>
internal static class QueryableFieldAdapter
{
    public static IQueryableFieldAdapter<T> Scalar<T, TProp>(FieldAccessor accessor)
    {
        if (typeof(TProp) == accessor.Type) return new ScalarAdapter<T, TProp>();
        return ForKnownType<T>(accessor.Type);
    }

    public static IQueryableFieldAdapter<T> Collection<T, TElem, TProp>(FieldAccessor collectionAccessor, FieldAccessor elementAccessor)
    {
        if (typeof(TProp) == elementAccessor.Type)
            return new CollectionAdapter<T, TElem, TProp>(collectionAccessor, elementAccessor);
        return ForKnownCollectionType<T, TElem>(collectionAccessor, elementAccessor);
    }

    public static IRowKeyAdapter<T> RowKey<T, TKey>(FieldAccessor accessor)
    {
        if (typeof(TKey) == accessor.Type) return new RowKeyAdapter<T, TKey>(accessor);
        return ForKnownRowKeyType<T>(accessor);
    }

    // Fallback only for selectors whose outer Convert was stripped (e.g. Field<object>(e => (object)e.Age)).
    // Covers every CLR type supported by TextConvert plus its Nullable<T> form at compile time.
    private static IQueryableFieldAdapter<T> ForKnownType<T>(Type type)
    {
        if (type == typeof(string)) return new ScalarAdapter<T, string>();
        if (type == typeof(int)) return new ScalarAdapter<T, int>();
        if (type == typeof(int?)) return new ScalarAdapter<T, int?>();
        if (type == typeof(long)) return new ScalarAdapter<T, long>();
        if (type == typeof(long?)) return new ScalarAdapter<T, long?>();
        if (type == typeof(decimal)) return new ScalarAdapter<T, decimal>();
        if (type == typeof(decimal?)) return new ScalarAdapter<T, decimal?>();
        if (type == typeof(double)) return new ScalarAdapter<T, double>();
        if (type == typeof(double?)) return new ScalarAdapter<T, double?>();
        if (type == typeof(float)) return new ScalarAdapter<T, float>();
        if (type == typeof(float?)) return new ScalarAdapter<T, float?>();
        if (type == typeof(bool)) return new ScalarAdapter<T, bool>();
        if (type == typeof(bool?)) return new ScalarAdapter<T, bool?>();
        if (type == typeof(DateOnly)) return new ScalarAdapter<T, DateOnly>();
        if (type == typeof(DateOnly?)) return new ScalarAdapter<T, DateOnly?>();
        if (type == typeof(TimeOnly)) return new ScalarAdapter<T, TimeOnly>();
        if (type == typeof(TimeOnly?)) return new ScalarAdapter<T, TimeOnly?>();
        if (type == typeof(DateTime)) return new ScalarAdapter<T, DateTime>();
        if (type == typeof(DateTime?)) return new ScalarAdapter<T, DateTime?>();
        if (type == typeof(DateTimeOffset)) return new ScalarAdapter<T, DateTimeOffset>();
        if (type == typeof(DateTimeOffset?)) return new ScalarAdapter<T, DateTimeOffset?>();
        if (type == typeof(TimeSpan)) return new ScalarAdapter<T, TimeSpan>();
        if (type == typeof(TimeSpan?)) return new ScalarAdapter<T, TimeSpan?>();
        if (type == typeof(Guid)) return new ScalarAdapter<T, Guid>();
        if (type == typeof(Guid?)) return new ScalarAdapter<T, Guid?>();
        if (type == typeof(short)) return new ScalarAdapter<T, short>();
        if (type == typeof(short?)) return new ScalarAdapter<T, short?>();
        if (type == typeof(byte)) return new ScalarAdapter<T, byte>();
        if (type == typeof(byte?)) return new ScalarAdapter<T, byte?>();
        if (type == typeof(sbyte)) return new ScalarAdapter<T, sbyte>();
        if (type == typeof(sbyte?)) return new ScalarAdapter<T, sbyte?>();
        if (type == typeof(ushort)) return new ScalarAdapter<T, ushort>();
        if (type == typeof(ushort?)) return new ScalarAdapter<T, ushort?>();
        if (type == typeof(uint)) return new ScalarAdapter<T, uint>();
        if (type == typeof(uint?)) return new ScalarAdapter<T, uint?>();
        if (type == typeof(ulong)) return new ScalarAdapter<T, ulong>();
        if (type == typeof(ulong?)) return new ScalarAdapter<T, ulong?>();
        if (type == typeof(char)) return new ScalarAdapter<T, char>();
        if (type == typeof(char?)) return new ScalarAdapter<T, char?>();
        return new ScalarAdapter<T, object?>();
    }

    private static IQueryableFieldAdapter<T> ForKnownCollectionType<T, TElem>(FieldAccessor collection, FieldAccessor element)
    {
        var type = element.Type;
        if (type == typeof(string)) return new CollectionAdapter<T, TElem, string>(collection, element);
        if (type == typeof(int)) return new CollectionAdapter<T, TElem, int>(collection, element);
        if (type == typeof(int?)) return new CollectionAdapter<T, TElem, int?>(collection, element);
        if (type == typeof(long)) return new CollectionAdapter<T, TElem, long>(collection, element);
        if (type == typeof(long?)) return new CollectionAdapter<T, TElem, long?>(collection, element);
        if (type == typeof(decimal)) return new CollectionAdapter<T, TElem, decimal>(collection, element);
        if (type == typeof(decimal?)) return new CollectionAdapter<T, TElem, decimal?>(collection, element);
        if (type == typeof(double)) return new CollectionAdapter<T, TElem, double>(collection, element);
        if (type == typeof(double?)) return new CollectionAdapter<T, TElem, double?>(collection, element);
        if (type == typeof(float)) return new CollectionAdapter<T, TElem, float>(collection, element);
        if (type == typeof(float?)) return new CollectionAdapter<T, TElem, float?>(collection, element);
        if (type == typeof(bool)) return new CollectionAdapter<T, TElem, bool>(collection, element);
        if (type == typeof(bool?)) return new CollectionAdapter<T, TElem, bool?>(collection, element);
        if (type == typeof(DateOnly)) return new CollectionAdapter<T, TElem, DateOnly>(collection, element);
        if (type == typeof(DateOnly?)) return new CollectionAdapter<T, TElem, DateOnly?>(collection, element);
        if (type == typeof(TimeOnly)) return new CollectionAdapter<T, TElem, TimeOnly>(collection, element);
        if (type == typeof(TimeOnly?)) return new CollectionAdapter<T, TElem, TimeOnly?>(collection, element);
        if (type == typeof(DateTime)) return new CollectionAdapter<T, TElem, DateTime>(collection, element);
        if (type == typeof(DateTime?)) return new CollectionAdapter<T, TElem, DateTime?>(collection, element);
        if (type == typeof(DateTimeOffset)) return new CollectionAdapter<T, TElem, DateTimeOffset>(collection, element);
        if (type == typeof(DateTimeOffset?)) return new CollectionAdapter<T, TElem, DateTimeOffset?>(collection, element);
        if (type == typeof(TimeSpan)) return new CollectionAdapter<T, TElem, TimeSpan>(collection, element);
        if (type == typeof(TimeSpan?)) return new CollectionAdapter<T, TElem, TimeSpan?>(collection, element);
        if (type == typeof(Guid)) return new CollectionAdapter<T, TElem, Guid>(collection, element);
        if (type == typeof(Guid?)) return new CollectionAdapter<T, TElem, Guid?>(collection, element);
        return new CollectionAdapter<T, TElem, object?>(collection, element);
    }

    private static IRowKeyAdapter<T> ForKnownRowKeyType<T>(FieldAccessor accessor)
    {
        var type = accessor.Type;
        if (type == typeof(int)) return new RowKeyAdapter<T, int>(accessor);
        if (type == typeof(long)) return new RowKeyAdapter<T, long>(accessor);
        if (type == typeof(string)) return new RowKeyAdapter<T, string>(accessor);
        if (type == typeof(Guid)) return new RowKeyAdapter<T, Guid>(accessor);
        if (type == typeof(short)) return new RowKeyAdapter<T, short>(accessor);
        if (type == typeof(byte)) return new RowKeyAdapter<T, byte>(accessor);
        if (type == typeof(uint)) return new RowKeyAdapter<T, uint>(accessor);
        if (type == typeof(ulong)) return new RowKeyAdapter<T, ulong>(accessor);
        if (type == typeof(decimal)) return new RowKeyAdapter<T, decimal>(accessor);
        return new RowKeyAdapter<T, object?>(accessor);
    }

    internal static Expression BuildInList<TValue>(Expression valueExpression, List<object?> values)
    {
        var array = new TValue[values.Count];
        for (var i = 0; i < values.Count; i++) array[i] = (TValue)values[i]!;
        var arrayExpr = Expression.Field(Expression.Constant(new TypedBox<TValue[]>(array)), TypedBox<TValue[]>.ValueField);
        var operand = valueExpression.Type == typeof(TValue) ? valueExpression : Expression.Convert(valueExpression, typeof(TValue));
        return Expression.Call(EnumerableContains<TValue>.Method, arrayExpr, operand);
    }

    private static readonly PropertyInfo BucketValue = typeof(DataListFacetBucket).GetProperty(
        nameof(DataListFacetBucket.Value), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

    private static readonly PropertyInfo BucketCount = typeof(DataListFacetBucket).GetProperty(nameof(DataListFacetBucket.Count))!;

    // Written by hand: the compiler lowers `new DataListFacetBucket { ... }` in a lambda to Expression.Bind(MethodInfo), which trimming cannot follow (IL2026).
    private static Expression<Func<IGrouping<TKey, TRow>, DataListFacetBucket>> ToBucket<TKey, TRow>(Expression<Func<IGrouping<TKey, TRow>, int>> count)
    {
        var group = count.Parameters[0];
        var keyMember = ((MemberExpression)((Expression<Func<IGrouping<TKey, TRow>, TKey>>)(g => g.Key)).Body).Member;
        return Expression.Lambda<Func<IGrouping<TKey, TRow>, DataListFacetBucket>>(
            Expression.MemberInit(
                Expression.New(typeof(DataListFacetBucket)),
                Expression.Bind(BucketValue, Expression.Convert(Expression.MakeMemberAccess(group, keyMember), typeof(object))),
                Expression.Bind(BucketCount, count.Body)),
            group);
    }

    private static class EnumerableContains<TValue>
    {
        public static readonly MethodInfo Method = ((Func<IEnumerable<TValue>, TValue, bool>)Enumerable.Contains).Method;
    }

    private sealed class ScalarAdapter<T, TValue> : IQueryableFieldAdapter<T>
    {
        public IQueryable<T> AddOrder(IQueryable<T> source, ParameterExpression rowParam, Expression rawValue, bool descending, bool first)
        {
            var body = rawValue.Type == typeof(TValue) ? rawValue : Expression.Convert(rawValue, typeof(TValue));
            var keySelector = Expression.Lambda<Func<T, TValue>>(body, rowParam);
            return first
                ? (descending ? source.OrderByDescending(keySelector) : source.OrderBy(keySelector))
                : (descending ? ((IOrderedQueryable<T>)source).ThenByDescending(keySelector) : ((IOrderedQueryable<T>)source).ThenBy(keySelector));
        }

        public Expression InList(Expression valueExpression, List<object?> values) =>
            BuildInList<TValue>(valueExpression, values);

        public IQueryable<DataListFacetBucket> ScalarBuckets(
            IQueryable<T> rows,
            ParameterExpression rowParam,
            Expression rawValue,
            Expression keepBody,
            int maxBuckets)
        {
            var filtered = rows.Where(Expression.Lambda<Func<T, bool>>(keepBody, rowParam));
            var keyBody = rawValue.Type == typeof(TValue) ? rawValue : Expression.Convert(rawValue, typeof(TValue));
            var grouped = filtered.GroupBy(Expression.Lambda<Func<T, TValue>>(keyBody, rowParam));
            var ranked = grouped.OrderByDescending(g => g.Count()).ThenBy(g => g.Key);
            var capped = QueryableBuilder.Take(ranked, maxBuckets + 1);
            return capped.Select(ToBucket<TValue, T>(g => g.Count()));
        }

        public IQueryable<DataListFacetBucket> CollectionBuckets(
            IQueryable<T> rows,
            IRowKeyAdapter<T> rowKey,
            Func<Expression, Expression> keepPredicate,
            int maxBuckets) =>
            throw new InvalidOperationException("A scalar field cannot build collection facet buckets.");
    }

    private sealed class CollectionAdapter<T, TElem, TValue>(FieldAccessor collectionAccessor, FieldAccessor elementAccessor) : IQueryableFieldAdapter<T>
    {
        public IQueryable<T> AddOrder(IQueryable<T> source, ParameterExpression rowParam, Expression rawValue, bool descending, bool first) =>
            throw new InvalidOperationException("A collection field cannot be sorted.");

        public Expression InList(Expression valueExpression, List<object?> values) =>
            BuildInList<TValue>(valueExpression, values);

        public IQueryable<DataListFacetBucket> ScalarBuckets(
            IQueryable<T> rows,
            ParameterExpression rowParam,
            Expression rawValue,
            Expression keepBody,
            int maxBuckets) =>
            throw new InvalidOperationException("A collection field cannot build scalar facet buckets.");

        public IQueryable<DataListFacetBucket> CollectionBuckets(
            IQueryable<T> rows,
            IRowKeyAdapter<T> rowKey,
            Func<Expression, Expression> keepPredicate,
            int maxBuckets) =>
            rowKey.CollectionBuckets<TElem, TValue>(rows, collectionAccessor, elementAccessor, keepPredicate, maxBuckets);
    }

    private sealed class RowKeyAdapter<T, TKey>(FieldAccessor rowKeyAccessor) : IRowKeyAdapter<T>
    {
        public IQueryable<T> AddOrder(IQueryable<T> source, bool descending, bool first)
        {
            var p = Expression.Parameter(typeof(T), "e");
            var raw = rowKeyAccessor.BindRaw(p);
            var body = raw.Type == typeof(TKey) ? raw : Expression.Convert(raw, typeof(TKey));
            var keySelector = Expression.Lambda<Func<T, TKey>>(body, p);
            return first
                ? (descending ? source.OrderByDescending(keySelector) : source.OrderBy(keySelector))
                : (descending ? ((IOrderedQueryable<T>)source).ThenByDescending(keySelector) : ((IOrderedQueryable<T>)source).ThenBy(keySelector));
        }

        public IQueryable<DataListFacetBucket> CollectionBuckets<TElem, TValue>(
            IQueryable<T> rows,
            FieldAccessor collectionAccessor,
            FieldAccessor elementAccessor,
            Func<Expression, Expression> keepPredicate,
            int maxBuckets)
        {
            var p = Expression.Parameter(typeof(T), "e");
            var x = Expression.Parameter(typeof(TElem), "x");
            var collectionSelector = Expression.Lambda<Func<T, IEnumerable<TElem>>>(collectionAccessor.BindRaw(p), p);

            var rawKey = rowKeyAccessor.BindRaw(p);
            var keyBody = rawKey.Type == typeof(TKey) ? rawKey : Expression.Convert(rawKey, typeof(TKey));
            var rawElem = elementAccessor.BindRaw(x);
            var elemBody = rawElem.Type == typeof(TValue) ? rawElem : Expression.Convert(rawElem, typeof(TValue));

            var pairInit = Expression.MemberInit(
                Expression.New(typeof(FacetPair<TKey, TValue>)),
                Expression.Bind(FacetPair<TKey, TValue>.RowMember, keyBody),
                Expression.Bind(FacetPair<TKey, TValue>.ValueMember, elemBody));
            var resultSelector = Expression.Lambda<Func<T, TElem, FacetPair<TKey, TValue>>>(pairInit, p, x);
            var pairs = rows.SelectMany(collectionSelector, resultSelector);

            var q = Expression.Parameter(typeof(FacetPair<TKey, TValue>), "q");
            var pairValue = Expression.MakeMemberAccess(q, FacetPair<TKey, TValue>.ValueMember);
            var nonEmpty = pairs.Where(Expression.Lambda<Func<FacetPair<TKey, TValue>, bool>>(keepPredicate(pairValue), q));

            var grouped = nonEmpty.GroupBy(pair => pair.Value);
            var ranked = grouped
                .OrderByDescending(g => g.Select(r => r.Row).Distinct().Count())
                .ThenBy(g => g.Key);
            var capped = QueryableBuilder.Take(ranked, maxBuckets + 1);
            return capped.Select(ToBucket<TValue?, FacetPair<TKey, TValue>>(g => g.Select(r => r.Row).Distinct().Count()));
        }
    }
}
