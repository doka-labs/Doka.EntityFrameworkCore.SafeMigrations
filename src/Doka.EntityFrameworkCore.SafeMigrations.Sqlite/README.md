# Doka.EntityFrameworkCore.SafeMigrations.Sqlite

This package runs the safe, idempotent migration operations of [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) on SQLite. It is for applications that use the official EF Core SQLite provider and migrate database files whose starting schema may differ between installations. Registration is additive to `UseSqlite`, and the application keeps the choice of its native SQLite bundle.

## Features

- Register with one call, `UseSqliteSafeMigrations()`, next to `UseSqlite(...)`; `dotnet ef database update`, Migration Bundles and `IMigrator` then execute the safe operations.
- Run the same migration sequence on SQLite databases whose tables, columns, indexes or constraints already exist in part.
- Let `dotnet ef migrations add` scaffold safe table, column, index, constraint and `HasData` calls.
- Analyze pending migrations read-only against the live catalog before any DDL runs, and verify the result afterwards.
- Change what SQLite cannot alter directly through an atomic table rebuild that checks its final state before commit.
- Rebuild tables that have foreign keys: the affected relationships must pass `foreign_key_check`, and the original enforcement mode is restored.
- Use the default `bundle_e_sqlite3`, a custom native SQLite or SQLCipher.

## Compatibility

| Package | .NET | EF Core | Microsoft.EntityFrameworkCore.Sqlite.Core | Databases |
| --- | --- | --- | --- | --- |
| `11.x` | 11 (`net11.0`) | 11.0, from 11.0.0 | `[11.0.0,11.1.0)` | SQLite 3.46.1 or later |
| `10.x` | 10 (`net10.0`) | 10.0, from 10.0.15 | `[10.0.15,10.1.0)` | SQLite 3.46.1 or later |

## Installation

Prerequisites:

- A project that targets `net11.0` (`net10.0` for a 10.x version) and configures its `DbContext` with `UseSqlite(...)`.
- A native SQLite bundle that the application references itself, because this package does not choose one: `Microsoft.EntityFrameworkCore.Sqlite` for the default `bundle_e_sqlite3`, or `Microsoft.EntityFrameworkCore.Sqlite.Core` with the application's SQLitePCLRaw provider and bundle for a custom native SQLite or SQLCipher. The connected engine must report SQLite 3.46.1 or later.
- The core package [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) is installed transitively in the matching version; keep all SafeMigrations packages of an application on the same version.
- For `dotnet ef migrations add`: a direct reference to `Microsoft.EntityFrameworkCore.Design`. The Package Manager Console also needs `Microsoft.EntityFrameworkCore.Tools`, which no longer brings the Design package from EF Core 11 on. A project without the Design package builds and migrates, but cannot scaffold.
- Only the primary `main` database is supported; attached databases are rejected with `database_qualifier_mismatch`.
- SQL scripts cannot carry safe operations on SQLite: script generation for a migration that contains one stops before any output. Use `dotnet ef database update`, `IMigrator` or a Migration Bundle.
- A rebuild is accepted only when the model owns every column, index and constraint of the table. Unknown triggers, referencing views, virtual tables, expression or partial indexes, `STRICT` and `WITHOUT ROWID` tables are rejected before DDL.

```bash
dotnet add package Doka.EntityFrameworkCore.SafeMigrations.Sqlite
```

The project file then contains a `PackageReference` to `Doka.EntityFrameworkCore.SafeMigrations.Sqlite`, and the restore adds the core package and `Microsoft.EntityFrameworkCore.Sqlite.Core`.

## Getting started

The example registers SafeMigrations next to `UseSqlite`, analyzes the pending migrations read-only against the SQLite database and applies them only when the report is ready.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

services.AddDbContext<AppDbContext>(options =>
{
    options.UseSqlite(connectionString);
    options.UseSqliteSafeMigrations();
});

await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
var runner = context.GetService<ISafeMigrationRunner>();

var preflight = await runner.AnalyzePendingMigrationsAsync(
    context,
    new SafeMigrationRunOptions(instanceId: "orders-device"),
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
    "Doka.EntityFrameworkCore.SafeMigrations.SafeMigrationDesignTimeServices, "
    + "Doka.EntityFrameworkCore.SafeMigrations",
    "Microsoft.EntityFrameworkCore.Sqlite")]
```

### Converge a database that already holds part of the schema

Legacy convergence scaffolds operations that accept existing tables, columns, indexes and constraints, and `RepairIfSafe` lets a migration correct a difference when the change is proven lossless.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.Sqlite;

options.UseSqliteSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe);
});
```

### Share the migrations of a base context

A context derived from the context that owns the migrations names that base, so migrations, model snapshot, scripts and bundles all use the same canonical context.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations.Sqlite;

options.UseSqliteSafeMigrations<ApplicationDbContext>();
```

### Register in an application-owned EF Core service provider

An application that builds EF Core's internal service provider itself registers the SQLite services and the SafeMigrations services next to each other.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations.Sqlite;
using Microsoft.Extensions.DependencyInjection;

services.AddEntityFrameworkSqlite();
services.AddSqliteSafeMigrations();
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) | Provider-neutral operations, expected definitions, planning, reports and `MigrationBuilder` extensions; installed transitively by every provider package. |
| [Doka.EntityFrameworkCore.SafeMigrations.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.MySql) | Runs the safe operations on MySQL and MariaDB through `Doka.EntityFrameworkCore.MySql`. |
| [Doka.EntityFrameworkCore.SafeMigrations.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql) | Runs the safe operations on PostgreSQL through `Npgsql.EntityFrameworkCore.PostgreSQL`. |
| [Doka.EntityFrameworkCore.SafeMigrations.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.SqlServer) | Runs the safe operations on SQL Server through `Microsoft.EntityFrameworkCore.SqlServer`. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/README.md): the complete description of policies, scaffolding, preflight and the operational contract.
- [SQLite behavior](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/sqlite-behavior.md): deployment shape, transactions, rebuild ownership and the script boundary.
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
