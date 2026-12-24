# Upgrade between versions

Each section states what an application must review when it moves to that
version. Read every section between the installed and the new version; the
[changelog](../../CHANGELOG.md) lists all changes.

## Upgrade to 11.1.1

Keep every installed SafeMigrations package on version 11.1.1; each adapter
requires its exact matching core package, `[11.1.1]`.

The MySQL adapter requires `Doka.EntityFrameworkCore.MySql` from 11.0.3, which
renders default expressions and generated columns that read other columns
correctly. A column rename now migrates the default expressions and generated
columns that read the column when the same migration alters them. Migrations
that EF Core scaffolds already have this form and need no edit.

A MySQL or MariaDB preflight now also rejects a rename or removal that the
server would refuse because of a default expression, CHECK constraint or
functional index. See
[generated columns](../mysql-mariadb-ddl-behavior.md#generated-columns).
Updating the packages needs no database migration, no regenerated migration
source and no renewed approval of a fingerprint.

## Upgrade to 11.1.0

Keep every installed SafeMigrations package on version 11.1.0; each adapter
requires its exact matching core package, `[11.1.0]`.

The SQL Server adapter requires `System.Security.Cryptography.Pkcs` from
11.0.1 instead of 11.0.0, the December 2026 servicing release.

The PostgreSQL adapter is qualified on PostgreSQL 15 through 19. PostgreSQL 14
left the support matrix after its upstream end of life on 2026-11-12; upgrade
such a server to a supported line.

Version 11.1.0 adds
[typed extension groups](../migration-authoring.md#typed-extension-groups):
an application registers a versioned handler for a physical object group that
the built-in operations do not describe. A migration with such a group runs
online only; an offline script rejects it. Existing public APIs, report
schemas, diagnostic codes, fingerprint formats, migration policies and history
are unchanged from 11.0.0. Updating the packages needs no database migration, no
regenerated migration source and no renewed approval of a fingerprint.

## Upgrade to 11.0.0

Upgrade the application SDK/runtime and complete EF/provider graph together.
All five SafeMigrations packages target `net11.0`; do not load them into an
EF Core 10 process. Keep the own-package versions identical at 11.0.0 because
adapters consume Core's private ABI. Local `11.0.0-dev` builds likewise require
exactly matching own-package versions. Applications staying on .NET/EF Core 10
remain on the compatible 10.x line.

The repository selects SDK 11.0.101, EF Core 11.0.0, dotnet-ef 11.0.1, Doka
`[11.0.1,11.1.0)` and Npgsql EF `[11.0.0,12.0.0)`. Restore a coherent
application graph rather than suppressing downgrade or compatibility warnings.
The MySQL, PostgreSQL and SQLite adapters no longer reference
`Microsoft.Extensions.DependencyInjection.Abstractions`: on `net11.0` the SDK
provides it, and NuGet reports a direct reference as
[NU1510](https://learn.microsoft.com/nuget/reference/errors-and-warnings/nu1510). Doka 11 is consumed directly
from NuGet; no local Doka build or temporary opt-in framework property is needed.

SQL Server now requires SqlClient at least 7.1.2 and PKCS at least 11.0.0.
Its exact SNI.runtime 7.1.2 development/testing license exception replaces the
historical 6.0.3 exception; the unused NativeInterop exception is removed.
See [secure development](../security/secure-development.md#static-analysis-and-dependency-review).
SqlClient 7 moved its built-in Azure/Entra authentication implementations to
`Microsoft.Data.SqlClient.Extensions.Azure`. Applications using those modes must
select and configure that optional package themselves. SQL-password, Windows
integrated authentication and application-supplied access tokens do not require
it. SafeMigrations does not add an Azure dependency to every SQL Server consumer.
See Microsoft's [SqlClient release notes](https://learn.microsoft.com/en-us/sql/connect/ado-net/microsoft-data-sql-client-release-notes)
and [authentication guidance](https://learn.microsoft.com/en-us/sql/connect/ado-net/sql/azure-active-directory-authentication).

EF11 defaults to SQL Server compatibility level 160, and Npgsql 11 defaults to
PostgreSQL 16. Applications targeting SQL Server 2019 or PostgreSQL 14/15 must
explicitly select the appropriate provider compatibility level. The existing
qualification cells remain; changing a provider default does not silently remove
an older engine cell. EF11 also rejects migration execution without migrations,
and its Tools package no longer supplies Design transitively. Reference Design
explicitly in design-time/tooling projects, retaining its private assets.

The existing MySqlConnector minimum remains 2.6.2; explicit 3.0.0 selection is
also allowed. Doka's `DefaultCharSet`/`DefaultCollation` APIs remain application
choices, not implicit model rewrites or safety bypasses. Ordinary model changes
still need reviewed migrations and matching snapshots. Additional EF11 migration
assemblies preserve canonical context ownership and duplicate-ID rejection;
the latest registered assembly supplies its snapshot, including an absent one.

No new public SafeMigrations overload is required for this framework migration.
Existing migration policies, report schemas, fingerprint formats, runtime guards,
history and recovery contracts remain. Updating dependencies does not grant a
schema change, rewrite historical migration source or waive fingerprint checks.
Public framework-facing implementations now follow EF11's own signatures.

For canonical timestamp-prefixed EF11 migration IDs, enabled SafeMigrations
scaffolding uses `Migration{timestamp}{name}` for both generated partial class
names. This retains timestamp uniqueness without the native leading underscore;
filenames, `MigrationAttribute` and snapshot `LastMigrationId` retain the original
full migration ID. Disabled scaffolding remains provider-owned.

The model-fingerprint v1 serialization and schema/facet ordering remain unchanged,
but EF11's `InversePropertyAttributeConvention:InverseNavigations` annotation can
contain a closed generic `Type.FullName` whose framework assembly identity changes
from `10.0.0.0` to `11.0.0.0`, changing the resulting hash without a schema change.
Cross-major hash identity is therefore not guaranteed: review and recompute any
persisted `ExpectedModelFingerprint` against the intended EF11 baseline rather
than disabling validation or blindly reusing the EF10 digest.
Runtime-versus-snapshot comparisons continue normally when both models use the
reviewed EF11 graph.

BenchmarkDotNet 0.16.0-preview.2 is a nonshipping dependency required for its
.NET 11 runtime support. A successful restore/build or upstream package
publication is not native, package, CLI/script/bundle or release evidence.
See the [local verification levels](../support-and-qualification.md#local-verification-levels).

Primary contracts checked on 2026-11-21 and 2026-12-08:

- [EF11 breaking changes](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/breaking-changes).
- [Npgsql 11 release notes](https://www.npgsql.org/efcore/release-notes/11.0.html).
- [Doka 11.0.1 metadata](https://api.nuget.org/v3-flatcontainer/doka.entityframeworkcore.mysql/11.0.1/doka.entityframeworkcore.mysql.nuspec).
- [SQL Server EF11 metadata](https://api.nuget.org/v3-flatcontainer/microsoft.entityframeworkcore.sqlserver/11.0.0/microsoft.entityframeworkcore.sqlserver.nuspec).

## Upgrade to 10.7.4

Keep every installed SafeMigrations package on version 10.7.4; each adapter
requires its exact matching core package, `[10.7.4]`.

Two dependency ranges start higher than in 10.7.3:

- the MySQL adapter requires `Doka.EntityFrameworkCore.MySql`
  `[10.7.1,10.8.0)`. An application that pins 10.7.0 moves to 10.7.1, and one
  that also references `Doka.EntityFrameworkCore.MySql.NetTopologySuite`
  updates that package to the same version, because it depends on exactly the
  provider version of its own release;
- the PostgreSQL adapter requires `Npgsql.EntityFrameworkCore.PostgreSQL`
  `[10.0.4,11.0.0)`. An application that pins 10.0.3 moves to 10.0.4.

Public APIs, report schemas, diagnostic codes, fingerprint formats, migration
policies and history are unchanged from 10.7.3. Updating the packages needs no
database migration, no regenerated migration source and no renewed approval of
a fingerprint.

## Upgrade to 10.7.3

Keep every installed SafeMigrations package on version 10.7.3 and install only
the adapters needed by the application. Each adapter requires its exact matching
Core package, `[10.7.3]`, because it consumes Core internals; mixing own-package
versions is not supported. Candidate versions follow the same exact-identity
rule. External provider dependencies retain their separately bounded ranges.

Public APIs and their shipped baseline are unchanged from 10.7.2. Required
operation tokens introduced in 10.7.0 remain required; framework overrides keep
their framework signatures. Protected cleanup remains non-cancellable where
cancellation could abandon an owned resource or leave session state unsafe.

The fixes retain ownership until actual analysis, recovery and disposal work
has finished. Cancellation does not release a command, transaction or connection
while that work still uses it. The original work or cancellation failure remains
primary if cleanup also fails; cleanup-only failures and secondary cleanup
evidence remain observable. Removing observer-only deadlines does not change
native command timeouts or permit detached work after resource disposal.

SQL Server rejects unproven application-lock status and quarantines failed
scope release without disposing caller-owned transactions or hiding the primary
failure. EF tooling validates native server identity before selecting its provider
profile or scaffolding migrations; missing, malformed and mismatched identities
are rejected rather than used to select an incompatible engine profile.

The dependency update below requires EF Core and dependency-injection
abstractions at least 10.0.15, Doka `[10.7.0,10.8.0)` for MySQL/MariaDB,
and PKCS at least 10.0.15 only for SQL Server. SqlClient remains at minimum
6.1.8. MySqlConnector remains at minimum 2.6.2 with explicit 3.0.0 selection
allowed; the default profile does not force a connector-major upgrade.

Report schema 4, view schema 3, diagnostic codes, fingerprint formats, authored
migration policies and history remain unchanged. Updating packages alone needs
no database schema migration, history rewrite or fingerprint approval renewal.
Applications upgrading from an older release must still apply the inherited
[10.7.2 catalog/default corrections](#upgrade-to-1072) and
[10.7.0 explicit-token requirements](#upgrade-to-1070).
The complete native, CLI/script/bundle, isolated-package, coverage and release
evidence gates remain required; ARM SQL Server skips do not qualify native x64.

## Stable 10.7.3 dependency update

The current repository requires Doka `[10.7.0,10.8.0)` for MySQL/MariaDB.
This changes the dependency floor from SafeMigrations 10.7.2; the historical
version notes below retain their original dependency contracts. The target
remains .NET/EF Core 10. Doka's new feature APIs are opt-in: this update does
not enable them, change application models or rewrite historical migrations.
MySqlConnector remains at minimum 2.6.2; System.IO.Hashing advances to 10.0.15.
Consumers may explicitly select MySqlConnector 3.0.0 without changing the
SafeMigrations APIs or excluding supported 2.x applications. Its Microsoft
dependency-injection and logging abstraction minimums are 10.0.15; explicit
application pins must satisfy those requirements rather than suppressing
downgrade diagnostics. The default repository profile remains on connector 2.6.2.
See the [published connector 3.0.0 dependency metadata](https://api.nuget.org/v3-flatcontainer/mysqlconnector/3.0.0/mysqlconnector.nuspec).
Native, tooling and isolated-package qualification remain release requirements.

The current SDK pin is 10.0.404; EF Core, dependency-injection abstractions
and dotnet-ef advance to 10.0.15. SQL Server also requires PKCS minimum
10.0.15: EF Core SQL Server 10.0.15 now declares PKCS at least 10.0.13, so
retaining a 9.x minimum would create a dependency downgrade. This remains a
SQL Server-only dependency; Core and the other adapters do not acquire it.
SqlClient remains on the separately reviewed 6.1.8 line. Native, tooling and
isolated-package qualification requirements remain unchanged.

## Upgrade to 10.7.2

Keep every installed SafeMigrations package on version 10.7.2 and install only
the adapters needed by the application. Public APIs and shipped baselines,
.NET/EF Core 10, dependency floors and provider isolation are unchanged from
10.7.1. MySQL/MariaDB still requires Doka `[10.6.5,10.7.0)`; this patch introduces
no new provider dependency, application option or migration policy.

The fixes preserve native function/type/operator roles, exact numeric tokens,
binary literal ownership and complete temporal values. Ambiguous SQL is no
longer silently reinterpreted as a portable expression. It remains opaque and
follows the provider's existing acceptance boundary; an unproved expression
can still be rejected. Review intentional typed expressions or provider mappings
rather than bypassing the guard or deleting native quoting blindly.

Corrected capture of numeric SQL defaults can change the resulting operation-
contract fingerprint even though its format is unchanged. Regenerate and review
affected fingerprint-bound approvals against the immutable migration and the
selected library version. Do not reuse an old digest to suppress a mismatch,
rewrite historical migrations or disable fingerprint validation. Explicitly
authored typed-expression identities are unchanged. See
[captured SQL defaults and literal ownership](../migration-authoring.md#generated-check-constraints).

Binary literal inputs and the public `Value` result are defensive snapshots.
Mutating either array no longer changes an existing expression, definition or
fingerprint. Treat the value as data to inspect, not an API for mutating a
previously constructed contract.

- MySQL/MariaDB recognizes equivalent native nested AND/OR parentheses and
  complete temporal/default spellings while retaining predicate order and real
  literal drift. Functional-index comparison does not authorize unproved creation.
- PostgreSQL resolves expression keys, partial predicates and collations against
  native relation identity; finite temporal values cannot impersonate infinities.
- SQLite reads quoted/depth-sensitive index, collation and constraint metadata
  at its actual grammar positions, including rebuild and replay boundaries.
- SQL Server renders scalar predicates without losing UNKNOWN or changing CHECK
  semantics. Native dependency refusals and x64 qualification remain required.

Report schema 4, view schema 3, diagnostic codes, relational model-fingerprint
format and migration history remain unchanged. Updating packages alone requires
no additional database migration. SQL layout changes retain native values,
parameter ownership and byte/batch limits; no measured speedup is claimed.

The inherited [10.7.1 table/rebuild fixes](#upgrade-to-1071) and
[10.7.0 explicit-token requirements](#upgrade-to-1070) still apply. Required
native, tooling, package, coverage and public-readback gates are unchanged;
local ARM SQL Server skips never establish x64 qualification. Publication status
and exact candidate evidence belong in the
[release runbook](../operations/release-publication.md), not product version claims.

## Upgrade to 10.7.1

Keep every installed SafeMigrations package on version 10.7.1 and install only
the adapters needed by the application. The MySQL/MariaDB adapter requires
Doka `[10.6.5,10.7.0)` and retains MySqlConnector minimum 2.6.2. EF Core,
dependency-injection and SQL Server transport floors are unchanged from 10.7.0;
provider dependencies remain isolated.

Public APIs and their shipped baselines remain unchanged from 10.7.0. The
internal scaffolder places certified table annotations inside the existing
typed `constraints` callback before immutable capture. The existing
`CreateTableIfNotExists<TColumns>` and `ConvergeTableFromModel<TColumns>` methods
retain their signatures and policy defaults. No new callback, factory overload,
configuration option or application wrapper is required.

MySQL/MariaDB now preserves an explicitly authored InnoDB requirement through
safe scaffolding, capture, DDL, projection and catalog checks. Unrelated provider
metadata and unsupported storage engines remain rejected; no existing table is
automatically converted. Review newly scaffolded annotation placement and its
captured contract rather than rewriting deployed migration history. An explicitly
captured engine participates in the authored contract fingerprint; an unchanged
fingerprint format is not permission to reuse an approval for a changed contract.
See [explicit InnoDB contracts](../mysql-mariadb-ddl-behavior.md#explicit-innodb-table-contracts).

SQLite can remove an explicitly dropped FK on an owner certified to retire
within the same atomic structural window, including private populated cycles
absent from the final model. Surviving references, unsupported artifacts and
unmodeled retained owners still block. Safe rebuilds preserve native retained
column order unless explicitly overridden by model `ColumnOrder`; fresh owners
and ordinary EF lifetimes keep their provider semantics. See
[retiring-table foreign keys](../sqlite-behavior.md#foreign-keys-on-retiring-tables).

PostgreSQL and SQL Server migration contracts are unchanged by these fixes.
Report schemas, diagnostic transport and fingerprint formats remain unchanged;
newly authored metadata is still part of its captured contract. Updating packages
alone requires no additional database migration or approval bypass. Runtime
guards, recovery, history, native qualification and coverage remain mandatory.
Action/image updates retain the existing engine lines and required checks;
C# cleanup claims no measured performance improvement.

Applications upgrading from before 10.7.0 must also apply its
[required-token source changes](#upgrade-to-1070), including the documented
SemVer exception. Earlier [10.6.0 approval boundaries](#upgrade-to-1060) still
apply; never reuse an obsolete approval or rewrite historical evidence.

## Upgrade to 10.7.0

Keep every installed SafeMigrations package on version 10.7.0 and install
only the adapters needed by the application. This release deliberately keeps
the .NET/EF Core 10 package line despite removing public optional-token defaults.
That is an explicitly approved exception to the
[SemVer major-version rule](https://semver.org/spec/v2.0.0.html#spec-item-8),
not a backward-compatible source change. Recompile and review all affected
call sites before deployment; late-bound callers must also provide the token.

Repository-owned cancellation parameters are now required. When recompiling,
update calls to runner/provider-analyzer methods and owned helpers to pass the
operation's token explicitly, or `CancellationToken.None` when intentionally
uncancellable. Existing binary signatures are unchanged; framework-owned
EF/ADO.NET seams retain their parameter conventions. This source contract
change does not require a database migration or alter SQL, policies, history,
report schemas or fingerprint formats. See the
[cancellation contract](../api-reference.md#cancellation-contract).

For example, update `runner.AnalyzePendingMigrationsAsync(context, options)`
to `runner.AnalyzePendingMigrationsAsync(context, options, cancellationToken)`.
Use `CancellationToken.None` only when the operation is deliberately
uncancellable; do not restore silent defaults in application wrappers.

The MySQL/MariaDB adapter now requires Doka `[10.6.4,10.7.0)` and locks
the published 10.6.4 bug-fix package. Transport minimums and provider isolation
are unchanged; this dependency update requires no schema migration.

The SDK/EF/transport floors from [10.6.1](#upgrade-to-1061) still apply.
Applications upgrading from before 10.6.0 must also review its
[computed/CHECK approval boundaries](#upgrade-to-1060). BenchmarkDotNet `Dry`
runs validate execution/export only; durations and allocation measurements
remain informational. Native provider, coverage, tooling, package and public
readback gates are not waived by the unchanged CLR method signatures.

## Upgrade to 10.6.1

Keep every installed SafeMigrations package on the same 10.6.1 version; install
only the provider adapters the application needs. The EF Core and dependency-
injection floors advance to 10.0.14. MySQL/MariaDB requires Doka
`[10.6.3,10.7.0)` and promotes MySqlConnector to a 2.6.2 minimum. Doka retains
its `<3.0.0` connector bound and System.IO.Hashing minimum of 10.0.14.
SQL Server promotes SqlClient to minimum 6.1.8 and retains its separate PKCS
9.x servicing line with minimum 9.0.22; selecting another adapter adds neither.
Review direct consumer pins against the [dependency contracts](../support-and-qualification.md#product-baseline).

The SDK 10.0.403 and dotnet-ef 10.0.14 pins qualify repository builds/tooling;
they do not introduce a .NET 11 runtime or a new provider dependency.
Public signatures, migration policies, report schemas, fingerprint formats and
historical migration source are unchanged relative to 10.6.0. No additional
approval renewal or database schema migration is required solely for this patch.
Upstream dependency servicing still requires application qualification; it is
not evidence that every newly scaffolded model difference can be ignored.

Repository development keeps NU1901-NU1904 visible as warnings, while CI and
explicit release/consumer/SBOM qualification continue treating advisories as
errors. Auditing remains enabled; this is not a consumer warning-policy
override, vulnerability suppression or substitute for upgrading dependencies.
See [contributor checks](../../CONTRIBUTING.md#build).

Applications upgrading from before 10.6.0 must also review the earlier
[10.6.0 contract changes](#upgrade-to-1060), especially existing computed/CHECK
fingerprint approvals. The complete native matrix and package/public-readback
gates remain mandatory; see the [publication runbook](../operations/release-publication.md).

## Upgrade to 10.6.0

The 10.6.0 minor release introduced the following boundaries. They also apply
when upgrading an older application directly to 10.7.2. Keep all installed
SafeMigrations packages on the selected shared version and review newly
scaffolded implicit index-length changes without rewriting historical migrations.

MySQL/MariaDB and PostgreSQL now qualify explicit lossless signed-integer
widening under `RepairIfSafe` when exact source, ancillary facets and native
storage/dependency requirements are proven. Accepted index removals and safe
sibling transitions preserve independently certified column facts, including
interrupted upgrade prefixes and replay; removed key/index or row proofs are
not restored. SQLite retains exact physical `INTEGER` matches without admitting
a store-type conversion. Runtime guards remain mandatory; unsupported
dependencies and unproven conversions do not become safe through this upgrade.
See the [MySQL/MariaDB](../mysql-mariadb-ddl-behavior.md#lossless-signed-integer-alterations)
and [PostgreSQL](../postgresql-behavior.md#lossless-signed-integer-alterations) boundaries.

The 10.6.0 generated-expression support conditionally changes approved
contract fingerprints: successfully parsed EF computed-column and CHECK SQL
now includes original source spelling and numeric-token provenance. Review
affected migration artifacts, regenerate stored
`SafeMigrationContractFingerprint` values and reapprove them before use.
Do not bypass mismatch checks or rewrite historical migrations. Ordinary
SQL-default parsing, opaque/unparsed SQL, explicit uncaptured definitions and
provider-owned operation fingerprint encoding are unchanged, as is the
relational model-fingerprint format. Parsed CHECK equality also retains exact
authored spelling; whitespace/parenthesis-only differences can be `Different`
without being `Unsupported`. Computed-column source was already exact and
does not gain automatic repair. See [expression compatibility](../api-reference.md#sql-expressions-and-policy).

If an application stores no contract-fingerprint approval, this change does
not require inventing one or regenerating migration source. Existing approval
artifacts must be reviewed against the immutable migration with the selected
library version; do not reuse an older fingerprint as though it proved the new
contract. Valid native expressions can still be `Unsupported` when deterministic
binding, source independence or a native capability cannot be proved. A policy
change does not bypass that boundary. Review the intended dependency-removal
order, native permissions and affected provider guidance before execution.

Report schema 4 and view schema 3 are inherited from 10.5.0, not advanced again.
The complete hosted/native matrix and package/readback gates remain mandatory;
see the [publication runbook](../operations/release-publication.md) for release
status and evidence requirements.

Repository release-line automation retains the same five packages, signed-tag
publisher and .NET 10 identity. Only main/10 is active; maintenance/10.x remains
inactive. This is not .NET 11 support or an application migration requirement;
see [release lines](../operations/release-lines.md).
