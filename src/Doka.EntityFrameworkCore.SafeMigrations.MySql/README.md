# Doka.EntityFrameworkCore.SafeMigrations.MySql

This package runs the safe, idempotent migration operations of [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) on MySQL and MariaDB. It is for applications that use the `Doka.EntityFrameworkCore.MySql` EF Core provider and migrate databases whose starting schema may differ between application instances. MySQL and MariaDB use the same adapter; Doka's server-version profile determines the active engine capabilities.

## Features

- Register with one call, `UseMySqlSafeMigrations()`, next to `UseMySql(...)`; migrations, scripts, Migration Bundles and `IMigrator` then execute the safe operations.
- Run the same migration sequence on MySQL and MariaDB servers whose tables, columns, indexes or constraints already exist in part.
- Let `dotnet ef migrations add` scaffold safe table, column, index, constraint and `HasData` calls, including explicit index prefix lengths for MySQL and MariaDB keys.
- Analyze pending migrations read-only against the live catalog before any DDL runs, and verify the result afterwards.
- Under `RepairIfSafe`, widen or narrow `VARCHAR` columns with a live-data proof, move between `VARCHAR` and the `TEXT` family, widen signed integers and repair `BIT(1)` to `TINYINT(1)`.
- Add a required column without a default in two stages: existing rows never receive a fabricated value, and a rerun completes an interrupted addition.
- Migrate without stored routines: the migration principal needs no `CREATE ROUTINE` privilege.
- Stop before target DDL when an index key cannot fit the live InnoDB row format and page size.

## Compatibility

| Package | .NET | EF Core | Doka.EntityFrameworkCore.MySql | Databases |
| --- | --- | --- | --- | --- |
| `11.x` | 11 (`net11.0`) | 11.0, from 11.0.0 | `[11.0.1,11.1.0)` | MySQL 8.4 and 9.7; MariaDB 10.11, 11.4, 11.8 and 12.3 |
| `10.x` | 10 (`net10.0`) | 10.0, from 10.0.15 | `[10.7.1,10.8.0)` | MySQL 8.4 and 9.7; MariaDB 10.11, 11.4, 11.8 and 12.3 |

`MySqlConnector` is required from 2.6.2; an application may select `MySqlConnector` 3.0.0 explicitly.

## Installation

Prerequisites:

- A project that targets `net11.0` (`net10.0` for a 10.x version) and configures its `DbContext` with `UseMySql(...)` from `Doka.EntityFrameworkCore.MySql`.
- A MySQL or MariaDB server in one of the versions of the Compatibility table.
- The core package [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) is installed transitively in the matching version; keep all SafeMigrations packages of an application on the same version.
- For `dotnet ef migrations add`: a direct reference to `Microsoft.EntityFrameworkCore.Design`. The Package Manager Console also needs `Microsoft.EntityFrameworkCore.Tools`, which no longer brings the Design package from EF Core 11 on. A project without the Design package builds and migrates, but cannot scaffold.
- Connections: for a connection string owned by the provider, Doka adds `AllowUserVariables=true` when it is omitted and rejects a contradictory value. A `DbConnection` or `MySqlDataSource` owned by the application must already use `AllowUserVariables=true` and `GuidFormat=Binary16`. Every connection must keep `UseAffectedRows=false`.
- Privileges: catalog read access, `SELECT` on the tables read by data checks, DDL privileges for the migrated objects, and `CREATE TEMPORARY TABLES` where the guard needs temporary state.
- MySQL and MariaDB DDL commits implicitly. A migration that stops at a later guard can leave earlier DDL committed; a retry converges from that state.
- A table schema in the EF model is a database qualifier on these engines and must equal the database of the active connection.

```bash
dotnet add package Doka.EntityFrameworkCore.SafeMigrations.MySql
```

The project file then contains a `PackageReference` to `Doka.EntityFrameworkCore.SafeMigrations.MySql`, and the restore adds the core package and `Doka.EntityFrameworkCore.MySql`.

## Getting started

The example registers SafeMigrations next to `UseMySql`, analyzes the pending migrations read-only against the MySQL or MariaDB database and applies them only when the report is ready.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.MySql;
using Doka.EntityFrameworkCore.MySql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

services.AddDbContext<AppDbContext>(options =>
{
    options.UseMySql(connectionString, serverVersion);
    options.UseMySqlSafeMigrations();
});

await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
var runner = context.GetService<ISafeMigrationRunner>();

var preflight = await runner.AnalyzePendingMigrationsAsync(
    context,
    new SafeMigrationRunOptions(instanceId: "orders-production"),
    cancellationToken);

if (preflight.Status != SafeMigrationReportStatus.Ready)
{
    throw new InvalidOperationException(SafeMigrationReportText.Format(preflight));
}

await context.Database.MigrateAsync(cancellationToken);
```

## Examples

### Scaffold safe operations with dotnet ef

The assembly that holds the migrations names the design-time services once; `dotnet ef migrations add` then writes safe operations instead of the plain EF Core calls.

```csharp
using Microsoft.EntityFrameworkCore.Design;

[assembly: DesignTimeServicesReference(
    "Doka.EntityFrameworkCore.SafeMigrations.MySql.MySqlSafeMigrationDesignTimeServices, "
    + "Doka.EntityFrameworkCore.SafeMigrations.MySql",
    "Doka.EntityFrameworkCore.MySql")]
```

### Converge a database that already holds part of the schema

Legacy convergence scaffolds operations that accept existing tables, columns, indexes and constraints, and `RepairIfSafe` lets a migration correct a difference when the change is proven lossless.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.MySql;

options.UseMySqlSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe);
});
```

### Share the migrations of a base context

A context derived from the context that owns the migrations names that base, so migrations, model snapshot, scripts and bundles all use the same canonical context.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations.MySql;

options.UseMySqlSafeMigrations<ApplicationDbContext>();
```

### Register in an application-owned EF Core service provider

An application that builds EF Core's internal service provider itself registers the provider services and the SafeMigrations services next to each other.

```csharp
using Doka.EntityFrameworkCore.MySql;
using Doka.EntityFrameworkCore.SafeMigrations.MySql;

services.AddEntityFrameworkDokaMySql();
services.AddEntityFrameworkDokaMySqlSafeMigrations();
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) | Provider-neutral operations, expected definitions, planning, reports and `MigrationBuilder` extensions; installed transitively by every provider package. |
| [Doka.EntityFrameworkCore.SafeMigrations.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql) | Runs the safe operations on PostgreSQL through `Npgsql.EntityFrameworkCore.PostgreSQL`. |
| [Doka.EntityFrameworkCore.SafeMigrations.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.Sqlite) | Runs the safe operations on SQLite through `Microsoft.EntityFrameworkCore.Sqlite.Core`. |
| [Doka.EntityFrameworkCore.SafeMigrations.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.SqlServer) | Runs the safe operations on SQL Server through `Microsoft.EntityFrameworkCore.SqlServer`. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/README.md): the complete description of policies, scaffolding, preflight and the operational contract.
- [MySQL and MariaDB DDL behavior](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/mysql-mariadb-ddl-behavior.md): session guards, implicit commits, privileges, index prefixes and engine differences.
- [Migration authoring paths](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/migration-authoring.md): generated strict, generated legacy-convergence, model-managed data and hand-authored migration source.
- [Deployment and recovery](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/runbooks/deployment-and-recovery.md): preflight, migration, postflight and recovery per instance.
- [Failure codes](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/runbooks/failure-codes.md): the meaning of each stable code in a blocked report or error.
- [Errors and readable reports](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/diagnostics.md): how to read a rejected operation and the text and JSON summaries.
- [Support and qualification](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/support-and-qualification.md): engines, dependency ranges and qualified boundaries.
- [API reference](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/api-reference.md): public inputs, outputs and failure boundaries.

## Feedback and support

- [Issues](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/issues): defects, feature requests and usage questions.
- [SUPPORT.md](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/SUPPORT.md): the channel for each kind of request and what an actionable report contains.

## License

This package is licensed under the MIT License (SPDX identifier `MIT`); see [LICENSE](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/LICENSE).
