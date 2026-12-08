# Doka.EntityFrameworkCore.SafeMigrations.SqlServer

This package runs the safe, idempotent migration operations of [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) on SQL Server. It is for applications that use the official EF Core SQL Server provider and migrate databases whose starting schema may differ between application instances. Registration is additive to `UseSqlServer`.

## Features

- Register with one call, `UseSqlServerSafeMigrations()`, next to `UseSqlServer(...)`; migrations, scripts, Migration Bundles and `IMigrator` then execute the safe operations.
- Run the same migration sequence on SQL Server databases whose tables, columns, indexes or constraints already exist in part.
- Let `dotnet ef migrations add` scaffold safe table, column, index, constraint and `HasData` calls, including indexes with included non-key columns.
- Analyze pending migrations read-only against the live catalog before any DDL runs, and verify the result afterwards.
- Under `RepairIfSafe`, widen `tinyint`, `smallint` and `int` columns to a larger integer type when source, defaults, identity and dependencies are proven.
- Add simple integer CHECK constraints to populated tables after a validation of the existing rows.
- Rely on the EF migrator to recover session-scoped `IDENTITY_INSERT` after a command failure or cancellation.

## Compatibility

| Package | .NET | EF Core | Microsoft.EntityFrameworkCore.SqlServer | Databases |
| --- | --- | --- | --- | --- |
| `11.x` | 11 (`net11.0`) | 11.0, from 11.0.0 | `[11.0.0,11.1.0)` | SQL Server 2019, 2022 and 2025 |
| `10.x` | 10 (`net10.0`) | 10.0, from 10.0.15 | `[10.0.15,10.1.0)` | SQL Server 2019, 2022 and 2025 |

`Microsoft.Data.SqlClient` is required from 7.1.2 in 11.x and from 6.1.8 in 10.x. From SqlClient 7 on, Azure and Entra authentication needs the separate package `Microsoft.Data.SqlClient.Extensions.Azure`, which the application selects. Azure SQL Database, Azure SQL Managed Instance and Synapse are not part of the declared support contract.

EF Core 11 assumes compatibility level 160 (SQL Server 2022). An 11.x application on SQL Server 2019 selects level 150 with `UseSqlServer(..., o => o.UseCompatibilityLevel(150))`.

## Installation

Prerequisites:

- A project that targets `net11.0` (`net10.0` for a 10.x version) and configures its `DbContext` with `UseSqlServer(...)` from `Microsoft.EntityFrameworkCore.SqlServer`.
- A SQL Server instance in one of the versions of the Compatibility table.
- The core package [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) is installed transitively in the matching version; keep all SafeMigrations packages of an application on the same version.
- For `dotnet ef migrations add`: a direct reference to `Microsoft.EntityFrameworkCore.Design`. The Package Manager Console also needs `Microsoft.EntityFrameworkCore.Tools`, which no longer brings the Design package from EF Core 11 on. A project without the Design package builds and migrates, but cannot scaffold.
- A client that executes a generated SQL script must recover the same session or discard it after an attention or timeout, because SQL Server `TRY/CATCH` does not catch those client interruptions and `IDENTITY_INSERT` is session-scoped.
- With an enabled DDL trigger or insufficient metadata visibility, later operations are validated at runtime instead of in the preflight.

```bash
dotnet add package Doka.EntityFrameworkCore.SafeMigrations.SqlServer
```

The project file then contains a `PackageReference` to `Doka.EntityFrameworkCore.SafeMigrations.SqlServer`, and the restore adds the core package and `Microsoft.EntityFrameworkCore.SqlServer`.

## Getting started

The example registers SafeMigrations next to `UseSqlServer`, analyzes the pending migrations read-only against the SQL Server database and applies them only when the report is ready.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

services.AddDbContext<AppDbContext>(options =>
{
    options.UseSqlServer(connectionString);
    options.UseSqlServerSafeMigrations();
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
    "Doka.EntityFrameworkCore.SafeMigrations.SqlServer.SqlServerSafeMigrationDesignTimeServices, "
    + "Doka.EntityFrameworkCore.SafeMigrations.SqlServer",
    "Microsoft.EntityFrameworkCore.SqlServer")]
```

### Converge a database that already holds part of the schema

Legacy convergence scaffolds operations that accept existing tables, columns, indexes and constraints, and `RepairIfSafe` lets a migration correct a difference when the change is proven lossless.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.SqlServer;

options.UseSqlServerSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe);
});
```

### Share the migrations of a base context

A context derived from the context that owns the migrations names that base, so migrations, model snapshot, scripts and bundles all use the same canonical context.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations.SqlServer;

options.UseSqlServerSafeMigrations<ApplicationDbContext>();
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.EntityFrameworkCore.SafeMigrations](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations) | Provider-neutral operations, expected definitions, planning, reports and `MigrationBuilder` extensions; installed transitively by every provider package. |
| [Doka.EntityFrameworkCore.SafeMigrations.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.MySql) | Runs the safe operations on MySQL and MariaDB through `Doka.EntityFrameworkCore.MySql`. |
| [Doka.EntityFrameworkCore.SafeMigrations.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql) | Runs the safe operations on PostgreSQL through `Npgsql.EntityFrameworkCore.PostgreSQL`. |
| [Doka.EntityFrameworkCore.SafeMigrations.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.Sqlite) | Runs the safe operations on SQLite through `Microsoft.EntityFrameworkCore.Sqlite.Core`. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/README.md): the complete description of policies, scaffolding, preflight and the operational contract.
- [SQL Server behavior](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/sqlserver-behavior.md): catalog permissions, guards, integer alterations and supported engines.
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
