using System.Text.Json;
using Klyroo.Query;
using Klyroo.Query.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Klyroo.Query.Tests;

// Cursor paging backward (Before, FromEnd), the mirror of After: the same pages in memory and on SQLite, with ties and nulls in the sort keys, rows in the
// order of the sort on every page, and the cursors of one direction usable in the other.
public sealed class BackwardCursorTests
{
    public sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int? Score { get; set; }
        public bool? Flag { get; set; }
    }

    private sealed class RowDb(DbContextOptions<RowDb> options) : DbContext(options)
    {
        public DbSet<Row> Rows => Set<Row>();
    }

    private static readonly DataListSchema<Row> Schema = DataListSchema.For<Row>(s => s
        .RowKey(r => r.Id)
        .Field(r => r.Name, f => f.Key("name").Sortable().Filter(DataListFilter.Text()))
        .Field(r => r.Score, f => f.Key("score").Sortable().Filter(DataListFilter.Number()))
        .Field(r => r.Flag, f => f.Key("flag").Sortable())
        .DefaultSort(r => r.Id));

    // Ties on score and flag, nulls in both. Names are plain ASCII words that sort the same in SQLite and in the natural order of memory.
    private static Row[] Data() =>
    [
        new() { Id = 1, Name = "Ann", Score = 10, Flag = true },
        new() { Id = 2, Name = "Bob", Score = null, Flag = false },
        new() { Id = 3, Name = "Cid", Score = 10, Flag = null },
        new() { Id = 4, Name = "Dan", Score = 20, Flag = true },
        new() { Id = 5, Name = "Eve", Score = null, Flag = null },
        new() { Id = 6, Name = "Fay", Score = 10, Flag = false },
        new() { Id = 7, Name = "Gus", Score = 30, Flag = true },
        new() { Id = 8, Name = "Hal", Score = 20, Flag = false },
        new() { Id = 9, Name = "Ivy", Score = null, Flag = true },
        new() { Id = 10, Name = "Jon", Score = 5, Flag = null },
    ];

    private static readonly Dictionary<string, DataListSort[]> Sorts = new()
    {
        ["default"] = [],
        ["score"] = [new("score")],
        ["-score"] = [new("score", Descending: true)],
        ["flag|-score"] = [new("flag"), new("score", Descending: true)],
        ["-flag|score|-name"] = [new("flag", Descending: true), new("score"), new("name", Descending: true)],
    };

    public static TheoryData<string, int> Walks()
    {
        var data = new TheoryData<string, int>();
        foreach (var sort in Sorts.Keys)
            foreach (var take in new[] { 1, 3, 4, 10, 25 })
                data.Add(sort, take);
        return data;
    }

    private sealed record Page(string Ids, string? Previous, string? Next, bool HasPrevious, bool HasNext, int? Total);

    private static Page Shape(DataListResult<Row> result) =>
        new(string.Join(',', result.Items.Select(r => r.Id)), result.PreviousCursor, result.NextCursor, result.HasPreviousPage, result.HasNextPage, result.TotalCount);

    private static DataListRequest Request(DataListPaging paging, IReadOnlyList<DataListSort> sort) => new(paging, sort, DataListFilterGroup.Empty);

    private static Page Memory(DataListRequest request) => Shape(Schema.ExecuteInMemory(Data(), request));

    private static async Task<Page> SqlAsync(RowDb db, DataListRequest request, CancellationToken ct)
    {
        var query = Schema.Apply(db.Rows.AsNoTracking(), request);
        var rows = await EfAsyncQueryExecutor.ToListAsync(query.Rows, ct);
        int? total = query.WantsTotal ? await EfAsyncQueryExecutor.CountAsync(query.Matching, ct) : null;
        return Shape(Schema.ToResult(request, rows, total));
    }

    private static async Task<RowDb> OpenAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(ct);
        var db = new RowDb(new DbContextOptionsBuilder<RowDb>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync(ct);
        db.Rows.AddRange(Data());
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return db;
    }

    [Theory]
    [MemberData(nameof(Walks))]
    public async Task Walking_backward_from_the_end_gives_the_pages_of_the_forward_walk_in_SQL_and_in_memory(string sortName, int take)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenAsync(ct);
        var sort = Sorts[sortName];
        var all = Memory(Request(DataListPaging.None.Instance, sort)).Ids.Split(',');
        Assert.Equal(string.Join(',', all), (await SqlAsync(db, Request(DataListPaging.None.Instance, sort), ct)).Ids);

        var forward = new List<Page>();
        string? after = null;
        do
        {
            var request = Request(new DataListPaging.Cursor(after, take, Count: true), sort);
            var page = Memory(request);
            Assert.Equal(page, await SqlAsync(db, request, ct));
            forward.Add(page);
            after = page.Next;
        } while (after is not null);

        var backward = new List<Page>();
        string? before = null;
        do
        {
            var request = Request(DataListPaging.Cursor.Backward(before, take, count: true), sort);
            var page = Memory(request);
            Assert.Equal(page, await SqlAsync(db, request, ct));
            backward.Add(page);
            before = page.Previous;
        } while (before is not null);

        // every row once, in the order of the sort, both ways; each page is in the order of the sort too
        Assert.Equal(all, forward.SelectMany(p => p.Ids.Split(',')));
        backward.Reverse();
        Assert.Equal(all, backward.SelectMany(p => p.Ids.Split(',')));
        Assert.All(forward.Concat(backward), p => Assert.Equal(10, p.Total));

        // the ends: nothing before the first forward page or after the last backward one, both ways have more pages in the middle
        Assert.False(forward[0].HasPrevious);
        Assert.False(forward[^1].HasNext);
        Assert.False(backward[^1].HasNext);
        Assert.False(backward[0].HasPrevious);
        Assert.Equal(forward.Count > 1, forward[0].HasNext);
        Assert.Equal(backward.Count > 1, backward[^1].HasPrevious);
    }

    [Fact]
    public async Task The_previous_cursor_of_a_forward_page_loads_the_page_before_it_and_the_next_cursor_of_a_backward_page_the_page_after()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenAsync(ct);
        DataListSort[] sort = [new("score", Descending: true)];
        // -score: 7(30) 4(20) 8(20) 1(10) 3(10) 6(10) 10(5) 2(null) 5(null) 9(null)
        var first = Memory(Request(new DataListPaging.Cursor(null, 3), sort));
        var second = Memory(Request(new DataListPaging.Cursor(first.Next, 3), sort));
        Assert.Equal("7,4,8", first.Ids);
        Assert.Equal("1,3,6", second.Ids);
        Assert.NotNull(second.Previous);

        var back = Request(DataListPaging.Cursor.Backward(second.Previous, 3), sort);
        // the same page as the first one, cursors included: nothing before it, and a next cursor since it was loaded before one
        Assert.Equal(first, Memory(back));
        Assert.Equal(first, await SqlAsync(db, back, ct));

        // a backward page loaded before a cursor has a next cursor: forward from it is the page after again
        var again = Request(new DataListPaging.Cursor(Memory(back).Next, 3), sort);
        Assert.Equal("1,3,6", Memory(again).Ids);
        Assert.Equal(Memory(again), await SqlAsync(db, again, ct));

        // a cursor from any page works in either direction: two rows before the row 10 (5) of the sort
        var third = Memory(Request(new DataListPaging.Cursor(second.Next, 2), sort));
        Assert.Equal("10,2", third.Ids);
        var twoBefore = Request(new DataListPaging.Cursor(null, 2) { Before = third.Previous }, sort);
        Assert.Equal("3,6", Memory(twoBefore).Ids);
        Assert.Equal(Memory(twoBefore), await SqlAsync(db, twoBefore, ct));
    }

    [Fact]
    public async Task With_both_cursors_the_page_is_the_last_rows_between_them()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenAsync(ct);
        DataListSort[] sort = [new("score")];
        // score: 10(5) 1(10) 3(10) 6(10) 4(20) 8(20) 7(30) 2(null) 5(null) 9(null)
        var start = Memory(Request(new DataListPaging.Cursor(null, 1), sort));
        var end = Memory(Request(new DataListPaging.Cursor(null, 2) { Before = Memory(Request(DataListPaging.Cursor.Backward(null, 2), sort)).Previous }, sort));
        Assert.Equal("10", start.Ids);
        Assert.Equal("7,2", end.Ids);

        var between = Request(new DataListPaging.Cursor(start.Next, 3) { Before = end.Previous }, sort);
        var page = Memory(between);
        Assert.Equal("6,4,8", page.Ids);
        Assert.True(page.HasPrevious);
        Assert.True(page.HasNext);
        Assert.Equal(page, await SqlAsync(db, between, ct));
    }

    public static TheoryData<string> BadCursors() =>
    [
        "not-a-cursor",
        "",
        Convert.ToBase64String("[\"1\",\"score\",\"3\",\"10\"]"u8.ToArray()),
        // a cursor made for another sort
        "MAKE:name",
    ];

    [Theory]
    [MemberData(nameof(BadCursors))]
    public async Task A_before_cursor_that_does_not_decode_or_fit_the_sort_ends_the_walk(string bad)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenAsync(ct);
        DataListSort[] sort = [new("score", Descending: true)];
        if (bad == "MAKE:name") bad = Memory(Request(new DataListPaging.Cursor(null, 2), [new("name")])).Next!;
        var request = Request(DataListPaging.Cursor.Backward(bad, 3, count: true), sort);

        var memory = Memory(request);
        if (bad.Length == 0)
        {
            // an empty cursor is no cursor: the last page
            Assert.Equal("2,5,9", memory.Ids);
        }
        else
        {
            Assert.Equal(new Page("", null, null, false, false, 10), memory);
        }
        Assert.Equal(memory, await SqlAsync(db, request, ct));
    }

    [Fact]
    public async Task A_tampered_cursor_value_moves_inside_the_result_and_never_throws()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenAsync(ct);
        DataListSort[] sort = [new("score")];
        // the row of a cursor that no longer exists (score 15, key 99) still marks a position: the rows before it
        var made = Memory(Request(new DataListPaging.Cursor(null, 4), sort)).Next!;
        var json = System.Text.Encoding.UTF8.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(made));
        var forged = System.Buffers.Text.Base64Url.EncodeToString(System.Text.Encoding.UTF8.GetBytes(json.Replace("\"6\"", "\"99\"").Replace("\"10\"", "\"15\"")));

        var request = Request(DataListPaging.Cursor.Backward(forged, 2), sort);
        Assert.Equal("3,6", Memory(request).Ids);
        Assert.Equal(Memory(request), await SqlAsync(db, request, ct));
    }

    [Fact]
    public void Sanitize_and_JSON_keep_the_direction()
    {
        var backward = DataListPaging.Cursor.Backward("abc", 0, count: true);
        Assert.Equal("abc", backward.Before);
        Assert.True(backward.FromEnd);
        Assert.Null(backward.After);

        var clean = Assert.IsType<DataListPaging.Cursor>(Schema.Sanitize(Request(backward, [])).Paging);
        Assert.Equal(backward with { Take = Schema.DefaultPageSize }, clean);

        var json = JsonSerializer.Serialize<DataListPaging>(backward, DataListJsonContext.Default.DataListPaging);
        Assert.Contains("\"before\":\"abc\"", json, StringComparison.Ordinal);
        Assert.Contains("\"fromEnd\":true", json, StringComparison.Ordinal);
        Assert.Equal(backward, JsonSerializer.Deserialize(json, DataListJsonContext.Default.DataListPaging));

        // a forward cursor writes what it wrote before
        var forward = JsonSerializer.Serialize<DataListPaging>(new DataListPaging.Cursor("abc", 10), DataListJsonContext.Default.DataListPaging);
        Assert.DoesNotContain("fromEnd", forward, StringComparison.Ordinal);
        Assert.DoesNotContain("before", forward, StringComparison.Ordinal);

        Assert.NotEqual<DataListPaging>(new DataListPaging.Cursor(null, 10), DataListPaging.Cursor.Backward(null, 10));
    }
}
