# Contributing

General contribution rules are in the [Doka Labs contributing guide](https://github.com/doka-labs/.github/blob/main/CONTRIBUTING.md).
This file adds what applies to Doka.EntityFrameworkCore.SafeMigrations only.

The [engineering standards application](docs/engineering-standards-application.md)
records how the rules of the organization apply to this repository.

## Prerequisites

- The exact [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
  pinned in [`global.json`](global.json)
- [Docker](https://docs.docker.com/get-docker/), required for the MySQL,
  MariaDB, PostgreSQL and SQL Server tests; the SQLite tests run in the
  process
- Bash, which the test scripts use
- Git, which the EF Core tooling tests use to show that they left the checkout
  unchanged
- Access to nuget.org; the package consumer tests restore from it into an
  empty packages folder

`Doka.EntityFrameworkCore.MySql` is consumed as a package from nuget.org.
Do not add a project reference to its repository: the MySQL adapter is
verified against the real package boundary.

Do not include production data, credentials, connection strings or unredacted
migration reports in issues, pull requests or test fixtures.

## Build

```bash
dotnet build Doka.EntityFrameworkCore.SafeMigrations.slnx
```

Compiler, analyzer and formatting diagnostics must remain warning-free.

Local restores keep package vulnerability warnings (`NU1901`-`NU1904`) as
warnings, so a new advisory does not block unrelated development. CI builds
restore the lock files in locked mode, and the nightly dependency audit fails
on an advisory of any severity. Audit failures (`NU1900`, `NU1905`) remain
errors.

Shared compiler, audit, output and version settings live in
`Directory.Build.props`. Package metadata, XML documentation, symbols and the
public API analyzers live in `src/Directory.Build.props`, which imports the
root settings. `tests`, `benchmarks`, `samples` and `eng` import the root and
add only the defaults of their role. Every project has a committed
`packages.lock.json`; review every changed lock file of a dependency change.

## Tests

The core, SQLite and package consumer tests need no database server:

```bash
./eng/testing/test.sh
```

The script restores, builds and runs the three projects in Release and writes
TRX results and coverage reports to `artifacts/coverage`.

The tests of a database adapter run against one pinned server of
`docker/compose.yml`:

```bash
./eng/testing/test-provider.sh mariadb123 artifacts/providers/mariadb123
```

The test assembly starts the server in a container on a dynamic port, gives
every test its own database and removes the container at the end. No database
needs to run before the command starts. The targets are `mysql84`, `mysql97`,
`mariadb1011`, `mariadb114`, `mariadb118`, `mariadb123`, `postgres14`,
`postgres15`, `postgres16`, `postgres17`, `postgres18`, `sqlserver2019`,
`sqlserver2022` and `sqlserver2025`; CI runs each as its own job.

A plain `dotnet test` of an adapter test project uses the default server of
the adapter: MariaDB 12.3.4, PostgreSQL 18.7 or SQL Server 2022.

SQL Server runs only on an x64 host. On another architecture its live tests
are skipped; a skipped test is not evidence, and the three SQL Server jobs of
the CI must pass without a skipped test.

### Parallel execution and resource ownership

`tests/Shared/xunit.runner.json` is copied to every test output and lets the
test collections of an assembly run in parallel in the IDE and on the command
line.

The tests of a server adapter share one container per test run, not one per
class, and run at most four class collections at once. The core and SQLite
tests keep the default of xUnit. Every live test owns its database or its
SQLite file and releases only its own resources. A test run that selects no
live test starts no server.

Tests that force a garbage collection of the whole process, read unfiltered
global metrics or measure allocations of the whole process belong to the
collection `Process-wide test contracts`, which does not run in parallel with
others.

The EF Core tooling tests of an adapter share one run of the tools in a copy
of the checkout and run one after another. The package consumer tests pack the
packages into a temporary feed and build consumers against it.

Elapsed times are information only. No test may assert a duration or a
sampled allocation count; measure those with the benchmarks, see
[Benchmarks](benchmarks/README.md).

### Database images

`docker/compose.yml` is the one place that pins a database image, by tag and
index digest. When changing a pin, verify `repository@sha256:digest` with
`docker manifest inspect`, without the tag: with a tag the command follows the
tag first, and a republished tag would reject a pin that is still valid.

### Test form

Every test has one `// Arrange`, one `// Act` and one `// Assert` section, in
that order, and shows one observable contract. The call under test stands in
Act, also the delegate of an exception assertion. A migration, replay,
recovery or concurrency scenario may contain several operations when their
order is the contract; do not split it into tests that depend on each other.

Share expensive immutable setup where it is safe, but keep database leases and
mutable state owned by one test.

Keep a synchronous lifecycle test synchronous when that is the behavior under
test. If an IDE inspection suggests replacing that path, use one documented,
single-use annotation such as `// ReSharper disable once UseAwaitUsing`; never
disable an inspection for a file or a family of tests.

## Required engineering gates

The required check `required / Required` judges these jobs of
`.github/workflows/ci.yml`; `dependency-review / Review` is required as well.
The commands reproduce them locally from the repository root.

A pull request that changes only documents listed in
`.github/change-scope.json` skips the test, coverage and package jobs. Tests
check the packages, not the documents: no test may read a file under `docs/`
or one of the listed root documents.

| Gate | Local command |
| --- | --- |
| Code style | `dotnet format Doka.EntityFrameworkCore.SafeMigrations.slnx style --severity warn --verify-no-changes --no-restore` and `dotnet format Doka.EntityFrameworkCore.SafeMigrations.slnx style --diagnostics IDE0005 --severity hidden --verify-no-changes --no-restore` |
| Repository tests | `./eng/testing/test.sh` |
| Provider tests | `./eng/testing/test-provider.sh <target> artifacts/providers/<target>` for each of the fourteen targets |
| Coverage | after the test commands, from a checkout of `doka-labs/workflows`: `python3 -I tools/coverage/coverage.py --reports /path/to/Doka.EntityFrameworkCore.SafeMigrations/artifacts --policy /path/to/Doka.EntityFrameworkCore.SafeMigrations/.github/coverage-policy.json --release-policy /path/to/Doka.EntityFrameworkCore.SafeMigrations/.github/release-policy.json` |
| Decision records | `docker run --rm --network none --volume "${PWD}:/work:ro" ghcr.io/kdominic89/madr-check@sha256:9a43142724a448422d145a1695ff6adbbb7a9fab665a70c2c62b37ed727ab854 validate --profile doka docs/decisions` |
| Architecture document | after a restore of the solution: `docker run --rm --network none --volume "${PWD}:${PWD}:ro" --volume "${HOME}/.nuget/packages:${HOME}/.nuget/packages:ro" --workdir "${PWD}" ghcr.io/kdominic89/as-built-dotnet@sha256:88bbc7c38b970c9100a648435a6a383044885f0ea81ebef22d3cf98736e99ffd check docs/architecture.md`; with `write` instead of `check` and a writable mount of the checkout, it updates the blocks it owns |
| Release policy | from a checkout of `doka-labs/workflows` next to this one: `python3 -E -s -m tools.release_lines check --root ../Doka.EntityFrameworkCore.SafeMigrations --line refs/heads/main` |
| Workflow lint | `actionlint`, `zizmor --offline --persona=regular .github/workflows` and `shellcheck --severity=warning --external-sources $(git ls-files '*.sh')` |
| Pack and package check | `dotnet pack src/<package>/<package>.csproj --configuration Release` for each of the five projects under `src/`; the package check itself runs only in CI |

Follow `.editorconfig` without running `dotnet format whitespace`; the two
style commands above only verify.

## Product rules

- Keep the core provider-neutral: it references no adapter, and no adapter
  references another. `docs/architecture.md` states these boundaries, and the
  architecture document check holds them against the code.
- A safe operation stays owned by exactly one adapter and fails closed without
  it.
- Fix a defect through the existing public contracts. Do not add public
  methods, overloads, options or obligations of the consumer to simplify an
  implementation; an unavoidable addition to the public API needs shown
  necessity, reviewed alternatives and agreement before it is implemented.
- Update `PublicAPI.Unshipped.txt` and the XML documentation with every change
  of the public API.
- Add no configuration value, flag or public member without a consumer in the
  code.
- Render SQL identifiers and literals through the helpers of EF Core and of
  the provider, and pass catalog inputs as parameters.
- Never put connection data, credentials, object names or data values into
  low-cardinality telemetry tags.
- Every owned asynchronous method, interface member, local function and
  callback takes a required `CancellationToken cancellationToken` as its last
  parameter and forwards the token it received; `CancellationToken.None` is
  chosen only at a root that has no cancellation source. Overrides of EF Core
  and ADO.NET keep the signatures of their framework. Cleanup that must finish
  after a cancellation does not take the canceled token. The shared
  cancellation contract tests enforce this.

Every change of an operation or of a facet needs:

- tests of the definition and of the planner;
- live coverage of the missing, matching, different, unsupported and
  data-blocked state, as far as each applies;
- the same behavior on MySQL, MariaDB, PostgreSQL, SQLite and SQL Server, or
  an explicit rejection by the adapter that cannot provide it;
- the behavior through a real EF Core migration with its history row;
- preflight and postflight behavior;
- a second run that changes nothing, and recovery after a failure;
- a review of the package consumers and of the public API when the surface
  changes.

A change of the design-time scaffolding needs in addition the generated
strict and legacy source of every affected adapter, a build of that source,
the package consumer profiles with the design package, with the tools
package and without either, and a rejection for a shape or annotation the
scaffolder does not model.

A change of the behavior of a database engine or of a dependency names its
primary source and has a regression test for the accepted and for the
rejected case. Do not treat a run against the default MariaDB as evidence for
MySQL.

Material architectural choices are recorded as a decision record; start from
the [template](docs/decisions/adr-template.md) and follow the
[profile](docs/decisions/MADR-PROFILE.md).
