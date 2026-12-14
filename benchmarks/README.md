# Benchmarks

Five executables, one for the core and one for each adapter, measure
SafeMigrations paths with BenchmarkDotNet. They are started explicitly:
ordinary builds, tests and CI start no measurement. Measurements are not a
gate; see
[Performance evidence](../docs/support-and-qualification.md#performance-evidence).

## Run settings

Build in Release and select benchmarks with BenchmarkDotNet's own options:

```sh
dotnet build Doka.EntityFrameworkCore.SafeMigrations.slnx --configuration Release
dotnet run --project benchmarks/Doka.EntityFrameworkCore.SafeMigrations.Benchmarks --configuration Release --no-build -- --list flat
dotnet run --project benchmarks/Doka.EntityFrameworkCore.SafeMigrations.Benchmarks --configuration Release --no-build -- --filter '*' --job Dry --artifacts artifacts/performance/core
```

Expected: the build ends with `Build succeeded.`, `--list flat` prints one
benchmark per line, and the dry run exits with code 0 and writes one
`*-report-full.json` per benchmark type to
`artifacts/performance/core/results`.

The other executables are `Doka.EntityFrameworkCore.SafeMigrations.MySql.Benchmarks`,
`Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Benchmarks`,
`Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Benchmarks` and
`Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Benchmarks`.

Every run adds the memory diagnoser and the full JSON exporter. `--job Dry`
checks that the selected cases execute and export, not their performance;
remove it for BenchmarkDotNet's normal job, or use `--job Short` for a shorter
exploratory run. A narrower `--filter` suits focused work but does not show
that the whole suite executes.

The entry points reject three options:

- `--resume`, because every selected case must execute and produce its
  evidence in the current run;
- `--logBuildOutput` and `--generateBinLog`, because generated builds inherit
  environment variables and their diagnostic output can expose database
  credentials.

`--envVars` is supported for other names, but it cannot override
`SAFE_MIGRATIONS_ATTRIBUTION_OUTPUT`,
`SAFE_MIGRATIONS_SQLSERVER_ATTRIBUTION_OUTPUT` or
`SAFE_MIGRATIONS_SQLSERVER_ATTRIBUTION_CONNECTION`; set these in the shell. A
child-job override would bypass the normalization of the output path or show
the connection string as a reported job parameter.

## Feature families

| Family | Benchmark types |
| --- | --- |
| Core | `CoreColumnBenchmarks`, `CoreDeepEqualityBenchmarks`, `CoreEvidenceBenchmarks`, `CoreModelManagedDataBenchmarks`, `CoreProjectionBenchmarks`, `CoreReportViewBenchmarks` |
| MySQL and MariaDB | `MySqlAllocationBenchmarks`, `MySqlAnalyzerBenchmarks`, `MySqlGeneratedDependencyCatalogBenchmarks`, `MySqlGenerationBenchmarks`, `MySqlMigrationBenchmarks`, `MySqlModelFingerprintBenchmarks` |
| PostgreSQL | `PostgreSqlAllocationBenchmarks`, `PostgreSqlAnalyzerBenchmarks`, `PostgreSqlGenerationBenchmarks`, `PostgreSqlGuardBenchmarks`, `PostgreSqlMigrationBenchmarks`, `PostgreSqlPlaceholderBenchmarks` |
| SQLite | `SqliteGenerationBenchmarks`, `SqliteMigrationBenchmarks`, `SqliteModelManagedDataAnalysisBenchmarks` |
| SQL Server | `SqlServerAnalyzerBenchmarks`, `SqlServerCanonicalModelBenchmarks`, `SqlServerCatalogCommandAssemblyBenchmarks`, `SqlServerComputedDropCaptureBenchmarks`, `SqlServerGenerationBenchmarks`, `SqlServerGuardGenerationBenchmarks`, `SqlServerMatchingTransitionCaptureBenchmarks`, `SqlServerModelManagedDataBenchmarks`, `SqlServerRepairBenchmarks` |
| Native catalog and runtime | `MySqlLiveCatalogBenchmarks`, `MySqlLiveRuntimeBenchmarks`, `MySqlLiveRuntimeGenerationBenchmarks`, `PostgreSqlLiveCatalogBenchmarks`, `PostgreSqlLiveColumnAttributionBenchmarks`, `SqlServerLiveCatalogBenchmarks` |

The four adapter executables also accept the prefix
`--maintenance-attribution`, which selects their attribution benchmark
classes; the arguments after it are BenchmarkDotNet options:

```sh
SAFE_MIGRATIONS_ATTRIBUTION_SOURCE=candidate \
SAFE_MIGRATIONS_ATTRIBUTION_OUTPUT=artifacts/performance/maintenance-postgresql \
dotnet run --project benchmarks/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Benchmarks \
  --configuration Release --no-build -- \
  --maintenance-attribution --filter '*' --job Dry \
  --artifacts artifacts/performance/maintenance-postgresql-bdn
```

Expected: the command exits with code 0, writes `postgresql-eligibility-*.json`
to `artifacts/performance/maintenance-postgresql` and `*-report-full.json` to
`artifacts/performance/maintenance-postgresql-bdn/results`.

`SAFE_MIGRATIONS_ATTRIBUTION_OUTPUT` selects the output of the structural
evidence, separate from BenchmarkDotNet's JSON. A relative directory is
resolved against the working directory of the caller before BenchmarkDotNet
starts child processes. PostgreSQL and SQL Server also accept
`--column-attribution`. The optional native attribution of SQL Server reads
`SAFE_MIGRATIONS_SQLSERVER_ATTRIBUTION_CONNECTION` and writes through
`SAFE_MIGRATIONS_SQLSERVER_ATTRIBUTION_OUTPUT`.

## Providers and resource ownership

The default inventory of every executable opens no connection. The native
workloads are behind explicit modes and need a dedicated diagnostic server:

| Executable suffix | Mode | Native workload | Connection variable |
| --- | --- | --- | --- |
| `.MySql` | `--live-catalog` | 100 managed tables, clean or with 1,000 foreign tables | `SAFE_MIGRATIONS_MYSQL_BENCHMARK_CONNECTION` |
| `.MySql` | `--live-runtime` | Initial migration and replay from four legacy states | `SAFE_MIGRATIONS_MYSQL_BENCHMARK_CONNECTION` |
| `.PostgreSql` | `--live-catalog` | 100 managed tables, clean or with 1,000 foreign tables | `SAFE_MIGRATIONS_POSTGRES_BENCHMARK_CONNECTION` |
| `.PostgreSql` | `--live-column-attribution` | 16 actual catalog and runtime column fixtures | `SAFE_MIGRATIONS_POSTGRES_BENCHMARK_CONNECTION` |
| `.SqlServer` | `--live-catalog` | 100 managed tables, clean or with 1,000 foreign tables | `SAFE_MIGRATIONS_SQLSERVER_BENCHMARK_CONNECTION` |

Set the variable in the shell or in a private CI secret, never through
`--envVars`, benchmark parameters, committed files or a command-line value.
The account must be able to create and drop databases. Setup creates a new
generated database; cleanup removes only that database, never the one named
in the connection. For example:

```sh
dotnet run --project benchmarks/Doka.EntityFrameworkCore.SafeMigrations.MySql.Benchmarks \
  --configuration Release -- --live-catalog --filter '*' --job Short \
  --artifacts artifacts/performance/live-bdn/mysql
```

Expected: the command exits with code 0 and writes `*-report-full.json` to
`artifacts/performance/live-bdn/mysql/results`.

`--list flat` after a mode lists its cases without contacting a server.

## Measurement boundaries

- Preparation, reset and functional validation run outside the measured
  invocations. A fixture that changes the database rejects a further
  invocation before it executes SQL, so a replay is never measured as an
  initial application.
- The memory diagnoser reports managed allocations of the process. It
  measures neither native memory nor the peak of live memory, and its counters
  are diagnostics, not an object census: on affected .NET runtimes a
  background garbage collection can add a positive delta to an interval that
  allocated nothing.
- Deterministic ADO.NET probes with prepared clients are not evidence about a
  database server; only the native modes are.
- `ExactStateHash` of the SQLite attribution hashes the ordered
  classification states and codes to show that a replay is equal. It is not a
  fingerprint of a workload or model, and different model sizes can give the
  same hash.
- Functional tests assert no sampled allocation count; decisions, SQL and
  value equality stay in the tests, allocation performance is measured here.

## Exports and comparisons

BenchmarkDotNet writes its logs and `*-report-full.json` below the directory
given with `--artifacts`. Use a fresh directory for every run. For a
requested run, an invalid configuration, a failed generated build, a missing
or failed case and a missing or invalid export fail the command; the numeric
values never decide success.

Compare runs only with the same workload, parameters, job settings, server
image, runtime and host, and keep the source revision with both artifact
directories. Compare attribution evidence by `Workload`, `ModelTables`,
`Windows` and `ChangingModel`. A measurement on one host or runtime patch
does not establish a general speedup or a guaranteed allocation size.
