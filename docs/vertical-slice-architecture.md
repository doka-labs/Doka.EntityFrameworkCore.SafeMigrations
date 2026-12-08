# Vertical-slice architecture

## Purpose

SafeMigrations uses a hybrid vertical-slice architecture. Public API and
provider package boundaries remain stable, while implementation ownership is
organized by migration capability instead of by technical layer alone.

The architecture has five package-level boundaries:

- `Doka.EntityFrameworkCore.SafeMigrations` owns provider-neutral contracts,
  policy, lifecycle, reports, fingerprints, and feature definitions.
- `Doka.EntityFrameworkCore.SafeMigrations.MySql` owns MySQL and MariaDB
  classification and guarded command generation through the Doka handler SPI.
- `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql` owns PostgreSQL
  classification and guarded command generation through Npgsql composition.
- `Doka.EntityFrameworkCore.SafeMigrations.Sqlite` owns SQLite classification,
  guarded runtime commands, and atomic model-owned rebuild composition through
  the official EF Core provider.
- `Doka.EntityFrameworkCore.SafeMigrations.SqlServer` owns SQL Server catalog
  classification and guarded T-SQL command generation through the official
  EF Core provider.

These boundaries also apply to tests, benchmarks, and package consumers. Core,
MySQL/MariaDB, PostgreSQL, SQLite, and SQL Server have independent projects and restore graphs.
Provider packages may depend on Core, but never on each other. The package-only
qualification restores one consumer per provider package so a combined test
application cannot conceal an accidental cross-provider dependency.

The common feature ownership model contains these slices:

- `Schemas`
- `Tables`
- `Columns`
- `Indexes`
- `Constraints/PrimaryKeys`
- `Constraints/UniqueConstraints`
- `Constraints/CheckConstraints`
- `Constraints/ForeignKeys`
- `ModelManagedData`

The implemented source layout is:

```text
src/Doka.EntityFrameworkCore.SafeMigrations/Features/<slice>/
src/Doka.EntityFrameworkCore.SafeMigrations.MySql/Features/<slice>/
src/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql/Features/<slice>/
src/Doka.EntityFrameworkCore.SafeMigrations.Sqlite/Analysis/
src/Doka.EntityFrameworkCore.SafeMigrations.Sqlite/SqlGeneration/
src/Doka.EntityFrameworkCore.SafeMigrations.SqlServer/Features/<slice>/
src/Doka.EntityFrameworkCore.SafeMigrations.SqlServer/Analysis/
src/Doka.EntityFrameworkCore.SafeMigrations.SqlServer/SqlGeneration/
tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Features/<slice>/
tests/Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests/Integration/Features/<slice>/
tests/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests/Integration/Features/<slice>/
tests/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests/Integration/
tests/Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests/Features/<slice>/
tests/Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests/Integration/
benchmarks/Doka.EntityFrameworkCore.SafeMigrations.Benchmarks/
benchmarks/Doka.EntityFrameworkCore.SafeMigrations.MySql.Benchmarks/
benchmarks/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Benchmarks/
benchmarks/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Benchmarks/
benchmarks/Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Benchmarks/
```

This hybrid layout combines feature-owned partials with provider-specific
analysis and SQL-generation orchestration. SQLite keeps its composition boundary
in `Analysis` and `SqlGeneration`; shared responsibilities do not require a
cosmetic folder mirror. SQL Server additionally keeps cascading-action safety
and the projected dependency graph in `Features/ForeignKeys` and the key-width
check shared by primary keys, unique constraints and foreign keys in
`Features/Constraints/Keys`; neither folder is a core slice.

The MySQL and PostgreSQL test trees additionally contain `Lifecycle` and
`Identifiers`; the core test tree contains `Lifecycle` for provider-neutral
cross-slice contracts. Those areas verify behavior spanning more than one
operation family and do not own product behavior.

Design-time scaffolding is a cross-slice composition concern under Core's
`Scaffolding` folder. It delegates provider-specific model differ and C#
rendering behavior to EF Core, then maps reviewed table/index boundaries,
complete standalone constraint operations, and exactly paired model-managed
data into existing slice entry points. Provider
`buildTransitive` assets own discovery. MySQL and SQL Server add their own
design-time services in `Scaffolding/MySqlSafeMigrationDesignTimeServices.cs`
and `Infrastructure/SqlServerSafeMigrationDesignTimeServices.cs`; PostgreSQL
and SQLite register the core design-time services. Provider column annotation
comparison remains in each provider's `Columns` slice; scaffolding does not
introduce a runtime feature registry.

Excluded-table model-managed-data ownership remains in `Scaffolding` because
it filters provider model differences before any feature slice owns or enriches
the retained operations. The filter consumes only provider-neutral relational
metadata and the immutable configuration snapshot. It does not introduce a
provider-to-provider dependency or a second model-configuration system.

Lossless length repair remains in each provider's `Columns` slice. Core owns
the report, operational-impact, facet-difference, planner, and ordered
projection contracts; adapters independently own catalog proof, grouped value
probes, runtime race guards, and DDL rendering. This keeps common semantics
shared without treating MySQL behavior as PostgreSQL evidence.

## Slice ownership

A feature slice owns all behavior specific to its operation family:

- public immutable definitions and intents;
- `MigrationBuilder` entry points;
- conversion to ordinary EF migration operations;
- contract-fingerprint fields;
- preflight projection behavior;
- provider catalog classification;
- provider runtime-guard and postcondition inputs;
- focused unit and live integration tests.

The following responsibilities remain in the shared kernel because their
semantics span every operation family:

- the sealed operation envelope;
- operation state, policy, action, and total decision planning;
- preflight/runtime/postflight orchestration;
- report and telemetry contracts;
- provider registration and dispatch;
- projected catalog identity and cross-object rename propagation;
- typed SQL-expression roles and opaque-expression provenance;
- common catalog-query limits, identifier, literal, and command-plan
  primitives.

## Dependency direction

The allowed dependency direction is:

```text
provider feature slice -> provider kernel -> core feature slice -> core kernel
```

Core must not reference any provider. Provider feature slices may use their
own provider kernel and the corresponding core feature contracts. A feature
slice must not register services, open connections, write migration history,
or select policy independently; those responsibilities belong to the shared
lifecycle.

## Dispatcher rule

Closed dispatchers may enumerate all operation kinds so the compiler and tests
can prove exhaustive coverage. A dispatcher may validate input and route to a
slice, but it must not contain feature-specific comparison, SQL, mutation, or
repair rules.

Public types retain the existing
`Doka.EntityFrameworkCore.SafeMigrations[.Provider]` namespaces. Folder layout
is an ownership boundary and does not create an API namespace migration.

## Maintainability constraints

- Adding an operation kind requires one matching core slice and matching
  provider implementations or an explicit fail-closed unsupported outcome.
- Provider implementations mirror the core slice names.
- Shared helpers are promoted only when at least two slices use the same
  semantics, not merely similar syntax.
- Feature behavior is tested in the corresponding slice; cross-slice lifecycle
  tests remain in a dedicated lifecycle test area.
- No slice may bypass the common decision planner or provider registration.
- No source-generated or reflection-based feature discovery is used for the
  closed operation set.

## Verification

Performance evidence is described in
[Support and qualification](support-and-qualification.md#performance-evidence);
the required behavioral coverage is described in
[Required behavioral coverage](support-and-qualification.md#required-behavioral-coverage).

MSBuild project references are the executable package boundary. The Release
build and package-only consumer tests reject missing or provider-crossing
dependencies. Slice ownership remains visible in the directory structure and
focused test projects without a second text parser for C# or project files.

The repository uses MSBuild folder scoping deliberately. The root
`Directory.Build.props` contains the target framework and the repository-wide
compiler, audit, lockfile, artifact, and project-default settings. `src`,
`tests`, `benchmarks`, `samples`, and `eng` import that root and add only their
role-specific defaults. Provider dependencies remain in the corresponding
project files so Rider and command-line reviews expose the same graph.

Primary references:

- [Customize the build by folder](https://learn.microsoft.com/en-us/visualstudio/msbuild/customize-by-directory)
- [MSBuild extensibility hooks](https://learn.microsoft.com/en-us/visualstudio/msbuild/customize-your-build)
- [NuGet Central Package Management](https://learn.microsoft.com/en-us/nuget/consume-packages/central-package-management)
- [Select assemblies referenced by projects](https://learn.microsoft.com/en-us/nuget/create-packages/select-assemblies-referenced-by-projects)
