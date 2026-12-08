# Scaffold safe migrations

How the EF Core tools generate safe operations, how to select the scaffolding mode, and how model-managed data and migration ownership are generated. [Migration authoring paths](../migration-authoring.md) describes how to review the generated source.

## Enable design-time integration

SafeMigrations integrates with EF Core's design-time service pipeline. With a
direct `Microsoft.EntityFrameworkCore.Design` reference, used by `dotnet ef`
and by the Package Manager Console together with
`Microsoft.EntityFrameworkCore.Tools`, migration scaffolding writes safe table
and index calls. From EF Core 11 on, the Tools package no longer brings Design.
Do not copy a generated `CreateTable` body into `ExpectedTableDefinition` by
hand.
Every generated migration explicitly imports
`Doka.EntityFrameworkCore.SafeMigrations`; no application global using is
required for its extension methods or policy types.

A runtime-only project may reference a SafeMigrations provider without either
design-time package. It builds without a design-service attribute or warning;
EF's tooling rejects scaffolding until a supported design-time package is added.

A generator that references the SafeMigrations provider source project directly
does not receive NuGet `buildTransitive` assets. Register the provider-owned
design-time services explicitly in that generator's `Properties/AssemblyInfo.cs`:

```csharp
using Microsoft.EntityFrameworkCore.Design;

[assembly: DesignTimeServicesReference(
    "Doka.EntityFrameworkCore.SafeMigrations.MySql.MySqlSafeMigrationDesignTimeServices, "
    + "Doka.EntityFrameworkCore.SafeMigrations.MySql",
    "Doka.EntityFrameworkCore.MySql")]
```

This source-development registration is not required for an ordinary package
consumer. Do not implement a second migrations code generator.

EF Core reads referenced design-time services from both the migration target
assembly and the startup assembly. Keep the provider package's `buildTransitive`
assets enabled on every path that supplies it to those projects. SafeMigrations
also places an internal guard at the start of every non-empty model difference.
Its generator consumes that guard before provider code generation. If the
design-time assets are missing, excluded, or stale, EF Core's ordinary generator
rejects `SafeMigrationDesignTimeServicesRequiredOperation` before it can write a
normal `CreateTable` migration. Remove any partial output, restore, rebuild the
target and startup projects, and rerun the command; do not accept the ordinary
migration. SafeMigrations consumes the same marker without generating SQL or
changing the database when EF Core reuses the decorated runtime model differ
for migration-history DDL.

## Configure the scaffolding mode

`SafeMigrationScaffoldingMode` is the design-time switch used by every provider
registrations:

| Value | Selection | Generated table behavior | Generated rollback |
| --- | --- | --- | --- |
| `Strict` | Default; use for normal migrations | `CreateTableIfNotExists` requires an existing table to match the complete generated definition | `DropTableIfExists` |
| `LegacyConvergence` | Select only while scaffolding a reviewed legacy baseline | `ConvergeTableFromModel` adds missing table children; its source-frozen policy rejects drift by default or repairs the documented safe allowlist | Entire `Down` body throws before DDL |

The no-argument registration selects `Strict`:

```csharp
options.UseMySqlSafeMigrations();
// or: options.UsePostgreSqlSafeMigrations();
// or: options.UseSqliteSafeMigrations();
// or: options.UseSqlServerSafeMigrations();
```

This is equivalent to the explicit MySQL/MariaDB configuration:

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;

options.UseMySqlSafeMigrations(safeMigrations =>
{
    safeMigrations.UseScaffoldingMode(SafeMigrationScaffoldingMode.Strict);
});
```

PostgreSQL uses the same options contract:

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;

options.UsePostgreSqlSafeMigrations(safeMigrations =>
{
    safeMigrations.UseScaffoldingMode(SafeMigrationScaffoldingMode.Strict);
});
```

SQLite uses the same options contract:

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;

options.UseSqliteSafeMigrations(safeMigrations =>
{
    safeMigrations.UseScaffoldingMode(SafeMigrationScaffoldingMode.Strict);
});
```

SQL Server uses the same options contract:

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;

options.UseSqlServerSafeMigrations(safeMigrations =>
{
    safeMigrations.UseScaffoldingMode(SafeMigrationScaffoldingMode.Strict);
});
```

For each migration that deliberately adopts heterogeneous legacy
installations, select the mode and policy before scaffolding. Omit
`UseLegacyConvergencePolicy` to retain the fail-closed
`ThrowIfDifferent` default:

```csharp
options.UseMySqlSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(
            SafeMigrationPolicy.RepairIfSafe);
});
```

or:

```csharp
options.UsePostgreSqlSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(
            SafeMigrationPolicy.RepairIfSafe);
});
```

The SQLite and SQL Server registrations take the same callback:

```csharp
options.UseSqliteSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(
            SafeMigrationPolicy.RepairIfSafe);
});

options.UseSqlServerSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(
            SafeMigrationPolicy.RepairIfSafe);
});
```

Then create and review the migration normally:

```bash
dotnet ef migrations add CoreLegacyConvergence
```

Expected: `Done.` and a new migration file whose `Up` calls
`ConvergeTableFromModel`.

Before selecting a mode, review the complete
[migration authoring guide](../migration-authoring.md). It shows the actual
generated `CreateTableIfNotExists` and `ConvergeTableFromModel` source as well
as the supported hand-authored `ExpectedTableDefinition` plus `ConvergeTable`
form, including their different rollback behavior.

The generated `Up` method uses `ConvergeTableFromModel` plus safe index helpers
and writes the selected policy as an explicit named argument. Its `Down` method
throws before DDL because SafeMigrations cannot know which objects predated that
migration. After the legacy baseline sequence has been scaffolded, return
registration to the no-argument strict default for newly created tables. The
selected behavior is frozen in each generated C# migration; changing either
option never reinterprets an existing migration.

The configure callback is available on the canonical-context overloads too:

```csharp
options.UseMySqlSafeMigrations<ApplicationDbContext>(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe);
});

options.UsePostgreSqlSafeMigrations<ApplicationDbContext>(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe);
});

options.UseSqliteSafeMigrations<ApplicationDbContext>(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe);
});

options.UseSqlServerSafeMigrations<ApplicationDbContext>(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe);
});
```

An application that composes a custom PostgreSQL, SQLite or SQL Server
baseline generator can select the mode on that overload as well:

```csharp
options.UsePostgreSqlSafeMigrations<CustomNpgsqlMigrationsSqlGenerator, ApplicationDbContext>(
    safeMigrations =>
    {
        safeMigrations
            .UseScaffoldingMode(
                SafeMigrationScaffoldingMode.LegacyConvergence)
            .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe);
    });
```

`UseScaffoldingMode` and `UseLegacyConvergencePolicy` configure generated source
only. They do not change how an already generated migration executes and are
not runtime switches for existing migration files. The policy accepts only
`ThrowIfDifferent` and `RepairIfSafe`; `ExistenceOnly`, undefined enum values,
and a non-default legacy policy without `LegacyConvergence` fail during options
configuration.

Automatic rewriting covers scaffolded schema ensure/drop, table
create/drop/rename, column add/alter/drop/rename, index create/drop/rename,
standalone primary-key, unique, check, and foreign-key adds and drops, plus data
changes derived from `HasData`. Add and alter columns use generated callbacks
that retain the complete provider operation and its annotations before sealing
the SafeMigrations definition. Constraint adds freeze `ThrowIfDifferent`;
constraint drops make only absence idempotent. Unsupported operation
annotations, an implicit foreign-key principal-column list, or check SQL
outside the structured grammar stops scaffolding rather than losing semantics.
Model-managed inserts, updates, and deletes become source-frozen
SafeMigrations operations.

Existing migration source remains unchanged by this feature. SafeMigrations
analyzes and guards only its own operations;
every ordinary EF operation is handed to the provider unchanged and listed in
the report as not analyzed, which invalidates the projected proofs that depend
on it. Nothing reinterprets a published migration after the fact. Source that
SafeMigrations cannot model is prevented where it is created, at scaffolding
time.

SafeMigrations does not rewrite pending or replayed historical operations,
including raw SQL, `HasData` data operations, and sequences. They continue
through the configured provider's runtime generator. Only migrations
scaffolded after the upgrade use the new safe builder calls.

Provider identity annotations on scaffolded columns are captured immutably and
participate in fingerprints, live-catalog comparison, and final DDL. This
preserves MySQL/MariaDB `AUTO_INCREMENT` and PostgreSQL identity semantics.
Doka's `ClientGuid` strategy is retained for replay and hashing but compared as
non-`AUTO_INCREMENT` catalog state because it generates values in the client,
not in the database. HiLo, storage-format, unknown column, and unsupported
operation-level annotations remain `Unsupported` before target DDL instead of
being ignored.

For MySQL and MariaDB, the scaffolder also projects Doka's typed index-prefix
metadata into explicit `*WithPrefixesIfNotExistsFromModel` calls. A zero entry
means the complete key; a positive entry limits that key to the declared number
of characters or bytes according to the engine contract. No provider annotation
is left on the outer SafeMigrations operation. The complete generated source is
shown in the [migration authoring guide](../migration-authoring.md).

The `*FromModel` helpers are public because generated migrations must compile
against a stable package API. They are scaffolder targets, not required
hand-written boilerplate. For a manually authored index contract, use
`CreateIndexIfNotExists` or `EnsureIndex` instead.

## Generate model-managed data from `HasData`

Keep model-managed rows in the normal EF model:

```csharp
modelBuilder.Entity<Role>().HasData(
    new Role
    {
        Id = 1,
        Name = "Administrator",
    });
```

With either SafeMigrations scaffolding mode enabled, the next ordinary
`dotnet ef migrations add` command replaces EF's generated model-managed
`InsertData`, `UpdateData`, and `DeleteData` calls with
`EnsureModelManagedDataFromModel`, `UpdateModelManagedDataFromModel`, and
`DeleteModelManagedDataFromModel`. No second definition and no manual migration
rewrite are required.

For an initial migration, preflight projects an accepted table creation before
its generated model-managed ensure. The empty-schema deployment is therefore
ready without treating an existing or otherwise unknown table as empty.

An ensure inserts only an absent primary-key row and treats an equal row as a
no-op. An update or delete proceeds only while the complete source-frozen row
still matches; otherwise it rejects rather than overwriting external changes.
Delete also rejects unmodeled dependent-row effects. Every mutation verifies
its target postcondition, and a second successful execution is a no-op.
Captured values retain their CLR type and store type through provider
conversion, so converter-backed Guid formats, enums, and `char(1)` values use
the same relational mapping contract during preflight and guarded execution.

The generated source contains the values by design. Model snapshots and SQL
scripts already contain the same model-managed data. Do not place secrets,
environment-specific values, mutable operational data, temporary test data, or
large datasets in `HasData`; use EF Core `UseSeeding`/`UseAsyncSeeding` or an application-owned
bootstrap workflow for those cases. Existing migration files are immutable:
remove and re-scaffold an unapplied raw-data migration after upgrading, but
correct an already applied migration only through a new forward migration.

See [Model-managed data authoring](../migration-authoring.md#model-managed-data-from-hasdata)
for the generated ensure, update, and delete source and conflict behavior.

## Separate application and extended migration ownership

A derived `ExtendedApplicationDbContext` can retain shared application entities
for runtime queries and relationships while `ApplicationDbContext` owns their
tables. Mark those tables as excluded from migrations, then opt in once on the
extended context:

```csharp
options.UseMySqlSafeMigrations(safeMigrations =>
{
    safeMigrations.ExcludeModelManagedDataForExcludedTables();
});
```

Every adapter registration exposes the same option. It suppresses only newly
calculated EF model-managed insert, update, and delete differences for exact
relational tables that the relevant source or target model excludes from
migrations. It does not remove entities from the runtime model, reinterpret an
existing migration, or infer ownership from inheritance or naming. The default
remains fail-closed. Design-time and runtime configuration must agree.

See [Model-managed-data ownership](../model-managed-data-ownership.md) for the
independent context, migration project, snapshot, assembly, history-table, and
EF CLI contract.
