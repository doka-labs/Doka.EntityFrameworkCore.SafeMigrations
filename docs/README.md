# Documentation

Doka.EntityFrameworkCore.SafeMigrations makes Entity Framework Core migrations
converge a database to the state a migration expects, for MySQL, MariaDB,
PostgreSQL, SQLite and SQL Server. These documents explain how to write and
deploy such migrations, what the packages support, how they are released and
secured, and why they are built the way they are; the
[API reference](https://doka-labs.github.io/Doka.EntityFrameworkCore.SafeMigrations/)
describes every public type and member.

## How-to guides

| Document | Purpose |
| --- | --- |
| [Upgrade between versions](guides/upgrading.md) | Review what an application must change when it moves to a newer version. |
| [Register the adapter](guides/provider-registration.md) | Add the adapter of a database to a context, with its connection requirements and derived contexts. |
| [Scaffold safe migrations](guides/scaffolding.md) | Generate safe operations with the EF Core tools and select the scaffolding mode. |
| [Converge legacy databases](guides/legacy-convergence.md) | Bring databases with different starting schemas to one model. |
| [Analyze and verify a migration](guides/preflight-and-postflight.md) | Analyze pending migrations without changing the database and verify the result. |
| [Migration authoring paths](migration-authoring.md) | Choose between generated strict, generated legacy-convergence and hand-written migrations and review their source. |
| [Model-managed data ownership](model-managed-data-ownership.md) | Share one database between independent migration lineages. |
| [Deploy migrations](guides/deploying-migrations.md) | Analyze before the window, migrate and verify one database. |
| [Deployment and recovery](runbooks/deployment-and-recovery.md) | Prepare a deployment and recover from failures during operation. |
| [Troubleshooting](troubleshooting.md) | Find the cause and fix of a run that ended with an exception. |
| [Failure-code runbook](runbooks/failure-codes.md) | Find the cause and remedy of a report code. |
| [Observability and evidence handling](runbooks/observability.md) | Collect the traces, metrics and reports of a migration run. |
| [Release lines](operations/release-lines.md) | Prepare, activate and service a release line. |
| [Release publication](operations/release-publication.md) | Publish a version and recover from a failed publication. |
| [Verify a release](security/release-verification.md) | Check the signature, provenance and packages of a published release. |

## Reference

| Document | Purpose |
| --- | --- |
| [Public API reference](api-reference.md) | Inputs, outputs and failure boundaries of the public API. |
| [Errors and readable migration reports](diagnostics.md) | The diagnostic contract of errors, summaries and report schemas. |
| [Support and qualification](support-and-qualification.md) | Supported platforms, release lines, maintenance and what the tests cover. |
| [Supported operations](supported-operations.md) | The operation families and the expression model of their definitions. |
| [Limitations](limitations.md) | What the packages reject, per database, and what stays with the application. |
| [MySQL and MariaDB DDL behavior](mysql-mariadb-ddl-behavior.md) | How the adapter classifies and changes MySQL and MariaDB objects. |
| [PostgreSQL behavior](postgresql-behavior.md) | How the adapter classifies and changes PostgreSQL objects. |
| [SQLite behavior](sqlite-behavior.md) | How the adapter classifies and changes SQLite objects. |
| [SQL Server behavior](sqlserver-behavior.md) | How the adapter classifies and changes SQL Server objects. |
| [Repository settings](operations/repository-settings.md) | Settings of the repository, its environments, GitHub Pages and nuget.org. |
| [OpenSSF Best Practices evidence](openssf-best-practices.md) | Where each OpenSSF criterion is met. |

## Explanation

| Document | Purpose |
| --- | --- |
| [Architecture](architecture.md) | How the packages, the adapters and the tests fit together. |
| [Vertical-slice architecture](vertical-slice-architecture.md) | How the source is divided by migration capability. |
| [Implementation design](implementation-design.md) | How expected definitions, classification, planning and guarded execution work. |
| [EF Core and provider upgrade boundary](efcore-provider-upgrade-risk.md) | How SafeMigrations depends on EF Core and provider contracts. |
| [Release governance](release-governance.md) | The rules a release follows. |
| [Release process](release-process.md) | The stages and guarantees of a release. |
| [Security design](security/security-design.md) | Threats, controls, assurance cases and deployment requirements. |
| [Secure development](security/secure-development.md) | The security checks of development. |
| [Architecture decisions](decisions/README.md) | The architecture decisions and their history. |
