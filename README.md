# Klyroo.Query

A typed query model for data lists in .NET. It describes search, filter, sort, paging and facet requests, gives them a URL form, and runs them over in-memory collections or Entity Framework Core, in Blazor, .NET MAUI Blazor Hybrid or an API.

[![CI](https://github.com/klyroo/klyroo-query/actions/workflows/ci.yml/badge.svg)](https://github.com/klyroo/klyroo-query/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/vpre/Klyroo.Query.svg)](https://www.nuget.org/packages/Klyroo.Query)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/klyroo/klyroo-query/blob/main/LICENSE) [![Docs](https://img.shields.io/badge/docs-query.klyroo.xyz-ff4154)](https://query.klyroo.xyz/) [![Discord](https://img.shields.io/badge/discord-join%20the%20community-5865F2?logo=discord&logoColor=white)](https://klyroo.xyz/discord/) [![Good first issues](https://img.shields.io/github/issues/Klyroo/klyroo-query/good%20first%20issue?label=good%20first%20issues&color=7057ff)](https://github.com/Klyroo/klyroo-query/issues?q=is%3Aopen+label%3A%22good+first+issue%22)

[![The Klyroo.Query playground: knobs for a search, filter rules, sorts and paging on the left, the rows of 200 sample employees that match in the middle, and the request as C# on the right](https://raw.githubusercontent.com/Klyroo/klyroo-query/main/.github/assets/playground-light.png)](https://klyroo.xyz/playground/query/)

**[Documentation](https://query.klyroo.xyz/)** · **[Open the playground](https://klyroo.xyz/playground/query/)** · [Getting started](docs/getting-started.md) · [Guides](docs/guides.md) · [Contributing](CONTRIBUTING.md) · **[Discord](https://klyroo.xyz/discord/)**

You describe a row type once, with a schema built from lambda expressions. A request (filter tree, sort, search, paging, facets) is plain data that serializes to JSON, runs against an in-memory list or an `IQueryable` with the same operators, and has a URL form that survives a round trip. The engine, `Klyroo.Query.Core`, has no UI or ASP.NET Core dependency and runs wherever .NET 10 or .NET 11 runs; `Klyroo.Query` adds `QueryState`, which keeps Blazor components in sync with the query string.

## Why Klyroo.Query

A list endpoint or a list page needs the same plumbing every time: parse what the client asked for, refuse what it should not ask for, turn it into a query, page it and count it. Klyroo.Query gives you that plumbing once, from a schema, whether the caller is an API client, a background job or a Blazor component:

- **Clients cannot widen a query.** `Sanitize` drops unknown keys, operators a filter does not allow, malformed values and oversized pages, and bounds the number of rules, list values and nested groups and the length of a search, so an endpoint that accepts filters from the outside only runs the filters your schema declares. `ExecuteInMemory` and `Apply` call it too. An endpoint passes `DataListPagingPolicy.RequirePage` so that a request without paging gets a page, not the whole table.
- **The request is already a wire format.** `DataListRequest` and `DataListResult<T>` serialize with System.Text.Json through the source-generated `DataListJsonContext`, so a minimal API can take a request as a POST body, and a GET endpoint can read the URL a Blazor list writes with `DataListStateQuery.FromQuery`.
- **One request, in memory or in SQL.** `ExecuteInMemory` and the `IQueryable` applier build their predicates from the same definition of each operator, so a schema you test against a list behaves the same on EF Core, apart from the differences the docs list (text case, text sort order and a few provider limits).
- **Paging that holds when rows change.** Keyset cursor paging sorts nulls last and breaks ties on the row key, so rows added between two page loads never make a page repeat or skip a row, it walks backward as well as forward (`Before`, `PreviousCursor`), and a cursor that does not decode ends the walk with an empty page instead of an error.
- **Facet counts come with the page.** A request can ask for option counts per filter, with or without the facet's own filter applied (`FacetMode.ExcludeSelf` or `IncludeSelf`), and `FacetQueries` turns them into queries a database provider runs.
- **The URL is the state in Blazor.** `QueryState` binds query keys to typed values and records, so Back, a bookmarked link and a page rendered without interactivity show the same list, and a hand-edited URL falls back to the defaults instead of throwing.

The [playground](https://klyroo.xyz/playground/query/) builds a `DataListRequest` from knobs (a search, filter rules in a group and a nested group, two sorts, offset or cursor paging and facets), runs it over 200 sample employees in memory, and shows the request as C#, as JSON and as the URL a list would write.

## What you can build

| You want | Start with |
| :--- | :--- |
| An HTTP endpoint that takes search, filters, sort and paging from any client | [Answer requests from an API endpoint](docs/guides.md#answer-requests-from-an-api-endpoint) |
| OpenAPI or JSON Schema documentation of the fields a client may sort and filter on | [Describe the query parameters in OpenAPI](docs/guides.md#describe-the-query-parameters-in-openapi) |
| A filtered, paged list read from a database through EF Core, with facet counts | [Run a request on EF Core](docs/guides.md#run-a-request-on-ef-core) |
| Previous and next pages over a large table, without a count query | [Page without counting the rows](docs/guides.md#page-without-counting-the-rows) |
| Search and filters over rows you already hold in memory | [Run a request in memory](docs/guides.md#run-a-request-in-memory) |
| A Blazor page whose search, page and filters live in the URL | [Bind several query keys to one record](docs/guides.md#bind-several-query-keys-to-one-record) |
| A list that changes its state with plain links, without interactivity | [Link to a state in static server rendering](docs/guides.md#link-to-a-state-in-static-server-rendering) |
| Date filters that mean the user's day, not the server's | [Filter dates in the user's time zone](docs/guides.md#filter-dates-in-the-users-time-zone) |
| A query key for a type of your own, such as an amount with a currency | [Write a codec for your own type](docs/guides.md#write-a-codec-for-your-own-type) |
| Your own list component on top of the query layer | [Build your own list component on the query layer](docs/guides.md#build-your-own-list-component-on-the-query-layer) |

## Features

- **Typed schema**: declare sortable fields, filters, search fields, collection fields and defaults with expressions such as `c => c.Country!.Name`, so there are no field names to mistype and nothing reflects over strings.
- **Filter tree**: five filter kinds (text, option, boolean, number, date), 15 operators (with `startsWith` and `endsWith` for text, which translate to an index-friendly `LIKE`), nested AND/OR groups, and an include-empty flag on a rule.
- **One request, several backends**: `ExecuteInMemory` runs a request over a collection, and `Apply` turns the same request into `IQueryable` operators that EF Core translates to SQL.
- **Paging and facets**: offset paging, with or without the count query, keyset cursor paging forward and backward with a stable sort (nulls last, row key as the tie-break), and option counts per filter.
- **API description**: `ToJsonSchema` and `ToOpenApiParameters` describe the sortable and filterable fields, their types and operators, and the URL keys, as JSON Schema and OpenAPI parameter objects, without an OpenAPI dependency.
- **Request validation**: `Sanitize` drops unknown keys, operators the filter does not allow, malformed values and oversized pages before a request reaches your data.
- **URL codecs**: `DataListStateQuery` writes a list state as query keys (`q`, `p`, `s`, `f.status`) and reads it back without throwing, and `QueryCodecs` converts single values.
- **URL state for Blazor**: `QueryState` binds query keys to typed values and records, with history control and links that work in static server rendering.
- **Trim-safe core**: `Klyroo.Query.Core` is marked trimmable and AOT compatible, and ships a source-generated JSON context for the wire records.

## Packages

| Package | Description |
| :--- | :--- |
| [`Klyroo.Query.Core`](https://www.nuget.org/packages/Klyroo.Query.Core) | Schema, request, filter and result model, URL codecs, in-memory executor and `IQueryable` applier. No UI dependency. |
| [`Klyroo.Query`](https://www.nuget.org/packages/Klyroo.Query) | `QueryState`, `QueryValue<T>` and `QueryGroup<TRecord>` for Blazor, and the `AddKlyrooQuery` registration. Depends on `Klyroo.Query.Core`. |
| [`Klyroo.Query.EntityFrameworkCore`](https://www.nuget.org/packages/Klyroo.Query.EntityFrameworkCore) | `EfAsyncQueryExecutor`, which runs the queries built by `Klyroo.Query.Core` with the async operators of EF Core. |

## Prerequisites

To use the library in an app:

- **The .NET 10 or .NET 11 SDK**, and an app that targets `net10.0` or `net11.0`. The packages are prereleases, so every `dotnet add package` command needs `--prerelease`.
- **`Klyroo.Query.Core`** has no other prerequisite: it runs in any .NET 10 or .NET 11 app (console, worker, API, MAUI view model).
- **`Klyroo.Query`** needs a Blazor app (Blazor Web App or .NET MAUI Blazor Hybrid) and `AddKlyrooQuery()` in `Program.cs`. It works in every render mode; static server rendering cannot navigate, so links carry the state there.
- **`Klyroo.Query.EntityFrameworkCore`** needs Entity Framework Core (10.0.0 or later in a `net10.0` app, 11.0.0 or later in a `net11.0` app) and a provider for your database.

To build this repository you need the .NET 11 SDK (a newer SDK works too, see `global.json`). See [Contributing](https://github.com/klyroo/klyroo-query/blob/main/CONTRIBUTING.md).

## Installation

```bash
dotnet add package Klyroo.Query.Core --prerelease                  # the engine, for any .NET 10 or .NET 11 project
dotnet add package Klyroo.Query --prerelease                       # adds QueryState for Blazor (brings Klyroo.Query.Core)
dotnet add package Klyroo.Query.EntityFrameworkCore --prerelease   # optional, for EF Core
```

In a Blazor app, register the service and import the namespace. There is no stylesheet to add.

```csharp
using Klyroo.Query;

builder.Services.AddKlyrooQuery();
```

```razor
@using Klyroo.Query
```

## Quick start

Headless first. This runs in a console app, a worker or an API, with only `Klyroo.Query.Core` installed.

```csharp
using Klyroo.Query;

Customer[] customers =
[
    new(1, "Alice Martin", "alice@example.com", CustomerStatus.Active, 34),
    new(2, "Bruno Costa", "bruno@example.com", CustomerStatus.Inactive, 51),
    new(3, "Dana Lee", "dana@example.com", CustomerStatus.Active, 28),
    new(4, "Clara Diaz", "clara@example.com", CustomerStatus.Active, 42),
    new(5, "Erik Holm", "erik@example.com", CustomerStatus.Active, 39),
];

var schema = DataListSchema.For<Customer>(s => s
    .RowKey(c => c.Id)
    .Search(c => c.Name, c => c.Email)
    .Field(c => c.Name, f => f.Sortable())
    .Field(c => c.Age, f => f.Sortable().Filter(DataListFilter.Number(min: 0)))
    .Field(c => c.Status, f => f.Filter(DataListFilter.Option()))
    .DefaultSort(c => c.Name));

// Active customers whose name or email contains "ar", oldest first, 25 per page.
var request = new DataListRequest(
    new DataListPaging.Offset(Skip: 0, Take: 25),
    [new DataListSort("age", Descending: true)],
    DataListFilterGroup.And(new FilterRule("status", FilterOperator.Is, new FilterValue.Text("Active"))),
    new DataListSearch("ar"));

DataListResult<Customer> page = schema.ExecuteInMemory(customers, request);

Console.WriteLine($"{page.TotalCount} customers");
foreach (var customer in page.Items)
    Console.WriteLine($"{customer.Name}, {customer.Age}");

public enum CustomerStatus { Active, Inactive }

public sealed record Customer(int Id, string Name, string Email, CustomerStatus Status, int Age);
```

It prints:

```text
2 customers
Clara Diaz, 42
Alice Martin, 34
```

Then Blazor. This component binds the `q` key of the URL to a search box. A link to `/customers?q=dan`, the Back button and the address bar all change what it shows, and an empty search leaves no key in the URL. It needs an interactive render mode. `SampleData.Customers` stands for your own rows; [Getting started](https://github.com/klyroo/klyroo-query/blob/main/docs/getting-started.md) has every file.

```razor
@implements IDisposable
@inject QueryState Query

<input type="search" placeholder="Search customers" value="@_search.Value" @oninput="OnInput" />

<ul>
    @foreach (var customer in Matches())
    {
        <li>@customer.Name</li>
    }
</ul>

@code {
    private QueryValue<string> _search = default!;

    protected override void OnInitialized()
    {
        // The default value ("") is left out of the URL. RendererInfo says whether this render can navigate.
        _search = Query.Bind("q", QueryCodecs.String, "", RendererInfo);
        _search.Changed += OnSearchChanged;
    }

    private void OnInput(ChangeEventArgs e) => _search.Value = e.Value?.ToString() ?? "";

    // Changed is raised on the thread that changed the URL, so go through InvokeAsync before rendering.
    private void OnSearchChanged() => _ = InvokeAsync(StateHasChanged);

    private IEnumerable<Customer> Matches() =>
        SampleData.Customers.Where(c => c.Name.Contains(_search.Value, StringComparison.OrdinalIgnoreCase));

    public void Dispose()
    {
        _search.Changed -= OnSearchChanged;
        _search.Dispose();
    }
}
```

## Documentation

| | |
| :--- | :--- |
| [Getting started](https://github.com/klyroo/klyroo-query/blob/main/docs/getting-started.md) | Step-by-step first integration |
| [Guides](https://github.com/klyroo/klyroo-query/blob/main/docs/guides.md) | Task-oriented recipes |
| [Concepts](https://github.com/klyroo/klyroo-query/blob/main/docs/concepts.md) | How the library works |
| [Platforms](https://github.com/klyroo/klyroo-query/blob/main/docs/platforms.md) | Render modes, .NET MAUI, NativeAOT |
| [API reference](https://github.com/klyroo/klyroo-query/blob/main/docs/api-reference.md) | Every public type and member |
| [FAQ](https://github.com/klyroo/klyroo-query/blob/main/docs/faq.md) | Troubleshooting and limitations |

## Compatibility

- .NET 10 and .NET 11: the three packages target `net10.0` and `net11.0`, and building this repository needs the .NET 11 SDK (`global.json`).
- `Klyroo.Query.Core` has no platform restriction. It is marked `IsAotCompatible` and `IsTrimmable`, and a console app using the in-memory executor, the URL codecs and the JSON context was published and run with NativeAOT on linux-x64.
- `Klyroo.Query` works in Blazor Static SSR, Interactive Server, WebAssembly and Auto. Static SSR cannot navigate, so writes are ignored there and links (`HrefWith`) carry the state instead. It declares `browser`, `ios`, `android`, `maccatalyst` and `windows` as supported platforms for .NET MAUI Blazor Hybrid; this repository does not build or test a MAUI app.
- `Klyroo.Query.EntityFrameworkCore` depends on `Microsoft.EntityFrameworkCore` 10.0.0 or later for `net10.0` and 11.0.0 or later for `net11.0`. The tests of this repository run the `IQueryable` applier on SQLite.

## Klyroo ecosystem

Klyroo is a family of independent .NET libraries that compose. Each one has its own repository, versions and releases.

| Library | Description |
| :--- | :--- |
| [Klyroo.UI](https://github.com/klyroo/klyroo-ui) | Accessible Blazor components for the web and .NET MAUI Blazor Hybrid, styled with Tailwind CSS v4 |
| **[Klyroo.Query](https://github.com/klyroo/klyroo-query)** | Typed query model, URL state sync, and IQueryable / EF Core execution |
| [Klyroo.Table](https://github.com/klyroo/klyroo-table) | Data lists with table and card-grid layouts, filters, selection and actions |
| [Klyroo.Form](https://github.com/klyroo/klyroo-form) | Schema-driven forms, validation and wizards |
| [Klyroo.Dashboard](https://github.com/klyroo/klyroo-dashboard) | Dashboard controller, filters and Blazor blocks: stats, gauges, charts, tables and feeds |
| [Klyroo.Display](https://github.com/klyroo/klyroo-display) | Code highlighting, secret and file list components, media player controls and file preview |
| [Klyroo.Spreadsheet](https://github.com/klyroo/klyroo-spreadsheet) | Import wizard for CSV, TSV, Excel and pasted data, with column and value mapping |
| [Klyroo.Guides](https://github.com/klyroo/klyroo-guides) | In-app guides: step-by-step tours across pages, a getting started checklist and progress per user |
| [Klyroo.Agent](https://github.com/klyroo/klyroo-agent) | Bridge that lets AI agents read and act on Klyroo forms, dashboards and imports |
| [Klyroo.Hotkey](https://github.com/klyroo/klyroo-hotkey) | Server-side .NET client for Hotkey cloud browsers, human handoffs and signed webhooks |
| [Klyroo.Stack](https://github.com/klyroo/klyroo-stack) | Meta-package, MCP documentation server and `dotnet new` templates |

## Contributing

Klyroo.Query is built in the open, and a contribution of any size helps, from a typo in a guide to a new codec. A few places to start:

- **Pick a [good first issue](https://github.com/Klyroo/klyroo-query/issues?q=is%3Aopen+label%3A%22good+first+issue%22).** Each one names the files to touch and how to check the result, and you can ask questions on the issue itself.
- **Pin down a documented behavior with a test.** Some behaviors the guides promise have no test yet: `QueryGroup<TRecord>` (prefixed keys, defaults left out of the URL, a key claimed twice) and the day boundaries of a date filter in a time zone are two of them. A test in `tests/Klyroo.Query.Tests` is a complete pull request.
- **Improve the documentation.** Every page of [query.klyroo.xyz](https://query.klyroo.xyz/) has an "Edit this page" link to its Markdown file in `docs/`.
- **Join the community on [Discord](https://klyroo.xyz/discord/).** Ask for help, show what you build with Klyroo, and talk with the people who write it.
- **Report what surprised you.** A bug report with a minimal reproduction, or a question in [Discussions](https://github.com/Klyroo/klyroo-query/discussions), shows us where the library or its docs fall short.

[CONTRIBUTING.md](https://github.com/klyroo/klyroo-query/blob/main/CONTRIBUTING.md) walks you from a fresh clone to an open pull request, with a map of the code. Please follow the [code of conduct](https://github.com/klyroo/klyroo-query/blob/main/CODE_OF_CONDUCT.md), and report security issues privately as described in [SECURITY.md](https://github.com/klyroo/klyroo-query/blob/main/SECURITY.md).

The [contributor graph](https://github.com/Klyroo/klyroo-query/graphs/contributors) lists everyone who has helped build Klyroo.Query.

[![Contributors to Klyroo.Query](https://contrib.rocks/image?repo=Klyroo/klyroo-query)](https://github.com/Klyroo/klyroo-query/graphs/contributors)

## License

[MIT](https://github.com/klyroo/klyroo-query/blob/main/LICENSE)
