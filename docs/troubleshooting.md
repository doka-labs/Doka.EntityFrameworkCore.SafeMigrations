# Troubleshooting

Each section covers a run that ended with an exception whose cause lies in
configuration, environment or operation. Where the failure metric
`safe_migrations.run.failure.count` counts such a failure, the section names
its code. A code inside a report,
such as `data_blocked`, describes the state of one database and is explained
in [Failure codes](runbooks/failure-codes.md).
[Observability and evidence handling](runbooks/observability.md) describes
the traces and metrics that carry these codes.

## The runtime model differs from the migration snapshot

**Symptom.** An analysis throws `SafeMigrationModelMismatchException` before
any catalog query. The failure metric does not count it, because model
validation runs before the instrumented region; the exception class belongs to
the failure code
[`model_contract_mismatch`](runbooks/failure-codes.md#model_contract_mismatch).

**Cause.** The model of the running context differs from the model snapshot
of the migration assembly, or from the model fingerprint the deployment
expects. Typical causes are a mapping that only one installation adds, or an
application version that does not match the migration assembly.

**Fix.**

1. Deploy the application version that belongs to the migration assembly.
2. Move mappings that only one installation needs into a separate context
   with its own migrations.
3. Run the analysis again.

## A database command failed

**Symptom.** A run ends with the failure code
[`provider_command_failed`](runbooks/failure-codes.md#provider_command_failed);
the exception is a `DbException` of the driver.

**Cause.** The database rejected a catalog query or a command: missing
permissions of the migration account, an unavailable server, a lock that was
not granted, or a server version outside the
[platform matrix](support-and-qualification.md#platform-matrix).

**Fix.**

1. Read the error code of the database from the protected deployment record,
   not from public telemetry.
2. Check the grants of the migration account, the availability of the server
   and competing sessions that hold locks.
3. Check the exact server version against the platform matrix.
4. Run the analysis again; after a failed migration, follow
   [Deployment and recovery](runbooks/deployment-and-recovery.md#routing-table).

## A definition or option is invalid

**Symptom.** Building a migration or starting a run throws an
`ArgumentException`; inside an analysis the failure metric records it as
[`input_contract_invalid`](runbooks/failure-codes.md#input_contract_invalid).

**Cause.** A definition, an option, an enumeration value or an identifier of
the migration source violates a construction rule, for example an empty name
or a facet that the column type does not have.

**Fix.**

1. Read the exception message; it names the parameter and the rule.
2. Correct the migration source. A migration that is already applied
   somewhere is corrected by a new migration.
3. Do not retry without a change.

## The adapter or the package graph is invalid

**Symptom.** A run throws an `InvalidOperationException`, often at the first
safe operation. When the adapter rejects the context, this happens before any
catalog query and before the instrumented region; the failure metric records
[`runtime_contract_invalid`](runbooks/failure-codes.md#runtime_contract_invalid)
only for failures inside that region.

**Cause.** No adapter is registered for the provider of the context, more
than one is registered, the adapter belongs to another provider, or the
packages of the application do not have the same version.

**Fix.**

1. Reference exactly one adapter package that matches the EF Core provider of
   the context, in the same version as the core package.
2. Register it once in the options of the context, for example with
   `UseMySqlSafeMigrations()`.
3. Restore and build again, and repeat the run.

## An unclassified failure occurred

**Symptom.** A run ends with the failure code
[`unexpected_failure`](runbooks/failure-codes.md#unexpected_failure).

**Cause.** An exception outside the classified families; this is a defect or
an incident, not a state of the database that the packages describe.

**Fix.**

1. Stop automated rollout for the database and keep the
   [incident evidence](runbooks/deployment-and-recovery.md#incident-evidence).
2. Do not retry automatically until the cause is bounded.
3. Report the failure as [Support](../SUPPORT.md) describes, without
   credentials, connection data or data values.
