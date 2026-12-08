# Security policy

Reporting channels, response targets, and disclosure follow the [Doka Labs security policy](https://github.com/doka-labs/.github/blob/main/SECURITY.md). This file adds what applies to Doka.EntityFrameworkCore.SafeMigrations only.

## System and scope

The policy covers the five shipped packages:
`Doka.EntityFrameworkCore.SafeMigrations`, the provider-neutral core of safe
Entity Framework Core migrations, and its adapters
`Doka.EntityFrameworkCore.SafeMigrations.MySql`,
`Doka.EntityFrameworkCore.SafeMigrations.PostgreSql`,
`Doka.EntityFrameworkCore.SafeMigrations.Sqlite` and
`Doka.EntityFrameworkCore.SafeMigrations.SqlServer`. They are libraries
inside the process of an application or of the EF Core tools, not a hosted
service; the application selects the database, its credentials, the
migrations and who may run a deployment.

## Threat model and trust boundaries

- [Migration author to core](docs/security/security-design.md#migration-author-to-core)
- [EF Core differ and generator to scaffolder](docs/security/security-design.md#ef-core-differ-and-generator-to-scaffolder)
- [Database to classifier](docs/security/security-design.md#database-to-classifier)
- [Analysis to execution](docs/security/security-design.md#analysis-to-execution)
- [Report to operators and telemetry exporters](docs/security/security-design.md#report-to-operators-and-telemetry-exporters)
- [Repository to build and release workflows](docs/security/security-design.md#repository-to-build-and-release-workflows)

## Security invariants

1. Catalog data stays a parameter in analysis, and identifiers and literals
   of a migration command are rendered by the services of their provider
   ([assurance case](docs/security/security-design.md#sql-roles-stay-distinct)).
2. An unknown or unproven state is never accepted as a match, and a repair
   happens only for a named, proven transition
   ([assurance case](docs/security/security-design.md#unknown-state-authorizes-no-convergence)).
3. Analysis executes no target DDL and writes no history; a missing or
   conflicting adapter stops a safe operation before target DDL and before a
   history row
   ([assurance case](docs/security/security-design.md#analysis-and-history-keep-separate-authority)).
4. Query chunks, cancellation, connection ownership, migration locks and
   cleanup keep their documented bounds and failure behavior
   ([assurance case](docs/security/security-design.md#resource-and-failure-bounds-stay-explicit)).
5. Telemetry excludes credentials, SQL, raw object and database names, row
   values, exception payloads and instance identifiers
   ([assurance case](docs/security/security-design.md#telemetry-carries-no-protected-content)).
6. The design-time tools rewrite only the documented operations, freeze the
   selected mode into the source and stop on an unknown shape or annotation
   ([assurance case](docs/security/security-design.md#scaffolding-does-not-widen-the-migration-policy)).
7. A change of model-managed data inserts only an absent key and updates or
   deletes only a row that still has the captured source content
   ([assurance case](docs/security/security-design.md#model-managed-data-overwrites-no-unproven-row)).
8. Release identity, the authorized signature, provenance, the qualified
   package content and the readback from nuget.org agree before a release is
   accepted
   ([assurance case](docs/security/security-design.md#release-evidence-belongs-to-the-released-bytes)).

## Reportable findings and severity context

Severity uses the qualitative scale of the
[CVSS specification](https://www.first.org/cvss/specification-document).

| Finding | Severity | Reason |
| --- | --- | --- |
| A release channel compromise that can replace packages or attestations | Critical | every application that updates would receive the replacement |
| SQL injection from catalog data or from values of a definition | High | schema and data of the deployment account can be read or changed |
| A repair, drop or accepted match for an object in an unknown or unproven state | High | data or schema is changed without the proof the contract promises |
| A safe operation that runs without its adapter, or a history row for a migration whose commands did not all succeed | High | a database is recorded as migrated although it is not |
| Model-managed data that overwrites or deletes a row with other live content | High | data of the application is lost without an error |
| Telemetry that exposes credentials or row values | High | exporters have wider access than the database |
| A scaffolded migration with a wider policy than the selected mode, or a silent fallback to plain EF Core operations | Medium | a developer still reviews the source, but the generated default is unsafe |
| Telemetry that exposes SQL or object names without credentials | Medium | access to schema identity widens to the recipients of telemetry |
| Unbounded catalog work, or a session returned to its pool with leftover state | Medium | availability of the migrator, the database or later commands of the session |
| A hardening gap limited to local tooling, test fixtures or unusual operator configuration | Low | no effect under the default configuration |

## Exclusions and ownership

| Not a vulnerability of this repository | Owner |
| --- | --- |
| Raw SQL and ordinary EF Core operations of a migration | the application |
| A migration that a developer wrote or accepted without review | the application |
| Authentication, authorization and tenant isolation errors | the application |
| Over-privileged deployment accounts, plaintext transport and network policy | the operator |
| Protection of credentials, database servers, reports and telemetry backends | the operator |
| Writes or schema changes between an analysis and the execution | the operator |
| A database server that misreports its own catalog | the operator |
| Data loss without a tested backup after a failed MySQL or MariaDB migration | the operator |
| Secrets or values of a single environment in model-managed data | the application |
| Sensitive-data logging of EF Core or of a driver that the application enables | the application |
| Vulnerabilities in `Microsoft.EntityFrameworkCore.*` | Microsoft, through the [MSRC Researcher Portal](https://msrc.microsoft.com/report) |
| Vulnerabilities in `Doka.EntityFrameworkCore.MySql` | the [Doka.EntityFrameworkCore.MySql project](https://github.com/doka-labs/Doka.EntityFrameworkCore.MySql/security/advisories) |
| Vulnerabilities in `Npgsql.EntityFrameworkCore.PostgreSQL` | the [Npgsql project](https://github.com/npgsql/efcore.pg/security/advisories) |
| Vulnerabilities in a database server | the vendor of the server |

A defect of a dependency can still expose a defect of the integration in
SafeMigrations; the actual boundary decides who owns a report.

## Limitations and compensating controls

- On MySQL and MariaDB a DDL statement commits before a later failure; the
  operations are idempotent at command boundaries, and recovery is a forward
  fix or a restore from a tested backup.
- A SQLite rebuild needs an exclusive writer and enough temporary disk space;
  its own batch of changes stays in one transaction.
- Ordinary migration SQL is not classified by an analysis; the report marks
  it as not analyzed, and the review of the migration is the control.
- An analysis is a read-only snapshot, not a write fence; guarded execution
  and the verification afterwards remain necessary.
- A single maintainer releases; the signed tag, the environment approval and
  the attestations make every step verifiable afterwards.

## Supported versions

Which versions receive security fixes is stated in
[Support and qualification](docs/support-and-qualification.md#maintenance).
