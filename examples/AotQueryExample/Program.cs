using System.Text.Json;
using Klyroo.Query;

// What a NativeAOT image has to run: fields of an enum, a DateOnly and a TimeOnly, option, text and date filters, facets, cursor paging
// both ways, offset paging without a count, a state read back from the URL, a request serialized with the source-generated JSON context
// and the JSON Schema and OpenAPI description of the schema. Exits with 1 when a result is wrong,
// so the published image checks itself.
Item[] data =
[
    new(1, "Alpha", 10, Status.Open, new DateOnly(2026, 1, 5), new TimeOnly(9, 0)),
    new(2, "Beta", 30, Status.Closed, new DateOnly(2026, 2, 10), new TimeOnly(14, 30, 15)),
    new(3, "Gamma", 20, Status.Open, new DateOnly(2026, 3, 15), new TimeOnly(14, 30, 45)),
    new(4, "Delta", 40, Status.Pending, new DateOnly(2025, 12, 31), new TimeOnly(9, 0)),
];
var schema = DataListSchema.For<Item>(s => s
    .RowKey(i => i.Id)
    .Search(i => i.Name)
    .Field(i => i.Name, f => f.Key("name").Filter(DataListFilter.Text().WithOperators(FilterOperator.Contains, FilterOperator.StartsWith, FilterOperator.EndsWith)))
    .Field(i => i.Score, f => f.Key("score").Sortable().Filter(DataListFilter.Number()))
    .Field(i => i.Status, f => f.Key("status").Sortable().Filter(DataListFilter.Option().WithFacets()))
    .Field(i => i.Due, f => f.Key("due").Sortable().Filter(DataListFilter.Date()))
    .Field(i => i.Opens, f => f.Key("opens").Sortable().Filter(DataListFilter.Option().WithFacets()))
    .DefaultSort(i => i.Id));

var failures = 0;
void Check(string what, object expected, object actual)
{
    var ok = Equals(expected, actual);
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {actual}{(ok ? "" : $" (expected {expected})")}");
}

var byScore = schema.ExecuteInMemory(data, new DataListRequest(
    new DataListPaging.Offset(0, 10), [new DataListSort("score", Descending: true)], DataListFilterGroup.Empty));
Check("top score", "Delta", byScore.Items[0].Name);

var filtered = schema.ExecuteInMemory(data, new DataListRequest(
    new DataListPaging.Offset(0, 10),
    [new DataListSort("due")],
    DataListFilterGroup.And(
        new FilterRule("status", FilterOperator.IsAnyOf, new FilterValue.List(["Open", "Pending"])),
        new FilterRule("score", FilterOperator.Between, new FilterValue.NumberRange(10, 30)),
        new FilterRule("due", FilterOperator.After, new FilterValue.Date(new DateOnly(2025, 12, 31))),
        new FilterRule("opens", FilterOperator.IsNot, new FilterValue.Text("14:30:15"))),
    facets: [new DataListFacetRequest("status"), new DataListFacetRequest("opens")]));
Check("enum, date and time filters", "Alpha,Gamma", string.Join(',', filtered.Items.Select(i => i.Name)));
Check("row accessor format", "Alpha", schema.Rows.FormatField(filtered.Items[0], "name") ?? "");
Check("enum facet", "Open=2", string.Join(',', filtered.Facets![0].Options.Select(o => $"{o.Value}={o.Count}")));
Check("time facet", "09:00=1,14:30:45=1", string.Join(',', filtered.Facets[1].Options.OrderBy(o => o.Value, StringComparer.Ordinal).Select(o => $"{o.Value}={o.Count}")));

string Affix(FilterOperator op, string value) => string.Join(',', schema.ExecuteInMemory(data, new DataListRequest(
    DataListPaging.None.Instance, [], DataListFilterGroup.And(new FilterRule("name", op, new FilterValue.Text(value))))).Items.Select(i => i.Name));
Check("text startsWith, ignoring case", "Alpha", Affix(FilterOperator.StartsWith, "al"));
Check("text endsWith, ignoring case", "Beta,Delta", Affix(FilterOperator.EndsWith, "TA"));

var walked = new List<int>();
string? cursor = null;
do
{
    var page = schema.ExecuteInMemory(data, new DataListRequest(
        new DataListPaging.Cursor(cursor, Take: 3), [new DataListSort("opens", Descending: true), new DataListSort("due")], DataListFilterGroup.Empty));
    walked.AddRange(page.Items.Select(i => i.Id));
    cursor = page.NextCursor;
} while (cursor is not null);
Check("cursor walk by time and date", "3,2,4,1", string.Join(',', walked));

var back = new List<int>();
string? before = null;
do
{
    var page = schema.ExecuteInMemory(data, new DataListRequest(
        DataListPaging.Cursor.Backward(before, take: 3), [new DataListSort("opens", Descending: true), new DataListSort("due")], DataListFilterGroup.Empty));
    back.InsertRange(0, page.Items.Select(i => i.Id));
    before = page.PreviousCursor;
} while (before is not null);
Check("backward cursor walk", "3,2,4,1", string.Join(',', back));

var uncounted = schema.ExecuteInMemory(data, new DataListRequest(
    new DataListPaging.Offset(0, 3) { Count = false }, [new DataListSort("score")], DataListFilterGroup.Empty));
Check("offset page without a count", "1,3,2 next=True total=", $"{string.Join(',', uncounted.Items.Select(i => i.Id))} next={uncounted.HasNextPage} total={uncounted.TotalCount}");

var described = schema.ToJsonSchema();
Check("JSON Schema of an enum field", "[\"Open\",\"Closed\",\"Pending\"]", described["properties"]!["status"]!["enum"]!.ToJsonString());
var parameters = schema.ToOpenApiParameters();
Check("OpenAPI parameters", true, parameters.ToJsonString().Contains("\"name\":\"f.name.startsWith\"", StringComparison.Ordinal));

var state = new DataListState("a", [new FilterRule("status", FilterOperator.IsAnyOf, new FilterValue.List(["Closed"]))], [new DataListSort("due", Descending: true)], 2, 25, DataListLayout.Grid);
var url = DataListStateQuery.ToQuery(state, schema);
var read = DataListStateQuery.FromQuery(url.Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)), schema);
Check("state through the URL", true, read == state);

var backState = state with { Before = "cursor", Page = 1 };
var backRead = DataListStateQuery.FromQuery(DataListStateQuery.ToQuery(backState, schema).Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)), schema);
Check("backward state through the URL", true, backRead == backState);
Check("backward state through JSON", true, JsonSerializer.Deserialize(JsonSerializer.Serialize(backState, DataListJsonContext.Default.DataListState), DataListJsonContext.Default.DataListState) == backState);

var request = state.ToRequest(facets: [new DataListFacetRequest("status")]);
var json = JsonSerializer.Serialize(request, DataListJsonContext.Default.DataListRequest);
Check("request through JSON", true, JsonSerializer.Deserialize(json, DataListJsonContext.Default.DataListRequest) == request);

var orState = new DataListState
{
    FilterGroup = DataListFilterGroup.Or(
        new FilterRule("status", FilterOperator.Is, new FilterValue.Text("Open")),
        new FilterRule("score", FilterOperator.Between, new FilterValue.NumberRange(30, 40))),
    PageSize = schema.DefaultPageSize,
};
var treeOpts = new DataListQueryOptions { EncodeFilterGroups = true };
var orUrl = DataListStateQuery.ToQuery(orState, schema, treeOpts);
var orRead = DataListStateQuery.FromQuery(orUrl.Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)), schema, treeOpts);
Check("OR state through compact URL", true, orRead == orState);

var summary = DataListSummaryEntry.FromNumber(100m);
Check("summary through JSON", true, JsonSerializer.Deserialize(JsonSerializer.Serialize(summary, DataListJsonContext.Default.DataListSummaryEntry), DataListJsonContext.Default.DataListSummaryEntry) == summary);

return failures == 0 ? 0 : 1;

public enum Status { Open, Closed, Pending }

public sealed record Item(int Id, string Name, int Score, Status Status, DateOnly Due, TimeOnly Opens);
