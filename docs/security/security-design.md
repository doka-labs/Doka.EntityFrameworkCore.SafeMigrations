# Security design

## Security objectives

1. Data read from a database catalog and values of a migration definition
   never change the grammar of the SQL an adapter generates.
2. A database object whose state is unknown or unproven is never changed or
   accepted as matching.
3. Analysis changes nothing, and a migration is recorded as applied only
   after all of its commands succeeded.
4. A failure, a cancellation or a large catalog never leaves a session in an
   invalid state and never hides a partial result as a complete one.
5. Telemetry gives its recipients no access to credentials, SQL, data or
   object names.
6. The design-time tools never write a migration with a wider policy than the
   one the application selected.
7. A released package is the package that the qualified commit produced.

## Assets

- Integrity of the data, the schema and the migration history of the
  application.
- Ownership of target objects and the identity of the canonical context and
  model.
- Availability of the migrator, the database and pooled sessions.
- Confidentiality of credentials, row data, schema identity and reports.
- Integrity of source, dependencies, packages, SBOMs and attestations of a
  release.

SafeMigrations is a library inside the process of an application or of the EF
Core tools. It opens no listener and has no accounts, no password store and no
tenant authorization.

## Trust boundaries

```mermaid
flowchart LR
    accTitle: Trust boundaries
    accDescr: Six trust boundaries, one edge each. A migration author passes definitions to the core. The EF Core model differ and C# generator pass operations and source to the scaffolder at design time. The database returns catalog data to the classifier of an adapter. Time and concurrent changes separate an analysis from the execution of a migration. Reports go to operators and bounded telemetry to exporters. The repository passes source to the build and release workflows.
    Author["Migration author"] --> Core["Core"]
    Differ["EF Core differ and generator"] --> Scaffolder["Scaffolder"]
    Database["Database"] --> Classifier["Classifier of an adapter"]
    Analysis["Analysis"] --> Execution["Execution"]
    Report["Report and telemetry"] --> Recipients["Operators and telemetry exporters"]
    Repository["Repository"] --> Automation["Build and release workflows"]
```

### Migration author to core

Definitions, enum values, collections, custom SQL and the configuration of
the context cross this boundary. A migration is privileged application code
that a developer reviews; SafeMigrations validates the closed contract of a
safe operation and never treats raw SQL as proven equivalence. It is not a
sandbox for a hostile migration.

### EF Core differ and generator to scaffolder

Model differences, the shape of generated C#, provider annotations and the
selected scaffolding mode cross this boundary at design time. They depend on
the versions of EF Core and of the provider.

### Database to classifier

Names, defaults, computed and check expressions, the shape of the catalog and
rows cross from the database. They can be adversarial even when the migration
author is trusted. A database server is not a trusted witness: a compromised
server can misreport its own catalog, and SafeMigrations cannot prove
integrity against an administrator who controls the database and every
answer.

### Analysis to execution

Time and concurrent changes of the database lie between an analysis and the
execution of a migration. An analysis reserves no future state.

### Report to operators and telemetry exporters

A report carries instance and object names, versions and fingerprints to an
operator; telemetry carries bounded fields to exporters the application
selects, which can have wider access and longer retention than the database.

### Repository to build and release workflows

Repository content, dependencies and downloaded artifacts cross into the
build and release workflows. Code of a pull request is not trusted to
publish.

## Threats and controls

### SQL injection through catalog data or definitions

**Threat.** A name, default or expression from a catalog, or a value of a
definition, changes the grammar of an analysis query or of a migration
command.

**Controls.** Catalog values are parameters in analysis. Migration commands
have no parameter channel, so identifiers and literals are rendered by the
helpers of EF Core and of the provider. Typed expressions keep the roles of
identifier, literal and grammar apart; see
[SQL roles stay distinct](#sql-roles-stay-distinct).

**Residual risk.** SQL that a migration author writes as raw SQL is executed
as written.

### Unsafe convergence from an unknown state

**Threat.** An object in a state the adapter cannot prove is repaired,
dropped or accepted as matching.

**Controls.** The planner decides every combination of state and policy
without I/O; a repair needs a named, proven transition, and unexpected
objects are reported, not removed; see
[Unknown state authorizes no convergence](#unknown-state-authorizes-no-convergence).

**Residual risk.** A privileged author can still request an explicit drop or
ordinary SQL; that request is authorized by the review of the deployment.

### History or ownership bypass

**Threat.** A safe operation runs as plain DDL without its adapter, a
migration is recorded although a command failed, or a context applies the
migrations of another model.

**Controls.** A safe operation is its own operation type that a provider
without the matching adapter rejects; analysis runs outside the migration
history; a derived context must match the canonical model; see
[Analysis and history keep separate authority](#analysis-and-history-keep-separate-authority).

**Residual risk.** A model fingerprint detects drift; it is not a signature
and does not isolate tenants.

### Resource exhaustion and poisoned sessions

**Threat.** A very large catalog, a canceled command or a failed cleanup
exhausts memory, blocks the database or returns a session with leftover state
to its pool.

**Controls.** Analysis queries are bounded by operation count, statement
count, parameters and payload; an oversized single operation is rejected, and
no partial report is published; cleanup runs after success, failure and
cancellation, and a session whose cleanup failed is evicted; see
[Resource and failure bounds stay explicit](#resource-and-failure-bounds-stay-explicit).

**Residual risk.** Inputs, the final report and a complete table discovery
grow with their size; there is no constant memory or duration bound. A MySQL
or MariaDB DDL statement commits before a later failure.

### Sensitive data in telemetry

**Threat.** Telemetry exposes credentials, SQL, row values or object names to
its recipients.

**Controls.** Telemetry has only bounded tags for provider, engine
(`db.system.name`), mode, status, failure code, operation count, analysis
stage identifier, catalog batch counts and the `safe_migrations.runbook` URL;
see
[Telemetry carries no protected content](#telemetry-carries-no-protected-content).

**Residual risk.** A report keeps object names and facet values by design and
needs restricted storage. Logging of the application, of EF Core or of a
driver is configured separately.

### Widened policy through scaffolding

**Threat.** The design-time tools write a migration that repairs or drops
more than the selected mode allows, or that silently falls back to plain EF
Core operations.

**Controls.** Strict mode is the default; the selected mode is frozen into
the generated source; an unknown output shape or provider annotation stops
scaffolding; see
[Scaffolding does not widen the migration policy](#scaffolding-does-not-widen-the-migration-policy).

**Residual risk.** A generated migration is still source that a developer
reviews; scaffolding authorizes nothing.

### Overwritten live rows through model-managed data

**Threat.** A change of seeded model data overwrites or deletes a row whose
live content differs from what the migration expects.

**Controls.** Every change is paired with its inverse before source is
written; an insert only adds an absent key, an update or delete repeats the
complete captured source predicate and verifies its result; see
[Model-managed data overwrites no unproven row](#model-managed-data-overwrites-no-unproven-row).

**Residual risk.** Model-managed values are part of the source and of
generated SQL; they must not hold secrets.

### Substituted release artifacts

**Threat.** A package, tag or release asset is replaced between
qualification and publication.

**Controls.** The release binds the qualified commit, the package bytes, the
signed tag, provenance, SBOMs, the repository signature of nuget.org and the
immutable release; see
[Release evidence belongs to the released bytes](#release-evidence-belongs-to-the-released-bytes)
and the [release process](../release-process.md).

**Residual risk.** A single maintainer releases; every step is verifiable
afterwards, but no second person reviews it.

## Abuse cases

- A table comment or default expression with SQL syntax is read by an
  analysis
  ([SQL injection through catalog data or definitions](#sql-injection-through-catalog-data-or-definitions)).
- A legacy table with an unknown trigger is converged as if it matched
  ([Unsafe convergence from an unknown state](#unsafe-convergence-from-an-unknown-state)).
- An application registers no adapter and expects its safe operations to run
  as plain DDL
  ([History or ownership bypass](#history-or-ownership-bypass)).
- A derived context applies the migrations of the canonical context to
  another model
  ([History or ownership bypass](#history-or-ownership-bypass)).
- A catalog with a hundred thousand objects is analyzed in one request
  ([Resource exhaustion and poisoned sessions](#resource-exhaustion-and-poisoned-sessions)).
- A canceled migration returns a session with leftover variables to its pool
  ([Resource exhaustion and poisoned sessions](#resource-exhaustion-and-poisoned-sessions)).
- An operator with access to metrics only reads table names or row values
  from their tags
  ([Sensitive data in telemetry](#sensitive-data-in-telemetry)).
- A provider upgrade changes the generated C# shape, and the tools write
  plain table operations
  ([Widened policy through scaffolding](#widened-policy-through-scaffolding)).
- A changed seed row overwrites a row that an operator edited by hand
  ([Overwritten live rows through model-managed data](#overwritten-live-rows-through-model-managed-data)).
- A moved tag or a replaced draft asset is published under a qualified
  version
  ([Substituted release artifacts](#substituted-release-artifacts)).

## Assurance cases

A linked test file shows where the evidence is; only a run that names its
commit, its dependency versions and its server shows that the claim held.

### SQL roles stay distinct

**Claim.** Catalog data stays a parameter in analysis, and identifiers and
literals of a migration command are rendered by the services of their
provider.

**Argument.** Each adapter builds its catalog queries with parameters; typed
expressions keep identifier, literal and grammar roles; opaque SQL and
provider fragments never establish structural equality.

**Evidence.** The
[MySQL parameterizer](../../src/Doka.EntityFrameworkCore.SafeMigrations.MySql/Analysis/MySqlCatalogQueryParameterizer.cs)
with its
[tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests/Unit/MySqlCatalogQueryParameterizerTests.cs),
the
[PostgreSQL parameters](../../src/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql/Analysis/PostgreSqlCatalogQueryParameters.cs)
with their
[tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests/Infrastructure/PostgreSqlCatalogQueryParametersTests.cs),
the
[SQLite catalog](../../src/Doka.EntityFrameworkCore.SafeMigrations.Sqlite/Analysis/SqliteSafeMigrationCatalog.cs),
the
[SQL Server parameters](../../src/Doka.EntityFrameworkCore.SafeMigrations.SqlServer/Analysis/SqlServerCatalogParameterBindings.cs)
and the
[closed expression contract](../../src/Doka.EntityFrameworkCore.SafeMigrations/Expressions/SafeMigrationSqlExpressionInspector.cs).

**Assumptions.** The application does not build raw SQL of a migration from
untrusted input.

### Unknown state authorizes no convergence

**Claim.** An unknown or unproven state is never accepted as a match, and a
repair happens only for a named, proven transition.

**Argument.** The
[planner](../../src/Doka.EntityFrameworkCore.SafeMigrations/Planning/SafeMigrationDecisionPlanner.cs)
is total over operation, state and policy. Classification separates a missing
prerequisite from a data violation. Unexpected objects are an inventory, not
a deletion. Existence-only behavior is explicit and never stands for a
complete definition check.

**Evidence.** The
[planner tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Features/Lifecycle/SafeMigrationDecisionPlannerTests.cs)
and the feature tests of every adapter for wrong kinds, rename collisions,
opaque SQL, unexpected objects and partial tables.

**Assumptions.** The catalog the server reports is the catalog it has.

### Analysis and history keep separate authority

**Claim.** Analysis executes no target DDL and writes no history; a missing
or conflicting adapter stops a safe operation before target DDL and before a
history row.

**Argument.** The
[runner](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationRunner.cs)
checks the identity of the canonical model and analyzes outside the EF Core
history. Ordinary provider operations are reported as not analyzed. A safe
operation is its own operation type, so a provider without its adapter
rejects it.

**Evidence.** The lifecycle tests of the adapters for model mismatch,
derived contexts, missing and conflicting adapters, preflight, postflight
and history:
[MySQL and MariaDB](../../tests/Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests/Integration/Features/Lifecycle),
[PostgreSQL](../../tests/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests/Integration/Features/Lifecycle),
[SQLite](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests/Integration/SqliteSafeMigrationIntegrationTests.Execution.cs)
and
[SQL Server](../../tests/Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests/Integration/SqlServerSafeMigrationIntegrationTests.Lifecycle.cs).

**Assumptions.** The application keeps the canonical model snapshot; without
one an analysis fingerprints the runtime model but cannot compare it.

### Resource and failure bounds stay explicit

**Claim.** Query chunks, cancellation, connection ownership, migration locks
and cleanup keep their documented bounds and failure behavior.

**Argument.** The
[query limits](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationCatalogQueryLimits.cs)
bound every statement and transport batch; a connection without batch
support gets bounded sequential commands; the configured command timeout
applies to catalog commands; cleanup has its own cancellation token and
evicts a session it could not clean.

**Evidence.** The
[query limit tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Analysis/SafeMigrationCatalogQueryLimitsTests.cs)
and the adapter tests for a failed body, cancellation, pool eviction,
rejected transactions, least privilege and competing migrators.

**Assumptions.** The application sets cancellation, database timeouts and
the concurrency of its deployments.

### Telemetry carries no protected content

**Claim.** Telemetry of SafeMigrations excludes credentials, SQL, raw object
and database names, row values, exception payloads and instance identifiers.

**Argument.**
[Telemetry](../../src/Doka.EntityFrameworkCore.SafeMigrations/Diagnostics/SafeMigrationTelemetry.cs)
records only bounded tags for provider, engine (`db.system.name`), mode,
status, failure code, operation count and analysis stage identifier; the
[runner](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationRunner.cs)
adds the `safe_migrations.runbook` URL of a failure code, and the
[SQL Server adapter](../../src/Doka.EntityFrameworkCore.SafeMigrations.SqlServer/Analysis/SqlServerSafeMigrationProviderAnalyzer.CatalogBatching.cs)
adds catalog batch counts. Detailed expected and actual values stay in the
report.

**Evidence.** The
[run contract tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Features/Lifecycle/SafeMigrationRunContractTests.cs)
and the [observability contract](../runbooks/observability.md).

**Assumptions.** The application stores reports with restricted access.

### Scaffolding does not widen the migration policy

**Claim.** The design-time tools rewrite only the documented table, index,
constraint and model-managed data operations, freeze the selected mode into
the source and stop on an unknown shape or annotation.

**Argument.** The scaffolder leaves the rendering of arguments and
annotations to EF Core and replaces only the documented calls. Strict mode is
the default; the legacy mode is selected explicitly, and its rollback rejects
before any DDL. Without the build assets of the package a guard stops plain
EF Core design services before they write a migration.

**Evidence.** The
[operation generator](../../src/Doka.EntityFrameworkCore.SafeMigrations/Scaffolding/SafeMigrationCSharpMigrationOperationGenerator.cs),
the
[scaffolding tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Scaffolding/SafeMigrationScaffoldingTests.cs),
the
[EF Core tooling tests](../../tests/Shared/Database/Tooling/EfToolingSession.cs)
of the adapters and the
[package consumer tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests/PackageConsumerTests.Scaffolding.cs).

**Assumptions.** A developer reviews the generated migration.

### Model-managed data overwrites no unproven row

**Claim.** A change of model-managed data inserts only an absent key and
updates or deletes only a row that still has the captured source content.

**Argument.** The scaffolder pairs every change with its inverse and freezes
key, source, target, store type and dependency metadata into the operation.
Update and delete repeat the complete source predicate and verify their
result; a delete rejects dependent rows that would change implicitly. No
insert-ignore, upsert or merge bypasses these proofs. Reports, telemetry,
reason codes and exceptions carry no managed key or value.

**Evidence.** The
[contract validator](../../src/Doka.EntityFrameworkCore.SafeMigrations/Features/ModelManagedData/SafeMigrationModelManagedDataContractValidator.cs),
the
[pairer](../../src/Doka.EntityFrameworkCore.SafeMigrations/Scaffolding/SafeMigrationModelManagedDataPairer.cs)
and the model-managed data tests of every adapter for row states, unique and
check conflicts, triggers, cancellation, races, composite keys, dependent
rows, retry and replay.

**Assumptions.** Model-managed data holds no secret and no value of a single
environment.

### Release evidence belongs to the released bytes

**Claim.** Release identity, the authorized signature, provenance, the
qualified package content and the readback from nuget.org agree before a
release is accepted.

**Argument.** The
[release workflow](../../.github/workflows/release-candidate.yml) qualifies a
commit of a release line, builds the candidate once, attests it and publishes
exactly those bytes after the signed tag and the approval; a credential
exists only in the publish job.

**Evidence.** The attestations of a release and the steps of
[Verify a release](release-verification.md).

**Assumptions.** The settings in
[Repository settings](../operations/repository-settings.md) are in place.

## Secure deployment requirements

- Grant the deployment account only the privileges a migration needs:
  SafeMigrations adds none and removes none.
- Select the transport security of the connection: the adapters pass the
  options of the provider through unchanged.
- Review every migration before it runs in production: a safe operation
  guards its own change, not the rest of the migration.
- Keep writes and other schema changes away from the database between
  analysis and execution: an analysis reserves no state.
- Keep a tested backup: on MySQL and MariaDB a DDL statement commits before a
  later failure, and recovery is a forward fix or a restore.
- Store reports with restricted access: they carry object names and facet
  values.
- Keep secrets and values of a single environment out of model-managed data:
  it is part of the source and of generated SQL.

The catalog is read as untrusted input. Its analysis queries are bounded by the
[query limits](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationCatalogQueryLimits.cs);
an application cannot change them.

| Limit | Default | Recommended for untrusted input |
| --- | --- | --- |
| Operations per catalog statement | 32 | 32, fixed |
| Statements per transport batch | 8 | 8, fixed |
| Operations per plan capture | 512 | 512, fixed |
| Values per inventory query | 512 | 512, fixed |
| Parameters per catalog batch | 16,000; SQL Server 2,000 | The default, fixed |
| UTF-8 payload per catalog batch | 4 MiB; MySQL and MariaDB the smaller of 4 MiB and half of `max_allowed_packet` | The default, fixed |

## Review triggers

A control does not replace another: a valid checksum does not replace the
identity of the signer, and an attestation does not replace the package
signature or the behavior at run time. A review confirms that each claim
still matches `SECURITY.md`, follows every new trust boundary through its
argument, names the tests behind every new control, and changes or removes a
claim whose evidence no longer exists. It is due on any of these events:

- A new operation family, expression grammar or interpretation of a catalog.
- A new major version of EF Core, of a provider, of a database server family
  or of the target framework.
- A change of a resource bound, a diagnostic field or the connection
  lifecycle.
- A change of publication, signing, attestation, workflow permissions or
  secret access.
- A confirmed vulnerability, a bypass, a privacy incident or an upstream
  advisory that affects a boundary above.
