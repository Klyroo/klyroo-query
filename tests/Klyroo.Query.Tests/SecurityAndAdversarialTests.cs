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
    public void QueryCodec_handles_hostile_query_strings_without_throwing()
    {
        var hostile = new Dictionary<string, string?>
        {
            ["q"] = new string('A', 4096),
            ["page"] = "-999999999999999999999",
            ["size"] = "2147483647",
            ["sort"] = "../../../etc/passwd:desc",
            ["f.name"] = "eq:foo",
            ["f.__proto__"] = "is:admin",
            ["c"] = "%%%invalid%%%",
        };

        var state = DataListStateQuery.FromQuery(hostile, Schema);
        var request = Schema.Sanitize(state.ToRequest());
        var result = Schema.ExecuteInMemory([new Item(1, "Alpha", "open", 10m)], request);
        Assert.NotNull(result);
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
