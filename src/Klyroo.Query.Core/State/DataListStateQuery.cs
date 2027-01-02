using System.Globalization;
using System.Text;

namespace Klyroo.Query;

/// <summary>
/// Encodes and decodes a <see cref="DataListState"/> to and from URL query key-value pairs.
/// Supply a custom implementation via <see cref="DataListQueryOptions.Codec"/> to customize URL representation.
/// </summary>
public interface IDataListUrlCodec
{
    /// <summary>Writes the query keys of <paramref name="state"/> that differ from <paramref name="schema"/> defaults.</summary>
    IReadOnlyDictionary<string, string> ToQuery(DataListState state, DataListSchema schema, string? prefix = null);

    /// <summary>Reads a <see cref="DataListState"/> from query pairs, falling back to <paramref name="schema"/> defaults for invalid or absent keys.</summary>
    DataListState FromQuery(IEnumerable<KeyValuePair<string, string?>> query, DataListSchema schema, string? prefix = null, string? timeZone = null);
}

/// <summary>Options controlling how <see cref="DataListStateQuery"/> encodes and decodes URL query parameters.</summary>
public sealed record DataListQueryOptions
{
    private readonly string _filterTreeKey = "fg";

    /// <summary>The default options: readable <c>f.&lt;key&gt;</c> rules for a flat filter, and one compact <c>fg</c> key for a filter with OR or nested groups.</summary>
    public static DataListQueryOptions Default { get; } = new();

    /// <summary>
    /// When <see langword="true"/> (the default), non-flat filter trees (OR groups or nested <see cref="DataListFilterGroup"/>s) are encoded compactly under
    /// <see cref="FilterTreeKey"/> (default <c>fg</c>), while flat AND rule lists use readable <c>f.&lt;key&gt;=...</c> query parameters.
    /// <see langword="false"/> leaves such a tree out of the URL: a reload or a shared link then loses it.
    /// </summary>
    public bool EncodeFilterGroups { get; init; } = true;

    /// <summary>The query parameter name used for compact filter-group trees when <see cref="EncodeFilterGroups"/> is <see langword="true"/>. Defaults to <c>fg</c>.</summary>
    public string FilterTreeKey
    {
        get => _filterTreeKey;
        init
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _filterTreeKey = value;
        }
    }

    /// <summary>An optional custom URL codec. When set, <see cref="DataListStateQuery"/> delegates encoding and decoding to it.</summary>
    public IDataListUrlCodec? Codec { get; init; }
}

/// <summary>
/// Converts a <see cref="DataListState"/> to and from URL query keys, as plain functions (no Blazor, no <c>NavigationManager</c>), under an
/// optional prefix joined with a dot (<c>users.q</c>). Values equal to the defaults of the schema are left out, and bad input is dropped, never thrown.
/// </summary>
/// <remarks>
/// The keys:
/// <list type="table">
/// <item><term><c>q</c></term><description>the search text</description></item>
/// <item><term><c>p</c></term><description>the 1-based page, at least 1 and at most <see cref="DataListState.MaxPage"/></description></item>
/// <item><term><c>ps</c></term><description>the page size, from 1 to the schema's maximum</description></item>
/// <item><term><c>s</c></term><description>the sort, <c>name|-age</c> (a leading <c>-</c> is descending); present and empty means "no sort"</description></item>
/// <item><term><c>f.&lt;key&gt;</c></term><description>a filter rule with the default operator of its kind</description></item>
/// <item><term><c>f.&lt;key&gt;.&lt;op&gt;</c></term><description>a filter rule with another operator (<c>contains is isAnyOf isNot gt gte lt lte between before after isEmpty isNotEmpty startsWith endsWith</c>)</description></item>
/// <item><term><c>fg</c></term><description>optional compact OR/nested filter group tree when <see cref="DataListQueryOptions.EncodeFilterGroups"/> is enabled</description></item>
/// <item><term><c>c</c></term><description>the cursor</description></item>
/// <item><term><c>cb</c></term><description>paging backward, the cursor the page ends before (<see cref="DataListState.Before"/>)</description></item>
/// <item><term><c>l</c></term><description><c>table</c> or <c>grid</c></description></item>
/// </list>
/// </remarks>
public static class DataListStateQuery
{
    /// <summary>The default built-in URL codec using <see cref="DataListQueryOptions.Default"/>.</summary>
    public static IDataListUrlCodec DefaultCodec { get; } = new BuiltInUrlCodec(DataListQueryOptions.Default);

    /// <summary>Creates an <see cref="IDataListUrlCodec"/> configured with <paramref name="options"/>.</summary>
    public static IDataListUrlCodec CreateCodec(DataListQueryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Codec ?? new BuiltInUrlCodec(options);
    }

    /// <summary>Writes the keys of a state that differ from the defaults. Rules the schema does not accept are left out, so the result always reads back.</summary>
    /// <param name="state">The state.</param>
    /// <param name="schema">The schema giving the defaults, the filter kinds and the sortable keys.</param>
    /// <param name="prefix">An optional key prefix for pages with several data lists.</param>
    /// <returns>Raw (not URL-encoded) keys and values, in a stable order.</returns>
    public static IReadOnlyDictionary<string, string> ToQuery(DataListState state, DataListSchema schema, string? prefix = null) =>
        ToQuery(state, schema, DataListQueryOptions.Default, prefix);

    /// <summary>Writes the keys of a state using <paramref name="options"/> (including optional compact OR-group encoding or a custom <see cref="IDataListUrlCodec"/>).</summary>
    /// <param name="state">The state.</param>
    /// <param name="schema">The schema giving the defaults, the filter kinds and the sortable keys.</param>
    /// <param name="options">URL encoding options.</param>
    /// <param name="prefix">An optional key prefix for pages with several data lists.</param>
    public static IReadOnlyDictionary<string, string> ToQuery(DataListState state, DataListSchema schema, DataListQueryOptions options, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Codec is { } codec) return codec.ToQuery(state, schema, prefix);
        return ToQueryCore(state, schema, options, prefix);
    }

    /// <summary>
    /// Reads a state from query keys. Starts from the schema defaults, so an empty query gives <see cref="DataListSchema.DefaultState"/>. Never throws on bad input.
    /// </summary>
    public static DataListState FromQuery(IEnumerable<KeyValuePair<string, string?>> query, DataListSchema schema, string? prefix = null) =>
        FromQuery(query, schema, DataListQueryOptions.Default, prefix, null);

    /// <summary>
    /// <see cref="FromQuery(IEnumerable{KeyValuePair{string, string?}}, DataListSchema, string?)"/> for a request that has a time zone.
    /// </summary>
    public static DataListState FromQuery(IEnumerable<KeyValuePair<string, string?>> query, DataListSchema schema, string? prefix, string? timeZone) =>
        FromQuery(query, schema, DataListQueryOptions.Default, prefix, timeZone);

    /// <summary>
    /// Reads a state from query keys using <paramref name="options"/> (including optional compact OR-group decoding or a custom <see cref="IDataListUrlCodec"/>).
    /// </summary>
    public static DataListState FromQuery(
        IEnumerable<KeyValuePair<string, string?>> query,
        DataListSchema schema,
        DataListQueryOptions options,
        string? prefix = null,
        string? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Codec is { } codec) return codec.FromQuery(query, schema, prefix, timeZone);
        return FromQueryCore(query, schema, options, prefix, timeZone);
    }

    private sealed class BuiltInUrlCodec(DataListQueryOptions options) : IDataListUrlCodec
    {
        public IReadOnlyDictionary<string, string> ToQuery(DataListState state, DataListSchema schema, string? prefix = null) =>
            ToQueryCore(state, schema, options, prefix);

        public DataListState FromQuery(IEnumerable<KeyValuePair<string, string?>> query, DataListSchema schema, string? prefix = null, string? timeZone = null) =>
            FromQueryCore(query, schema, options, prefix, timeZone);
    }

    private static IReadOnlyDictionary<string, string> ToQueryCore(DataListState state, DataListSchema schema, DataListQueryOptions options, string? prefix)
    {
        var defaults = schema.DefaultState;
        var query = new Dictionary<string, string>(StringComparer.Ordinal);

        if (state.Search != defaults.Search) query[Key(prefix, "q")] = state.Search;

        if (string.IsNullOrEmpty(state.Cursor) && string.IsNullOrEmpty(state.Before))
        {
            var page = Math.Clamp(state.Page, 1, DataListState.MaxPage);
            if (page != defaults.Page) query[Key(prefix, "p")] = page.ToString(CultureInfo.InvariantCulture);
        }

        var size = Math.Clamp(state.PageSize, 1, schema.MaxPageSize);
        if (size != defaults.PageSize) query[Key(prefix, "ps")] = size.ToString(CultureInfo.InvariantCulture);

        var sort = CleanSort(state.Sort, schema);
        if (!SequenceEquality.Equal(sort, defaults.Sort))
            query[Key(prefix, "s")] = string.Join('|', sort.Select(s => s.Descending ? "-" + s.Key : s.Key));

        var effective = state.EffectiveFilter;
        if (options.EncodeFilterGroups && NeedsTreeEncoding(effective, schema))
        {
            var budget = schema.MaxFilterRules;
            var cleaned = CleanGroup(effective, schema, ref budget, 0);
            if (cleaned.Children.Count > 0 && cleaned != defaults.EffectiveFilter)
                query[Key(prefix, options.FilterTreeKey)] = FormatGroup(cleaned, schema);
            else if (cleaned.Children.Count == 0 && defaults.Filters.Count > 0)
                WriteFlatFilters([], schema, prefix, query);
        }
        else
        {
            WriteFlatFilters(state.Filters, schema, prefix, query);
        }

        if (!string.IsNullOrEmpty(state.Cursor)) query[Key(prefix, "c")] = state.Cursor;
        if (!string.IsNullOrEmpty(state.Before)) query[Key(prefix, "cb")] = state.Before;
        if (state.Layout != defaults.Layout) query[Key(prefix, "l")] = state.Layout == DataListLayout.Grid ? "grid" : "table";
        return query;
    }

    private static DataListState FromQueryCore(
        IEnumerable<KeyValuePair<string, string?>> query,
        DataListSchema schema,
        DataListQueryOptions options,
        string? prefix,
        string? timeZone)
    {
        var defaults = schema.DefaultState;
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        var filterNames = Key(prefix, "f.");
        Dictionary<string, List<string>>? repeated = null;
        foreach (var (key, value) in query)
        {
            if (key is null || value is null) continue;
            if (pairs.TryAdd(key, value)) continue;
            // A GET form sends a checkbox per option under one name: the repeats of a filter key are read as one value.
            if (!key.StartsWith(filterNames, StringComparison.Ordinal)) continue;
            repeated ??= new(StringComparer.Ordinal);
            if (!repeated.TryGetValue(key, out var all)) repeated[key] = all = [pairs[key]];
            all.Add(value);
        }
        if (repeated is not null)
        {
            foreach (var (name, values) in repeated)
                if (TryResolve(name[filterNames.Length..], schema, out _, out _, out var repeatedFilter)) pairs[name] = MergeRepeated(repeatedFilter.Kind, values);
        }

        var search = pairs.GetValueOrDefault(Key(prefix, "q")) ?? defaults.Search;

        var page = defaults.Page;
        if (pairs.TryGetValue(Key(prefix, "p"), out var p) && int.TryParse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var pn))
            page = Math.Clamp(pn, 1, DataListState.MaxPage);

        var size = defaults.PageSize;
        if (pairs.TryGetValue(Key(prefix, "ps"), out var ps) && int.TryParse(ps, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var sn))
            size = Math.Clamp(sn, 1, schema.MaxPageSize);

        var sort = defaults.Sort;
        if (pairs.TryGetValue(Key(prefix, "s"), out var s))
        {
            var parsed = ParseSort(s, schema);
            sort = s.Length == 0 ? [] : parsed.Count > 0 ? parsed : defaults.Sort;
        }

        var zone = TimeZones.Resolve(timeZone);
        DataListFilterGroup? filterGroup = null;
        IReadOnlyList<FilterRule> filters;
        if (options.EncodeFilterGroups
            && pairs.TryGetValue(Key(prefix, options.FilterTreeKey), out var rawTree)
            && !string.IsNullOrEmpty(rawTree)
            && TryParseGroup(rawTree, schema, zone, out var parsedGroup))
        {
            filterGroup = parsedGroup;
            filters = [];
        }
        else
        {
            filters = ReadFilters(pairs, schema, prefix, defaults.Filters, zone);
        }

        var layout = defaults.Layout;
        if (pairs.TryGetValue(Key(prefix, "l"), out var l) && Enum.TryParse<DataListLayout>(l, ignoreCase: true, out var parsedLayout)
            && Enum.IsDefined(parsedLayout) && !int.TryParse(l, out _))
            layout = parsedLayout;

        var cursor = pairs.GetValueOrDefault(Key(prefix, "c"));
        var before = pairs.GetValueOrDefault(Key(prefix, "cb"));
        var state = new DataListState(search, filters, sort, page, size, layout, string.IsNullOrEmpty(cursor) ? null : cursor)
        {
            Before = string.IsNullOrEmpty(before) ? null : before,
        };
        return filterGroup is not null ? state with { FilterGroup = filterGroup } : state;
    }

    // ---- compact OR-group / nested tree encoding: or(status=Open,Pending;and(age.gte=30;active=true))

    private static bool NeedsTreeEncoding(DataListFilterGroup group, DataListSchema schema)
    {
        if (group.Children.Count == 0) return false;
        if (group.Combinator != FilterCombinator.And) return true;
        var seen = new HashSet<(string Key, FilterOperator Op)>();
        foreach (var child in group.Children)
        {
            if (child is not FilterRule rule) return true;
            if (!schema.TryGetFilter(rule.Key, out var filter) || !filter.IsValid(rule)) continue;
            if (!seen.Add((rule.Key, rule.Operator))) return true;
        }
        return false;
    }

    private static DataListFilterGroup CleanGroup(DataListFilterGroup group, DataListSchema schema, ref int budget, int depth)
    {
        var children = new List<DataListFilterNode>();
        foreach (var child in group.Children)
        {
            switch (child)
            {
                case FilterRule rule when budget > 0 && schema.TryGetFilter(rule.Key, out var filter) && filter.IsValid(rule):
                    var normalized = rule.Operator is FilterOperator.IsEmpty or FilterOperator.IsNotEmpty && rule.IncludeEmpty
                        ? rule with { IncludeEmpty = false }
                        : rule;
                    budget--;
                    children.Add(normalized);
                    break;
                case DataListFilterGroup nested when depth < DataListSchema.MaxFilterDepth:
                    var clean = CleanGroup(nested, schema, ref budget, depth + 1);
                    if (clean.Children.Count > 0) children.Add(clean);
                    break;
            }
        }
        return new DataListFilterGroup(group.Combinator, children);
    }

    private static string FormatGroup(DataListFilterGroup group, DataListSchema schema)
    {
        var sb = new StringBuilder();
        AppendGroup(sb, group, schema);
        return sb.ToString();
    }

    private static void AppendGroup(StringBuilder sb, DataListFilterGroup group, DataListSchema schema)
    {
        sb.Append(group.Combinator == FilterCombinator.Or ? "or(" : "and(");
        for (var i = 0; i < group.Children.Count; i++)
        {
            if (i > 0) sb.Append(';');
            switch (group.Children[i])
            {
                case FilterRule rule when schema.TryGetFilter(rule.Key, out var filter):
                    var name = rule.Operator == filter.DefaultOperator ? rule.Key : rule.Key + "." + OperatorName(rule.Operator);
                    sb.Append(name).Append('=').Append(EscapeTreeValue(FilterRuleText.Format(rule)));
                    break;
                case DataListFilterGroup nested:
                    AppendGroup(sb, nested, schema);
                    break;
            }
        }
        sb.Append(')');
    }

    private static string EscapeTreeValue(string text)
    {
        if (text.AsSpan().IndexOfAny("();=") < 0) return text;
        var sb = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            switch (c)
            {
                case '(': sb.Append("%28"); break;
                case ')': sb.Append("%29"); break;
                case ';': sb.Append("%3B"); break;
                case '=': sb.Append("%3D"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    private static string UnescapeTreeValue(string text)
    {
        if (!text.Contains('%')) return text;
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && i + 2 < text.Length && TryTreeEscape(text.AsSpan(i + 1, 2), out var c))
            {
                sb.Append(c);
                i += 2;
            }
            else
            {
                sb.Append(text[i]);
            }
        }
        return sb.ToString();
    }

    private static bool TryTreeEscape(ReadOnlySpan<char> hex, out char c)
    {
        if (hex.Equals("28", StringComparison.OrdinalIgnoreCase)) { c = '('; return true; }
        if (hex.Equals("29", StringComparison.OrdinalIgnoreCase)) { c = ')'; return true; }
        if (hex.Equals("3B", StringComparison.OrdinalIgnoreCase)) { c = ';'; return true; }
        if (hex.Equals("3D", StringComparison.OrdinalIgnoreCase)) { c = '='; return true; }
        c = default;
        return false;
    }

    private static bool TryParseGroup(string raw, DataListSchema schema, TimeZoneInfo? zone, out DataListFilterGroup group)
    {
        group = DataListFilterGroup.Empty;
        if (raw.Length > 16_384) return false;
        var pos = 0;
        var budget = schema.MaxFilterRules;
        if (!ParseGroupNode(raw, ref pos, schema, zone, ref budget, 0, out var parsed) || pos != raw.Length || parsed.Children.Count == 0)
            return false;
        group = parsed;
        return true;
    }

    private static bool ParseGroupNode(
        string text,
        ref int pos,
        DataListSchema schema,
        TimeZoneInfo? zone,
        ref int budget,
        int depth,
        out DataListFilterGroup group)
    {
        group = DataListFilterGroup.Empty;
        if (depth > DataListSchema.MaxFilterDepth) return false;

        FilterCombinator combinator;
        if (text.AsSpan(pos).StartsWith("or(", StringComparison.OrdinalIgnoreCase))
        {
            combinator = FilterCombinator.Or;
            pos += 3;
        }
        else if (text.AsSpan(pos).StartsWith("and(", StringComparison.OrdinalIgnoreCase))
        {
            combinator = FilterCombinator.And;
            pos += 4;
        }
        else
        {
            return false;
        }

        var children = new List<DataListFilterNode>();
        while (pos < text.Length && text[pos] != ')')
        {
            if (text.AsSpan(pos).StartsWith("or(", StringComparison.OrdinalIgnoreCase)
                || text.AsSpan(pos).StartsWith("and(", StringComparison.OrdinalIgnoreCase))
            {
                if (!ParseGroupNode(text, ref pos, schema, zone, ref budget, depth + 1, out var nested)) return false;
                if (nested.Children.Count > 0) children.Add(nested);
            }
            else
            {
                var start = pos;
                while (pos < text.Length && text[pos] is not ';' and not ')') pos++;
                var segment = text[start..pos];
                var eq = segment.IndexOf('=');
                if (eq > 0 && budget > 0)
                {
                    var name = segment[..eq];
                    var val = UnescapeTreeValue(segment[(eq + 1)..]);
                    if (TryResolve(name, schema, out var key, out var op, out var filter)
                        && FilterRuleText.Parse(filter, key, op ?? filter.DefaultOperator, val, zone) is { } rule)
                    {
                        budget--;
                        children.Add(rule);
                    }
                }
            }
            if (pos < text.Length && text[pos] == ';') pos++;
            else if (pos < text.Length && text[pos] != ')') return false;
        }
        if (pos >= text.Length || text[pos] != ')') return false;
        pos++;
        group = new DataListFilterGroup(combinator, children);
        return true;
    }

    // ---- flat URL reading/writing

    private static string MergeRepeated(FilterKind kind, List<string> values)
    {
        var filled = values.Where(v => v.Length > 0).ToList();
        if (kind == FilterKind.Option) return string.Join(',', filled);
        var payload = filled.FirstOrDefault(v => v != FilterRuleText.IncludeEmptyToken);
        var includeEmpty = filled.Contains(FilterRuleText.IncludeEmptyToken);
        if (payload is null) return includeEmpty ? FilterRuleText.IncludeEmptyToken : "";
        return includeEmpty ? payload + "," + FilterRuleText.IncludeEmptyToken : payload;
    }

    internal static string Key(string? prefix, string name) => string.IsNullOrEmpty(prefix) ? name : prefix + "." + name;

    private static List<DataListSort> CleanSort(IReadOnlyList<DataListSort> sort, DataListSchema schema)
    {
        var clean = new List<DataListSort>();
        foreach (var rule in sort)
            if (rule is not null && schema.SortKeys.Contains(rule.Key) && clean.All(c => c.Key != rule.Key)) clean.Add(rule);
        return clean;
    }

    private static List<DataListSort> ParseSort(string text, DataListSchema schema)
    {
        var sort = new List<DataListSort>();
        foreach (var token in text.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var descending = token.StartsWith('-');
            var key = descending ? token[1..] : token;
            if (schema.SortKeys.Contains(key) && sort.All(r => r.Key != key)) sort.Add(new DataListSort(key, descending));
        }
        return sort;
    }

    private static string FilterKey(string? prefix, DataListFilter filter, string key, FilterOperator op) =>
        Key(prefix, FilterParameterName(key, op, filter));

    /// <summary>The bare token that means "include empty rows" in the text of a filter rule (<c>~</c>).</summary>
    public const string IncludeEmptyToken = FilterRuleText.IncludeEmptyToken;

    /// <summary>
    /// The name, without the list prefix, of the query key that carries the rule of a filter: <c>f.status</c> for the default operator of the filter, <c>f.status.isNot</c> for another one. A form that submits
    /// a filter as GET fields uses it, so its fields are the keys <see cref="FromQuery(IEnumerable{KeyValuePair{string, string?}}, DataListSchema, string?)"/> reads.
    /// </summary>
    /// <param name="key">The key of the filter.</param>
    /// <param name="op">The operator of the rule.</param>
    /// <param name="filter">The filter, to know its default operator; <see langword="null"/> always names the operator.</param>
    public static string FilterParameterName(string key, FilterOperator op, DataListFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        return filter is not null && op == filter.DefaultOperator ? "f." + key : "f." + key + "." + OperatorName(op);
    }

    /// <summary>The name of an operator in a query key: its name in camelCase (<c>isAnyOf</c>).</summary>
    /// <param name="op">The operator.</param>
    public static string OperatorName(FilterOperator op) => FilterRuleText.OperatorName(op);

    /// <summary>Writes one value into the text of a filter rule: <c>,</c> <c>~</c> and <c>%</c> become <c>%2C</c> <c>%7E</c> <c>%25</c>, so that a form field holds a value the reader takes back unchanged.</summary>
    /// <param name="value">The value.</param>
    public static string EscapeValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return FilterRuleText.Escape(value);
    }

    private static void WriteFlatFilters(IReadOnlyList<FilterRule> stateFilters, DataListSchema schema, string? prefix, Dictionary<string, string> query)
    {
        var rules = new List<FilterRule>();
        foreach (var rule in stateFilters)
        {
            if (rule is null || !schema.TryGetFilter(rule.Key, out var filter) || !filter.IsValid(rule)) continue;
            var normalized = rule.Operator is FilterOperator.IsEmpty or FilterOperator.IsNotEmpty && rule.IncludeEmpty ? rule with { IncludeEmpty = false } : rule;
            if (rules.Any(r => r.Key == normalized.Key && r.Operator == normalized.Operator)) continue;
            rules.Add(normalized);
        }

        var defaults = schema.DefaultState.Filters;
        var overridden = rules.Where(r => !defaults.Contains(r)).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            if (defaults.Contains(rule) && !overridden.Contains(rule.Key)) continue;
            schema.TryGetFilter(rule.Key, out var filter);
            query[FilterKey(prefix, filter!, rule.Key, rule.Operator)] = FilterRuleText.Format(rule);
        }
        foreach (var def in defaults)
        {
            if (rules.Any(r => r.Key == def.Key)) continue;
            schema.TryGetFilter(def.Key, out var filter);
            query[FilterKey(prefix, filter!, def.Key, def.Operator)] = "";
        }
    }

    private static List<FilterRule> ReadFilters(Dictionary<string, string> pairs, DataListSchema schema, string? prefix, IReadOnlyList<FilterRule> defaults, TimeZoneInfo? zone)
    {
        var fromUrl = new List<FilterRule>();
        var cleared = new HashSet<string>(StringComparer.Ordinal);
        var filterPrefix = Key(prefix, "f.");
        foreach (var (name, raw) in pairs)
        {
            if (!name.StartsWith(filterPrefix, StringComparison.Ordinal)) continue;
            if (!TryResolve(name[filterPrefix.Length..], schema, out var key, out var op, out var filter)) continue;
            if (raw.Length == 0) { cleared.Add(key); continue; }
            var rule = FilterRuleText.Parse(filter, key, op ?? filter.DefaultOperator, raw, zone);
            if (rule is null || fromUrl.Any(r => r.Key == rule.Key && r.Operator == rule.Operator)) continue;
            fromUrl.Add(rule);
        }

        ReadRangeFields(pairs, schema, filterPrefix, fromUrl, cleared, zone);

        var overridden = fromUrl.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var result = defaults.Where(d => !overridden.Contains(d.Key) && !cleared.Contains(d.Key)).ToList();
        result.AddRange(fromUrl);
        return result;
    }

    private static void ReadRangeFields(Dictionary<string, string> pairs, DataListSchema schema, string filterPrefix, List<FilterRule> fromUrl, HashSet<string> cleared, TimeZoneInfo? zone)
    {
        Dictionary<string, (string From, string To, DataListFilter Filter)>? ranges = null;
        foreach (var (name, raw) in pairs)
        {
            if (!name.StartsWith(filterPrefix, StringComparison.Ordinal)) continue;
            var rest = name[filterPrefix.Length..];
            var dot = rest.LastIndexOf('.');
            if (dot <= 0 || schema.TryGetFilter(rest, out _)) continue;
            var part = rest[(dot + 1)..];
            var isFrom = part.Equals("from", StringComparison.OrdinalIgnoreCase);
            if (!isFrom && !part.Equals("to", StringComparison.OrdinalIgnoreCase)) continue;
            var key = rest[..dot];
            if (!schema.TryGetFilter(key, out var filter) || !filter.AllowedOperators.Contains(FilterOperator.Between)) continue;
            ranges ??= new(StringComparer.Ordinal);
            var current = ranges.GetValueOrDefault(key, ("", "", filter));
            ranges[key] = isFrom ? (raw, current.Item2, filter) : (current.Item1, raw, filter);
        }
        if (ranges is null) return;
        foreach (var (key, (from, to, filter)) in ranges)
        {
            if (fromUrl.Any(r => r.Key == key && r.Operator == FilterOperator.Between)) continue;
            if (from.Length == 0 && to.Length == 0) { cleared.Add(key); continue; }
            var includeEmpty = pairs.TryGetValue(filterPrefix + key + ".between", out var companion) && companion.Split(',').Contains(FilterRuleText.IncludeEmptyToken);
            var rule = FilterRuleText.Parse(filter, key, FilterOperator.Between, from + ".." + to + (includeEmpty ? "," + FilterRuleText.IncludeEmptyToken : ""), zone);
            if (rule is not null) fromUrl.Add(rule);
        }
    }

    private static bool TryResolve(string rest, DataListSchema schema, out string key, out FilterOperator? op, out DataListFilter filter)
    {
        if (schema.TryGetFilter(rest, out filter!))
        {
            key = rest;
            op = null;
            return true;
        }
        var dot = rest.LastIndexOf('.');
        if (dot > 0 && FilterRuleText.TryParseOperator(rest[(dot + 1)..], out var parsed) && schema.TryGetFilter(rest[..dot], out filter!))
        {
            key = rest[..dot];
            op = parsed;
            return true;
        }
        key = "";
        op = null;
        filter = null!;
        return false;
    }

    /// <summary>Reports whether a query key belongs to the managed keys of a data list under <paramref name="prefix"/>.</summary>
    internal static bool IsManagedKey(string key, string? prefix, DataListQueryOptions options)
    {
        var rest = string.IsNullOrEmpty(prefix)
            ? key
            : key.Length > prefix.Length && key[prefix.Length] == '.' && key.StartsWith(prefix, StringComparison.Ordinal)
                ? key[(prefix.Length + 1)..]
                : null;
        if (rest is null) return false;
        return rest is "q" or "p" or "ps" or "s" or "c" or "cb" or "l"
            || rest.StartsWith("f.", StringComparison.Ordinal)
            || (options.EncodeFilterGroups && rest == options.FilterTreeKey);
    }
}
