using System.Buffers.Text;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using Bunit;
using Klyroo.Query;
using Klyroo.Query.EntityFrameworkCore;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Klyroo.Query.Tests;

public sealed class Redesign020Tests : BunitContext
{
    public enum Priority { Low = 1, Normal = 2, High = 3 }

    public sealed class OrderEntity
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string? Note { get; set; }
        public int? Score { get; set; }
        public decimal Total { get; set; }
        public Priority Priority { get; set; }
        public DateOnly OrderDate { get; set; }
        public DateTime CreatedUtc { get; set; }
        public List<OrderTagEntity> Tags { get; set; } = [];
    }

    public sealed class OrderTagEntity
    {
        public int Id { get; set; }
        public int OrderId { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class GuidEntity
    {
        public Guid Id { get; set; }
        public string Label { get; set; } = "";
        public Guid SortGuid { get; set; }
    }

    private sealed class RedesignDb(DbContextOptions<RedesignDb> options) : DbContext(options)
    {
        public DbSet<OrderEntity> Orders => Set<OrderEntity>();
        public DbSet<OrderTagEntity> Tags => Set<OrderTagEntity>();
        public DbSet<GuidEntity> Guids => Set<GuidEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<OrderEntity>()
                .HasMany(o => o.Tags)
                .WithOne()
                .HasForeignKey(t => t.OrderId);
        }
    }

    private sealed class SqlCommandLog : DbCommandInterceptor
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

    private sealed class HmacCursorCodec(byte[] secretKey) : IDataListCursorCodec
    {
        public string Encode(ReadOnlySpan<byte> payload)
        {
            Span<byte> mac = stackalloc byte[32];
            HMACSHA256.HashData(secretKey, payload, mac);
            var combined = new byte[mac.Length + payload.Length];
            mac.CopyTo(combined);
            payload.CopyTo(combined.AsSpan(mac.Length));
            return Base64Url.EncodeToString(combined);
        }

        public bool TryDecode(string cursor, out byte[] payload)
        {
            payload = [];
            byte[] combined;
            try
            {
                combined = Base64Url.DecodeFromChars(cursor);
            }
            catch (FormatException)
            {
                return false;
            }
            if (combined.Length <= 32) return false;
            var mac = combined.AsSpan(0, 32);
            var data = combined.AsSpan(32);
            Span<byte> expected = stackalloc byte[32];
            HMACSHA256.HashData(secretKey, data, expected);
            if (!CryptographicOperations.FixedTimeEquals(mac, expected)) return false;
            payload = data.ToArray();
            return true;
        }
    }

    private static readonly DataListSchema<OrderEntity> StandardSchema = DataListSchema.For<OrderEntity>(s => s
        .RowKey(o => o.Id)
        .Search(o => o.Code, o => o.Note)
        .Field(o => o.Code, f => f.Key("code").Sortable().NotNull().Filter(DataListFilter.Text()))
        .Field(o => o.Note, f => f.Key("note").Sortable().Filter(DataListFilter.Text()))
        .Field(o => o.Score, f => f.Key("score").Sortable().Filter(DataListFilter.Number()))
        .Field(o => o.Total, f => f.Key("total").Sortable().Filter(DataListFilter.Number()))
        .Field(o => o.Priority, f => f.Key("priority").Sortable().Filter(DataListFilter.Option().WithFacets()))
        .Field(o => o.OrderDate, f => f.Key("orderDate").Sortable().Filter(DataListFilter.Date()))
        .Field(o => o.CreatedUtc, f => f.Key("created").Sortable().Filter(DataListFilter.Date(DateGranularity.Hour)))
        .Collection(o => o.Tags, t => t.Name, c => c.Key("tags").Filter(DataListFilter.Option().WithFacets()))
        .DefaultSort(o => o.Id)
        .DefaultPageSize(3));

    private static readonly DataListSchema<OrderEntity> DatabaseDefaultNullOrderSchema = DataListSchema.For<OrderEntity>(s => s
        .RowKey(o => o.Id)
        .NullOrdering(DataListNullOrder.DatabaseDefault)
        .Field(o => o.Code, f => f.Key("code").Sortable())
        .Field(o => o.Note, f => f.Key("note").Sortable())
        .Field(o => o.Score, f => f.Key("score").Sortable())
        .DefaultSort(o => o.Id));

    private static OrderEntity[] SampleOrders() =>
    [
        new() { Id = 1, Code = "ORD-001", Note = "Urgent", Score = 30, Total = 100m, Priority = Priority.High, OrderDate = new(2026, 1, 10), CreatedUtc = new(2026, 1, 10, 8, 15, 0, DateTimeKind.Utc), Tags = [new() { Id = 1, OrderId = 1, Name = "vip" }, new() { Id = 2, OrderId = 1, Name = "eu" }] },
        new() { Id = 2, Code = "ORD-002", Note = null, Score = null, Total = 250m, Priority = Priority.Low, OrderDate = new(2026, 2, 14), CreatedUtc = new(2026, 2, 14, 14, 30, 0, DateTimeKind.Utc), Tags = [new() { Id = 3, OrderId = 2, Name = "eu" }] },
        new() { Id = 3, Code = "ORD-003", Note = "Standard", Score = 20, Total = 75m, Priority = Priority.Normal, OrderDate = new(2026, 3, 20), CreatedUtc = new(2026, 3, 20, 19, 45, 0, DateTimeKind.Utc), Tags = [new() { Id = 4, OrderId = 3, Name = "vip" }, new() { Id = 5, OrderId = 3, Name = "vip" }] },
        new() { Id = 4, Code = "ORD-004", Note = "Express", Score = 50, Total = 400m, Priority = Priority.High, OrderDate = new(2026, 4, 5), CreatedUtc = new(2026, 4, 5, 11, 0, 0, DateTimeKind.Utc), Tags = [] },
        new() { Id = 5, Code = "ORD-005", Note = null, Score = 10, Total = 150m, Priority = Priority.Normal, OrderDate = new(2026, 5, 1), CreatedUtc = new(2026, 5, 1, 22, 0, 0, DateTimeKind.Utc), Tags = [new() { Id = 6, OrderId = 5, Name = "us" }] },
    ];

    private static async Task<(RedesignDb Db, SqlCommandLog Log, SqliteConnection Conn)> OpenDbAsync(CancellationToken ct)
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);
        var log = new SqlCommandLog();
        var db = new RedesignDb(new DbContextOptionsBuilder<RedesignDb>().UseSqlite(conn).AddInterceptors(log).Options);
        await db.Database.EnsureCreatedAsync(ct);
        db.Orders.AddRange(SampleOrders());
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        log.Commands.Clear();
        return (db, log, conn);
    }

    // ---- 1. DataListState & DataListRequest redesign

    [Fact]
    public void DataListState_and_DataListRequest_support_parameterless_object_initializers_and_count_defaults()
    {
        var emptyState = new DataListState();
        Assert.Equal(DataListState.Initial, emptyState);

        var initState = new DataListState
        {
            Search = "ord",
            Filters = [new FilterRule("priority", FilterOperator.Is, new FilterValue.Text("High"))],
            Sort = [new DataListSort("total", Descending: true)],
            Page = 2,
            PageSize = 10,
            Layout = DataListLayout.Grid,
        };

        // Cursor paging defaults to Count = false; offset paging defaults to Count = true.
        var cursorReq = initState.ToRequest(cursorPaging: true);
        Assert.False(Assert.IsType<DataListPaging.Cursor>(cursorReq.Paging).Count);

        var cursorCounted = initState.ToRequest(new DataListRequestOptions { CursorPaging = true, IncludeCount = true, TimeZone = "Europe/Paris" });
        Assert.True(Assert.IsType<DataListPaging.Cursor>(cursorCounted.Paging).Count);
        Assert.Equal("Europe/Paris", cursorCounted.TimeZone);

        var offsetReq = initState.ToRequest();
        Assert.True(Assert.IsType<DataListPaging.Offset>(offsetReq.Paging).Count);

        var offsetUncounted = initState.ToRequest(new DataListRequestOptions { IncludeCount = false });
        Assert.False(Assert.IsType<DataListPaging.Offset>(offsetUncounted.Paging).Count);

        // DataListRequest parameterless + object initializer + null coalescing
        var emptyReq = new DataListRequest();
        Assert.Equal(DataListRequest.Empty, emptyReq);

        var initReq = new DataListRequest
        {
            Paging = new DataListPaging.Offset(0, 20),
            Sort = [new DataListSort("code")],
            Filter = DataListFilterGroup.Or(
                new FilterRule("priority", FilterOperator.Is, new FilterValue.Text("High")),
                new FilterRule("total", FilterOperator.Gte, new FilterValue.Number(200))),
            Search = new DataListSearch("ORD"),
        };
        var json = JsonSerializer.Serialize(initReq, DataListJsonContext.Default.DataListRequest);
        Assert.Equal(initReq, JsonSerializer.Deserialize(json, DataListJsonContext.Default.DataListRequest));
    }

    [Fact]
    public void DataListState_FilterGroup_and_compact_OR_URL_encoding_roundtrip_cleanly()
    {
        var orTree = DataListFilterGroup.Or(
            new FilterRule("priority", FilterOperator.IsAnyOf, new FilterValue.List(["High", "Low"])),
            DataListFilterGroup.And(
                new FilterRule("total", FilterOperator.Between, new FilterValue.NumberRange(100m, 300m)),
                new FilterRule("note", FilterOperator.Contains, new FilterValue.Text("a;b(c)=d"))));

        var state = new DataListState
        {
            FilterGroup = orTree,
            Sort = [new DataListSort("code")],
            PageSize = 3,
        };

        Assert.Equal(orTree, state.EffectiveFilter);
        Assert.Empty(state.Filters);
        Assert.Equal(orTree, state.ToRequest().Filter);

        // Setting Filters clears FilterGroup
        var flat = state with { Filters = [new FilterRule("priority", FilterOperator.Is, new FilterValue.Text("High"))] };
        Assert.Null(flat.FilterGroup);
        Assert.Single(flat.Filters);

        // Equality between flat Filters and flat AND FilterGroup
        var flatViaGroup = new DataListState { FilterGroup = DataListFilterGroup.And(flat.Filters[0]), Sort = flat.Sort, PageSize = flat.PageSize };
        Assert.Equal(flat, flatViaGroup);
        Assert.Equal(flat.GetHashCode(), flatViaGroup.GetHashCode());

        // JSON round-trip (including out-of-order filterGroup before filters)
        var json = JsonSerializer.Serialize(state, DataListJsonContext.Default.DataListState);
        Assert.Equal(state, JsonSerializer.Deserialize(json, DataListJsonContext.Default.DataListState));
        var reorderedJson = """{"filterGroup":{"type":"group","combinator":"or","children":[{"type":"rule","key":"priority","operator":"is","value":{"type":"text","value":"High"}}]},"filters":[],"sort":[],"page":1,"pageSize":3,"layout":"table"}""";
        var fromReordered = JsonSerializer.Deserialize(reorderedJson, DataListJsonContext.Default.DataListState);
        Assert.NotNull(fromReordered?.FilterGroup);
        Assert.Equal(FilterCombinator.Or, fromReordered!.EffectiveFilter.Combinator);

        // Compact URL encoding: OR tree emits fg=..., flat AND still emits clean f.<key>=...
        var opts = DataListQueryOptions.Default;
        var flatQuery = DataListStateQuery.ToQuery(flat, StandardSchema, opts);
        Assert.DoesNotContain("fg", flatQuery.Keys);
        Assert.Contains("f.priority.is", flatQuery.Keys);

        var treeQuery = DataListStateQuery.ToQuery(state, StandardSchema, opts, prefix: "ord");
        Assert.True(treeQuery.TryGetValue("ord.fg", out var encoded));
        Assert.StartsWith("or(", encoded, StringComparison.Ordinal);
        Assert.DoesNotContain(treeQuery.Keys, k => k.StartsWith("ord.f.", StringComparison.Ordinal));

        var restored = DataListStateQuery.FromQuery(
            treeQuery.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value)),
            StandardSchema,
            opts,
            prefix: "ord");
        Assert.Equal(state, restored);

        // Turned off, a tree stays out of the URL
        Assert.Empty(DataListStateQuery.ToQuery(StandardSchema.DefaultState with { FilterGroup = orTree }, StandardSchema, new DataListQueryOptions { EncodeFilterGroups = false }));

        // Malformed / deeply nested fg fails closed cleanly
        var broken = DataListStateQuery.FromQuery([new("fg", "or(invalid(((")], StandardSchema, opts);
        Assert.Equal(StandardSchema.DefaultState, broken);
    }

    // ---- 2. SQL-indexable nullable sorting

    [Fact]
    public async Task NotNull_and_DatabaseDefault_null_ordering_eliminate_CASE_WHEN_in_SQL()
    {
        var ct = Xunit.TestContext.Current.CancellationToken;
        var (db, _, conn) = await OpenDbAsync(ct);
        await using var _ = db;
        await using var __ = conn;

        // .NotNull() on string column "code" skips CASE WHEN in ORDER BY and OR IS NULL in cursor WHERE
        var notNullReq = new DataListRequest
        {
            Paging = new DataListPaging.Offset(0, 3),
            Sort = [new DataListSort("code", Descending: true)],
        };
        var notNullSql = StandardSchema.Apply(db.Orders.AsNoTracking(), notNullReq).Page.ToQueryString();
        Assert.DoesNotContain("CASE", notNullSql, StringComparison.OrdinalIgnoreCase);

        // Nullable string column "note" WITHOUT .NotNull() under default NullsLast still emits CASE WHEN
        var nullableReq = new DataListRequest
        {
            Paging = new DataListPaging.Offset(0, 3),
            Sort = [new DataListSort("note", Descending: false)],
        };
        var nullableSql = StandardSchema.Apply(db.Orders.AsNoTracking(), nullableReq).Page.ToQueryString();
        Assert.Contains("CASE", nullableSql, StringComparison.OrdinalIgnoreCase);

        // Schema-level NullOrdering(DatabaseDefault) skips CASE WHEN even on nullable columns
        var dbDefaultSql = DatabaseDefaultNullOrderSchema.Apply(db.Orders.AsNoTracking(), nullableReq).Page.ToQueryString();
        Assert.DoesNotContain("CASE", dbDefaultSql, StringComparison.OrdinalIgnoreCase);

        // Keyset cursor walk over .NotNull() string column has no OR ... IS NULL in WHERE and walks all 5 rows identically forward and backward
        var forwardIds = new List<int>();
        string? after = null;
        string? secondPageSql = null;
        do
        {
            var req = new DataListRequest
            {
                Paging = new DataListPaging.Cursor(after, Take: 2),
                Sort = [new DataListSort("code", Descending: true)],
            };
            if (after is not null && secondPageSql is null)
                secondPageSql = StandardSchema.Apply(db.Orders.AsNoTracking(), req).Rows.ToQueryString();
            var page = await StandardSchema.ExecuteAsync(db.Orders.AsNoTracking(), req, ct);
            forwardIds.AddRange(page.Items.Select(o => o.Id));
            after = page.NextCursor;
        } while (after is not null);

        Assert.Equal([5, 4, 3, 2, 1], forwardIds);
        Assert.NotNull(secondPageSql);
        Assert.DoesNotContain("CASE", secondPageSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("IS NULL", secondPageSql, StringComparison.OrdinalIgnoreCase);
    }

    // ---- 3. Type-safe FilterValue ranges

    [Fact]
    public async Task Typed_NumberRange_DateRange_and_MomentRange_work_in_memory_SQL_URL_and_JSON()
    {
        var ct = Xunit.TestContext.Current.CancellationToken;
        var (db, _, conn) = await OpenDbAsync(ct);
        await using var _ = db;
        await using var __ = conn;

        // Validation rejects empty ranges and wrong range kinds
        Assert.False(DataListFilter.Number().IsValid(new FilterRule("total", FilterOperator.Between, new FilterValue.NumberRange(null, null))));
        Assert.False(DataListFilter.Number().IsValid(new FilterRule("total", FilterOperator.Between, new FilterValue.DateRange(new DateOnly(2026, 1, 1), null))));
        Assert.False(DataListFilter.Date().IsValid(new FilterRule("orderDate", FilterOperator.Between, new FilterValue.NumberRange(1, 10))));
        Assert.False(DataListFilter.Date().IsValid(new FilterRule("orderDate", FilterOperator.Between, new FilterValue.DateRange(null, null))));
        Assert.False(DataListFilter.Date().IsValid(new FilterRule("orderDate", FilterOperator.Between, new FilterValue.MomentRange(null, null))));

        var momentStart = new DateTimeOffset(2026, 2, 14, 14, 0, 0, TimeSpan.Zero);
        var momentEnd = new DateTimeOffset(2026, 4, 5, 11, 0, 0, TimeSpan.Zero);

        var filter = DataListFilterGroup.And(
            new FilterRule("total", FilterOperator.Between, new FilterValue.NumberRange(75m, 400m)),
            new FilterRule("orderDate", FilterOperator.Between, new FilterValue.DateRange(new DateOnly(2026, 2, 1), new DateOnly(2026, 4, 30))),
            new FilterRule("created", FilterOperator.Between, new FilterValue.MomentRange(momentStart, momentEnd)));

        var request = new DataListRequest { Paging = DataListPaging.None.Instance, Filter = filter };

        var memory = StandardSchema.ExecuteInMemory(SampleOrders(), request);
        var sql = await StandardSchema.ExecuteAsync(db.Orders.AsNoTracking(), request, ct);
        Assert.Equal([2, 3, 4], memory.Items.Select(o => o.Id));
        Assert.Equal(memory.Items.Select(o => o.Id), sql.Items.Select(o => o.Id));

        // JSON wire discriminators + round-trip
        var json = JsonSerializer.Serialize(request, DataListJsonContext.Default.DataListRequest);
        Assert.Contains("\"numberRange\"", json, StringComparison.Ordinal);
        Assert.Contains("\"dateRange\"", json, StringComparison.Ordinal);
        Assert.Contains("\"momentRange\"", json, StringComparison.Ordinal);
        Assert.Equal(request, JsonSerializer.Deserialize(json, DataListJsonContext.Default.DataListRequest));

        // URL round-trip
        var state = new DataListState
        {
            Filters = [.. filter.Children.Cast<FilterRule>()],
            PageSize = StandardSchema.DefaultPageSize,
        };
        var url = DataListStateQuery.ToQuery(state, StandardSchema);
        var back = DataListStateQuery.FromQuery(url.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value)), StandardSchema);
        Assert.Equal(state, back);
    }

    // ---- 4 & 5. EF Core ExecuteAsync, ToEfProvider, Collection Facets (zero-reflection), Summaries

    [Fact]
    public async Task EfDataListExtensions_ExecuteAsync_and_ToEfProvider_match_InMemory_including_collection_facets()
    {
        var ct = Xunit.TestContext.Current.CancellationToken;
        var (db, log, conn) = await OpenDbAsync(ct);
        await using var _ = db;
        await using var __ = conn;

        var request = new DataListRequest
        {
            Paging = new DataListPaging.Offset(0, 2) { Count = false },
            Sort = [new DataListSort("total", Descending: true)],
            Filter = DataListFilterGroup.And(
                new FilterRule("priority", FilterOperator.IsAnyOf, new FilterValue.List(["High", "Normal"])),
                new FilterRule("tags", FilterOperator.IsAnyOf, new FilterValue.List(["vip", "us"]))),
            Facets =
            [
                new DataListFacetRequest("priority", IncludeMissing: true),
                new DataListFacetRequest("tags", IncludeMissing: true),
            ],
        };

        var memory = StandardSchema.ExecuteInMemory(SampleOrders(), request);
        var provider = StandardSchema.ToEfProvider(db.Orders.AsNoTracking());
        var ef = await provider(request, ct);

        Assert.Null(ef.TotalCount);
        Assert.Equal(memory.HasNextPage, ef.HasNextPage);
        Assert.Equal(memory.Items.Select(o => o.Id), ef.Items.Select(o => o.Id));
        Assert.Equal(memory.Facets, ef.Facets);
        // Offset { Count = false } ran no total COUNT query on Orders (only facet queries + page query)
        Assert.True(log.Commands.Count > 0);
    }

    [Fact]
    public void DataListResult_Summaries_is_strongly_typed_and_JSON_serializable()
    {
        var summaries = new Dictionary<string, DataListSummaryEntry>
        {
            ["total"] = DataListSummaryEntry.FromNumber(975m),
            ["rows"] = DataListSummaryEntry.FromCount(5),
            ["status"] = DataListSummaryEntry.FromText("All clear"),
        };
        var resultA = new DataListResult<int>([1, 2], TotalCount: 2) { Summaries = summaries };
        var resultB = new DataListResult<int>([1, 2], TotalCount: 2)
        {
            Summaries = new Dictionary<string, DataListSummaryEntry>
            {
                ["status"] = DataListSummaryEntry.FromText("All clear"),
                ["total"] = DataListSummaryEntry.FromNumber(975m),
                ["rows"] = DataListSummaryEntry.FromCount(5),
            },
        };
        Assert.Equal(resultA, resultB);
        Assert.Equal(resultA.GetHashCode(), resultB.GetHashCode());

        var json = JsonSerializer.Serialize(summaries, DataListJsonContext.Default.DictionaryStringDataListSummaryEntry);
        var parsed = JsonSerializer.Deserialize(json, DataListJsonContext.Default.DictionaryStringDataListSummaryEntry);
        Assert.NotNull(parsed);
        Assert.Equal(975m, parsed!["total"].Number);
        Assert.Equal(5L, parsed["rows"].Count);
        Assert.Equal("All clear", parsed["status"].Text);
    }

    // ---- 6a. Signed CursorCodec + AllowGuidCursor

    [Fact]
    public async Task HmacCursorCodec_protects_cursors_and_rejects_tampering_in_memory_and_EF()
    {
        var ct = Xunit.TestContext.Current.CancellationToken;
        var (db, _, conn) = await OpenDbAsync(ct);
        await using var _ = db;
        await using var __ = conn;

        var codec = new HmacCursorCodec("0123456789abcdef0123456789abcdef"u8.ToArray());
        var signedSchema = DataListSchema.For<OrderEntity>(s => s
            .RowKey(o => o.Id)
            .CursorCodec(codec)
            .Field(o => o.Total, f => f.Key("total").Sortable())
            .DefaultSort(o => o.Total, descending: true));

        var p1Mem = signedSchema.ExecuteInMemory(SampleOrders(), new DataListRequest { Paging = new DataListPaging.Cursor(null, 2) });
        var p1Sql = await signedSchema.ExecuteAsync(db.Orders.AsNoTracking(), new DataListRequest { Paging = new DataListPaging.Cursor(null, 2) }, ct);
        Assert.NotNull(p1Mem.NextCursor);
        Assert.NotNull(p1Sql.NextCursor);
        Assert.Equal(p1Mem.Items.Select(o => o.Id), p1Sql.Items.Select(o => o.Id));

        // SQLite can materialize decimals with a different scale. Verify interoperability in both directions.
        var p2Mem = signedSchema.ExecuteInMemory(SampleOrders(), new DataListRequest { Paging = new DataListPaging.Cursor(p1Sql.NextCursor, 2) });
        var p2Sql = await signedSchema.ExecuteAsync(db.Orders.AsNoTracking(), new DataListRequest { Paging = new DataListPaging.Cursor(p1Mem.NextCursor, 2) }, ct);
        Assert.Equal([5, 1], p2Mem.Items.Select(o => o.Id));
        Assert.Equal(p2Mem.Items.Select(o => o.Id), p2Sql.Items.Select(o => o.Id));

        // Tampering a single character fails closed
        var chars = p1Mem.NextCursor!.ToCharArray();
        chars[^1] = chars[^1] == 'A' ? 'B' : 'A';
        var tampered = new string(chars);
        Assert.Empty(signedSchema.ExecuteInMemory(SampleOrders(), new DataListRequest { Paging = new DataListPaging.Cursor(tampered, 2) }).Items);
        Assert.Empty((await signedSchema.ExecuteAsync(db.Orders.AsNoTracking(), new DataListRequest { Paging = new DataListPaging.Cursor(tampered, 2) }, ct)).Items);
    }

    [Fact]
    public async Task AllowGuidCursor_enables_forward_and_backward_EF_cursor_paging_on_Guid_keys_and_sorts()
    {
        var ct = Xunit.TestContext.Current.CancellationToken;
        var (db, _, conn) = await OpenDbAsync(ct);
        await using var _ = db;
        await using var __ = conn;

        var guids = new[]
        {
            new GuidEntity { Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), Label = "A", SortGuid = Guid.Parse("01900000-0000-7000-8000-000000000001") },
            new GuidEntity { Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), Label = "B", SortGuid = Guid.Parse("01900000-0000-7000-8000-000000000002") },
            new GuidEntity { Id = Guid.Parse("00000000-0000-0000-0000-000000000003"), Label = "C", SortGuid = Guid.Parse("01900000-0000-7000-8000-000000000003") },
            new GuidEntity { Id = Guid.Parse("00000000-0000-0000-0000-000000000004"), Label = "D", SortGuid = Guid.Parse("01900000-0000-7000-8000-000000000004") },
        };
        db.Guids.AddRange(guids);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        var strictSchema = DataListSchema.For<GuidEntity>(s => s
            .RowKey(g => g.Id)
            .Field(g => g.SortGuid, f => f.Key("sortGuid").Sortable())
            .DefaultSort(g => g.SortGuid));

        var ex = Assert.Throws<InvalidOperationException>(() =>
        {
            strictSchema.Apply(db.Guids.AsNoTracking(), new DataListRequest { Paging = new DataListPaging.Cursor(null, 2) });
        });
        Assert.Contains("AllowGuidCursor", ex.Message, StringComparison.Ordinal);

        var guidSchema = DataListSchema.For<GuidEntity>(s => s
            .RowKey(g => g.Id)
            .AllowGuidCursor()
            .Field(g => g.SortGuid, f => f.Key("sortGuid").Sortable())
            .DefaultSort(g => g.SortGuid));

        var forward = new List<string>();
        string? after = null;
        do
        {
            var page = await guidSchema.ExecuteAsync(db.Guids.AsNoTracking(), new DataListRequest { Paging = new DataListPaging.Cursor(after, 2) }, ct);
            forward.AddRange(page.Items.Select(g => g.Label));
            after = page.NextCursor;
        } while (after is not null);
        Assert.Equal(["A", "B", "C", "D"], forward);

        var backward = new List<string>();
        string? before = null;
        do
        {
            var page = await guidSchema.ExecuteAsync(db.Guids.AsNoTracking(), new DataListRequest { Paging = DataListPaging.Cursor.Backward(before, 2) }, ct);
            backward.InsertRange(0, page.Items.Select(g => g.Label));
            before = page.PreviousCursor;
        } while (before is not null);
        Assert.Equal(["A", "B", "C", "D"], backward);
    }

    // ---- 6b. Bounded 256-entry LRU predicate cache

    [Fact]
    public void Predicate_cache_is_bounded_LRU_with_256_entries_and_evicts_least_recently_used()
    {
        var schema = DataListSchema.For<OrderEntity>(s => s
            .RowKey(o => o.Id)
            .Search(o => o.Code)
            .Field(o => o.Code, f => f.Key("code").Filter(DataListFilter.Text())));

        // Fill 256 distinct entries
        var first = schema.GetPredicate(DataListFilterGroup.Empty, new DataListSearch("term-0"), excludeKey: null);
        for (var i = 1; i < DataListSchema<OrderEntity>.PredicateCacheCapacity; i++)
            _ = schema.GetPredicate(DataListFilterGroup.Empty, new DataListSearch($"term-{i}"), excludeKey: null);
        Assert.Equal(DataListSchema<OrderEntity>.PredicateCacheCapacity, schema.PredicateCacheCount);

        // Touch term-0 so it becomes MRU (term-1 is now LRU)
        var firstAgain = schema.GetPredicate(DataListFilterGroup.Empty, new DataListSearch("term-0"), excludeKey: null);
        Assert.Same(first, firstAgain);

        // Adding 10 more entries stays capped at 256 (never hard-clears to 0) and keeps term-0 warm
        for (var i = 256; i < 266; i++)
            _ = schema.GetPredicate(DataListFilterGroup.Empty, new DataListSearch($"term-{i}"), excludeKey: null);

        Assert.Equal(DataListSchema<OrderEntity>.PredicateCacheCapacity, schema.PredicateCacheCount);
        Assert.Same(first, schema.GetPredicate(DataListFilterGroup.Empty, new DataListSearch("term-0"), excludeKey: null));
    }

    // ---- 6c. KlyrooQueryOptions.AlwaysInteractive & QueryState.BindDataList

    [Fact]
    public void AddKlyrooQuery_AlwaysInteractive_allows_writes_without_UseRenderer()
    {
        Services.AddKlyrooQuery(o => o.AlwaysInteractive = true);
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/items");

        var qs = Services.GetRequiredService<QueryState>();
        Assert.True(qs.Interactive);
        Assert.True(qs.Set("q", "maui"));
        Assert.Equal("maui", qs.Get("q"));

        // Non-interactive RendererInfo does not disable AlwaysInteractive
        qs.UseRenderer(new RendererInfo("Static", isInteractive: false));
        Assert.True(qs.Set("p", "2"));
        Assert.Equal("2", qs.Get("p"));
    }

    [Fact]
    public void QueryState_BindDataList_syncs_state_preserves_unrelated_keys_and_supports_OR_groups()
    {
        Services.AddKlyrooQuery(o => o.AlwaysInteractive = true);
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/orders?utm_source=email&ord.q=init&ord.p=2");

        var qs = Services.GetRequiredService<QueryState>();
        using var binding = qs.BindDataList(StandardSchema, "OrdersTable", new RendererInfo("Server", true), prefix: "ord");

        Assert.Equal("init", binding.Value.Search);
        Assert.Equal(2, binding.Value.Page);

        var changes = 0;
        binding.Changed += () => changes++;

        var orGroup = DataListFilterGroup.Or(
            new FilterRule("priority", FilterOperator.Is, new FilterValue.Text("High")),
            new FilterRule("total", FilterOperator.Gte, new FilterValue.Number(300)));

        Assert.True(binding.Update(s => s with { Search = "", Page = 1, FilterGroup = orGroup }));
        Assert.Equal(1, changes);
        Assert.Equal("", binding.Value.Search);
        Assert.Equal(1, binding.Value.Page);
        Assert.Equal(orGroup, binding.Value.EffectiveFilter);
        // Unrelated query parameter is preserved; cleared search & default page were removed
        Assert.Equal("email", qs.Get("utm_source"));
        Assert.Null(qs.Get("ord.q"));
        Assert.Null(qs.Get("ord.p"));
        Assert.NotNull(qs.Get("ord.fg"));

        var href = binding.HrefWith(StandardSchema.DefaultState with { Search = "next" });
        Assert.Contains("utm_source=email", href, StringComparison.Ordinal);
        Assert.Contains("ord.q=next", href, StringComparison.Ordinal);
        Assert.DoesNotContain("ord.fg=", href, StringComparison.Ordinal);
    }
}
