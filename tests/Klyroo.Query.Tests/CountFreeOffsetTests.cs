using System.Data.Common;
using System.Text.Json;
using Klyroo.Query;
using Klyroo.Query.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Klyroo.Query.Tests;

// Offset paging without the COUNT round trip: Offset { Count = false } reads one row more than the page and reports HasNextPage instead of a total.
public sealed class CountFreeOffsetTests
{
    public sealed class Book
    {
        public int Id { get; set; }
        public string Title { get; set; } = "";
        public int? Year { get; set; }
    }

    private sealed class BookDb(DbContextOptions<BookDb> options) : DbContext(options)
    {
        public DbSet<Book> Books => Set<Book>();
    }

    /// <summary>Every SQL command the context sends, as text.</summary>
    private sealed class CommandLog : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    private static readonly DataListSchema<Book> Schema = DataListSchema.For<Book>(s => s
        .RowKey(b => b.Id)
        .Field(b => b.Title, f => f.Key("title").Sortable().Filter(DataListFilter.Text()))
        .Field(b => b.Year, f => f.Key("year").Sortable().Filter(DataListFilter.Number()))
        .DefaultSort(b => b.Year));

    private static Book[] Data() =>
    [
        new() { Id = 1, Title = "Dune", Year = 1965 },
        new() { Id = 2, Title = "Solaris", Year = 1961 },
        new() { Id = 3, Title = "Neuromancer", Year = 1984 },
        new() { Id = 4, Title = "Hyperion", Year = null },
        new() { Id = 5, Title = "Foundation", Year = 1951 },
        new() { Id = 6, Title = "Ubik", Year = 1969 },
        new() { Id = 7, Title = "Kindred", Year = 1979 },
    ];

    private static async Task<(BookDb Db, CommandLog Log)> OpenAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(ct);
        var log = new CommandLog();
        var db = new BookDb(new DbContextOptionsBuilder<BookDb>().UseSqlite(connection).AddInterceptors(log).Options);
        await db.Database.EnsureCreatedAsync(ct);
        db.Books.AddRange(Data());
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        log.Commands.Clear();
        return (db, log);
    }

    // What an endpoint does, as in the EF Core guide: count only when the query wants a total.
    private static async Task<DataListResult<Book>> RunAsync(BookDb db, DataListRequest request, CancellationToken ct)
    {
        var query = Schema.Apply(db.Books.AsNoTracking(), request);
        var rows = await EfAsyncQueryExecutor.ToListAsync(query.Rows, ct);
        int? total = query.WantsTotal ? await EfAsyncQueryExecutor.CountAsync(query.Matching, ct) : null;
        return Schema.ToResult(request, rows, total);
    }

    private static DataListRequest Page(int skip, int take, bool count) =>
        new(new DataListPaging.Offset(skip, take) { Count = count }, [], DataListFilterGroup.Empty);

    [Fact]
    public async Task Without_a_count_no_COUNT_query_runs_and_the_extra_row_says_whether_a_next_page_exists()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, log) = await OpenAsync(ct);
        await using var _ = db;

        Assert.False(Schema.Apply(db.Books, Page(0, 3, count: false)).WantsTotal);
        var walked = new List<int>();
        var flags = new List<(bool Previous, bool Next)>();
        for (var skip = 0; skip < 9; skip += 3)
        {
            var page = await RunAsync(db, Page(skip, 3, count: false), ct);
            Assert.Null(page.TotalCount);
            Assert.Null(page.NextCursor);
            walked.AddRange(page.Items.Select(b => b.Id));
            flags.Add((page.HasPreviousPage, page.HasNextPage));
        }

        Assert.Equal([5, 2, 1, 6, 7, 3, 4], walked);
        Assert.Equal([(false, true), (true, true), (true, false)], flags);
        Assert.Equal(3, log.Commands.Count);
        Assert.All(log.Commands, sql => Assert.DoesNotContain("COUNT", sql, StringComparison.OrdinalIgnoreCase));
        // the page query asks for one row more than the page
        Assert.All(log.Commands, sql => Assert.Contains("LIMIT", sql, StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_a_count_the_COUNT_query_runs_and_the_flags_come_from_the_total()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, log) = await OpenAsync(ct);
        await using var _ = db;

        var page = await RunAsync(db, Page(3, 3, count: true), ct);

        Assert.Equal(7, page.TotalCount);
        Assert.Equal([6, 7, 3], page.Items.Select(b => b.Id));
        Assert.True(page.HasPreviousPage);
        Assert.True(page.HasNextPage);
        Assert.Contains(log.Commands, sql => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase));

        var last = await RunAsync(db, Page(6, 3, count: true), ct);
        Assert.False(last.HasNextPage);
    }

    [Fact]
    public async Task The_page_query_and_ToResult_over_plain_rows_give_the_same_result_as_memory()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, _) = await OpenAsync(ct);
        await using var __ = db;

        foreach (var (skip, take) in new[] { (0, 2), (2, 2), (4, 3), (5, 2), (6, 1), (7, 5), (20, 5) })
        {
            var request = Page(skip, take, count: false) with { Sort = [new DataListSort("title", Descending: true)] };
            var memory = Schema.ExecuteInMemory(Data(), request);
            var query = Schema.Apply(db.Books.AsNoTracking(), request);
            var sql = Schema.ToResult(request, await EfAsyncQueryExecutor.ToListAsync(query.Page, ct));

            Assert.Equal(Shape(memory), Shape(sql));
            Assert.Equal(Shape(memory), Shape(await RunAsync(db, request, ct)));
        }
    }

    private static (string Ids, int? Total, bool Previous, bool Next) Shape(DataListResult<Book> page) =>
        (string.Join(',', page.Items.Select(b => b.Id)), page.TotalCount, page.HasPreviousPage, page.HasNextPage);

    [Fact]
    public void In_memory_the_total_stays_out_and_the_flags_are_set()
    {
        var data = Data();
        var first = Schema.ExecuteInMemory(data, Page(0, 5, count: false));
        var counted = Schema.ExecuteInMemory(data, Page(0, 5, count: true));

        Assert.Null(first.TotalCount);
        Assert.Equal(7, counted.TotalCount);
        Assert.Equal(counted.Items, first.Items);
        Assert.True(first.HasNextPage);
        Assert.False(first.HasPreviousPage);
        Assert.False(Schema.ExecuteInMemory(Data(), Page(5, 5, count: false)).HasNextPage);
        Assert.False(Schema.ExecuteInMemory(Data(), DataListRequest.Empty).HasNextPage);
    }

    [Fact]
    public void Sanitize_keeps_the_choice_and_the_wire_carries_it()
    {
        var request = Page(-4, 10_000, count: false);

        var clean = Assert.IsType<DataListPaging.Offset>(Schema.Sanitize(request).Paging);
        Assert.False(clean.Count);
        Assert.Equal(0, clean.Skip);
        Assert.Equal(Schema.MaxPageSize, clean.Take);

        var json = JsonSerializer.Serialize(request, DataListJsonContext.Default.DataListRequest);
        Assert.Contains("\"count\":false", json, StringComparison.Ordinal);
        Assert.Equal(request, JsonSerializer.Deserialize(json, DataListJsonContext.Default.DataListRequest));

        // a client that does not know the flag still gets its count
        var old = JsonSerializer.Deserialize("""{"type":"offset","skip":20,"take":10}""", DataListJsonContext.Default.DataListPaging);
        Assert.True(Assert.IsType<DataListPaging.Offset>(old).Count);
        Assert.Equal(new DataListPaging.Offset(20, 10), old);
    }

    [Fact]
    public void A_result_with_a_next_cursor_has_a_next_page_and_the_flags_take_part_in_equality()
    {
        Assert.True(new DataListResult<int>([1], null, "cursor").HasNextPage);
        Assert.False(new DataListResult<int>([1]).HasNextPage);
        Assert.NotEqual(new DataListResult<int>([1]), new DataListResult<int>([1]) { HasNextPage = true });
        Assert.NotEqual(new DataListResult<int>([1]), new DataListResult<int>([1]) { HasPreviousPage = true });
        Assert.Equal(new DataListResult<int>([1]) { HasNextPage = true }, new DataListResult<int>([1]) { HasNextPage = true });
    }

    [Fact]
    public void ToResult_still_asks_for_the_total_of_a_counted_offset_page()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Schema.ToResult(Page(0, 3, count: true), Data()));

        Assert.Contains("Count = false", error.Message, StringComparison.Ordinal);
    }
}
