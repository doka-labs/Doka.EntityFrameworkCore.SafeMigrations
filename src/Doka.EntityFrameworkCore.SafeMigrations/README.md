# Doka.EntityFrameworkCore.SafeMigrations

SafeMigrations is a fail-closed EF Core 11 migration library for databases whose starting schema may differ between application instances. It supports one canonical migration sequence across MySQL, MariaDB, PostgreSQL, SQLite, and SQL Server without assuming a common legacy migration history or deleting unknown objects. This package holds the provider-neutral part: the safe `MigrationBuilder` operations, the expected definitions, the planning layer and the reports. Each operation is classified against the live catalog and then either converges safely, remains an idempotent no-op, or stops with a stable reason.

## Features

- Register trusted typed object groups for guarded online migrations on MySQL, MariaDB,
  PostgreSQL, SQLite and SQL Server.
- Write one migration sequence that runs on an empty database, on a database that already has the tables, and on a database that has only some of the columns or constraints.
- Ensure, drop, rename and alter schemas, tables, columns, indexes, primary keys, unique constraints, check constraints and foreign keys so that a repeated run is a no-op.
- Choose per operation what happens to an existing different object: `ExistenceOnly` leaves it, `ThrowIfDifferent` rejects it, `RepairIfSafe` applies a proven allowlisted repair or rejects it.
- Let `dotnet ef migrations add` write the safe calls: `Strict` mode generates `CreateTableIfNotExists`, `LegacyConvergence` mode generates `ConvergeTableFromModel` for a reviewed legacy baseline.
- Keep `HasData` rows as model-managed data: an ensure inserts only an absent row, an update or delete proceeds only while the stored row still matches the migration source.
- Run a read-only preflight over the pending migrations with `ISafeMigrationRunner.AnalyzePendingMigrationsAsync` and a postflight with `VerifyAsync`, outside `IMigrator` and the migration history.
- Read the result as a report with one of the states `missing`, `matching`, `transition_ready`, `different`, `unsupported`, `data_blocked` or `prerequisite_missing` per operation, stable codes and SHA-256 fingerprints.
- Serialize a report as JSON against the packaged schema with `SafeMigrationReportJson`, or as a text summary with `SafeMigrationReportText`.
- Describe check constraints, defaults and computed columns with the typed `SafeMigrationSql` expression tree, which is compared structurally against the catalog.
- Keep unknown extra objects: they are reported and preserved, never dropped.

## Compatibility

| Package | .NET | EF Core |
| --- | --- | --- |
| `11.x` | 11 (`net11.0`) | 11.0, from 11.0.0 (`Microsoft.EntityFrameworkCore.Relational` `[11.0.0,11.1.0)`) |
| `10.x` | 10 (`net10.0`) | 10.0, from 10.0.15 (`Microsoft.EntityFrameworkCore.Relational` `[10.0.15,10.1.0)`) |

This package contains no database access of its own. The supported database engines and versions are listed in the Compatibility table of each provider package under Related packages.

## Installation

Prerequisites:

- A project that targets `net11.0` and uses EF Core 11, or `net10.0` and EF Core 10 with a 10.x version.
- One provider package for the database engine of the application. This package alone cannot run against a database: [Doka.EntityFrameworkCore.SafeMigrations.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.MySql), [Doka.EntityFrameworkCore.SafeMigrations.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql), [Doka.EntityFrameworkCore.SafeMigrations.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.Sqlite) or [Doka.EntityFrameworkCore.SafeMigrations.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.SqlServer).
- Every provider package installs this package transitively in its own version. Add it directly only to a project that authors migrations or reads reports without a provider, and keep all SafeMigrations packages of an application on the same version.

```bash
dotnet add package Doka.EntityFrameworkCore.SafeMigrations
```

The project file then contains a `PackageReference` to `Doka.EntityFrameworkCore.SafeMigrations`.

## Getting started

The example is a migration that brings a table to the shape of the model, whether the database has no table, the same table, or a compatible older one; the package needs one provider package to run it against a database.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Microsoft.EntityFrameworkCore.Migrations;

public partial class CreateOrders : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.ConvergeTableFromModel(
            "orders",
            table => new
            {
                id = table.Column<Guid>(nullable: false),
                user_id = table.Column<Guid>(nullable: false),
                total = table.Column<decimal>(precision: 18, scale: 2, nullable: false),
            },
            constraints: table => table.PrimaryKey("pk_orders", value => value.id));

        migrationBuilder.EnsureCheckConstraint(
            ExpectedCheckConstraintDefinition.FromExpression(
                "ck_orders_total_non_negative",
                "orders",
                SafeMigrationSql.Binary(
                    SafeMigrationSql.Identifier("total"),
                    SafeMigrationSqlBinaryOperator.GreaterThanOrEqual,
                    SafeMigrationSql.Literal(0))),
            SafeMigrationPolicy.ThrowIfDifferent);

        migrationBuilder.CreateIndexIfNotExists("ix_orders_user_id", "orders", ["user_id"]);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration is forward-only.");
}
```

## Examples

### Rename and alter existing objects

The operations rename what exists under the old name and leave a database alone that already has the new one; the column change runs only when it is proven safe.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Microsoft.EntityFrameworkCore.Migrations;

migrationBuilder.RenameTableIfExists("legacy_users", "users");
migrationBuilder.RenameColumnIfExists("full_name", "users", "display_name");
migrationBuilder.RenameIndexIfExists("ix_legacy_orders_customer_id", "orders", "ix_orders_user_id");

var oldColumn = new ExpectedColumnDefinition(
    "display_name", typeof(string), isNullable: true, storeType: "character varying(200)", maxLength: 200);

var targetColumn = new ExpectedColumnDefinition(
    "display_name", typeof(string), isNullable: true, storeType: "character varying(200)", maxLength: 200,
    comment: "Canonical display name");

migrationBuilder.AlterColumnIfDifferent("users", targetColumn, oldColumn, SafeMigrationPolicy.RepairIfSafe);
```

### Analyze pending migrations before applying them

The preflight reads the live catalog without changing it, and the deployment applies exactly the migration target the report names.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

var runner = context.GetService<ISafeMigrationRunner>();
var options = new SafeMigrationRunOptions(
    instanceId: "tenant-7f3d8b1c",
    targetMigrationId: "202608170001_CoreConvergence");

var preflight = await runner.AnalyzePendingMigrationsAsync(context, options, cancellationToken);
if (preflight.Status != SafeMigrationReportStatus.Ready)
{
    throw new InvalidOperationException("Deployment requires a ready preflight.");
}

var targetMigration = preflight.TargetMigrationId
    ?? throw new InvalidOperationException("Preflight did not identify a migration target.");

await context.GetService<IMigrator>().MigrateAsync(targetMigration, cancellationToken);
```

### Hand the blocking findings to a deployment pipeline

The report serializes to JSON, here reduced to the assessments that block the deployment.

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;

var blockingJson = SafeMigrationReportJson.SerializeToUtf8Bytes(
    preflight,
    SafeMigrationReportSelection.BlockingOnly);
```

## Related packages

| Package | Purpose |
| --- | --- |
| [Doka.EntityFrameworkCore.SafeMigrations.MySql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.MySql) | Runs the safe operations on MySQL and MariaDB through `Doka.EntityFrameworkCore.MySql`. |
| [Doka.EntityFrameworkCore.SafeMigrations.PostgreSql](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql) | Runs the safe operations on PostgreSQL through `Npgsql.EntityFrameworkCore.PostgreSQL`. |
| [Doka.EntityFrameworkCore.SafeMigrations.Sqlite](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.Sqlite) | Runs the safe operations on SQLite through `Microsoft.EntityFrameworkCore.Sqlite.Core`. |
| [Doka.EntityFrameworkCore.SafeMigrations.SqlServer](https://www.nuget.org/packages/Doka.EntityFrameworkCore.SafeMigrations.SqlServer) | Runs the safe operations on SQL Server through `Microsoft.EntityFrameworkCore.SqlServer`. |

## Documentation

- [Repository README](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/README.md): the complete description of policies, scaffolding, preflight and the operational contract.
- [Migration authoring paths](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/migration-authoring.md): generated strict, generated legacy-convergence, model-managed data and hand-authored migration source.
- [Deployment and recovery](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/runbooks/deployment-and-recovery.md): preflight, migration, postflight and recovery per instance.
- [Failure codes](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/runbooks/failure-codes.md): the meaning of each stable code in a blocked report or error.
- [Errors and readable reports](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/diagnostics.md): how to read a rejected operation and the text and JSON summaries.
- [Support and qualification](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/support-and-qualification.md): engines, dependency ranges and qualified boundaries.
- [Model-managed-data ownership](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/model-managed-data-ownership.md): independent contexts, migration projects and history tables.
- [Sample project](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/samples/Doka.EntityFrameworkCore.SafeMigrations.Sample/README.md): the runnable source of the examples above.
- [API reference](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/docs/api-reference.md): public inputs, outputs and failure boundaries.

## Feedback and support

- [Issues](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/issues): defects, feature requests and usage questions.
- [SUPPORT.md](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/SUPPORT.md): the channel for each kind of request and what an actionable report contains.

## License

This package is licensed under the MIT License (SPDX identifier `MIT`); see [LICENSE](https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/blob/main/LICENSE).
