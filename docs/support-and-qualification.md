# Support and qualification

## Product baseline

| Package | Target framework | Direct dependencies |
| --- | --- | --- |
| `Doka.EntityFrameworkCore.SafeMigrations` | `net10.0` | `Microsoft.EntityFrameworkCore.Relational` `[10.0.15, 10.1.0)` |
| `Doka.EntityFrameworkCore.SafeMigrations.MySql` | `net10.0` | the core package of the same version, `Doka.EntityFrameworkCore.MySql` `[10.7.1, 10.8.0)`, `MySqlConnector` `2.6.2`, `Microsoft.Extensions.DependencyInjection.Abstractions` `[10.0.15, 10.1.0)` |
| `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql` | `net10.0` | the core package of the same version, `Npgsql.EntityFrameworkCore.PostgreSQL` `[10.0.4, 11.0.0)`, `Microsoft.Extensions.DependencyInjection.Abstractions` `[10.0.15, 10.1.0)` |
| `Doka.EntityFrameworkCore.SafeMigrations.Sqlite` | `net10.0` | the core package of the same version, `Microsoft.EntityFrameworkCore.Sqlite.Core` `[10.0.15, 10.1.0)`, `Microsoft.Extensions.DependencyInjection.Abstractions` `[10.0.15, 10.1.0)` |
| `Doka.EntityFrameworkCore.SafeMigrations.SqlServer` | `net10.0` | the core package of the same version, `Microsoft.EntityFrameworkCore.SqlServer` `[10.0.15, 10.1.0)`, `Microsoft.Data.SqlClient` `6.1.8`, `System.Security.Cryptography.Pkcs` `10.0.15`, `Microsoft.Extensions.DependencyInjection.Abstractions` `[10.0.15, 10.1.0)` |

The versions are set in `Directory.Packages.props`. A version without a range
is a minimum. The SQLite package references no native SQLite bundle; the
application selects one.

## Framework release lines

| Line | Branch | Framework | Versions | Status |
| --- | --- | --- | --- | --- |
| 10 | `main` | .NET 10, EF Core 10 | `10.x` | active |

`.github/release-policy.json` on `main` is the source of the lines. It also
declares the branch `maintenance/10.x`, which is inactive while `main`
carries line 10.

## Platform matrix

| Component | Supported | Tested in CI |
| --- | --- | --- |
| MySQL | 8.4 LTS, 9.7 LTS | 8.4.13, 9.7.4 |
| MariaDB | 10.11 LTS, 11.4 LTS, 11.8 LTS, 12.3 LTS | 10.11.20, 11.4.14, 11.8.10, 12.3.4 |
| PostgreSQL | 14, 15, 16, 17, 18 | 14.25, 15.20, 16.16, 17.12, 18.7 |
| SQLite | 3.46.1 or later, with the native bundle the application selects | the default bundle of `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15, in memory and with file databases |
| SQL Server | 2019, 2022, 2025 | the images `2019-latest`, `2022-latest` and `2025-latest` at the digests of `docker/compose.yml` |
| EF Core | 10.0.x from 10.0.15 | 10.0.15 |
| Operating system of the tests | not restricted by the packages | Ubuntu 26.04 on x64 runners |

Support belongs to the release line of a database; the tests run against the
exact image that `docker/compose.yml` pins, each line as its own job.
[Limitations](limitations.md) lists what a line rejects.

PostgreSQL 14 reached its upstream end of life on 2026-11-12. It stays in the
matrix and is tested; the PostgreSQL project no longer fixes it.

Microsoft supports SQL Server in Linux containers on x64 only, so the SQL
Server tests count only from an x64 host. Azure SQL Database, Azure SQL
Managed Instance and Azure Synapse are not tested and not part of the matrix.
A managed MySQL, MariaDB or PostgreSQL service is not covered by its version
string either; no test runs against one.

Sources, retrieved 2026-11-20:

- [PostgreSQL versioning policy](https://www.postgresql.org/support/versioning/)
- [MySQL release model and LTS policy](https://dev.mysql.com/doc/refman/9.7/en/mysql-releases.html)
- [MariaDB Server release history](https://mariadb.org/mariadb/all-releases/)
- [SQL Server Linux container images](https://learn.microsoft.com/en-us/sql/linux/install-upgrade/quickstart-install-docker?view=sql-server-ver17)
- [GitHub-hosted runners](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)

## Maintenance

| Line | Receives | Until |
| --- | --- | --- |
| 10 | features, correctness fixes, security fixes and compatible dependency updates | 2028-11-14, the end of support of .NET 10 |

The date follows the
[.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core).
A fix is released in the next version of the line; earlier versions of the
line are not changed. Support is given without a response time.

## Test ownership

| Area | Test project | Runs in |
| --- | --- | --- |
| Definitions, planner, policy, reports, fingerprints, diagnostics, design-time scaffolding and the shared test utilities | `tests/Doka.EntityFrameworkCore.SafeMigrations.Tests` | `tests-unit.yml`, job `Core` |
| SQLite adapter against in-memory and file databases, the EF Core tools for SQLite and the sample | `tests/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests` | `tests-sqlite.yml` |
| Packed packages in applications that consume them: restore, build assets, scaffolding with and without the design package | `tests/Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests` | `tests-unit.yml`, job `Package consumers` |
| MySQL adapter against a server, and the EF Core tools with scripts and bundles | `tests/Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests` | `tests-mysql.yml`, one job per MySQL and MariaDB line |
| PostgreSQL adapter against a server, and the EF Core tools with scripts and bundles | `tests/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests` | `tests-postgres.yml`, one job per PostgreSQL line |
| SQL Server adapter against a server, and the EF Core tools with scripts and bundles | `tests/Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests` | `tests-sqlserver.yml`, one job per SQL Server line |

## Required behavioral coverage

The tests must cover, for every operation and on every database line of its
adapter:

- the missing, matching, different, unsupported and data-blocked state;
- a second run that changes nothing, and a retry after a failure;
- preflight and postflight analysis without target DDL;
- the run through a real EF Core migration with its history row;
- the migration lock, cancellation and connection ownership;
- generated strict and legacy migrations, their SQL scripts and bundles;
- changes of model-managed data, including a row with other live content;
- reports, failure codes and telemetry fields.

`.github/coverage-policy.json` sets these thresholds for the merged reports of
all test jobs of a run:

| Assembly | Lines | Branches |
| --- | --- | --- |
| `Doka.EntityFrameworkCore.SafeMigrations` | 92 % | 80 % |
| `Doka.EntityFrameworkCore.SafeMigrations.MySql` | 92 % | 75 % |
| `Doka.EntityFrameworkCore.SafeMigrations.PostgreSql` | 94 % | 84 % |
| `Doka.EntityFrameworkCore.SafeMigrations.Sqlite` | 90 % | 75 % |
| `Doka.EntityFrameworkCore.SafeMigrations.SqlServer` | 90 % | 75 % |

It also sets thresholds for 20 classes whose defects would change a decision,
generated SQL or data silently: the decision planner, the expression parser,
the fingerprints, the preflight projection, the pairing of model-managed data,
and in each adapter the classes that build guards, render expressions and
generate SQL.

## Performance evidence

`benchmarks/` holds one BenchmarkDotNet application for the core and one for
each adapter. They measure planning, SQL generation, catalog analysis and
migration runs, and they are started on demand. The measurements are evidence
for a change and are not a gate: no build fails because of a timing or an
allocation value. [Benchmarks](../benchmarks/README.md) describes how to run
and read them.

## Local verification levels

| Level | Command | Covers |
| --- | --- | --- |
| Repository tests | `./eng/testing/test.sh` | core, SQLite and package consumer tests, without a database server |
| One database line | `./eng/testing/test-provider.sh mariadb123 artifacts/providers/mariadb123` | the adapter tests and EF Core tooling tests of one line |
| Full run | `./eng/testing/test.sh` and `./eng/testing/test-provider.sh` for each of the fourteen targets | every test the CI runs; the SQL Server targets need an x64 host |

## Evidence boundaries

- The tests prove the behavior on the pinned images, not on other patches,
  forks, managed services or operating systems.
- A skipped SQL Server test on a host that is not x64 proves nothing; only the
  CI jobs count for SQL Server.
- The SQLite tests prove the default native bundle, not a custom SQLite build
  or SQLCipher.
- An analysis proves the state at the time of its read, not the state at
  execution.
- Coverage proves that code ran in a test, not that its result was checked.
- Benchmarks prove a measurement on one machine, not a guarantee.

## Adding or updating support

1. Record the decision under `docs/decisions/` when a database line, a
   framework line or a dependency range is added or removed.
2. For a database line, add its service with image tag and index digest to
   `docker/compose.yml`, its target to `eng/testing/test-provider.sh` and its
   job to the test workflow of its database and to the maintenance jobs of
   `.github/release-policy.json`; for a patch of an existing line,
   change tag and digest in `docker/compose.yml` only.
3. Run the full run of [Local verification levels](#local-verification-levels).
4. Update [Platform matrix](#platform-matrix), [Limitations](limitations.md),
   the [upgrade guide](guides/upgrading.md) and the changelog in the same pull
   request.
