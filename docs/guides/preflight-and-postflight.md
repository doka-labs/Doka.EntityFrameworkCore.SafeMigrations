# Analyze and verify a migration

How to analyze pending migrations without changing the database, how to read the report, and how to verify the result afterwards. [Deploy migrations](deploying-migrations.md) puts these calls into the sequence of a deployment.

## Analysis and verification

Sparse ordered operations can combine preceding accepted additions with
independently captured unchanged live members. Adding a nullable FK column does
not require redundant convergence of its existing principal. Native reference
keys, endpoint comparison semantics, surviving physical identities and row
safety still qualify separately. Defaults, generated values, future or rejected
additions cannot impersonate an accepted NULL-preserving addition. Runtime
guards and native constraint creation remain authoritative. See
[sparse live prerequisites](../implementation-design.md#sparse-live-constraint-prerequisites).

Runtime guards recheck fresh live metadata and required data proofs when each
safe operation executes, including when explicit preflight is disabled.

PostgreSQL also checks native operator-class and access-method eligibility for
physical index-key types. An unsupported ordinary Btree key on `json` is
rejected before DDL or unique-data probes; supported `jsonb` retains its native
contract. INCLUDE columns and genuinely computed results are separate concerns.

Resolve `ISafeMigrationRunner` from the configured context. Use a pseudonymous
instance ID, never a host name, database name, credential, or connection
string.

Ordinary repository-owned asynchronous APIs require an explicit `CancellationToken`.
Forward the deployment/request token throughout an operation; pass
`CancellationToken.None` only when intentionally running without cancellation.
Source callers that previously omitted this argument must add it. See the
[cancellation contract](../api-reference.md#cancellation-contract).
Framework-owned entry points and deliberately uninterruptible cleanup/recovery
retain their separate contracts; an operation's cancellation must not prevent
necessary cleanup.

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

`RuntimeValidationRequired` is not accepted by this safe-only example:
review the preceding SQL and its deployment effects separately, then rely on
the later safe operations' runtime guards in the approved execution path.

Keep the migration assembly fixed and the required write/DDL fences in place;
preflight does not reserve database state. The
[deployment runbook](../runbooks/deployment-and-recovery.md) owns these checks
and postflight. EF's [targeted migrator](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.migrations.imigrator.migrateasync?view=efcore-10.0)
uses a null target to mean latest, so the example rejects a missing target.

For an explicit execution contract, use `AnalyzeAsync` before migration. Use
`VerifyAsync` afterwards with the reviewed final-state contract. When the same
exact safe schema, table, column, index, primary-key, or named-constraint
resource is written more than once, postflight treats only its final safe
writer as authoritative. Earlier assessments remain ordered and report
`postcondition_superseded` with a satisfied effective postcondition. A rename
owns both its source and destination identities for final-writer selection, but
its own postcondition proves source absence only. Add an explicit ensure for
the destination when its complete final definition must be verified.
The [postflight procedure](deploying-migrations.md#postflight)
binds each contract's fingerprint to the same deployment artifact and target.

Reports include provider and engine identity, model and operation-contract
SHA-256 fingerprints, ordered assessments, preserved unexpected objects, and
stable codes. The current report schema v4 retains separate provider
`AnalysisCode` and policy `DecisionCode`, bounded typed facet differences, and
the known `OperationalImpact`. Detailed evidence remains in the report, never
in metric labels, and model-managed values remain redacted. A blocked preflight
can be raised as `SafeMigrationPreflightException` through
`report.ThrowIfBlocked()` while retaining the complete immutable report.

The contract fingerprint covers safe intents, definitions, policies, operation
annotations, and order. Ordinary EF operations in published migrations retain
their provider-owned behavior and contribute only their CLR type; their SQL and
properties are not captured by this fingerprint. Newly scaffolded
`LegacyConvergence` source may use a different policy and fingerprint from
strict source. Retain the immutable artifact digest and independent review for
every provider-owned operation.
Serialize with `SafeMigrationReportJson`; the package includes the current
[`safe-migration-run-report-v4` schema](../../schemas/safe-migration-run-report-v4.schema.json).
The [version 1](../../schemas/safe-migration-run-report-v1.schema.json) and
[version 2](../../schemas/safe-migration-run-report-v2.schema.json) and
[version 3](../../schemas/safe-migration-run-report-v3.schema.json) schemas remain
available for readers of previously persisted reports.

When pending migrations contain raw SQL followed by safe operations, read-only
preflight cannot infer the SQL effect from the initial catalog snapshot. Later
safe operations whose state is therefore unprovable have action
`ValidateAtRuntime`, no claimed observed state or
postcondition, and a `DeferredOrigin` identifying the SQL operation and its
owning migration. The aggregate status is `RuntimeValidationRequired` unless
another operation is definitively blocked; invariantly unsupported contracts
remain blocked even after raw SQL. `ThrowIfBlocked()` permits this
status, but it is not a proof that the remaining operations will succeed: each
safe operation is catalog- and data-checked again when execution reaches it.
Raw SQL itself remains provider-owned and unanalyzed. On MySQL/MariaDB, earlier
DDL can already be committed if a later guard rejects the migration.

Model-managed seed operations also use runtime validation when preceding
unconfined writes or discarded row evidence invalidate their read-only proof.
This includes ordered child/parent deletes: old dependency counts cannot account
for trigger side effects. `DeferredOrigin` identifies the preceding invalidation.
Direct guarded row postconditions and confined inserts into newly created plain
tables retain their proven classifications; untouched conflicts still block.

SQL Server also records a DDL origin when an enabled DDL trigger or insufficient
database/server metadata visibility prevents trusting later row or structural evidence.
Affected assessments use the same runtime-validation contract; lack of server
visibility is not a trigger-absence proof or an automatic permission grant.
Runtime validates immediately before the affected operation, not in the
background. Independent invariant blockers remain blocking. An initial matching
no-op emits no DDL and does not invalidate evidence, but metadata captured before
earlier executable trigger-risk DDL cannot certify a later no-op. After a structural operation
is deferred, later supported operations retain runtime validation without an
invented physical postcondition. See
[SQL Server row-proof freshness](../sqlserver-behavior.md#lossless-integer-alterations-and-check-validation).

PostgreSQL applies the same boundary after DDL when an event trigger is active
for the session, or catalog access cannot prove its absence. Trigger functions
can change unrelated rows and objects; the initiating object's postcondition
does not establish global freshness. Disabled or inactive replica-only triggers
do not discard ordinary proofs. See [PostgreSQL event triggers](../postgresql-behavior.md#ddl-event-trigger-freshness).

Both providers also invalidate captured structure after executable DML when a
user DML trigger can execute unrelated DDL. A global presence flag includes
indirect FK-cascade targets without retaining trigger bodies or an owner graph.
The report identifies the actual DML origin. Empty typed writes and initial
safe no-ops do not activate this boundary; runtime and independent blockers
remain authoritative.

For focused operator output, serialize a self-describing report view instead
of copying or mutating the immutable report:

```csharp
var blockingJson = SafeMigrationReportJson.SerializeToUtf8Bytes(
    preflight,
    SafeMigrationReportSelection.BlockingOnly);
```

`Complete` includes every entry, `NonMatching` removes only fully converged safe
assessments, and `BlockingOnly` includes only the assessments that block the
current preflight or postflight phase. The view retains source identity and
total/included counts, preserves assessment order, and never includes
unexpected objects in `BlockingOnly`. It uses the distinct packaged
[`safe-migration-report-view-v3` schema](../../schemas/safe-migration-report-view-v3.schema.json);
the existing one-argument serializer remains the canonical complete report v4.
The [version 1](../../schemas/safe-migration-report-view-v1.schema.json) and
[version 2](../../schemas/safe-migration-report-view-v2.schema.json) view schemas
remain available for previously persisted views. `NonMatching` retains deferred
assessments and their origins; `BlockingOnly` does not present them as proven
blockers.

Assessments include explicit table/schema and relationship identity, readable
explanations and bounded text summaries via `SafeMigrationReportText`. Runtime
diagnostics also work without preflight. See
[errors and readable reports](../diagnostics.md) for usage and compatibility.

Do not encode a preflight-only operation inside `Migration.Up`. EF would record
the migration as applied after successful command execution even when the
target DDL was intentionally omitted.
