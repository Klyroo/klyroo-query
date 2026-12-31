using System.Text.Json;
using Klyroo.Query;
using Klyroo.Query.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Klyroo.Query.Tests;

// DataListState.Before: backward paging in a list state, under the URL key cb, in its JSON and in the request it builds. A state without it is unchanged.
public sealed class StateBeforeTests
{
    public sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class RowDb(DbContextOptions<RowDb> options) : DbContext(options)
    {
        public DbSet<Row> Rows => Set<Row>();
    }

    private static readonly DataListSchema<Row> Schema = DataListSchema.For<Row>(s => s
        .RowKey(r => r.Id)
        .Field(r => r.Name, f => f.Key("name").Sortable().Filter(DataListFilter.Text()))
        .DefaultSort(r => r.Id)
        .DefaultPageSize(3));

    private static Row[] Data() => [.. Enumerable.Range(1, 10).Select(i => new Row { Id = i, Name = "N" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture) })];

    private static IEnumerable<KeyValuePair<string, string?>> Pairs(IReadOnlyDictionary<string, string> query) => query.Select(p => new KeyValuePair<string, string?>(p.Key, p.Value));

    [Fact]
    public void A_state_without_before_writes_the_same_keys_json_and_request_as_before()
    {
        var state = Schema.DefaultState with { Cursor = "abc", Search = "x" };

        var query = DataListStateQuery.ToQuery(state, Schema);
        Assert.Equal(["c", "q"], query.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("before", JsonSerializer.Serialize(state, DataListJsonContext.Default.DataListState), StringComparison.Ordinal);

        var paging = Assert.IsType<DataListPaging.Cursor>(state.ToRequest(cursorPaging: true).Paging);
        Assert.Equal(new DataListPaging.Cursor("abc", 3, Count: false), paging);
        Assert.Equal(new DataListPaging.Cursor("abc", 3, Count: true), state.ToRequest(cursorPaging: true, includeCount: true).Paging);
        Assert.Null(DataListStateQuery.FromQuery(Pairs(query), Schema).Before);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("orders")]
    public void Before_is_written_under_cb_and_read_back(string? prefix)
    {
        var state = Schema.DefaultState with { Before = "row-4", Page = 1 };

        var query = DataListStateQuery.ToQuery(state, Schema, prefix);

        var cb = prefix is null ? "cb" : prefix + ".cb";
        Assert.Equal("row-4", query[cb]);
        Assert.DoesNotContain(query.Keys, k => k.EndsWith("c", StringComparison.Ordinal) && !k.EndsWith("cb", StringComparison.Ordinal));
        Assert.DoesNotContain(query.Keys, k => k.EndsWith("p", StringComparison.Ordinal));
        var read = DataListStateQuery.FromQuery(Pairs(query), Schema, prefix);
        Assert.Equal(state, read);
        Assert.Null(read.Cursor);
    }

    [Fact]
    public void An_empty_cb_is_no_before()
    {
        var read = DataListStateQuery.FromQuery([new("cb", ""), new("c", "abc")], Schema);
        Assert.Null(read.Before);
        Assert.Equal("abc", read.Cursor);
    }

    [Fact]
    public void Before_takes_part_in_equality_and_json()
    {
        var state = Schema.DefaultState with { Before = "row-4" };
        Assert.NotEqual(Schema.DefaultState, state);
        Assert.Equal(state, Schema.DefaultState with { Before = "row-4" });
        Assert.Equal(state.GetHashCode(), (Schema.DefaultState with { Before = "row-4" }).GetHashCode());

        var json = JsonSerializer.Serialize(state, DataListJsonContext.Default.DataListState);
        Assert.Contains("\"before\":\"row-4\"", json, StringComparison.Ordinal);
        Assert.Equal(state, JsonSerializer.Deserialize(json, DataListJsonContext.Default.DataListState));
    }

    [Fact]
    public void The_request_of_a_state_with_before_pages_backward()
    {
        var state = Schema.DefaultState with { Before = "row-4" };

        Assert.Equal(DataListPaging.Cursor.Backward("row-4", 3, count: false), state.ToRequest(cursorPaging: true).Paging);
        Assert.Equal(DataListPaging.Cursor.Backward("row-4", 3, count: true), state.ToRequest(new DataListRequestOptions { CursorPaging = true, IncludeCount = true }).Paging);
        // Both cursors: the rows between them.
        Assert.Equal(new DataListPaging.Cursor("row-1", 3, Count: false) { Before = "row-4", FromEnd = true }, (state with { Cursor = "row-1" }).ToRequest(cursorPaging: true).Paging);
        // Offset paging ignores it and defaults to Count = true (can opt out with includeCount: false).
        Assert.True(Assert.IsType<DataListPaging.Offset>(state.ToRequest().Paging).Count);
        Assert.False(Assert.IsType<DataListPaging.Offset>(state.ToRequest(includeCount: false).Paging).Count);
    }

    [Fact]
    public void The_openapi_parameters_list_cb_after_c()
    {
        var names = Schema.ToOpenApiParameters().Select(p => (string)p!["name"]!).ToList();
        Assert.Equal(names.IndexOf("c") + 1, names.IndexOf("cb"));
    }

    [Fact]
    public async Task A_state_read_from_cb_pages_back_the_same_in_memory_and_on_SQLite()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(ct);
        await using var db = new RowDb(new DbContextOptionsBuilder<RowDb>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync(ct);
        db.Rows.AddRange(Data());
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        async Task<DataListResult<Row>> SqlAsync(DataListRequest request)
        {
            var query = Schema.Apply(db.Rows.AsNoTracking(), request);
            var rows = await EfAsyncQueryExecutor.ToListAsync(query.Rows, ct);
            int? total = query.WantsTotal ? await EfAsyncQueryExecutor.CountAsync(query.Matching, ct) : null;
            return Schema.ToResult(request, rows, total);
        }

        // Forward to the third page through the URL, as a list does, then back one page through cb.
        var state = Schema.DefaultState;
        for (var i = 0; i < 2; i++)
        {
            var page = Schema.ExecuteInMemory(Data(), state.ToRequest(cursorPaging: true));
            state = DataListStateQuery.FromQuery(Pairs(DataListStateQuery.ToQuery(state with { Cursor = page.NextCursor }, Schema)), Schema);
        }
        var third = Schema.ExecuteInMemory(Data(), state.ToRequest(cursorPaging: true));
        Assert.Equal([7, 8, 9], third.Items.Select(r => r.Id));

        var back = DataListStateQuery.FromQuery(Pairs(DataListStateQuery.ToQuery(state with { Cursor = null, Before = third.PreviousCursor }, Schema)), Schema);
        var request = Schema.Sanitize(back.ToRequest(cursorPaging: true));
        var memory = Schema.ExecuteInMemory(Data(), request);
        var sql = await SqlAsync(request);

        Assert.Equal([4, 5, 6], memory.Items.Select(r => r.Id));
        Assert.Equal(memory.Items.Select(r => r.Id), sql.Items.Select(r => r.Id));
        Assert.Equal(memory.PreviousCursor, sql.PreviousCursor);
        Assert.Equal(memory.NextCursor, sql.NextCursor);
        Assert.True(sql.HasPreviousPage);
        Assert.True(sql.HasNextPage);
    }
}
