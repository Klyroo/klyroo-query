using Klyroo.Query;
using Xunit;

namespace Klyroo.Query.Tests;

public sealed class SearchLengthTests
{
    private sealed record Item(int Id, string Name, TimeOnly Opens);

    private static readonly DataListSchema<Item> Schema = DataListSchema.For<Item>(s => s
        .RowKey(x => x.Id)
        .Search(x => x.Name)
        .Field(x => x.Name, f => f.Key("name").Sortable().Filter(DataListFilter.Text()))
        .Field(x => x.Opens, f => f.Key("opens").Sortable().Filter(DataListFilter.Option().WithFacets()))
        .DefaultSort(x => x.Id));

    [Fact]
    public void Sanitize_cuts_a_search_longer_than_the_default_bound()
    {
        var request = new DataListRequest(DataListPaging.Offset.ForPage(1, 10), [], DataListFilterGroup.Empty, new DataListSearch(new string('x', 100_000)));

        var clean = Schema.Sanitize(request);

        Assert.NotNull(clean.Search);
        Assert.True(clean.Search!.Term.Length <= 512, $"The search kept {clean.Search.Term.Length} characters.");
    }

    [Fact]
    public void Sanitize_cuts_the_text_of_a_contains_rule_and_the_search_of_a_facet()
    {
        var request = new DataListRequest(
            DataListPaging.Offset.ForPage(1, 10),
            [],
            DataListFilterGroup.And(new FilterRule("name", FilterOperator.Contains, new FilterValue.Text(new string('y', 100_000)))),
            facets: [new DataListFacetRequest("opens", Search: new string('z', 100_000))]);

        var clean = Schema.Sanitize(request);

        var rule = Assert.IsType<FilterRule>(Assert.Single(clean.Filter.Children));
        Assert.True(Assert.IsType<FilterValue.Text>(rule.Value).Value.Length <= 512);
        Assert.True(Assert.Single(clean.Facets).Search!.Length <= 512);
    }

    [Fact]
    public void MaxSearchLength_sets_the_bound_and_never_splits_a_surrogate_pair()
    {
        var schema = DataListSchema.For<Item>(s => s.RowKey(x => x.Id).Search(x => x.Name).MaxSearchLength(5));
        Assert.Equal(5, schema.MaxSearchLength);

        var cut = schema.Sanitize(new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.Empty, new DataListSearch("  abcdefgh  ")));
        Assert.Equal("abcde", cut.Search!.Term);

        var emoji = schema.Sanitize(new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.Empty, new DataListSearch("abcd\U0001F600xyz")));
        Assert.Equal("abcd", emoji.Search!.Term);

        var shortTerm = new DataListSearch("abc");
        Assert.Same(shortTerm, schema.Sanitize(new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.Empty, shortTerm)).Search);
        Assert.Throws<ArgumentOutOfRangeException>(() => DataListSchema.For<Item>(s => s.MaxSearchLength(0)));
    }
}
