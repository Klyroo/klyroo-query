# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Breaking

The last changes of the public API before it freezes at `1.0.0-rc.1`. The [migration notes](https://github.com/Klyroo/klyroo-stack/blob/main/docs/versioning.md#migrate-from-020-preview1) show each one.

- `DataListQueryOptions.EncodeFilterGroups` is `true` by default: a filter with OR or nested groups is written to the URL as `fg`, and read back from it. Before, it was left out without a word, and a reload lost it. A flat filter has the same URL as before. Set `EncodeFilterGroups = false` for the old URLs.
- `FilterValue` and `DataListPaging` are no longer `closed`: a later version can add a kind. Give a `switch` over them a `_` arm. `DataListFilterNode` stays `closed`.

## [0.2.0-preview.1]

### Breaking

- `FilterValue.Range` is replaced by `FilterValue.NumberRange`, `FilterValue.DateRange` and `FilterValue.MomentRange`, whose bounds are plain nullable values: a range of texts, or of a number and a date, no longer compiles.
- `FormatField`, `TryReadNumber`, `CompareField` and `HasStructuredValueFor` move from the schema to `schema.Rows`, a `DataListRowAccessor<T>`, and are now supported API.
- `DataListState.ToRequest` no longer asks for the total with cursor paging. Pass `includeCount: true` to get it.

### Added

- One call for a request on EF Core: `schema.ExecuteAsync(query, request)` and `schema.ToEfProvider(query)`. `IAsyncQueryExecutor` does the same for another database library.
- `NotNull()` on a field and `NullOrdering` on a schema: a sort without the `CASE WHEN x IS NULL` that kept a database from using an index.
- `CursorCodec`, to sign or encrypt cursors, and `AllowGuidCursor()`.
- `DataListState.FilterGroup` and `DataListQueryOptions.EncodeFilterGroups`: groups with OR in the URL.
- `QueryState.BindDataList`, and `KlyrooQueryOptions.AlwaysInteractive` for a host that .NET does not recognize as interactive.
- `DataListResult<T>.Summaries`: the totals of a footer in the same answer as the page.

- A versioning policy, [Versioning and migration](https://github.com/Klyroo/klyroo-stack/blob/main/docs/versioning.md): what the version number promises from `1.0.0`, how an API is removed, and what to change when you upgrade.
- Two guides, and a place in a guide for every public type.
- Packing compares the public API with the last release on NuGet and fails when a member is gone or changed.
- CI publishes `examples/AotQueryExample` with NativeAOT and runs it.
- The getting started guide points to `examples/AotQueryExample`.
- `QueryClaim.CheckAfterRender()`, to call from `OnAfterRender`: it throws when another component of the page still holds the prefix.

### Changed

- In an interactive render, `QueryState.Claim` no longer throws for a prefix that is taken: the conflict is reported once the render is over, by `CheckAfterRender` or `ThrowIfConflicted`, and by a `QueryGroup` on its next use (it raises `Changed` first, so the component renders again). A component that claims a prefix itself should call `CheckAfterRender`. A static render, prerendering included, still throws at once.

### Fixed

- A component that replaces another one with the same query keys on the same page (a new `@key`, another branch of an `@if`) no longer fails with "already claimed": Blazor creates the new component before it disposes the old one.

## [0.1.0-preview.4]

### Changed

- `ExecuteInMemory` is faster and allocates far less, with the same results. A page near the start of a sorted list and a cursor page are selected in one pass instead of sorting every row, sort and row key values are compared without boxing, facets are counted by value and formatted once per distinct value, and natural text comparison skips runs that are equal. On 100,000 rows (one machine): the second cursor page went from 51 ms and 9 MB to 6 ms and 5 KB, two facets from 51 ms and 21 MB to 13 ms and 6 KB, and the first page sorted by a number from 20 ms and 8 MB to 4 ms and 3 KB. Pages deep in the list are still sorted, and a search costs what it did. `InMemoryParityTests` compares pages, cursor walks and facets with the plain filter, stable sort and cut.
- `ExecuteInMemory` copies rows that are not an array or a `List<T>` before reading them by position, so an `ImmutableList<T>` does not walk its tree for every row.
- The getting started guide can be followed as written: its console part compiles, and its page no longer declares a `@namespace`, which left it blank.

## [0.1.0-preview.3]

### Security

- `Klyroo.Query` requires `Microsoft.AspNetCore.Components.Web` 10.0.16 or later on .NET 10 and 11.0.1 or later on .NET 11. On .NET 10 the previous package accepted 10.0.0, which can bring a version of `Microsoft.Extensions.Validation` with a high severity advisory ([GHSA-rqwp-67g9-2w53](https://github.com/advisories/GHSA-rqwp-67g9-2w53), fixed in 10.0.16) and an NU1903 warning at restore.

### Added

- `DataListSchemaExport.ToJsonSchema(schema)` and `ToOpenApiParameters(schema, prefix)`: the sortable and filterable fields with their JSON types, sortability, filter kinds and allowed operators as a JSON Schema (draft 2020-12, with `x-klyroo-*` keywords), and the URL keys `DataListStateQuery` reads (`q`, `p`, `ps`, `s`, `c`, `f.<key>`, `f.<key>.<operator>`) as OpenAPI 3 parameter objects. Both are `System.Text.Json.Nodes` trees built without reflection over the row type, trim and AOT safe, with no OpenAPI dependency; the guide shows an operation transformer for `Microsoft.AspNetCore.OpenApi`, checked against version 11.0.1. `SchemaExportTests` checks the types and that every filter parameter named is a key `FromQuery` reads back.
- Backward cursor paging, the mirror of `After`: `DataListPaging.Cursor.Before` (the rows just before a cursor), `FromEnd` (the last rows of the list when `Before` is null) and `DataListPaging.Cursor.Backward(before, take, count)`, and `DataListResult<T>.PreviousCursor`, the cursor of the first row of a page. Rows come back in the order of the sort; a forward page loaded after a cursor gets a `PreviousCursor` and a backward page loaded before one a `NextCursor`, so a pager steps both ways. `Apply` reads a backward page with the reversed `ORDER BY` and a keyset `WHERE` on the other side, and `ToResult` puts it back in order. Forward requests and their JSON are unchanged. `BackwardCursorTests` walks five sorts with ties and nulls both ways on SQLite and in memory and checks that the pages, cursors and flags are the same, and that a bad, foreign or forged cursor ends the walk or moves inside the result.
- `DataListState.Before`, backward paging in a list state: the cursor of the row a page ends before. `ToRequest(cursorPaging: true)` asks for `DataListPaging.Cursor.Backward` (with `Cursor` too, the rows between the two), `DataListStateQuery` writes and reads it under the URL key `cb`, `ToOpenApiParameters` lists `cb` next to `c`, and it takes part in the equality of the state and in its JSON (`before`, left out when null). A state without it writes the same URL, JSON and request as before. `StateBeforeTests` checks the round trips and that the request it builds pages back through the in-memory and SQLite sources alike.
- Offset paging without the count query: `new DataListPaging.Offset(skip, take) { Count = false }`. `Apply` then sets `WantsTotal` to false and reads one row more than the page, `ToResult` removes it and sets `HasNextPage`, and `ExecuteInMemory` leaves `TotalCount` out the same way. A JSON request without `count` is counted, as before. `CountFreeOffsetTests` logs the SQL that EF Core sends to SQLite and checks that no `COUNT` runs.
- `DataListResult<T>.HasNextPage` and `HasPreviousPage`, for a pager: set for offset pages (from the total, or from the extra row without a count) and cursor pages; `HasNextPage` is always true when `NextCursor` is set. They take part in the equality of the result.
- `FilterOperator.StartsWith` and `FilterOperator.EndsWith` for text filters, opt-in: `DataListFilter.Text().WithOperators(FilterOperator.StartsWith, FilterOperator.EndsWith)` allows them, and `Text()` alone still allows `contains`, `is` and `isNot`, so a list component that does not know them never offers them. In memory they ignore case and accents like `contains`; on a database they are `string.StartsWith` and `string.EndsWith` with the value as a parameter, which EF Core translates to `LIKE @p ESCAPE '\'` with `%`, `_` and `\` escaped (a prefix `LIKE` can use an index). The URL keys are `f.<key>.startsWith` and `f.<key>.endsWith`, the wire names `startsWith` and `endsWith`. `Sanitize` cuts their value to `MaxSearchLength` like a `contains` value, keeping the end of an `endsWith` value. `EfCoreParityTests` runs them on SQLite and in memory, with `%`, `_` and `\` in the values.

- A documentation site at https://klyroo.github.io/klyroo-query/, built from `README.md` and `docs/` and published by `.github/workflows/docs.yml` (the build is `docs-site/` of klyroo-stack). `docs/site.yml` sets the title, tagline, install command, NuGet packages, order of the pages and accent color; the Markdown files themselves are read as they are.
- `QueryState.Snapshot(prefix)`, `DataListSchema<T>.FieldInfos` (with the `DataListFieldInfo` class, read-only and built by the schema), `DataListSchema.DefaultFieldKey`, and `DataListStateQuery.FilterParameterName`, `OperatorName`, `EscapeValue` and `IncludeEmptyToken`: the API Klyroo.Table needs, documented, so a list component of your own can be built on the query layer. `DataListSchema<T>.FormatField`, `TryReadNumber`, `CompareField` and `LocalInstants` are public for the Klyroo packages only and hidden from IntelliSense. `FilterRuleText` stays internal.
- `DataListSchema.Sanitize(request, DataListPagingPolicy)`: with `DataListPagingPolicy.RequirePage`, a request without paging (what a client sends when its JSON leaves `paging` out) gets the first page of `DefaultPageSize` rows instead of every row. `Sanitize(request)` still keeps `DataListPaging.None`; the API endpoint guide uses the policy.
- `DataListSchemaBuilder<T>.MaxSearchLength(int)` and `DataListSchema.MaxSearchLength`: `Sanitize` cuts the search, the text of a `contains` rule and the search among the options of a facet to this length (512 characters unless set), so a client cannot send a text of megabytes that every row is then searched for.

### Changed

- Tests: `EfCoreParityTests` runs every operator of every filter kind (with and without "include empty"), nested groups, the search and ten facet requests through `Apply` and `FacetQueries` on EF Core with SQLite and through `ExecuteInMemory`, and checks that both return the same rows and counts; all match. The hostile query string test uses the real URL keys (`q`, `p`, `ps`, `s`, `f.*`, `l`, `c`) and checks each bound.
- `examples/AotQueryExample` covers an enum, a `DateOnly` and a `TimeOnly` field, option and date filters, facets, `startsWith` and `endsWith` filters, a cursor walk forward and backward, an offset page without the count, the JSON Schema and OpenAPI export, the URL state and the JSON context, and exits with 1 when a result is wrong. Published with NativeAOT for linux-x64 (.NET 11.0.1, gcc), it builds without warnings and passes. The AOT justifications in the code point to `docs/platforms.md` and no longer say that expression-based schemas cannot run under NativeAOT.
- The ecosystem table of the README describes Klyroo.Display by what it keeps (code highlighting, secret and file list components, media player controls and file preview), since its read-only display blocks are typed components of Klyroo.UI.
- `Klyroo.Query.Core` is about 1.5 KB smaller: the internal `DateUnit` is a plain struct instead of a record struct, because nothing compared, printed or deconstructed it. No public API changes.

- **Breaking:** `DataListSchema<T>.ReadField`, which returned a boxed `object?`, is replaced by `FormatField(item, key, format, provider)` (the text of a field, null-safe, collections joined by commas), `TryReadNumber(item, key, out decimal)` (a numeric field for totals and averages) and `CompareField(first, second, key)` (the sort order of two rows by a field). `DataListFieldInfo.HasStructuredValue` tells whether a field holds numbers, dates, times, GUIDs or booleans, and `HasStructuredValueFor(item, key)` answers for one row (a field declared `object` is decided by the type of its value).
- **Breaking:** `DataListRow<T>.SortValues` and `Key`, and `DataListFacetBucket.Value`, are internal: only `ToResult` reads them to build the cursor and the facet, so the boxed values no longer appear in the public API. Load the rows and buckets as before and pass them to `ToResult`.

- The packages no longer grant `InternalsVisibleTo` to Klyroo.Table, Klyroo.Table.Core or their tests: a sibling package uses only public API.

- The documentation of `DataListFilter.Persist` and `WithPersist` says what reads them: a list component such as `KlyDataList` of Klyroo.Table, which keeps the value in `localStorage` in the URL form of `DataListStateQuery`. The executors and the URL codecs still ignore the flag.

### Fixed

- The cache of request time zones keeps the zones that exist apart from the ids that do not, and clears the second when it is full. Before, 256 made-up ids filled it for good: every later id, real or not, was looked up on the system again on each request.
- Cursor paging on a sort field a cursor cannot carry throws an `InvalidOperationException` that names the key, the types a cursor holds and the ways out (offset paging, another sort field, or keeping the key out of the sorts a client may choose). The message for a `Guid` sort field on a database also suggests offset paging. `Sanitize` keeps such keys, since offset paging sorts by them; its documentation now says so.
- The option text of a `TimeOnly` field keeps its seconds (`14:30:15`, and the fraction when there is one): it used the short time format, so two times in the same minute made one option that selected neither row.
- The FAQ headings set only the identifiers in code, so a heading reads as a heading.

## [0.1.0-preview.2]

### Changed

- Dedicated 256x256 NuGet package icon (`#f43f5e` Klyroo.Query rose accent) and `.NET 10` + `.NET 11` multi-targeting (`net10.0;net11.0`).

## [0.1.0-preview.1] - 2026-11-24

### Added

- A typed `DataListSchema<T>` built from lambda expressions: sortable fields, filters of five kinds (text, option, boolean, number, date), search fields, collection fields, query-only filters, defaults and limits.
- A request model, `DataListRequest`, with a filter tree of rules and AND/OR groups over 13 operators, sorting, offset or keyset cursor paging, and facet counts, plus `DataListResult<T>` and a source-generated JSON context for the wire records.
- `ExecuteInMemory` and `InMemoryProvider` to run a request over a collection, with a stable multi-key sort, search, paging, totals and facets.
- `Apply`, `FacetQueries` and `ToResult` to turn a request into `IQueryable` operators for EF Core or another provider, and `EfAsyncQueryExecutor` in `Klyroo.Query.EntityFrameworkCore` to run them.
- `DataListSchema.Sanitize`, which drops unknown keys, disallowed operators, malformed values and oversized pages from a request before it is used.
- `DataListStateQuery` and `QueryCodecs` to write a list state as URL query keys and read it back without throwing, with codecs for numbers, dates, enums, lists and ranges.
- `QueryState`, `QueryValue<T>` and `QueryGroup<TRecord>` for Blazor, registered with `AddKlyrooQuery`: typed query keys with history control, batched writes, key ownership and links for static server rendering.
- `Klyroo.Query.Core` is marked trimmable and AOT compatible and has no UI dependency.

[Unreleased]: https://github.com/klyroo/klyroo-query/compare/v0.2.0-preview.1...HEAD
[0.2.0-preview.1]: https://github.com/klyroo/klyroo-query/compare/v0.1.0-preview.4...v0.2.0-preview.1
[0.1.0-preview.4]: https://github.com/klyroo/klyroo-query/compare/v0.1.0-preview.3...v0.1.0-preview.4
[0.1.0-preview.3]: https://github.com/klyroo/klyroo-query/compare/v0.1.0-preview.2...v0.1.0-preview.3
[0.1.0-preview.2]: https://github.com/klyroo/klyroo-query/compare/v0.1.0-preview.1...v0.1.0-preview.2
[0.1.0-preview.1]: https://github.com/klyroo/klyroo-query/releases/tag/v0.1.0-preview.1
