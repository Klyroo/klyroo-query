using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Klyroo.Query;
using Xunit;

namespace Klyroo.Query.Tests;

// The JSON Schema of the fields and the OpenAPI parameters of the URL keys: they describe what the schema accepts, and every filter parameter they name
// is one DataListStateQuery reads back.
public sealed class SchemaExportTests
{
    public enum Status { Active, Suspended, Closed }

    public sealed record Country(string Name);

    public sealed record Customer(
        int Id, string Name, string? Email, Status Status, int? Age, decimal Balance, DateOnly Joined, DateTimeOffset Seen, bool Vip, Country? Country, IReadOnlyList<string> Tags, Guid Token);

    private static readonly DataListSchema<Customer> Schema = DataListSchema.For<Customer>(s => s
        .RowKey(c => c.Id)
        .Search(c => c.Name, c => c.Email)
        .Field(c => c.Name, f => f.Sortable().Filter(DataListFilter.Text().WithOperators(FilterOperator.Contains, FilterOperator.StartsWith, FilterOperator.Is)))
        .Field(c => c.Email, f => f.Filter(DataListFilter.Text().WithOperators(FilterOperator.Contains, FilterOperator.IsEmpty)))
        .Field(c => c.Status, f => f.Sortable().Filter(DataListFilter.Option().WithFacets()))
        .Field(c => c.Age, f => f.Sortable().Filter(DataListFilter.Number(min: 0)))
        .Field(c => c.Balance, f => f.Filter(DataListFilter.Number()))
        .Field(c => c.Joined, f => f.Sortable().Filter(DataListFilter.Date()))
        .Field(c => c.Seen, f => f.Filter(DataListFilter.Date(DateGranularity.Minute)))
        .Field(c => c.Vip, f => f.Filter(DataListFilter.Boolean()))
        .Field(c => c.Country!.Name, f => f.Key("country.name").Sortable().Filter(DataListFilter.Option("France", "Japan")))
        .Collection(c => c.Tags, t => t, f => f.Key("tag").Filter(DataListFilter.Option()))
        .Field(c => c.Token, f => f.Key("token"))
        .QueryFilter("archived", DataListFilter.Boolean(false))
        .DefaultSort(c => c.Name)
        .MaxPageSize(200));

    [Fact]
    public void The_JSON_Schema_gives_the_type_sort_and_filter_of_every_queryable_field()
    {
        var json = Schema.ToJsonSchema();
        var properties = json["properties"]!.AsObject();

        Assert.Equal(DataListSchemaExport.JsonSchemaDialect, (string?)json["$schema"]);
        Assert.Equal("Customer", (string?)json["title"]);
        Assert.Equal(["name", "email", "status", "age", "balance", "joined", "seen", "vip", "country.name", "tag"], properties.Select(p => p.Key));
        Assert.Null(properties["token"]);

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            { "type": "string", "x-klyroo-sortable": true,
              "x-klyroo-filter": { "kind": "text", "operators": ["contains", "startsWith", "is"], "defaultOperator": "contains" } }
            """), properties["name"]), properties["name"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            { "type": "string", "enum": ["Active", "Suspended", "Closed"], "x-klyroo-sortable": true,
              "x-klyroo-filter": { "kind": "option", "operators": ["isAnyOf", "is", "isNot"], "defaultOperator": "isAnyOf" } }
            """), properties["status"]), properties["status"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""["integer", "null"]"""), properties["age"]!["type"]));
        Assert.Equal("int32", (string?)properties["age"]!["format"]);
        Assert.Equal("decimal", (string?)properties["balance"]!["format"]);
        Assert.Equal("date", (string?)properties["joined"]!["format"]);
        Assert.Equal("day", (string?)properties["joined"]!["x-klyroo-filter"]!["granularity"]);
        Assert.Equal("date-time", (string?)properties["seen"]!["format"]);
        Assert.Equal("minute", (string?)properties["seen"]!["x-klyroo-filter"]!["granularity"]);
        Assert.Equal("boolean", (string?)properties["vip"]!["type"]);
        Assert.False((bool)properties["vip"]!["x-klyroo-sortable"]!);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""["France", "Japan"]"""), properties["country.name"]!["x-klyroo-filter"]!["options"]));
        Assert.Equal("array", (string?)properties["tag"]!["type"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{ "type": "string" }"""), properties["tag"]!["items"]));

        Assert.Equal(512, (int)json["x-klyroo-search"]!["maxLength"]!);
        Assert.Equal("name", (string?)json["x-klyroo-defaultSort"]);
        Assert.Equal("boolean", (string?)json["x-klyroo-queryFilters"]!["archived"]!["kind"]);
    }

    [Fact]
    public void A_schema_without_search_sort_or_query_filters_leaves_their_keywords_out()
    {
        var schema = DataListSchema.For<Customer>(s => s.Field(c => c.Vip, f => f.Filter(DataListFilter.Boolean())));

        var json = schema.ToJsonSchema().ToJsonString();

        Assert.Equal(
            """{"$schema":"https://json-schema.org/draft/2020-12/schema","title":"Customer","type":"object","properties":{"vip":{"type":"boolean","x-klyroo-sortable":false,"x-klyroo-filter":{"kind":"boolean","operators":["is","isNot"],"defaultOperator":"is"}}}}""",
            json);
    }

    [Fact]
    public void The_OpenAPI_parameters_name_the_URL_keys_in_query_and_none_is_required()
    {
        var parameters = Schema.ToOpenApiParameters().Select(p => p!.AsObject()).ToList();
        var names = parameters.Select(p => (string)p["name"]!).ToList();

        Assert.Equal(["q", "p", "ps", "s", "c"], names.Take(5));
        Assert.Contains("f.name", names);
        Assert.Contains("f.name.startsWith", names);
        Assert.Contains("f.email.isEmpty", names);
        Assert.Contains("f.status", names);
        Assert.Contains("f.status.isNot", names);
        Assert.Contains("f.age.between", names);
        Assert.Contains("f.archived", names);
        Assert.DoesNotContain("f.token", names);
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(parameters, p =>
        {
            Assert.Equal("query", (string?)p["in"]);
            Assert.False((bool)p["required"]!);
            Assert.False(string.IsNullOrWhiteSpace((string?)p["description"]));
            Assert.NotNull(p["schema"]!["type"]);
        });

        var ps = parameters[2]["schema"]!;
        Assert.Equal(200, (int)ps["maximum"]!);
        Assert.Equal(50, (int)ps["default"]!);
        Assert.Equal(512, (int)parameters[0]["schema"]!["maxLength"]!);

        var status = parameters.Single(p => (string?)p["name"] == "f.status.isNot");
        Assert.Contains("Active, Suspended, Closed", (string?)status["description"], StringComparison.Ordinal);
        Assert.Equal("isNot", (string?)status["x-klyroo-filter"]!["operator"]);
        Assert.Equal("option", (string?)status["x-klyroo-filter"]!["kind"]);
        Assert.Equal("string", (string?)status["x-klyroo-valueSchema"]!["type"]);
        var archived = parameters.Single(p => (string?)p["name"] == "f.archived");
        Assert.Null(archived["x-klyroo-valueSchema"]);
        Assert.Contains("Query-only", (string?)archived["description"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("name", true)]
    [InlineData("-age|name", true)]
    [InlineData("country.name|-joined", true)]
    [InlineData("", true)]
    [InlineData("countryXname", false)]
    [InlineData("email", false)]
    [InlineData("name|", false)]
    [InlineData("--age", false)]
    public void The_sort_pattern_accepts_the_sortable_keys_only(string sort, bool valid)
    {
        var pattern = (string)Schema.ToOpenApiParameters().Single(p => (string?)p!["name"] == "s")!["schema"]!["pattern"]!;

        Assert.Equal(valid, Regex.IsMatch(sort, pattern, RegexOptions.ECMAScript));
    }

    [Fact]
    public void Every_filter_parameter_is_a_key_the_URL_reader_takes_back()
    {
        foreach (var parameter in Schema.ToOpenApiParameters(prefix: "customers").Select(p => p!.AsObject()))
        {
            var name = (string)parameter["name"]!;
            Assert.StartsWith("customers.", name, StringComparison.Ordinal);
            if (parameter["x-klyroo-filter"] is not { } filter) continue;
            var key = (string)filter["key"]!;
            var op = (string)filter["operator"]!;
            var value = Sample((string)filter["kind"]!, op, key);

            var state = DataListStateQuery.FromQuery([new(name, value)], Schema, "customers");

            var rule = Assert.Single(state.Filters, r => r.Key == key && DataListStateQuery.OperatorName(r.Operator) == op);
            Assert.NotNull(rule);
        }
    }

    private static string Sample(string kind, string op, string key) => (kind, op) switch
    {
        (_, "isEmpty" or "isNotEmpty") => "~",
        ("text", _) => "abc",
        ("option", _) when key == "status" => "Active",
        ("option", _) => "France",
        ("boolean", _) => "true",
        ("number", "between") => "1..5",
        ("number", _) => "5",
        ("date", "between") => "2026-01-01..2026-02-01",
        ("date", _) => "2026-01-01",
        _ => throw new InvalidOperationException(kind),
    };

    [Fact]
    public void The_trees_are_plain_JSON_that_reads_back()
    {
        var text = Schema.ToOpenApiParameters().ToJsonString();

        Assert.True(JsonNode.DeepEquals(Schema.ToOpenApiParameters(), JsonNode.Parse(text)));
        Assert.True(JsonNode.DeepEquals(Schema.ToJsonSchema(), JsonNode.Parse(Schema.ToJsonSchema().ToJsonString())));
    }
}
