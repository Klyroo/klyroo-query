using Xunit;

namespace Klyroo.Query.Tests;

/// <summary>
/// Verifies C# 15 closed hierarchy exhaustiveness across assembly boundaries
/// without a fallback discard arm for <see cref="DataListFilterNode"/>.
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

    private static string DescribeNode(DataListFilterNode node) => node switch
    {
        FilterRule r => $"rule:{r.Key}",
        DataListFilterGroup g => $"group:{g.Children.Count}",
    };
}
