using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace Klyroo.Query;

/// <summary>
/// The two queries of a request, for the caller to run: <see cref="Matching"/> counts the rows (<c>CountAsync()</c>) and <see cref="Page"/> loads the page
/// (<c>ToListAsync()</c>). Neither runs anything: they are plain <see cref="IQueryable{T}"/> built from <see cref="Queryable"/> operators.
/// </summary>
/// <typeparam name="T">The row type.</typeparam>
public sealed class DataListQuery<T>
{
    internal DataListQuery(IQueryable<T> matching, IQueryable<T> page, IQueryable<DataListRow<T>> rows, bool wantsTotal)
    {
        Matching = matching;
        Page = page;
        Rows = rows;
        WantsTotal = wantsTotal;
    }

    /// <summary>The rows that match the filter and the search, unordered and unpaged: count them to get the total.</summary>
    public IQueryable<T> Matching { get; }

    /// <summary>
    /// The page: <see cref="Matching"/> sorted (nulls last in both directions unless <see cref="DataListNullOrder.DatabaseDefault"/> or <c>NotNull()</c> applies, then by row key) and cut by the paging.
    /// With cursor paging, and with offset paging without a count (<see cref="DataListPaging.Offset.Count"/> <see langword="false"/>), it holds one row more than the page size, which
    /// <see cref="QueryableDataList"/>.ToResult uses to know that a next page exists and removes.
    /// </summary>
    public IQueryable<T> Page { get; }

    /// <summary>
    /// <see cref="Page"/> with each row's sort values and key read by the database next to it (<see cref="DataListRow{T}"/>). Load this one for cursor paging: the
    /// cursors are made from these values, not from the loaded entity, so a sort on <c>e.Department.Name</c> needs no <c>Include</c> and a projected row type needs
    /// nothing special. For offset paging or no paging, <see cref="Page"/> is enough. A backward cursor page (<see cref="DataListPaging.Cursor.Before"/>,
    /// <see cref="DataListPaging.Cursor.FromEnd"/>) is read in the reverse order of the sort; <see cref="QueryableDataList"/>.ToResult puts it back in order.
    /// </summary>
    public IQueryable<DataListRow<T>> Rows { get; }

    /// <summary>Whether the result carries a total: always without paging, for offset and cursor paging when the request asked (<c>Count</c>, which offset paging sets by default). Count <see cref="Matching"/> only then: otherwise no <c>COUNT</c> query needs to run.</summary>
    public bool WantsTotal { get; }

    /// <summary>Splits the query into its two parts: <c>var (matching, page) = schema.Apply(...)</c>.</summary>
    public void Deconstruct(out IQueryable<T> matching, out IQueryable<T> page)
    {
        matching = Matching;
        page = Page;
    }
}

/// <summary>A row of a page together with what the database computed for its cursor: the value of each sort field, in the order of the sort, and the row key.</summary>
/// <typeparam name="T">The row type.</typeparam>
public sealed class DataListRow<T>
{
    /// <summary>The row.</summary>
    public T Item { get; set; } = default!;

    // The cursor of the next page is made from these: only ToResult reads them (the projection of the query fills them), so they stay out of the public surface.
    /// <summary>The sort values, boxed, one per sort rule (a null is a null in the database).</summary>
    internal object?[] SortValues { get; set; } = [];

    /// <summary>The row key, boxed.</summary>
    internal object? Key { get; set; }
}

/// <summary>One option of a facet as read from the database: the value in its own type, and the number of rows that have it.</summary>
public sealed class DataListFacetBucket
{
    /// <summary>The value of the field, boxed, never null or an empty string. Only <see cref="DataListFacetQuery{T}.ToResult(IEnumerable{DataListFacetBucket}, int?)"/> reads it.</summary>
    internal object? Value { get; set; }

    /// <summary>The number of rows that have the value (a row counts once per distinct value, whatever the number of elements that carry it).</summary>
    public int Count { get; set; }
}

/// <summary>The queries that count one facet, for the caller to run, and the code that turns their rows into a <see cref="DataListFacetResult"/>.</summary>
/// <typeparam name="T">The row type.</typeparam>
public sealed class DataListFacetQuery<T>
{
    private readonly DataListFacetRequest _request;
    private readonly int _maxBuckets;

    internal DataListFacetQuery(DataListFacetRequest request, IQueryable<DataListFacetBucket> buckets, IQueryable<T>? missing, int maxBuckets)
    {
        _request = request;
        _maxBuckets = maxBuckets;
        Buckets = buckets;
        Missing = missing;
    }

    /// <summary>The key of the facet.</summary>
    public string Key => _request.Key;

    /// <summary>A group-by query: one row per distinct non-empty value and its count, the most counted first (ties by value), at most <see cref="DataListSchema.MaxFacetBuckets"/> plus one (the extra row tells <see cref="ToResult"/> that the facet is truncated). Load it with <c>ToListAsync()</c>; the search among the options and the window are applied by <see cref="ToResult"/>.</summary>
    public IQueryable<DataListFacetBucket> Buckets { get; }

    /// <summary>The rows where the field is empty, or <see langword="null"/> when the request did not ask for <see cref="DataListFacetRequest.IncludeMissing"/>: count them with <c>CountAsync()</c>.</summary>
    public IQueryable<T>? Missing { get; }

    /// <summary>
    /// The facet as the in-memory executor would answer it: options as text, searched, ordered by count then value (ordinal), then cut by <c>Skip</c> and
    /// <c>Limit</c>.
    /// </summary>
    /// <param name="buckets">The rows of <see cref="Buckets"/>.</param>
    /// <param name="missing">The count of <see cref="Missing"/>, when it was requested.</param>
    public DataListFacetResult ToResult(IEnumerable<DataListFacetBucket> buckets, int? missing = null)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var bucket in buckets)
        {
            // two values that format the same (a database whose collation merges 'a' and 'A' returns one of them) are one option
            if (TextConvert.Format(bucket.Value) is { } text) counts[text] = counts.GetValueOrDefault(text) + bucket.Count;
        }
        return FacetResults.Create(_request, counts, missing ?? 0, _maxBuckets);
    }
}

/// <summary>
/// Applies a <see cref="DataListRequest"/> to an <see cref="IQueryable{T}"/> of any provider (EF Core, for one) without referencing it: the filter tree, the
/// search, the sort and the paging become <c>Queryable</c> operators the provider translates to SQL. The caller runs the queries (<c>CountAsync</c>,
/// <c>ToListAsync</c>, or via <see cref="IAsyncQueryExecutor"/>), so the package needs no EF reference.
/// </summary>
/// <remarks>
/// <para>
/// The expressions are the raw flavour of the filter definitions: values travel as parameters, never as literals (an <c>IN</c> for an option list, plain
/// <c>Contains</c> for text, no <c>ToLower</c>), nothing is client-evaluated, and a null along a path (<c>e.Department.Name</c>) is SQL null. The results are
/// those of <see cref="InMemoryDataList.ExecuteInMemory{T}"/>, with these differences: <b>text case and accents follow the database</b> (the collation of
/// the column, and how the provider translates <c>Contains</c>: SQLite's is case sensitive whatever the collation), and sorting text uses the database's
/// order instead of the natural order. The providers must be able to compare the types of the fields: SQLite needs a value converter for
/// <see cref="DateTimeOffset"/> (it cannot order or compare it without a converter, for example to UTC ticks).
/// </para>
/// </remarks>
public static class QueryableDataList
{
    /// <summary>
    /// Builds the queries of a request. The request is first passed through <see cref="DataListSchema.Sanitize(DataListRequest)"/>, and query-only filters
    /// are skipped (read them with <see cref="DataListSchema.QueryFilterRules"/> and apply them to <paramref name="source"/> before this call).
    /// Rows are ordered by the sort (the schema default when the request has none), nulls last unless <see cref="DataListNullOrder.DatabaseDefault"/> or
    /// <see cref="DataListFieldBuilder{T, TProp}.NotNull"/> applies, then by the row key when the schema has one, so that pages never repeat or skip a row.
    /// Cursor paging is a keyset <c>WHERE</c> over the sort values and the row key.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="schema">The schema of the rows.</param>
    /// <param name="source">The rows: a provider query, not an in-memory sequence.</param>
    /// <param name="request">What to compute.</param>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is an in-memory <c>AsQueryable()</c>; cursor paging on a schema without a row key, on a key or sort field a cursor cannot carry, or on a <see cref="Guid"/> unless <see cref="DataListSchemaBuilder{T}.AllowGuidCursor"/> was enabled.</exception>
    public static DataListQuery<T> Apply<T>(this DataListSchema<T> schema, IQueryable<T> source, DataListRequest request)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        RejectInMemory(source);

        var clean = schema.Sanitize(request);
        var zone = TimeZones.Resolve(clean.TimeZone) ?? TimeZoneInfo.Utc;
        var matching = Filtered(schema, source, clean, excludeKey: null, zone);

        var sort = clean.Sort.Count > 0 ? clean.Sort : schema.DefaultSort;
        var sortFields = sort.Select(s => (Field: ResolveSort(schema, s.Key), Rule: s)).ToList();

        switch (clean.Paging)
        {
            case DataListPaging.Offset offset:
                {
                    var page = Order(schema, matching, sortFields);
                    page = QueryableBuilder.Skip(page, offset.Skip);
                    // without a count, one row more tells whether a next page exists
                    page = QueryableBuilder.Take(page, offset.Count ? offset.Take : offset.Take + 1);
                    return new DataListQuery<T>(matching, page, ToRows(schema, page, sortFields), wantsTotal: offset.Count);
                }
            case DataListPaging.Cursor cursor:
                return ApplyCursor(schema, matching, sortFields, cursor);
            default:
                {
                    var all = Order(schema, matching, sortFields);
                    return new DataListQuery<T>(matching, all, ToRows(schema, all, sortFields), wantsTotal: true);
                }
        }
    }

    /// <summary>
    /// The count queries of the requested facets (the sanitized ones: option and boolean fields), one per facet, for the caller to run. A facet counts the
    /// rows that match the search and the filters, leaving out the facet's own filter in the default <see cref="FacetMode.ExcludeSelf"/> mode.
    /// </summary>
    /// <exception cref="InvalidOperationException">A facet on a collection field in a schema without a row key (a row is counted once per value, which needs the key).</exception>
    public static IReadOnlyList<DataListFacetQuery<T>> FacetQueries<T>(this DataListSchema<T> schema, IQueryable<T> source, DataListRequest request)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        RejectInMemory(source);

        var clean = schema.Sanitize(request);
        var zone = TimeZones.Resolve(clean.TimeZone) ?? TimeZoneInfo.Utc;
        var queries = new List<DataListFacetQuery<T>>();
        foreach (var facet in clean.Facets)
        {
            schema.TryGetField(facet.Key, out var field);
            var rows = Filtered(schema, source, clean, facet.Mode == FacetMode.ExcludeSelf ? facet.Key : null, zone);
            IQueryable<T>? missing = null;
            if (facet.IncludeMissing)
            {
                var p = Expression.Parameter(typeof(T), "e");
                missing = rows.Where(Expression.Lambda<Func<T, bool>>(FilterExpressions.EmptyOf(field!.Source, p, inMemory: false), p));
            }
            queries.Add(new DataListFacetQuery<T>(facet, QueryableBuilder.Buckets(schema, field!, rows, facet.Values), missing, schema.MaxFacetBuckets));
        }
        return queries;
    }

    /// <summary>
    /// Executes <paramref name="request"/> asynchronously against <paramref name="source"/> using <paramref name="executor"/>:
    /// runs the page query, runs the count query only when <see cref="DataListQuery{T}.WantsTotal"/> is <see langword="true"/>,
    /// runs any requested facet queries, and returns the assembled <see cref="DataListResult{T}"/>.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="schema">The schema of the rows.</param>
    /// <param name="source">The provider-backed query.</param>
    /// <param name="request">What to compute.</param>
    /// <param name="executor">The provider's async query executor.</param>
    /// <param name="cancellationToken">Cancels the asynchronous operations.</param>
    public static async ValueTask<DataListResult<T>> ExecuteAsync<T>(
        this DataListSchema<T> schema,
        IQueryable<T> source,
        DataListRequest request,
        IAsyncQueryExecutor executor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(executor);

        var clean = schema.Sanitize(request);
        var query = schema.Apply(source, clean);
        int? total = query.WantsTotal ? await executor.CountAsync(query.Matching, cancellationToken).ConfigureAwait(false) : null;

        IReadOnlyList<DataListFacetResult>? facets = null;
        if (clean.Facets.Count > 0)
        {
            var facetQueries = schema.FacetQueries(source, clean);
            var results = new List<DataListFacetResult>(facetQueries.Count);
            foreach (var fq in facetQueries)
            {
                var buckets = await executor.ToListAsync(fq.Buckets, cancellationToken).ConfigureAwait(false);
                int? missing = fq.Missing is not null ? await executor.CountAsync(fq.Missing, cancellationToken).ConfigureAwait(false) : null;
                results.Add(fq.ToResult(buckets, missing));
            }
            facets = results;
        }

        if (clean.Paging is DataListPaging.Cursor)
        {
            var rows = await executor.ToListAsync(query.Rows, cancellationToken).ConfigureAwait(false);
            return schema.ToResult(clean, rows, total, facets);
        }

        var page = await executor.ToListAsync(query.Page, cancellationToken).ConfigureAwait(false);
        return schema.ToResult(clean, page, total, facets);
    }

    /// <summary>Creates a <see cref="DataListProvider{T}"/> backed by <paramref name="source"/> and <paramref name="executor"/>.</summary>
    public static DataListProvider<T> ToProvider<T>(
        this DataListSchema<T> schema,
        IQueryable<T> source,
        IAsyncQueryExecutor executor)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(executor);
        return (request, cancellationToken) => schema.ExecuteAsync(source, request, executor, cancellationToken);
    }

    /// <summary>
    /// The <see cref="DataListResult{T}"/> of an offset or unpaged request from what the caller loaded: the rows of <see cref="DataListQuery{T}.Page"/>, the count of
    /// <see cref="DataListQuery{T}.Matching"/> and the facets (<see cref="DataListFacetQuery{T}.ToResult"/>). Without a count
    /// (<see cref="DataListPaging.Offset.Count"/> <see langword="false"/>) the extra row of the page is removed and sets <see cref="DataListResult{T}.HasNextPage"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request pages by cursor: load <see cref="DataListQuery{T}.Rows"/> and use the overload that takes them, because the cursor needs the sort values the database computed. Or it pages by offset with a count and <paramref name="totalCount"/> is <see langword="null"/>.</exception>
    public static DataListResult<T> ToResult<T>(
        this DataListSchema<T> schema,
        DataListRequest request,
        IReadOnlyList<T> pageRows,
        int? totalCount = null,
        IReadOnlyList<DataListFacetResult>? facets = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(pageRows);

        var clean = schema.Sanitize(request);
        return clean.Paging switch
        {
            DataListPaging.Cursor => throw new InvalidOperationException(
                "A cursor is made from the sort values of the last row, which the database computes: load DataListQuery.Rows and pass those rows to ToResult."),
            DataListPaging.Offset offset => OffsetResult(pageRows, offset, totalCount, facets),
            _ => new DataListResult<T>(pageRows, totalCount ?? pageRows.Count, null, facets),
        };
    }

    /// <summary>
    /// The <see cref="DataListResult{T}"/> of any request from the rows of <see cref="DataListQuery{T}.Rows"/>. With cursor paging the extra row is removed, the
    /// rows of a backward page are put back in the order of the sort, and <see cref="DataListResult{T}.NextCursor"/> and
    /// <see cref="DataListResult{T}.PreviousCursor"/> are made from the sort values and the key that the database returned for the last and the first row of the page.
    /// </summary>
    /// <param name="schema">The schema of the rows.</param>
    /// <param name="request">The request that was applied.</param>
    /// <param name="rows">The rows loaded from <see cref="DataListQuery{T}.Rows"/>.</param>
    /// <param name="totalCount">The count of <see cref="DataListQuery{T}.Matching"/>, when <see cref="DataListQuery{T}.WantsTotal"/>.</param>
    /// <param name="facets">The facet results, or <see langword="null"/> when none were requested.</param>
    public static DataListResult<T> ToResult<T>(
        this DataListSchema<T> schema,
        DataListRequest request,
        IReadOnlyList<DataListRow<T>> rows,
        int? totalCount = null,
        IReadOnlyList<DataListFacetResult>? facets = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(rows);

        var clean = schema.Sanitize(request);
        if (clean.Paging is not DataListPaging.Cursor cursor)
        {
            var items = rows.Select(r => r.Item).ToList();
            return clean.Paging is DataListPaging.Offset offset
                ? OffsetResult(items, offset, totalCount, facets)
                : new DataListResult<T>(items, totalCount ?? items.Count, null, facets);
        }

        var sort = clean.Sort.Count > 0 ? clean.Sort : schema.DefaultSort;
        var total = cursor.Count ? totalCount : null;
        var signature = CursorPaging.Signature(sort);
        // the query read one row more than the page: it exists when rows remain on the side the walk goes to
        var more = rows.Count > cursor.Take;
        var page = rows.Take(cursor.Take).ToList();
        // a backward page was read in the reverse order of the sort, from the cursor towards the start
        var backward = cursor.IsBackward;
        if (backward) page.Reverse();

        string? next = null, previous = null;
        if (page.Count > 0)
        {
            string Encode(DataListRow<T> row) =>
                DataListCursor.Encode(signature, TextConvert.Format(row.Key) ?? "", [.. row.SortValues.Select(CursorValue.Format)], schema.CursorCodec);
            // a cursor towards the side the walk goes to when rows remain there, and towards the side it came from when it started at a cursor (an
            // undecodable one gave an empty page)
            if (backward ? more : !string.IsNullOrEmpty(cursor.After)) previous = Encode(page[0]);
            if (backward ? !string.IsNullOrEmpty(cursor.Before) : more) next = Encode(page[^1]);
        }
        return new DataListResult<T>([.. page.Select(r => r.Item)], total, next, facets) { PreviousCursor = previous };
    }

    // ---- internals

    private static InvalidOperationException MissingTotal() =>
        new("An offset result carries the total count: count DataListQuery.Matching (DataListQuery.WantsTotal is true) and pass it as totalCount, or page with Offset { Count = false } to skip the count.");

    private static DataListResult<T> OffsetResult<T>(IReadOnlyList<T> rows, DataListPaging.Offset offset, int? totalCount, IReadOnlyList<DataListFacetResult>? facets)
    {
        if (offset.Count)
        {
            if (totalCount is null) throw MissingTotal();
            return new DataListResult<T>(rows, totalCount, null, facets) { HasNextPage = (long)offset.Skip + rows.Count < totalCount, HasPreviousPage = offset.Skip > 0 };
        }
        // the page query read one row more than the page: it exists when a next page does
        var more = rows.Count > offset.Take;
        return new DataListResult<T>(more ? [.. rows.Take(offset.Take)] : rows, totalCount, null, facets) { HasNextPage = more, HasPreviousPage = offset.Skip > 0 };
    }

    private static void RejectInMemory<T>(IQueryable<T> source)
    {
        if (source.Provider is EnumerableQuery)
            throw new InvalidOperationException(
                "Apply and FacetQueries are for a database provider (EF Core). This is an in-memory IQueryable (AsQueryable()): its expressions would throw on a null along a path and compare text case-sensitively. Use schema.ExecuteInMemory(items, request) instead.");
    }

    private static IQueryable<T> Filtered<T>(DataListSchema<T> schema, IQueryable<T> source, DataListRequest clean, string? excludeKey, TimeZoneInfo zone)
    {
        var predicate = FilterExpressions.Rows(schema, clean.Filter, clean.Search, excludeKey, inMemory: false, zone);
        return predicate is null ? source : source.Where(predicate);
    }

    private static DataListField<T> ResolveSort<T>(DataListSchema<T> schema, string key) =>
        schema.TryGetField(key, out var field) ? field : throw new InvalidOperationException($"The sort key '{key}' is not a field of the schema.");

    /// <summary>The order of the sort (nulls last when applicable), then the row key; <paramref name="reverse"/> turns all of it around (a backward cursor page is read from its end).</summary>
    private static IQueryable<T> Order<T>(DataListSchema<T> schema, IQueryable<T> rows, List<(DataListField<T> Field, DataListSort Rule)> sort, bool reverse = false)
    {
        var ordered = rows;
        var first = true;
        foreach (var (field, rule) in sort)
        {
            var p = Expression.Parameter(typeof(T), "e");
            // nulls last whatever the direction when NullsLast applies and the column can be null
            if (NeedsNullFlag(schema, field) && field.Accessor.IsNullExpression(p, nullSafe: false) is { } isNull)
            {
                var flag = Expression.Condition(isNull, Expression.Constant(1), Expression.Constant(0));
                var flagSelector = Expression.Lambda<Func<T, int>>(flag, p);
                ordered = first
                    ? (reverse ? ordered.OrderByDescending(flagSelector) : ordered.OrderBy(flagSelector))
                    : (reverse ? ((IOrderedQueryable<T>)ordered).ThenByDescending(flagSelector) : ((IOrderedQueryable<T>)ordered).ThenBy(flagSelector));
                first = false;
            }
            var value = field.Accessor.BindRaw(p);
            ordered = field.QueryAdapter.AddOrder(ordered, p, value, rule.Descending != reverse, first);
            first = false;
        }
        if (schema.RowKeyAdapter is { } keyAdapter)
        {
            ordered = keyAdapter.AddOrder(ordered, descending: reverse, first);
        }
        return ordered;
    }

    internal static bool NeedsNullFlag<T>(DataListSchema<T> schema, DataListField<T> field) =>
        schema.NullOrder == DataListNullOrder.NullsLast
        && !field.IsNotNull
        && (field.Accessor.IsLeafNullable || field.Accessor.Chain is not { Length: 1 });

    /// <summary>The page with the sort values and the key computed by the database: <c>Select(e =&gt; new DataListRow { Item = e, SortValues = new object[] { (object)e.Sort1, ... }, Key = (object)e.Key })</c>.</summary>
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "An array of object, a type every runtime has.")]
    private static IQueryable<DataListRow<T>> ToRows<T>(DataListSchema<T> schema, IQueryable<T> page, List<(DataListField<T> Field, DataListSort Rule)> sort)
    {
        var p = Expression.Parameter(typeof(T), "e");
        var values = sort.Select(s => s.Field.Accessor.BindBoxed(p, nullSafe: false));
        var init = Expression.MemberInit(
            Expression.New(typeof(DataListRow<T>)),
            Expression.Bind(DataListRowMembers<T>.Item, p),
            Expression.Bind(DataListRowMembers<T>.SortValues, Expression.NewArrayInit(typeof(object), values)),
            Expression.Bind(
                DataListRowMembers<T>.Key,
                schema.RowKeyAccessor is { } key ? key.BindBoxed(p, nullSafe: false) : Expression.Constant(null, typeof(object))));
        return page.Select(Expression.Lambda<Func<T, DataListRow<T>>>(init, p));
    }

    private static class DataListRowMembers<T>
    {
        public static readonly MemberInfo Item = MemberOf<T>(r => r.Item);
        public static readonly MemberInfo SortValues = MemberOf<object?[]>(r => r.SortValues);
        public static readonly MemberInfo Key = MemberOf<object?>(r => r.Key);

        private static MemberInfo MemberOf<TProp>(Expression<Func<DataListRow<T>, TProp>> selector) =>
            ((MemberExpression)selector.Body).Member;
    }

    private static DataListQuery<T> ApplyCursor<T>(
        DataListSchema<T> schema,
        IQueryable<T> matching,
        List<(DataListField<T> Field, DataListSort Rule)> sort,
        DataListPaging.Cursor cursor)
    {
        var keyAccessor = schema.RowKeyAccessor ?? throw new InvalidOperationException("Cursor paging needs a row key: declare RowKey(e => e.Id) in the schema.");
        CursorPaging.Validate(sort.Select(s => s.Field).ToList(), keyAccessor, schema.GuidCursorAllowed);

        var signature = CursorPaging.Signature(sort.Select(s => s.Rule).ToList());
        var rows = matching;
        foreach (var (text, forward) in new[] { (cursor.After, true), (cursor.Before, false) })
        {
            if (string.IsNullOrEmpty(text)) continue;
            // A cursor that does not decode, or was made for another sort, ends the walk (an empty page), like the in-memory executor.
            if (!DataListCursor.TryDecode(text, signature, sort.Count, out var keyText, out var texts, schema.CursorCodec)
                || !CursorPaging.TryParse(sort.Select(s => s.Field).ToList(), texts, out var parsed)
                || !TextConvert.TryParse(keyText, keyAccessor.UnderlyingType, out var key))
            {
                var none = QueryableBuilder.Take(matching, 0);
                return new DataListQuery<T>(matching, none, ToRows(schema, none, sort), cursor.Count);
            }

            var p = Expression.Parameter(typeof(T), "e");
            rows = rows.Where(Expression.Lambda<Func<T, bool>>(QueryableBuilder.Beyond(schema, p, sort, parsed, keyAccessor, key, forward), p));
        }
        // A backward page is the first rows of the reverse order: the ones closest to Before, or to the end of the list. ToResult puts them back in order.
        var page = QueryableBuilder.Take(Order(schema, rows, sort, reverse: cursor.IsBackward), cursor.Take + 1);
        return new DataListQuery<T>(matching, page, ToRows(schema, page, sort), cursor.Count);
    }
}

/// <summary>What the in-memory executor and the applier share about cursors.</summary>
internal static class CursorPaging
{
    public static string Signature(IReadOnlyList<DataListSort> sort) =>
        string.Join('|', sort.Select(s => s.Descending ? "-" + s.Key : s.Key));

    // Sanitize keeps such a key, because offset paging sorts by it: the message names the key and the ways out.
    public static string NotCarried(string key, Type type) =>
        $"The sort field '{key}' ({type.Name}) cannot be carried by a cursor, which holds text, numbers, dates, times, enums, booleans and GUIDs. "
        + $"Page this request by offset, sort it by another field, or keep '{key}' out of the sorts a client may choose when the list pages by cursor.";

    public static void Validate<T>(List<DataListField<T>> sortFields, FieldAccessor key, bool allowGuid)
    {
        foreach (var field in sortFields)
        {
            var type = field.Accessor.UnderlyingType;
            if (!TextConvert.IsSupported(type))
                throw new InvalidOperationException(NotCarried(field.Key, type));
            if (type == typeof(Guid) && !allowGuid)
                throw new InvalidOperationException(
                    $"The sort field '{field.Key}' is a Guid: databases order Guids in their own way, so a keyset cursor cannot be built on it by default. Page this request by offset, sort it by another field, or opt in with AllowGuidCursor() when using deterministic GUID ordering (such as UUIDv7).");
        }
        if (!TextConvert.IsSupported(key.UnderlyingType))
            throw new InvalidOperationException($"The row key ({key.UnderlyingType.Name}) cannot be carried by a cursor.");
        if (key.UnderlyingType == typeof(Guid) && !allowGuid)
            throw new InvalidOperationException(
                "The row key is a Guid: databases order Guids in their own way, so a keyset cursor cannot use it as the tie-break by default. Use an integer or string key for the schema, or opt in with AllowGuidCursor() when using deterministic GUID ordering (such as UUIDv7).");
    }

    public static bool TryParse<T>(List<DataListField<T>> sortFields, string?[] texts, out object?[] values)
    {
        values = new object?[texts.Length];
        for (var i = 0; i < texts.Length; i++)
        {
            if (texts[i] is null) continue;
            if (!CursorValue.TryParse(texts[i]!, sortFields[i].Accessor.UnderlyingType, out values[i])) return false;
        }
        return true;
    }
}

/// <summary>Reflection-free query helpers: parameterized Skip/Take, keyset predicates, and facet bucket queries.</summary>
internal static class QueryableBuilder
{
    private static readonly MethodInfo StringCompare = typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!;
    private static readonly MethodInfo GuidCompareTo = typeof(Guid).GetMethod(nameof(Guid.CompareTo), [typeof(Guid)])!;
    private static readonly PropertyInfo NullableGuidValue = typeof(Guid?).GetProperty(nameof(Nullable<Guid>.Value))!;

    private static class WindowMethods<T>
    {
        public static readonly MethodInfo Skip = ((Func<IQueryable<T>, int, IQueryable<T>>)Queryable.Skip).Method;
        public static readonly MethodInfo Take = ((Func<IQueryable<T>, int, IQueryable<T>>)Queryable.Take).Method;
    }

    /// <summary>Skip with the count in a typed holder, so the provider sees a member access and emits a parameter (a literal would give each page its own query plan).</summary>
    public static IQueryable<T> Skip<T>(IQueryable<T> source, int count)
    {
        if (count <= 0) return source;
        var param = Expression.Field(Expression.Constant(new TypedBox<int>(count)), TypedBox<int>.ValueField);
        return source.Provider.CreateQuery<T>(Expression.Call(WindowMethods<T>.Skip, source.Expression, param));
    }

    /// <summary>Take with the count in a typed holder, so the provider sees a member access and emits a parameter.</summary>
    public static IQueryable<T> Take<T>(IQueryable<T> source, int count)
    {
        var param = Expression.Field(Expression.Constant(new TypedBox<int>(count)), TypedBox<int>.ValueField);
        return source.Provider.CreateQuery<T>(Expression.Call(WindowMethods<T>.Take, source.Expression, param));
    }

    // ---- keyset

    /// <summary>
    /// The rows that sort strictly after the cursor (<paramref name="after"/>) or strictly before it. For fields using <see cref="DataListNullOrder.NullsLast"/>,
    /// nulls sort after every value and nothing sorts after a null; for non-null fields or <see cref="DataListNullOrder.DatabaseDefault"/>, pure range comparisons
    /// without null-flag wrappers are emitted so SQL indexes can be used directly.
    /// </summary>
    public static Expression Beyond<T>(
        DataListSchema<T> schema,
        ParameterExpression p,
        List<(DataListField<T> Field, DataListSort Rule)> sort,
        object?[] values,
        FieldAccessor key,
        object? keyValue,
        bool after)
    {
        Expression? result = null;
        Expression? equalSoFar = null;
        for (var i = 0; i < sort.Count; i++)
        {
            var field = sort[i].Field;
            var accessor = field.Accessor;
            var value = accessor.BindRaw(p);
            var cursorValue = values[i];
            // "later" in the direction of the sort: greater when ascending, smaller when descending
            var later = after != sort[i].Rule.Descending;
            var needsNullFlag = QueryableDataList.NeedsNullFlag(schema, field);
            var isNull = accessor.IsNullExpression(p, nullSafe: false);

            Expression? beyond;
            Expression equal;
            if (needsNullFlag && isNull is not null)
            {
                beyond = (cursorValue, after) switch
                {
                    (null, true) => null,
                    (null, false) => Expression.Not(isNull),
                    (_, true) => Expression.OrElse(isNull, Relational(value, cursorValue, accessor, greater: later)),
                    (_, false) => Expression.AndAlso(Expression.Not(isNull), Relational(value, cursorValue, accessor, greater: later)),
                };
                equal = cursorValue is null ? isNull : Expression.Equal(value, FilterExpressions.Param(cursorValue, value.Type));
            }
            else if (cursorValue is not null)
            {
                // Index-friendly keyset comparison: no OR IS NULL / AND IS NOT NULL wrapper.
                beyond = Relational(value, cursorValue, accessor, greater: later);
                equal = Expression.Equal(value, FilterExpressions.Param(cursorValue, value.Type));
            }
            else if (isNull is not null)
            {
                beyond = later ? Expression.Not(isNull) : null;
                equal = isNull;
            }
            else
            {
                beyond = after ? null : Expression.Constant(true);
                equal = Expression.Constant(false);
            }

            if (beyond is not null) result = FilterExpressions.Or(result, FilterExpressions.And(equalSoFar, beyond));
            equalSoFar = FilterExpressions.And(equalSoFar, equal);
        }
        var keyExpression = key.BindRaw(p);
        var keyBeyond = Relational(keyExpression, keyValue!, key, greater: after);
        return FilterExpressions.Or(result, FilterExpressions.And(equalSoFar, keyBeyond))!;
    }

    /// <summary><c>value &gt; bound</c> or <c>value &lt; bound</c> for the type of the field; operators the type lacks (text, bool, enum, Guid) are spelled in a way providers translate.</summary>
    private static Expression Relational(Expression value, object bound, FieldAccessor accessor, bool greater)
    {
        var type = accessor.UnderlyingType;
        if (type == typeof(string))
        {
            var compare = Expression.Call(StringCompare, value, FilterExpressions.Param(bound, typeof(string)));
            return greater ? Expression.GreaterThan(compare, Expression.Constant(0)) : Expression.LessThan(compare, Expression.Constant(0));
        }
        if (type == typeof(bool))
        {
            var b = (bool)bound;
            // false < true: after false is true, after true is nothing; before true is false, before false is nothing
            if (greater) return b ? Expression.Constant(false) : Expression.Equal(value, FilterExpressions.Param(true, value.Type));
            return b ? Expression.Equal(value, FilterExpressions.Param(false, value.Type)) : Expression.Constant(false);
        }
        if (type == typeof(Guid))
        {
            var target = value.Type == typeof(Guid?) ? Expression.Property(value, NullableGuidValue) : value;
            var compare = Expression.Call(target, GuidCompareTo, FilterExpressions.Param(bound, typeof(Guid)));
            return greater ? Expression.GreaterThan(compare, Expression.Constant(0)) : Expression.LessThan(compare, Expression.Constant(0));
        }
        Expression left = value;
        Expression right;
        if (type.IsEnum)
        {
            var underlying = Enum.GetUnderlyingType(type);
            var targetType = accessor.IsLeafNullable ? LiftIntegral(underlying) : underlying;
            left = Expression.Convert(value, targetType);
            right = FilterExpressions.Param(Convert.ChangeType(bound, underlying, CultureInfo.InvariantCulture), targetType);
        }
        else
        {
            right = FilterExpressions.Param(bound, value.Type);
        }
        return greater ? Expression.GreaterThan(left, right) : Expression.LessThan(left, right);
    }

    private static Type LiftIntegral(Type underlying)
    {
        if (underlying == typeof(int)) return typeof(int?);
        if (underlying == typeof(long)) return typeof(long?);
        if (underlying == typeof(byte)) return typeof(byte?);
        if (underlying == typeof(short)) return typeof(short?);
        if (underlying == typeof(uint)) return typeof(uint?);
        if (underlying == typeof(ulong)) return typeof(ulong?);
        if (underlying == typeof(sbyte)) return typeof(sbyte?);
        if (underlying == typeof(ushort)) return typeof(ushort?);
        return typeof(int?);
    }

    // ---- facets

    /// <summary>The group-by of a facet: every distinct non-empty value of the field of <paramref name="rows"/> and the number of rows that have it.</summary>
    public static IQueryable<DataListFacetBucket> Buckets<T>(DataListSchema<T> schema, DataListField<T> field, IQueryable<T> rows, IReadOnlyList<string>? values = null)
    {
        // a facet scoped to values counts all of them, whatever the cap of an open facet
        var cap = values is { Count: > 0 } ? Math.Max(schema.MaxFacetBuckets, values.Count) : schema.MaxFacetBuckets;

        if (!field.IsCollection)
        {
            var p = Expression.Parameter(typeof(T), "e");
            var rawValue = field.Accessor.BindRaw(p);
            Expression keep = Expression.Not(FilterExpressions.EmptyScalar(field.Accessor, p, inMemory: false));
            // Only some values: in the query, so the cap of buckets applies to them alone.
            if (values is { Count: > 0 }) keep = Expression.AndAlso(keep, FilterExpressions.ValuesRule(rawValue, field, values, inMemory: false));
            return field.QueryAdapter.ScalarBuckets(rows, p, rawValue, keep, cap);
        }

        var rowKey = schema.RowKeyAdapter
            ?? throw new InvalidOperationException($"The facet '{field.Key}' is on a collection: a row is counted once per value, which needs a row key. Declare RowKey(e => e.Id) in the schema.");

        Expression KeepPair(Expression pairValue)
        {
            Expression keepPair = Expression.Not(FilterExpressions.IsEmptyLeaf(pairValue, field.Accessor));
            if (values is { Count: > 0 }) keepPair = Expression.AndAlso(keepPair, FilterExpressions.ValuesRule(pairValue, field, values, inMemory: false));
            return keepPair;
        }

        return field.QueryAdapter.CollectionBuckets(rows, rowKey, KeepPair, cap);
    }
}

/// <summary>A (row key, value) pair read from one element of a collection field, so a facet can count distinct rows per value.</summary>
internal sealed class FacetPair<TRow, TValue>
{
    public static readonly MemberInfo RowMember = ((MemberExpression)((Expression<Func<FacetPair<TRow, TValue>, TRow?>>)(p => p.Row)).Body).Member;
    public static readonly MemberInfo ValueMember = ((MemberExpression)((Expression<Func<FacetPair<TRow, TValue>, TValue?>>)(p => p.Value)).Body).Member;

    public TRow? Row { get; set; }

    public TValue? Value { get; set; }
}
