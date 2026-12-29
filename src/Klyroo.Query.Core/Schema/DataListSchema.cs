using System.Diagnostics.CodeAnalysis;

namespace Klyroo.Query;

/// <summary>
/// Describes what a data list can do with a row type: its fields, which are sortable or filterable, the search fields, the query-only filters,
/// the defaults and the limits. Built in C# with expressions (no reflection over string paths, so it is trim-safe) through
/// <see cref="For{T}"/>. The schema decides what a request may ask: <see cref="Sanitize(DataListRequest)"/> drops anything it does not know.
/// </summary>
public abstract class DataListSchema
{
    private readonly IReadOnlyDictionary<string, DataListFilter> _filters;
    private readonly HashSet<string> _queryOnly;
    private readonly HashSet<string> _facetKeys;
    private readonly HashSet<string> _sortKeys;
    private readonly bool _hasSearch;

    private protected DataListSchema(
        IReadOnlyDictionary<string, DataListFilter> filters,
        IEnumerable<string> queryOnlyKeys,
        IEnumerable<string> sortKeys,
        IEnumerable<string> facetKeys,
        bool hasSearch,
        IReadOnlyList<DataListSort> defaultSort,
        int defaultPageSize,
        int maxPageSize,
        DataListLayout defaultLayout)
    {
        _filters = filters;
        _queryOnly = [.. queryOnlyKeys];
        _sortKeys = [.. sortKeys];
        _facetKeys = [.. facetKeys];
        _hasSearch = hasSearch;
        DefaultSort = defaultSort;
        MaxPageSize = maxPageSize;
        DefaultPageSize = Math.Min(defaultPageSize, maxPageSize);
        DefaultLayout = defaultLayout;
        FilterKeys = [.. filters.Keys];
        SortKeys = [.. sortKeys];
        var rules = filters
            .Select(f => f.Value.DefaultRule(f.Key))
            .Where(r => r is not null)
            .Select(r => r!)
            .ToArray();
        DefaultState = new DataListState("", rules, defaultSort, 1, DefaultPageSize, defaultLayout);
    }

    /// <summary>Starts the schema of a row type. See <see cref="DataListSchemaBuilder{T}"/>.</summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="configure">Describes the schema.</param>
    public static DataListSchema<T> For<T>(Action<DataListSchemaBuilder<T>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new DataListSchemaBuilder<T>();
        configure(builder);
        return builder.Build();
    }

    /// <summary>
    /// The key a field gets when the schema does not name one: the member path of <paramref name="property"/> with each segment in camelCase
    /// (<c>e =&gt; e.Department.Name</c> gives <c>department.name</c>). Lets a UI column and the schema agree on a key without a string.
    /// </summary>
    /// <param name="property">The member access expression.</param>
    /// <returns>The key, or <see langword="null"/> when the body is not a member chain.</returns>
    public static string? DefaultFieldKey(System.Linq.Expressions.LambdaExpression property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return FieldAccessor.Create(property).DefaultKey;
    }

    /// <summary>The keys of every filter (fields and query-only filters), in declaration order.</summary>
    public IReadOnlyList<string> FilterKeys { get; }

    /// <summary>The keys of the sortable fields.</summary>
    public IReadOnlyList<string> SortKeys { get; }

    /// <summary>The sort applied when a request has none; omitted from the URL.</summary>
    public IReadOnlyList<DataListSort> DefaultSort { get; }

    /// <summary>The page size when none is given (50 unless set, never above <see cref="MaxPageSize"/>).</summary>
    public int DefaultPageSize { get; }

    /// <summary>The largest page a request may ask for (500 unless set).</summary>
    public int MaxPageSize { get; }

    /// <summary>The layout when none is given.</summary>
    public DataListLayout DefaultLayout { get; }

    /// <summary>The state with every default applied: the default filter values, sort, page 1, <see cref="DefaultPageSize"/> and <see cref="DefaultLayout"/>. The URL representation omits whatever equals it.</summary>
    public DataListState DefaultState { get; }

    /// <summary>The most filter rules <see cref="Sanitize(DataListRequest)"/> keeps (100 unless set); later ones are dropped. Bounds the work a hostile request can ask for.</summary>
    public int MaxFilterRules { get; internal set; } = 100;

    /// <summary>The most values <see cref="Sanitize(DataListRequest)"/> keeps in the list of one rule (500 unless set); later ones are dropped.</summary>
    public int MaxListValues { get; internal set; } = 500;

    /// <summary>
    /// The most distinct options a facet keeps (1000 unless set): the ones with the highest counts, ties by value. A facet over more values is cut and marked
    /// <see cref="DataListFacetResult.Truncated"/>; the search among the options and the window (<c>Skip</c>, <c>Limit</c>) apply to the kept ones. In a database
    /// the cap is a <c>TAKE</c> on the group-by, so a column with millions of values never transfers them all.
    /// </summary>
    public int MaxFacetBuckets { get; internal set; } = 1000;

    /// <summary>
    /// The longest text <see cref="Sanitize(DataListRequest)"/> keeps for the search, for the value of a <c>contains</c>, <c>startsWith</c> or <c>endsWith</c> rule and
    /// for the search among the options of a facet (512 characters unless set); a longer text is cut to it (an <c>endsWith</c> value keeps its end). These texts are searched as substrings in every row, so their length multiplies the work of a request.
    /// </summary>
    public int MaxSearchLength { get; internal set; } = 512;

    /// <summary>The deepest nesting of filter groups kept by <see cref="Sanitize(DataListRequest)"/>; deeper groups are dropped.</summary>
    public const int MaxFilterDepth = 16;

    /// <summary>Whether the schema has search fields.</summary>
    public bool HasSearch => _hasSearch;

    /// <summary>Gets the definition of a filter by key.</summary>
    public bool TryGetFilter(string key, [NotNullWhen(true)] out DataListFilter? filter) => _filters.TryGetValue(key, out filter);

    /// <summary>Whether <paramref name="key"/> is a query-only filter: part of the request for the provider, never matched against rows by the in-memory executor.</summary>
    public bool IsQueryFilter(string key) => _queryOnly.Contains(key);

    /// <summary>The query-only rules of a request, for the provider to interpret. Looks through nested groups.</summary>
    public IReadOnlyList<FilterRule> QueryFilterRules(DataListRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = new List<FilterRule>();
        Collect(request.Filter);
        return found;

        void Collect(DataListFilterGroup group)
        {
            foreach (var child in group.Children)
            {
                if (child is FilterRule rule && IsQueryFilter(rule.Key) && _filters[rule.Key].IsValid(rule)) found.Add(rule);
                else if (child is DataListFilterGroup nested) Collect(nested);
            }
        }
    }

    /// <summary>
    /// Returns a request a provider can trust: what the schema does not allow is dropped, and sizes and counts are bounded.
    /// </summary>
    /// <remarks>
    /// Filter rules with an unknown key, a disallowed operator or a value of the wrong shape are dropped (empty
    /// nested groups with them), sort keys that are unknown, not sortable or repeated are dropped, facets that are not option or boolean field
    /// filters are dropped, the search is dropped when the schema has no search field, a page size is clamped to 1..<see cref="MaxPageSize"/> (zero or
    /// less means <see cref="DefaultPageSize"/>), a negative skip becomes 0 and a facet limit is clamped to 1..1000. Hostile input is bounded: rules without
    /// a key and null nodes are dropped, a list keeps at most <see cref="MaxListValues"/> distinct non-null values, a request keeps at most
    /// <see cref="MaxFilterRules"/> rules and groups nest at most <see cref="MaxFilterDepth"/> deep, and the search, the value of a <c>contains</c> rule and the
    /// search of a facet are cut to <see cref="MaxSearchLength"/> characters, as are the values of <c>startsWith</c> rules (their start) and <c>endsWith</c> rules (their end). A time zone id the server does not know is cleared (UTC). A sort key that cursor
    /// paging cannot carry is kept, because offset paging sorts by it: running the request with cursor paging throws an <see cref="InvalidOperationException"/>
    /// that names the key.
    /// <see cref="DataListPaging.None"/> is kept as it is: a request without paging returns every matching row, so an endpoint that takes requests from
    /// clients calls <see cref="Sanitize(DataListRequest, DataListPagingPolicy)"/> with <see cref="DataListPagingPolicy.RequirePage"/> instead.
    /// </remarks>
    public DataListRequest Sanitize(DataListRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        DataListPaging paging = request.Paging switch
        {
            DataListPaging.Offset o => o with { Skip = Math.Max(0, o.Skip), Take = ClampTake(o.Take) },
            DataListPaging.Cursor c => c with { Take = ClampTake(c.Take) },
            DataListPaging.None none => none,
        };

        var sort = new List<DataListSort>();
        foreach (var rule in request.Sort)
        {
            if (rule is null || !_sortKeys.Contains(rule.Key) || sort.Any(s => s.Key == rule.Key)) continue;
            sort.Add(rule);
        }

        var facets = new List<DataListFacetRequest>();
        foreach (var facet in request.Facets)
        {
            if (facet is null || !_facetKeys.Contains(facet.Key) || facets.Any(f => f.Key == facet.Key)) continue;
            facets.Add(facet with
            {
                Limit = facet.Limit is { } l ? Math.Clamp(l, 1, MaxFacetLimit) : null,
                Skip = Math.Max(0, facet.Skip),
                Values = facet.Values is null ? null : [.. facet.Values.Where(v => !string.IsNullOrEmpty(v)).Distinct(StringComparer.Ordinal).Take(MaxListValues)],
                Search = facet.Search is null ? null : Cut(facet.Search),
            });
        }

        var search = _hasSearch && request.Search is { Term: { } term } && !string.IsNullOrWhiteSpace(term)
            ? term.Length > MaxSearchLength ? new DataListSearch(Cut(term.Trim())) : request.Search
            : null;
        var budget = MaxFilterRules;
        var zone = TimeZones.Resolve(request.TimeZone) is null ? null : request.TimeZone;
        return new DataListRequest(paging, sort, SanitizeGroup(request.Filter, ref budget, 0), search, facets, zone);
    }

    /// <summary>
    /// <see cref="Sanitize(DataListRequest)"/>, and with <see cref="DataListPagingPolicy.RequirePage"/> a request without paging gets the first page of
    /// <see cref="DefaultPageSize"/> rows instead of every row. An endpoint that takes requests from clients passes <see cref="DataListPagingPolicy.RequirePage"/>:
    /// a client that leaves <c>paging</c> out of its JSON sends <see cref="DataListPaging.None"/>.
    /// </summary>
    /// <param name="request">The request to clean.</param>
    /// <param name="paging">What to do with a request that has no paging.</param>
    public DataListRequest Sanitize(DataListRequest request, DataListPagingPolicy paging)
    {
        if (!Enum.IsDefined(paging)) throw new ArgumentOutOfRangeException(nameof(paging));
        var clean = Sanitize(request);
        return paging == DataListPagingPolicy.RequirePage && clean.Paging is DataListPaging.None
            ? clean with { Paging = new DataListPaging.Offset(0, DefaultPageSize) }
            : clean;
    }

    internal const int MaxFacetLimit = 1000;

    /// <summary>The row type, for the title of an exported description.</summary>
    internal abstract Type RowType { get; }

    /// <summary>Whether the schema has a row key (cursor paging needs one).</summary>
    internal abstract bool HasKey { get; }

    /// <summary>The registered fields as <see cref="DataListSchemaExport"/> describes them: key, sortable, filter, value type, nullable value type, collection.</summary>
    internal abstract IEnumerable<ExportedField> ExportFields { get; }

    internal bool IsFacetKey(string key) => _facetKeys.Contains(key);

    internal bool IsSortKey(string key) => _sortKeys.Contains(key);

    private int ClampTake(int take) => take <= 0 ? DefaultPageSize : Math.Min(take, MaxPageSize);

    // A searched text cut to MaxSearchLength: matching a shorter substring keeps every row the whole text matched. A surrogate pair is never split.
    private string Cut(string text)
    {
        if (text.Length <= MaxSearchLength) return text;
        var length = char.IsHighSurrogate(text[MaxSearchLength - 1]) ? MaxSearchLength - 1 : MaxSearchLength;
        return text[..length];
    }

    // The end of a suffix cut to MaxSearchLength: every row that ends with the whole text also ends with its last characters. A surrogate pair is never split.
    private string CutEnd(string text)
    {
        if (text.Length <= MaxSearchLength) return text;
        var start = text.Length - MaxSearchLength;
        if (char.IsLowSurrogate(text[start])) start++;
        return text[start..];
    }

    private DataListFilterGroup SanitizeGroup(DataListFilterGroup? group, ref int budget, int depth)
    {
        var children = new List<DataListFilterNode>();
        if (group is null) return new DataListFilterGroup(FilterCombinator.And, children);
        foreach (var child in group.Children ?? [])
        {
            switch (child)
            {
                case FilterRule { Key: { Length: > 0 } key } rule when budget > 0 && _filters.TryGetValue(key, out var filter):
                    {
                        var clean = Normalize(rule);
                        if (!filter.IsValid(clean)) break;
                        // a searched text keeps the part that matches more rows, never fewer: the start of a contains or startsWith value, the end of an endsWith value
                        if (clean is { Operator: FilterOperator.Contains or FilterOperator.StartsWith, Value: FilterValue.Text { Value.Length: var length } text } && length > MaxSearchLength)
                            clean = clean with { Value = new FilterValue.Text(Cut(text.Value)) };
                        else if (clean is { Operator: FilterOperator.EndsWith, Value: FilterValue.Text { Value.Length: var endLength } suffix } && endLength > MaxSearchLength)
                            clean = clean with { Value = new FilterValue.Text(CutEnd(suffix.Value)) };
                        budget--;
                        children.Add(clean);
                        break;
                    }
                case DataListFilterGroup nested when depth < MaxFilterDepth:
                    var cleanGroup = SanitizeGroup(nested, ref budget, depth + 1);
                    if (cleanGroup.Children.Count > 0) children.Add(cleanGroup);
                    break;
            }
        }
        return new DataListFilterGroup(group.Combinator, children);
    }

    private FilterRule Normalize(FilterRule rule)
    {
        if (rule.Operator is FilterOperator.IsEmpty or FilterOperator.IsNotEmpty)
            return rule.IncludeEmpty ? rule with { IncludeEmpty = false } : rule;
        if (rule.Value is FilterValue.List { Values: { } values })
        {
            var clean = values.Where(v => v is not null).Distinct().Take(MaxListValues).ToList();
            if (clean.Count != values.Count) return rule with { Value = new FilterValue.List(clean) };
        }
        return rule;
    }
}

/// <summary>A registered field as <see cref="DataListSchemaExport"/> describes it.</summary>
internal sealed record ExportedField(string Key, bool Sortable, DataListFilter? Filter, Type ValueType, bool Nullable, bool IsCollection);

/// <summary>The schema of a row type <typeparamref name="T"/>: a <see cref="DataListSchema"/> that can also read a row's key and label and run requests in memory.</summary>
/// <typeparam name="T">The row type.</typeparam>
public sealed class DataListSchema<T> : DataListSchema
{
    private readonly IReadOnlyDictionary<string, DataListField<T>> _fields;
    private readonly Func<T, string>? _rowKey;
    private readonly Func<T, string?>? _rowLabel;

    internal DataListSchema(
        IReadOnlyList<DataListField<T>> fields,
        IReadOnlyDictionary<string, DataListFilter> filters,
        IEnumerable<string> queryOnlyKeys,
        IReadOnlyList<ValueSource> search,
        Func<T, string>? rowKey,
        FieldAccessor? rowKeyAccessor,
        RowReader<T>? rowKeyReader,
        Func<T, string?>? rowLabel,
        IReadOnlyList<DataListSort> defaultSort,
        int defaultPageSize,
        int maxPageSize,
        DataListLayout defaultLayout)
        : base(
            filters,
            queryOnlyKeys,
            fields.Where(f => f.Sortable).Select(f => f.Key),
            fields.Where(f => f.Filter is { Kind: FilterKind.Option or FilterKind.Boolean }).Select(f => f.Key),
            search.Count > 0,
            defaultSort,
            defaultPageSize,
            maxPageSize,
            defaultLayout)
    {
        Fields = fields;
        _fields = fields.ToDictionary(f => f.Key, StringComparer.Ordinal);
        SearchSources = search;
        _rowKey = rowKey;
        RowKeyAccessor = rowKeyAccessor;
        _rowKeyReader = rowKeyReader;
        _rowLabel = rowLabel;
    }

    /// <summary>The row key as an expression (for the IQueryable applier and the typed tie-break), or <see langword="null"/> without a row key.</summary>
    internal FieldAccessor? RowKeyAccessor { get; }

    private RowReader<T>? _rowKeyReader;

    /// <summary>Orders rows by their key, by the type of the key, strings ordinal.</summary>
    internal RowReader<T> RowKeyReader => _rowKeyReader ??= RowReader<T>.Boxed(RowKeyValue, ordinal: true);

    private Func<T, object?>? _rowKeyValue;

    /// <summary>The row key as a boxed value of its own type (not text), compiled once.</summary>
    internal Func<T, object?> RowKeyValue => _rowKeyValue ??= CompileRowKey();

    private Func<T, object?> CompileRowKey()
    {
        var accessor = RowKeyAccessor ?? throw new InvalidOperationException("The schema has no RowKey; declare one with RowKey(e => e.Id).");
        var p = System.Linq.Expressions.Expression.Parameter(typeof(T), "e");
        var body = System.Linq.Expressions.Expression.Convert(accessor.Bind(p, nullSafe: true), typeof(object));
        return System.Linq.Expressions.Expression.Lambda<Func<T, object?>>(body, p).Compile();
    }

    /// <summary>
    /// Orders two rows by their key, by the type of the key (so 2 comes before 10), strings ordinal: the tie-break of every sort, in memory and in the
    /// IQueryable applier. A key is never null in practice; a null one sorts last.
    /// </summary>
    internal int CompareRowKeys(T a, T b) => RowKeyComparer.Instance.Compare(RowKeyValue(a), RowKeyValue(b));

    internal IReadOnlyList<DataListField<T>> Fields { get; }

    internal override Type RowType => typeof(T);

    internal override bool HasKey => HasRowKey;

    internal override IEnumerable<ExportedField> ExportFields =>
        Fields.Select(f => new ExportedField(f.Key, f.Sortable, f.Filter, f.Accessor.UnderlyingType, global::System.Nullable.GetUnderlyingType(f.Accessor.Type) is not null, f.IsCollection));

    private IReadOnlyList<DataListFieldInfo>? _fieldInfos;

    /// <summary>The registered fields in declaration order, described for a UI (key, sortable, collection, filter). Use <see cref="FormatField"/> to read one for a row.</summary>
    public IReadOnlyList<DataListFieldInfo> FieldInfos =>
        _fieldInfos ??= [.. Fields.Select(f => new DataListFieldInfo(f.Key, f.Sortable, f.IsCollection, f.Filter, f.HasStructuredValue))];

    /// <summary>
    /// The text of a field for a row, null-safe along its path (a null <c>Department</c> gives <see langword="null"/>, not an exception): a number, date or other
    /// <see cref="IFormattable"/> value is formatted with <paramref name="format"/> and <paramref name="provider"/>, anything else with <c>ToString()</c>. The elements of
    /// a collection field are formatted one by one and joined by commas. Returns <see langword="null"/> for a null value and for a key that is not a field of the schema.
    /// This member exists for the Klyroo packages (the data list reads its cells with it) and is not meant for application code; it may change without notice.
    /// </summary>
    /// <param name="item">The row.</param>
    /// <param name="key">The key of the field.</param>
    /// <param name="format">A format string for the value (<c>"C2"</c>, <c>"d"</c>), or <see langword="null"/> for the default format of its type.</param>
    /// <param name="provider">The culture to format with, or <see langword="null"/> for the current culture.</param>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public string? FormatField(T item, string key, string? format, IFormatProvider? provider)
    {
        if (!_fields.TryGetValue(key, out var field)) return null;
        if (!field.IsCollection) return FormatValue(field.Getter(item), format, provider);
        return string.Join(", ", field.Values(item).Select(v => FormatValue(v, format, provider)).Where(t => t is not null));
    }

    private static string? FormatValue(object? value, string? format, IFormatProvider? provider) => value switch
    {
        null => null,
        IFormattable formattable => formattable.ToString(string.IsNullOrEmpty(format) ? null : format, provider),
        _ => value.ToString(),
    };

    /// <summary>
    /// Reads a numeric field for a row as a <see cref="decimal"/>, for a total or an average. Returns <see langword="false"/> for a key that is not a field of the schema,
    /// a field that is not a number (text, date, boolean, enum), a collection field, a null value, and a <see cref="double"/> that is not finite or does not fit a decimal.
    /// This member exists for the Klyroo packages and is not meant for application code; it may change without notice.
    /// </summary>
    /// <param name="item">The row.</param>
    /// <param name="key">The key of the field.</param>
    /// <param name="value">The number.</param>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public bool TryReadNumber(T item, string key, out decimal value)
    {
        value = 0m;
        if (!_fields.TryGetValue(key, out var field) || field.IsCollection || !TextConvert.IsNumeric(field.Accessor.UnderlyingType)) return false;
        try
        {
            switch (field.Getter(item))
            {
                case null: return false;
                case decimal d: value = d; return true;
                case double db when double.IsFinite(db): value = (decimal)db; return true;
                case float fl when float.IsFinite(fl): value = (decimal)fl; return true;
                case double or float: return false;
                case var n: value = Convert.ToDecimal(n, System.Globalization.CultureInfo.InvariantCulture); return true;
            }
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the value of a field for a row is a number, date, time, GUID or boolean, the text of which the type writes and a person does not type. It follows
    /// <see cref="DataListFieldInfo.HasStructuredValue"/>, except for a field declared <see cref="object"/>, where the runtime type of the value decides (a null is not structured).
    /// Returns <see langword="false"/> for a key that is not a field of the schema.
    /// This member exists for the Klyroo packages and is not meant for application code; it may change without notice.
    /// </summary>
    /// <param name="item">The row.</param>
    /// <param name="key">The key of the field.</param>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public bool HasStructuredValueFor(T item, string key)
    {
        if (!_fields.TryGetValue(key, out var field)) return false;
        if (!field.IsDeclaredObject) return field.HasStructuredValue;
        return field.Getter(item) is { } value && DataListField<T>.IsStructuredType(value.GetType());
    }

    /// <summary>
    /// Compares two rows by a field in the order a sort on that field gives: strings in natural order, numbers and dates by value, nulls last.
    /// Returns 0 for a key that is not a field of the schema and for a collection field.
    /// This member exists for the Klyroo packages and is not meant for application code; it may change without notice.
    /// </summary>
    /// <param name="first">The first row.</param>
    /// <param name="second">The second row.</param>
    /// <param name="key">The key of the field.</param>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public int CompareField(T first, T second, string key)
    {
        if (!_fields.TryGetValue(key, out var field) || field.IsCollection) return 0;
        return SortValueComparer.Ascending.Compare(field.Getter(first), field.Getter(second));
    }

    internal IReadOnlyList<ValueSource> SearchSources { get; }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(DataListFilterGroup Filter, string? Term, string? Exclude, string Zone), Func<T, bool>?> _predicates = new();

    /// <summary>
    /// The compiled row predicate for a sanitized filter, search term and excluded key (<see langword="null"/> when nothing restricts the rows). Compiling an
    /// expression costs about a millisecond, and a list asks for the same predicate again for every page and facet. At most 64 are kept: when the cache is full it is emptied (no LRU), which is enough because a list reuses its few current predicates. Filter values compare by value, so two requests share an entry only when they would build the same expression.
    /// </summary>
    internal Func<T, bool>? GetPredicate(DataListFilterGroup filter, DataListSearch? search, string? excludeKey, TimeZoneInfo? zone = null)
    {
        var term = string.IsNullOrWhiteSpace(search?.Term) ? null : search!.Term.Trim();
        zone ??= TimeZoneInfo.Utc;
        var key = (filter, term, excludeKey, zone.Id);
        if (_predicates.TryGetValue(key, out var cached)) return cached;
        var predicate = FilterExpressions.Rows(this, filter, term is null ? null : new DataListSearch(term), excludeKey, inMemory: true, zone)?.Compile();
        if (_predicates.Count >= 64) _predicates.Clear();
        _predicates[key] = predicate;
        return predicate;
    }

    internal bool TryGetField(string key, [NotNullWhen(true)] out DataListField<T>? field) => _fields.TryGetValue(key, out field);

    /// <summary>Whether the schema has a <c>RowKey</c>. Cursor paging needs one.</summary>
    public bool HasRowKey => _rowKey is not null;

    /// <summary>The stable key of a row, as text (invariant culture).</summary>
    /// <exception cref="InvalidOperationException">The schema has no row key.</exception>
    public string GetRowKey(T item) =>
        _rowKey?.Invoke(item) ?? throw new InvalidOperationException("The schema has no RowKey; declare one with RowKey(e => e.Id).");

    /// <summary>The label that names a row for accessibility ("Select Alice"), or <see langword="null"/>.</summary>
    public string? GetRowLabel(T item) => _rowLabel?.Invoke(item);
}
