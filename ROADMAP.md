# Roadmap

This roadmap describes intent, not a commitment. Items can change or be dropped; commitments are made only in [Support and qualification](docs/support-and-qualification.md).

Last reviewed on 2026-12-08. The direction and the non-goals cover at least the twelve months after that date.

## Direction

### Maintain both release lines

Fix defects of correctness, data integrity, security, recovery and resource
use in the core and in every adapter on the 11.x and the 10.x line, through
the existing public contracts:
new public surface is added only when a supported migration cannot be
expressed safely without it. A confirmed defect leads to a release; there is
no planned second feature version that completes an unfinished first one.
Horizon: every 11.x and 10.x version.

### Follow the supported dependencies and databases

Qualify new patches of EF Core 11, of `Doka.EntityFrameworkCore.MySql`, of the
Npgsql provider and of the SQL Server and SQLite providers, and new patches of
each supported database line, before a range or an image pin moves, and prefer
updates that remove a vulnerability. A new database line enters through a
recorded decision with the full test matrix. Horizon: every 11.x version.

### Move to the next platform major

Release the five packages for .NET 12 and EF Core 12 as a new major version,
with its own run of the adapter tests, the EF Core tooling tests and the
package consumer tests on every database line, while 11.x continues as a
maintenance line. Horizon: 12.0.

## Explicit non-goals

- A general schema synchronizer that drops, renames or repairs by inference:
  on a database with an unknown history a guess can destroy data.
- Automatic rewriting of the migration history, a destructive rollback of a
  converged baseline, or a weakened guard so that a deployment continues:
  each would record a state that was not proven.
- A different target model per database under one migration history: the
  packages converge different starting states to one model.
- Adapter code in the core, or a dependency between adapters: an application
  references only the adapter of its database.
- A build of `Doka.EntityFrameworkCore.MySql` from source in this repository:
  the MySQL adapter is tested against the published package, as applications
  consume it.
- A statement of compatibility with a managed database service or with a
  failover topology: no test runs against one.
- Benchmarks as a release gate: timing depends on the machine and would fail
  builds for reasons outside the code.

## Review triggers

- A new major version of .NET or EF Core, or a new line of a supported
  database.
- A vulnerability that requires a change of a dependency range or of the
  support policy.
- A confirmed requirement of an application that changes the priorities.
- A decision record that changes an item or a non-goal above.
