# Limitations

## Inventory by responsibility

A limitation listed here is a complete, fail-closed outcome: the operation is
rejected before any target DDL, never compared or applied by guesswork.

### SafeMigrations

| Limitation | Effect | Details |
| --- | --- | --- |
| Safe operations cannot be written into a standalone SQLite migration script. | `dotnet ef migrations script` is rejected for a SQLite context with safe operations; `IMigrator`, `dotnet ef database update` and migration bundles apply them. | [SQLite behavior](sqlite-behavior.md) |
| A SQL default, computed column or CHECK expression is compared only when the bounded parser proves its structure. | An arbitrary SQL string is reported as unsupported. | [Migration authoring paths](migration-authoring.md#generated-columns) |
| HiLo and unknown column annotations of a provider are not modeled. | A column that carries one is rejected. | [MySQL and MariaDB behavior](mysql-mariadb-ddl-behavior.md) |
| A converged legacy baseline has no destructive rollback. | The `Down` method of a legacy-convergence migration throws. | [Migration authoring paths](migration-authoring.md) |
| Ordinary EF Core operations and raw SQL of a migration are not analyzed. | A report marks them as not analyzed. | [Deployment and recovery](runbooks/deployment-and-recovery.md) |

### MySQL and MariaDB

| Limitation | Effect | Details |
| --- | --- | --- |
| A DDL statement commits implicitly. | A failed migration can leave earlier DDL applied; a retry converges from that state. | [MySQL and MariaDB behavior](mysql-mariadb-ddl-behavior.md) |
| MySQL, MariaDB 10.11 and MariaDB 11.4 do not keep the complete value of a `Guid` literal default stored as `BINARY`. | Such a default is rejected on these servers; MariaDB 11.8 and 12.3 are supported. | [MySQL and MariaDB behavior](mysql-mariadb-ddl-behavior.md) |
| A missing BTREE index must fit the live InnoDB row format, page size and column encodings. | A key that cannot be proven to fit is rejected; server-side prefix truncation is never relied on. | [MySQL and MariaDB behavior](mysql-mariadb-ddl-behavior.md) |
| An existing MySQL CHECK must be enforced, and an invisible or ignored index does not count as the index of the model. | Such an object is reported as different. | [MySQL and MariaDB behavior](mysql-mariadb-ddl-behavior.md) |
| CHECK and foreign-key names collide schema-wide on MySQL and database-wide on MariaDB through 11.x. | A colliding name is rejected before DDL. | [MySQL and MariaDB behavior](mysql-mariadb-ddl-behavior.md) |
| MySQL has no native UUID type. | `MySqlGuidFormat.Uuid` is rejected on MySQL. | [GUID storage and native UUID](mysql-mariadb-ddl-behavior.md#guid-storage-and-native-uuid) |

### PostgreSQL

| Limitation | Effect | Details |
| --- | --- | --- |
| PostgreSQL 14 has no `NULLS NOT DISTINCT`. | An index with that clause is rejected on PostgreSQL 14. | [PostgreSQL behavior](postgresql-behavior.md) |
| An existing index must be valid, ready, live and independently owned. | An attached child index or a constraint-owned backing index is rejected for an independent ensure, drop or rename. | [PostgreSQL behavior](postgresql-behavior.md) |
| A second, non-equivalent primary key or a relation name that blocks an index cannot be converged. | The operation is reported as different instead of failing with a raw duplicate error. | [PostgreSQL behavior](postgresql-behavior.md) |

### SQLite

| Limitation | Effect | Details |
| --- | --- | --- |
| A rebuild needs complete ownership of the table by the model. | A table with unknown triggers, views, virtual tables, expression or partial indexes, `STRICT` or `WITHOUT ROWID` is rejected. | [SQLite behavior](sqlite-behavior.md) |
| A rebuild needs an exclusive writer and temporary disk space. | Concurrent writers wait or fail during the rebuild. | [SQLite behavior](sqlite-behavior.md) |
| Attached databases are not supported. | An operation on an attached database is rejected. | [SQLite behavior](sqlite-behavior.md) |

### SQL Server

| Limitation | Effect | Details |
| --- | --- | --- |
| Absent catalog rows are ambiguous without adequate catalog permissions. | An object whose visibility cannot be proven is rejected. | [SQL Server behavior](sqlserver-behavior.md) |
| An unqualified name needs the default schema `dbo`. | A caller with another default schema must qualify the schema. | [SQL Server behavior](sqlserver-behavior.md) |
| Azure SQL Database, Azure SQL Managed Instance and Azure Synapse are not tested. | They are outside the platform matrix. | [Support and qualification](support-and-qualification.md#platform-matrix) |
| SQL Server on Linux containers runs on x64 only. | The live tests of the adapter are skipped on another architecture. | [Support and qualification](support-and-qualification.md#platform-matrix) |

### The application

| Limitation | Effect | Details |
| --- | --- | --- |
| An analysis reserves no state. | Writes and schema changes between analysis and execution must be kept away by the operator. | [Security design](security/security-design.md#analysis-to-execution) |
| Reports carry object names and facet values. | They need restricted storage. | [Observability and evidence handling](runbooks/observability.md) |

## Maintenance contract

A limitation is added in the pull request that introduces or finds it, with a
test that shows the rejection. It is changed or removed only when the same
missing, matching, different, retry, preflight and EF Core pipeline tests pass
for the capability on every affected server line.

## Primary sources

- [PostgreSQL 15 release notes: NULLS NOT DISTINCT](https://www.postgresql.org/docs/15/release-15.html)
- [MySQL: Statements that cause an implicit commit](https://dev.mysql.com/doc/refman/8.4/en/implicit-commit.html)
- [SQLite: ALTER TABLE](https://www.sqlite.org/lang_altertable.html)
- [SQL Server: Metadata visibility configuration](https://learn.microsoft.com/sql/relational-databases/security/metadata-visibility-configuration)
