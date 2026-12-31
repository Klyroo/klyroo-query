namespace Klyroo.Query;

/// <summary>One option of a facet and the number of rows that have it.</summary>
/// <param name="Value">The value as text: invariant culture, <c>true</c>/<c>false</c>, enum name, ISO dates.</param>
/// <param name="Count">The row count.</param>
public sealed record DataListFacetOption(string Value, int Count);

/// <summary>The counts of one facet.</summary>
public sealed record DataListFacetResult
{
    /// <summary>Creates a facet result.</summary>
    public DataListFacetResult(string key, IReadOnlyList<DataListFacetOption> options, int? missing = null, int total = 0)
    {
        Key = key;
        Options = options ?? [];
        Missing = missing;
        Total = total;
    }

    /// <summary>The key of the filter.</summary>
    public string Key { get; init; }

    /// <summary>The options, by count descending then value (ordinal), after <c>Search</c>, <c>Skip</c> and <c>Limit</c>.</summary>
    public IReadOnlyList<DataListFacetOption> Options { get; init; }

    /// <summary>Rows where the field is empty, when requested.</summary>
    public int? Missing { get; init; }

    /// <summary>The number of distinct options before <c>Skip</c> and <c>Limit</c> (after <c>Search</c>); more are available when <c>Skip + Options.Count &lt; Total</c>.</summary>
    public int Total { get; init; }

    /// <summary>The facet has more distinct values than <see cref="DataListSchema.MaxFacetBuckets"/>: the options are the ones with the highest counts, and the others are not listed or counted in <see cref="Total"/>. A UI can say "more values".</summary>
    public bool Truncated { get; init; }

    /// <inheritdoc />
    public bool Equals(DataListFacetResult? other) =>
        other is not null && Key == other.Key && Missing == other.Missing && Total == other.Total && Truncated == other.Truncated
        && SequenceEquality.Equal(Options, other.Options);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Key, Missing, Total, Truncated, SequenceEquality.Hash(Options));
}

/// <summary>
/// A typed aggregate summary value for a field or column, returned in <see cref="DataListResult{T}.Summaries"/> so remote providers
/// can deliver footer sums, averages, counts or formatted labels in a single round-trip without boxing to <see cref="object"/>.
/// </summary>
public sealed record DataListSummaryEntry
{
    /// <summary>A numeric aggregate value (sum, average, min, max), or <see langword="null"/> when not numeric.</summary>
    public decimal? Number { get; init; }

    /// <summary>An integer count aggregate, or <see langword="null"/> when not a count.</summary>
    public long? Count { get; init; }

    /// <summary>A pre-formatted or textual summary value, or <see langword="null"/> when none.</summary>
    public string? Text { get; init; }

    /// <summary>Creates a numeric summary entry.</summary>
    public static DataListSummaryEntry FromNumber(decimal value) => new() { Number = value };

    /// <summary>Creates a count summary entry.</summary>
    public static DataListSummaryEntry FromCount(long value) => new() { Count = value };

    /// <summary>Creates a text summary entry.</summary>
    public static DataListSummaryEntry FromText(string value) => new() { Text = value };
}

/// <summary>A page of rows and what goes with it.</summary>
/// <typeparam name="T">The row type.</typeparam>
/// <param name="Items">The rows of the page.</param>
/// <param name="TotalCount">Rows matching the filter and search across all pages; <see langword="null"/> when not computed.</param>
/// <param name="NextCursor">The cursor of the last row of the page, for the page after it, or <see langword="null"/> when no row comes after (cursor paging only). A backward page has one when it was loaded before a cursor.</param>
/// <param name="Facets">The requested facet counts.</param>
public sealed record DataListResult<T>(
    IReadOnlyList<T> Items,
    int? TotalCount = null,
    string? NextCursor = null,
    IReadOnlyList<DataListFacetResult>? Facets = null)
{
    private readonly bool _hasNextPage;

    /// <summary>
    /// Whether rows follow this page. Offset paging: rows exist after <c>Skip + Items.Count</c> (from the total, or from the extra row read when the request
    /// set <see cref="DataListPaging.Offset.Count"/> to <see langword="false"/>). Cursor paging: <see cref="NextCursor"/> is set, which this property always
    /// reports. <see langword="false"/> without paging.
    /// </summary>
    public bool HasNextPage
    {
        get => _hasNextPage || NextCursor is not null;
        init => _hasNextPage = value;
    }

    private readonly bool _hasPreviousPage;

    /// <summary>
    /// The cursor of the first row of the page, for the page before it (<c>DataListPaging.Cursor.Backward(PreviousCursor, take)</c>), or <see langword="null"/>
    /// when no row comes before (cursor paging only). A forward page has one when it was loaded after a cursor; a backward page when rows remain before it.
    /// </summary>
    public string? PreviousCursor { get; init; }

    /// <summary>
    /// Whether rows come before this page. Offset paging: <see cref="DataListPaging.Offset.Skip"/> is above 0. Cursor paging: <see cref="PreviousCursor"/> is set,
    /// which this property always reports. <see langword="false"/> without paging.
    /// </summary>
    public bool HasPreviousPage
    {
        get => _hasPreviousPage || PreviousCursor is not null;
        init => _hasPreviousPage = value;
    }

    /// <summary>
    /// Optional typed per-key aggregate summaries computed alongside the page (e.g. column totals, averages, or counts), keyed by field or column key.
    /// <see langword="null"/> when no summaries were computed.
    /// </summary>
    public IReadOnlyDictionary<string, DataListSummaryEntry>? Summaries { get; init; }

    /// <summary>Value equality: the items are compared one by one with their own equality, like the other lists of the model.</summary>
    public bool Equals(DataListResult<T>? other) =>
        other is not null && TotalCount == other.TotalCount && NextCursor == other.NextCursor && PreviousCursor == other.PreviousCursor
        && HasNextPage == other.HasNextPage && HasPreviousPage == other.HasPreviousPage
        && SequenceEquality.Equal(Items, other.Items)
        && (Facets is null ? other.Facets is null : other.Facets is not null && SequenceEquality.Equal(Facets, other.Facets))
        && SequenceEquality.EqualDictionaries(Summaries, other.Summaries);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(
            TotalCount,
            NextCursor,
            PreviousCursor,
            HasNextPage,
            HasPreviousPage,
            SequenceEquality.Hash(Items),
            Facets is null ? 0 : SequenceEquality.Hash(Facets),
            SequenceEquality.HashDictionary(Summaries));
}

/// <summary>Loads a page of rows for a request. The same shape for an in-memory list, an EF query or an HTTP call.</summary>
/// <typeparam name="T">The row type.</typeparam>
/// <param name="request">What to load.</param>
/// <param name="cancellationToken">Cancels a stale request.</param>
public delegate ValueTask<DataListResult<T>> DataListProvider<T>(DataListRequest request, CancellationToken cancellationToken);
