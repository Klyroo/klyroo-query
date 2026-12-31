using Xunit;

namespace Klyroo.Query.Tests;

/// <summary>
/// Verifies C# 15 closed hierarchy exhaustiveness across assembly boundaries
/// without a fallback discard arm for <see cref="DataListFilterNode"/>,
/// <see cref="FilterValue"/>, and <see cref="DataListPaging"/>.
/// </summary>
public sealed class ClosedHierarchyTests
{
    [Fact]
    public void DataListFilterNode_switch_is_exhaustive_without_discard()
    {
        DataListFilterNode rule = new FilterRule("status", FilterOperator.Is, new FilterValue.Text("open"));
        DataListFilterNode group = DataListFilterGroup.And(rule);

        Assert.Equal("rule:status", DescribeNode(rule));
        Assert.Equal("group:1", DescribeNode(group));
    }

    [Fact]
    public void FilterValue_switch_is_exhaustive_without_discard()
    {
        FilterValue[] values =
        [
            new FilterValue.Text("hi"),
            new FilterValue.Number(42m),
            new FilterValue.Boolean(true),
            new FilterValue.Date(new DateOnly(2026, 11, 28)),
            new FilterValue.Moment(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero)),
            new FilterValue.List(["a", "b"]),
            new FilterValue.NumberRange(1m, 10m),
            new FilterValue.DateRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
            new FilterValue.MomentRange(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), null),
        ];

        var labels = values.Select(DescribeValue).ToArray();
        Assert.Equal(["text", "number", "bool", "date", "moment", "list:2", "numberRange", "dateRange", "momentRange"], labels);
    }

    [Fact]
    public void DataListPaging_switch_is_exhaustive_without_discard()
    {
        DataListPaging[] modes =
        [
            new DataListPaging.Offset(20, 10),
            new DataListPaging.Cursor("abc", 25, Count: true),
            DataListPaging.None.Instance,
        ];

        var labels = modes.Select(DescribePaging).ToArray();
        Assert.Equal(["offset:20:10", "cursor:abc:25", "none"], labels);
    }

    private static string DescribeNode(DataListFilterNode node) => node switch
    {
        FilterRule r => $"rule:{r.Key}",
        DataListFilterGroup g => $"group:{g.Children.Count}",
    };

    private static string DescribeValue(FilterValue value) => value switch
    {
        FilterValue.Text => "text",
        FilterValue.Number => "number",
        FilterValue.Boolean => "bool",
        FilterValue.Date => "date",
        FilterValue.Moment => "moment",
        FilterValue.List l => $"list:{l.Values.Count}",
        FilterValue.NumberRange => "numberRange",
        FilterValue.DateRange => "dateRange",
        FilterValue.MomentRange => "momentRange",
    };

    private static string DescribePaging(DataListPaging paging) => paging switch
    {
        DataListPaging.Offset o => $"offset:{o.Skip}:{o.Take}",
        DataListPaging.Cursor c => $"cursor:{c.After}:{c.Take}",
        DataListPaging.None => "none",
    };
}
