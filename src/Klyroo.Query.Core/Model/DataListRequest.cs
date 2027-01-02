using System.Text.Json.Serialization;

namespace Klyroo.Query;

/// <summary>How a request pages: <see cref="Offset"/>, <see cref="Cursor"/> or <see cref="None"/>. Only this library adds kinds, and a later version can: give a <c>switch</c> over them a <c>_</c> arm.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Offset), "offset")]
[JsonDerivedType(typeof(Cursor), "cursor")]
[JsonDerivedType(typeof(None), "none")]
public abstract record DataListPaging
{
    private protected DataListPaging() { }

    /// <summary>Skip a number of rows, then take a page.</summary>
    /// <param name="Skip">Rows to skip.</param>
    /// <param name="Take">Page size.</param>
    public sealed record Offset(int Skip, int Take) : DataListPaging
    {
        /// <summary>
        /// Whether the result carries <see cref="DataListResult{T}.TotalCount"/> (<see langword="true"/>, the default). <see langword="false"/> skips the count:
        /// no <c>COUNT</c> query runs on a database (<see cref="DataListQuery{T}.WantsTotal"/> is <see langword="false"/>), the page query reads one row more than
        /// <see cref="Take"/>, and <see cref="DataListResult{T}.HasNextPage"/> says whether that row exists. For a list that shows "next" and "previous" without a
        /// page count, over a table where counting costs as much as reading: <c>new DataListPaging.Offset(0, 25) { Count = false }</c>.
        /// </summary>
        public bool Count { get; init; } = true;

        /// <summary>The 1-based page number: <c>Skip / Take + 1</c>.</summary>
        [JsonIgnore]
        public int Number => Take > 0 ? Skip / Take + 1 : 1;

        /// <summary>The offset of a 1-based page.</summary>
        public static Offset ForPage(int page, int pageSize)
        {
            var size = Math.Max(1, pageSize);
            var skip = (long)(Math.Max(1, page) - 1) * size;
            return new Offset((int)Math.Min(skip, int.MaxValue), size);
        }
    }

    /// <summary>
    /// Keyset paging: the page after an opaque cursor, or with <see cref="Before"/> or <see cref="FromEnd"/> the page before it. The rows of a page are always in
    /// the order of the sort, whichever way the walk goes.
    /// </summary>
    /// <param name="After">The cursor of the previous page (<see cref="DataListResult{T}.NextCursor"/>), or <see langword="null"/> for the first page.</param>
    /// <param name="Take">Page size.</param>
    /// <param name="Count">Also compute <see cref="DataListResult{T}.TotalCount"/>.</param>
    /// <remarks>
    /// The two directions are those of GraphQL connections: <see cref="After"/> and <see cref="Take"/> are <c>after</c> and <c>first</c>, <see cref="Before"/> and
    /// <see cref="Take"/> with <see cref="FromEnd"/> are <c>before</c> and <c>last</c>. Any cursor of a result marks a row, so <see cref="DataListResult{T}.PreviousCursor"/>
    /// goes into <see cref="Before"/> and <see cref="DataListResult{T}.NextCursor"/> into <see cref="After"/>. A cursor made for another sort, or that does not
    /// decode, gives an empty page whichever property holds it.
    /// </remarks>
    public sealed record Cursor(string? After, int Take, bool Count = false) : DataListPaging
    {
        /// <summary>
        /// The cursor of a row (<see cref="DataListResult{T}.PreviousCursor"/> of the current page): the page holds the <see cref="Take"/> rows that sort just
        /// before that row, in the order of the sort. Setting it pages backward, as <see cref="FromEnd"/> does. With <see cref="After"/> too, the page holds the
        /// last <see cref="Take"/> rows between the two.
        /// </summary>
        public string? Before { get; init; }

        /// <summary>
        /// Pages backward: the page holds the last <see cref="Take"/> rows that sort before <see cref="Before"/>, or the last <see cref="Take"/> rows of the list when
        /// <see cref="Before"/> is <see langword="null"/>. <see cref="Backward"/> sets it.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool FromEnd { get; init; }

        /// <summary>Whether the page is counted from its end: <see cref="FromEnd"/>, or a <see cref="Before"/> cursor.</summary>
        internal bool IsBackward => FromEnd || !string.IsNullOrEmpty(Before);

        /// <summary>
        /// The page before a cursor: <c>DataListPaging.Cursor.Backward(page.PreviousCursor, 25)</c>. With a <see langword="null"/> cursor, the last page of the list.
        /// </summary>
        /// <param name="before">The cursor of the first row of the current page (<see cref="DataListResult{T}.PreviousCursor"/>), or <see langword="null"/> for the last page.</param>
        /// <param name="take">Page size.</param>
        /// <param name="count">Also compute <see cref="DataListResult{T}.TotalCount"/>.</param>
        public static Cursor Backward(string? before, int take, bool count = false) => new(null, take, count) { Before = before, FromEnd = true };
    }

    /// <summary>No paging: the whole result.</summary>
    public sealed record None : DataListPaging
    {
        /// <summary>The shared instance.</summary>
        public static None Instance { get; } = new();
    }
}

/// <summary>One sort rule.</summary>
/// <param name="Key">The key of a sortable field.</param>
/// <param name="Descending">Sort from the largest to the smallest. Nulls sort last unless the schema uses <see cref="DataListNullOrder.DatabaseDefault"/>.</param>
public sealed record DataListSort(string Key, bool Descending = false);

/// <summary>The search box: a substring searched, ignoring case, in every search field of the schema.</summary>
/// <param name="Term">The text; blank matches everything.</param>
public sealed record DataListSearch(string Term);

/// <summary>Asks for the option counts of one filter.</summary>
/// <param name="Key">The key of a field with an option or boolean filter.</param>
/// <param name="Mode">Whether the facet's own filter applies.</param>
/// <param name="Limit">Maximum options returned; <see langword="null"/> for all.</param>
/// <param name="Skip">Options to skip (for loading more).</param>
/// <param name="Search">Keeps only the options whose value contains this text, ignoring case.</param>
/// <param name="IncludeMissing">Also count the rows where the field is empty.</param>
/// <param name="Values">
/// Counts only these values (as text, the way a rule carries them), whatever <see cref="DataListSchema.MaxFacetBuckets"/> says: a remote option filter asks for the values of the pages it has
/// loaded. A value that no row has is not in the result (a reader takes it as 0). <see langword="null"/> or empty counts every value.
/// </param>
public sealed record DataListFacetRequest(
    string Key,
    FacetMode Mode = FacetMode.ExcludeSelf,
    int? Limit = null,
    int Skip = 0,
    string? Search = null,
    bool IncludeMissing = false,
    IReadOnlyList<string>? Values = null)
{
    /// <summary>Value equality: the values are compared one by one, like the other lists of the model.</summary>
    public bool Equals(DataListFacetRequest? other) =>
        other is not null && Key == other.Key && Mode == other.Mode && Limit == other.Limit && Skip == other.Skip && Search == other.Search && IncludeMissing == other.IncludeMissing
        && (Values is null ? other.Values is null : other.Values is not null && SequenceEquality.Equal(Values, other.Values));

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Key, Mode, Limit, Skip, Search, IncludeMissing, Values is null ? 0 : SequenceEquality.Hash(Values));
}

/// <summary>Options for building a <see cref="DataListRequest"/> from a <see cref="DataListState"/> via <see cref="DataListState.ToRequest(DataListRequestOptions)"/>.</summary>
public sealed record DataListRequestOptions
{
    /// <summary>Uses keyset cursor paging (<see cref="DataListPaging.Cursor"/>) instead of offset paging (<see cref="DataListPaging.Offset"/>).</summary>
    public bool CursorPaging { get; init; }

    /// <summary>
    /// Whether the request computes <see cref="DataListResult{T}.TotalCount"/>. When <see langword="null"/> (the default),
    /// cursor paging defaults to <see langword="false"/> (matching <see cref="DataListPaging.Cursor"/>) and offset paging defaults to <see langword="true"/> (matching <see cref="DataListPaging.Offset"/>).
    /// </summary>
    public bool? IncludeCount { get; init; }

    /// <summary>The facets to count, or <see langword="null"/> for none.</summary>
    public IReadOnlyList<DataListFacetRequest>? Facets { get; init; }

    /// <summary>The IANA id of the user's time zone (<see cref="DataListRequest.TimeZone"/>), or <see langword="null"/> for UTC.</summary>
    public string? TimeZone { get; init; }
}

/// <summary>What a data list asks a provider for: a page of rows under a sort, a filter tree and a search, plus facet counts.</summary>
public sealed record DataListRequest
{
    private readonly DataListPaging _paging = DataListPaging.None.Instance;
    private readonly IReadOnlyList<DataListSort> _sort = [];
    private readonly DataListFilterGroup _filter = DataListFilterGroup.Empty;
    private readonly IReadOnlyList<DataListFacetRequest> _facets = [];

    /// <summary>Creates an empty request with no paging, sort, filter, search, facets, or time zone. Supports object-initializer syntax.</summary>
    [JsonConstructor]
    public DataListRequest() { }

    /// <summary>Creates a request. Null lists are read as empty and a null <paramref name="paging"/> as <see cref="DataListPaging.None"/>. <paramref name="timeZone"/> is the IANA id of the user's time zone, see <see cref="TimeZone"/>.</summary>
    public DataListRequest(
        DataListPaging paging,
        IReadOnlyList<DataListSort> sort,
        DataListFilterGroup filter,
        DataListSearch? search = null,
        IReadOnlyList<DataListFacetRequest>? facets = null,
        string? timeZone = null)
    {
        TimeZone = timeZone;
        Paging = paging ?? DataListPaging.None.Instance;
        Sort = sort ?? [];
        Filter = filter ?? DataListFilterGroup.Empty;
        Search = search;
        Facets = facets ?? [];
    }

    /// <summary>How to page.</summary>
    public DataListPaging Paging
    {
        get => _paging;
        init => _paging = value ?? DataListPaging.None.Instance;
    }

    /// <summary>The sort rules, most significant first; empty uses the schema default.</summary>
    public IReadOnlyList<DataListSort> Sort
    {
        get => _sort;
        init => _sort = value ?? [];
    }

    /// <summary>The filter tree (rules and query-only rules).</summary>
    public DataListFilterGroup Filter
    {
        get => _filter;
        init => _filter = value ?? DataListFilterGroup.Empty;
    }

    /// <summary>The search, if any.</summary>
    public DataListSearch? Search { get; init; }

    /// <summary>The facets to count.</summary>
    public IReadOnlyList<DataListFacetRequest> Facets
    {
        get => _facets;
        init => _facets = value ?? [];
    }

    /// <summary>
    /// The IANA id of the user's time zone (<c>Europe/Paris</c>), sent by the client with each request; never part of the URL state. A <see cref="FilterValue.Date"/>
    /// on a <see cref="DateTimeOffset"/> or <see cref="DateTime"/> field means that day in this zone, and hour, minute and second units are cut in it.
    /// <see langword="null"/>, or an id the server does not know, means UTC (<see cref="DataListSchema.Sanitize(DataListRequest)"/> clears unknown ids).
    /// </summary>
    public string? TimeZone { get; init; }

    /// <summary>A request for everything: no paging, sort, filter, search or facets.</summary>
    public static DataListRequest Empty { get; } = new();

    /// <inheritdoc />
    public bool Equals(DataListRequest? other) =>
        other is not null
        && Paging == other.Paging
        && SequenceEquality.Equal(Sort, other.Sort)
        && Filter == other.Filter
        && Search == other.Search
        && SequenceEquality.Equal(Facets, other.Facets)
        && TimeZone == other.TimeZone;

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(Paging, SequenceEquality.Hash(Sort), Filter, Search, SequenceEquality.Hash(Facets), TimeZone);
}
