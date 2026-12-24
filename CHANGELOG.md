# Changelog

All notable changes to this project are documented in this file. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow the rules in [Versioning](VERSIONING.md).

## [Unreleased]

## [11.1.1] - 2026-12-24

Version 11.1.1 makes column renames work on MySQL when default expressions or
generated columns read the column. Existing public APIs, report schemas and
fingerprints are unchanged; review the
[upgrade notes](docs/guides/upgrading.md#upgrade-to-1111).

### Changed

- `Doka.EntityFrameworkCore.SafeMigrations.MySql` requires
  `Doka.EntityFrameworkCore.MySql` from 11.0.3 instead of 11.0.1.

### Fixed

- On MySQL, renaming a column failed when a default expression or generated
  column read it, although the migration contained the new expression. The
  rename and the dependent definitions now run in one `ALTER TABLE`.
- The MySQL and MariaDB preflight no longer reports a rename or removal as
  ready when a default expression, CHECK constraint or functional index still
  reads the column. The report names the dependency and the next step.
- After a column rename on an existing table, the MySQL and MariaDB preflight
  blocked every later operation on that table. It now continues for supported
  column changes and further renames. PostgreSQL and SQLite also keep more
  evidence about the other columns after a rename.

## [11.1.0] - 2026-12-14

Version 11.1.0 adds typed extension groups to all five packages, qualifies
PostgreSQL 19 instead of 14 and takes the December 2026 servicing release. Existing public APIs, report schemas and
fingerprints are unchanged; review the
[upgrade notes](docs/guides/upgrading.md#upgrade-to-1110).

### Added

- Register versioned typed object groups for online migrations on MySQL,
  MariaDB, PostgreSQL, SQLite and SQL Server.
  Scaffolding records the selected revision. Preflight and verification report
  object drift, and execution checks ownership before applying a group.

### Changed

- `Doka.EntityFrameworkCore.SafeMigrations.SqlServer` requires
  `System.Security.Cryptography.Pkcs` from 11.0.1 instead of 11.0.0, the
  December 2026 servicing release.
- The support matrix adds PostgreSQL 19 and removes PostgreSQL 14, which
  reached its upstream end of life on 2026-11-12.

## [11.0.0] - 2026-12-08

Version 11.0.0 targets .NET 11 and EF Core 11 across all five packages.
Upgrade the application and provider graph together; .NET/EF Core 10 remains
on the separately maintained 10.x line. Review the
[upgrade notes](docs/guides/upgrading.md#upgrade-to-1100), including
model-fingerprint approvals and SQL Server authentication dependencies.

### Changed

- Target .NET/EF Core 11 with SDK 11.0.100, EF tooling
  11.0.0, published Doka 11.0.1 and Npgsql 11.0.0. Retain the existing five
  packages, exact matching own-Core dependency and provider separation.
  This major framework migration requires rebuilding applications against
  the matching provider graph; .NET/EF Core 10 consumers remain on 10.x.
- The MySQL, PostgreSQL and SQLite adapters no longer reference
  `Microsoft.Extensions.DependencyInjection.Abstractions`; on `net11.0` the SDK
  provides it.
- Raise SQL Server's explicit SqlClient minimum to 7.1.2 and PKCS minimum to
  11.0.0. SqlClient 7 moves built-in Azure/Entra authentication into a separately
  selected extension package; SafeMigrations does not force that optional
  dependency on consumers. MySqlConnector minimum 2.6.2 and explicit 3.0.0
  selection remain supported.
- Integrate EF11 migration-assembly registration, latest-migration snapshot
  identity and file-scoped generated source into the normal provider/test graph.
  Retain canonical context ownership, duplicate rejection, replay and fail-closed
  validation. Compare Doka's default charset/collation behavior with and without
  SafeMigrations through the existing isolated native fixtures.
- Normalize canonical EF11 generated migration class names consistently across
  migration and metadata partials while retaining timestamp uniqueness and the
  unchanged migration-history and snapshot IDs. No warning suppression or new
  public overload is required.
- Requalify model-fingerprint goldens for EF11 framework assembly identities in
  closed generic convention annotations. The v1 format and schema/facet ordering
  are unchanged, but persisted EF10 `ExpectedModelFingerprint` pins need review
  against the intended EF11 baseline; do not disable validation or assume
  cross-major hash equality. See the [upgrade notes](docs/guides/upgrading.md#upgrade-to-1100).
- Move the existing BenchmarkDotNet toolchain to its .NET 11-capable
  0.16.0-preview.2 development dependency. Performance/allocation measurements
  remain explicitly requested and informational; no numeric performance gate
  is introduced.
- Release line 11 is developed and released on `main`; line 10 continues on
  `maintenance/10.x`.

## [10.7.4] - 2026-12-07

Version 10.7.4 raises two dependency floors and is the first release through
the shared Doka Labs workflows. Public APIs, migration policies, report
schemas and fingerprint formats are unchanged; review the
[upgrade notes](docs/guides/upgrading.md#upgrade-to-1074).

### Changed

- `Doka.EntityFrameworkCore.SafeMigrations.MySql` requires
  `Doka.EntityFrameworkCore.MySql` `[10.7.1,10.8.0)` instead of
  `[10.7.0,10.8.0)`. Version 10.7.1 fixes an `Include` of several sibling
  collections under split queries; an application that also references
  `Doka.EntityFrameworkCore.MySql.NetTopologySuite` updates it to the same
  version.
- `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql` requires
  `Npgsql.EntityFrameworkCore.PostgreSQL` `[10.0.4,11.0.0)` instead of
  `[10.0.3,11.0.0)`.
- Each package shows its own README on nuget.org, with its features, its
  compatibility, installation, a first migration and examples.
- The supported MariaDB lines are tested against 10.11.20, 11.4.14, 11.8.10
  and 12.3.4.

## [10.7.3] - 2026-11-20

Version 10.7.3 corrects asynchronous resource ownership, cleanup and native
tooling identity through the existing five packages. Public APIs, migration
policies, report schemas, fingerprint formats and .NET/EF Core 10 remain
unchanged. Dependency floors advance; keep all installed SafeMigrations
packages aligned and review the
[upgrade notes](docs/guides/upgrading.md#upgrade-to-1073).
Updating packages alone requires no schema migration or history rewrite.

### Changed

- Refresh SDK 10.0.404, EF Core/DI/dotnet-ef 10.0.15, Testcontainers 4.17.0,
  test SDK 18.12.0, Roslyn analyzers 5.12.0 and the pinned Dependency Review
  5.0.1/Scorecard 2.6.0 Actions. SQL Server publishes PKCS minimum 10.0.15
  because EF Core SQL Server 10.0.15 now requires PKCS 10.x. Refresh existing
  database-line patches and image digests without adding rolling series;
  retain SqlClient 6.1.8 and MySqlConnector 2.6.2 with opt-in 3.0.0 support.
- Raise the MySQL/MariaDB adapter's Doka range to `[10.7.0,10.8.0)` and
  restore the public 10.7.0 package with System.IO.Hashing minimum 10.0.15.
  Retain .NET/EF Core 10, explicit MySqlConnector minimum 2.6.2, provider
  isolation and application-owned opt-in feature configuration. Allow an
  explicitly selected MySqlConnector 3.0.0 without requiring a transport-major
  upgrade for existing 2.x consumers.
- Require explicit final operation tokens on owned asynchronous local functions
  and callbacks while preserving framework signatures and protected cleanup.
  Align source constructors, imports, XML/IDE annotations and solution-shared
  `Built-in: Custom` cleanup settings; Markdown reformatting stays excluded.
  Retain classical public extensions where the current API analyzer cannot
  represent extension blocks without changing the shipped inventory.
- Retain reviewed default-profile lockfiles for all 24 repository projects and
  evaluate CI identity before locked restore. Shipping providers declare their
  existing transport/security floors explicitly instead of relying on implicit
  transitive promotion. Each adapter requires its exact matching own-Core
  version, including candidates, because it consumes Core internals; external
  provider ranges remain independently bounded. Keep installed SafeMigrations versions aligned.
- Make BenchmarkDotNet execution explicitly opt-in, including Dry jobs. Default
  CI retains deterministic benchmark workload/configuration checks without
  launching BenchmarkDotNet; requested execution/export remains validated and
  numeric timing/allocation values remain informational.
- Preserve native clean/noisy catalog, column runtime and migration/replay
  measurements in explicitly selected provider BenchmarkDotNet modes. Ordinary
  tests retain functional oracles without the former statistical loops or
  percentile/budget collector. Core equality and SQL Server capture allocation
  measurements also move to BenchmarkDotNet; no numeric acceptance gate is added.
- Consolidate native image identities in `docker/database-images.Dockerfile`,
  preserving explicit environment overrides, native server defaults, independent
  engine qualification and native x64 SQL Server requirements.
- Reconcile all 20 ADRs with actual update dates, reciprocal relationships,
  exact options, reachable references and explicit historical evidence limits.
  Verify the runnable sample's real streams, output, native SQLite constraints,
  replay and blocked end state through an internal shared entrypoint; no new
  public product API is introduced.

### Fixed

- Verify canonical database images by their immutable repository/digest address
  before qualification, without following republished version tags. Preserve
  the original tagged-pinned image for consumers and reject unavailable pins
  before exporting them to native or merged-coverage jobs.
- Run test bodies and shared-fixture cleanup outside the collection admission
  lock while retaining ownership before execution. Synchronous callbacks no
  longer hold the global gate; cancellation, bounded parallelism and drain-before-cleanup remain enforced.
- Preserve database version identity as quoted YAML text in qualification
  matrices and fixed environment values, so PostgreSQL 15.20 is not coerced
  to 15.2 before strict native tooling validation.
- Correct the SQL Server 2019/2022/2025 image pins to their addressable native
  OCI manifest identities. Verify exact pinned image references before native
  and merged-coverage qualification, without tag fallback or weaker test gates.
- Prevent routine Dependabot SDK and framework-major proposals on main as well
  as maintained lines, including the separately named `dotnet-ef` NuGet tool.
  Retain current-major servicing, independently versioned
  tools/transports and the stricter maintenance/preview prerelease ceilings.
- Allow qualification-only release-line rehearsals to use an unused canonical
  same-major version without changing a released source snapshot's version or
  changelog. Keep publication admission, public-version absence and exact-source
  checks intact. Isolate release-line test scenarios from live activation and
  toolchain data while retaining real configuration integrity checks, so the
  main/11 and maintenance/10 cutover needs no fixture-repair patch.
- Await actual owned analysis/recovery/disposal work before releasing its command,
  transaction or connection. Preserve primary work/cancellation identity when
  cleanup also fails, retain cleanup-only errors and session quarantine, and
  remove observer-only deadlines that could abandon native ownership. Native
  command timeouts remain distinct and unchanged.
- Reject unproven SQL Server application-lock status and quarantine failed scope
  release without disposing caller transactions or masking the first known work
  failure. Retain secondary cleanup evidence through synchronous and asynchronous
  scope disposal.
- Check native server identity before EF tooling selects its provider profile or
  scaffolds migrations. Reject mismatched, missing or malformed version evidence
  while preserving native client budgets, cleanup and sanitized diagnostics.

## [10.7.2] - 2026-11-11

Version 10.7.2 corrects native expression identity, temporal values and catalog
comparison across the existing five packages. Public APIs, dependency floors,
.NET/EF Core 10, report schemas and fingerprint formats remain unchanged from
10.7.1. Corrected captured numeric-default identities can change affected
contract fingerprints; review and renew those approvals as described in the
[upgrade notes](docs/guides/upgrading.md#upgrade-to-1072).
Updating packages alone requires no additional database migration or history rewrite.

### Changed

- Render larger SQL templates as readable C# raw strings across providers,
  tests, benchmarks and engineering consumers. Preserve literal contents,
  interpolation order, parameter ownership, native markers and transport limits;
  update intentional command-layout expectations without normalizing SQL values.
  Keep C# checkouts on LF and apply scoped source cleanup. This refactor claims
  no measured performance improvement and adds no public API or runtime dependency.

### Fixed

- Validate provider-analysis enum inputs without rebuilding weak runtime metadata
  after garbage collection. Preserve every declared value, invalid-input rejection,
  validation order and independent result ownership; measure the post-GC constructor
  through informational BenchmarkDotNet diagnostics rather than a functional budget.
- Move prepared projection and related allocation measurements into the existing
  BenchmarkDotNet suites. Remove sampled heap-byte pass/fail budgets from
  functional tests while retaining exact results, SQL, reference ownership,
  post-GC behavior and structural safety limits. Allocation and timing values
  remain informational; invalid execution or evidence still fails qualification.
- Recognize SQL Server cancellation-test acquisition statements and operation
  guards independently of SQL layout, without treating quoted values or names
  as executable markers. Cover real generated runtime, script and idempotent
  commands while retaining the existing native cancellation and recovery checks.
- Recognize native MySQL parentheses for nested associative AND/OR chains in
  CHECK constraints, strict table completeness and generated-column comparisons.
  Preserve equivalent MariaDB Boolean-group spellings and required OR-group
  parentheses under AND so a genuinely different CHECK cannot match. Retain
  exact predicate order, identifier/literal roles and existing drift policies.
- Preserve native function, type, operator and numeric-token roles when
  capturing EF SQL defaults instead of silently reinterpreting quoted names.
  Unsupported source stays opaque at the existing provider boundary. Captured
  numeric-default contracts now bind their preserved source tokens; fingerprint
  format and report schemas are unchanged, but affected approvals must be
  regenerated and reviewed rather than reusing the former digest.
- Snapshot binary expression literals on input and public value access, while
  internal read-only consumers reuse the owned snapshot. Caller mutation can no
  longer change an already constructed definition, equivalence or fingerprint.
- Compare complete temporal default values without losing duration days/signs
  or fractional seconds, including MySQL typed TIME expression defaults.
  Preserve native display settings, default-only safe repair and target precision;
  DateTime target conversion follows the engine's current SQL mode. Exact
  zero-fraction MySQL-family temporal types recognize their native spelling.
  PostgreSQL clock-time bindings retain the valid 24:00 endpoint and reject
  out-of-domain values; finite date endpoints cannot impersonate infinities.
  Generated temporal constants, CHECKs and index keys recognize finite native
  output and precision-cast forms. Invalid literal mappings fail closed before
  native evaluation; genuine provider value converters retain their mappings.
- Match PostgreSQL expression keys and partial predicates using native,
  relation-aware spellings and require the resolved visible collation identity.
  MySQL functional-key comparison now shares native display and byte-exact
  literal-role matching without admitting unproven functional-key creation.
- Read SQLite index owners, key lists, declared collations and constraint names
  at their actual quoted/depth-aware grammar positions. Preserve double-quoted
  default values, recognize proven structural index equivalence and retain real
  literal, operator and collation drift, including during rebuild and replay.
- Render SQL Server predicates correctly in scalar computed/default consumers
  while preserving UNKNOWN and CHECK predicate roles. CHECK dependency parsing
  no longer treats string contents as unsupported identifier quoting. Retain
  provenance, native dependency refusal and required x64 qualification.
- Complete an already admitted release from its original qualification and
  package bytes through an explicit protected completion-only workflow mode.
  Preserve original tag, run, artifact and admission identities; recheck current
  authority, signatures, provenance, public package content and the exact existing
  Release before immutable publication. Never rebuild or upload packages, create
  tags, replace assets or mint NuGet credentials in this mode. Correct artifact
  download negotiation on retries and restore the one-hour NuGet readback window
  with a sufficient publisher job budget and explicit pending-state diagnostics.

## [10.7.1] - 2026-11-09

Version 10.7.1 preserves explicit InnoDB contracts and corrects atomic SQLite
table retirement and rebuild order. All five packages retain .NET/EF Core 10.
The fixes use existing public APIs; public signatures, cancellation requirements,
report schemas and fingerprint formats remain unchanged from 10.7.0. The
MySQL/MariaDB adapter requires Doka 10.6.5.
Review the [upgrade notes](docs/guides/upgrading.md#upgrade-to-1071)
before deploying existing or newly scaffolded migrations. Updating the packages
alone does not require an additional database migration or rewrite history.

### Changed

- Raise the MySQL/MariaDB provider's Doka dependency to `[10.6.5,10.7.0)`
  and restore the published maintenance package. Retain the public migration
  SPI, transport minimums, provider isolation, GUID storage and migration history.
- Update SHA-pinned setup-dotnet to 6.1.0 and CodeQL SARIF upload to 4.39.3.
  Refresh the rebuilt MySQL and PostgreSQL image digests while preserving
  server patch versions, supported engine lines and required qualification gates.
  Keep serviced dependency floors, provider isolation and SDK selection unchanged.
- Align Rider formatting and simplify verified C# patterns, conditionals,
  reference qualification and redundant initialization across Core, providers,
  tests and benchmarks. Complete XML documentation and preserve linked-source
  compilation, exact numeric/nullable semantics and cleanup ownership. This
  cleanup claims no measured performance improvement or migration-policy change.

### Fixed

- Complete owned concurrent test operations before releasing their contexts,
  transactions, cancellation sources and fixtures, including observer, rollback,
  cancellation-callback and post-drain cleanup failures. Retain original failures
  and additional cleanup causes. Replace load-sensitive admission/coordination
  cutoffs with actual producer and barrier-state evidence. Correct the existing
  internal SQL Server dependency-interface dispatch; public APIs remain unchanged.
- Remove verified private dead state and redundant test declarations while
  retaining runtime input guards, reflection-based consumers, enum values,
  exact provider overload selection and native type-size boundaries.
- Preserve explicitly configured InnoDB table metadata through safe scaffolding,
  immutable capture, native DDL and catalog verification. Strict and legacy
  convergence retain the authored engine requirement through the existing typed
  table callbacks, without adding public factory overloads. Failed callbacks,
  invalid operation counts and rejected snapshots remove their owned appended
  operations without discarding an earlier migration prefix. Unrelated provider
  metadata and unsupported engines remain rejected without automatic conversion.
  Normalize only certified historical table/key metadata on identity-only
  DROP/RENAME operations so generated Down and replay remain usable.
- Support removal of foreign keys on SQLite tables that are proved to retire
  in the same atomic structural batch, including populated private FK cycles
  absent from the final target model. Retain policy, surviving-reference,
  artifact-ownership, rollback and FK-mode restoration checks; unrelated
  missing-model rebuilds remain unsupported. Safe rebuilds preserve retained
  native column order unless explicitly overridden by model `ColumnOrder`;
  fresh/recreated and ordinary EF lifetimes keep native provider semantics.

## [10.7.0] - 2026-11-06

Version 10.7.0 requires explicit cancellation tokens on owned asynchronous
APIs, adopts BenchmarkDotNet for engineering measurements and updates the
MySQL/MariaDB adapter to Doka 10.6.4. All five packages retain .NET/EF Core 10.
Removing public optional-token defaults is source-breaking. Retaining the
10.x package major is an intentional exception to strict SemVer; review the
[upgrade notes](docs/guides/upgrading.md#upgrade-to-1070) before
recompiling or invoking these APIs through late binding. Migration policies,
SQL, report/fingerprint formats and historical migrations are unchanged;
no database schema migration is required solely for this upgrade.

### Changed

- Raise the MySQL/MariaDB provider's Doka dependency to `[10.6.4,10.7.0)`
  and refresh its lockfile to the published bug-fix package. Retain existing
  transport minimums, provider isolation, GUID storage and migration history.
- Require an explicit `CancellationToken` on repository-owned asynchronous
  methods, including the public runner and provider-analyzer contracts.
  Extend explicit propagation to ordinary asynchronous helpers and owned action
  delegates that previously had no token parameter.
  Allow same-operation local functions to capture the enclosing cancellation
  scope; retain explicit callback and independent-operation token contracts.
  Existing source callers that omitted the argument must pass their operation
  token or deliberately select `CancellationToken.None`. This is a source
  compatibility break; existing binary signatures, policies, SQL, reports and
  migration history are unchanged. Framework-owned EF/ADO.NET overrides retain
  their external signatures, as do framework-controlled test/benchmark entry
  points. Deliberately uninterruptible cleanup/recovery helpers remain tokenless
  where required and retain their independent completion boundaries.
- Replace the handwritten benchmark timers, samplers and comparison budgets
  with BenchmarkDotNet 0.15.8 across Core and the four isolated providers.
  Preserve default workload coverage, maintenance/column attribution and
  optional native SQL Server diagnostics with native full JSON export.
  CI and release qualification use complete `Dry` execution/export smoke,
  not statistical performance gates. Configuration, build, execution and
  missing/invalid evidence failures remain fatal; numeric duration/allocation
  values never determine success. Historical thread-local allocation reports
  are not directly comparable with the new process-wide managed allocation
  measurements on .NET 10. This benchmark-only change adds no published
  runtime dependency or public API.
- Align repository C# and EditorConfig formatting with the shared Rider
  conventions, retaining linked-source compilation through central imports.
  This cleanup does not change migration policies or SQL payloads.

### Fixed

- Keep newly dispatched maintenance children observable while their initial
  display title resolves, including after execution starts or completes
  successfully. Retain the existing visibility/workload bounds, immediate
  source-identity rejection, exact final correlation and successful required-job
  checks for audits and qualification. Retain categorized title/status evidence
  before rejection without storing remote text; unsuccessful children fail
  without waiting for presentation metadata. Treat completed children with a
  missing conclusion as bounded pending results, not confirmed failures; never
  accept them or reset the visibility/result/workload deadlines.
- Refresh the explicit dependency graph from protected main after merges.
  Keep read-only restore separate from snapshot publication and serialize
  writers with live-tip revalidation so stale PR baselines cannot replace a
  newer main graph. The capture restore reports existing advisories as
  warnings instead of failing, so a main revision that still carries one can
  publish the accurate graph that supersedes its stale snapshot; advisory
  retrieval failure, restore failure and every other warning remain fatal,
  and the maintenance audit keeps reporting the advisory itself. This is
  workflow-only; published packages are unchanged.

## [10.6.1] - 2026-10-29

Version 10.6.1 updates all five packages with serviced dependency floors and
reliable release-line maintenance. Public APIs, migration policies, report
schemas, fingerprint formats and historical migrations remain unchanged from
10.6.0. The target remains .NET/EF Core 10. Review the
[upgrade notes](docs/guides/upgrading.md#upgrade-to-1061) for the
consumer-visible dependency minimums. No database schema migration is required.

### Changed

- Promote the existing provider transports to published minimums:
  MySqlConnector 2.6.2 for MySQL/MariaDB and SqlClient 6.1.8 for SQL Server.
  Keep PKCS 9.0.22 and exact SNI/NativeInterop license exceptions unchanged;
  no transport is introduced into Core or another provider. SqlClient now
  enforces an explicit `HostNameInCertificate` on its managed-SNI path;
  correct mismatched certificates rather than bypassing validation.
- Group shared build/package properties by responsibility without changing
  package versions, compatibility ranges, overrides or provider isolation.
  Keep NU1901-NU1904 visible as warnings for local development; GitHub workflows
  and explicit local release, consumer and SBOM qualification retain fatal
  audited restores. Failed advisory retrieval and unrelated warnings remain
  errors; no advisory is suppressed or declared fixed by this exception.
- Prefer omitting unnecessary arithmetic parentheses in editor suggestions;
  retain the existing source formatting without a whitespace rewrite.
- Update the .NET 10 SDK to 10.0.403, EF Core/dependency-injection minimums and
  dotnet-ef to 10.0.14, and the SQL Server-only PKCS minimum to 9.0.22. Refresh
  MySQL/MariaDB and PostgreSQL image digests within the existing engine matrix;
  retain current Action, SQL Server image, SBOM and test-framework pins. Keep
  .NET 11 and additional release-line activation outside this update.

### Fixed

- Keep historical Dependency Review base snapshots capturable when an update
  fixes their existing dependency advisories. Preserve visible advisory warnings
  on base only; retain audited locked restore, fatal retrieval/restore failures,
  strict PR-head capture and the independent final review gates.
- Keep disposable NuGet HTTP-cache files outside retained maintenance audit
  artifacts and clean them after successful or failed scans. Preserve fatal
  advisory/restore checks and raw diagnostic reports instead of failing a
  clean audit while uploading colon-bearing cache filenames.
- Bound initial visibility of the exact dispatched maintenance run without
  weakening completed source, correlation or producer checks. Retain safe
  HTTP/identity failure categories so coordinator failures no longer discard
  the evidence needed to distinguish API visibility from a failed workload.

### Security

- Raise the MySQL/MariaDB provider's Doka dependency to `[10.6.3,10.7.0)`.
  Its published MySqlConnector minimum is 2.6.1, addressing
  [GHSA-473q-m89c-ghf8](https://github.com/advisories/GHSA-473q-m89c-ghf8),
  and its System.IO.Hashing minimum is 10.0.14. Preserve provider isolation,
  GUID storage and historical migrations.

## [10.6.0] - 2026-10-25

Version 10.6.0 updates all five packages. This minor release adds public
searched-CASE expressions, certified generated-column/CHECK support,
lossless signed-integer upgrades and authorized release lines. It corrects
ordered column/index/DROP proofs and deep-expression traversal, reduces measured
allocations, and updates the qualified dependency baseline. Captured
computed/CHECK contract fingerprints can change: review and renew affected
approval artifacts before use, without rewriting historical migration source
or bypassing mismatch checks. See the
[upgrade notes](docs/guides/upgrading.md#upgrade-to-1060).
Timing evidence is informational.

### Added

- Qualify explicit lossless signed-integer widening on MySQL/MariaDB and
  PostgreSQL under `RepairIfSafe`, with exact native source, unchanged ancillary
  facets and provider-specific storage/dependency checks. Keep narrowing,
  unsigned conversion, generated values and unproven sources outside this path.
- Add immutable searched-CASE expressions and bounded EF computed-column SQL
  capture. Preserve ordered conditions/results, optional ELSE, typed
  two-argument SQL Server CONVERT and complete expression traversal instead of
  retaining supported generated expressions as opaque SQL. Keep unsupported
  grammar and provider-specific type, determinism, storage and index gates
  fail-closed.
- Retain validated original computed/CHECK SQL and numeric-token provenance
  alongside its parsed structure. Native DDL, comparison and fingerprints do
  not silently replace provider literal typing with CLR-derived casts.
  Preserve dialect provenance and reject uncertified quoting, function/type
  roles or lossy native catalog displays instead of trusting arbitrary SQL.
- Support required MariaDB and SQL Server generated results only through
  separate bounded semantic non-null proofs while retaining their actual
  native nullable metadata. Verify supported operand/type bindings without
  application-row scans; do not inject defaults, helper CHECKs or persistence.
  Qualify PostgreSQL generated CASE operands against supported native built-in
  types and SQL Server computed columns/indexes against native compilation,
  physical metadata and effective session requirements.

### Changed

- Pin every repository-defined GitHub-hosted Linux job to the x64 `ubuntu-26.04` image,
  including qualification, publication, dependency review and maintenance.
  Keep the .NET 10 SDK selection, engine images, timeouts and performance
  budgets unchanged. Retain actual historical measurement attribution and
  require complete hosted qualification rather than treating local ARM checks
  or the label change as new native evidence.
- Support explicitly authorized release lines through the existing five-package
  pipeline, with branch-owned qualification, qualification-only execution,
  current protected-main publication authority and exact same-run recovery.
  Serialize publishers across lines and retain monotonic stable Latest,
  historical provenance and the existing thirteen public release assets.
  Extend registered-line PR checks and active-line scheduled qualification,
  dependency targeting and transitive vulnerability audits. Keep only main/10
  active, maintenance/10.x inactive and the .NET 10 toolchain unchanged.
- Change contract fingerprints for successfully parsed EF computed-column and
  CHECK definitions by retaining their original SQL spelling and numeric-token
  provenance. Review affected migration artifacts, regenerate their stored
  `SafeMigrationContractFingerprint` values and reapprove them before use; do
  not reuse earlier approvals, disable mismatch checks or rewrite historical
  migrations. Ordinary SQL defaults, opaque/unparsed expressions, explicit
  uncaptured definitions and provider-owned operation fingerprints retain
  their existing encoding; this is not a relational model-fingerprint format
  change.
- Retain exact authored spelling when comparing parsed CHECK definitions.
  Whitespace or redundant-parenthesis differences can therefore be
  `Different`, not `Unsupported`, even when their parsed trees agree.
  Computed-column source was already compared exactly and remains ineligible
  for automatic repair when that source differs. Review the intended authored
  contract; provider-certified native catalog normalization does not make
  arbitrary source changes equivalent or authorize a policy bypass.
- Raise the MySQL/MariaDB provider's published Doka dependency to
  `[10.6.2,10.7.0)` and qualify against public 10.6.2. Its complete physical
  index-budget convention can change implicit indexed string/binary lengths;
  review newly scaffolded model differences without rewriting existing
  migrations. Retain the public migration SPI and other providers' dependency
  isolation. Doka's transitive System.IO.Hashing minimum becomes 10.0.13.
  The 10.6.2 floor also preserves explicit GUID SQL defaults through provider
  model differences and scaffolding instead of layering implicit client GUID
  generation over them. Explicit application generation choices and historical
  migration metadata remain authoritative. It includes GUID-default metadata
  fixes for secondary Entity Splitting tables and shared defaults; no historical
  migration rewrite, GUID storage conversion or schema migration is implied.
- Reject captured native expressions whose identifier keywords, cast targets,
  function/operator bindings, dialect roles or catalog identity cannot be
  proved. Pending operations previously accepted through weaker assumptions
  can now be classified `Unsupported`; do not treat every refusal as invalid
  native SQL or bypass it with another policy. MySQL/MariaDB generated clocks
  remain outside the deterministic product contract, including MariaDB virtual
  forms that native SQL permits. Ordinary clock defaults remain unchanged.
  Preserve native source-dependency restrictions on MySQL generated-column
  renames and SQL Server CHECK/computed dependencies instead of reporting a
  projected rename as safe before a native refusal.
- Reject source-column removal while a generated dependent survives, before
  target DDL. Keep explicit dependent-first removal, unrelated removals and
  missing-source no-ops; never cascade generated columns automatically.
  Unproved dependency evidence remains unsupported. This also
  prevents PostgreSQL 14's native automatic removal of a generated dependent.
  On MySQL, a pending DROP can now be unsupported when its owner has generated
  members but neither a complete operation-bound model candidate nor an earlier
  explicit generated contract can be certified against native metadata.
  PostgreSQL repeats the DROP classifier under an explicit owner lock; missing
  lock authority, stale runtime snapshot semantics or an inherited/partition
  hierarchy remains unsupported without changing rights or isolation.
- Raise EF Core and dependency-injection minimums to 10.0.13; these are visible
  in published NuGet dependency contracts. Update the SDK to 10.0.402,
  dotnet-ef to 10.0.13, FsCheck.Xunit to 3.6.0, Microsoft.NET.Test.Sdk to 18.11.0,
  xUnit's Visual Studio runner to 4.0.1, Scorecard to 2.5.0 and CodeQL to
  4.39.1. Refresh qualification image patches/digests within every existing
  MySQL/MariaDB, PostgreSQL and SQL Server series, and synchronize local defaults
  and tooling. Preserve .NET 10 and the qualified runner contract; keep product
  version selection separate from dependency maintenance.
- Lock the SQL Server graph to SqlClient 6.1.7 and SNI.runtime 6.0.3. Retain
  the patched PKCS 9.0.21 minimum and provider dependency isolation. Update only
  the existing exact-version SNI license exception after confirming identical
  vendor license bytes; do not broaden its development/testing or no-bundling
  boundaries.
- Use MariaDB 12.3.3 for local integration and design-time defaults and the shared
  CI coverage/tooling engine. Retain explicit overrides and every existing
  supported engine matrix cell without changing consumer configuration.
- Organize provider and Core responsibilities into same-type partials with
  repository-owned IDE nesting. Separate independent test contracts while
  retaining shared container lifetimes, isolated database ownership and
  migration/replay scenarios.
- Reduce prerequisite, MySQL/MariaDB backfill, PostgreSQL data-probe and repeated
  SQLite model-artifact construction allocations without changing SQL, policy,
  report, history or proof-lifetime contracts. Performance timing remains
  informational; source-bound attribution is documented in CONTRIBUTING.

### Fixed

- Preserve SQL Server Unicode literal contents through native line-continuation
  parsing, including catalog identities and nested dynamic statements. Retain
  exact object names and reject real default drift instead of matching a
  continuation-collapsed alias. Bind expression-valued procedure arguments
  through private variables. Preserve valid schema and rename baselines for
  line-bearing names without changing ordinary literal fast paths or
  schema-transfer semantics.
- Reuse already compiled migrations for every shared provider bundle build.
  Avoid a non-RID locked restore after an earlier RID publish changes copied
  lockfiles, without disabling CI lock validation or changing source locks.
- Preserve SQL Server guarded payloads through EF's line normalization,
  continuations, GO handling and idempotent indentation. Cover exact authored
  long CRLF defaults, quoted identities, managed-data mutation and replay while
  retaining private scopes, strict drift checks and the ordinary fast path.
- Preserve exact PostgreSQL multiline literals through guarded baseline SQL
  and EF's idempotent history framing. Keep generated CASE catalog comparisons,
  defaults, comments, backslashes and dollar-delimiter payloads unchanged across
  real script execution and replay, without normalizing expressions or relaxing
  mismatch rejection.
- Close provider tooling qualification gaps between direct operation tests and
  actual CLI, native-script and Migration Bundle execution. Execute the shared
  server SQL artifacts, qualify freshly scaffolded strict/legacy contracts and
  independently read back their schema, history, generated behavior and CHECKs.
  Reject unrelated SQLite script errors and incomplete consumer databases;
  bound native SQL Server requests and surface owned cleanup failures without
  replacing the original execution error. Keep product safety policies intact.
- Execute SQL Server tooling scripts with ODBC sqlcmd quoted identifiers
  explicitly enabled. Cover both client paths, all three engine profiles and
  Strict/LegacyConvergence normal/idempotent script replay without weakening
  computed-index SET guards, failure propagation or owned cleanup.
- Isolate the provider-budget test contexts from EF's global service-provider
  cache. Preserve physical-key rejection and native replay checks when other
  parallel tests use many legitimate provider profiles, with explicit root
  ownership and synchronous/asynchronous cleanup instead of warning suppression.
- Retain independently qualified column-source evidence across accepted index
  removals and safe sibling transitions. Support interrupted upgrade prefixes
  and idempotent replay without restoring invalidated index/key evidence or
  weakening opaque-operation, data, foreign-key and trigger boundaries. SQLite
  retains exact physical `INTEGER` matches without authorizing a store-type change.
- Include incoming foreign keys owned by another database in MySQL/MariaDB's
  column-transition dependency guard, including existing string and Boolean paths.
- Preserve SQL Server's existing null-as-empty wrapped-predicate rendering while
  still rejecting null required scalar expressions before guard generation.
- Attempt every SQL Server test-local database release when cleanup fails,
  preserving aggregate errors and ownership of failed leases for retry.
- Preserve provider-certified unchanged MySQL/MariaDB column facts across
  independent sibling-column removal instead of rejecting every later alter,
  replacement primary key or index as unknown. Check replacement key NULLs
  and duplicates independently of the old primary key before destructive
  removals. Keep unknown dependent-index identities and prospective generated
  values explicitly runtime-validated, with their actual preceding operation
  origin and all mandatory execution guards; do not assume UUID uniqueness.
  Retain independently certified nullability-only source facts when resuming
  after the old key and sibling column were already removed; recheck invalid
  replacement NULLs and duplicates rather than borrowing the removed key.
  Recognize MariaDB's implicit NULL-default removal only with exact source
  nullability/default-kind evidence and a safe non-data Ensure repair; keep
  arbitrary default, type, collation and generation changes ineligible.
- Bound large SQL Server direct catalog statements separately from transport
  batches to avoid compiling oversized combined matchers. Keep all operations,
  source limits, delayed scopes and exact result validation; omit identity and
  default metadata joins only when native absence facets prove they are not
  needed. Timing evidence remains informational, with no timeout increase.
- Preserve validated SQL Server collation tokens in live, authored and computed
  output compiler definitions instead of rejecting valid character expressions
  through invalid bracketed COLLATE syntax. Keep malformed names and schema
  qualifiers fail-closed, including direct projected-index proofs. Compile
  case-sensitive test fixtures only after their database-collation command
  completes.
- Resolve exact PR base/head dependency graphs before review, including
  Dependabot and forks, in independent read-only, cache-denied PR jobs.
  Keep the trusted automatic/manual receiver data-only and independently
  validate source-run/attempt, successful producers and immutable artifact-ID
  handoff before metadata-only submission and a PR-head-bound verdict. Approve the
  existing PostgreSQL SPDX identifier without adding a Doka waiver or weakening
  complete-snapshot, vulnerability or exact native-license-version checks.
  Allow first deployment through an explicit existing-CI dispatch from the
  reviewed current PR head, using the same pipeline and all required checks.
- Align repository workflow tests with protected policy-selected release-line
  admission instead of requiring the obsolete main-only PR event filter.
  Keep target-base authorization and the complete qualification checks blocking.
- Isolate generated-column test service providers from EF's process-wide
  provider cache and declare UTF-8 only in tests whose literals require it.
  Preserve native fixture defaults, distinct server/canonical profiles,
  parallel ownership and warning enforcement across the engine matrix.
- Allow independent MariaDB column DROPs when the full native generated
  expressions prove the physical source name absent, even without a complete
  model candidate or with unrelated surviving-member facet drift. Keep all
  native identifier encodings, actual dependencies, projection lifetimes and
  runtime/script checks; never treat this as an empty generated set. Scope
  generated-dependency catalog probes to the native owner without enumerating
  unrelated databases or weakening exact owner identity.
- Keep missing MariaDB column DROPs as no-ops when only an accent-distinct
  physical identifier exists. Use the same native identity for classification,
  dependency qualification and postconditions; retain native case aliases.
- Preserve an exactly matching opaque SQLite generated expression during an
  independent owned DROP rebuild when native identifier scanning proves no
  source reference. Keep differing expressions, unknown bindings and all
  physical ownership/facet checks blocking.
- Preserve SQLite identifier boundaries next to comments and quoted tokens.
  Use native whitespace rules in catalog capture, scanning and comparison so
  high-byte identifier content cannot be erased or rebound by generic parsing.
- Traverse deep public SQL expression trees without recursive managed-stack
  growth in Core inspection, comparison, fingerprinting and renaming, and in
  provider rendering and proof paths. Preserve SQL, hashes, operand order,
  short-circuit behavior and existing parser/native capability limits rather
  than imposing a new tree-depth rejection.
- Preserve generated-column store type, collation and nullability in SQLite
  fresh safe tables and owned rebuilds instead of rejecting the adapter's own
  output at postcondition verification. Keep physical drift detection,
  transactional rollback and the rejection of direct STORED-column additions.
  Scope rewriting to accepted safe owners/lifetimes; ordinary provider-owned
  DDL retains native behavior even in mixed streams.
- Preserve successfully parsed generated CHECK structure through scaffolded
  helpers, inline model constraints and normalized EF operations. Supported
  comparisons no longer become opaque again between source generation and
  runtime analysis. Unrecognized SQL and unrelated provider capability gates
  remain rejected.
- Verify certified column-renaming streams against the transformed complete
  final table contract rather than requiring obsolete generated-expression
  identifiers. Keep unrelated column, key, CHECK and provider drift visible;
  an arbitrary add/alter or unproved owner lifetime cannot discard an earlier
  strict-table postcondition.
- Retain independent native DROP blockers after an unchanged source-column
  confirmation. SQL Server constraint/index dependencies and SQLite retained-FK
  rebuild violations cannot become applicable merely through projected source
  presence. Exact accepted dependency removals and current owner/row lifetimes
  remain separate evidence; expired facts require fresh runtime validation.

## [10.5.0] - 2026-10-15

Prepare stable 10.5.0 for all five packages. This release adds actionable
diagnostics, optional MariaDB native UUID support through Doka 10.5, exact
persisted-default checks and isolated parallel provider tests. Existing
migration source, policies, fingerprint formats and history remain
unchanged. Consumers must account for new report schemas, owned MySQL/MariaDB
exception transport, the Doka dependency floor and default reclassification
described below. Source preparation is not publication evidence: the complete
hosted/native matrix, coverage, tooling, five primary/symbol pairs, provenance,
SBOM and public readback remain required. Timing comparisons are informational.

### Added

- Support opt-in MariaDB native `uuid` columns through Doka 10.5, including
  16-byte row/index budgeting, keys, foreign keys and model-managed Guid data.
  Keep unsupported engines, index prefixes and implicit GUID storage conversions
  rejected; existing Binary16 and Char36 defaults are unchanged.
- Add shared, bounded operation identity and human-readable diagnostics across
  SafeMigrations failures. Include authored schema/table/member, FK principal,
  rename endpoints, known operation/migration context, established reason and
  corrective guidance without new data scans or automatic preflight.
- Add assessment owner identity and explanations to canonical report schema 4
  and filtered view schema 3; retain older packaged schemas and existing code,
  fingerprint, objectName, ordering and selection semantics. Add streaming
  `SafeMigrationReportText` summaries with explicit total and omitted counts.
  Update schema validators and rebuild consumers of the compiled
  `SafeMigrationRunReport.CurrentSchemaVersion` constant; existing public
  signatures remain available.

### Changed

- Raise the MySQL/MariaDB provider's Doka dependency to `[10.5.0,10.6.0)` and
  lock qualification to published 10.5.0. Native UUID remains explicit and
  requires MariaDB 10.7 or later within the qualified engine matrix. Doka also
  changes implicit application-owned 16-byte binary mappings to `varbinary(17)`;
  consumers must review newly scaffolded schema changes rather than treating
  this dependency update as an automatic data or storage-format migration.
- Reassess existing default identity exactly. MySQL generated string defaults
  containing backslash, quote, NUL, newline, carriage return or Ctrl-Z no longer
  qualify as matching merely from their SQL-mode-dependent display. Strict
  `ThrowIfDifferent` can therefore reject previously accepted defaults; an
  otherwise eligible explicit default-only `RepairIfSafe` operation can replace
  their serialization without changing existing rows. Structured function
  defaults now match the engine's compact argument separators. Exact binary
  checks can also reject previously accepted truncated MySQL prefixes or
  ambiguous legacy MariaDB text. Review such differences explicitly; this update
  does not rewrite historical migrations or broaden repair permissions.
- Translate only positively correlated MySQL/MariaDB owned runtime assertions
  into `SafeMigrationExecutionException`, preserving the exact native cause
  after Doka cleanup. Consumers catching those assertions as `MySqlException`
  must handle the new typed failure. Ordinary native errors, cancellation and
  provider recovery failures remain unchanged. Generated scripts emit bounded
  diagnostic results before their native assertion.
- Enrich PostgreSQL, SQL Server and SQLite guard messages while retaining
  native guard identities, SQLSTATEs/error numbers, scope ownership and rollback
  contracts. Improve setup, scaffolding, model-contract and internal-invariant
  guidance without changing decisions or inferred migration history.
- Remove row identifiers from SQLite-authored foreign-key integrity diagnostics;
  display only bounded structural ownership and relationship context.
- Run independent provider test classes against assembly-owned containers and
  isolated databases instead of serializing large partial suites or starting
  a server per class. Share runner configuration with Rider and CLI, release
  test-owned resources promptly, and isolate only process-wide observers and
  measurements. Preserve test coverage, native platform boundaries and required
  qualification; elapsed-time comparisons remain informational.

### Fixed

- Preserve exact string-default bytes across MySQL/MariaDB table reopening and
  SQL-mode changes. Render known structured string defaults and literal TEXT
  defaults through UTF-8 hex conversion before native create/add/alter/repair
  generation, and compare the persisted expression exactly. Keep opaque SQL,
  GUID/numeric/temporal mappings and existing repair capability boundaries
  unchanged.
- Validate MySQL binary literal defaults against their exact native value,
  not catalog text truncated at NUL. Preserve literal `DEFAULT(column)`
  semantics, qualify native probes before binding identifiers and refresh
  operation-local evidence after DDL without scanning table rows. Keep exact
  generated-expression identity separate from literal defaults and clear
  acquired proof state on failure or cancellation. Preserve MariaDB defaults
  through binary hex conversion, including older catalogs that otherwise
  serialize escaped or lossy text. Do not confuse a real question mark with
  non-UTF-8 bytes replaced by legacy catalog conversion.

## [10.4.11] - 2026-10-14

Prepare stable 10.4.11 for all five packages. This patch combines independently
captured live prerequisites with accepted ordered column/key lifetimes and
current row proofs, so valid nullable-column/index/FK streams do not require
redundant principal convergence. It corrects related native owner, supporting-
index, CHECK and index-input contracts without rewriting historical migrations.
Public signatures, policy selection, fingerprint formats, report schemas and
migration history remain compatible. The SQL Server PKCS dependency minimum
is raised to its patched version; other production ranges remain unchanged.
Earlier atomic concurrency and recovery guards remain in place. Source
preparation is not publication evidence: the full hosted/native matrix, coverage, tooling, exact
five-package primary/symbol set, provenance, SBOM and public readback remain
required. Timing comparisons remain informational; functional, cancellation,
invalid-evidence and artifact-write failures still block.

### Fixed

- Preserve independently captured MySQL/MariaDB column sources through accepted
  PRIMARY/FK removal and ordinary nonunique BTREE creation. A same-layout
  nullable `AlterColumn` or `EnsureColumn` no longer becomes structurally unknown
  merely because its old composite PRIMARY was removed first. Keep intrinsic
  column evidence separate from candidate-key and row lifetimes; retained or
  recreated PRIMARY membership, source drift, writes and opaque changes cannot
  acquire repair permission. Runtime rechecks the physical key and exact source
  before DDL. Cover existing/missing supporting indexes, populated owners,
  interrupted-prefix recovery, reruns and adversarial execution-time changes.
  Recreated owners derive safety from their new accepted definitions, not the
  previous owner's captured physical or row certificate.
- Complete sparse ordered constraint and index prerequisites from independently
  captured live metadata. Adding a nullable FK column to a populated existing
  child no longer requires redundant convergence of its unchanged principal.
  Preserve actual candidate-key identities, backing-index ownership, endpoint
  compatibility, accepted-operation ordering and independent row proofs across
  providers. Mixed old/new key parts retain native uniqueness semantics;
  defaults, generated values, dropped or replaced keys and invalidated row
  evidence do not acquire implicit authorization.
- Remove SQLite's target-model/whole-segment nullable-FK shortcut. Only an
  already accepted NULL-preserving addition or a current empty-owner proof can
  qualify existing rows. A future or rejected addition, non-NULL default or
  generated value cannot satisfy that proof. Native parent-key collations and
  explicit unique-index equality facets remain independent requirements.
- Preserve SQLite's strict allowed/required constraint multiplicity and prevent
  EF from moving a separately appended FK ahead of its required column during
  baseline generation. Keep original table-column contracts, owned transaction
  boundaries and final foreign-key validation intact.
- Qualify PostgreSQL mixed live/projected structured CHECK operand binding
  without evaluating user functions or application-row expressions. Keep
  unsupported or unresolved bindings blocked and preserve native postconditions.
- Qualify PostgreSQL physical index-key types against native access-method and
  operator-class selection. Reject incompatible inputs such as ordinary Btree
  keys on `json` before DDL or unique-data probes; preserve supported `jsonb`,
  domain, array and explicitly bound operator-class contracts. INCLUDE columns
  and genuinely computed key results are not substituted as physical inputs.
  Preserve earlier typed EF column operations, ordered index replacements and
  exact native identifier/cast deparsing without rewriting historical migrations.
  Route occupied native names through the ordinary metadata classifier; only
  eligible unoccupied candidates need the additional input fence before data
  probes. Share identical certificates within that bounded statement to avoid
  native SQL/JIT multiplication without changing session settings or weakening
  capability, identity, cancellation or payload checks.
  Keep UNIQUE conflict classification metadata-only before separately qualified
  duplicate-row probes, and match unqualified explicit operator classes by
  their actual visible native identity rather than a hidden same-named class.
- Preserve source-qualified FK/key evidence through accepted, non-data,
  unchanged-layout nullability-only `EnsureColumn` repairs after FK removal.
  Widening, unknown sources, writes and invalidated dependencies do not inherit
  this certificate, and required-column staging retains its original live proof.
- Invalidate affected projected index/UNIQUE aliases using the provider's
  column-member comparer, without folding distinct table or schema owners.
- Reject unsafe MySQL multi-valued FK supporting indexes and index removal
  while an affected live FK remains. Preserve native ordinary supporting-index
  eligibility and automatic-index name collision checks independently of
  optimizer visibility and unrelated trailing keys.
- Apply the independently observed MySQL/MariaDB table-case mode consistently
  to live transition, unique-index and backfill catalogs. Connection-free
  generation retains exact and folded owner alternatives and selects them only
  through the native runtime mode; it does not infer a server profile. Preserve
  mode-zero case-distinct owners, exact database qualifiers and independent
  column/index identity rules. A later unique declaration cannot be hidden by
  another spelling of the same native backfill owner.

### Security

- Raise the SQL Server provider's transitive
  `System.Security.Cryptography.Pkcs` minimum from 9.0.11 to 9.0.21, fixing
  the publicly disclosed [CVE-2026-70162](https://github.com/dotnet/announcements/issues/454)
  and [CVE-2026-84008](https://github.com/dotnet/announcements/issues/468).
  Promote the central pin into the published NuGet dependency contract and
  verify isolated consumers select the patched package. EF Core and SqlClient
  versions, migration behavior and other provider runtime graphs are unchanged.
  This package change does not update an application's installed .NET runtime
  or SDK; apply Microsoft's platform servicing guidance separately.

## [10.4.10] - 2026-10-13

Prepare stable 10.4.10 for all five packages. This patch corrects ordered
nullability, backfill, constraint, index and model-managed-data proofs; guards
concurrent required-column additions and PostgreSQL dependent writes; and
preserves verified schema and session ownership during execution and recovery.
Public signatures, dependency ranges, migration source, policy selection,
report schemas and migration history remain unchanged. Existing migrations do
not need regeneration. Required intermediate CHECKs remain owned recoverable
state, not a claim that MySQL/MariaDB DDL is transactional. Performance timing
comparisons remain informational; correctness and evidence failures still block.
Source preparation is not publication evidence: the complete qualification
matrix, signed `v10.4.10` identity, all five exact primary/symbol packages,
provenance, SBOM and verified public readback remain required.

### Changed

- Set explicit finite 120-second connection/transaction and command budgets on
  owned SQL Server EF tooling CLI and bundle connections. SqlClient transaction
  control does not use EF's command timeout. Keep product defaults, fatal errors
  and CI job limits unchanged; do not retry failed work. Preserve owned server
  logs and bounded wait diagnostics before failed tooling-container cleanup,
  with executable positive/negative engineering regressions.
- Refresh engineering-only Testcontainers to 4.16.0 and pinned GitHub Actions
  through the reviewed dependency updates on `main`. Production dependency
  ranges and the five publishable package lockfiles remain unchanged.
- Keep live pooled-catalog p95 overruns and SQL Server cancellation latency
  informational in server-provider qualification instead of failing CI on
  shared-runner timing variation. Preserve all 20 measured calls, unchanged
  comparisons and false JSON budget verdicts. Deterministic report/scope and
  cancellation assertions, invalid evidence, execution and artifact failures
  remain blocking; no comparison limit is raised.
- Document `projected_required_add_rows_unproven` and its fresh row-proof/backfill
  remediation. Distinguish engine-bound observed ADD behavior from documented
  DML and Instant ADD defaults; the proposed atomic-add ADR does not depend on
  implicit required-ADD behavior and is not promoted by implementation or tests.

### Fixed

- Return native SQL Server `bit` metadata for member-rename destination and
  index-source probes, including mixed column/index `UNION ALL` statements.
  Integer CASE values cannot satisfy the strict Boolean evidence reader.
  Preserve the shared runtime integer renderer, source nullability, owner-local
  predicates, parameterization and bounded transport; SQL-type-aware unit
  doubles and native metadata regressions guard against recurrence.
- Preserve MySQL/MariaDB column proofs after exact accepted foreign-key removals:
  already matching columns remain no-ops, and source-proven same-layout,
  value-preserving nullability alterations retain their explicit `RepairIfSafe`
  path, including NULL-free tightening and multiple alterations on one owner.
  Unresolved dependencies, intervening mutations and independent blockers remain
  authoritative; no complete table-convergence operation is required.
- Prove exact owned MySQL/MariaDB foreign-key replacements against compatible
  endpoint storage, a complete principal candidate key and orphan-free rows.
  Accepted FK removals and value-preserving nullable relaxation can retain that
  bounded certificate; other relevant mutations invalidate it. A surviving
  matching physical alias remains a no-op. Runtime guards recheck endpoint and
  column presence, local `SET NULL` nullability, and orphan data; preflight's
  exact storage/key certificate is not a new global runtime restriction.
- Admit primary-key replacement from a current empty-table certificate and
  accepted non-nullable target columns while retaining physical key validation.
  Populated tables, nullable key parts and stale row evidence do not acquire a
  replacement or implicit backfill permission.
- Recognize Doka's exact boolean `RequiresExplicitBackfill` column annotation
  without changing immutable definitions or fingerprints. A supported required
  addition without a replacement value uses two atomic InnoDB ALTER stages:
  nullable ADD with an enforced owned non-null CHECK, then required MODIFY with
  CHECK removal. This prevents a read-then-add race from inventing row values;
  populated tables still require an explicit backfill. Same-layout nullable-to-required
  alterations use a fresh NULL proof or an approved non-null default, never an
  invented GUID or other synthetic value. Unknown and malformed metadata remains
  unsupported; dependency ranges are unchanged.
- Resume an interrupted required-column addition only from its exact nullable
  target and enforced owned CHECK. Keep that barrier after failure or
  cancellation; do not hide or drop objects by reserved prefix. Resuming may
  retain explicit writer values and is not an empty-table proof for later keys
  or foreign keys. The two ALTERs are not one transaction, and matching targets
  retain their no-op path.
- Require strict SQL mode for actual nullable-to-required conversion, including
  explicit alterations with an approved default UPDATE or type widening/narrowing.
  An intervening NULL cannot be silently coerced during MODIFY. Matching targets
  and already-required ordinary comment/default repairs retain their existing
  path; no SQL mode is changed.
- Require explicit TIMESTAMP-default semantics for required TIMESTAMP repairs,
  including approved fixed defaults, without changing the session setting.
  Missing no-default TIMESTAMP additions remain unsupported, and exact matching
  columns remain no-ops.
- Qualify missing required-column additions with authored SQL defaults against
  InnoDB and strict SQL mode, plus explicit defaults for required TIMESTAMP.
  A structurally known SQL NULL default cannot populate existing rows; its
  empty-table native ADD rejects a raced row atomically rather than inventing a
  value. Matching columns retain their no-op path and independent engine
  representability limits remain enforced. General SQL defaults are not thereby
  promoted into structural non-null backfill proofs.
- Match ENUM/SET domains without folding quoted member case or member order.
  Native keyword and literal display canonicalization respects quote/escape
  modes; a different value domain cannot certify matching or owned recovery.
- Reject non-matching ENUM/SET work when a native backslash-comment scope would
  reinterpret the authored member domain. Such scopes require
  NO_BACKSLASH_ESCAPES already enabled; their exact matching no-op remains
  comparable after cleanup. Standard-only escaped-quote staging instead needs
  its certified original mode and no opaque native setup. No domain is rewritten
  and these guards introduce no new mode writes.
- Compare supported structured TIMESTAMP/DATETIME string defaults against
  native catalog fractional zero-padding without rounding, truncating or
  mutating the authored SQL expression. MySQL generated-expression defaults use
  their separate exact serialized display instead of plain/padded temporal
  candidates; no arbitrary charset-prefix union is introduced.
  Double-quoted ENUM/SET members also
  retain the independent runtime ANSI_QUOTES exclusion, even when their domain
  needs no backslash decoding.
- Bind native session-mode cleanup to the certified setup that actually began.
  Rejection before native setup cannot restore NULL or stale saved state from an
  earlier operation. Unknown stateful cleanup shapes remain fail-closed, while
  native commands without cleanup retain their ordinary path.
- Reject MySQL/MariaDB required-column Ensure repairs and explicit alterations
  while an owned `ON DELETE SET NULL` or `ON UPDATE SET NULL` FK still references
  that column, before any default backfill UPDATE or column DDL. An accepted
  exact FK drop discharges only that dependency; NULL-free rows or an explicit
  default do not remove the blocker.
  Nullable Ensure repairs also reject retained PRIMARY membership; already
  matching columns retain their no-op path.
- Preserve accepted FK/UNIQUE/CHECK creation, removal and physical-alias facts
  without requiring a complete projected table image. Repeated drops, including
  the singleton primary key, retain their tombstones instead of reusing stale
  live matching. MySQL/MariaDB FK and column member comparisons follow their
  case-insensitive identity without folding table or database names.
- Resolve atomic-add recovery owners according to native table-name mode, using
  byte-exact lookup for mode zero and server-side LOWER for modes one/two.
  Column, CHECK name/expression and the raw recovery fingerprint remain exact;
  no foreign database qualifier is admitted by this owner lookup.
- Capture MySQL/MariaDB column dependencies in tagged parameterized statements
  with at most 32 distinct requests. Conservative current-database/raw-owner,
  case-insensitive member and dependency-role deduplication retains each
  operation's proof lifetime and complete SET NULL/PRIMARY facts. Malformed or
  incomplete transport cannot publish a partial certificate; runtime guards
  remain fresh. This bounds redundant transport, not a general speedup claim.
- Keep existence-only acceptance distinct from physical matching. A different
  object left unchanged by `ExistenceOnly` cannot install its authored target as
  column, key, constraint or index evidence for a later strict operation,
  including SQLite's runtime structural segment. Existing matching aliases and
  earlier exact physical facts retain their ordinary proof path.
- Retain standalone accepted CHECK definitions and sparse physical index
  creation/drop/rename state without requiring a complete projected table.
  Rename destination absence needs an independent proof; an untracked target is
  not free, and a proven absent source retains its idempotent no-op semantics.
  Sparse primary keys retain their real physical name separately from semantic
  aliases; only explicitly name-independent provider keys use singleton drop
  identity, and unrelated names cannot remove, tombstone or supersede the
  accepted key in postflight.
- Capture named SQLite PK/UNIQUE/CHECK/FK identities from the existing strict
  table snapshot without inventing symbols for anonymous or ambiguous members.
  Standalone UNIQUE symbols remain distinct from generated sqlite_autoindex
  names. A physical removal invalidates only its unbound owner/member-family
  shape, retaining the drop origin for fresh runtime validation instead of
  resurrecting an immutable live match or erasing unrelated proof.
- Apply provider-specific column/key and index-member comparers to ordered
  matching and postflight, including MySQL/MariaDB shared UNIQUE/index aliases,
  without folding table/database identities or default/domain literals. Reserved
  PRIMARY creation targets retain their immutable unsupported result.
- Compare modeled incoming-FK column pairs with the provider member comparer.
  MySQL/MariaDB column casing no longer creates a false unmodeled dependency;
  table/schema identities, member order and delete-side-effect guards are unchanged.
- Normalize model-managed key-column labels separately from physical owners
  for projected row hashes, self-key collision exclusion, recorded value lookup
  and postflight final-writer identity. MySQL/MariaDB case-equivalent labels no
  longer split one row contract; PostgreSQL/SQL Server ordinal projection and
  SQLite ASCII-only folding remain unchanged. Unicode casing cannot merge
  labels rejected by the provider comparer, and typed key values stay exact.
  Reordered composite predicates retain each column's paired value; mathematical
  uniqueness proof uses the same column set, not authored key order. Physical
  index and foreign-key ordinals remain unchanged.
- Validate repeated model-managed typed keys within each actual pending
  migration, rather than rejecting legitimate successive migrations as one
  authored batch. Only internally resolved migration IDs establish boundaries;
  standalone `AnalyzeAsync`, `VerifyAsync` and scaffolding retain single-batch
  validation. Ordinary SQL/DDL does not reset that batch's key ledger.
- Bind certified native SQL-mode snapshot and conditional restore construction
  to shared statement parts instead of unchecked substring replacement. Unknown
  provider drift remains fail-closed, and complete nullable staging targets
  retain all immutable column facets and annotations.
- Use length-free `CAST(... AS BINARY)` for MySQL/MariaDB byte-exact catalog
  comparison instead of deprecated unary `BINARY`, preserving trailing-space,
  Unicode-byte and NULL semantics without adding padding or truncation.
- Compare column comments byte-exactly across single-column matching, strict
  tables, atomic-add recovery ownership and digest diagnostics. MariaDB
  case-only comment drift no longer qualifies as matching or owned recovery;
  exact comments retain their ordinary no-op and resume paths. The targeted
  MySQL probe already distinguished that drift before this portable predicate.
- Bind SQL Server seed-command IDENTITY_INSERT cleanup to a fresh invocation
  and confirmed ON acquisition. Rejection before ON preserves caller state;
  interrupted uncertain acquisition quarantines the session instead of issuing
  speculative OFF. One small managed seed-only bootstrap roundtrip establishes
  the token; ordinary operations remain unchanged. Existing failure-preservation
  and recovery deadlines remain in force, and native x64 qualification is still
  required.
- Fence executable PostgreSQL model-managed parent deletes with an EXCLUSIVE
  principal-table lock before repeating the complete source/dependency classifier.
  Ordinary reads remain possible, existing DELETE privileges suffice, and native
  FK crosschecks can abort stale transaction-snapshot work instead of committing
  implicit CASCADE/SET NULL/SET DEFAULT effects. No-ops retain their no-lock path;
  disabled native FK enforcement is refused, and privileged enforcement changes
  remain outside the application-writer contract.
  Every declared incoming relationship needs a matching actual enforced native
  counterpart; an empty child, missing FK or PostgreSQL 18 NOT ENFORCED/no-trigger
  shape cannot certify that fence.
- Normalize PostgreSQL current-schema aliases consistently across ordered
  analysis, transition catalogs and postflight without assuming `public` or
  treating one authored qualifier as the active schema. Runtime-selected
  generation contracts preserve distinct explicit schemas; unsafe unqualified
  native fallback/temporary shadows fail closed before protected work. Creation
  targets still use current_schema and consuming-source absence can remain a
  nonexecuting no-op; independent owner/reference proofs are not waived. Index
  mutation proves the native source index, not just its declared table. Schema
  changes and captured callback effects invalidate later unqualified proof with
  an origin-bearing runtime-validation result rather than reusing stale identity.
  Postflight cannot guess historical unqualified owners across later opaque/schema
  or callback-risk boundaries: `postcondition_identity_unproven` retains a failed effective
  condition instead of a false successful alias lookup or supersession. Explicit
  identities and the final stable segment retain their verification path.
- Recheck PostgreSQL command-local schema identity and surviving native bindings
  after Apply/Repair, before its target postcondition. A callback changing the
  path or introducing a TEMP shadow fails with
  `schema_identity_changed_during_execution` and transaction rollback. Consumed
  drop/rename source names do not need to survive. These in-command checks add no
  client roundtrip, global setting or privilege.
- Reject MySQL/MariaDB index renames with an existing source when either endpoint
  is the reserved `PRIMARY` identity, before native DDL. Missing-source replay
  remains a no-op and primary-key replacement retains its separate contract.

## [10.4.9] - 2026-10-08

Prepare stable 10.4.9 for all five packages. This patch adds provider-proven
SQL Server integer widening and populated-table CHECK validation, corrects
PostgreSQL column contracts and trigger-affected ordered proofs, enforces
lossless SQLite repairs, and reduces unnecessary PostgreSQL/SQL Server work.
Public signatures, dependency ranges, migration source, policy selection,
report schemas, and history remain unchanged; existing migrations do not need
regeneration. Classification changes and repair boundaries are detailed below.

This entry records source preparation, not publication. Completion requires
the full qualification matrix, signed `v10.4.9` source identity, all five exact
NuGet primary and symbol packages, and verified GitHub Release, SBOM,
provenance, attestation, and public package readback evidence.

### Changed

- Trigger-affected ordered operations can now report
  `RuntimeValidationRequired` rather than stale readiness or a false prerequisite
  conflict. Deferred assessments retain `ValidateAtRuntime` and the actual
  invalidating origin; runtime guards decide after the preceding mutation.
  Independent permission, capability and invariant refusals still block.
  Deployment consumers must distinguish deferred validation from both proven
  readiness and rejection. SQLite affinity/CLR-domain or generation changes
  without a lossless proof are rejected even when their old definition matches.
- Skip unused SQL Server source/dependency captures for already matching integer
  ALTER replays, including their unused row-growth reservations. Nonmatching
  source and ordered dependency checks remain unchanged.
- Bound PostgreSQL narrowing eligibility-plan lifetime to the current transport
  statement and retain compact candidate identities instead of unused rendered
  SQL. Submitted predicates, result attribution, deduplication, statement limits,
  data checks and cancellation semantics remain unchanged.
- Avoid evaluating SQL Server runtime repair predicates for matching states,
  non-repair policies, or plans without a safe repair capability. Preserve fresh
  classification, prerequisite gates, target postconditions, and transactions.
- Classify fully matching PostgreSQL proof-bearing columns from fresh target
  metadata before evaluating unused repair/data scopes, and avoid duplicate
  explicit-collation OID lookups. Required row scans,
  permissions, transaction boundaries, locked rechecks, and postconditions remain
  authoritative; no cross-operation cache or new client roundtrip is introduced.

### Fixed

- Reject unproved SQLite rebuild conversions under `RepairIfSafe`, including
  lossy affinity/CLR-domain and generation changes. Exact old-definition matching
  alone is not a lossless certificate; compatible nullability/default repairs
  retain their data and ownership gates in live and projected analysis.
- Invalidate PostgreSQL row and physical catalog evidence after executable DDL
  with session-active event triggers or inaccessible trigger metadata. Attribute
  runtime validation to the actual preceding DDL; inactive triggers and initial
  no-ops retain their ordinary proof path.
- Extend SQL Server DDL-trigger freshness to structural dependencies and
  metadata before Core matching/removed-owner shortcuts. A trigger-created
  replacement dependency cannot reuse the accepted drop's stale certificate.
  Runtime guards and independent invariant/permission blockers remain authoritative.
- Invalidate PostgreSQL and SQL Server physical metadata after executable DML
  when user triggers can execute unrelated DDL, including indirectly reached
  FK-cascade triggers. Preserve the actual DML origin, initial no-ops, empty typed
  writes and independent unsupported contracts; include provider-emitted column
  backfills and preserve SQL Server's empty `dbo` schema baseline. SQL Server
  model-managed target trigger rejection also includes CLR triggers, not only
  SQL implementations.
- Admit explicit SQL Server built-in integer widenings under `RepairIfSafe`
  with exact source, preserved default/identity, declared-row layout, and ordered
  dependency proofs. Reject numeric narrowing and unproven layouts without DDL.
- Exclude encrypted and legacy-rule-bound SQL Server columns from ordinary
  column matching. This applies to all column contracts, not only integer
  widening: an existing encrypted or rule-bound column cannot become a matching
  NoOp merely because its type and length agree. No encryption or rule is
  silently removed; affected migrations require an independently reviewed path.
- Reconcile ordered SQL Server FK-to-key drops against the exact backing-index
  identity; do not retain a stale key blocker after its accepted FK drop or
  promote wrong-kind and surviving-reference conflicts.
- Preserve SQL Server standalone foreign-key prerequisites after accepted
  creation of a fresh, initially empty child table. A captured unchanged live
  principal key and exact compatible column storage can satisfy the ordered
  proof; intervening writes, unknown state, orphan data, and permission refusals
  do not acquire a bypass. Retain schema-wide name occupancy from live objects
  and earlier accepted tables and PK/UNIQUE/CHECK/FK constraints instead of
  promoting a conflicting standalone FK to `Missing`.
- Guard protected SQL Server expression-dependency catalog reads with their
  effective database and view permissions before delayed compilation. Missing
  access reports `dependency_catalog_permission` without an unsafe absence proof,
  automatic grants, or a raw catalog permission exception.
- Preserve independent SQL Server permission refusals through ordered projection,
  including initially absent owners. Require effective UPDATE permission for
  approved integer/text ALTER mutations; matching NoOps do not require UPDATE.
- Reject SQL Server text ALTER row classifiers without effective table SELECT
  before binding, including matching replays. Retain the independent permission
  refusal through ordered projection instead of leaking a raw provider exception.
- Validate missing simple integer CHECK constraints on populated SQL Server
  tables using FALSE-only probes; preserve UNKNOWN semantics, binding gates,
  provenance, trust, ordered proof invalidation, and runtime rechecks.
- Preserve qualified PostgreSQL collations in accepted column repairs instead
  of resetting them during `ALTER TYPE` and failing the target postcondition.
- Retain explicit PostgreSQL ALTER source authority when parent-only NOT NULL
  metadata does not prove the queried descendant relation is non-NULL.
- Keep SQL Server integer ALTER baselines within their captured operation:
  do not infer extra index rebuilds from the target model or execute a redundant
  default UPDATE whose zero affected rows would still fire DML triggers.
- Invalidate SQL Server ordered row certificates after executable safe or typed
  provider DDL when enabled DDL triggers or insufficient database/server metadata
  visibility leave later rows unproven. Report affected assessments as
  `ValidateAtRuntime` with the DDL origin, distinguishing known trigger risk
  from visibility uncertainty rather than blocking a least-privilege stream
  or claiming read-only readiness. Preserve independent unsupported contracts,
  invariant refusals and initial non-executing no-ops; supported row and structural
  metadata captured before trigger-risk DDL require fresh runtime classification.
- Preserve a conservative runtime-validation boundary after provider-specific
  structural deferrals. Later supported safe operations retain the first
  deferred structural origin instead of depending on an invented candidate key
  or reporting a false missing prerequisite. All independently captured live
  `Unsupported` results, including permission and capability refusals, and
  identifier mismatches remain blocking. Later supported immutable state and
  data classifications become runtime-validation assessments, not approval of
  their stale batch observations; already blocked assessments stay blocked.

## [10.4.8] - 2026-10-06

Prepare stable 10.4.8 for all five packages. This patch corrects explicit
lossless column transitions, ordered proof invalidation, model-managed seed
projection and rename-destination checks, and hardens MySQL/MariaDB default
identity and setup compaction.
Public APIs, dependency ranges, migration source, policies, report schemas,
and history remain unchanged; existing migrations do not need regeneration.

This entry records source preparation, not publication. Completion requires
the full qualification matrix, signed `v10.4.8` source identity, all five exact
NuGet primary and symbol packages, and verified GitHub Release, SBOM,
provenance, attestation, and public package readback evidence.

### Changed

- Multi-step model-managed writes into existing tables can now report
  `RuntimeValidationRequired` instead of `Ready` when earlier operations make
  their seed-row or dependency evidence stale. Deferred assessments use
  `ValidateAtRuntime` with null `ObservedState` and `PostconditionSatisfied`;
  `DeferredOrigin` identifies the invalidating operation. `ThrowIfBlocked()`
  does not throw for this status: ordered runtime guards remain authoritative.
  Consumers gating deployment on `Status == Ready` must explicitly handle
  runtime validation rather than treating it as either proven readiness or a
  proven conflict. Migration source, public signatures and report schemas
  do not change.

### Fixed

- Preserve unrelated row-safety proofs across model-managed inserts into
  newly created plain tables. Generated initial migrations can seed one table
  before adding a deferred cyclic foreign key on another table in both strict
  and convergence modes. Existing tables, opaque structures, SQL-bearing
  artifacts, updates and deletes retain global data-proof invalidation.
  Local mutation markers follow table renames and reset on physical recreation.
- Invalidate exact seed-row and candidate-key evidence before unconfined
  model-managed writes, provider DML, and data-changing repairs. Later seed
  states that cannot be proven use the existing `RuntimeValidationRequired`
  report outcome instead of stale live classifications or count-only delete
  handoffs. Ordered child/parent deletes remain guarded at runtime, including
  intervening trigger effects; untouched conflicts still block. Pure table
  renames preserve owned row evidence, and discarded row knowledge cannot
  recreate an empty-table proof. Newly projected incoming FKs absent from a
  delete's frozen dependency metadata are rejected before execution.
- Reuse provider-proven lossless column transitions for explicit
  `AlterColumnIfDifferent` operations under `RepairIfSafe`, including generated
  `AlterColumnIfDifferentFromModel` calls. MySQL/MariaDB retain their existing
  string and Boolean allowlist; PostgreSQL retains its independent `VARCHAR`
  length contract. Repair still requires the exact old definition, physical
  eligibility and fresh row proofs where needed. Matching targets remain
  no-ops; unsupported conversions and overlength data reject without truncation.
- Preserve accepted column-transition evidence in ordered preflight, including
  MySQL/MariaDB table renames and dependent index validation. Do not reuse row
  proofs across intervening data changes, infer live column shapes from an
  existence-only table container, or ignore an occupied rename destination.
  Existing migration source, public signatures, report schemas and history
  remain unchanged.
- Preserve independent rename-destination evidence in all providers so a
  table created earlier in the same stream cannot hide an occupied live target.
  Genuine missing-source replay remains a no-op; an accepted earlier target
  drop is evaluated against the ordered state.
- Compare MySQL/MariaDB string defaults using their exact engine-specific
  catalog representation. Preserve case, quoting and SQL NULL distinctions;
  a different literal cannot impersonate the approved source or target default.
  Explicit type transitions reject default forms that the engine or current
  SQL mode cannot preserve, before any backfill or DDL.
- Keep unterminated owned MySQL/MariaDB setup fragments outside transport
  groups. Preserve exact SQL, opaque provider boundaries and larger caller
  buffers; avoid unused UTF-8 accounting when composing large independent
  fragments. Default-only and collation-only drift retain runtime checks.
- Keep action-only planning allocation-free after garbage collection by
  validating enum members without GC-sensitive reflection caches. Preserve
  accepted values, exception ordering and the strict zero-allocation contract;
  cover cache eviction and invalid enum boundaries with regression tests.

## [10.4.7] - 2026-10-06

Prepare stable 10.4.7 for all five packages. This patch reduces MariaDB
analysis catalog work and MySQL/MariaDB runtime checks and command dispatches,
with bounded direct SQL rendering. Public APIs, dependency ranges, migration
source, policies, report schemas, and history remain unchanged. Core,
PostgreSQL, SQLite, and SQL Server execution behavior is unchanged; all
packages retain the shared release version.

This entry records source preparation, not publication. Completion requires
the full qualification matrix, signed `v10.4.7` source identity, all five exact
NuGet primary and symbol packages, and verified GitHub Release, SBOM,
provenance, attestation, and public package readback evidence.

### Changed

- Reduce MySQL/MariaDB runtime migration work independently of preflight:
  check repair-capable `EnsureColumn` plans for a fresh exact match before
  repair probes, and evaluate the final repair precondition only after a `Different`
  classification. Group owned setup commands within a 4096-byte UTF-8 copy
  bound without crossing provider, guarded-body, or cleanup boundaries.
  Render grouped SQL directly from immutable pieces into the final string;
  render large independent fragments directly from spans without retaining
  an intermediate descriptor array. This reduces grouping overhead but does
  not guarantee lower total allocations than the earlier ungrouped path.
  Preserve operation-local evidence, postconditions, policies, cancellation,
  and per-command timeouts; do not change the assertion table's storage engine.
- Materialize MariaDB catalog metadata once per sufficiently large analysis
  window to reduce repeated INFORMATION_SCHEMA work. Preserve live-catalog
  fallback when temporary-table DDL is not permitted, cross-database incoming
  foreign-key detection, quoted SQL values, and caller-owned session state.
  MySQL and generated runtime migration commands continue to read the live
  catalog. Classification semantics, policies, public APIs, and report schemas
  remain unchanged; performance timings are informational rather than CI gates.

## [10.4.6] - 2026-10-05

Prepare stable 10.4.6 for all five packages. The existing providers receive
compatible correctness and performance fixes; SQL Server is a new, optional
provider package. Core adds two included-index helpers and the `sqlserver`
engine-family value. Existing signatures, migration source, policies, report
schema versions, and migration history remain compatible.

This entry records source preparation, not publication. Completion requires
the full qualification matrix, signed `v10.4.6` source identity, all five exact
NuGet primary and symbol packages, and verified GitHub Release, SBOM,
provenance, attestation, and public package readback evidence.

### Added

- Add a separate SQL Server provider package for EF Core 10 and SQL Server
  2019, 2022, and 2025. Provider catalog analysis, guarded execution,
  design-time registration, package qualification, benchmarks, and x86-64
  live-engine checks are independent of the existing adapters.
- Add `CreateIndexWithIncludesIfNotExistsFromModel` and
  `CreateCompositeIndexWithIncludesIfNotExistsFromModel` to preserve SQL Server
  included columns in scaffolded safe indexes.
- Extend the report engine-family schema with `sqlserver`. Report schema
  versions and existing migration histories remain unchanged; consumers with
  exhaustive engine-family handling must recognize the new value.
- Recognize canonical provider-delimited single-column `IS NULL` and
  `IS NOT NULL` PostgreSQL raw index filters captured from EF. Preserve raw
  filter bytes, immutable definitions and fingerprints; share predicate-column
  prerequisites between ordered preflight projection and runtime validation.
  Other opaque or noncanonical raw predicates remain unsupported.

### Changed

- Keep MySQL/MariaDB strict table-column matching in one ordinal-count catalog
  probe with constant database and table lookup values. Avoid derived joins
  that open unrelated schema metadata on MariaDB. Preserve exact column count,
  names, order, facets, and NULL rejection, with positive and negative provider
  regressions; no row scan or timing-based CI gate is added.
- Share one table-default collation lookup across MySQL/MariaDB table-column
  predicates when every expected column inherits that default. Preserve
  per-column comparisons for explicit collations and MariaDB JSON. Reduce
  repeated catalog subqueries without changing matching or rejection semantics.
- Share exact SQL Server delayed classifier templates within bounded statements
  and evaluate outer catalog proofs through reusable parameterized scalar SQL.
  Keep proof values fresh, gate order, lossless source mappings, nine-column
  result ownership and complete payload/parameter limits unchanged. Group
  managed-data type checks by physical table without weakening required facets.
- Open SQL Server fixture connections without pooling so tests that change their
  database collation do not reuse an incompatible login-reset baseline. Add
  isolated reset controls and an opt-in complete local classifier replay;
  native engine qualification and production connection settings are unchanged.
- Match SQL Server classifier rows by their ordinal column instead of relying on
  ordered delivery, so the catalog statements no longer carry a sort. Missing,
  duplicate and unexpected rows still fail the analysis.
- Reuse a completed SQL Server identifier-contract verdict for the
  unexpected-object inventory only within the same active scope, context,
  connection and transaction, with an identical reference set and a freshly
  matching environment, principal and collation stamp.
  Failed analysis, scope disposal, connection closure and session changes
  invalidate reuse; separate inventory requests obtain fresh proofs.
- Retain SQL Server fixture database ownership until cleanup succeeds, allowing
  retries after failed opening, dropping, cancellation or lost acknowledgement.
  Final cleanup removes only confirmed drops. Do not change the server's model
  database recovery configuration to tune test setup.
- Batch independent MySQL/MariaDB and PostgreSQL diagnostic, narrowing and
  qualified row probes through the existing bounded catalog transport. Omit
  prerequisite queries only when their captured builder predicate is constant
  `TRUE`. Preserve prerequisite barriers, evidence, original ordinals, command
  timeouts, cancellation, transaction ownership and sequential wrapper fallback.
- Reuse SQLite's immutable unexpected-object inventory snapshot for its bounded
  semantic-alias windows without retaining catalog or row proofs between
  invocations, connections, transactions or runtime mutations.
- Stream SQL Server delayed classifier results from isolated parameterized
  dynamic scopes instead of aggregating through `INSERT ... EXEC` and a result
  table variable. Keep the complete classifier template independent of original
  ordinals and source values, with unchanged physical and name-binding guards,
  typed source mappings, result validation and transport limits.
- Evaluate the MySQL/MariaDB nullable-to-required row proof once per guarded
  column operation and share it and the physical repair invariant between
  classification and repair eligibility.
  Skip the scan for physically non-nullable, missing or ineligible columns;
  retain fresh evidence after every intervening operation and independent
  cleanup on success, rejection, cancellation, timeout and provider failure.
  Apply the same physical-nullability gate to inline live analysis. Avoid
  copied eligibility SQL during analysis and generation.
- Skip PostgreSQL NULL row proofs only when the fresh physical catalog proves
  an enforced and validated NOT NULL contract for the complete queried
  relation. Do not trust PostgreSQL 18's possibly-invalid `attnotnull` flag
  alone or use a parent-only proof for inherited rows. Preserve fresh NULL
  rejection, operation-local proof reuse and locked repair rechecks.
  Share one fresh physical repair-eligibility value within each evaluation and
  append guard components directly without intermediate SQL copies; preserve
  collision-free dollar tags, canonical commands and independent postconditions.
- Batch independent table-layout, key and unexpected-object metadata reads
  through the existing bounded Core transport. Preserve complete statement
  ownership, 512-value inventory chunks, provider parameter and packet limits,
  sequential fallback and all-or-failure publication.
- Capture SQLite main-schema metadata with five fixed read commands using
  set-based table-valued PRAGMAs. Stream columns, index keys and foreign keys
  into the invocation-owned snapshot; preserve effective collations, generated
  columns, expressions, implicit primary-key references and artifact guards.
- Append SQL Server action cases and delayed scalar wrappers directly into
  their operation-owned guard buffer instead of copying intermediate strings.
  Compose identifier guards directly from their complete statements and index
  existing command lists without temporary selectors. Preserve complete private
  scopes, SQL bytes and unchanged allocation budgets.
  Detect repeated identifier scopes without allocating full grouping objects,
  retaining complete identifier validation and rendered references.
- Let MySQL/MariaDB, PostgreSQL and SQL Server action rendering consume the
  same canonical Core decision table without constructing discarded public
  decision results. Public planner results, codes and validation stay unchanged;
  no decision or database evidence is cached.
- Report Core and all provider benchmark budget overruns as informational CI
  and release evidence instead of blocking qualification on shared hardware.
  Preserve measured durations, allocations, comparison limits and JSON verdicts.
  Keep malformed configuration, incomplete workloads, execution exceptions and
  output failures blocking; retain strict manual budget evaluation.
- Reduce MySQL/MariaDB migration transport exchanges by grouping owned setup
  fragments and directly emitting prepared assignments with their immediate
  controls within each guarded operation, without copying completed large SQL
  strings. Preserve exact SQL text and order,
  original scope bounds, opaque provider setup, the guarded body, and
  independently attempted cleanup. Keep fresh per-operation checks and existing
  transaction, history, and server durability contracts.
- Reuse one immutable MySQL/MariaDB decision-SQL assignment per scoped handler
  for identical operation-kind, policy, and structural repair-capability inputs.
  Bound retained cache memory to one entry without caching live state or proofs.
- Pack SQL Server's read-only catalog classifiers by binding mode within
  bounded captures, retaining original operation ordinals and unchanged
  ordered projection. Parameterize delayed classifier ordinals so identical
  inner SQL can reuse its compilation plan. Payload and transport limits,
  runtime operation order, and public contracts remain unchanged.
- Coalesce equal SQL Server baseline classifier plans within each bounded
  capture. Restore immutable evidence to original operation slots without
  caching results across captures or analysis invocations.
- Pack unresolved MySQL/MariaDB and PostgreSQL catalog classifications across
  already classified gaps through one bounded Core ordinal-work selector.
  Retain strict submitted-result validation and migration-order projection;
  capture PostgreSQL runtime plans in 512-operation windows.
- Read SQL Server table-name occupancy once per bounded capture. Skip complete
  structure matching only for targets proven absent; a newly occupied target
  remains different. Parameterize managed-data classifiers with lossless source
  mappings and separate inner/outer binding scopes, retaining conversion,
  encoding, size and prerequisite guards. Bound transport to 2,000 parameters
  and 4 MiB of SQL plus source payload; runtime mutation SQL is unchanged.
- Add optional analysis-stage activities and privacy-safe SQL Server live
  progress evidence for baseline capture, classification, ordered projection
  and unexpected-object inventory. Disabled listeners allocate no activities;
  phase durations and batch counts do not substitute for live qualification.
- Store projected column definitions, absence and uncertainty by owning table
  instead of rescanning all accumulated column states during table creation,
  recreation and rename.
- Reduce temporary allocations in shared seed and diagnostic evidence parsing
  and ordered column projection. Use spans for numeric evidence, MariaDB integer
  modifiers, SQL Server scalar facets and SQLite catalog slices. Reuse Boolean
  terms and empty fragment lists during MySQL/MariaDB runtime generation; append
  PostgreSQL baselines without intermediate SQL copies. Assemble bounded SQL
  Server catalog commands directly into their final strings and stream column
  bindings in bounded chunks. Preserve ownership, validation, SQL text,
  diagnostic codes, query limits and execution contracts.
- Approve exact CI dependency-license exceptions for SQL Server's transitive
  Microsoft.Data.SqlClient.SNI.runtime 6.0.2 and
  Microsoft.Identity.Client.NativeInterop 0.20.6. Validate every hosted
  dependency-diff page against these versions; preserve the global SPDX,
  vulnerability, Scorecard, and complete-snapshot gates. Published packages
  contain no Microsoft dependency binaries.
- Update the private development analyzer to Microsoft.CodeAnalysis.Analyzers
  5.9.0 from the maintained Roslyn repository. Package-content verification
  rejects development analyzer dependencies in published package manifests.

### Fixed

- Compare PostgreSQL column-key index collations by catalog identity instead
  of per-column deparsed SQL. Explicit index collations cannot satisfy a
  different column-default contract, including mixed plain/explicit keys,
  operator classes and semantic aliases. Expression-key comparisons keep
  key-level decorations separate and prove derived collations without row scans.
- Keep index prerequisites intact when an earlier accepted table operation
  supplies a complete or compact projected definition. Missing key, include,
  structured-expression and provider-certified filter columns cannot become
  applicable merely because the index itself is absent.
- Isolate each complete SQL Server operation guard in its own dynamic SQL
  variable scope so multiple guarded commands can share normal or idempotent
  EF migration script batches without duplicate variable declarations. Preserve
  late name binding, transactional failure, postconditions and identity-insert
  recovery; do not add client batch separators or additional client roundtrips.
- Preserve an unchanged SQL Server column's exact match after an unrelated
  accepted column drop. Invalidate that certificate after changes to the
  matched column, table replacement, renames and opaque provider operations.
- Honor accepted missing-table ownership before historical matching evidence
  across column, index, constraint and model-managed operations. Recreated
  tables restore ownership; opaque SQL still requires fresh runtime validation.
- Distinguish SQL Server dynamic-batch cancellation from inherited session
  `IDENTITY_INSERT` state in live recovery tests. Persist bounded live-workload
  stage markers before awaited phases so a job timeout retains diagnostic
  evidence without database identifiers, SQL or connection strings.
- Preserve the captured SQL Server column-allocation rejection after an
  accepted column drop instead of masking it as an unknown prerequisite.
  Keep opaque-SQL follow-ups deferred to runtime validation and cover both
  successful revalidation and rejected missing foreign-key prerequisites.
- Align the complete-snapshot workflow regression with its exact-version
  license guard and give SQL Server cancellation readiness an explicit
  integer scalar contract with fail-closed result validation.
- Correct SQL Server column-layout catalog syntax and single-dependency
  diagnostics for model-managed deletes. Match table columns through one
  bounded catalog join, including identity and default fingerprints, instead
  of compiling a separate correlated query for each column.
- Preserve explicit-schema rename execution and ordered table, column, and
  schema-transfer prerequisites only when the provider proves their physical
  identity. Unrelated or opaque mutations still invalidate unproven state.
- Preserve temporal literal source types before target conversion and permit
  SQL Server's automatic-statistics handling during approved column changes
  without relaxing user-created statistics or other dependency guards.
- Preserve invariant metadata-visibility and identity rejections in blocked
  reports when the optional unexpected-object inventory cannot be obtained.
  An empty inventory in such a report is not proof of object absence.
- Synchronize SQL Server identity-insert cancellation tests through an
  observable session-owned application lock. Correct managed-key stress and
  ordered seed fixtures without weakening validation or performance budgets.

## [10.4.5] - 2026-09-30

Prepare a stable maintenance release that bounds composite-index catalog
analysis on MySQL and MariaDB and includes dependency-workflow maintenance.
Core, PostgreSQL, and SQLite behavior, public APIs, generated migrations,
runtime DDL, migration history, report schemas, and dependency ranges remain
unchanged. All four packages share this version.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.4.5` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.4.5.

### Changed

- Reduce the Dependabot cooldown for NuGet, GitHub Actions, and .NET SDK updates
  from seven to three days while preserving weekly schedules, grouping, and
  open pull request limits. Security updates remain unaffected.
- Update the SHA-pinned CodeQL upload-sarif action from 4.38.1 to 4.38.2.

### Fixed

- Match MySQL/MariaDB composite-index candidates by grouped
  `INFORMATION_SCHEMA.STATISTICS` rows instead of correlated catalog queries
  for every key part. Preserve ordered key, uniqueness, visibility, method,
  sort, and prefix checks while keeping catalog references independent of key
  count. This also applies to expected table-index prerequisites.

## [10.4.4] - 2026-09-26

Prepared a stable bugfix for read-only preflight over mixed legacy-convergence
and strict migration streams containing raw SQL. Existing migration source,
ordered runtime guards, history, dependency ranges, and engine support remain
unchanged. All four packages share this version.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.4.4` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.4.4.

### Added

- Report deferred validation explicitly with `SafeMigrationAction.ValidateAtRuntime`,
  `SafeMigrationReportStatus.RuntimeValidationRequired`, and
  `SafeMigrationAssessment.DeferredOrigin`. The origin identifies the preceding
  raw SQL by migration ID, stream ordinal, and operation type without including
  SQL text or data values.

### Changed

- `ThrowIfBlocked()` now permits a mixed pending stream whose later safe
  operations cannot be classified after raw migration SQL. Such operations
  report `ValidateAtRuntime` and the SQL origin; their unchanged runtime guards
  still decide after the SQL executes. Proven conflicts and invariantly
  unsupported contracts remain blocked. This changes the preflight deployment
  gate, not published migration source or runtime SQL.
- The canonical report schema advances to v3 and the filtered view schema to
  v2; previous schemas remain packaged. Breaking for consumers with exhaustive
  `SafeMigrationAction` or `SafeMigrationReportStatus` switches, or readers
  restricted to run-report v2 or view v1: handle the new enum values and schemas
  explicitly.
  `CurrentSchemaVersion` is a compiled constant, so rebuild consumers that use
  it after updating the package.
- Group all four test projects directly under the solution's `tests` folder
  without changing project paths or test execution settings.

### Fixed

- Preserve diagnostic enrichment metadata and projection precedence across
  providers so raw SQL does not conceal independently proven or invariant
  rejections while catalog-dependent states remain deferred.
- Do not claim that SQLite raw SQL preserves previously observed table state
  during read-only preflight.

## [10.4.3] - 2026-09-24

Prepared a stable patch release that completes safe scaffolding for supported
structural operations and guards ordered MySQL/MariaDB provider transitions.
It adds two Core column-builder APIs, does not rewrite existing migration
source or history, and keeps the report schema unchanged. Ordered preflight
may newly block an unproven column add. Dependency maintenance and resumable
NuGet publication from this release line are included below.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.4.3` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.4.3. All four package IDs must be published at the exact same
version.

### Changed

- Scaffold schema, table, column, index, and constraint operations directly to
  their safe builder forms, and stop before publishing source that
  SafeMigrations cannot model: raw SQL, raw data changes, sequences,
  `AlterTable`, and unknown metadata no longer enter newly generated
  migrations. SafeMigrations does not rewrite already published operations;
  ordinary EF operations continue to reach the configured provider unchanged
  and remain listed in the report as not analyzed.
- Add `AddColumnIfNotExistsFromModel` and `AlterColumnIfDifferentFromModel` as
  explicit source-frozen column builder APIs. Generated MySQL/MariaDB drops
  and renames accept Doka's recognized column-identity metadata while unknown
  provider annotations still stop scaffolding.
- Make ordered preflight fail closed after a table-structure change when a later
  column add is not provably safe. This can change an existing migration's
  analysis report from `Ready` to `Blocked` without changing its runtime SQL.
- Make `global.json` the sole CI SDK-version source and limit committed NuGet
  lock files to the four publishable package projects. Test, benchmark, sample,
  tooling, and package-consumer projects resolve the central declarations
  during CI, while their complete matrix remains blocking. CI now locks every
  platform-neutral package-project restore; the former root-level condition
  never took effect. RID-specific EF Migration Bundle publishes restore
  unlocked because platform-neutral lock files cannot describe them.
- Raise the public package dependency floors to EF Core 10.0.12,
  Doka.EntityFrameworkCore.MySql 10.4.2, and
  Microsoft.Extensions.DependencyInjection.Abstractions 10.0.12 so package
  qualification exercises the current .NET 10 servicing and Doka provider
  patches at the declared lower bounds. Applications that reference EF Core
  packages directly must use 10.0.12 or later to avoid a package-downgrade
  restore failure. Doka 10.4.1 and later preserve database character-set and
  collation metadata in generated migrations; regenerate unpublished
  MySQL/MariaDB migrations created with an older provider before release.
- Update the repository toolchain to .NET SDK 10.0.401 and `dotnet-ef` 10.0.12,
  Microsoft.NET.Test.Sdk to 18.10.1, and CodeQL upload-sarif to 4.38.1.
- Keep every GitHub-hosted Linux job on Ubuntu 24.04. A repository gate rejects
  floating or unqualified Ubuntu runners so a future Ubuntu 26.04 adoption
  requires an explicit, fully qualified upgrade instead of an implicit
  `ubuntu-latest` migration.
- Make NuGet publication explicitly dependency-ordered and same-run resumable.
  A bounded status preflight skips visible primary packages, while symbol
  pushes remain duplicate-tolerant and final signed-content readback remains
  mandatory.

### Fixed

- Execute every command in an ordered MySQL/MariaDB provider transition behind
  one SafeMigrations decision and verify its final postcondition after the full
  sequence. This permits provider-generated non-null backfill plus column DDL
  without exposing an unguarded intermediate command.
- Keep a rename's source-absence postcondition authoritative when a later
  operation writes only its destination. The rename still supersedes earlier
  source and destination writers, while a later source writer supersedes the
  rename itself.
- Preserve SQLite's proof that a column rename cannot create an unrelated
  column. An ordered drop, rename, and nullable add can now execute in one
  guarded structural batch; dependent definitions remain fail-closed.
- Accept Doka's validated column-identity annotations on generated MySQL/MariaDB
  drop and rename operations while continuing to reject unknown provider metadata.

## [10.4.2] - 2026-09-19

Prepared a stable release that adds the separately packaged SQLite provider
while preserving the existing Core, MySQL/MariaDB, and PostgreSQL contracts.
The release also closes verified brownfield text and standalone-constraint
gaps, normalizes selected-database identity throughout MySQL/MariaDB operation
streams, and makes design-time registration responsive to ordinary incremental
builds. Existing Core, MySQL/MariaDB, and PostgreSQL public APIs and report
schemas remain compatible; SQLite establishes its initial public API.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.4.2` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.4.2. All four package IDs must be published at the exact same
version.

### Added

- Add `Doka.EntityFrameworkCore.SafeMigrations.Sqlite` as the third provider
  package and fourth package overall on the bundle-neutral official EF Core
  SQLite provider core. It supplies automatic safe
  scaffolding, live catalog analysis, ordered preflight and postflight,
  idempotent guarded execution, model-managed data convergence, unexpected-
  object inventory, canonical model validation, package-only consumption, and
  EF CLI and Migration Bundle qualification.
- Implement transactional SQLite table rebuilds for model-owned column,
  primary-key, unique, check, and foreign-key changes that SQLite cannot alter
  directly. The complete batch is analyzed before its first mutation, rebuilds
  preserve modeled data and indexes, and unmanaged triggers, views, virtual
  tables, expression or partial indexes, or other unproven artifacts reject
  before DDL.
- Add SQLite-specific operation, constraint, index, generated-column,
  model-managed-data, cancellation, concurrency, large-operation,
  scaffolding, replay, package, coverage, allocation, and performance
  qualification. Runtime migration and bundles are supported; SQL script
  generation containing safe operations rejects before producing partial
  output because SQLite cannot express the required catalog-dependent guards.
- Extend the versioned report schemas and `SafeMigrationProviderEnvironment`
  engine-family contract with the `sqlite` value.
- Preserve data and foreign-key actions during SQLite table rebuilds by
  suspending enforcement before the local rebuild transaction, running the
  official EF rewrite as one operation stream, validating the affected
  relationship closure when enforcement was originally enabled, and restoring
  the original enforcement mode afterwards. Provider-owned operation runs
  retain EF's list-wide rewrite semantics, mixed provider/safe migrations can
  share a structural segment, and pending migrations are analyzed against their
  own initialized cumulative target models.
- Compare SQLite SQL expressions without normalizing string-literal case or
  whitespace, preserve multiline partial-index predicates, parse commented
  table SQL without treating comments as schema syntax, recognize comments as
  trivia in compound table options, and accept every SQLite high-byte unquoted
  identifier character. Primary-key names, generated expressions, partial-index
  filters, `AUTOINCREMENT`, and check constraints are detected only as SQL
  tokens, never from string literals. Hand-authored column checks retain
  SQLite's latest applicable `CONSTRAINT` name across following checks. Rebuild
  ownership compares complete column, index, primary-key, unique, check, and
  foreign-key shape and rejects provider constraint options that the target
  model cannot prove.
- Project SQLite table-drop dependencies through ordered table and foreign-key
  creation, rename, replacement, and drop operations. External dependents block
  before DDL, while a self-referencing table or a dependent removed earlier in
  the stream does not create a false blocker.
- Match EF's transient required-column backfill defaults through the provider
  CLR type and provider literal mapping, including value-converted enums. A
  retained foreign key whose principal table is absent blocks only when a child
  row carries a complete non-null key.
- Bound SQLite runtime catalog work with snapshot reuse across data-only
  commands, one top-level table-clause split, shared identifier scanning, and
  cached schema patterns. Non-structural operations no longer rebuild model-wide
  artifact dictionaries. Performance budgets cover both a 200-table catalog and
  a 1,000-table catalog carrying indexes and foreign keys.

### Changed

- Pending hand-authored migrations that drop a column before explicitly
  dropping every known dependent constraint and index now fail during
  preflight and direct SQL generation. Reorder those operations so dependency
  drops precede the column drop, then recreate terminal-model dependencies.
- Require SQLite 3.46.1 or later and depend on
  `Microsoft.EntityFrameworkCore.Sqlite.Core` so applications retain explicit
  ownership of the native SQLite or SQLCipher bundle.

### Fixed

- Register MySQL/MariaDB, PostgreSQL, and SQLite design-time services before
  the .NET SDK hashes generated assembly attributes. Adding or removing a
  direct EF Design or EF Tools reference after an earlier runtime-only build
  now updates the compiled registration through an ordinary incremental build
  without requiring a clean or rebuild.
- Rewrite standalone EF primary-key, unique, check, and foreign-key adds and
  drops into their SafeMigrations counterparts. Dependency-ordered initial
  migrations no longer leave a raw `AddForeignKey` that collides with an
  equivalent brownfield constraint. Unsupported annotations, implicit
  principal columns, and opaque check SQL fail during scaffolding. Strict
  batch analysis and replay use a fail-closed transition envelope: every
  intermediate constraint shape is allowed, only continuously present
  constraints are required, and unknown shapes remain drift. The immediate
  create-table postcondition verifies only constraints present at that point
  in the ordered migration. Column drops now require every known dependent
  primary key, unique constraint, check, foreign key, and index to be dropped
  explicitly first, preventing provider-specific implicit removal or index
  narrowing from escaping the terminal and replay contract.
- Repair lossless MySQL/MariaDB transitions from `VARCHAR` into the text
  family, between wider text families, and from a text type to `VARCHAR(n)`
  after a repeated live character-length proof. Declared byte capacity,
  collation, dependencies, row size, and index-prefix feasibility remain
  fail-closed, and accepted DDL reports `TableRewritePossible`.
- Accept MySQL and MariaDB object qualifiers only when they exactly identify
  the database selected by the active connection. Current-database-qualified
  and unqualified operations now share one projected physical identity across
  catalog analysis, ordered preflight, generated transition catalogs,
  postflight final-writer reduction, DDL, model-managed data, and unexpected-
  object inventory. A different database remains fail-closed with
  `database_qualifier_mismatch` before prerequisite, data, or target SQL can
  address the wrong database. Generated cross-operation catalogs merge a sole
  explicit qualifier with omitted qualifiers only under one stream-wide
  runtime identity guard; a foreign or ambiguous stream is rejected before
  its first SafeMigrations mutation. Exact identity deliberately remains
  independent of server-specific `lower_case_table_names` behavior.
- Treat an EF `EnsureSchema` for the selected MySQL or MariaDB database as an
  idempotent no-op while retaining the unsupported boundary for database drops
  and PostgreSQL-style independent schema namespaces.

## [10.4.1] - 2026-09-13

Prepared a stable maintenance release that makes ordered prerequisite
projection reflect the physical database state throughout one preflight.
Brownfield convergence now preserves accepted column and candidate-key
evidence, binds semantic aliases to resolved physical identities, overrides
pre-batch matches after ordered drops, and rejects infeasible MySQL/MariaDB key
replacements before destructive DDL. The public API, generated migration
source, report schemas, dependency ranges, and migration history contract
remain unchanged.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.4.1` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.4.1. All three package IDs must be published at the exact same
version.

### Fixed

- Preserve accepted ordered column and candidate-key prerequisites while a
  legacy convergence baseline processes existing tables. Primary keys, unique
  constraints, checks, foreign keys, and indexes now observe earlier accepted
  operations without depending on a complete projected table image. Data-
  validating constraints remain fail-closed unless an empty-table proof or a
  null-preserving added column proves existing rows safe.
- Bind a semantic constraint or index `NoOp` to its uniquely resolved physical
  catalog object. Dropping or renaming that object now invalidates every bound
  alias, while genuinely distinct equivalent objects remain independent.
  Ambiguous or unresolved catalog identity is never retained as prerequisite
  evidence for a later operation.
- Override immutable pre-batch catalog matches after an accepted ordered drop.
  A following primary-key, unique, check, foreign-key, or index ensure now
  reports `Missing` and `Apply` for both exact names and resolved semantic
  aliases. Intervening data or unresolved structural mutations retain their
  fail-closed boundary instead of converting stale evidence into a `NoOp`.
- Invalidate accepted semantic index evidence after an ordered index drop or
  column mutation, preventing a removed or rewritten index from being reported
  as matching later in the same preflight.
- Model MySQL and MariaDB unique constraints and ordinary unique indexes as one
  physical identity. Cross-kind drops now invalidate every semantic alias,
  while the reserved `PRIMARY` index remains exclusively owned by the primary-
  key contract and exact-name collisions retain precedence over aliases.
- Revalidate MySQL and MariaDB index, primary-key, and unique-constraint
  feasibility against ordered target column definitions. Safe replacements
  cannot drop a working physical key before rejecting an over-limit target;
  composite widths, the 16-part limit, duplicate-row evidence, storage engines,
  row formats, page sizes, and invalid target prefixes remain fail-closed.
- Compare MySQL and MariaDB composite primary and unique-key columns by ordinal
  catalog rows instead of `GROUP_CONCAT`. Maximum-width 16-column identifiers
  no longer depend on the session's `group_concat_max_len` value.

## [10.4.0] - 2026-09-11

Prepared a stable minor release for allocation-bounded, self-describing report
views. It also corrects MariaDB JSON collation diagnostics so drift evidence
names the physical contract enforced by analysis. Existing canonical report-v2
serialization and migration operation, data, history, and recovery contracts
remain unchanged.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.4.0` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.4.0. All three package IDs must be published at the exact same
version.

### Added

- Add allocation-bounded, self-describing report-view serialization with
  `Complete`, `NonMatching`, and phase-specific `BlockingOnly` selection. The
  packaged view schema records source identity and total/included counts while
  preserving canonical assessment order and the existing report-v2 contract.

### Fixed

- Report MariaDB JSON column collation drift against Doka's physical
  `utf8mb4_bin` contract instead of repeating the logical model collation as
  both expected and actual evidence.

## [10.3.2] - 2026-09-10

Prepared a stable maintenance release that prevents silent fallback to ordinary
EF Core migration scaffolding when SafeMigrations design-time assets are
missing. It also adopts Doka 10.4.0's explicit commandless operation result for
the internal runtime guard. The release preserves the public SafeMigrations API,
generated safe migration source, reports, schema, and data contracts.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.3.2` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.3.2. All three package IDs must be published at the exact same
version.

### Fixed

- Raise the MySQL/MariaDB adapter dependency to Doka 10.4.0 and consume its
  explicit commandless migration-operation result. The design-time-services
  guard no longer emits the synthetic `DO 0;` statement at runtime.
- Fail closed during migration scaffolding when SafeMigrations runtime options
  are active but its design-time package assets were not loaded. A guarded
  model difference requires the SafeMigrations generator during scaffolding;
  EF Core's ordinary generator rejects it before writing migration source.
  Provider runtime adapters consume the same leading guard without SQL or
  schema effects when EF Core creates migration-history DDL.
- Qualify the failure path for MySQL/MariaDB and PostgreSQL package consumers
  that have EF Design available but deliberately exclude SafeMigrations
  `buildTransitive` assets. The negative gate verifies that no ordinary
  `CreateTable` migration is left behind.
- Qualify a separate MySQL/MariaDB migration target and generator startup. The
  published package supplies its automatic design-time reference, while the
  local provider source path qualifies the explicit source-only equivalent.

## [10.3.1] - 2026-09-06

Prepared a stable documentation and package-metadata maintenance release. It
documents independent migration lineages with generic application-context
names and removes redundant release-notes metadata from all three packages.
The packaged repository README and standard repository links remain available.
There is no public API, runtime, SQL, report, migration-source, or data-contract
change.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.3.1` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.3.1. All three package IDs must be published at the exact same
version.

### Fixed

- Document independent migration lineages with `ApplicationDbContext` and
  `ExtendedApplicationDbContext` as the shared and instance-specific example
  contexts.
- Remove synthetic NuGet release-notes metadata from all three packages. Their
  package pages retain the packaged repository README and standard repository
  links without rendering a bare changelog sentence.

## [10.3.0] - 2026-09-06

Prepared a stable minor release for explicit model-managed-data ownership,
provider-proven lossless legacy column repair, and actionable report evidence.
The release also closes the typed-literal, ordered-projection, and native JSON
comparison defects found during complete provider qualification.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.3.0` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.3.0. All three package IDs must be published at the exact same
version.

### Added

- Add the explicit `ExcludeModelManagedDataForExcludedTables()` scaffolding
  option for independent Core and derived custom migration lineages. Newly
  calculated model-managed insert, update, and delete differences for exact
  relational tables excluded from migrations are removed before enrichment;
  included tables and existing migration source remain unchanged.
- Add provider-proven lossless `VARCHAR` widening and live-data-verified
  narrowing for MySQL, MariaDB, and PostgreSQL under `RepairIfSafe`. Narrowing
  groups and deduplicates character-length probes, repeats the proof at
  execution, and fails closed on overlength or concurrent violating data.
  PostgreSQL treats an unbounded `character varying` source as a narrowing
  candidate for every bounded target.
- Add the exact MySQL/MariaDB Boolean repair from `BIT(1)` to `TINYINT(1)` when
  CLR type, nullability, defaults, provider metadata, and dependencies prove
  the complete transition. Expression defaults and foreign-key dependencies
  remain fail-closed.
- Add report schema version 2 with separate analysis and decision codes,
  bounded typed facet differences, operational-impact classification, and a
  typed `SafeMigrationPreflightException` retaining the immutable report.

### Changed

- Extend real EF tooling qualification with independent Core and custom target
  projects, snapshots, migration assemblies, and history tables while keeping
  inherited Core structure available to the custom runtime model.
- Extend 50,000- and 100,000-operation live qualification with matching,
  missing, accepted widening and narrowing, Boolean repair, and data-blocked
  narrowing paths while preserving bounded catalog batching and client memory.

### Fixed

- Compare native MySQL, MariaDB, and PostgreSQL JSON model-managed values by
  document semantics in ensure, update, delete, row-evidence, and postcondition
  paths. Equivalent formatting and object-member ordering are idempotent, while
  array order, duplicate elements, JSON `null`, SQL `NULL`, and JSON-like text
  retain distinct contracts. PostgreSQL `json` is compared through `jsonb`
  because it has no ordinary equality operator.
- Select MySQL/MariaDB model-managed literal mappings from both the captured
  store type and the raw CLR value type. Provider converters now render and
  parameterize `char`, enum, Char36 Guid, Binary16 Guid, and other typed
  insert/update/delete values consistently instead of failing during catalog
  SQL generation.
- Preserve ordered preflight facts across Doka 10.3.x database-charset
  operations, whose only effect is the database default for subsequently
  created objects. The exemption requires an explicit provider proof;
  PostgreSQL and unknown uses of that EF operation remain fail-closed because
  it can own broader provider artifacts.
- Preserve model-managed unique-key evidence when a newly projected table is
  renamed, so subsequent index decisions use the target table identity without
  weakening evidence for existing tables.

### Security

- Keep model-managed rows and database values out of ownership and facet
  diagnostics. Bounded reports identify only catalog metadata, difference
  categories, deterministic default digests, and stable low-cardinality codes.

## [10.2.1] - 2026-09-03

Prepared a stable patch release that preserves the 10.2.0 public API,
model-managed operation contract, provider SQL, and runtime behavior while
correcting generated C# statement termination.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.2.1` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.2.1. All three package IDs must be published at the exact same
version.

### Fixed

- Generate scaffolded `EnsureModelManagedDataFromModel`,
  `UpdateModelManagedDataFromModel`, and `DeleteModelManagedDataFromModel`
  calls with exactly one statement terminator. The custom operation generator
  now leaves termination to EF Core's containing generator instead of emitting
  a second empty statement as `});;`.

## [10.2.0] - 2026-09-02

Prepared a stable minor release for automatic, source-frozen EF Core
model-managed-data convergence. Newly scaffolded `HasData` changes no longer
remain unconditional provider-owned inserts, updates, or deletes. The release
preserves existing migration source and structural behavior while adding a
guarded data contract for MySQL, MariaDB, and PostgreSQL.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.2.0` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.2.0. All three package IDs must be published at the exact same
version.

### Added

- Add `EnsureModelManagedData`, `UpdateModelManagedData`, and
  `DeleteModelManagedData` operation kinds plus the `TransitionReady` observed
  state. The generated public entry points freeze key/store-type/source/target
  metadata, candidate keys, and incoming dependencies without exposing an
  overwrite policy.
- Decorate EF Core's public model-differ contract and pair forward/inverse
  model-managed rows exactly before C# rendering. New migrations emit
  `EnsureModelManagedDataFromModel`, `UpdateModelManagedDataFromModel`, or
  `DeleteModelManagedDataFromModel`; ambiguous or incomplete pairs stop
  scaffolding without falling back to raw data operations.
- Add deterministic 128-row/4,096-cell partitioning, canonical typed-value
  hashing, compact row evidence, ordered row/dependency projection, and stable
  JSON/report mappings for the new operation family.
- Add Core, MySQL/MariaDB, and PostgreSQL unit/live coverage for single and
  composite keys, mixed row states, unique/check conflicts, all supported
  incoming foreign-key actions, trigger postconditions, cancellation,
  compare-and-swap races, retry, and idempotent replay. Real EF tooling and
  package-only consumers assert safe generated calls and reject raw
  HasData-derived calls.
- Add model-managed allocation benchmarks plus live 100,000-operation analysis
  and 50,000-row execution/replay evidence using production batching limits.

### Changed

- Convert newly scaffolded HasData inserts into conditional plain inserts.
  Existing equal primary-key rows are no-ops; different rows reject instead of
  reaching a duplicate-key insert or being overwritten.
- Convert newly scaffolded HasData updates and deletes into source-frozen
  compare-and-swap transitions with target postconditions. Concurrent source
  drift, trigger-produced drift, unmatched dependencies, and implicit cascade,
  nulling, or defaulting effects fail closed.
- Use MySQL/MariaDB `<=>` and PostgreSQL `IS NOT DISTINCT FROM` for null-safe
  model-managed comparisons. Generic upsert, insert-ignore, and merge syntax is
  deliberately not used.
- Treat model-managed values as protected source-controlled material. They
  remain visible in the EF model, snapshot, migration source, and generated SQL
  but are excluded from reports, telemetry, stable reason codes, and exception
  messages.
- Project an earlier accepted creation of a complete, still-empty table into a
  following model-managed ensure. Initial HasData migrations now preflight as
  ready without weakening catalog-backed classification for existing tables.
  Ordinary provider DML, opaque SQL, incomplete column knowledge, and partially
  known projected rows invalidate or reject that inference.

## [10.1.2] - 2026-09-02

Prepared a stable patch release for deterministic semantic identity and
bounded large-catalog analysis. It preserves the 10.1.1 public API, generated
migration contract, report schema, migration-history behavior, and dependency
ranges while closing verified classification, resource, and provider namespace
defects across MySQL, MariaDB, and PostgreSQL.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.1.2` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.1.2. All three package IDs must be published at the exact same
version.

### Changed

- Treat a differently named primary key, unique constraint, check constraint,
  foreign key, or index as an idempotent semantic match when every modeled
  facet is equivalent. Exact-name drift remains authoritative and rejects even
  when another alias matches; different-name/different-shape objects remain
  independent and can be added when their normal safety checks pass. Multiple
  equivalent aliases are deterministic no-ops, unexpected-object inventory
  reconciles them through the same provider comparator, and destructive drop
  or rename operations remain strictly name-bound.
- Replace operation-count-sized catalog statements with bounded ADO.NET
  batches. Each optimizer-visible statement contains at most 32 operations,
  each transport batch contains at most eight statements, and MySQL/MariaDB
  provider-plan capture uses 512-operation windows while retaining the complete
  expected unique-index catalog. Parameter, UTF-8 payload, and live MySQL packet
  bounds remain enforced; configured EF command timeouts now apply to every raw
  catalog command and batch. Live provider tests qualify 100,000 ordered mixed
  operations across every observed state and planned action without publishing
  partial results.
- Use native `DbBatch` transport only when the supplied ADO.NET connection
  advertises `CanCreateBatch`. Compatible tracing, proxy, and delegated
  connections that retain the base `false` capability execute the same bounded
  statements sequentially with identical timeout, cancellation, ordering, and
  all-or-nothing report semantics.

### Fixed

- Prevent differently named equivalent objects from being reported as
  conflicts that invite destructive manual cleanup. This closes the legacy
  foreign-key-name case without dropping, renaming, or duplicating the live
  constraint or its supporting index.
- Prevent large migrations from producing one correspondingly large catalog
  `UNION ALL` plan that can exhaust optimizer resources or hit the command
  timeout before classification completes.
- Preserve duplicate-row evidence across an accepted exact-name
  `DropIndex -> EnsureIndex` replacement on both providers, so preflight blocks
  before the existing index is removed.
- Reject physical object-name collisions before provider DDL. PostgreSQL
  now rejects a differently shaped existing primary key and schema-relation
  collisions for ordinary indexes, index rename targets, and primary-key or
  unique backing indexes. MySQL rejects
  schema-wide CHECK and foreign-key symbol collisions. MariaDB rejects
  database-wide foreign-key symbol collisions before 12.1 while preserving the
  table-scoped names supported by 12.1 and later.

## [10.1.1] - 2026-09-01

Prepared a stable patch release for provider-safe missing-table convergence
and structured computed-column expressions. It preserves the 10.1.0 public
API, generated migration contract, report schema, migration-history behavior,
and dependency ranges while closing verified runtime and catalog round-trip
defects across MySQL, MariaDB, and PostgreSQL.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.1.1` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.1.1. All three package IDs must be published at the exact same
version.

### Fixed

- Separate catalog-only prerequisites from data-reading state guards during
  MySQL, MariaDB, and PostgreSQL preflight analysis. A required convergence
  column on a completely missing table now reports `prerequisite_missing`
  instead of letting the server resolve an unreachable data probe and raise a
  missing-table error. MySQL/MariaDB runtime SQL applies the same physical
  statement boundary before preparing the guarded probe, while missing-table
  convergence remains executable and idempotent.
- Map structured MySQL/MariaDB literal and cast store types to the bounded CAST
  grammar shared by both engines. Integer column aliases now render as
  `SIGNED` or `UNSIGNED`, so generated computed columns execute on MySQL and
  round-trip MariaDB's catalog normalization. Unsupported targets fail closed
  with `structured_cast_type`; typed null literals retain their explicit type
  on MySQL, MariaDB, and PostgreSQL. PostgreSQL structured cast targets are
  likewise validated through Npgsql's relational type mapping, then documented
  built-in aliases are canonicalized before their grammar reaches generated
  SQL. This prevents drift such as `int4` versus catalog-deparsed `integer` and
  preserves PostgreSQL's `float`/`float(p)` precision semantics even though
  Npgsql does not map that SQL-standard alias directly.
- Reject non-nullable MariaDB generated-column definitions before DDL with
  `generated_column_nullability`. MariaDB accepts an incoming `NOT NULL` clause
  but does not preserve that physical facet, while MySQL continues to converge
  and verify the supported definition.

## [10.1.0] - 2026-09-01

Prepared the first stable minor release after the complete 10.0 delivery. It
qualifies Doka 10.3.0's typed migration metadata, adds two scaffolder-facing
index-prefix entry points, and closes the documented brownfield convergence
defects across MySQL, MariaDB, and PostgreSQL. Existing public operations,
migration source, reports, history semantics, and runtime policies remain
compatible; generated MySQL/MariaDB migrations use the new entry points only
when provider metadata contains ordered index-prefix lengths.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.1.0` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.1.0. All three package IDs must be published at the exact same
version.

### Changed

- Raise the MySQL/MariaDB dependency floor to Doka 10.3.0 within the bounded
  `[10.3.0,10.4.0)` compatibility line. SafeMigrations now consumes Doka's
  public typed migration-operation metadata contract for Guid storage,
  value-generation strategies, and ordered index prefix lengths instead of
  depending on provider annotation names.
- Preserve MySQL/MariaDB index-prefix metadata during automatic scaffolding.
  Generated migrations express one non-negative prefix entry per key through
  the new `CreateIndexWithPrefixesIfNotExistsFromModel` and
  `CreateCompositeIndexWithPrefixesIfNotExistsFromModel` methods; zero means
  that the complete key is indexed.
- Promote both new Core signatures from the unshipped API inventory into the
  10.1.0 shipped baseline. There are no MySQL/MariaDB- or PostgreSQL-specific
  public signature changes in this release.

### Fixed

- Regenerate every affected MySQL/MariaDB lock entry from the official Doka
  10.3.0 package on NuGet.org. Fresh locked restores now validate the published
  package content instead of failing with `NU1403` because of a locally packed
  qualification candidate with the same version.
- Treat Doka's MariaDB JSON representation as one provider-owned column
  contract: expected `json` now matches the emitted `longtext` storage,
  `utf8mb4_bin` collation, and exact inline `JSON_VALID` check. That implicit
  check no longer breaks strict-table postconditions or unexpected-object
  inventory, while independent user checks still report drift.
- Parse bounded EF-generated SQL defaults into the typed expression model when
  expected definitions are captured. `CURRENT_TIMESTAMP(6)` now converges on
  every qualified MySQL/MariaDB server; unbounded SQL remains opaque and
  rejects before target DDL.
- Project an accepted exact-name `DropIndex` or `DropIndexIfExists` into a
  following ordinary column-BTREE index creation, including across recognized
  table/column metadata alterations. Postflight now treats the final safe writer
  for an exact catalog resource as authoritative and reports earlier transient
  writers as `postcondition_superseded`. Physical key limits, duplicate-data
  checks, missing prerequisites, opaque provider operations, and differently
  named semantic conflicts retain their fail-closed result.
- Match Doka's temporal MySQL/MariaDB row-version materialization as one owned
  semantic contract: the provider-generated `CURRENT_TIMESTAMP(6)` default and
  exact `ON UPDATE CURRENT_TIMESTAMP(6)` behavior are required, while missing
  update behavior and unrelated `EXTRA` modifiers remain drift.
- Accept MariaDB's exact quoted catalog representation for string defaults when
  Doka emitted a hexadecimal literal to avoid `sql_mode` ambiguity. Raw,
  provider-literal, and quoted-display forms remain separate exact candidates;
  value, quote, and backslash drift are not normalized away.
- Distinguish an InnoDB index that supports a local foreign key from an
  independently owned differently named index. The former may be superseded by
  the reviewed explicit index, as permitted by the engine; the latter remains
  an identity conflict and no duplicate user index is created.
- Allow `RepairIfSafe` to converge the documented nullability, default, and
  comment facets when every Doka column annotation is recognized by the typed
  provider contract and the remaining physical column shape already matches.
  Unknown, malformed, contradictory, HiLo, generated, identity, type, and
  collation drift remain fail-closed.
- Validate missing MySQL/MariaDB BTREE indexes against the live table engine,
  row format, InnoDB page size, column encodings, key types, and declared
  prefix lengths before target DDL. Unachievable keys now reject with
  `index_prefix_required_for_key_limit`; shapes whose key width cannot be
  proven reject with `index_key_length_unverifiable`.
- Reject differently named but semantically equivalent foreign keys, unique
  constraints, check constraints, and active indexes before adding duplicate
  database objects on MySQL, MariaDB, or PostgreSQL. PostgreSQL also rejects a
  differently named existing primary key because a table can own only one.
  The constraint reasons are `foreign_key_semantic_identity_conflict`,
  `unique_constraint_semantic_identity_conflict`,
  `check_constraint_semantic_identity_conflict`, and
  `primary_key_identity_conflict`; index identity conflicts use the ordinary
  `Different` decision because no provider capability is missing.
- Preserve proven table and column prerequisites across ordered EF
  `InsertDataOperation`, `UpdateDataOperation`, and `DeleteDataOperation`
  entries so a following non-unique safe index can be preflighted. The data
  operations remain `provider_owned_not_analyzed`, and every prior
  data-dependent projection or live pre-batch absence proof is invalidated so
  unique indexes and additive constraints cannot receive a false readiness
  decision. Opaque provider operations invalidate both structural projections
  and live row-level proofs because their SQL may change arbitrary data. Later
  structural provider operations cannot erase that uncertainty.
- Select and decorate the active provider migrations-code generator after EF
  Core has composed referenced, provider, and default design-time services.
  Provider-owned snapshot and migration-metadata namespace discovery remains
  authoritative, while SafeMigrations changes only the generated migration
  body and its validated outer source shape. Explicit non-C# generator
  requests fail at selection only while SafeMigrations scaffolding is active;
  disabled scaffolding preserves EF Core's provider-generator selection and
  output unchanged.
- Preserve the line-ending convention emitted by the provider migrations-code
  generator when SafeMigrations inserts policy or index-prefix arguments and
  converts generated namespaces. LF and CRLF source remain internally
  consistent; already mixed source fails closed before malformed migration
  code is returned.
- Fingerprint EF Core JSON container columns through the public relational
  `IColumn` facet contract. Nested `ToJson` graphs no longer index an empty
  scalar property-mapping collection, while existing scalar-model golden
  fingerprints remain unchanged.
- Reject PostgreSQL constraints whose catalog identity matches but whose
  execution semantics do not. The comparison now includes deferral and
  validation state, foreign-key match type and partial delete-action columns,
  check inheritance, unique-null treatment, and PostgreSQL 18 enforcement and
  temporal-constraint facets without breaking PostgreSQL 14 compatibility.
  Inherited or partition-derived constraints cannot satisfy local ensure or
  drop operations.
- Require MySQL checks to be enforced and bind MariaDB check expressions to
  both table and constraint identity, including the table-scoped constraint
  names supported by MariaDB 12.1 and later.
- Reject invalid, unready, dropping, attached, or constraint-owned PostgreSQL
  indexes where an independently managed index is expected. Partitioned parent
  indexes remain supported. MySQL invisible and MariaDB ignored indexes no
  longer satisfy a visible expected index or suppress creation under another
  name.
- Reject null arrays passed to the generated prefix-aware index entry points
  before any migration operation is appended. Length mismatches and negative
  prefix values remain fail-fast argument errors.

## [10.0.2] - 2026-08-31

Prepared the stable maintenance release that qualifies Doka 10.2.0's
ownership-aware connection contract and repairs generated migration namespace
imports. It preserves the SafeMigrations public API, operation definitions,
SQL behavior, report schema, migration-history semantics, and runtime policy.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.0.2` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.0.2. All three package IDs must be published at the exact same
version.

### Changed

- Advance the MySQL/MariaDB adapter and every affected locked consumer graph
  to Doka 10.2.0 with the bounded `[10.2.0,10.3.0)` compatibility range.
  SafeMigrations now declares its server-side user-variable requirement through
  Doka's ownership-aware connection contract. Provider-owned strings that omit
  `AllowUserVariables` are normalized safely; contradictory owned strings and
  incompatible borrowed connections or data sources fail before database I/O.
- Qualify Doka's unconditional matched-row and `GuidFormat=Binary16` transport
  invariants while retaining Doka's per-property `Binary16` and `Char36` column
  contracts. SafeMigrations adds no duplicate public connection option and
  keeps its command-boundary validation as defense in depth.

### Fixed

- Make every SafeMigrations-generated C# migration explicitly import
  `Doka.EntityFrameworkCore.SafeMigrations`, independently of application
  global usings. Unit, EF tooling, and package-only consumer gates now reject a
  missing import before incomplete migration source can ship.

## [10.0.1] - 2026-08-30

Prepared the first stable maintenance release of the complete SafeMigrations
contract. It preserves the 10.0.0 public API, generated migration source, SQL
behavior, report schema, migration-history semantics, and runtime policy while
advancing the qualified Doka provider patch and closing the release-provenance
verification gap.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.0.1` tag, and verified public package,
symbol, GitHub Release, provenance, SBOM, and attestation readback before
selecting 10.0.1. All three package IDs must be published at the exact same
version.

### Changed

- Advance the MySQL/MariaDB adapter and every affected locked consumer graph
  from Doka 10.1.1 to 10.1.2, and replace the public exact pin with the bounded
  `[10.1.2,10.2.0)` compatibility range. The provider patch retains the public
  operation-handler SPI, generated SQL, database behavior, supported-engine
  policy, and package ranges while correcting ownership of materialized
  `JsonElement` values. Committed lockfiles continue to select the qualified
  10.1.2 graph reproducibly; the next Doka minor requires fresh qualification.

### Security

- Retain the exact `actions/attest` Sigstore build-provenance bundle as the
  canonical `release-provenance.intoto.jsonl` workflow and GitHub Release
  artifact. Publication now rejects malformed envelopes, non-SLSA predicates,
  missing, additional, duplicate, or digest-conflicting subjects and verifies
  all six packages, `SHA256SUMS`, and the SPDX manifest against the release
  workflow and qualified commit before requesting the NuGet credential.
- Require the portable provenance as the ninth immutable Release asset and
  cover materialization, subject selection, cryptographic verification,
  partial-draft recovery, and missing/conflicting evidence with positive and
  negative engineering tests.

## [10.0.0] - 2026-08-29

Prepared the first stable release of the complete SafeMigrations contract for
.NET 10 and EF Core 10 across MySQL, MariaDB, and PostgreSQL. It promotes the
exact rc.3 product contract without changing the public API, generated
migration source, SQL behavior, report schema, migration-history semantics, or
runtime policy.

The stable version is independently rebuilt and qualified from the reviewed
source commit. No rc.3 package archive is renamed, republished, or treated as
evidence for the stable package bytes.

These notes do not establish publication. Require the successful stable
release run, the authorized signed `v10.0.0` tag, and verified public package,
symbol, GitHub Release, and attestation readback before selecting 10.0.0. All
three package IDs must be published at the exact same version.

### Changed

- Promote the fully qualified rc.3 contract to the first stable release line
  while retaining strict-by-default scaffolding, source-frozen legacy
  convergence, fail-closed planning, and the complete provider matrix.
- Select stable NuGet badge endpoints and provide copyable exact-version
  installation commands for all provider consumers.
- Promote all three reviewed public API inventories from unshipped to shipped
  baselines without changing any signature.
- Add positive release-version coverage for the stable identity while
  preserving every published RC as immutable release history.

## [10.0.0-rc.3] - 2026-08-29

Prepared third feature-complete release candidate of the SafeMigrations
10.0.0 contract. It preserves the rc.2 public API and migration-source
compatibility while correcting native Doka Guid-format analysis, ordered
mixed-migration preflight, and retry-safe publication reconciliation.

Compared with rc.2, rc.3 accepts the exact native Doka 10.1.1 Guid storage
contracts throughout strict and legacy-convergence relationship graphs. It
also projects bounded structural postconditions of recognized ordinary EF
operations into later safe prerequisites without classifying those ordinary
operations as safe. Unknown provider effects continue to invalidate projected
state fail-closed.

These notes do not establish publication. Require the successful release run,
the authorized signed tag, and verified public package, symbol, GitHub Release,
and attestation readback before selecting rc.3. All three package IDs must be
published at the exact same version.

### Fixed

- Stage and verify the complete GitHub Release draft before requesting a NuGet
  credential or pushing the first package. Immutable Release and asset
  attestation readback now uses bounded retries, so GitHub's asynchronous
  attestation availability cannot turn an otherwise complete publication into
  a false-negative run without first exhausting the explicit recovery window.
- Accept Doka 10.1.1 native Guid storage annotations for the exact
  `Binary16`/`binary(16)` and `Char36`/`char(36)` contracts across strict and
  legacy-convergence tables, keys, and relationship chains. Undefined values,
  contradictory store types, non-Guid CLR columns, and unknown annotations
  remain fail-closed before target DDL.
- Project deterministic structural postconditions of ordered ordinary EF table
  and column operations into later safe prerequisites. Mixed relationship
  migrations can now preflight an ordinary required-column addition followed by
  a safe index, backfill/default cleanup, and foreign key while every ordinary
  operation remains explicitly `provider_owned_not_analyzed`.

## [10.0.0-rc.2] - 2026-08-29

Prepared second feature-complete release candidate of the SafeMigrations
10.0.0 contract. It keeps strict scaffolding as the default while completing
the reviewed legacy-convergence repair, expression-parsing, prerequisite, and
provider-validation boundaries across MySQL, MariaDB, and PostgreSQL.

Compared with rc.1, rc.2 adds source-frozen legacy-convergence policy selection
and provider-context validation to the public contract. Existing rc.1 migration
source remains compatible, and no existing migration is reinterpreted by the
new configuration. The candidate updates the exact Doka dependency from
`[10.0.0]` to `[10.1.1]` while retaining the public operation-handler SPI.

These notes do not establish publication. Require the successful release run
and verified public package and symbol readback before selecting rc.2. All three
package IDs must be published at the exact same version.

### Added

- Add source-frozen legacy-convergence policy configuration. Generated
  `ConvergeTableFromModel` calls retain `ThrowIfDifferent` by default and can
  explicitly select `RepairIfSafe`. The repair path converges only nullability,
  default, and comment drift on invariant-compatible ordinary columns across
  MySQL, MariaDB, and PostgreSQL; existing nulls and type, collation,
  generated/identity, row-version, or provider-annotation drift remain
  fail-closed before mutation.
- Translate the bounded provider-neutral subset of EF-scaffolded check-
  constraint SQL into the structured `SafeMigrationSql` expression contract.
  Unsupported, ambiguous, commented, parameterized, provider-escape-dependent,
  oversized, or malformed expressions now stop scaffolding with the constraint
  name and a stable parse-failure code instead of producing a migration that
  can never pass live structural comparison.
- Add provider-context validation to `ISafeMigrationProviderAnalyzer` so an
  adapter can reject invalid live connection configuration before EF migration
  history, model, environment, lock, catalog access, or connection opening.

### Changed

- Update the exact `Doka.EntityFrameworkCore.MySql` dependency and every
  affected lockfile from rc.1's `[10.0.0]` to `[10.1.1]`. The provider update
  adds connection-string server discovery and generic scalar `LIKE` support,
  repairs application-owned Guid conversion across relationship chains, and
  preserves its public migration-operation handler SPI.
- Require the complete package, engine, EF tooling, coverage, property,
  performance, and SBOM qualification against the published Doka 10.1.1
  package before rc.2 publication.
- Replace the opaque pre-tag success line and routine fetch output with named
  branch, working-tree, source-commit, release-tag, and SSH-signing results plus
  an explicit next-step message. Positive and negative fixture coverage keeps
  the output and failure boundary executable.

### Fixed

- Treat Doka's `ClientGuid` column annotation as catalog-neutral while retaining
  it in immutable operation snapshots, fingerprints, and replayed provider DDL.
  Strict and legacy-convergence scaffolding now accept application-converted
  Guid keys and relationships; HiLo and unknown column annotations remain
  fail-closed before target DDL.
- Validate the actual MySQL/MariaDB `DbConnection` before pending-history
  discovery, including when EF reuses an internal service provider and the
  application supplies a replacement connection with
  `AllowUserVariables=false`.
- Classify missing referenced columns as `prerequisite_missing` before index,
  key, check, foreign-key, computed-column, or default-expression analysis can
  issue an unsafe data probe or target DDL.
- Project ordered legacy convergence through a newly added nullable column
  without a non-null default so a following unique index can be analyzed and
  applied.
  Unknown columns, non-null defaults, computed values, and nulls-not-distinct
  contracts remain fail-closed.
- Normalize the MySQL/MariaDB catalog alias between expected unique indexes and
  `TABLE_CONSTRAINTS.UNIQUE` during strict table analysis, runtime reruns, and
  unexpected-object inventory. Analysis uses the exact operation batch;
  runtime generation uses EF's target relational model. Unrelated unique keys
  still reject `StrictDefinition` and remain reported.

## [10.0.0-rc.1] - 2026-08-28

Prepared first feature-complete release candidate of the SafeMigrations Core,
MySQL/MariaDB, and PostgreSQL package family for .NET 10 and EF Core 10. The
source prepared for this candidate covers the complete intended 10.0.0 contract
and publication workflow; it is not a reduced feature release.

These notes do not establish publication. Require the successful release run
and verified public package/symbol readback before installation. Follow the
[installation guide](README.md#installation) with exact version `10.0.0-rc.1`;
choose the required provider package, which brings Core transitively. All
three package IDs use the same version. Changes and removals below are
relative to the earlier proof of concept, not a previous supported release.

Runtime dependencies are EF Core `[10.0.11,10.1.0)`, exact Doka `[10.0.0]` for
MySQL/MariaDB, and Npgsql EF Core `[10.0.3,11.0.0)` for PostgreSQL. The release
matrix covers MySQL 8.4/9.7, MariaDB 10.11/11.4/11.8/12.3, and PostgreSQL
14-18. Exact images, dependency contracts, and capability limits are maintained
in [Support and qualification](docs/support-and-qualification.md).

### Added

- .NET 10 and EF Core 10 package, sample, test, benchmark, and tooling surface.
- Provider-neutral sealed `SafeMigrationOperation` with typed immutable intents
  for schema, table, column, index, primary-key, unique, check, and foreign-key
  ensure/drop/rename/alter operations.
- Complete expected definitions for column defaults and facets, advanced index
  facets, constraints, and strict table shape.
- Total I/O-free decision planner for `ExistenceOnly`, `ThrowIfDifferent`, and
  allowlisted `RepairIfSafe` behavior.
- Granular `ConvergeTable` baseline for heterogeneous legacy schemas, including
  copied empty or partial tables.
- EF Core design-time integration that automatically scaffolds strict safe
  table/index operations by default and object-granular legacy convergence
  when selected through the provider registration options.
- Source-frozen `Strict` and `LegacyConvergence` scaffolding modes, including a
  fail-closed legacy rollback body, analyzer-compatible generated source, and
  package-transitive design-service discovery for direct EF Design and EF Tools
  consumers of both provider packages.
- Immutable provider column-annotation capture, fingerprinting, DDL restoration,
  and live identity comparison for Doka MySQL/MariaDB `AUTO_INCREMENT` and
  supported Npgsql PostgreSQL identity strategies.
- Read-only `ISafeMigrationRunner` preflight and postflight, canonical derived-
  context model guard, SHA-256 model/contract fingerprints, unexpected-object
  inventory, versioned report JSON, packaged JSON Schema, and bounded telemetry.
- Snapshot-free explicit analysis with an independently supplied expected
  model fingerprint, and rejection of mismatches before catalog access.
- MySQL and MariaDB integration through the public
  `Doka.EntityFrameworkCore.MySql` exact operation-handler SPI.
- Session-local MySQL/MariaDB guard and prepared provider DDL without stored
  routines or permanent helpers.
- PostgreSQL composed migrations generator and parameterized catalog analyzer.
- Real EF migration/history, provider-lock, least-privilege, partial-failure,
  pooled-session recovery, script, CLI, and Migration Bundle tests.
- Testcontainers-owned provider fixtures with dynamic ports, readiness checks,
  isolated databases, cancellation, and automatic cleanup.
- PostgreSQL baseline-composition tests covering command order, generation
  options, and rejection of transaction-suppressed guarded commands.
- Deterministic pairwise legacy-state generator and live cross-provider matrix.
- FsCheck property-based testing for provider-neutral contract fingerprints,
  structured-expression equivalence and identifier rewriting, plus generated
  MySQL/MariaDB and PostgreSQL identifier, catalog, and foreign-fragment cases.
- Identifier, SQL mode, default literal, generated column, advanced index,
  constraint drift, data blocker, and wrong-object-kind coverage.
- Dependency-free duration/allocation gate at 1, 100, and 1000 operations.
- Schema-versioned benchmark sets that reject missing, duplicate, unknown, or
  orphaned performance-budget measurements.
- Pooled live full-runner p50/p95 evidence with 100 expected tables and 1,000
  foreign tables for every qualified engine cell.
- Centrally bounded dependencies with an exact committed lockfile graph.
- Deterministic double-pack, exact package file-set and required-content
  validation, isolated package-only consumers, Portable PDB/source-symbol
  packages, XML API documentation, SPDX SBOM generation, and Public API gates.
- Reusable full-engine CI/release qualification with one stable fail-closed
  aggregation check, pinned actions and container digests, OIDC NuGet Trusted
  Publishing, SLSA/SBOM attestations, exact partial-publish recovery,
  repository-signature readback, and verified GitHub Release.
- A read-only, SHA-pinned GitHub Dependency Review gate for pull requests to
  `main`, with high-severity vulnerability rejection, an explicit SPDX license
  allowlist, bounded automatic-submission snapshot retries, and no write-capable
  pull-request token.
- Task-oriented API, architecture, support, observability, deployment/recovery,
  failure-code, release-publication, independent verification, and sample guides.
- Governance, conduct, support and canonical root security policies, eight
  implemented ADRs in Doka MADR Enterprise Profile 1.0 on MADR 4.0.0, and a
  complete pinned OpenSSF Best Practices evidence inventory with a public
  Passing self-assessment. No independent security certification is claimed.
- Task-oriented documentation, dependency-free shell gates with positive and
  negative regression coverage, structured contribution forms, and explicit
  ownership.

### Changed

- Renamed the former MariaDB-only package to
  `Doka.EntityFrameworkCore.SafeMigrations.MySql`; it supports both MySQL and
  MariaDB.
- Replaced Pomelo and generator inheritance with the packaged Doka provider SPI.
- Replaced annotation-based safe operations and migration-embedded preflight
  with a fail-closed envelope and separate read-only runner.
- Unknown provider annotations now classify as unsupported before target DDL
  instead of being silently omitted from a safe expected definition.
- Changed PostgreSQL integration from subclassing provider internals to
  composition and delegation of ordinary Npgsql operations.
- Replaced string/JSON default fallbacks with typed expected values and provider
  type mappings.
- Replaced global MariaDB procedure guards with session-local temporary state.
- Batched ordered preflight and postflight classifications into deterministic
  parameterized chunks with operation, parameter, UTF-8 payload, and MySQL
  packet limits. Values are shared within a chunk, global order is retained,
  and a failed later chunk never produces a partial success report.
- Isolated SBOM dependency detection in a canonical source snapshot with its
  own locked restore, excluding prior build and qualification artifacts.
- Made the SBOM checksum envelope self-verifying and excluded `SHA256SUMS`
  from hashing itself, preventing a deterministically stale self-reference.
- Replaced bare model hashes with the provider-bound
  `safe-relational-model:v1:<provider>:sha256:<hex>` contract. Deployment
  manifests must regenerate `ExpectedModelFingerprint`; bare 64-character
  hashes are rejected before catalog analysis.
- Restricted persisted model fingerprints to relational migration metadata;
  EF convention-cache annotations such as
  `BaseTypeDiscoveryConvention:DerivedTypes` are excluded so patch-level EF
  updates cannot change an otherwise identical model digest.
- Replaced heuristic raw-SQL comparison with a typed expression contract.
  Existing raw filter, computed-column, SQL-default, functional-index, and
  check expressions now classify as `opaque_sql_expression`; migrate them to
  `SafeMigrationSql` expression nodes when structural comparison is required.
- Replaced the index-key `descending` flag with explicit
  `SafeMigrationIndexSortOrder` and `SafeMigrationIndexNullOrder` values.
  Existing definitions must choose provider defaults or an explicit direction
  and null placement.
- Replaced ambiguous collation strings with
  `SafeMigrationCollationIdentifier`; PostgreSQL preserves exact schema/name
  identity while MySQL and MariaDB reject schema-qualified collations.
- Added explicit canonical migration-context registration and PostgreSQL
  baseline-generator composition. Derived runtime contexts must name their
  canonical Core context; custom PostgreSQL generators must use the composed
  registration overload.
- Added `prerequisite_missing` and `reject_prerequisite_missing` to report
  schema v1 and aligned the packaged schema with every serializer wire code.
- Required MySQL and MariaDB connections to set `Allow User Variables=true`
  (`MySqlConnectionStringBuilder.AllowUserVariables`) before SafeMigrations
  command execution.
- Updated the exact Doka dependency to the stable 10.0.0 release and moved each
  guarded MySQL/MariaDB operation to the provider-owned scoped command contract.
  The adapter now consumes validated baseline fragments directly and receives
  failure- and cancellation-safe cleanup with pool eviction on cleanup failure.
- Qualified Doka 10.0.0 temporal expression defaults on every supported
  MySQL/MariaDB line and enabled Binary16 Guid defaults only where catalog
  fidelity is proven: MariaDB 11.8 and 12.3. MySQL, MariaDB 10.11, and MariaDB
  11.4 continue to fail closed before target DDL.
- Retained the scoped-command allocation improvement through Doka 10.0.0,
  with unchanged MySQL generation budgets at 1, 100, and 1,000 operations.
- Made GitHub Release creation rerunnable with platform-native primitives: the
  workflow verifies the signed tag target, qualified package bytes, signed
  public NuGet content, and the exact immutable eight-asset Release. GitHub's
  release-asset attestations replace a repository-owned reconciliation engine.
- Aligned the package family with .NET 10, EF Core 10, and Doka 10. The manually
  dispatched workflow qualifies and attests current `main` before a signed tag
  is created at its protected publication wait. It accepts a canonical package
  version instead of encoding one release line, marks prereleases correctly,
  and leaves `latest` unchanged for release candidates.
- Bound release inputs to the reviewed source `VersionPrefix`, exact dated
  changelog entry, canonical 64-character NuGet limit, and shell-safe
  environment-variable boundary.
- Added repository-owned SSH signer authorization, pre-tag verification of the
  configured signing key and configuration-independent working-tree state,
  GitHub provenance/SBOM attestations, short-lived Trusted Publishing
  credentials, duplicate-tolerant same-run recovery, and signed package-content
  readback. The operator path uses the zero-argument preparation check, explicit
  waiting-run review, and individually executable tag commands.
- Preserved the qualified candidate while protected `main` advances and retained
  each successful producer's artifact identity across failed-job retries.
  Source removal, expired evidence, and content conflicts stop publication.
- Clarified final-state postflight, independently approved execution/verification
  fingerprints, ordinary-provider-operation fingerprint limits, snapshot-free
  model guards, external SQL-script recovery, and migration-principal grants.
- Moved every workflow value crossing into a shell through environment
  variables, documented privileged job permissions, and applied a seven-day
  Dependabot cooldown to non-security version updates.

### Removed

- `Doka.EntityFrameworkCore.SafeMigrations.MariaDb` package and namespace.
- Pomelo dependency and provider generator copy/override path.
- `SafeMigrationStrictMode`, `SafeMigrationConflictMode`,
  `SafeMigrationExecutionOptions`, `PreflightOnly`, annotation serializers, and
  dedicated legacy safe constraint operation subclasses.
- Any promise that preflight can be recorded as an applied EF migration.

[Unreleased]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v11.1.1...HEAD
[11.1.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v11.1.0...v11.1.1
[11.1.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v11.0.0...v11.1.0
[11.0.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.7.4...v11.0.0
[10.7.4]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.7.3...v10.7.4
[10.7.3]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.7.2...v10.7.3
[10.7.2]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.7.1...v10.7.2
[10.7.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.7.0...v10.7.1
[10.7.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.6.1...v10.7.0
[10.6.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.6.0...v10.6.1
[10.6.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.5.0...v10.6.0
[10.5.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.11...v10.5.0
[10.4.11]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.10...v10.4.11
[10.4.10]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.9...v10.4.10
[10.4.9]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.8...v10.4.9
[10.4.8]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.7...v10.4.8
[10.4.7]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.6...v10.4.7
[10.4.6]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.5...v10.4.6
[10.4.5]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.4...v10.4.5
[10.4.4]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.3...v10.4.4
[10.4.3]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.2...v10.4.3
[10.4.2]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.1...v10.4.2
[10.4.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.4.0...v10.4.1
[10.4.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.3.2...v10.4.0
[10.3.2]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.3.1...v10.3.2
[10.3.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.3.0...v10.3.1
[10.3.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.2.1...v10.3.0
[10.2.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.2.0...v10.2.1
[10.2.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.1.2...v10.2.0
[10.1.2]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.1.1...v10.1.2
[10.1.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.1.0...v10.1.1
[10.1.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.0.2...v10.1.0
[10.0.2]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.0.1...v10.0.2
[10.0.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.0.0...v10.0.1
[10.0.0]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.0.0-rc.3...v10.0.0
[10.0.0-rc.3]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.0.0-rc.2...v10.0.0-rc.3
[10.0.0-rc.2]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/compare/v10.0.0-rc.1...v10.0.0-rc.2
[10.0.0-rc.1]: https://github.com/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/releases/tag/v10.0.0-rc.1
