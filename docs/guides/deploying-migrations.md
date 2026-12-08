# Deploy migrations

Run this sequence for each database instance. Instances may have different
legacy schemas and legacy history tables; they do not need a shared starting
snapshot. They must share the same reviewed Core migration assembly, canonical
Core model, ordered Core migration sequence, and Core history-table contract.

This guide is the sequence of one deployment: analyze before the window,
migrate, verify afterwards.
[Deployment and recovery](../runbooks/deployment-and-recovery.md) lists what
must be in place before a deployment and what to do after a failure.

## Follow the operational contract

- Run one migrator per database. Provider migration locks serialize competing
  replicas against the same database; different databases may migrate in
  parallel.
- Keep out-of-band DDL disabled during preflight and migration.
- Establish a write fence or maintenance window for data-sensitive constraints
  and backfills.
- MySQL and MariaDB DDL can commit implicitly. Their guard uses session-local
  temporary state and prepared DDL, not stored routines, and requires no
  `CREATE ROUTINE` privilege.
- PostgreSQL guarded operations participate in the normal EF migration
  transaction. A baseline generator that emits a transaction-suppressed command
  for a guarded operation is rejected before that operation executes. Ordinary
  provider operations and externally executed no-transaction scripts have
  separate boundaries described in the deployment runbook.
- PostgreSQL analysis owns one read-only `RepeatableRead` transaction and
  transaction-scoped advisory lock. If the caller already owns a transaction,
  it must be read-only and use `RepeatableRead` or `Serializable`; otherwise
  analysis fails before reading the catalog and leaves that transaction owned
  by the caller.
- SQLite safe structural segments that do not rebuild a table use the caller
  transaction or one local transaction. Rebuild segments reject an existing
  caller transaction and own a transaction-suppressed foreign-key boundary
  plus one local transaction. Runtime migration and Migration Bundles are
  supported. SQL scripts containing safe operations reject before partial
  output because SQLite cannot encode the required catalog-dependent guards.
- Always run postflight and retain its report with deployment evidence.

Analyzer work is deterministically bounded at 32 operations per statement that
the optimizer sees and eight statements per ADO.NET transport batch. MySQL and
MariaDB capture provider plans in 512-operation windows while retaining the
complete expected unique-index catalog. Every transport batch remains bounded
by 16,000 parameters and 4 MiB of UTF-8 payload; MySQL/MariaDB additionally cap
a batch at half the live `max_allowed_packet`.
SQL Server additionally splits large direct catalog statements into smaller
optimizer groups without reducing the supported size of an individual operation;
see [catalog transport](../sqlserver-behavior.md#catalog-transport-and-opaque-sql).
Configured EF command timeouts apply to catalog commands and batches. A single
operation that exceeds a hard payload or parameter limit is rejected before
query execution; a failed later batch never publishes a partial report. The live server-provider suites
qualify 100,000 deterministically ordered mixed operations on every supported
server profile. The workload covers every observed state and planned action across
tables, columns, indexes, and primary-key, unique, check, and foreign-key
constraints. Native ADO.NET batching is used only when
`DbConnection.CanCreateBatch` is true. Compatible connection wrappers without
batch support execute the same bounded statements sequentially and retain
timeout, cancellation, ordinal, and report-atomicity guarantees.
SQLite separately qualifies 50,000 mixed model-managed row transitions and
budgets live analysis on 1,000 tables carrying indexes and foreign keys. These
workloads reflect SQLite's in-process catalog and rebuild execution model
rather than claiming equivalence with the server-provider transport matrix.

Bounded catalog transport does not bound application-row scans or DDL duration.
Required data scans and DDL can still dominate large-table workloads. See
[MySQL and MariaDB behavior](../mysql-mariadb-ddl-behavior.md) for resource
bounds and command-timeout semantics.

See [Deployment and recovery](../runbooks/deployment-and-recovery.md) and
[Failure codes](../runbooks/failure-codes.md).

## Run preflight

1. Connect with the same provider configuration and migration assembly that
   will execute the migration.
2. Resolve `ISafeMigrationRunner` from the context.
3. Call `AnalyzePendingMigrationsAsync` with the pseudonymous instance ID,
   intended target migration, and expected model fingerprint when the
   deployment manifest provides one.
4. Persist the canonical report through `SafeMigrationReportJson` and validate
   it against the packaged report schema. When operator triage needs a smaller
   artifact, additionally serialize `BlockingOnly` or `NonMatching` and
   validate the view against the packaged report-view schema.
5. Confirm provider ID, engine family, exact server version, model fingerprint,
   contract fingerprint, and target migration.
6. Review every assessment and unexpected object.

Pass the deployment cancellation token explicitly to analysis and verification,
and propagate it to execution where supported. Select `CancellationToken.None`
only for an intentionally uncancellable root; cancellation is not a rollback
guarantee. Required resource/session recovery can continue after cancellation
under its existing cleanup contract. See the
[API cancellation contract](../api-reference.md#cancellation-contract).

Use pending-migration discovery when validating successive real migrations
that transition the same model-managed typed key. Only the resolver's internal
EF migration IDs establish separate validation groups. An explicit
`AnalyzeAsync` list is one authored batch; inserting ordinary SQL/DDL or setting
a target option does not divide its duplicate-key validation. Projection still
evaluates the complete pending sequence in operation order.

The contract fingerprint binds safe intent, definitions, policy, operation
annotations, and order. Ordinary EF operations contribute only their CLR type
names, not their SQL or other properties. Always retain and check the immutable migration artifact
digest as well; equal contract hashes alone do not prove ordinary SQL identity.

PostgreSQL preflight and postflight normally create their own read-only
`RepeatableRead` transaction and hold one transaction-scoped advisory lock
through all catalog chunks. If deployment code supplies an existing
transaction, configure it as read-only with `RepeatableRead` or `Serializable`
before invoking the runner. SafeMigrations rejects weaker or read-write caller
transactions without disposing, committing, or rolling them back.

SQLite analysis addresses only the `main` database and rejects attached
database qualifiers. Use the same connection string and file path for analysis
and execution. Confirm that the database directory and temporary storage have
capacity for the largest modeled table rebuild before entering the window.

Gate interpretation:

| Status | Operator action |
| --- | --- |
| `NoOperations` | Confirm the intended migration is already present; do not assume success from status alone. |
| `Ready` | Continue if all external deployment gates are also satisfied. |
| `ReadyWithProviderOperations` | Review ordinary EF operations manually; SafeMigrations cannot read-only classify them. |
| `RuntimeValidationRequired` | Review the reported raw SQL origin and its effects independently. Proceed only through the guarded migration runtime; later safe actions may still reject after earlier DDL. |
| `Blocked` | Stop before `Migrate`; use the failure-code runbook. |

Unexpected objects are inventory findings, not deletion instructions. Preserve
them unless a separate reviewed migration explicitly owns their removal.
`BlockingOnly` intentionally excludes them; use `NonMatching` or the complete
report when reviewing additive live inventory. A filtered view records source
totals and fingerprints but does not prove the content of omitted entries.

## Control time-of-check and time-of-use

Preflight is read-only and cannot reserve the catalog state. Before execution:

- enable the application write fence or enter the maintenance window;
- prevent out-of-band DDL;
- verify no other deployment writer is active;
- keep the same artifact, model, and ordered operation contract used by
  preflight;
- start migration promptly; rerun preflight if the window or artifact changes.

For model-managed data, `TransitionReady` proves only that the captured source
row was present during analysis. Runtime update/delete repeats that source
predicate and every model-managed mutation verifies its target postcondition.
The write fence remains required because an application or trigger can still
race after preflight; the guard converts that race into failure, not approval.

For a data-verified `VARCHAR` narrowing, review the table-level scan evidence
and `OperationalImpact` before execution. A successful preflight proves only
that observed values fit during that analysis window. SafeMigrations repeats
the character-length proof during execution, and the provider conversion must
still reject a concurrent overlength write without truncation. Keep the write
fence active. `TableRewritePossible` requires an independent maintenance-window,
lock-duration, storage, and rollback assessment; it is not an online-DDL claim.

## Run the migration

1. Capture the pre-migration Core history rows.
2. Execute `Database.MigrateAsync`, `IMigrator.MigrateAsync`, the qualified EF
   CLI path, or the qualified Bundle with the exact analyzed target migration.
   Do not omit the target and thereby select an unchecked latest migration.
   Do not wrap MySQL/MariaDB migration DDL in a caller-owned business transaction.
   SQLite SafeMigrations rebuilds own one atomic transaction and must run with
   no competing writer. Foreign-key enforcement is restored after the rebuild,
   but EF records migration history separately. If the process stops between
   those steps, inspect both schema and history before a reviewed replay.
3. Keep the process alive until the provider migration lock is released.
4. Do not run `Down` automatically after a failure.
5. Capture the exact exception type, provider error code, SafeMigrations/Doka
   code, operation ordinal, and timestamp without logging SQL payloads or
   connection data.

Model-managed values are intentionally present in migration source and SQL
scripts. Treat both as source-controlled deployment artifacts and do not copy
their contents into general logs or tickets. `HasData` must not contain secrets
or environment-specific values.

### Run externally executed SQL scripts

Use a reviewed script generated for the exact analyzed migration range and
bind its digest to the deployment record. Require an exclusive execution
window and a client configured to stop on the first SQL error. External script
execution does not inherit EF's runtime migration lock or Doka's finally-style
command cleanup. After a failed MySQL/MariaDB script, discard the session
before retry; do not return its temporary state to a pool.

A PostgreSQL no-transaction script has no whole-migration rollback guarantee;
earlier statements may already be committed. Normal transactional scripts and
transaction-suppressed provider commands also require checking their actual
boundaries. In every case, inspect catalog and history after failure and run
the same reviewed final-state postflight before accepting the deployment.

SQLite SQL script generation deliberately rejects a migration containing safe
operations before returning output. SQLite cannot express the required live
catalog decisions and guarded rebuilds in a portable static script. Use the
qualified runtime migration, EF CLI database-update, or Migration Bundle path
instead; do not translate the runtime command batch into hand-authored SQL.

## Run postflight

Call `ISafeMigrationRunner.VerifyAsync` with the final-state contract reviewed
before the deployment, and retain the JSON report. This API checks effective
final postconditions against the live catalog; it does not apply preflight
projection. For repeated safe writes to the same physical resource, only the
final safe writer is authoritative. A rename writes both source and destination
identities: a later destination-only write does not supersede its source-absence
check, but a later source write does. Earlier ordered assessments report
`postcondition_superseded` and an effective satisfied postcondition. This
supports reviewed drop/recreate and successive-definition streams without
requiring their transient states to exist after the migration. Ordinary
provider operations never supersede a safe postcondition.

For a provider-certified column rename with known source lineage, verification
can transform an earlier strict-table declaration and compare that complete
final table against the catalog. Unrelated columns, defaults, keys, CHECKs,
comments and provider facets remain checked; the table is not simply skipped.
Opaque or ownership-unproven boundaries and incompatible owner mutations
discard this transformation. Reports retain original operation ordinals and
the authored contract fingerprint rather than replacing the reviewed input.

The execution operations can therefore be reused when their ordered final
writers form the reviewed final-state contract. A rename remains different: its
built-in postcondition proves source absence, not destination equivalence. For
example, after ensuring `legacy_users` and renaming it to `users`, include an
explicit ensure for the final `users` definition or supply a separately reviewed
final-state contract. Retain removal checks and all owned final facets; do not
omit a failed condition merely to obtain a green report. Verification
operations are read-only inputs to `VerifyAsync`, not an additional migration
to execute.

`VerifyAsync` retains single-authored-batch model-managed validation. Do not
flatten several migrations that transition the same typed key into that input.
Use a separately reviewed final-state contract with the required retained-row
or removal checks instead; this changes verification input, not published
migration source, history or runtime execution. A target option cannot create
per-migration groups for an explicit verification list.

Then verify:

- a safe-only final-state contract returns `Ready`; `ReadyWithProviderOperations`
  additionally requires the independent checks below, and `NoOperations` alone
  proves no target conditions;
- every safe operation has `postconditionSatisfied: true`; an earlier safe
  writer may additionally carry `postcondition_superseded` when a later safe
  writer owns its checked physical resource;
- provider, instance, model fingerprint, and target migration match the
  approved deployment identity;
- the postflight contract fingerprint matches the independently approved
  final-state contract; require equality with preflight only when both use the
  identical operation list, including order and policy;
- the exact expected Core history delta was added: one row for each applied
  migration in the analyzed range, with no unexpected migration IDs;
- ordinary provider-owned operations have their own postconditions;
- rename destinations satisfy their independently reviewed existence/definition
  checks or explicit ensure operations; a rename's built-in postcondition checks
  source absence, not complete destination equivalence;
- application health and critical read/write smoke checks pass.

Only then release the write fence and mark the instance complete.

## Own the cleanup

Wait for the actual owned operation to finish before disposing its command,
transaction or connection owner. Analysis and execution cleanup continue after
caller cancellation using their protected cleanup contract. An observer-only
`WaitAsync` deadline is not cancellation of native work and must not allow a
pending owner to be reused, closed out from underneath that work, or returned
to a pool. SafeMigrations awaits native cleanup/disposal completion rather than
abandoning the returned task. Driver-native command timeouts remain in force;
connection close/disposal has no invented universal completion deadline.

The runner disposes an acquired analysis scope before closing a connection it
opened. A caller-opened connection retains caller ownership. When work already
failed or was canceled, that exact primary exception remains primary if cleanup
also fails; secondary failures are retained as bounded stage evidence where the
exception supports diagnostic attachment. Successful work followed by cleanup
failure still fails. An unsafe provider session remains quarantined and must be
discarded; a timeout or failed cleanup is not permission to retry that context.

[SQL Server recovery](../sqlserver-behavior.md#owned-identity-insert-cleanup)
and [MySQL/MariaDB cleanup](../mysql-mariadb-ddl-behavior.md) retain their native
session guarantees. A native provider's `CloseAsync` or `DisposeAsync` may itself
execute synchronously; changing the observer cannot make that operation safely
preemptible. Preserve write fences and wait for ownership completion before an
operator-approved retry.

## Deploy multiple application instances

Run the sequence independently for every database. A green report for one
instance says nothing about another. Deployment orchestration may process
different databases in bounded parallel batches, but each database has one
writer and its own evidence bundle. Blocked instances remain fenced or on the
old application version according to the reviewed compatibility plan; they do
not cause SafeMigrations to relax the contract for other instances.
