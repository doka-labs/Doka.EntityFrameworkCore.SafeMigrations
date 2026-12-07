---
id: D-005
status: implemented
date: 2026-12-07
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Catalog-query resource bounds, immutable reports, fingerprints, and diagnostic privacy"
supersedes: []
superseded-by: []
amends: []
amended-by: [D-009, D-010, D-011, D-012, D-013]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-005 -- Bound catalog work and separate deployment evidence from telemetry

## Context and Problem Statement

A migration can contain many operations and run against a noisy legacy
catalog. One unbounded combined query risks payload, parameter, packet, and
planner-memory limits. One query per operation increases round trips and
makes snapshot consistency harder to reason about.

The resulting report must bind the intended model and operations to ordered
observations. It also contains information that is inappropriate for broadly
exported metrics. Debug strings, mutable inputs, or unrestricted diagnostic
payloads would undermine evidence stability and expose deployment details.

The decision is how to bound database requests and intermediate work while
retaining useful immutable evidence and a deliberately narrower telemetry
surface.

## Decision Drivers

- Explicit operation limits per optimizer-visible statement and explicit
  statement, parameter, and UTF-8 payload limits per transport batch.
- Stable global ordering and all-or-failure publication of classifications.
- Expected definitions cannot change after caller-owned collections mutate.
- Fingerprints represent semantic contracts, not unstable debug output.
- Report serialization avoids reflection and an additional intermediate graph.
- Telemetry uses bounded classifications, not object names, credentials, or
  exception payloads.
- Performance claims must be tied to measured budgets, not folder layout or
  an unsupported constant-memory promise.

## Considered Options

- Bounded batches with immutable reports and separate telemetry
- One query and one materialized diagnostic payload for the whole run
- Per-operation catalog calls with verbose trace events

## Decision Outcome

Chosen option: "Bounded batches with immutable reports and separate telemetry",
because it limits each database request while preserving ordered evidence and
a distinct privacy boundary for diagnostics.

The current provider-neutral classification limits are 32 operations per
optimizer-visible statement, eight statements per ADO.NET transport batch,
16,000 parameters, and 4 MiB of UTF-8 SQL plus parameter payload across the
batch. SQL Server uses eight operations per statement and 32 statements per
native batch. Sequential connections retain the shared 32-operation statement
and eight-statement group, since each statement executes separately. Both shapes
retain a 256-operation group capacity subject to payload and parameter bounds;
these limits do not establish optimizer cost or native engine duration.
MySQL/MariaDB also cap payload at half the observed `max_allowed_packet` and
capture provider runtime plans in 512-operation windows while retaining the
complete migration-level unique-index catalog. These are explicit repository
constants and qualified budgets, not universal database limits.

A single operation that cannot fit is rejected before executing its
classification statement. Repeated typed parameter values are shared within a
statement. Global ordinals span statements, transport batches, and provider-
plan capture windows. A report is not published with only the successful
prefix of a failed analysis. The configured EF command timeout is propagated
to every raw catalog command and `DbBatch`; provider analysis ownership in
D-004 preserves the applicable consistency window. Native transport batching
is selected only when `DbConnection.CanCreateBatch` is true. Otherwise the
same bounded statements execute sequentially through ordinary `DbCommand`
instances, preserving compatibility without parsing or concatenating provider
SQL.

Independent metadata statements use the same transport after their prerequisite
phase. Complete 512-value inventory and physical-environment chunks count as
one submitted statement; they are not reduced to 32-value chunks. SQL Server
applies its stricter 2,000-parameter aggregate limit, while the shared maximum
remains 16,000. Result ownership and complete-capture publication remain
mandatory even when statements are transported together. SQLite streams its
main-schema metadata through five fixed set-based read commands; its embedded
reads are not network roundtrips, and snapshot memory still scales with objects.

Provider SQL action rendering consumes an internal action-only Core planner
path. This shares the public planner's validated decision rules without
allocating a discarded result object for each branch. Public decision objects,
validation order and codes are unchanged. SQL Server command assembly writes
branches and wrappers directly and traverses immutable inputs by index; these
changes do not cache live evidence or retain pooled buffers.

Definitions snapshot enumerable inputs into owned read-only collections.
Binary expression literals likewise snapshot incoming bytes and return a
defensive copy through their public value getter. Trusted internal comparison,
fingerprint and rendering paths borrow the owned snapshot without exposing or
mutating it; public immutability does not require another clone on each visit.
Model fingerprints stream length-prefixed canonical relational metadata into
a provider-bound, versioned SHA-256 representation. Operation-contract
fingerprints preserve operation order and safe-operation definitions and
policy. Ordinary provider operations contribute only their CLR type marker,
not their properties or SQL; the immutable artifact digest and independent
review cover that separate boundary. Unknown migration-relevant annotation
value shapes fail closed instead of silently disappearing from identity.
Relational column fingerprinting distinguishes EF Core's two public shapes.
Ordinary scalar columns use their existing property mapping so established
digests and structural ownership contracts remain stable. Property-less `ToJson` container
columns use the public `IColumn` facets instead of assuming that a scalar
mapping exists.

A fingerprint detects drift relative to a supplied expectation. It does not
authenticate the report, its producer, or a deployment caller. Protected
artifact storage, access control, and provenance remain operator concerns.

Reports retain detailed assessments, object identities, instance identity, and
unexpected-object inventory. They are protected deployment artifacts, not
safe generic log messages. The JSON contract supports writing to a
caller-owned Utf8JsonWriter without reflection or a second DTO graph.

Telemetry emits bounded mode, status, provider, engine, and failure-category
tags. It omits instance IDs, migration IDs, object names, raw SQL, connection
strings, and exception text. Successful/blocked report recording, exception
recording, cancellation, and connection cleanup have distinct boundaries; a
metric count must not be interpreted as a complete record of every attempted
runner invocation.

### Consequences

- Good, because each catalog request has explicit bounds and a failed later
  chunk cannot masquerade as a complete successful analysis.
- Good, because stable evidence can be retained without exporting its sensitive
  detail into high-cardinality telemetry.
- Bad, because complete inputs, assessments, canonicalization collections, and
  unexpected-object inventories still scale with their size.
- Bad, because consumers must securely correlate reports and telemetry and
  distinguish an evidence fingerprint from an authenticated artifact.

### Confirmation

Run the Core catalog-limit, definition, fingerprint, and run-contract tests.
Require exact-boundary success, oversized parameter/payload rejection,
single enumeration, immutable snapshots, stable ordering, and invalid
annotation rejection. Provider tests must exercise `DbBatchCommand`
parameterization, multiple result sets, cancellation, configured command
timeouts, and 100,000 deterministically ordered mixed live operations on every
qualified server-provider engine profile. The large-scale workload must exercise every
observed state and planned action rather than repeating one matching object.
SQLite must retain its 50,000-row live apply/replay gate and functional catalog
coverage for both 200-table and 1,000-table catalogs with indexes and foreign keys.
Managed-allocation measurements remain informational BenchmarkDotNet diagnostics,
not sampled byte-count assertions in functional tests.
Serialization and telemetry tests must prove that changes to protected report
detail do not add it to telemetry tags.

Run every provider fingerprint suite and PostgreSQL facet-isolation cases
under the qualified dependency profiles. A stable digest in one provider or
runtime process does not prove all relational facets are represented.

Run BenchmarkDotNet only through the explicitly requested commands in CONTRIBUTING
or the workflow's measurement opt-in, including Dry. Requested execution must
retain all selected cases and full JSON for construction, planning, SQL generation,
model comparison, fingerprinting and serialization as applicable. Ordinary tests
verify deterministic workload/configuration contracts without starting measurement.
Numeric values are informational; invalid requested execution or evidence still fails.

The live provider suites also verify multi-chunk ordering and noisy catalog
behavior. Ordinary tests retain one pooled runner call per clean/noisy state
with 100 expected tables and 1,000 additional foreign tables. Assertions retain
counts, identity and foreign-child exclusion. The November 19, 2026 standards
adoption replaces the former 20-sample collector with explicitly selected native
BenchmarkDotNet workloads, not another custom percentile schema. Native runtime
measurement remains distinct from prepared client-only generation. These
diagnostic fixtures are not a global production latency or catalog-size guarantee.

## Pros and Cons of the Options

### Bounded batches with immutable reports and separate telemetry

- Good, because the query protocol, evidence identity, and diagnostic exposure
  have explicit and independently testable boundaries.
- Good, because batching avoids one round trip per operation while limiting
  individual request growth.
- Bad, because the complete run still has input- and catalog-proportional
  memory cost and requires intentional retention policy.

### One query and one materialized diagnostic payload for the whole run

- Good, because one database request and one rich object can be convenient for
  a small, known catalog and interactive debugging.
- Bad, because parameter/payload growth and a second serialization graph are
  uncontrolled, and broad diagnostic export exposes detailed schema data.

### Per-operation catalog calls with verbose trace events

- Good, because each query is small and an individual operation can be traced
  directly without a batching protocol.
- Bad, because round trips grow with operation count, consistency still needs
  a shared scope, and detailed events create privacy/cardinality risks.

## More Information

The resource contract bounds requests, not the number of objects a database
can contain. No global catalog cache or cross-instance mutable state is
introduced. Input snapshotting and immutable report construction deliberately
trade bounded per-item allocations for stable ownership.

D-002 defines what the fingerprinted target means. D-004 defines the observed
window. Neither a hash nor a report proves the database server is honest.

The dispatch choices above are repository contracts, not conclusions about
SQL Server's cost model. Microsoft's [plan-cache documentation][sqlserver-plan-cache]
describes reuse for compatible query text and execution contexts.
[SIMPLE recovery][sqlserver-simple-recovery]
governs log recovery and space reclamation; it is not an exemption from
[file initialization][sqlserver-file-initialization].
An explicit [command timeout][sqlserver-command-timeout]
changes the wait budget, not the diagnosis of an exceeded budget or performance
qualification. Native SQL Server 2019/2022/2025 qualification remains required.

Microsoft documents that [EXECUTE AS][sqlserver-execute-as]
changes the current session's permission context without replacing its connection.
Fresh [database principal][sqlserver-database-principal]
and [login SID][sqlserver-login-sid]
stamps therefore gate proof reuse; they are neither report fields nor log payloads.

### Re-evaluation Triggers

- Supported engine/protocol changes alter packet, parameter, or planner-memory
  behavior, or qualification measurements exceed the current budgets.
- New model annotations, expression facets, or report fields affect canonical
  identity, serialization compatibility, or privacy.
- A real consumer requires incremental evidence publication or streaming
  inventory and can define its ordering, failure, and retention semantics.

### Decision History

- 2026-08-26: Decision recorded with status proposed.
- 2026-08-26: Existing resource and evidence contracts documented retrospectively without reconstructing historical approval.
- 2026-08-26: Doka-format revision adds numerical boundaries, measurable confirmation, privacy distinctions, and non-constant-memory limits.
- 2026-08-26: Maintainer designated @doka-labs/core-maintainers as the informed audience.
- 2026-08-26: Status changed from proposed to accepted.
- 2026-08-26: Dominic Kalkbrenner confirmed the recorded decision and its existing implementation.
- 2026-08-26: Status changed from accepted to implemented.
- 2026-08-26: Bounded catalog work, immutable definitions, fingerprints, reports, and telemetry privacy are implemented with the referenced regression coverage and measurement boundaries.
- 2026-08-26: Clarified the existing fingerprint boundary for ordinary provider operations; their content identity requires the deployment artifact digest and separate review.
- 2026-08-31: Added the public `IColumn` facet path for property-less JSON container columns while retaining the established scalar property-mapping path and its allocation profile.
- 2026-09-02: Bounded optimizer-visible statements independently from ADO.NET transport batches, propagated EF command timeouts to raw catalog work, and added 100,000-operation mixed-state live qualification.
- 2026-09-02: Capability-gated native batching and added the bounded sequential command fallback for compatible ADO.NET wrappers that do not implement `DbBatch`.
- 2026-09-02: D-009 added 128-row/4,096-cell model-managed operation bounds,
  compact row evidence, canonical value hashing, and explicit non-disclosure of
  keys and managed values in reports, telemetry, and exceptions.
- 2026-09-18: D-013 extended the bounded evidence contract to the independent
  SQLite runtime-catalog benchmark, coverage, large-operation, and package
  qualification gates.
- 2026-10-02: Extended bounded auxiliary transport to independent metadata and
  inventory statements, retaining complete 512-value chunks and SQL Server's
  stricter parameter limit. SQLite captures its invocation-owned catalog with
  five fixed read commands instead of per-table and per-index commands.
- 2026-10-03: Gave SQL Server its own capture shape of eight operations per
  statement and 32 statements per native batch. Sequential connections retain
  the shared 32-operation statement and eight-statement group. Native speedup
  remains unmeasured; embedded names alone do not prevent plan reuse. Classifier
  rows are matched by their ordinal column, so the statements no longer sort, and the
  inventory pass reads a fresh environment/principal/collation stamp before
  reusing a completed identifier verdict within the same active scope, context,
  connection and transaction. Exact references are required. Scope disposal,
  failure, unproven identity and environment/session changes invalidate both
  verdict reuse and prior invariant-rejection suppression. SQL Server fixture
  cleanup retains database ownership until confirmed absence; no model-database
  recovery setting is changed.
- 2026-11-04: Amend benchmark confirmation to use BenchmarkDotNet 0.15.8 for
  Core and every isolated provider, including attribution workloads. Retire
  handwritten timing, median sampling and benchmark comparison budgets while
  preserving workload and structural negative controls. Require all-case `Dry`
  execution/export smoke in CI and native full JSON; invalid configuration,
  generated builds, execution and missing/invalid evidence remain fatal, but
  numeric duration/allocation values never determine success. Full measurement
  jobs provide informational evidence. BenchmarkDotNet 0.15.8's MemoryDiagnoser
  uses `GC.GetTotalAllocatedBytes(precise: true)` under our .NET 10 profile,
  unlike the retired runner's `GC.GetAllocatedBytesForCurrentThread()`.
  This is a measurement-engine choice, not a change to .NET 10's counter APIs;
  see the [pinned implementation][bdn-gc]. Historical reports remain historical
  and are not numerical baselines for the new engine.
  Neither counter establishes peak live or native memory. Resource, privacy,
  transport, live test and product correctness contracts remain unchanged.
- 2026-11-10: Snapshot binary expression literal inputs and public reads so a
  caller cannot mutate an established SQL or fingerprint contract. Trusted
  internal consumers borrow the owned snapshot without repeated array copies.


- 2026-11-19: Aligned last-update metadata, reciprocal amendments, option titles
  and source/navigation format with the current documentation profile. Retained
  the recorded status and historical approval evidence; this migration grants no
  new architectural acceptance or publication authority.
- 2026-12-07: Reference to the native benchmark commands updated; they moved
  to the benchmarks readme. The decision is unchanged.

### Implementation References

- [Binary expression literal ownership](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Expressions/SafeMigrationLiteralOwnershipTests.cs)
- [Catalog query limits](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationCatalogQueryLimits.cs)
- [Catalog batch adapter](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationCatalogBatch.cs)
- [Qualified probe transport](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationCatalogProbeBatch.cs)
- [SQLite set-based capture](../../src/Doka.EntityFrameworkCore.SafeMigrations.Sqlite/Analysis/SqliteSafeMigrationCatalog.Streaming.cs)
- [Sequential fallback integration tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests/Integration/SafeMigrationCatalogBatchIntegrationTests.cs)
- [Catalog-limit tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Analysis/SafeMigrationCatalogQueryLimitsTests.cs)
- [Definition ownership and validation tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Features/Lifecycle/SafeMigrationDefinitionTests.Lifecycle.cs)
- [Model fingerprint implementation](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationModelFingerprint.cs)
- [Annotation fingerprint handling](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationModelFingerprint.Annotations.cs)
- [Operation-order and policy fingerprint tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Features/Lifecycle/SafeMigrationContractFingerprintTests.Lifecycle.cs)
- [Column-facet fingerprint tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Features/Columns/SafeMigrationContractFingerprintTests.Columns.cs)
- [MySQL/MariaDB model-fingerprint tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests/Infrastructure/MySqlModelFingerprintTests.cs)
- [PostgreSQL model-fingerprint tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests/Infrastructure/PostgreSqlModelFingerprintTests.cs)
- [PostgreSQL model-facet tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests/Infrastructure/PostgreSqlModelFingerprintFacetTests.cs)
- [SQLite benchmark](../../benchmarks/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Benchmarks)
- [SQLite large-operation test](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests/Integration/SqliteSafeMigrationIntegrationTests.Performance.cs)
- [Report contract](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationRunReport.cs)
- [JSON writer](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationReportJson.cs)
- [Run-contract tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Features/Lifecycle/SafeMigrationRunContractTests.cs)
- [Telemetry implementation](../../src/Doka.EntityFrameworkCore.SafeMigrations/Diagnostics/SafeMigrationTelemetry.cs)
- [Native benchmark commands](../../benchmarks/README.md#providers-and-resource-ownership)
- [Benchmark workloads and evidence](../support-and-qualification.md#performance-and-memory)
- [Observability and measurement boundaries](../runbooks/observability.md)

### Sources

- [.NET 10 `DbBatch`](https://learn.microsoft.com/en-us/dotnet/api/system.data.common.dbbatch?view=net-10.0) (primary source; retrieved 2026-09-02)
- [.NET 10 `DbConnection.CanCreateBatch`](https://learn.microsoft.com/en-us/dotnet/api/system.data.common.dbconnection.cancreatebatch?view=net-10.0) (primary source; retrieved 2026-09-02)
- [Npgsql batching](https://www.npgsql.org/doc/basic-usage.html#batching) (primary source; retrieved 2026-09-02)
- [MySqlConnector `MySqlBatch`](https://mysqlconnector.net/api/mysqlconnector/mysqlbatchtype/) (primary source; retrieved 2026-09-02)
- [EF Core 10 `GetCommandTimeout`](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.relationaldatabasefacadeextensions.getcommandtimeout?view=efcore-10.0) (primary source; retrieved 2026-09-02)
- [SQLite table-valued PRAGMAs](https://www.sqlite.org/pragma.html#pragfunc) (primary source; retrieved 2026-10-02)
- [BenchmarkDotNet 0.15.8 allocation counter](https://raw.githubusercontent.com/dotnet/BenchmarkDotNet/v0.15.8/src/BenchmarkDotNet/Engines/GcStats.cs) (primary source; retrieved 2026-11-19)

[bdn-gc]: https://raw.githubusercontent.com/dotnet/BenchmarkDotNet/v0.15.8/src/BenchmarkDotNet/Engines/GcStats.cs

- [SQL Server plan-cache documentation](https://learn.microsoft.com/en-us/sql/relational-databases/query-processing-architecture-guide?view=sql-server-ver17#execution-plan-caching-and-reuse) (primary source; retrieved 2026-11-19)

[sqlserver-plan-cache]: https://learn.microsoft.com/en-us/sql/relational-databases/query-processing-architecture-guide?view=sql-server-ver17#execution-plan-caching-and-reuse

- [SQL Server SIMPLE recovery](https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/recovery-models-sql-server?view=sql-server-ver17) (primary source; retrieved 2026-11-19)

[sqlserver-simple-recovery]: https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/recovery-models-sql-server?view=sql-server-ver17

- [SQL Server file initialization](https://learn.microsoft.com/en-us/sql/relational-databases/databases/database-instant-file-initialization?view=sql-server-ver17) (primary source; retrieved 2026-11-19)

[sqlserver-file-initialization]: https://learn.microsoft.com/en-us/sql/relational-databases/databases/database-instant-file-initialization?view=sql-server-ver17

- [SQL Server command timeout](https://learn.microsoft.com/en-us/dotnet/api/microsoft.data.sqlclient.sqlcommand.commandtimeout?view=sqlclient-dotnet-core-6.1) (primary source; retrieved 2026-11-19)

[sqlserver-command-timeout]: https://learn.microsoft.com/en-us/dotnet/api/microsoft.data.sqlclient.sqlcommand.commandtimeout?view=sqlclient-dotnet-core-6.1

- [SQL Server EXECUTE AS](https://learn.microsoft.com/en-us/sql/t-sql/statements/execute-as-transact-sql?view=sql-server-ver17) (primary source; retrieved 2026-11-19)

[sqlserver-execute-as]: https://learn.microsoft.com/en-us/sql/t-sql/statements/execute-as-transact-sql?view=sql-server-ver17

- [SQL Server database principal](https://learn.microsoft.com/en-us/sql/t-sql/functions/database-principal-id-transact-sql?view=sql-server-ver17) (primary source; retrieved 2026-11-19)

[sqlserver-database-principal]: https://learn.microsoft.com/en-us/sql/t-sql/functions/database-principal-id-transact-sql?view=sql-server-ver17

- [SQL Server login SID](https://learn.microsoft.com/en-us/sql/t-sql/functions/suser-sid-transact-sql?view=sql-server-ver17) (primary source; retrieved 2026-11-19)

[sqlserver-login-sid]: https://learn.microsoft.com/en-us/sql/t-sql/functions/suser-sid-transact-sql?view=sql-server-ver17
