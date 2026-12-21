using Klyroo.Query;
using Xunit;

namespace Klyroo.Query.Tests;

public sealed class SecurityAndAdversarialTests
{
    private sealed record Item(int Id, string Name, string Status, decimal Amount);

    private static readonly DataListSchema<Item> Schema = DataListSchema.For<Item>(s => s
        .RowKey(x => x.Id)
        .RowLabel(x => x.Name)
        .Search(x => x.Name)
        .Field(x => x.Id, f => f.Key("id").Sortable())
        .Field(x => x.Name, f => f.Key("name").Sortable().Filter(DataListFilter.Text()))
        .Field(x => x.Status, f => f.Key("status").Filter(DataListFilter.Option().WithFacets()))
        .Field(x => x.Amount, f => f.Key("amount").Sortable().Filter(DataListFilter.Number(min: 0)))
        .DefaultSort(x => x.Id)
        .MaxPageSize(50));

    [Fact]
    public void Deeply_nested_filter_tree_is_capped_at_MaxFilterDepth_without_stack_overflow()
    {
        DataListFilterNode node = new FilterRule("name", FilterOperator.Contains, new FilterValue.Text("needle"));
        for (var i = 0; i < 128; i++)
        {
            node = new DataListFilterGroup(FilterCombinator.And, [node]);
        }

        var request = new DataListRequest(
            DataListPaging.Offset.ForPage(1, 25),
            [],
            (DataListFilterGroup)node);

        var sanitized = Schema.Sanitize(request);
        Assert.True(MeasureDepth(sanitized.Filter) <= DataListSchema.MaxFilterDepth);

        var result = Schema.ExecuteInMemory([new Item(1, "needle", "open", 10m)], sanitized);
        Assert.Single(result.Items);
    }

    [Fact]
    public void Oversized_rule_list_and_unknown_fields_and_invalid_timezone_are_stripped()
    {
        var rules = Enumerable.Range(0, 500)
            .Select(i => (DataListFilterNode)new FilterRule(i % 2 == 0 ? "name" : "__proto__", FilterOperator.Contains, new FilterValue.Text($"v{i}")))
            .ToArray();

        var request = new DataListRequest(
            DataListPaging.Offset.ForPage(999_999, 10_000),
            [new DataListSort("'; DROP TABLE items; --", Descending: true)],
            new DataListFilterGroup(FilterCombinator.And, rules),
            new DataListSearch(new string('x', 5_000)),
            timeZone: "../../etc/localtime");

        var sanitized = Schema.Sanitize(request);
        var offset = Assert.IsType<DataListPaging.Offset>(sanitized.Paging);
        Assert.Equal(50, offset.Take);
        Assert.Null(sanitized.TimeZone);
        Assert.All(sanitized.Sort, s => Assert.Equal("id", s.Key));
        Assert.True(CountRules(sanitized.Filter) <= Schema.MaxFilterRules);
    }

    [Theory]
    [InlineData("not-base64!!!")]
    [InlineData("e30")]
    [InlineData("eyJ2IjoxLCJ2YWx1ZXMiOlsiYSIsImIiXX0")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Tampered_or_malformed_cursor_tokens_fail_closed_gracefully(string badCursor)
    {
        Assert.False(DataListCursor.TryDecode(badCursor, "sig", 1, out _, out _));

        var dataset = new[]
        {
            new Item(1, "Alpha", "open", 10m),
            new Item(2, "Beta", "open", 20m),
        };
        var req = new DataListRequest(new DataListPaging.Cursor(badCursor, Take: 10), [new DataListSort("id")], DataListFilterGroup.Empty);

        var result = Schema.ExecuteInMemory(dataset, req);
        Assert.Empty(result.Items);
    }

    [Fact]
    public void QueryCodec_reads_hostile_query_strings_into_a_bounded_state()
    {
        // The keys a list writes (q, p, ps, s, f.*, l, c), each with a value meant to break or widen the query.
        var hostile = new Dictionary<string, string?>
        {
            ["q"] = new string('A', 4096),
            ["p"] = "-5",
            ["ps"] = "2147483647",
            ["s"] = "../../../etc/passwd|-amount|-amount|status",
            ["f.name.eq"] = "foo",
            ["f.__proto__"] = "admin",
            ["f.status"] = string.Join(',', Enumerable.Range(0, 2000).Select(i => $"s{i}")),
            ["f.amount.gt"] = "NaN",
            ["f.amount.between"] = "10..x",
            ["l"] = "<script>",
            ["c"] = "%%%invalid%%%",
        };

        var state = DataListStateQuery.FromQuery(hostile, Schema);

        Assert.Equal(1, state.Page);
        Assert.Equal(50, state.PageSize);
        Assert.Equal([new DataListSort("amount", Descending: true)], state.Sort);
        Assert.Equal(DataListLayout.Table, state.Layout);
        var rule = Assert.Single(state.Filters);
        Assert.Equal(("status", FilterOperator.IsAnyOf), (rule.Key, rule.Operator));

        var request = Schema.Sanitize(state.ToRequest());
        Assert.Equal(Schema.MaxSearchLength, request.Search!.Term.Length);
        Assert.Equal(Schema.MaxListValues, Assert.IsType<FilterValue.List>(Assert.IsType<FilterRule>(Assert.Single(request.Filter.Children)).Value).Values.Count);
        Assert.Equal(new DataListPaging.Offset(0, 50), request.Paging);

        // A cursor that does not decode ends the walk with an empty page instead of an error.
        Item[] rows = [new(1, "Alpha", "open", 10m)];
        var bad = DataListStateQuery.FromQuery([new("c", "%%%invalid%%%")], Schema);
        Assert.Single(Schema.ExecuteInMemory(rows, Schema.Sanitize((bad with { Cursor = null }).ToRequest(cursorPaging: true))).Items);
        var page = Schema.ExecuteInMemory(rows, Schema.Sanitize(bad.ToRequest(cursorPaging: true)));
        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
    }

    private static int MeasureDepth(DataListFilterNode node) => node switch
    {
        DataListFilterGroup g when g.Children.Count == 0 => 0,
        DataListFilterGroup g => 1 + g.Children.Max(MeasureDepth),
        _ => 0,
    };

    private static int CountRules(DataListFilterNode node) => node switch
    {
        DataListFilterGroup g => g.Children.Sum(CountRules),
        FilterRule => 1,
    };
}
