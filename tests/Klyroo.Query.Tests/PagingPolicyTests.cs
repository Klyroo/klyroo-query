using System.Text.Json;
using Klyroo.Query;
using Xunit;

namespace Klyroo.Query.Tests;

public sealed class PagingPolicyTests
{
    private sealed record Item(int Id, string Name);

    private static readonly DataListSchema<Item> Schema = DataListSchema.For<Item>(s => s
        .RowKey(x => x.Id)
        .Field(x => x.Name, f => f.Key("name").Sortable())
        .DefaultSort(x => x.Id)
        .DefaultPageSize(20));

    private static readonly Item[] Rows = [.. Enumerable.Range(1, 100).Select(i => new Item(i, $"Item {i}"))];

    [Fact]
    public void Sanitize_keeps_a_request_without_paging_by_default()
    {
        var request = new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.Empty);

        Assert.IsType<DataListPaging.None>(Schema.Sanitize(request).Paging);
        Assert.IsType<DataListPaging.None>(Schema.Sanitize(request, DataListPagingPolicy.Keep).Paging);
    }

    [Fact]
    public void RequirePage_replaces_no_paging_with_the_first_page_of_the_default_size()
    {
        var request = new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.Empty);

        var clean = Schema.Sanitize(request, DataListPagingPolicy.RequirePage);

        Assert.Equal(new DataListPaging.Offset(0, 20), clean.Paging);
        Assert.Equal(20, Schema.ExecuteInMemory(Rows, clean).Items.Count);
    }

    [Fact]
    public void RequirePage_pages_a_JSON_request_that_left_paging_out()
    {
        var request = JsonSerializer.Deserialize("{}", DataListJsonContext.Default.DataListRequest)!;

        var clean = Schema.Sanitize(request, DataListPagingPolicy.RequirePage);

        Assert.Equal(new DataListPaging.Offset(0, 20), clean.Paging);
    }

    [Fact]
    public void RequirePage_leaves_offset_and_cursor_paging_as_Sanitize_does()
    {
        var offset = new DataListRequest(new DataListPaging.Offset(-5, 10_000), [], DataListFilterGroup.Empty);
        var cursor = new DataListRequest(new DataListPaging.Cursor(null, 0), [], DataListFilterGroup.Empty);

        Assert.Equal(Schema.Sanitize(offset), Schema.Sanitize(offset, DataListPagingPolicy.RequirePage));
        Assert.Equal(Schema.Sanitize(cursor), Schema.Sanitize(cursor, DataListPagingPolicy.RequirePage));
    }
}
