using System.Text.Json.Serialization;

namespace Klyroo.Query;

/// <summary>
/// The state of a data list as the user left it: search, filters (flat AND rules or a nested <see cref="DataListFilterGroup"/> tree), sort, page,
/// page size, layout and, for cursor paging, the cursor (and, paging backward, the cursor the page ends before).
/// Immutable. <see cref="DataListStateQuery"/> converts it to and from URL query keys.
/// </summary>
public sealed record DataListState
{
    /// <summary>The highest page number read from a URL.</summary>
    public const int MaxPage = 1_000_000;

    private readonly string _search = "";
    private readonly IReadOnlyList<FilterRule> _filters = [];
    private readonly DataListFilterGroup? _filterGroup;
    private readonly IReadOnlyList<DataListSort> _sort = [];

    /// <summary>Creates a state with initial defaults: empty search, no filters or sort, page 1, page size 50, table layout. Supports object-initializer syntax.</summary>
    public DataListState() { }

    /// <summary>Creates a state. Null lists are read as empty.</summary>
    [JsonConstructor]
    public DataListState(
        string? search,
        IReadOnlyList<FilterRule>? filters,
        IReadOnlyList<DataListSort>? sort,
        int page = 1,
        int pageSize = 50,
        DataListLayout layout = DataListLayout.Table,
        string? cursor = null,
        string? before = null,
        DataListFilterGroup? filterGroup = null)
    {
        Search = search ?? "";
        Filters = filters ?? [];
        if (filterGroup is not null) FilterGroup = filterGroup;
        Sort = sort ?? [];
        Page = page;
        PageSize = pageSize;
        Layout = layout;
        Cursor = cursor;
        Before = before;
    }

    /// <summary>The search text (<c>q</c>).</summary>
    public string Search
    {
        get => _search;
        init => _search = value ?? "";
    }

    /// <summary>
    /// The flat filter rules combined with AND (<c>f.&lt;key&gt;</c>). Setting this replaces any <see cref="FilterGroup"/> with a flat AND rule list.
    /// When <see cref="FilterGroup"/> holds a flat AND group, this returns its rules; when <see cref="FilterGroup"/> holds an OR or nested group, this is empty.
    /// </summary>
    public IReadOnlyList<FilterRule> Filters
    {
        get => _filters;
        init
        {
            _filters = value ?? [];
            _filterGroup = null;
        }
    }

    /// <summary>
    /// An optional filter tree (supporting OR groups and nested <see cref="DataListFilterGroup"/>s). When <see langword="null"/>, <see cref="Filters"/>
    /// combined with AND is used. Setting this updates <see cref="Filters"/> to the flat rule view when the group is a flat AND group (or empty otherwise).
    /// </summary>
    public DataListFilterGroup? FilterGroup
    {
        get => _filterGroup;
        init
        {
            _filterGroup = value;
            if (value is not null) _filters = ExtractFlatAndRules(value);
        }
    }

    /// <summary>The effective filter tree represented by this state: <see cref="FilterGroup"/> when set, otherwise an AND group of <see cref="Filters"/>.</summary>
    [JsonIgnore]
    public DataListFilterGroup EffectiveFilter =>
        _filterGroup ?? (_filters.Count == 0 ? DataListFilterGroup.Empty : new DataListFilterGroup(FilterCombinator.And, [.. _filters]));

    /// <summary>The sort rules (<c>s</c>); the UI edits one.</summary>
    public IReadOnlyList<DataListSort> Sort
    {
        get => _sort;
        init => _sort = value ?? [];
    }

    /// <summary>The 1-based page (<c>p</c>).</summary>
    public int Page { get; init; } = 1;

    /// <summary>The page size (<c>ps</c>).</summary>
    public int PageSize { get; init; } = 50;

    /// <summary>The layout (<c>l</c>).</summary>
    public DataListLayout Layout { get; init; } = DataListLayout.Table;

    /// <summary>The cursor of the current page in cursor mode (<c>c</c>), <see langword="null"/> on the first page.</summary>
    public string? Cursor { get; init; }

    /// <summary>
    /// Paging backward in cursor mode (<c>cb</c>): the cursor of the row the page ends before (<see cref="DataListResult{T}.PreviousCursor"/> of the page that was on screen), or
    /// <see langword="null"/> to page forward from <see cref="Cursor"/>. <see cref="ToRequest(DataListRequestOptions)"/> then asks for <see cref="DataListPaging.Cursor.Backward"/>. A state usually holds one of the
    /// two; with both, the page holds the rows between them.
    /// </summary>
    public string? Before { get; init; }

    /// <summary>The state with nothing applied: empty search, no filters or sort, page 1, 50 rows, table layout.</summary>
    public static DataListState Initial { get; } = new();

    /// <summary>
    /// Builds the request for this state: offset paging at <see cref="Page"/>, or cursor paging with <see cref="Cursor"/> when <paramref name="cursorPaging"/> is set
    /// (backward, before <see cref="Before"/>, when it is set). When <paramref name="includeCount"/> is <see langword="null"/>, cursor paging defaults to
    /// <c>Count = false</c> and offset paging defaults to <c>Count = true</c>. <paramref name="timeZone"/> is the IANA id of the browser's time zone
    /// (<see cref="DataListRequest.TimeZone"/>); it comes from the client at request time, not from the state.
    /// </summary>
    public DataListRequest ToRequest(
        bool cursorPaging = false,
        IReadOnlyList<DataListFacetRequest>? facets = null,
        string? timeZone = null,
        bool? includeCount = null) =>
        ToRequest(new DataListRequestOptions
        {
            CursorPaging = cursorPaging,
            IncludeCount = includeCount,
            Facets = facets,
            TimeZone = timeZone,
        });

    /// <summary>Builds the request for this state using <paramref name="options"/>.</summary>
    public DataListRequest ToRequest(DataListRequestOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var count = options.IncludeCount ?? !options.CursorPaging;
        DataListPaging paging = options.CursorPaging
            ? string.IsNullOrEmpty(Before)
                ? new DataListPaging.Cursor(Cursor, Math.Max(1, PageSize), Count: count)
                : new DataListPaging.Cursor(Cursor, Math.Max(1, PageSize), Count: count) { Before = Before, FromEnd = true }
            : DataListPaging.Offset.ForPage(Page, PageSize) with { Count = count };
        return new DataListRequest(
            paging,
            Sort,
            EffectiveFilter,
            string.IsNullOrWhiteSpace(Search) ? null : new DataListSearch(Search),
            options.Facets,
            options.TimeZone);
    }

    private static IReadOnlyList<FilterRule> ExtractFlatAndRules(DataListFilterGroup group)
    {
        if (group.Combinator != FilterCombinator.And || group.Children.Count == 0) return [];
        var rules = new List<FilterRule>(group.Children.Count);
        foreach (var child in group.Children)
        {
            if (child is FilterRule rule) rules.Add(rule);
            else return [];
        }
        return rules;
    }

    /// <inheritdoc />
    public bool Equals(DataListState? other) =>
        other is not null
        && Search == other.Search && Page == other.Page && PageSize == other.PageSize
        && Layout == other.Layout && Cursor == other.Cursor && Before == other.Before
        && EffectiveFilter == other.EffectiveFilter && SequenceEquality.Equal(Sort, other.Sort);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(Search, EffectiveFilter, SequenceEquality.Hash(Sort), Page, PageSize, Layout, Cursor, Before);
}
