# Doka.EntityFrameworkCore.SafeMigrations.PostgreSql

This package runs the safe, idempotent migration operations of [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) on PostgreSQL. It is for applications that use the Npgsql EF Core provider and migrate databases whose starting schema may differ between application instances. Registration is additive to `UseNpgsql`.

## Features

- Register with one call, `UsePostgreSqlSafeMigrations()`, next to `UseNpgsql(...)`; migrations, scripts, Migration Bundles and `IMigrator` then execute the safe operations.
- Run the same migration sequence on PostgreSQL databases whose tables, columns, indexes or constraints already exist in part.
- Let `dotnet ef migrations add` scaffold safe table, column, index, constraint and `HasData` calls.
- Analyze pending migrations read-only against the live catalog before any DDL runs, and verify the result afterwards.
- Run guarded operations inside the normal EF Core migration transaction.
- Use non-default schemas and cross-schema foreign keys; objects with the same name in different schemas stay separate.
- Declare filtered, included, operator-class, collation, descending and null-distinctness index facets explicitly.
- Under `RepairIfSafe`, widen or narrow `character varying` columns with a live-data proof and widen signed integers.
- Compose a custom Npgsql migrations SQL generator with the generic registration overload.

## Compatibility

| Package | .NET | EF Core | Npgsql.EntityFrameworkCore.PostgreSQL | Databases |
| --- | --- | --- | --- | --- |
| `11.x` | 11 (`net11.0`) | 11.0, from 11.0.0 | `[11.0.0,12.0.0)` | PostgreSQL 14, 15, 16, 17 and 18 |
| `10.x` | 10 (`net10.0`) | 10.0, from 10.0.15 | `[10.0.4,11.0.0)` | PostgreSQL 14, 15, 16, 17 and 18 |

PostgreSQL 14 is retained as compatibility coverage after its upstream end of life. PostgreSQL 14 rejects `NULLS NOT DISTINCT` indexes, which PostgreSQL introduced in version 15.

Npgsql 11 assumes PostgreSQL 16 by default. An 11.x application on PostgreSQL 14 or 15 selects its version with `UseNpgsql(..., o => o.SetPostgresVersion(14, 0))` or `SetPostgresVersion(15, 0)`.

## Installation

Prerequisites:

- A project that targets `net11.0` (`net10.0` for a 10.x version) and configures its `DbContext` with `UseNpgsql(...)` from `Npgsql.EntityFrameworkCore.PostgreSQL`.
- A PostgreSQL server in one of the versions of the Compatibility table.
- The core package [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) is installed transitively in the matching version; keep all SafeMigrations packages of an application on the same version.
- For `dotnet ef migrations add`: a direct reference to `Microsoft.EntityFrameworkCore.Design`. The Package Manager Console also needs `Microsoft.EntityFrameworkCore.Tools`, which no longer brings the Design package from EF Core 11 on. A project without the Design package builds and migrates, but cannot scaffold.
- Analysis opens one read-only `RepeatableRead` transaction with a transaction-scoped advisory lock. A transaction that the caller already owns must be read-only and use `RepeatableRead` or `Serializable`.
- A SQL generator that emits a transaction-suppressed command for a guarded operation is rejected before that operation executes.

```bash
dotnet add package Doka.EntityFrameworkCore.SafeMigrations.PostgreSql
```

The project file then contains a `PackageReference` to `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql`, and the restore adds the core package and `Npgsql.EntityFrameworkCore.PostgreSQL`.

## Getting started

The example registers SafeMigrations next to `UseNpgsql`, analyzes the pending migrations read-only against the PostgreSQL database and applies them only when the report is ready.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.PostgreSql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

services.AddDbContext<AppDbContext>(options =>
{
    options.UseNpgsql(connectionString);
    options.UsePostgreSqlSafeMigrations();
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
    "Doka.EntityFrameworkCore.SafeMigrations.SafeMigrationDesignTimeServices, "
    + "Doka.EntityFrameworkCore.SafeMigrations",
    "Npgsql.EntityFrameworkCore.PostgreSQL")]
```

### Converge a database that already holds part of the schema

Legacy convergence scaffolds operations that accept existing tables, columns, indexes and constraints, and `RepairIfSafe` lets a migration correct a difference when the change is proven lossless.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.PostgreSql;

options.UsePostgreSqlSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe);
});
```

### Share the migrations of a base context

A context derived from the context that owns the migrations names that base, so migrations, model snapshot, scripts and bundles all use the same canonical context.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations.PostgreSql;

options.UsePostgreSqlSafeMigrations<ApplicationDbContext>();
```

### Keep a custom migrations SQL generator

An application with its own Npgsql migrations generator names it, so SafeMigrations composes it for the operations it does not own.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations.PostgreSql;

options.UsePostgreSqlSafeMigrations<CustomNpgsqlMigrationsSqlGenerator, ApplicationDbContext>();
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) | Provider-neutral operations, expected definitions, planning, reports and `MigrationBuilder` extensions; installed transitively by every provider package. |
| [Doka.EntityFrameworkCore.SafeMigrations.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.MySql) | Runs the safe operations on MySQL and MariaDB through `Doka.EntityFrameworkCore.MySql`. |
| [Doka.EntityFrameworkCore.SafeMigrations.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.Sqlite) | Runs the safe operations on SQLite through `Microsoft.EntityFrameworkCore.Sqlite.Core`. |
| [Doka.EntityFrameworkCore.SafeMigrations.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.SqlServer) | Runs the safe operations on SQL Server through `Microsoft.EntityFrameworkCore.SqlServer`. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/README.md): the complete description of policies, scaffolding, preflight and the operational contract.
- [PostgreSQL behavior](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/postgresql-behavior.md): schema identity, analysis transactions, event triggers and automatic column repair.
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
