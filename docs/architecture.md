# Architecture

## System context

```mermaid
flowchart LR
  accTitle: System context
  accDescr: The shipped packages and the registry packages each takes directly.
  pkg_Doka_EntityFrameworkCore_SafeMigrations["Doka.EntityFrameworkCore.SafeMigrations"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql["Doka.EntityFrameworkCore.SafeMigrations.MySql"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql["Doka.EntityFrameworkCore.SafeMigrations.PostgreSql"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer["Doka.EntityFrameworkCore.SafeMigrations.SqlServer"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite["Doka.EntityFrameworkCore.SafeMigrations.Sqlite"]
  reg_Doka_EntityFrameworkCore_MySql(["Doka.EntityFrameworkCore.MySql"])
  reg_Microsoft_Data_SqlClient(["Microsoft.Data.SqlClient"])
  reg_Microsoft_EntityFrameworkCore_Design(["Microsoft.EntityFrameworkCore.Design"])
  reg_Microsoft_EntityFrameworkCore_Relational(["Microsoft.EntityFrameworkCore.Relational"])
  reg_Microsoft_EntityFrameworkCore_SqlServer(["Microsoft.EntityFrameworkCore.SqlServer"])
  reg_Microsoft_EntityFrameworkCore_Sqlite_Core(["Microsoft.EntityFrameworkCore.Sqlite.Core"])
  reg_Microsoft_Extensions_DependencyInjection_Abstractions(["Microsoft.Extensions.DependencyInjection.Abstractions"])
  reg_MySqlConnector(["MySqlConnector"])
  reg_Npgsql_EntityFrameworkCore_PostgreSQL(["Npgsql.EntityFrameworkCore.PostgreSQL"])
  reg_System_Security_Cryptography_Pkcs(["System.Security.Cryptography.Pkcs"])
  pkg_Doka_EntityFrameworkCore_SafeMigrations --> reg_Microsoft_EntityFrameworkCore_Design
  pkg_Doka_EntityFrameworkCore_SafeMigrations --> reg_Microsoft_EntityFrameworkCore_Relational
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql --> reg_Doka_EntityFrameworkCore_MySql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql --> reg_Microsoft_EntityFrameworkCore_Design
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql --> reg_Microsoft_Extensions_DependencyInjection_Abstractions
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql --> reg_MySqlConnector
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql --> reg_Microsoft_Extensions_DependencyInjection_Abstractions
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql --> reg_Npgsql_EntityFrameworkCore_PostgreSQL
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer --> reg_Microsoft_Data_SqlClient
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer --> reg_Microsoft_EntityFrameworkCore_Design
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer --> reg_Microsoft_EntityFrameworkCore_SqlServer
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer --> reg_Microsoft_Extensions_DependencyInjection_Abstractions
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer --> reg_System_Security_Cryptography_Pkcs
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite --> reg_Microsoft_EntityFrameworkCore_Sqlite_Core
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite --> reg_Microsoft_Extensions_DependencyInjection_Abstractions
```

The packages are libraries inside the process of an application or of the EF
Core tools. EF Core owns the model, the migrations pipeline, the migration
history and the design-time tools. The relational provider owns the wire
protocol and the SQL of ordinary migration operations. SafeMigrations owns the
safe migration operations: what a migration expects, how the live database is
classified against it, and the guarded commands that converge the database.

## Shipped packages

| Package | Responsibility |
| --- | --- |
| `Doka.EntityFrameworkCore.SafeMigrations` | The provider-neutral core: the safe operation envelope and its intents, the `MigrationBuilder` entry points, expected definitions, policy and decision planning, the runner with its reports and fingerprints, and the design-time services that scaffold safe operations. |
| `Doka.EntityFrameworkCore.SafeMigrations.MySql` | The MySQL and MariaDB adapter: catalog classification and guarded command generation through the migration-operation handler interface of `Doka.EntityFrameworkCore.MySql`. |
| `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql` | The PostgreSQL adapter: catalog classification and guarded command generation composed around the migrations generator of `Npgsql.EntityFrameworkCore.PostgreSQL`. |
| `Doka.EntityFrameworkCore.SafeMigrations.Sqlite` | The SQLite adapter: catalog classification, guarded runtime commands and atomic rebuilds of model-owned tables composed around the migrations generator of `Microsoft.EntityFrameworkCore.Sqlite`. |
| `Doka.EntityFrameworkCore.SafeMigrations.SqlServer` | The SQL Server adapter: catalog classification and guarded T-SQL composed around the migrations generator of `Microsoft.EntityFrameworkCore.SqlServer`. |

## Runtime composition

An application registers exactly one adapter on its context options, for
example `UseMySqlSafeMigrations()`. The registration adds an options extension
to EF Core's context options; EF Core creates the services of the adapter in
its internal service provider with the lifetime of the context's services. No
adapter keeps a process-wide lock or a mutable static cache.

A safe operation is a `SafeMigrationOperation`, a sealed migration operation
that carries one typed intent, the expected definition and the policy. It is
never an annotation on an ordinary EF Core operation, so a provider without
the matching adapter rejects it instead of running it as plain DDL.

All instances of an application share one canonical context, one migrations
assembly and one history table. The registration replaces the scoped
migrations assembly service so that a derived runtime context finds the
migrations of the canonical context and is checked against its model snapshot.

The adapter never owns the connection. It validates the connection of the
context before it reads the history or the catalog, and it uses the
transaction and the migration lock of the provider.

## Scaffolding flow

```mermaid
sequenceDiagram
    accTitle: Scaffolding flow
    accDescr: How the EF Core tools turn a model difference into a migration that calls safe operations.
    participant Tools as EF Core tools
    participant Design as Design-time services
    participant Provider as Provider model differ
    participant Scaffolder as Safe migration scaffolder
    Tools->>Design: load the services named by the assembly attribute
    Tools->>Provider: compare the model with the snapshot
    Provider-->>Scaffolder: ordinary migration operations
    Scaffolder-->>Tools: safe operations and their C# source
```

1. The adapter package adds a `DesignTimeServicesReference` attribute to the
   consuming assembly when the project references an EF Core design-time
   package.
2. The EF Core tools load the design-time services the attribute names.
3. The model differ of the provider produces the ordinary operations for the
   difference between the model and the snapshot.
4. The scaffolder maps table, index, constraint and model-managed data
   operations to safe operations and stops before it writes source for an
   operation it cannot model.
5. EF Core's C# generator writes the migration with the safe
   `MigrationBuilder` calls.

### Typed object groups

The [extension contract](migration-authoring.md#typed-extension-groups) separates
consumer-owned definitions and evidence from core decisions. The scaffolder binds
a revision to each typed operation. The runner retains the original stream positions
and treats applied group effects as opaque to subsequent built-in assessments.
The core checks the live catalog on the migration connection and runs a single
ordered group with the provider's command builder. PostgreSQL, SQLite and SQL
Server preserve EF's transaction. SQLite invalidates cached catalog evidence
at the group boundary. SQL Server checks session quarantine even for commands
generated earlier. MySQL and MariaDB suppress the transaction for implicitly
committing DDL. Each adapter retains its native handling of adjacent operations.

## Migration flow

```mermaid
sequenceDiagram
    accTitle: Migration flow
    accDescr: How a safe operation becomes guarded commands when a migration is applied.
    participant Migrator as EF Core migrator
    participant Generator as Provider migrations generator
    participant Adapter as SafeMigrations adapter
    participant Database
    Migrator->>Generator: generate commands for the operations
    Generator->>Adapter: safe operation
    Adapter-->>Generator: guarded commands
    Migrator->>Database: execute the commands
    Database-->>Migrator: result, then the history row
```

1. The migrator asks the migrations generator of the provider for the commands
   of a migration.
2. The generator handles ordinary operations itself and hands each safe
   operation to the adapter.
3. The adapter renders commands that classify the live object, apply the
   decision of the planner for the policy of the operation and verify the
   postcondition.
4. The migrator executes the commands and writes the history row after the
   last command of the migration succeeded.

## Analysis flow

```mermaid
sequenceDiagram
    accTitle: Analysis flow
    accDescr: How the runner classifies pending safe operations without changing the database.
    participant Caller
    participant Runner as ISafeMigrationRunner
    participant Analyzer as Provider analyzer
    participant Planner as Decision planner
    participant Database
    Caller->>Runner: AnalyzeAsync or VerifyAsync
    Runner->>Analyzer: ordered safe operations
    Analyzer->>Database: bounded catalog queries
    Database-->>Analyzer: observed state
    Analyzer->>Planner: state and policy
    Planner-->>Runner: action per operation
    Runner-->>Caller: report with fingerprints
```

1. A caller passes a context and the operations to analyze, or lets the runner
   resolve the pending migrations.
2. The runner validates the context and reads the identity of the server.
3. The analyzer of the adapter reads the catalog in bounded, parameterized
   queries and reports the observed state of each operation.
4. The planner decides the action for each state and policy without any I/O.
5. The runner returns a report with one assessment per operation, the
   unexpected objects it found and the fingerprints of the model and of the
   operation contract. `VerifyAsync` reports in addition whether each
   postcondition holds.

## Cross-cutting boundaries

### Security and privacy

Reports and telemetry carry bounded names and classifications, never row
values; see [Security design](security/security-design.md).

### Diagnostics

Every rejection has a stable code and names the affected object; see
[Diagnostics](diagnostics.md).

### Trimming and deployment

Safe operations run through `IMigrator`, the EF Core tools, migration scripts
and migration bundles; which path each adapter supports is stated in
[Support and qualification](support-and-qualification.md).

## Verification architecture

Each shipped project has one test project. The core tests need no database;
the adapter tests run against real servers that the tests start in
containers, and against SQLite in the process. A sixth test project builds
consumers against the packed packages.

### Source responsibilities

#### Doka.EntityFrameworkCore.SafeMigrations

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.SafeMigrations
  accDescr: The areas of Doka.EntityFrameworkCore.SafeMigrations and which area depends on which.
  area__root_["(root)"]
  area_Abstractions["Abstractions"]
  area_Analysis["Analysis"]
  area_Diagnostics["Diagnostics"]
  area_Expressions["Expressions"]
  area_Extensions["Extensions"]
  area_Features["Features"]
  area_Infrastructure["Infrastructure"]
  area_Internal["Internal"]
  area_Operations["Operations"]
  area_Planning["Planning"]
  area_Properties["Properties"]
  area_Scaffolding["Scaffolding"]
  area_Analysis --> area_Abstractions
  area_Analysis --> area_Diagnostics
  area_Analysis --> area_Expressions
  area_Analysis --> area_Features
  area_Analysis --> area_Internal
  area_Analysis --> area_Operations
  area_Analysis --> area_Planning
  area_Diagnostics --> area_Abstractions
  area_Diagnostics --> area_Analysis
  area_Diagnostics --> area_Features
  area_Diagnostics --> area_Operations
  area_Diagnostics --> area_Planning
  area_Expressions --> area_Features
  area_Expressions --> area_Internal
  area_Expressions --> area_Operations
  area_Extensions --> area_Abstractions
  area_Extensions --> area_Operations
  area_Features --> area_Abstractions
  area_Features --> area_Analysis
  area_Features --> area_Expressions
  area_Features --> area_Extensions
  area_Features --> area_Internal
  area_Features --> area_Operations
  area_Infrastructure --> area_Diagnostics
  area_Internal --> area_Analysis
  area_Internal --> area_Expressions
  area_Internal --> area_Features
  area_Internal --> area_Operations
  area_Operations --> area_Abstractions
  area_Operations --> area_Analysis
  area_Operations --> area_Diagnostics
  area_Operations --> area_Features
  area_Operations --> area_Internal
  area_Operations --> area_Scaffolding
  area_Planning --> area_Abstractions
  area_Scaffolding --> area_Abstractions
  area_Scaffolding --> area_Diagnostics
  area_Scaffolding --> area_Expressions
  area_Scaffolding --> area_Features
  area_Scaffolding --> area_Internal
  area_Scaffolding --> area_Operations
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Abstractions` | - |
| `Analysis` | `Abstractions`, `Diagnostics`, `Expressions`, `Features`, `Internal`, `Operations`, `Planning` |
| `Diagnostics` | `Abstractions`, `Analysis`, `Features`, `Operations`, `Planning` |
| `Expressions` | `Features`, `Internal`, `Operations` |
| `Extensions` | `Abstractions`, `Operations` |
| `Features` | `Abstractions`, `Analysis`, `Expressions`, `Extensions`, `Internal`, `Operations` |
| `Infrastructure` | `Diagnostics` |
| `Internal` | `Analysis`, `Expressions`, `Features`, `Operations` |
| `Operations` | `Abstractions`, `Analysis`, `Diagnostics`, `Features`, `Internal`, `Scaffolding` |
| `Planning` | `Abstractions` |
| `Properties` | - |
| `Scaffolding` | `Abstractions`, `Diagnostics`, `Expressions`, `Features`, `Internal`, `Operations` |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Abstractions` | - |
| `Analysis` | [D-002](decisions/D-002-explicit-convergence-contract.md), [D-004](decisions/D-004-analysis-and-execution-lifecycle.md), [D-005](decisions/D-005-bounded-evidence-and-privacy.md), [D-011](decisions/D-011-lossless-column-repair-and-actionable-diagnostics.md), [D-012](decisions/D-012-self-describing-report-views.md), [D-016](decisions/D-016-actionable-diagnostics-and-operation-identity.md), [D-017](decisions/D-017-generated-expression-and-dependency-contracts.md) |
| `Diagnostics` | [D-005](decisions/D-005-bounded-evidence-and-privacy.md) |
| `Expressions` | - |
| `Extensions` | - |
| `Features` | [D-002](decisions/D-002-explicit-convergence-contract.md), [D-008](decisions/D-008-automatic-safe-migration-scaffolding.md), [D-011](decisions/D-011-lossless-column-repair-and-actionable-diagnostics.md), [D-019](decisions/D-019-explicit-table-storage-contracts.md) |
| `Infrastructure` | [D-002](decisions/D-002-explicit-convergence-contract.md) |
| `Internal` | - |
| `Operations` | [D-022](decisions/D-022-typed-extension-groups.md) |
| `Planning` | [D-002](decisions/D-002-explicit-convergence-contract.md) |
| `Properties` | - |
| `Scaffolding` | [D-008](decisions/D-008-automatic-safe-migration-scaffolding.md), [D-009](decisions/D-009-model-managed-data-convergence.md), [D-010](decisions/D-010-excluded-table-model-managed-data-ownership.md) |

#### Doka.EntityFrameworkCore.SafeMigrations.MySql

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.SafeMigrations.MySql
  accDescr: The areas of Doka.EntityFrameworkCore.SafeMigrations.MySql and which area depends on which.
  area__root_["(root)"]
  area_Analysis["Analysis"]
  area_Extensions["Extensions"]
  area_Features["Features"]
  area_Infrastructure["Infrastructure"]
  area_Properties["Properties"]
  area_Scaffolding["Scaffolding"]
  area_SqlGeneration["SqlGeneration"]
  area_Analysis --> area_Features
  area_Analysis --> area_Infrastructure
  area_Analysis --> area_SqlGeneration
  area_Extensions --> area_Analysis
  area_Extensions --> area_Features
  area_Extensions --> area_Infrastructure
  area_Extensions --> area_SqlGeneration
  area_Features --> area_Analysis
  area_Features --> area_SqlGeneration
  area_Infrastructure --> area_Extensions
  area_Scaffolding --> area_Analysis
  area_SqlGeneration --> area_Analysis
  area_SqlGeneration --> area_Features
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Analysis` | `Features`, `Infrastructure`, `SqlGeneration` |
| `Extensions` | `Analysis`, `Features`, `Infrastructure`, `SqlGeneration` |
| `Features` | `Analysis`, `SqlGeneration` |
| `Infrastructure` | `Extensions` |
| `Properties` | - |
| `Scaffolding` | `Analysis` |
| `SqlGeneration` | `Analysis`, `Features` |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Analysis` | [D-003](decisions/D-003-public-provider-integration.md), [D-004](decisions/D-004-analysis-and-execution-lifecycle.md), [D-014](decisions/D-014-mariadb-catalog-snapshot-for-batched-classification.md), [D-015](decisions/D-015-owned-atomic-required-column-additions.md), [D-019](decisions/D-019-explicit-table-storage-contracts.md) |
| `Extensions` | [D-003](decisions/D-003-public-provider-integration.md) |
| `Features` | [D-003](decisions/D-003-public-provider-integration.md), [D-011](decisions/D-011-lossless-column-repair-and-actionable-diagnostics.md), [D-015](decisions/D-015-owned-atomic-required-column-additions.md), [D-019](decisions/D-019-explicit-table-storage-contracts.md) |
| `Infrastructure` | - |
| `Properties` | - |
| `Scaffolding` | [D-003](decisions/D-003-public-provider-integration.md), [D-008](decisions/D-008-automatic-safe-migration-scaffolding.md) |
| `SqlGeneration` | [D-003](decisions/D-003-public-provider-integration.md), [D-015](decisions/D-015-owned-atomic-required-column-additions.md) |

#### Doka.EntityFrameworkCore.SafeMigrations.PostgreSql

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.SafeMigrations.PostgreSql
  accDescr: The areas of Doka.EntityFrameworkCore.SafeMigrations.PostgreSql and which area depends on which.
  area__root_["(root)"]
  area_Analysis["Analysis"]
  area_Extensions["Extensions"]
  area_Features["Features"]
  area_Infrastructure["Infrastructure"]
  area_Properties["Properties"]
  area_SqlGeneration["SqlGeneration"]
  area_Analysis --> area_Features
  area_Analysis --> area_SqlGeneration
  area_Extensions --> area_Analysis
  area_Extensions --> area_Features
  area_Extensions --> area_Infrastructure
  area_Extensions --> area_SqlGeneration
  area_Features --> area_Analysis
  area_Features --> area_SqlGeneration
  area_Infrastructure --> area_Extensions
  area_SqlGeneration --> area_Analysis
  area_SqlGeneration --> area_Features
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Analysis` | `Features`, `SqlGeneration` |
| `Extensions` | `Analysis`, `Features`, `Infrastructure`, `SqlGeneration` |
| `Features` | `Analysis`, `SqlGeneration` |
| `Infrastructure` | `Extensions` |
| `Properties` | - |
| `SqlGeneration` | `Analysis`, `Features` |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Analysis` | [D-004](decisions/D-004-analysis-and-execution-lifecycle.md), [D-011](decisions/D-011-lossless-column-repair-and-actionable-diagnostics.md) |
| `Extensions` | [D-003](decisions/D-003-public-provider-integration.md) |
| `Features` | [D-011](decisions/D-011-lossless-column-repair-and-actionable-diagnostics.md) |
| `Infrastructure` | - |
| `Properties` | - |
| `SqlGeneration` | [D-003](decisions/D-003-public-provider-integration.md) |

#### Doka.EntityFrameworkCore.SafeMigrations.Sqlite

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.SafeMigrations.Sqlite
  accDescr: The areas of Doka.EntityFrameworkCore.SafeMigrations.Sqlite and which area depends on which.
  area__root_["(root)"]
  area_Analysis["Analysis"]
  area_Extensions["Extensions"]
  area_Infrastructure["Infrastructure"]
  area_Properties["Properties"]
  area_SqlGeneration["SqlGeneration"]
  area_Analysis --> area_Infrastructure
  area_Analysis --> area_SqlGeneration
  area_Extensions --> area_Analysis
  area_Extensions --> area_Infrastructure
  area_Extensions --> area_SqlGeneration
  area_Infrastructure --> area_Extensions
  area_SqlGeneration --> area_Analysis
  area_SqlGeneration --> area_Infrastructure
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Analysis` | `Infrastructure`, `SqlGeneration` |
| `Extensions` | `Analysis`, `Infrastructure`, `SqlGeneration` |
| `Infrastructure` | `Extensions` |
| `Properties` | - |
| `SqlGeneration` | `Analysis`, `Infrastructure` |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Analysis` | [D-004](decisions/D-004-analysis-and-execution-lifecycle.md), [D-005](decisions/D-005-bounded-evidence-and-privacy.md), [D-009](decisions/D-009-model-managed-data-convergence.md), [D-011](decisions/D-011-lossless-column-repair-and-actionable-diagnostics.md), [D-013](decisions/D-013-sqlite-provider-and-atomic-rebuilds.md), [D-020](decisions/D-020-atomic-retiring-table-foreign-keys.md) |
| `Extensions` | [D-003](decisions/D-003-public-provider-integration.md) |
| `Infrastructure` | - |
| `Properties` | - |
| `SqlGeneration` | [D-003](decisions/D-003-public-provider-integration.md), [D-009](decisions/D-009-model-managed-data-convergence.md), [D-013](decisions/D-013-sqlite-provider-and-atomic-rebuilds.md), [D-020](decisions/D-020-atomic-retiring-table-foreign-keys.md) |

#### Doka.EntityFrameworkCore.SafeMigrations.SqlServer

```mermaid
flowchart LR
  accTitle: Areas of Doka.EntityFrameworkCore.SafeMigrations.SqlServer
  accDescr: The areas of Doka.EntityFrameworkCore.SafeMigrations.SqlServer and which area depends on which.
  area__root_["(root)"]
  area_Analysis["Analysis"]
  area_Extensions["Extensions"]
  area_Features["Features"]
  area_Infrastructure["Infrastructure"]
  area_Properties["Properties"]
  area_SqlGeneration["SqlGeneration"]
  area_Analysis --> area_Features
  area_Analysis --> area_SqlGeneration
  area_Extensions --> area_Analysis
  area_Extensions --> area_Infrastructure
  area_Extensions --> area_SqlGeneration
  area_Features --> area_Analysis
  area_Features --> area_SqlGeneration
  area_Infrastructure --> area_Extensions
  area_SqlGeneration --> area_Analysis
  area_SqlGeneration --> area_Features
```

| Area | Uses |
| --- | --- |
| `(root)` | - |
| `Analysis` | `Features`, `SqlGeneration` |
| `Extensions` | `Analysis`, `Infrastructure`, `SqlGeneration` |
| `Features` | `Analysis`, `SqlGeneration` |
| `Infrastructure` | `Extensions` |
| `Properties` | - |
| `SqlGeneration` | `Analysis`, `Features` |

| Area | Decisions |
| --- | --- |
| `(root)` | - |
| `Analysis` | - |
| `Extensions` | - |
| `Features` | [D-011](decisions/D-011-lossless-column-repair-and-actionable-diagnostics.md) |
| `Infrastructure` | - |
| `Properties` | - |
| `SqlGeneration` | [D-003](decisions/D-003-public-provider-integration.md) |

### Test responsibilities and fixture ownership

```mermaid
flowchart LR
  accTitle: Verification
  accDescr: The packages that verify shipped packages, and the shipped packages their code depends on.
  pkg_Doka_EntityFrameworkCore_SafeMigrations["Doka.EntityFrameworkCore.SafeMigrations"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Benchmarks["Doka.EntityFrameworkCore.SafeMigrations.Benchmarks"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_EfOwnership_Core["Doka.EntityFrameworkCore.SafeMigrations.EfOwnership.Core"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_EfOwnership_Custom["Doka.EntityFrameworkCore.SafeMigrations.EfOwnership.Custom"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql["Doka.EntityFrameworkCore.SafeMigrations.MySql"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_Benchmarks["Doka.EntityFrameworkCore.SafeMigrations.MySql.Benchmarks"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_PackageConsumer["Doka.EntityFrameworkCore.SafeMigrations.MySql.PackageConsumer"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_SplitGenerator["Doka.EntityFrameworkCore.SafeMigrations.MySql.SplitGenerator"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_SplitTarget["Doka.EntityFrameworkCore.SafeMigrations.MySql.SplitTarget"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_Tests["Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PackageConsumer_Tests["Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql["Doka.EntityFrameworkCore.SafeMigrations.PostgreSql"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql_Benchmarks["Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Benchmarks"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql_PackageConsumer["Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.PackageConsumer"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql_Tests["Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sample["Doka.EntityFrameworkCore.SafeMigrations.Sample"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer["Doka.EntityFrameworkCore.SafeMigrations.SqlServer"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer_Benchmarks["Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Benchmarks"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer_PackageConsumer["Doka.EntityFrameworkCore.SafeMigrations.SqlServer.PackageConsumer"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer_Tests["Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite["Doka.EntityFrameworkCore.SafeMigrations.Sqlite"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite_Benchmarks["Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Benchmarks"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite_PackageConsumer["Doka.EntityFrameworkCore.SafeMigrations.Sqlite.PackageConsumer"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite_Tests["Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Tests["Doka.EntityFrameworkCore.SafeMigrations.Tests"]
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Benchmarks --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_Benchmarks --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_Benchmarks --> pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_PackageConsumer --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_PackageConsumer --> pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_SplitGenerator --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_SplitGenerator --> pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_Tests --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql_Tests --> pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql_Benchmarks --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql_Benchmarks --> pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql_PackageConsumer --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql_PackageConsumer --> pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql_Tests --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql_Tests --> pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sample --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sample --> pkg_Doka_EntityFrameworkCore_SafeMigrations_MySql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sample --> pkg_Doka_EntityFrameworkCore_SafeMigrations_PostgreSql
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sample --> pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sample --> pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer_Benchmarks --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer_Benchmarks --> pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer_PackageConsumer --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer_PackageConsumer --> pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer_Tests --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer_Tests --> pkg_Doka_EntityFrameworkCore_SafeMigrations_SqlServer
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite_Benchmarks --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite_Benchmarks --> pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite_PackageConsumer --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite_PackageConsumer --> pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite_Tests --> pkg_Doka_EntityFrameworkCore_SafeMigrations
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite_Tests --> pkg_Doka_EntityFrameworkCore_SafeMigrations_Sqlite
  pkg_Doka_EntityFrameworkCore_SafeMigrations_Tests --> pkg_Doka_EntityFrameworkCore_SafeMigrations
```

The MySQL, PostgreSQL and SQL Server test projects each own one container
fixture for the whole assembly; the fixture starts the server on first use and
gives every test its own database. The SQLite tests create one database file
per test. The EF Core tooling tests of each adapter share one tools run in a
copy of the tree. The package consumer tests own an isolated feed, a packages
folder and the consumer projects they build.

## Architectural invariants

1. `Doka.EntityFrameworkCore.SafeMigrations` does not use `Doka.EntityFrameworkCore.SafeMigrations.MySql`.
2. `Doka.EntityFrameworkCore.SafeMigrations` does not use `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql`.
3. `Doka.EntityFrameworkCore.SafeMigrations` does not use `Doka.EntityFrameworkCore.SafeMigrations.Sqlite`.
4. `Doka.EntityFrameworkCore.SafeMigrations` does not use `Doka.EntityFrameworkCore.SafeMigrations.SqlServer`.
5. `Doka.EntityFrameworkCore.SafeMigrations.MySql` does not use `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql`.
6. `Doka.EntityFrameworkCore.SafeMigrations.MySql` does not use `Doka.EntityFrameworkCore.SafeMigrations.Sqlite`.
7. `Doka.EntityFrameworkCore.SafeMigrations.MySql` does not use `Doka.EntityFrameworkCore.SafeMigrations.SqlServer`.
8. `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql` does not use `Doka.EntityFrameworkCore.SafeMigrations.MySql`.
9. `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql` does not use `Doka.EntityFrameworkCore.SafeMigrations.Sqlite`.
10. `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql` does not use `Doka.EntityFrameworkCore.SafeMigrations.SqlServer`.
11. `Doka.EntityFrameworkCore.SafeMigrations.Sqlite` does not use `Doka.EntityFrameworkCore.SafeMigrations.MySql`.
12. `Doka.EntityFrameworkCore.SafeMigrations.Sqlite` does not use `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql`.
13. `Doka.EntityFrameworkCore.SafeMigrations.Sqlite` does not use `Doka.EntityFrameworkCore.SafeMigrations.SqlServer`.
14. `Doka.EntityFrameworkCore.SafeMigrations.SqlServer` does not use `Doka.EntityFrameworkCore.SafeMigrations.MySql`.
15. `Doka.EntityFrameworkCore.SafeMigrations.SqlServer` does not use `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql`.
16. `Doka.EntityFrameworkCore.SafeMigrations.SqlServer` does not use `Doka.EntityFrameworkCore.SafeMigrations.Sqlite`.
17. A safe operation is executed only by the adapter that owns it; without
    that adapter the provider rejects the operation.
18. The decision planner performs no I/O.
19. A migration receives its history row only after all of its commands
    succeeded.

## Related documentation

- [Decisions](decisions/README.md)
- [Vertical-slice architecture](vertical-slice-architecture.md)
- [Implementation design](implementation-design.md)
- [Migration authoring](migration-authoring.md)
- [Support and qualification](support-and-qualification.md)
