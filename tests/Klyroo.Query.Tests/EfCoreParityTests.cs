using Klyroo.Query;
using Klyroo.Query.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Klyroo.Query.Tests;

// Every operator of every filter kind, and the facets, run through Apply on EF Core with SQLite and through ExecuteInMemory over the same rows: the SQL
// translates and the two return the same rows. Texts are compared in the case they are stored in, since text case is where a database may differ.
public sealed class EfCoreParityTests
{
    public enum Level { Low, Mid, High }

    public sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? Note { get; set; }
        public string? Dept { get; set; }
        public Level Level { get; set; }
        public int? Score { get; set; }
        public double Amount { get; set; }
        public bool Active { get; set; }
        public bool? Flag { get; set; }
        public DateOnly Hired { get; set; }
        public DateTime? Seen { get; set; }
        public TimeOnly Opens { get; set; }
    }

    private sealed class ParityDb(DbContextOptions<ParityDb> options) : DbContext(options)
    {
        public DbSet<Row> Rows => Set<Row>();
    }

    private static readonly FilterOperator[] TextOperators =
        [FilterOperator.Contains, FilterOperator.Is, FilterOperator.IsNot, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty, FilterOperator.StartsWith, FilterOperator.EndsWith];
    private static readonly FilterOperator[] NumberOperators =
        [FilterOperator.Is, FilterOperator.IsNot, FilterOperator.Gt, FilterOperator.Gte, FilterOperator.Lt, FilterOperator.Lte, FilterOperator.Between, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty];
    private static readonly FilterOperator[] DateOperators =
        [FilterOperator.Is, FilterOperator.IsNot, FilterOperator.Before, FilterOperator.After, FilterOperator.Between, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty];

    private static readonly DataListSchema<Row> Schema = DataListSchema.For<Row>(s => s
        .RowKey(r => r.Id)
        .Search(r => r.Name, r => r.Note)
        .Field(r => r.Name, f => f.Key("name").Sortable().Filter(DataListFilter.Text().WithOperators(TextOperators)))
        .Field(r => r.Note, f => f.Key("note").Filter(DataListFilter.Text().WithOperators(TextOperators)))
        .Field(r => r.Dept, f => f.Key("dept").Filter(DataListFilter.Option().WithFacets()))
        .Field(r => r.Level, f => f.Key("level").Filter(DataListFilter.Option().WithFacets()))
        .Field(r => r.Score, f => f.Key("score").Sortable().Filter(DataListFilter.Number().WithOperators(NumberOperators)))
        .Field(r => r.Amount, f => f.Key("amount").Sortable().Filter(DataListFilter.Number()))
        .Field(r => r.Active, f => f.Key("active").Filter(DataListFilter.Boolean().WithFacets()))
        .Field(r => r.Flag, f => f.Key("flag").Filter(DataListFilter.Boolean().WithOperators(FilterOperator.Is, FilterOperator.IsNot, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty).WithFacets()))
        .Field(r => r.Hired, f => f.Key("hired").Sortable().Filter(DataListFilter.Date().WithOperators(DateOperators)))
        .Field(r => r.Seen, f => f.Key("seen").Filter(DataListFilter.Date().WithOperators(DateOperators)))
        .Field(r => r.Opens, f => f.Key("opens").Filter(DataListFilter.Option().WithFacets()))
        .DefaultSort(r => r.Id));

    private static Row[] Data() =>
    [
        new() { Id = 1, Name = "Alice Martin", Note = "Lead", Dept = "Engineering", Level = Level.High, Score = 90, Amount = 120.5, Active = true, Flag = true, Hired = new(2024, 3, 15), Seen = new(2026, 1, 10, 8, 30, 0), Opens = new(9, 0) },
        new() { Id = 2, Name = "Bob Chen", Note = null, Dept = "Engineering", Level = Level.Mid, Score = null, Amount = 95, Active = true, Flag = null, Hired = new(2025, 1, 10), Seen = null, Opens = new(14, 30, 15) },
        new() { Id = 3, Name = "Claire Petit", Note = "", Dept = "Product", Level = Level.Low, Score = 70, Amount = 110.25, Active = false, Flag = false, Hired = new(2023, 6, 1), Seen = new(2026, 1, 10, 23, 59, 0), Opens = new(14, 30, 45) },
        new() { Id = 4, Name = "David Kim", Note = "Remote", Dept = null, Level = Level.High, Score = 70, Amount = 88, Active = true, Flag = true, Hired = new(2025, 4, 20), Seen = new(2026, 1, 11, 0, 0, 0), Opens = new(9, 0) },
        new() { Id = 5, Name = "Elena Rossi", Note = null, Dept = "Design", Level = Level.Mid, Score = 100, Amount = 135.75, Active = true, Flag = null, Hired = new(2022, 11, 5), Seen = new(2025, 12, 31, 12, 0, 0), Opens = new(18, 0) },
        new() { Id = 6, Name = "Farid Haddad", Note = "Lead", Dept = "Product", Level = Level.Low, Score = 0, Amount = 0, Active = false, Flag = true, Hired = new(2024, 3, 15), Seen = new(2026, 2, 1, 10, 0, 0), Opens = new(14, 30, 15) },
        new() { Id = 7, Name = "Grace Ho", Note = "Remote lead", Dept = "", Level = Level.Mid, Score = 85, Amount = 95, Active = true, Flag = false, Hired = new(2025, 1, 10), Seen = new(2026, 1, 9, 23, 59, 59), Opens = new(18, 0) },
        // LIKE wildcards in the data: an unescaped '%' or '_' in a startsWith or endsWith value would match the row after them too.
        new() { Id = 8, Name = "Ivy_Lopez", Note = "100% Lead", Dept = "Design", Level = Level.Low, Score = 55, Amount = 60, Active = false, Flag = null, Hired = new(2021, 2, 2), Seen = null, Opens = new(9, 0) },
        new() { Id = 9, Name = "IvyXLopez", Note = "100X Lead_", Dept = "Design", Level = Level.Low, Score = 55, Amount = 60, Active = false, Flag = null, Hired = new(2021, 2, 2), Seen = null, Opens = new(9, 0) },
    ];

    private static FilterValue.Text Text(string value) => new(value);
    private static FilterValue.Number Number(decimal value) => new(value);
    private static FilterValue.Date Day(int year, int month, int day) => new(new DateOnly(year, month, day));
    private static FilterValue.List List(params string[] values) => new(values);
    private static FilterValue.NumberRange NumRange(decimal? from, decimal? to) => new(from, to);
    private static FilterValue.DateRange DayRange(DateOnly? from, DateOnly? to) => new(from, to);

    private static readonly Dictionary<string, DataListFilterNode> Cases = new()
    {
        ["name contains"] = new FilterRule("name", FilterOperator.Contains, Text("Chen")),
        ["name is"] = new FilterRule("name", FilterOperator.Is, Text("Bob Chen")),
        ["name isNot"] = new FilterRule("name", FilterOperator.IsNot, Text("Bob Chen")),
        ["note contains"] = new FilterRule("note", FilterOperator.Contains, Text("ea")),
        ["note contains or empty"] = new FilterRule("note", FilterOperator.Contains, Text("Re"), IncludeEmpty: true),
        ["note is"] = new FilterRule("note", FilterOperator.Is, Text("Lead")),
        ["note isNot"] = new FilterRule("note", FilterOperator.IsNot, Text("Lead")),
        ["note isNot or empty"] = new FilterRule("note", FilterOperator.IsNot, Text("Lead"), IncludeEmpty: true),
        ["name startsWith"] = new FilterRule("name", FilterOperator.StartsWith, Text("Gra")),
        ["name endsWith"] = new FilterRule("name", FilterOperator.EndsWith, Text("Chen")),
        // SQLite's LIKE ignores the case of ASCII letters, so here the database agrees with memory (contains, an instr(), does not)
        ["name startsWith, other case"] = new FilterRule("name", FilterOperator.StartsWith, Text("gRA")),
        ["name startsWith, whole value"] = new FilterRule("name", FilterOperator.StartsWith, Text("Bob Chen")),
        ["name startsWith an underscore"] = new FilterRule("name", FilterOperator.StartsWith, Text("Ivy_")),
        ["name endsWith an underscore"] = new FilterRule("name", FilterOperator.EndsWith, Text("_Lopez")),
        ["note startsWith a percent sign"] = new FilterRule("note", FilterOperator.StartsWith, Text("100%")),
        ["note endsWith a percent sign"] = new FilterRule("note", FilterOperator.EndsWith, Text("% Lead")),
        ["note endsWith an underscore"] = new FilterRule("note", FilterOperator.EndsWith, Text("Lead_")),
        ["note startsWith a backslash"] = new FilterRule("note", FilterOperator.StartsWith, Text("\\")),
        ["note startsWith or empty"] = new FilterRule("note", FilterOperator.StartsWith, Text("Re"), IncludeEmpty: true),
        ["note endsWith or empty"] = new FilterRule("note", FilterOperator.EndsWith, Text("ead"), IncludeEmpty: true),
        ["note isEmpty"] = new FilterRule("note", FilterOperator.IsEmpty),
        ["note isNotEmpty"] = new FilterRule("note", FilterOperator.IsNotEmpty),
        ["dept isAnyOf"] = new FilterRule("dept", FilterOperator.IsAnyOf, List("Engineering", "Design")),
        ["dept isAnyOf or empty"] = new FilterRule("dept", FilterOperator.IsAnyOf, List("Engineering"), IncludeEmpty: true),
        ["dept only empty"] = new FilterRule("dept", FilterOperator.IsAnyOf, List(), IncludeEmpty: true),
        ["dept is"] = new FilterRule("dept", FilterOperator.Is, Text("Product")),
        ["dept isNot"] = new FilterRule("dept", FilterOperator.IsNot, Text("Product")),
        ["dept isNot or empty"] = new FilterRule("dept", FilterOperator.IsNot, Text("Product"), IncludeEmpty: true),
        ["level isAnyOf"] = new FilterRule("level", FilterOperator.IsAnyOf, List("High", "Low")),
        ["level is"] = new FilterRule("level", FilterOperator.Is, Text("Mid")),
        ["level isNot"] = new FilterRule("level", FilterOperator.IsNot, Text("Mid")),
        ["opens isAnyOf"] = new FilterRule("opens", FilterOperator.IsAnyOf, List("14:30:15", "09:00")),
        ["opens is"] = new FilterRule("opens", FilterOperator.Is, Text("18:00")),
        ["score is"] = new FilterRule("score", FilterOperator.Is, Number(70)),
        ["score isNot"] = new FilterRule("score", FilterOperator.IsNot, Number(70)),
        ["score isNot or empty"] = new FilterRule("score", FilterOperator.IsNot, Number(70), IncludeEmpty: true),
        ["score gt"] = new FilterRule("score", FilterOperator.Gt, Number(70)),
        ["score gt or empty"] = new FilterRule("score", FilterOperator.Gt, Number(70), IncludeEmpty: true),
        ["score gte"] = new FilterRule("score", FilterOperator.Gte, Number(70)),
        ["score lt"] = new FilterRule("score", FilterOperator.Lt, Number(90)),
        ["score lte"] = new FilterRule("score", FilterOperator.Lte, Number(90)),
        ["score between"] = new FilterRule("score", FilterOperator.Between, NumRange(70, 90)),
        ["score between from"] = new FilterRule("score", FilterOperator.Between, NumRange(90, null)),
        ["score between to"] = new FilterRule("score", FilterOperator.Between, NumRange(null, 70)),
        ["score isEmpty"] = new FilterRule("score", FilterOperator.IsEmpty),
        ["score isNotEmpty"] = new FilterRule("score", FilterOperator.IsNotEmpty),
        ["amount is"] = new FilterRule("amount", FilterOperator.Is, Number(110.25m)),
        ["amount gt"] = new FilterRule("amount", FilterOperator.Gt, Number(95)),
        ["amount between"] = new FilterRule("amount", FilterOperator.Between, NumRange(95, 120.5m)),
        ["active is"] = new FilterRule("active", FilterOperator.Is, new FilterValue.Boolean(true)),
        ["active isNot"] = new FilterRule("active", FilterOperator.IsNot, new FilterValue.Boolean(true)),
        ["flag is"] = new FilterRule("flag", FilterOperator.Is, new FilterValue.Boolean(true)),
        ["flag isNot"] = new FilterRule("flag", FilterOperator.IsNot, new FilterValue.Boolean(true)),
        ["flag isNot or empty"] = new FilterRule("flag", FilterOperator.IsNot, new FilterValue.Boolean(true), IncludeEmpty: true),
        ["flag isEmpty"] = new FilterRule("flag", FilterOperator.IsEmpty),
        ["flag isNotEmpty"] = new FilterRule("flag", FilterOperator.IsNotEmpty),
        ["hired is"] = new FilterRule("hired", FilterOperator.Is, Day(2024, 3, 15)),
        ["hired isNot"] = new FilterRule("hired", FilterOperator.IsNot, Day(2024, 3, 15)),
        ["hired before"] = new FilterRule("hired", FilterOperator.Before, Day(2024, 3, 15)),
        ["hired after"] = new FilterRule("hired", FilterOperator.After, Day(2024, 3, 15)),
        ["hired between"] = new FilterRule("hired", FilterOperator.Between, DayRange(new DateOnly(2024, 1, 1), new DateOnly(2025, 1, 10))),
        ["seen is"] = new FilterRule("seen", FilterOperator.Is, Day(2026, 1, 10)),
        ["seen isNot"] = new FilterRule("seen", FilterOperator.IsNot, Day(2026, 1, 10)),
        ["seen before"] = new FilterRule("seen", FilterOperator.Before, Day(2026, 1, 10)),
        ["seen before or empty"] = new FilterRule("seen", FilterOperator.Before, Day(2026, 1, 10), IncludeEmpty: true),
        ["seen after"] = new FilterRule("seen", FilterOperator.After, Day(2026, 1, 10)),
        ["seen between"] = new FilterRule("seen", FilterOperator.Between, DayRange(new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 11))),
        ["seen after a moment"] = new FilterRule("seen", FilterOperator.After, new FilterValue.Moment(new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero))),
        ["seen isEmpty"] = new FilterRule("seen", FilterOperator.IsEmpty),
        ["seen isNotEmpty"] = new FilterRule("seen", FilterOperator.IsNotEmpty),
        ["or group"] = DataListFilterGroup.Or(
            new FilterRule("dept", FilterOperator.Is, Text("Design")),
            new FilterRule("score", FilterOperator.Lt, Number(71))),
        ["nested groups"] = DataListFilterGroup.And(
            new FilterRule("active", FilterOperator.Is, new FilterValue.Boolean(true)),
            DataListFilterGroup.Or(
                new FilterRule("level", FilterOperator.Is, Text("High")),
                DataListFilterGroup.And(new FilterRule("note", FilterOperator.IsEmpty), new FilterRule("amount", FilterOperator.Gte, Number(95))))),
    };

    public static TheoryData<string> CaseNames() => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task A_filter_returns_the_same_rows_in_SQL_and_in_memory(string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var filter = Cases[name] as DataListFilterGroup ?? DataListFilterGroup.And(Cases[name]);
        var request = new DataListRequest(DataListPaging.None.Instance, [], filter);
        Assert.Equal(filter, Schema.Sanitize(request).Filter);

        var memory = Schema.ExecuteInMemory(Data(), request).Items.Select(r => r.Id).ToList();
        await using var db = await OpenAsync(ct);
        var sql = (await EfAsyncQueryExecutor.ToListAsync(Schema.Apply(db.Rows.AsNoTracking(), request).Page, ct)).Select(r => r.Id).ToList();

        Assert.Equal(memory, sql);
    }

    // The parity above proves that both sides agree; these pin what they agree on, so a wildcard that both sides read as a wildcard cannot pass.
    [Theory]
    [InlineData("name startsWith", new[] { 7 })]
    [InlineData("name endsWith", new[] { 2 })]
    [InlineData("name startsWith, other case", new[] { 7 })]
    [InlineData("name startsWith, whole value", new[] { 2 })]
    [InlineData("name startsWith an underscore", new[] { 8 })]
    [InlineData("name endsWith an underscore", new[] { 8 })]
    [InlineData("note startsWith a percent sign", new[] { 8 })]
    [InlineData("note endsWith a percent sign", new[] { 8 })]
    [InlineData("note endsWith an underscore", new[] { 9 })]
    [InlineData("note startsWith a backslash", new int[0])]
    [InlineData("note startsWith or empty", new[] { 2, 3, 4, 5, 7 })]
    [InlineData("note endsWith or empty", new[] { 1, 2, 3, 5, 6, 7, 8 })]
    public async Task StartsWith_and_endsWith_match_the_value_literally_in_SQL_and_in_memory(string name, int[] expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var request = new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.And(Cases[name]));

        var memory = Schema.ExecuteInMemory(Data(), request).Items.Select(r => r.Id).ToList();
        await using var db = await OpenAsync(ct);
        var sql = (await EfAsyncQueryExecutor.ToListAsync(Schema.Apply(db.Rows.AsNoTracking(), request).Page, ct)).Select(r => r.Id).ToList();

        Assert.Equal(expected, memory);
        Assert.Equal(expected, sql);
    }

    [Fact]
    public async Task StartsWith_is_a_LIKE_prefix_with_the_value_as_a_parameter()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenAsync(ct);
        var request = new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.And(new FilterRule("name", FilterOperator.StartsWith, Text("Gra"))));

        var sql = Schema.Apply(db.Rows.AsNoTracking(), request).Page.ToQueryString();

        // EF Core 10/11 on SQLite: WHERE "r"."Name" LIKE @p_startswith ESCAPE '\', with @p_startswith = 'Gra%' (the value escaped, then the wildcard)
        Assert.Matches(@"""Name"" LIKE @\w+ ESCAPE", sql);
        Assert.Contains("'Gra%'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_search_returns_the_same_rows_in_SQL_and_in_memory()
    {
        var ct = TestContext.Current.CancellationToken;
        var request = new DataListRequest(DataListPaging.None.Instance, [new DataListSort("score", Descending: true)], DataListFilterGroup.Empty, new DataListSearch("Remote"));

        var memory = Schema.ExecuteInMemory(Data(), request).Items.Select(r => r.Id).ToList();
        await using var db = await OpenAsync(ct);
        var sql = (await EfAsyncQueryExecutor.ToListAsync(Schema.Apply(db.Rows.AsNoTracking(), request).Page, ct)).Select(r => r.Id).ToList();

        Assert.Equal([7, 4], memory);
        Assert.Equal(memory, sql);
    }

    public static TheoryData<string> FacetCaseNames() => [.. FacetCases.Keys];

    private static readonly Dictionary<string, (DataListFilterGroup Filter, DataListFacetRequest Facet)> FacetCases = new()
    {
        ["option, exclude self, missing"] = (
            DataListFilterGroup.And(new FilterRule("dept", FilterOperator.Is, Text("Engineering")), new FilterRule("active", FilterOperator.Is, new FilterValue.Boolean(true))),
            new DataListFacetRequest("dept", FacetMode.ExcludeSelf, IncludeMissing: true)),
        ["option, include self"] = (
            DataListFilterGroup.And(new FilterRule("dept", FilterOperator.IsAnyOf, List("Engineering", "Product"))),
            new DataListFacetRequest("dept", FacetMode.IncludeSelf)),
        ["enum"] = (
            DataListFilterGroup.And(new FilterRule("level", FilterOperator.IsAnyOf, List("High", "Low"))),
            new DataListFacetRequest("level", FacetMode.ExcludeSelf)),
        ["enum, include self"] = (
            DataListFilterGroup.And(new FilterRule("level", FilterOperator.IsAnyOf, List("High", "Low"))),
            new DataListFacetRequest("level", FacetMode.IncludeSelf)),
        ["time of day"] = (DataListFilterGroup.Empty, new DataListFacetRequest("opens")),
        ["boolean"] = (DataListFilterGroup.Empty, new DataListFacetRequest("active")),
        ["nullable boolean, missing"] = (DataListFilterGroup.Empty, new DataListFacetRequest("flag", IncludeMissing: true)),
        ["search among options"] = (DataListFilterGroup.Empty, new DataListFacetRequest("dept", Search: "ng")),
        ["window"] = (DataListFilterGroup.Empty, new DataListFacetRequest("level", Limit: 1, Skip: 1)),
        ["chosen values"] = (DataListFilterGroup.Empty, new DataListFacetRequest("dept", Values: ["Product", "Nowhere"])),
    };

    [Theory]
    [MemberData(nameof(FacetCaseNames))]
    public async Task A_facet_counts_the_same_in_SQL_and_in_memory(string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var (filter, facet) = FacetCases[name];
        var request = new DataListRequest(DataListPaging.None.Instance, [], filter, facets: [facet]);

        var memory = Assert.Single(Schema.ExecuteInMemory(Data(), request).Facets!);
        await using var db = await OpenAsync(ct);
        var query = Assert.Single(Schema.FacetQueries(db.Rows.AsNoTracking(), request));
        var buckets = await EfAsyncQueryExecutor.ToListAsync(query.Buckets, ct);
        int? missing = query.Missing is null ? null : await EfAsyncQueryExecutor.CountAsync(query.Missing, ct);
        var sql = query.ToResult(buckets, missing);

        Assert.NotEmpty(memory.Options);
        Assert.Equal(memory.Options, sql.Options);
        Assert.Equal(memory.Missing, sql.Missing);
        Assert.Equal(memory.Total, sql.Total);
        Assert.Equal(memory.Truncated, sql.Truncated);
    }

    private static async Task<ParityDb> OpenAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(ct);
        var db = new ParityDb(new DbContextOptionsBuilder<ParityDb>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync(ct);
        db.Rows.AddRange(Data());
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return db;
    }
}
