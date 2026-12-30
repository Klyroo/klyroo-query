# Contributing to klyroo-query

Thanks for helping build Klyroo. This guide takes you from a fresh clone to a merged pull request: what kind of help is most useful, how to get a working build, where the code lives, and what a reviewer looks for. Klyroo is a family of independent repositories, each with its own issues, tests, versions and releases, so a change usually belongs to exactly one of them. This one is **Klyroo.Query**, the query model: schemas, requests, URL state and the in-memory and `IQueryable` executors.

## Ways to contribute

You do not need to write C# to make a difference here, and none of these needs permission first:

| Contribution | Where to start | Good to know |
| :--- | :--- | :--- |
| Fix a small, well-scoped problem | Issues labelled [good first issue](https://github.com/Klyroo/klyroo-query/issues?q=is%3Aopen+label%3A%22good+first+issue%22) | Each one names the files involved and how to check the result. Comment on it to say you are taking it. |
| Add a test | `tests/Klyroo.Query.Tests` (xUnit, bUnit for `QueryState`, EF Core on SQLite) | Some behaviors the guides promise have no test: `QueryGroup<TRecord>` has none, and no test checks the day boundaries of a date filter in a time zone or `StoresLocalTime()`. A test that pins one down is always welcome. |
| Improve the docs | `README.md` and `docs/` | Every page of [query.klyroo.xyz](https://query.klyroo.xyz/) links to its source with "Edit this page". A clearer sentence, a missing step or a fixed example all count. |
| Add a codec | `src/Klyroo.Query.Core/Codecs/QueryCodecs.cs` | A codec for a common value type turns a URL key into a typed value. It must round-trip, use the invariant culture and return `false` instead of throwing on bad input. |
| Help someone else | [Discord](https://klyroo.xyz/discord/), [Discussions](https://github.com/Klyroo/klyroo-query/discussions) and open issues | Reproducing a reported bug, or answering a question you know the answer to, saves a maintainer time. |

For anything larger than a bug fix (a new operator, a new filter kind, a change of the URL form or of behavior), open an issue or a discussion first so the design is agreed before you write code. That conversation avoids a pull request that cannot be merged as written.

## Your first pull request

1. **Clone the repository.** It builds on its own: its projects reference no sibling Klyroo repository.

   ```bash
   git clone https://github.com/klyroo/klyroo-query.git
   cd klyroo-query
   ```

   Fork `klyroo-query` on GitHub first if you do not have write access, and clone your fork in its place. To preview the documentation site, you also need `klyroo-stack` and `klyroo-ui` in the same parent folder; the simplest setup is the whole family in one folder:

   ```bash
   mkdir klyroo && cd klyroo
   for r in ui query db table form dashboard display spreadsheet guides agent hotkey stack; do
     git clone https://github.com/klyroo/klyroo-$r.git
   done
   cd klyroo-query
   ```

2. **Install the .NET 11 SDK.** `global.json` pins 11.0.100 and rolls forward to a newer major. Install it from [dot.net](https://dot.net). The packages also target `net10.0`, which the .NET 11 SDK builds; the tests run on `net11.0`.

3. **Build and run the tests** to confirm your setup before you change anything:

   ```bash
   dotnet build Klyroo.Query.slnx -c Release
   dotnet test Klyroo.Query.slnx -c Release --no-build
   ```

4. **Branch, change, test.** Name the branch after the change (`fix/cursor-null-sort`, `docs/codec-example`), make the change with a test, and run the tests again.

5. **Format and open the pull request.** Run `dotnet format Klyroo.Query.slnx --include src/ tests/` on the files you touched, push, and open a pull request against `main`. The template lists what the reviewer will check.

## How the code is organised

```mermaid
flowchart LR
    C["Klyroo.Query.Core<br/>schema, request, codecs,<br/>in-memory executor, IQueryable applier"] --> Q["Klyroo.Query<br/>QueryState for Blazor"]
    C --> EF["Klyroo.Query.EntityFrameworkCore<br/>EfAsyncQueryExecutor"]
    W["Microsoft.AspNetCore.Components.Web"] -.-> Q
    EFC["Microsoft.EntityFrameworkCore"] -.-> EF
    C --> T["Klyroo.Query.Tests"]
    Q --> T
    EF --> T
    C --> A["AotQueryExample"]
```

Solid arrows are project references, dotted arrows are the one NuGet dependency of each adapter. `Klyroo.Query.Core` references nothing else: it has no UI or ASP.NET Core dependency and is checked by the NativeAOT and trimming analyzers in CI, so code there must not use reflection that the trimmer cannot see. `Klyroo.Query` adds the Blazor URL state, and `Klyroo.Query.EntityFrameworkCore` the async EF Core calls.

| Path | What lives there |
| :--- | :--- |
| `src/Klyroo.Query.Core/Schema` | `DataListSchema<T>` and its builder (fields, filters, search, defaults, limits, `Sanitize`), `DataListFilter`, `DataListFieldInfo`, and the remote option source types. |
| `src/Klyroo.Query.Core/Model` | The wire records: `DataListRequest`, the filter tree (`FilterNodes.cs`, `FilterValue.cs`), `DataListResult<T>`, `DataListState`, the enums and the source-generated `DataListJsonContext`. |
| `src/Klyroo.Query.Core/Expressions` | The expression trees of every operator, shared by both executors (`FilterExpressions.cs`), field access, text conversion and the local-time helpers for dates. |
| `src/Klyroo.Query.Core/InMemory` | `ExecuteInMemory` and `InMemoryProvider` (`InMemoryDataList.cs`), the cursor encoding and the value comparers. |
| `src/Klyroo.Query.Core/Queryable/QueryableDataList.cs` | `Apply`, `FacetQueries` and `ToResult`: the request as `IQueryable` operators for a database provider. |
| `src/Klyroo.Query.Core/State` | `DataListStateQuery`, the URL form of a list state, and the text form of a filter rule. |
| `src/Klyroo.Query.Core/Codecs` | `IQueryCodec<T>` and the built-in `QueryCodecs`. |
| `src/Klyroo.Query.Core/Polyfills` | `IsClosedTypeAttribute`, so the `closed` type hierarchies compile for `net10.0`. |
| `src/Klyroo.Query/QueryState` | `QueryState`, `QueryValue<T>` and `QueryGroup<TRecord>`, which keep components in sync with the query string. |
| `src/Klyroo.Query/KlyrooQueryServiceCollectionExtensions.cs` | `AddKlyrooQuery()`. |
| `src/Klyroo.Query.EntityFrameworkCore` | `EfAsyncQueryExecutor` (`CountAsync`, `ToListAsync`). |
| `tests/Klyroo.Query.Tests` | xUnit tests of the core, bUnit tests of `QueryState`, EF Core tests on in-memory SQLite, and adversarial input tests. |
| `examples/AotQueryExample` | A console app that uses `Klyroo.Query.Core` alone, for a NativeAOT publish. |
| `skills/klyroo-query` | A skill file that describes the library to AI coding agents. |
| `build/` | `Version.props` (the shared version), `ExactProjectReferences.targets` and the package icon. |
| `docs/` | The pages of [query.klyroo.xyz](https://query.klyroo.xyz/). `docs/api-reference.md` is generated: do not edit it by hand. |

[Concepts](docs/concepts.md) explains how a schema, a request, a state and a result fit together, and is the best page to read before a change to the model or the executors.

## Build, test, format

```bash
dotnet build Klyroo.Query.slnx -c Release
dotnet test Klyroo.Query.slnx -c Release --no-build
dotnet format Klyroo.Query.slnx --include src/ tests/   # fix formatting of the files you touched
```

The build treats warnings as errors and nullable reference types are enabled everywhere: fix a warning instead of suppressing it, and justify any `#pragma` or `[SuppressMessage]` in the code.

CI also builds `Klyroo.Query.Core` with the NativeAOT and trimming analyzers, and verifies formatting with `dotnet format --verify-no-changes`.

## One operator definition, two executors

The in-memory executor and the `IQueryable` applier build their predicates from the same expression trees, so a change to an operator, a filter kind or the sort reaches both. Test both sides: an in-memory test, and an EF Core test on SQLite like the existing ones in `tests/Klyroo.Query.Tests`. Where the database legitimately behaves differently (text case and accents, text sort order, provider limits), document it in [Run a request on EF Core](docs/guides.md#run-a-request-on-ef-core) instead of making the database mimic memory.

Requests, URLs and cursors come from outside, so the library drops what it does not understand instead of throwing (see [Validation by dropping](docs/concepts.md#validation-by-dropping)). A change that parses new input keeps that rule and adds a case to `SecurityAndAdversarialTests.cs`.

## Documentation site

`README.md` and the pages of `docs/` are published as a site at https://query.klyroo.xyz/ by `.github/workflows/docs.yml`, on every push to `main` that touches them. The site reads the files as they are (the title of a page is its first heading), so edit the Markdown. What the Markdown cannot say is in `docs/site.yml`: the title and tagline of the home page, the install command, the NuGet packages linked from the header, the order and grouping of the pages and the accent color. The site itself is built from the klyroo-stack repository (`docs-site/`, whose README lists every setting).

A few rules keep the README and the site in agreement:

- The site does not render raw HTML, so write plain Markdown.
- The home page reads the `Features` list, the `Packages` table and the `Klyroo ecosystem` table of the README: keep their headings and their shape.
- A line made only of linked images (the badges, the screenshot, the contributors) is shown on GitHub and left out of the site, which has its own header and demonstration.
- Images use absolute `https://` addresses, and an image stored in the repository is linked through `https://raw.githubusercontent.com/...`: the site does not serve files from the repository.

Preview it from the folder that holds this repository, `klyroo-stack` and `klyroo-ui`:

```bash
dotnet run -c Release --project klyroo-stack/docs-site/Klyroo.Docs.Site -- --repo klyroo-query   # http://localhost:5000/
```

The build of the site stops on a link, an anchor or a file that leads nowhere, so a link to another page of `docs/` or to a file of the repository has to be right.

## Workflow

1. **Discuss first** for anything larger than a bug fix: open an issue (or comment on an existing one) so the design is agreed before you write code.
2. **Fork and branch** from `main`. Name the branch after the change: `feat/<short-topic>`, `fix/<short-topic>`, `docs/<short-topic>`, `refactor/...`, `test/...`, `ci/...` or `chore/...`.
3. **Commit** with [Conventional Commits](https://www.conventionalcommits.org/):

   ```text
   <type>(<optional scope>): <summary in the imperative, lower case, no period>

   <body: what and why, wrapped at 100 columns>

   BREAKING CHANGE: <what breaks and how to migrate>   # only when it applies
   ```

   Types: `feat`, `fix`, `docs`, `refactor`, `perf`, `test`, `build`, `ci`, `chore`. A `!` after the type (`feat!:`) or a `BREAKING CHANGE:` footer marks a breaking change.
4. **Open a pull request** against `main` and fill in the template. A draft pull request is a good way to ask for early feedback on a direction.

## What a pull request needs

- **One concern per pull request.** Unrelated refactors or reformatting go in their own pull request.
- **Tests.** A bug fix comes with a test that fails without it; a feature comes with tests of its public behavior. Never delete or disable a test to make a build pass: fix the cause, or explain in the pull request why the test was wrong.
- **Public API.** Every public type and member has XML documentation. A change to a public API is called out in the pull request; a breaking one needs a `BREAKING CHANGE:` footer and an entry in `CHANGELOG.md`.
- **Documentation.** Update `README.md` and `docs/` when behavior or usage changes. Examples must compile against the real API: never document an API that does not exist.
- **Changelog.** Add a line under `## [Unreleased]` in `CHANGELOG.md` for any user-visible change.
- **CI is green**: restore, build, tests, NativeAOT/trimming analyzers where they apply, and packaging.

## Review

A maintainer reviews every pull request. Expect questions about the public API, the URL form, render modes (Static SSR, Interactive Server, WebAssembly, MAUI Blazor Hybrid) and NativeAOT compatibility: they are the places where a change that works in one app can break another, or break the links users have already bookmarked. At least one maintainer approval and a green CI are required; the pull request is squash-merged, so its title must be a valid Conventional Commit. If a review asks for changes, push new commits to the same branch rather than force-pushing, so the reviewer can see what changed since their last pass.

## Versioning and releases

Klyroo.Query follows [Semantic Versioning](https://semver.org/). While the version is `0.x`, minor versions may contain breaking changes, always listed in the changelog. [Versioning and migration](https://github.com/Klyroo/klyroo-stack/blob/main/docs/versioning.md) has the full policy: what the promise covers and how an API is removed. Packing compares the public API with the last release (`Directory.Build.targets`) and fails on a break: after a release, set `PackageValidationBaselineVersion` to it. The version lives in `build/Version.props` (`VersionPrefix` / `VersionSuffix`) and is the same in the twelve Klyroo repositories, which release together. Maintainers release by bumping it in each of them, moving the `Unreleased` changelog entries under the new version, and running `build/tag-release.sh` from klyroo-stack: it checks that every repository is clean, on an up-to-date `main`, at that version and with a changelog section for it, then `--tag` creates the `v<version>` tags without pushing them. Pushing the tags starts the release workflows. Klyroo.Query references no sibling repository; the workflow checks that the tag matches the version, builds, tests, packs, and waits for approval before publishing to NuGet and creating the GitHub Release.

## Issues

- **Bug**: use the bug template, with the package version, the render mode or platform, and a minimal reproduction.
- **Feature**: use the feature template and describe the problem before the solution.
- **Documentation**: use the documentation template, with the page and what is wrong or missing.
- **Security**: never in a public issue; follow [SECURITY.md](./SECURITY.md).
- **Question**: ask on [Discord](https://klyroo.xyz/discord/) for a quick answer, or in [GitHub Discussions](https://github.com/Klyroo/klyroo-query/discussions) when the answer should stay findable.

## Recognition

Once your first pull request is merged, your name appears in the [contributor graph](https://github.com/Klyroo/klyroo-query/graphs/contributors) of the repository, and in the contributors image of the README the next time contrib.rocks refreshes it.

By contributing you agree that your contribution is licensed under the [MIT License](./LICENSE) and that you follow the [Code of Conduct](./CODE_OF_CONDUCT.md).
