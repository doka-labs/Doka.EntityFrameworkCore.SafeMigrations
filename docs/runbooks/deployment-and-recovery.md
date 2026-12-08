# Deployment and recovery

## Before deployment

Use this runbook for each database on its own. Databases may start from
different legacy schemas and history tables; they share the reviewed migration
assembly, the model, the order of the migrations and the history table
contract. [Deploy migrations](../guides/deploying-migrations.md) is the
sequence of a deployment. Before the window, these are in place:

- the digest of the immutable application and migration artifact;
- the target migration, the fingerprint of the execution contract and, when
  it differs, the reviewed final-state contract with its fingerprint;
- a pseudonymous instance identifier that the protected deployment inventory
  maps to the database;
- a successful restore drill of a recent backup or snapshot;
- verified free space and health of the database server;
- reviewed grants of the migration account;
- one identified migration writer, with competing deployment writers off;
- a write fence or a maintenance window for transitions that depend on data;
- the owner of the rollback decision and the owner of a forward fix;
- the place where the preflight, migration, history and postflight evidence
  is kept.

The instance identifier, log tags, metrics and general deployment output
contain no connection string, server or database name, credential, customer
name or data value.

## Incident evidence

Before any intervention, keep:

- the time, the instance identifier and the versions of the packages;
- the exception type, the error code of the database, the SafeMigrations or
  provider code and the ordinal of the operation, without SQL text and
  without connection data;
- the JSON reports of the preflight and, if it ran, of the postflight;
- the rows of the migration history table before and after the attempt;
- the digest of the migration artifact that ran.

[Observability and evidence handling](observability.md) describes the traces
and metrics; [Failure codes](failure-codes.md) explains each code.

## Routing table

Always stop automated rollout for:

- any `Blocked` report;
- model or contract fingerprint mismatch;
- missing or conflicting provider adapter;
- postcondition failure;
- an existing NuGet package that differs from qualified release bytes;
- unknown provider state or failure code;
- evidence of destructive or unbounded data change.

Continue only after the underlying cause is fixed, preflight is repeated for
the same instance, and the reviewed deployment contract remains unchanged;
[Resume criteria](#resume-criteria) names when normal operation resumes.

| Symptom | Case |
| --- | --- |
| The preflight report has the status `Blocked` | [Preflight is blocked](#preflight-is-blocked) |
| A migration on MySQL or MariaDB stops at a guard or a failed statement | [Guard failed on MySQL or MariaDB](#guard-failed-on-mysql-or-mariadb) |
| A migration on PostgreSQL fails inside its transaction | [Transaction failed on PostgreSQL](#transaction-failed-on-postgresql) |
| A migration on SQL Server fails with a `SqlException`, or the context refuses further migration commands | [Migration failed on SQL Server](#migration-failed-on-sql-server) |
| A table rebuild on SQLite fails | [Rebuild failed on SQLite](#rebuild-failed-on-sqlite) |
| The migrating process ended before it reported a result | [Process ended during a migration](#process-ended-during-a-migration) |
| The history has the migration, but the postflight report is not `Ready` | [Postflight failed with the history row present](#postflight-failed-with-the-history-row-present) |
| A change of model-managed data is rejected | [Model-managed data changed](#model-managed-data-changed) |
| A column narrowing is rejected during execution | [Narrowing was rejected](#narrowing-was-rejected) |
| The state of the database cannot be proven | [State cannot be proven](#state-cannot-be-proven) |

## Preflight is blocked

**Detect.** `AnalyzePendingMigrationsAsync` returns a report with the status
`Blocked`.

**Collect evidence.** The report, with every blocking assessment and its
code.

**Act.**

1. Do not start the migration; SafeMigrations has executed no target DDL.
2. Look up each code in [Failure codes](failure-codes.md) and correct the
   drift, the data or the unsupported intent. A correction of the migration
   is a new, reviewed forward migration.
3. Leave unexpected objects of the report in place unless a separate reviewed
   migration owns their removal.

**Verify.** A new preflight returns `Ready`, or `ReadyWithProviderOperations`
with the ordinary operations reviewed.

## Guard failed on MySQL or MariaDB

**Detect.** The migration ends with a guard exception or a failed statement.
Earlier DDL of the same migration can already be committed, because DDL
commits implicitly on these servers.

**Collect evidence.** The catalog state of the objects the migration names,
and the history rows; the history row of the failed migration is absent.

**Act.**

1. Keep the writes fenced and leave the history table unchanged; create no
   history row by hand.
2. Dispose the failed `DbContext`, even when the provider reports a
   successful cleanup. If the cleanup itself failed, the provider has closed
   the connection and cleared its pool; do not reuse that session.
3. Run the preflight again against the migration that is still pending.
4. Compare the operations that already ran with their retry contract: an
   ensured object can be `matching`, a completed drop or rename has a
   `missing` target or source. If a later step replaced an earlier transient
   state, review the whole sequence instead of replaying that state.
5. Correct only the cause: data, a permission, a capability or a reviewed
   defect of the migration.
6. Run the same migration artifact again.

**Verify.** The postflight report is `Ready`, and the history has exactly the
expected new rows.

## Transaction failed on PostgreSQL

**Detect.** A command fails inside the migration transaction. A delete of a
model-managed parent row can fail with a native serialization or foreign-key
error when another transaction committed a dependent row.

**Collect evidence.** The catalog state and the history rows. The transaction
is normally rolled back; a provider operation that suppresses the transaction
can have committed.

**Act.**

1. Let the rollback of the failed transaction finish; its locks end with the
   transaction, not with a cancellation.
2. Check each operation that ran outside the transaction on its own.
3. Correct the cause. Keep the native foreign-key checks and actions on, and
   do not change a referential action so that a retry passes; see the
   [delete contract](../postgresql-behavior.md#model-managed-data).
4. Run the preflight again and then the same migration.

**Verify.** The postflight report is `Ready`, and the history has exactly the
expected new rows.

## Migration failed on SQL Server

**Detect.** A migration on SQL Server ends with a native `SqlException`. A
SafeMigrations guard raises an error number from 51001 to 51005, a conflict of
the private identity-insert scope raises 51007, and any other number comes from
the statement itself. If the cleanup of an identity insert failed, the provider
quarantines the session, and the next migration command or analysis of that
context throws an `InvalidOperationException`.

**Collect evidence.** The error number and the `doka_sm_*` name, the recovery
status that the exception carries in its `Data`, the catalog state of the
objects the migration names, and the history rows.

**Act.**

1. Keep the writes fenced and leave the history table unchanged.
2. Dispose the failed `DbContext` and its connection; a new context over the
   same uncertain session is not a recovery. See
   [owned identity-insert cleanup](../sqlserver-behavior.md#owned-identity-insert-cleanup).
3. If the migration ran as a SQL script, restore or discard the session in
   the client, and check each statement that the script ran outside a
   transaction on its own.
4. Correct the cause: data, a permission, a capability or a reviewed defect
   of the migration.
5. Run the preflight again with a new context and then the same migration.

**Verify.** The postflight report is `Ready`, and the history has exactly the
expected new rows.

## Rebuild failed on SQLite

**Detect.** A migration fails during the rebuild of a table. The rebuild and
its copy of the data roll back together; other operations of the migration
follow the transaction of EF Core.

**Collect evidence.** The catalog, the history rows and the free space of the
database directory and of the temporary storage.

**Act.**

1. Keep the single writer; no other process may write to the file.
2. Correct the cause, for example missing space or a rejected object.
3. Run the pending migration again through the migrator, the EF Core tools
   or a bundle; a SQL script cannot carry safe operations on SQLite.

**Verify.** The postflight report is `Ready`, foreign-key enforcement is on,
and the history has exactly the expected new rows.

## Process ended during a migration

**Detect.** The migrating process was stopped or lost before it reported
success or failure. The history may or may not have the row.

**Collect evidence.** The catalog state and the history rows; the exit of the
process proves neither success nor failure.

**Act.**

1. Keep the writes fenced.
2. If the history row is absent, run the preflight and then the same pending
   migration; the guards decide from the live state.
3. If the history row is present, run the postflight.

**Verify.** The postflight report is `Ready`, and the history has exactly the
expected rows.

## Postflight failed with the history row present

**Detect.** The migration is recorded in the history, but `VerifyAsync`
reports an operation whose postcondition is not satisfied.

**Collect evidence.** The postflight report and the history rows.

**Act.**

1. Stop the traffic of the application for this database.
2. Write and review a forward migration that establishes the target state, or
   restore the tested backup.
3. Do not edit the history table to hide the difference.

**Verify.** The postflight report for the reviewed final-state contract is
`Ready`.

## Model-managed data changed

**Detect.** A model-managed insert, update or delete is rejected because a
row, a dependent row, a trigger result or a constraint differs from the state
the migration captured.

**Collect evidence.** The affected key, read with protected operator tooling;
its values do not go into general logs or tickets.

**Act.**

1. Keep the writes fenced.
2. Resolve the conflict in the data, or write a new forward migration. A
   migration that was not applied anywhere can be removed and scaffolded
   again; an applied migration stays as it is.
3. Do not turn the operation into an upsert.
4. Run the preflight again.

**Verify.** The preflight shows the transition as ready, and after the
migration the postflight report is `Ready`.

## Narrowing was rejected

**Detect.** The narrowing of a column fails at its repeated length proof or
at the conversion of the provider, because a value no longer fits or the
catalog changed after the preflight.

**Collect evidence.** The affected values, read with protected operator
tooling.

**Act.**

1. Keep the writes fenced.
2. Correct the data or the target length.
3. Do not enable truncation, and do not retry without a change.
4. Run the preflight again.

**Verify.** The preflight accepts the narrowing, and after the migration the
postflight report is `Ready`.

## State cannot be proven

**Detect.** Data is corrupted, or an effect of unknown extent cannot be
bounded by the catalog and the history.

**Collect evidence.** Everything of [Incident evidence](#incident-evidence),
before the restore replaces the state.

**Act.**

1. Isolate the database from the application.
2. Restore the tested backup or snapshot under incident control, following
   the documentation of the database:
   [MySQL](https://dev.mysql.com/doc/refman/8.4/en/backup-and-recovery.html),
   [MariaDB](https://mariadb.com/docs/server/server-usage/backing-up-and-restoring-databases),
   [PostgreSQL](https://www.postgresql.org/docs/current/backup.html),
   [SQL Server](https://learn.microsoft.com/sql/relational-databases/backup-restore/back-up-and-restore-of-sql-server-databases),
   [SQLite](https://www.sqlite.org/backup.html).

**Verify.** The preflight against the restored database returns the expected
pending migrations.

## Resume criteria

Normal operation resumes for a database when all of these hold:

- the postflight report is `Ready`, or `ReadyWithProviderOperations` with the
  ordinary operations checked on their own, and every safe operation has
  `postconditionSatisfied: true`;
- provider, instance, model fingerprint and target migration of the report
  match the approved deployment;
- the history has one new row for each applied migration of the analyzed
  range and no other new row;
- the health check and the critical read and write checks of the application
  pass.

Only then is the write fence released. A green report for one database says
nothing about another.
