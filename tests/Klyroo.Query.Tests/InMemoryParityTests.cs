using Klyroo.Query;
using Xunit;

namespace Klyroo.Query.Tests;

/// <summary>
/// The in-memory executor selects a page without sorting every row and counts facets by value. These tests compare it, over random rows with many ties, nulls and
/// duplicate texts, with the plain definition: filter, stable sort, cut.
/// </summary>
public sealed class InMemoryParityTests
{
    private enum Stage { Lead, Won, Lost }

    private sealed record Owner(string? Name, int Level);

    private sealed record Row(
        int Id, string? Name, decimal Price, double? Score, DateOnly? Due, DateTimeOffset At, bool? Active, Stage Stage, Guid Token, Owner? Owner, int[] Tags, int Position);

    private static DataListSchema<Row> Schema(bool key) => DataListSchema.For<Row>(s =>
    {
        if (key) s.RowKey(x => x.Id);
        s.Search(x => x.Name)
            .Field(x => x.Name, f => f.Key("name").Sortable().Filter(DataListFilter.Option().WithFacets()))
            .Field(x => x.Price, f => f.Key("price").Sortable().Filter(DataListFilter.Option().WithFacets()))
            .Field(x => x.Score, f => f.Key("score").Sortable().Filter(DataListFilter.Option().WithFacets()))
            .Field(x => x.Due, f => f.Key("due").Sortable().Filter(DataListFilter.Option().WithFacets()))
            .Field(x => x.At, f => f.Key("at").Sortable().Filter(DataListFilter.Option().WithFacets()))
            .Field(x => x.Active, f => f.Key("active").Sortable().Filter(DataListFilter.Boolean()))
            .Field(x => x.Stage, f => f.Key("stage").Sortable().Filter(DataListFilter.Option().WithFacets()))
            .Field(x => x.Token, f => f.Key("token").Sortable())
            .Field(x => x.Owner!.Name, f => f.Key("owner").Sortable().Filter(DataListFilter.Option().WithFacets()))
            .Field(x => x.Owner!.Level, f => f.Key("level").Sortable().Filter(DataListFilter.Option().WithFacets()))
            .Collection(x => x.Tags, t => t, f => f.Key("tags").Filter(DataListFilter.Option().WithFacets()))
            .MaxPageSize(500);
    });

    private static readonly (string Key, Func<Row, object?> Read)[] Sorts =
    [
        ("name", x => x.Name), ("price", x => x.Price), ("score", x => x.Score), ("due", x => x.Due), ("at", x => x.At), ("active", x => x.Active),
        ("stage", x => x.Stage), ("token", x => x.Token), ("owner", x => x.Owner?.Name), ("level", x => x.Owner?.Level),
    ];

    private static readonly string?[] Names =
        ["item2", "item10", "Item2", "item 02", "École", "ecole", "", null, "a-b", "ab", "a'b", "Zoé 1", "zoe 01", "INV-2026-9", "INV-2026-10", "inv-2026-9", "ß", "ss", "_x", "x"];

    private static Row[] Rows(int seed, int count)
    {
        var random = new Random(seed);
        T? Maybe<T>(T value) where T : struct => random.Next(6) == 0 ? null : value;
        return
        [
            .. Enumerable.Range(0, count).Select(i => new Row(
                // some keys repeat: the order of such rows is their position
                random.Next(count), Names[random.Next(Names.Length)], random.Next(4) switch { 0 => 1.0m, 1 => 1.00m, 2 => -3m, _ => random.Next(50) },
                Maybe(random.Next(5) switch { 0 => double.NaN, 1 => -0.0, 2 => 0.0, _ => random.Next(9) / 4.0 }),
                Maybe(new DateOnly(2026, 1, 1).AddDays(random.Next(12))),
                new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero).AddHours(random.Next(5)).ToOffset(TimeSpan.FromHours(random.Next(3))),
                Maybe(random.Next(2) == 0), (Stage)random.Next(4), new Guid(random.Next(30), 0, 0, new byte[8]),
                random.Next(5) == 0 ? null : new Owner(Names[random.Next(Names.Length)], random.Next(4)),
                [.. Enumerable.Range(0, random.Next(4)).Select(_ => random.Next(5))], i)),
        ];
    }

    private static List<Row> Expected(IEnumerable<Row> rows, IReadOnlyList<DataListSort> sort, bool key)
    {
        var ordered = rows.OrderBy(_ => 0);
        foreach (var rule in sort) ordered = ordered.ThenBy(Sorts.Single(s => s.Key == rule.Key).Read, new SortValueComparer(rule.Descending));
        if (key) ordered = ordered.ThenBy(x => x.Id);
        return [.. ordered];
    }

    private static DataListSort[] RandomSort(Random random) =>
        [.. Enumerable.Range(0, random.Next(4)).Select(_ => new DataListSort(Sorts[random.Next(Sorts.Length)].Key, random.Next(2) == 0)).DistinctBy(s => s.Key)];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(300)]
    [InlineData(1500)]
    [InlineData(5000)]
    public void An_offset_page_is_the_cut_of_a_stable_sort(int count)
    {
        for (var seed = 0; seed < 25; seed++)
        {
            var random = new Random(seed);
            var rows = Rows(seed, count);
            // rows already in the order of a sort, and in the opposite one, are the usual inputs
            if (seed % 5 == 1) rows = [.. Expected(rows, [new DataListSort("price", false)], true)];
            if (seed % 5 == 2) rows = [.. Expected(rows, [new DataListSort("price", true)], true)];
            var key = random.Next(3) != 0;
            var sort = RandomSort(random);
            var filter = random.Next(2) == 0
                ? DataListFilterGroup.Empty
                : DataListFilterGroup.And(new FilterRule("active", FilterOperator.Is, new FilterValue.Boolean(true)));
            var matching = filter.Children.Count == 0 ? rows : [.. rows.Where(r => r.Active == true)];
            var expected = Expected(matching, sort, key);
            foreach (var skip in new[] { 0, 10, count / 2, count })
            {
                var take = random.Next(1, 60);
                var result = Schema(key).ExecuteInMemory(rows, new DataListRequest(new DataListPaging.Offset(skip, take), sort, filter));
                Assert.Equal(expected.Skip(skip).Take(take).Select(r => r.Position), result.Items.Select(r => r.Position));
                Assert.Equal(matching.Length, result.TotalCount);
                Assert.Equal(skip + result.Items.Count < matching.Length, result.HasNextPage);
            }
            var all = Schema(key).ExecuteInMemory(rows, new DataListRequest(DataListPaging.None.Instance, sort, filter));
            Assert.Equal(expected.Select(r => r.Position), all.Items.Select(r => r.Position));
        }
    }

    [Theory]
    [InlineData(300)]
    [InlineData(1500)]
    public void A_walk_by_cursor_gives_the_sorted_rows_both_ways(int count)
    {
        for (var seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            // a cursor names a row by its key, so the keys are distinct here
            var rows = Rows(seed, count).Select((r, i) => r with { Id = i * 7919 % count }).ToArray();
            var sort = RandomSort(random);
            var expected = Expected(rows, sort, key: true).Select(r => r.Id).ToList();

            var forward = new List<int>();
            string? after = null;
            do
            {
                var page = Schema(true).ExecuteInMemory(rows, new DataListRequest(new DataListPaging.Cursor(after, Take: 37, Count: true), sort, DataListFilterGroup.Empty));
                Assert.Equal(count, page.TotalCount);
                Assert.Equal(after is not null, page.PreviousCursor is not null);
                forward.AddRange(page.Items.Select(r => r.Id));
                after = page.NextCursor;
            }
            while (after is not null);
            Assert.Equal(expected, forward);

            var backward = new List<int>();
            string? before = null;
            do
            {
                var page = Schema(true).ExecuteInMemory(rows, new DataListRequest(DataListPaging.Cursor.Backward(before, 41, count: false), sort, DataListFilterGroup.Empty));
                Assert.Equal(before is not null, page.NextCursor is not null);
                backward.InsertRange(0, page.Items.Select(r => r.Id));
                before = page.PreviousCursor;
            }
            while (before is not null);
            Assert.Equal(expected, backward);
        }
    }

    [Theory]
    [InlineData("name")]
    [InlineData("price")]
    [InlineData("score")]
    [InlineData("due")]
    [InlineData("at")]
    [InlineData("active")]
    [InlineData("stage")]
    [InlineData("owner")]
    [InlineData("level")]
    [InlineData("tags")]
    public void A_facet_counts_the_text_of_every_row(string key)
    {
        for (var seed = 0; seed < 8; seed++)
        {
            var rows = Rows(seed, 800);
            Func<Row, IEnumerable<object?>> read = key == "tags" ? x => x.Tags.Cast<object?>() : x => [Sorts.Single(s => s.Key == key).Read(x)];
            // the facet leaves out its own rule and keeps the others
            var filter = DataListFilterGroup.And(
                new FilterRule("stage", FilterOperator.IsAnyOf, new FilterValue.List(["Lead", "Won"])),
                new FilterRule("active", FilterOperator.Is, new FilterValue.Boolean(true)));
            foreach (var mode in new[] { FacetMode.ExcludeSelf, FacetMode.IncludeSelf })
            {
                var self = mode == FacetMode.ExcludeSelf;
                var matching = rows.Where(r => ((self && key == "stage") || r.Stage is Stage.Lead or Stage.Won) && ((self && key == "active") || r.Active == true)).ToList();
                var expected = matching.SelectMany(r => read(r).Select(TextConvert.Format).OfType<string>().Distinct())
                    .GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.Count()));
                var facet = Schema(true).ExecuteInMemory(rows, new DataListRequest(
                    new DataListPaging.Offset(0, 10), [], filter, facets: [new DataListFacetRequest(key, Mode: mode, IncludeMissing: true)])).Facets!.Single();
                Assert.Equal(expected, facet.Options.Select(o => (o.Value, o.Count)));
                Assert.Equal(matching.Count(r => !read(r).Select(TextConvert.Format).OfType<string>().Any()), facet.Missing);
            }
        }
    }

    [Fact]
    public void The_rows_can_come_from_any_collection()
    {
        var rows = Rows(3, 1500);
        var request = new DataListRequest(
            new DataListPaging.Offset(20, 30), [new DataListSort("price", Descending: true)], DataListFilterGroup.Empty, facets: [new DataListFacetRequest("stage")]);
        var expected = Schema(true).ExecuteInMemory(rows, request);
        IEnumerable<Row>[] sources =
        [
            rows.ToList(), System.Collections.Immutable.ImmutableList.Create(rows), new System.Collections.ObjectModel.ObservableCollection<Row>(rows), rows.Select(r => r),
        ];
        foreach (var source in sources)
        {
            var result = Schema(true).ExecuteInMemory(source, request);
            Assert.Equal(expected.Items, result.Items);
            Assert.Equal(expected.Facets![0].Options, result.Facets![0].Options);
        }
    }

    [Fact]
    public void Texts_with_the_same_prefix_keep_the_order_of_the_culture()
    {
        foreach (var a in Names)
        {
            foreach (var b in Names)
            {
                Assert.Equal(Math.Sign(SortValueComparer.Ascending.Compare("INV-" + a, "INV-" + b)), -Math.Sign(SortValueComparer.Ascending.Compare("INV-" + b, "INV-" + a)));
                Assert.Equal(SortValueComparer.Ascending.Compare(a, b), NaturalTextComparer.Instance.Compare(a, b));
            }
        }
    }
}
