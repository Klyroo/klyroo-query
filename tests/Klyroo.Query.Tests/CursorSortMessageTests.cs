using Klyroo.Query;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Klyroo.Query.Tests;

// Sanitize keeps a sort key that a cursor cannot carry: the in-memory executor carries a Guid, a database does not, and offset paging sorts by any of
// them. Running such a request throws, so the message has to tell which key, why and what to do.
public sealed class CursorSortMessageTests
{
    private sealed record Item(int Id, Version Release);

    public sealed class Ticket
    {
        public int Id { get; set; }
        public Guid Token { get; set; }
    }

    private sealed class TicketDb(DbContextOptions<TicketDb> options) : DbContext(options)
    {
        public DbSet<Ticket> Tickets => Set<Ticket>();
    }

    [Fact]
    public void In_memory_a_sort_field_a_cursor_cannot_carry_names_the_key_and_the_ways_out()
    {
        var schema = DataListSchema.For<Item>(s => s.RowKey(x => x.Id).Field(x => x.Release, f => f.Key("release").Sortable()));
        var request = new DataListRequest(new DataListPaging.Cursor(null, 10), [new DataListSort("release")], DataListFilterGroup.Empty);

        Assert.Equal("release", Assert.Single(schema.Sanitize(request).Sort).Key);
        var error = Assert.Throws<InvalidOperationException>(() => schema.ExecuteInMemory([new Item(1, new Version(1, 0))], request));

        Assert.Contains("'release'", error.Message, StringComparison.Ordinal);
        Assert.Contains("offset", error.Message, StringComparison.Ordinal);
        Assert.Contains("another field", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task On_a_database_a_Guid_sort_field_names_the_key_and_the_ways_out()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(ct);
        await using var db = new TicketDb(new DbContextOptionsBuilder<TicketDb>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var schema = DataListSchema.For<Ticket>(s => s.RowKey(x => x.Id).Field(x => x.Token, f => f.Key("token").Sortable()));
        var request = new DataListRequest(new DataListPaging.Cursor(null, 10), [new DataListSort("token")], DataListFilterGroup.Empty);

        var error = Assert.Throws<InvalidOperationException>(() => schema.Apply(db.Tickets, request));

        Assert.Contains("'token'", error.Message, StringComparison.Ordinal);
        Assert.Contains("offset", error.Message, StringComparison.Ordinal);
        Assert.Contains("another field", error.Message, StringComparison.Ordinal);
    }
}
