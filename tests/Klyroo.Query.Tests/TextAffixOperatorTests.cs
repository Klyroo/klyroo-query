using System.Text.Json;
using Klyroo.Query;
using Xunit;

namespace Klyroo.Query.Tests;

// startsWith and endsWith: opt-in operators of text filters. The SQL side is in EfCoreParityTests; these cover the schema, memory, the URL and the bounds.
public sealed class TextAffixOperatorTests
{
    private sealed record Person(int Id, string? Name, IReadOnlyList<string> Tags);

    private static readonly DataListSchema<Person> Schema = DataListSchema.For<Person>(s => s
        .RowKey(p => p.Id)
        .Field(p => p.Name, f => f.Key("name").Sortable().Filter(DataListFilter.Text().WithOperators(
            FilterOperator.Contains, FilterOperator.StartsWith, FilterOperator.EndsWith, FilterOperator.Is)))
        .Collection(p => p.Tags, t => t, f => f.Key("tag").Filter(DataListFilter.Text().WithOperators(FilterOperator.StartsWith, FilterOperator.EndsWith)))
        .MaxSearchLength(4));

    private static readonly Person[] People =
    [
        new(1, "Élodie Martin", ["vip-gold"]),
        new(2, "Elodie Marteau", ["new"]),
        new(3, "Bruno Costa", ["vip-silver", "beta"]),
        new(4, null, []),
    ];

    private static int[] Run(FilterOperator op, string key, string value) =>
        [.. Schema.ExecuteInMemory(People, new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.And(new FilterRule(key, op, new FilterValue.Text(value))))).Items.Select(p => p.Id)];

    [Fact]
    public void A_text_filter_allows_them_only_when_the_schema_names_them()
    {
        Assert.DoesNotContain(FilterOperator.StartsWith, DataListFilter.Text().AllowedOperators);
        Assert.DoesNotContain(FilterOperator.EndsWith, DataListFilter.Text().AllowedOperators);
        Assert.Equal(FilterOperator.Contains, DataListFilter.Text().WithOperators(FilterOperator.Contains, FilterOperator.StartsWith).DefaultOperator);

        var plain = DataListSchema.For<Person>(s => s.RowKey(p => p.Id).Field(p => p.Name, f => f.Key("name").Filter(DataListFilter.Text())));
        var request = new DataListRequest(DataListPaging.None.Instance, [], DataListFilterGroup.And(new FilterRule("name", FilterOperator.StartsWith, new FilterValue.Text("Bru"))));
        Assert.Empty(plain.Sanitize(request).Filter.Children);

        Assert.Throws<ArgumentException>(() => DataListFilter.Number().WithOperators(FilterOperator.StartsWith));
        Assert.Throws<ArgumentException>(() => DataListFilter.Option().WithOperators(FilterOperator.EndsWith));
    }

    [Fact]
    public void In_memory_they_ignore_case_and_accents_like_contains()
    {
        Assert.Equal([1, 2], Run(FilterOperator.StartsWith, "name", "elo"));
        Assert.Equal([1], Run(FilterOperator.EndsWith, "name", "MARTIN"));
        Assert.Equal([2], Run(FilterOperator.EndsWith, "name", "teau"));
        Assert.Empty(Run(FilterOperator.StartsWith, "name", "Martin"));
        Assert.Empty(Run(FilterOperator.EndsWith, "name", "Elodie"));
    }

    [Fact]
    public void On_a_collection_field_one_element_is_enough()
    {
        Assert.Equal([1, 3], Run(FilterOperator.StartsWith, "tag", "vip-"));
        Assert.Equal([3], Run(FilterOperator.EndsWith, "tag", "silver"));
    }

    [Fact]
    public void A_null_field_never_matches_unless_the_rule_includes_empty_rows()
    {
        var withEmpty = new DataListRequest(
            DataListPaging.None.Instance, [], DataListFilterGroup.And(new FilterRule("name", FilterOperator.StartsWith, new FilterValue.Text("Bru"), IncludeEmpty: true)));

        Assert.Equal([3, 4], Schema.ExecuteInMemory(People, withEmpty).Items.Select(p => p.Id));
    }

    [Fact]
    public void The_URL_names_them_after_the_filter_key_and_reads_them_back()
    {
        var state = DataListState.Initial with
        {
            Filters = [new FilterRule("name", FilterOperator.StartsWith, new FilterValue.Text("50%,off")), new FilterRule("tag", FilterOperator.EndsWith, new FilterValue.Text("gold"))],
        };

        var query = DataListStateQuery.ToQuery(state, Schema);

        Assert.Equal("50%25%2Coff", query["f.name.startsWith"]);
        Assert.Equal("gold", query["f.tag.endsWith"]);
        var back = DataListStateQuery.FromQuery(query.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value)), Schema);
        Assert.Equal(state.Filters, back.Filters);

        var typed = DataListStateQuery.FromQuery([new("f.name.endswith", "tin")], Schema);
        Assert.Equal(new FilterRule("name", FilterOperator.EndsWith, new FilterValue.Text("tin")), Assert.Single(typed.Filters));
        Assert.Equal("f.name.startsWith", DataListStateQuery.FilterParameterName("name", FilterOperator.StartsWith));
    }

    [Fact]
    public void The_wire_names_are_camel_case()
    {
        var json = JsonSerializer.Serialize(new FilterRule("name", FilterOperator.EndsWith, new FilterValue.Text("x")), DataListJsonContext.Default.FilterRule);

        Assert.Contains("\"operator\":\"endsWith\"", json, StringComparison.Ordinal);
        Assert.Equal(FilterOperator.StartsWith, JsonSerializer.Deserialize("\"startsWith\"", DataListJsonContext.Default.FilterOperator));
    }

    [Fact]
    public void Sanitize_bounds_the_value_and_keeps_the_part_that_matches_more_rows()
    {
        FilterValue Clean(FilterOperator op, string value) =>
            Assert.IsType<FilterRule>(Assert.Single(Schema.Sanitize(new DataListRequest(
                DataListPaging.None.Instance, [], DataListFilterGroup.And(new FilterRule("name", op, new FilterValue.Text(value))))).Filter.Children)).Value!;

        // a prefix keeps its start and a suffix its end: every row the whole value matched still matches
        Assert.Equal(new FilterValue.Text("abcd"), Clean(FilterOperator.StartsWith, "abcdefgh"));
        Assert.Equal(new FilterValue.Text("efgh"), Clean(FilterOperator.EndsWith, "abcdefgh"));
        // never half of a surrogate pair
        Assert.Equal(new FilterValue.Text("xyz"), Clean(FilterOperator.EndsWith, "abc\U0001F600xyz"));
        Assert.Equal(new FilterValue.Text("\U0001F600yz"), Clean(FilterOperator.EndsWith, "abc\U0001F600yz"));
        // is stays exact: it is not cut
        Assert.Equal(new FilterValue.Text("abcdefgh"), Clean(FilterOperator.Is, "abcdefgh"));
    }
}
