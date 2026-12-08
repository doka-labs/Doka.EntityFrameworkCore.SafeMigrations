# Doka.EntityFrameworkCore.SafeMigrations

[![CI](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/actions/workflows/ci.yml/badge.svg)](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/actions/workflows/ci.yml)
[![NuGet Core](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.SafeMigrations.svg?label=NuGet%20Core)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations)
[![NuGet MySQL / MariaDB](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.SafeMigrations.MySql.svg?label=NuGet%20MySQL%20%2F%20MariaDB)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.MySql)
[![NuGet PostgreSQL](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.svg?label=NuGet%20PostgreSQL)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql)
[![NuGet SQLite](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.svg?label=NuGet%20SQLite)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.Sqlite)
[![NuGet SQL Server](https://img.shields.io/nuget/v/Doka.EntityFrameworkCore.SafeMigrations.SqlServer.svg?label=NuGet%20SQL%20Server)](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.SqlServer)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Line coverage](https://doka-labs.github.io/Doka.EntityFrameworkCore.SafeMigrations/quality/badges/line-coverage.svg)](https://doka-labs.github.io/Doka.EntityFrameworkCore.SafeMigrations/quality/coverage.html)
[![Branch coverage](https://doka-labs.github.io/Doka.EntityFrameworkCore.SafeMigrations/quality/badges/branch-coverage.svg)](https://doka-labs.github.io/Doka.EntityFrameworkCore.SafeMigrations/quality/coverage.html)
[![Quality gate](https://doka-labs.github.io/Doka.EntityFrameworkCore.SafeMigrations/quality/badges/quality-gate.svg)](https://doka-labs.github.io/Doka.EntityFrameworkCore.SafeMigrations/quality/gates.html)
[![OpenSSF Scorecard](https://api.scorecard.dev/projects/github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/badge)](https://scorecard.dev/viewer/?uri=github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations)
[![OpenSSF Best Practices](https://www.bestpractices.dev/projects/14265/badge)](https://www.bestpractices.dev/projects/14265)

SafeMigrations is a fail-closed EF Core 11 migration library for databases whose
starting schema may differ between application instances. It supports one
canonical migration sequence across MySQL, MariaDB, PostgreSQL, SQLite, and
SQL Server without assuming a common legacy migration history or deleting
unknown objects. Each provider is a separate package; install only the adapter
for the database engine the application uses.

The library classifies each operation against the live catalog as `missing`,
`matching`, `transition_ready`, `different`, `unsupported`, `data_blocked`, or
`prerequisite_missing`. It then applies one provider-neutral policy. An
operation either converges safely, remains an idempotent no-op, or stops with a
stable reason. It never guesses that two unknown objects are semantically
equivalent.

## Contents

- [When to consider](#when-to-consider)
- [Release lines](#release-lines)
- [Packages](#packages)
- [Prerequisites](#prerequisites)
- [Installation](#installation)
- [Quick start](#quick-start)
- [Documentation](#documentation)
- [Community and support](#community-and-support)
- [License](#license)

## When to consider

Consider SafeMigrations when an application needs these contracts:

- **One migration sequence for different starting schemas:** databases of
  the same application that were created by hand, by earlier tools or by
  different versions converge to one model, without a shared legacy migration
  history. See [Heterogeneous legacy convergence](#heterogeneous-legacy-convergence).
- **A stop with a stable reason instead of a guess:** every operation is
  classified against the live catalog and either converges safely, changes
  nothing, or is rejected with a code. See
  [Failure codes](docs/runbooks/failure-codes.md).
- **One migration source for five databases:** MySQL, MariaDB, PostgreSQL,
  SQLite and SQL Server run the same migrations through separate adapter
  packages. See [Supported operations](#supported-operations).
- **Evidence before and after a deployment:** a read-only analysis reports
  what a migration would do, and a verification reports what it did. See
  [Read-only preflight and postflight](#read-only-preflight-and-postflight).

Plain EF Core migrations are enough when every database of the application
already has the same migration history and no object outside it.

SafeMigrations is not a destructive schema synchronizer. It does not infer
renames, merge or split columns, narrow types, delete unknown objects, repair
conflicting primary keys, or activate constraints over violating data. A
classified rejection is part of the complete product contract.

[Limitations](docs/limitations.md) lists what each database line rejects and
what stays with the application.

## Release lines

| SafeMigrations line | .NET / EF Core | Branch | Maintenance scope |
| --- | --- | --- | --- |
| 11.x | .NET 11 / EF Core 11 | [`main`](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/tree/main) | Development and release line: features, correctness fixes, security fixes and compatible dependency updates. |
| 10.x | .NET 10 / EF Core 10 | [`maintenance/10.x`](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/tree/maintenance/10.x) | Correctness fixes, security fixes and compatible dependency updates. |

Servicing of a line ends with the support of its .NET major, 2028-11-14 for
both .NET 10 and .NET 11; see
[Maintenance](docs/support-and-qualification.md#maintenance).

## Packages

- `Doka.EntityFrameworkCore.SafeMigrations`: provider-neutral intent,
  definitions, planning, reports, and `MigrationBuilder` extensions
- `Doka.EntityFrameworkCore.SafeMigrations.MySql`: MySQL and MariaDB adapter on
  the public `Doka.EntityFrameworkCore.MySql` 11.0 operation-handler (minimum 11.0.1) and
  typed migration-metadata SPI
- `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql`: PostgreSQL adapter on
  Npgsql 11
- `Doka.EntityFrameworkCore.SafeMigrations.Sqlite`: SQLite adapter on the
  bundle-neutral official EF Core SQLite 11 provider core
- `Doka.EntityFrameworkCore.SafeMigrations.SqlServer`: SQL Server adapter on
  the official EF Core SQL Server 11 provider

The five packages of a release carry the same version.

## Prerequisites

- An application targeting .NET 11
- EF Core `>= 11.0.0` and `< 11.1.0`
- A supported database from the matrix below

### Supported engines

The declared release-qualification matrix is:

| Provider package | Engines |
| --- | --- |
| `.MySql` | MySQL 8.4 and 9.7; MariaDB 10.11, 11.4, 11.8, and 12.3 |
| `.PostgreSql` | PostgreSQL 14 through 18, with one release-gate cell per declared major; 14 is compatibility coverage after upstream EOL |
| `.Sqlite` | SQLite 3.46.1 or later through locked `Microsoft.EntityFrameworkCore.Sqlite.Core`; applications select and reference their native SQLite bundle, while qualification covers the default bundle in-memory and against asserted file databases |
| `.SqlServer` | SQL Server 2019, 2022, and 2025; three separately pinned Linux/x86-64 container cells in CI |

The [database image pins](docker/compose.yml) own
the exact patch tags and digests consumed by fixtures, benchmarks and qualification. The exact successful run, not this table, is release
evidence. See [Support and qualification](docs/support-and-qualification.md).

## Installation

Install one provider package. The core package is included transitively. The
examples target version 11.0.0 and select that version exactly, so
restore does not move to another version implicitly. The
[changelog](CHANGELOG.md) lists the changes of every version, and
[Upgrade between versions](docs/guides/upgrading.md) what an application must
review when it moves to a newer one.

```bash
package_version='11.0.0'
dotnet package add Doka.EntityFrameworkCore.SafeMigrations.MySql --version "$package_version"
```

or:

```bash
package_version='11.0.0'
dotnet package add Doka.EntityFrameworkCore.SafeMigrations.PostgreSql --version "$package_version"
```

or:

```bash
package_version='11.0.0'
dotnet package add Doka.EntityFrameworkCore.SafeMigrations.Sqlite --version "$package_version"
```

or:

```bash
package_version='11.0.0'
dotnet package add Doka.EntityFrameworkCore.SafeMigrations.SqlServer --version "$package_version"
```

The SQLite adapter deliberately does not choose a native SQLite bundle. Add
`Microsoft.EntityFrameworkCore.Sqlite` for the default `bundle_e_sqlite3`
deployment, or combine `Microsoft.EntityFrameworkCore.Sqlite.Core` with the
application's selected SQLitePCLRaw provider and bundle for a custom native
SQLite or SQLCipher deployment. The connected engine must report SQLite
3.46.1 or later.

SQL Server is optional: selecting another provider package does not introduce
SQL Server runtime dependencies.

The [.NET package command](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-package-add)
documents exact-version selection. Verify release identity and content using
[Release verification](docs/security/release-verification.md).

## Quick start

### Provider registration

MySQL and MariaDB use the same SafeMigrations adapter. Doka's server-version
profile determines the active engine capabilities.

```csharp
using Doka.EntityFrameworkCore.MySql;
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.MySql;

services.AddDbContext<AppDbContext>(options =>
{
    options.UseMySql(connectionString, serverVersion);
    options.UseMySqlSafeMigrations();
});
```

PostgreSQL, SQLite and SQL Server register in the same way, with
`UsePostgreSqlSafeMigrations()`, `UseSqliteSafeMigrations()` and
`UseSqlServerSafeMigrations<TContext>()`.
Missing or conflicting SafeMigrations integration fails before target DDL and
before the migration history row is written.
[Register the adapter](docs/guides/provider-registration.md) shows every
provider, the connection requirements of each and derived contexts.

### Automatic safe migration scaffolding

SafeMigrations integrates with EF Core's design-time service pipeline. With the
normal direct `Microsoft.EntityFrameworkCore.Design` reference used by
`dotnet ef`, or a direct `Microsoft.EntityFrameworkCore.Tools` reference used
by Visual Studio's Package Manager Console, migration scaffolding automatically
writes safe table and index calls. The Tools package supplies EF Design
transitively; SafeMigrations recognizes both official package layouts. Do not
copy a generated `CreateTable` body into `ExpectedTableDefinition` by hand.
Every generated migration explicitly imports
`Doka.EntityFrameworkCore.SafeMigrations`; no application global using is
required for its extension methods or policy types.

`SafeMigrationScaffoldingMode` is the design-time switch used by every provider
registrations:

| Value | Selection | Generated table behavior | Generated rollback |
| --- | --- | --- | --- |
| `Strict` | Default; use for normal migrations | `CreateTableIfNotExists` requires an existing table to match the complete generated definition | `DropTableIfExists` |
| `LegacyConvergence` | Select only while scaffolding a reviewed legacy baseline | `ConvergeTableFromModel` adds missing table children; its source-frozen policy rejects drift by default or repairs the documented safe allowlist | Entire `Down` body throws before DDL |

[Scaffold safe migrations](docs/guides/scaffolding.md) describes the modes,
model-managed data from `HasData` and separate migration ownership;
[Migration authoring paths](docs/migration-authoring.md) describes how to
review the generated source.

### Policies

Preflight is not a migration policy. It is a separate read-only runner outside
`IMigrator` and EF migration history.

MariaDB can use session-local temporary catalog copies for large analyses;
application tables and migration history remain untouched. Analysis retains the
live-catalog path when temporary-table DDL is not permitted. Generated migration
commands always read the live catalog. See [catalog transport](docs/mysql-mariadb-ddl-behavior.md#read-only-catalog-transport).

| Policy | Existing matching object | Existing different object |
| --- | --- | --- |
| `ExistenceOnly` | No-op | No-op only where existence semantics are explicit |
| `ThrowIfDifferent` | No-op | Reject |
| `RepairIfSafe` | No-op | Apply a proven allowlisted repair, otherwise reject |

`ExistenceOnly` is intended for a table container in a granular convergence
baseline. It is not a complete table-definition check.

### Heterogeneous legacy convergence

The automatically scaffolded `ConvergeTableFromModel` call solves the case
where one instance has no table, another has an empty copied table, and a third
has only some columns or constraints. It snapshots EF's typed table definition
and emits one existence-only table-container operation followed by granular
operations for every owned column and constraint. Scaffolded indexes follow as
their own safe operations. Those children use the policy written into the
generated call; the default is `ThrowIfDifferent`.

[Converge legacy databases](docs/guides/legacy-convergence.md) describes the
repairs that `RepairIfSafe` can approve for each database.

### Read-only preflight and postflight

Resolve `ISafeMigrationRunner` from the configured context. Use a pseudonymous
instance ID, never a host name, database name, credential, or connection
string.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

var runner = context.GetService<ISafeMigrationRunner>();
var options = new SafeMigrationRunOptions(
    instanceId: "tenant-7f3d8b1c",
    targetMigrationId: "202608170001_CoreConvergence");

var preflight = await runner.AnalyzePendingMigrationsAsync(context, options, CancellationToken.None);
if (preflight.Status != SafeMigrationReportStatus.Ready)
{
    throw new InvalidOperationException("Deployment requires a reviewed, safe-only ready preflight.");
}

var targetMigration = preflight.TargetMigrationId
    ?? throw new InvalidOperationException("Preflight did not identify a migration target.");

await context.GetService<IMigrator>().MigrateAsync(targetMigration, CancellationToken.None);
```

This narrow example executes only a safe-only `Ready` report and binds execution
to the exact analyzed target, not the latest migration in the assembly.
`ReadyWithProviderOperations` also covers ordinary EF and provider operations
from existing or manually authored migrations. SafeMigrations does not analyze
their effects; this status is not their safety approval and requires independent
artifact and postcondition review. `NoOperations` requires
checking intended history and postconditions rather than executing an
unqualified target. A blocked report must stop deployment. Propagate a
deployment cancellation token when available.

[Analyze and verify a migration](docs/guides/preflight-and-postflight.md)
describes every report status, the report views and the verification after a
migration.

### Supported operations

The sealed `SafeMigrationOperation` envelope covers all of these families:

- ensure and drop schema
- ensure, drop, and rename table
- ensure, drop, rename, and alter column
- ensure, drop, and rename index
- ensure and drop primary key
- ensure and drop unique constraint
- ensure and drop check constraint
- ensure and drop foreign key

[Supported operations](docs/supported-operations.md) describes the expected
definitions and the typed SQL expressions.

### Operational contract

- Run one migrator per database. Provider migration locks serialize competing
  replicas against the same database; different databases may migrate in
  parallel.
- Keep out-of-band DDL disabled during preflight and migration.
- Establish a write fence or maintenance window for data-sensitive constraints
  and backfills.
- Always run postflight and retain its report with deployment evidence.

[Deploy migrations](docs/guides/deploying-migrations.md#follow-the-operational-contract)
lists the transaction behavior of each database and the bounds of the
analysis; see also [Deployment and recovery](docs/runbooks/deployment-and-recovery.md)
and [Failure codes](docs/runbooks/failure-codes.md).

## Documentation

- The [documentation index](docs/README.md) lists every guide, reference and
  explanation.
- The [API reference](https://doka-labs.github.io/Doka.EntityFrameworkCore.SafeMigrations/)
  describes every public type and member.
- The [sample](samples/README.md) is a runnable project.
- The [changelog](CHANGELOG.md) lists the changes of every version.
- [Contributing](CONTRIBUTING.md) describes how to build and test the
  repository, and [Release process](docs/release-process.md) how a version is
  qualified and published.

## Community and support

- [Support channels and safe diagnostic sharing](SUPPORT.md)
- [Contributing and verification requirements](CONTRIBUTING.md)
- [Code of Conduct](https://github.com/doka-labs/.github/blob/main/CODE_OF_CONDUCT.md)
- [Security policy and private vulnerability reporting](SECURITY.md)
- [Governance and responsibilities](https://github.com/doka-labs/.github/blob/main/GOVERNANCE.md)
  names the maintainer and how decisions are made
- [Project direction](ROADMAP.md)
- [OpenSSF Best Practices evidence mapping](docs/openssf-best-practices.md)

## License

The product is MIT-licensed. See [LICENSE](LICENSE). The code of conduct is
separately licensed under
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/).
