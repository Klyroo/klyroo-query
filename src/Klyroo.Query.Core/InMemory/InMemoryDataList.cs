using System.Runtime.InteropServices;

namespace Klyroo.Query;

/// <summary>
/// Runs a <see cref="DataListRequest"/> against an in-memory list: search, filter tree, stable multi-key sort, offset or cursor paging, total count
/// and facets. The predicate is built as an expression (see the internal <c>FilterExpressions</c>) and compiled, so the IQueryable applier can
/// reuse the same definition of every operator.
/// </summary>
public static class InMemoryDataList
{
    /// <summary>
    /// Executes a request. The request is first passed through <see cref="DataListSchema.Sanitize(DataListRequest)"/>. Query-only filters are skipped.
    /// Rows with a null along a field path (<c>e.Department.Name</c> with no department) are read as empty rather than throwing.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="schema">The schema of the rows.</param>
    /// <param name="items">The rows; enumerated once.</param>
    /// <param name="request">What to compute.</param>
    /// <exception cref="InvalidOperationException">Cursor paging on a schema without a row key, or a sort field of a type the cursor cannot carry.</exception>
    public static DataListResult<T> ExecuteInMemory<T>(this DataListSchema<T> schema, IEnumerable<T> items, DataListRequest request)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(request);

        var clean = schema.Sanitize(request);
        // The rows are read by position, which only an array and a List are known to do at no cost (an ImmutableList walks a tree): any other list is copied.
        var rows = items as T[] ?? items as List<T> as IReadOnlyList<T> ?? [.. items];

        var zone = TimeZones.Resolve(clean.TimeZone) ?? TimeZoneInfo.Utc;
        var predicate = schema.GetPredicate(clean.Filter, clean.Search, excludeKey: null, zone);

        // The rows that match, kept only when a facet reads them too: a page alone is selected in one pass over the source.
        IReadOnlyList<T>? matching = predicate is null ? rows : null;
        IReadOnlyList<DataListFacetResult>? facets = null;
        if (clean.Facets.Count > 0)
        {
            var results = new List<DataListFacetResult>(clean.Facets.Count);
            foreach (var facet in clean.Facets)
            {
                var ownRule = facet.Mode == FacetMode.ExcludeSelf && HasRule(clean.Filter, facet.Key);
                results.Add(ownRule
                    ? CountFacet(schema, rows, schema.GetPredicate(clean.Filter, clean.Search, facet.Key, zone), facet)
                    : CountFacet(schema, matching ??= Matching(rows, predicate), null, facet));
            }
            facets = results;
        }
        if (matching is not null)
        {
            rows = matching;
            predicate = null;
        }

        var sort = clean.Sort.Count > 0 ? clean.Sort : schema.DefaultSort;
        var sortFields = sort.Select(s => schema.TryGetField(s.Key, out var f) ? (Field: f, Rule: s) : throw new InvalidOperationException()).ToList();

        switch (clean.Paging)
        {
            case DataListPaging.Offset offset:
                {
                    var order = new RowOrder<T>(schema, sortFields);
                    List<T> page;
                    int total;
                    // The first pages are selected in one pass; a page deep in the list is as many rows to keep as a sort, which finds it without ordering the others.
                    if (order.IsSorted && ((long)offset.Skip + offset.Take) * 8 <= rows.Count)
                    {
                        page = order.Select(rows, predicate, window: null, offset.Skip + offset.Take, fromEnd: false, out total);
                        page.RemoveRange(0, Math.Min(offset.Skip, page.Count));
                    }
                    else
                    {
                        rows = Matching(rows, predicate);
                        total = rows.Count;
                        page = order.Sort(rows).Skip(offset.Skip).Take(offset.Take).ToList();
                    }
                    // without Count the total stays out of the result, as on a database, where it is never computed; the flags are the same either way
                    return new DataListResult<T>(page, offset.Count ? total : null, null, facets)
                    {
                        HasNextPage = (long)offset.Skip + page.Count < total,
                        HasPreviousPage = offset.Skip > 0,
                    };
                }
            case DataListPaging.Cursor cursor:
                return ExecuteCursor(schema, rows, predicate, sortFields, cursor, facets);
            default:
                rows = Matching(rows, predicate);
                return new DataListResult<T>(new RowOrder<T>(schema, sortFields).Sort(rows).ToList(), rows.Count, null, facets);
        }
    }

    /// <summary>A <see cref="DataListProvider{T}"/> over a list, for a data list whose rows are in memory.</summary>
    public static DataListProvider<T> InMemoryProvider<T>(this DataListSchema<T> schema, IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(items);
        var rows = items as IReadOnlyList<T> ?? [.. items];
        return (request, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(schema.ExecuteInMemory(rows, request));
        };
    }

    private static IReadOnlyList<T> Matching<T>(IReadOnlyList<T> rows, Func<T, bool>? predicate) => predicate is null ? rows : rows.Where(predicate).ToList();

    private static bool HasRule(DataListFilterGroup group, string key)
    {
        foreach (var child in group.Children)
        {
            if (child is FilterRule rule ? rule.Key == key : child is DataListFilterGroup nested && HasRule(nested, key)) return true;
        }
        return false;
    }

    /// <summary>The order of a request: the sort fields, then the row key when the schema has one, then the position in the list.</summary>
    private sealed class RowOrder<T>
    {
        private readonly (RowReader<T> Reader, bool Descending)[] _levels;

        public RowOrder(DataListSchema<T> schema, List<(DataListField<T> Field, DataListSort Rule)> sort)
        {
            var levels = sort.Select(s => (s.Field.Reader, s.Rule.Descending));
            _levels = [.. schema.HasRowKey ? levels.Append((schema.RowKeyReader, false)) : levels];
        }

        public bool IsSorted => _levels.Length > 0;

        public IEnumerable<T> Sort(IReadOnlyList<T> rows)
        {
            if (!IsSorted) return rows;
            var ordered = _levels[0].Reader.OrderBy(rows, _levels[0].Descending);
            foreach (var (reader, descending) in _levels.AsSpan(1)) ordered = reader.ThenBy(ordered, descending);
            return ordered;
        }

        public List<T> Select(IReadOnlyList<T> rows, Func<T, bool>? match, Func<T, bool>? window, int count, bool fromEnd, out int matching) =>
            _levels[0].Reader.Select(rows, match, window, count, _levels[0].Descending, _levels.Length > 1 ? CompareTies : null, fromEnd, out matching);

        private int CompareTies(T a, T b)
        {
            foreach (var (reader, descending) in _levels.AsSpan(1))
            {
                var c = reader.Compare(a, b, descending);
                if (c != 0) return c;
            }
            return 0;
        }

        /// <summary>The order of a row against the row a cursor marks: the sort values, then the row key.</summary>
        public Func<T, int> CompareTo(object?[] values, object? key)
        {
            var levels = new Func<T, int>[_levels.Length];
            for (var i = 0; i < levels.Length; i++) levels[i] = _levels[i].Reader.CompareTo(i < values.Length ? values[i] : key, _levels[i].Descending);
            return row =>
            {
                foreach (var level in levels)
                {
                    var c = level(row);
                    if (c != 0) return c;
                }
                return 0;
            };
        }
    }

    private static DataListResult<T> ExecuteCursor<T>(
        DataListSchema<T> schema,
        IReadOnlyList<T> rows,
        Func<T, bool>? predicate,
        List<(DataListField<T> Field, DataListSort Rule)> sort,
        DataListPaging.Cursor cursor,
        IReadOnlyList<DataListFacetResult>? facets)
    {
        if (!schema.HasRowKey) throw new InvalidOperationException("Cursor paging needs a row key: declare RowKey(e => e.Id) in the schema.");
        foreach (var (field, _) in sort)
        {
            if (!TextConvert.IsSupported(field.Accessor.UnderlyingType))
                throw new InvalidOperationException(CursorPaging.NotCarried(field.Key, field.Accessor.UnderlyingType));
        }

        var keyType = schema.RowKeyAccessor!.UnderlyingType;
        if (!TextConvert.IsSupported(keyType))
            throw new InvalidOperationException($"The row key ({keyType.Name}) cannot be carried by a cursor.");

        var signature = CursorPaging.Signature([.. sort.Select(s => s.Rule)]);
        var order = new RowOrder<T>(schema, sort);

        bool TryRead(string text, out object?[] values, out object? key)
        {
            key = null;
            values = [];
            return DataListCursor.TryDecode(text, signature, sort.Count, out var keyText, out var texts, schema.CursorCodec)
                && TryParseValues(sort, texts, out values)
                && TextConvert.TryParse(keyText, keyType, out key);
        }

        // The rows strictly after After and strictly before Before. A cursor that does not decode, or was made for another sort, ends the walk: an empty
        // page and no cursors. Restarting at the first page would make an infinite scroll loop on the same rows forever.
        var hasAfter = !string.IsNullOrEmpty(cursor.After);
        var hasBefore = !string.IsNullOrEmpty(cursor.Before);
        Func<T, int>? toAfter = null, toBefore = null;
        if (hasAfter)
        {
            if (!TryRead(cursor.After!, out var values, out var key)) return EndOfWalk();
            toAfter = order.CompareTo(values, key);
        }
        if (hasBefore)
        {
            if (!TryRead(cursor.Before!, out var values, out var key)) return EndOfWalk();
            toBefore = order.CompareTo(values, key);
        }
        Func<T, bool>? window = (toAfter, toBefore) switch
        {
            (null, null) => null,
            (not null, null) => row => toAfter(row) > 0,
            (null, not null) => row => toBefore(row) < 0,
            _ => row => toAfter(row) > 0 && toBefore(row) < 0,
        };

        // Forward, the first Take rows of the window; backward, the last Take rows, still in the order of the sort. One more row tells whether others remain.
        var backward = cursor.IsBackward;
        var page = order.Select(rows, predicate, window, Math.Min(cursor.Take, int.MaxValue - 1) + 1, backward, out var matching);
        int? total = cursor.Count ? matching : null;
        var more = page.Count > cursor.Take;
        if (more) page.RemoveAt(backward ? 0 : page.Count - 1);

        string? next = null, previous = null;
        if (page.Count > 0)
        {
            string Encode(T row) => DataListCursor.Encode(signature, schema.GetRowKey(row), [.. sort.Select(s => CursorValue.Format(s.Field.Getter(row)))], schema.CursorCodec);
            // the side the walk goes to has a cursor when rows remain there; the side it came from when it started at a cursor
            if (backward ? more : hasAfter) previous = Encode(page[0]);
            if (backward ? hasBefore : more) next = Encode(page[^1]);
        }
        return new DataListResult<T>(page, total, next, facets) { PreviousCursor = previous };

        DataListResult<T> EndOfWalk() => new([], cursor.Count ? (predicate is null ? rows.Count : rows.Count(predicate)) : null, null, facets);
    }

    private static bool TryParseValues<T>(
        List<(DataListField<T> Field, DataListSort Rule)> sort,
        string?[] texts,
        out object?[] values)
    {
        values = new object?[texts.Length];
        for (var i = 0; i < texts.Length; i++)
        {
            if (texts[i] is null) continue;
            if (!CursorValue.TryParse(texts[i]!, sort[i].Field.Accessor.UnderlyingType, out values[i])) return false;
        }
        return true;
    }

    private static DataListFacetResult CountFacet<T>(DataListSchema<T> schema, IReadOnlyList<T> rows, Func<T, bool>? predicate, DataListFacetRequest facet)
    {
        schema.TryGetField(facet.Key, out var field);
        // Only some values: the texts a rule would match ("12.50" is the 12.5 of a number field), compared the way the options are written.
        HashSet<string>? wanted = null;
        if (facet.Values is { Count: > 0 })
        {
            wanted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var text in facet.Values)
            {
                if (TextConvert.TryParse(text, field!.Accessor.UnderlyingType, out var converted) && TextConvert.Format(converted) is { } formatted) wanted.Add(formatted);
            }
        }

        if (!field!.IsCollection && field.Reader.TryCount(rows, predicate, out var byText, out var empty))
            return FacetResults.Create(facet, wanted is null ? byText : byText.Where(o => wanted.Contains(o.Key)), empty, schema.MaxFacetBuckets);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var missing = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (predicate is not null && !predicate(row)) continue;
            // a row counts once per distinct value, whatever the number of elements that carry it
            seen.Clear();
            foreach (var value in field.Values(row))
                if (TextConvert.Format(value) is { } text) seen.Add(text);
            if (seen.Count == 0) missing++;
            foreach (var text in seen)
            {
                if (wanted is null || wanted.Contains(text)) CollectionsMarshal.GetValueRefOrAddDefault(counts, text, out _)++;
            }
        }

        return FacetResults.Create(facet, counts, missing, schema.MaxFacetBuckets);
    }
}

/// <summary>The part of a facet shared by the in-memory executor and the IQueryable applier: search among the options, order, window, totals.</summary>
internal static class FacetResults
{
    public static DataListFacetResult Create(DataListFacetRequest facet, IEnumerable<KeyValuePair<string, int>> counts, int missing, int maxBuckets)
    {
        // a facet scoped to values counts all of them: the cap bounds an open facet, and the values are few and asked for
        if (facet.Values is { Count: > 0 } values) maxBuckets = Math.Max(maxBuckets, values.Count);
        // the cap comes first: the options kept are the most counted ones, and the search and the window apply among them
        var ranked = counts.OrderByDescending(o => o.Value).ThenBy(o => o.Key, StringComparer.Ordinal).ToList();
        var truncated = ranked.Count > maxBuckets;
        IEnumerable<KeyValuePair<string, int>> options = truncated ? ranked.Take(maxBuckets) : ranked;
        if (!string.IsNullOrWhiteSpace(facet.Search))
        {
            var needle = facet.Search.Trim();
            options = options.Where(o => TextFold.Contains(o.Key, needle));
        }
        var all = options.ToList();
        IEnumerable<KeyValuePair<string, int>> window = all.Skip(facet.Skip);
        if (facet.Limit is { } limit) window = window.Take(limit);
        return new DataListFacetResult(
            facet.Key,
            [.. window.Select(o => new DataListFacetOption(o.Key, o.Value))],
            facet.IncludeMissing ? missing : null,
            all.Count)
        {
            Truncated = truncated,
        };
    }
}
