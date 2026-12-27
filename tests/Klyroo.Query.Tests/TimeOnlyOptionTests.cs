using Klyroo.Query;
using Xunit;

namespace Klyroo.Query.Tests;

public sealed class TimeOnlyOptionTests
{
    private sealed record Item(int Id, string Name, TimeOnly Opens);

    private static readonly DataListSchema<Item> Schema = DataListSchema.For<Item>(s => s
        .RowKey(x => x.Id)
        .Search(x => x.Name)
        .Field(x => x.Name, f => f.Key("name").Sortable().Filter(DataListFilter.Text()))
        .Field(x => x.Opens, f => f.Key("opens").Sortable().Filter(DataListFilter.Option().WithFacets()))
        .DefaultSort(x => x.Id));

    [Fact]
    public void A_facet_of_a_TimeOnly_field_keeps_the_seconds_and_its_options_select_their_rows()
    {
        Item[] rows = [new(1, "a", new TimeOnly(14, 30, 15)), new(2, "b", new TimeOnly(14, 30, 45)), new(3, "c", new TimeOnly(9, 0))];
        var facetRequest = new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.Empty, facets: [new DataListFacetRequest("opens")]);

        var facet = Assert.Single(Schema.ExecuteInMemory(rows, facetRequest).Facets!);

        Assert.Equal(["09:00", "14:30:15", "14:30:45"], facet.Options.Select(o => o.Value).Order(StringComparer.Ordinal));
        foreach (var option in facet.Options)
        {
            var filtered = Schema.ExecuteInMemory(rows, new DataListRequest(
                DataListPaging.None.Instance, [],
                DataListFilterGroup.And(new FilterRule("opens", FilterOperator.IsAnyOf, new FilterValue.List([option.Value])))));
            Assert.Equal(option.Count, filtered.Items.Count);
        }
    }

    [Fact]
    public void A_TimeOnly_option_value_with_a_fraction_of_a_second_round_trips()
    {
        Item[] rows = [new(1, "a", new TimeOnly(14, 30, 15, 250)), new(2, "b", new TimeOnly(14, 30, 15))];

        var facet = Assert.Single(Schema.ExecuteInMemory(rows, new DataListRequest(
            DataListPaging.None.Instance, [], DataListFilterGroup.Empty, facets: [new DataListFacetRequest("opens")])).Facets!);
        var withFraction = Assert.Single(facet.Options, o => o.Value.Contains('.'));
        var filtered = Schema.ExecuteInMemory(rows, new DataListRequest(
            DataListPaging.None.Instance, [],
            DataListFilterGroup.And(new FilterRule("opens", FilterOperator.Is, new FilterValue.Text(withFraction.Value)))));

        Assert.Equal(1, Assert.Single(filtered.Items).Id);
    }
}
