---
id: D-021
status: implemented
date: 2026-12-07
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Where the checks of a pull request, the release qualification, the publication, and the product checks of the packages live"
supersedes: []
superseded-by: []
amends: [D-006, D-007, D-018]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-021 -- Run verification and releases through the shared workflows

## Context and Problem Statement

D-006, D-007 and D-018 were implemented with tooling this repository owned:
Python modules for release lines, publication and coverage, shell gates for
package qualification, provenance and readback, and tests for all of them. Four
further shell scripts checked the product itself outside the test results: the
EF Core tools against MySQL, MariaDB and PostgreSQL, against SQLite and against
SQL Server, and isolated consumers of the packed packages. The sibling
repositories of the organization need the same checks and the same release
path, and each carried its own variant.

The organization now maintains reusable workflows and their tools in
`doka-labs/workflows`. This repository calls them at one pinned commit for
code style, workflow lint, dependency audit and review, decision records, the
architecture document, the coverage gate, the package check, the API
reference, the release policy, the release lines, the qualification, the
release candidate and the publication.

Which parts of this tooling stay in the repository, and where do the product
checks of the four scripts run?

## Decision Drivers

- A check that every repository of the organization needs should exist once.
- A release line must be checked with the tool version its workflows pin.
- A check of the product should appear in the test results, fail on its own
  and run with the same command as every other test.
- A contributor should need no software beyond the SDK, Docker and Bash for
  the local test runs.

## Considered Options

- Call the shared workflows and run the product checks as tests
- Call the shared workflows and keep the product check scripts
- Keep the repository-owned tooling as decided in D-006 and D-018

## Decision Outcome

Chosen option: "Call the shared workflows and run the product checks as
tests", because the shared workflows cover the common checks and the release
path, and a product check that is a test reports its result where every other
result is read.

The repository keeps the test projects, the two scripts under `eng/testing/`
that run them, `eng/pre-tag-check.sh`, which fetches the shared tools at the
pinned commit, and the asset projects under `eng/ef-ownership/` and
`eng/package-consumer/` that the tests scaffold into and build.
`.github/release-policy.json` holds the repository's values for the shared
tools. `docker/compose.yml` pins the database images; the test fixtures read
the pins from it.

The EF Core tooling checks are tests of the database adapter test projects.
One tools run per project scaffolds, builds, scripts and bundles in a copy of
the tree, and the tests look at its products. The package consumer checks are
a test project of their own, because they need all five packages and no
database.

Removed are the repository-owned release, publication, coverage and package
qualification tools with their tests, the four product check scripts with
their self-tests, the image manifest that duplicated the image pins, and the
test that compared the workflow files with a fixed text.

Four steps of the package consumer script are not carried over, because the
kept tests show the same facts: the second restore in locked mode, the
separate compile step, the count of the design-time attribute in generated
source, and the run of the consumer program with the opposite expectation.

The decision records are checked by the shared `madr-check` workflow, and its
generated index replaces the hand-kept table. D-007 decided against an
ADR-specific tool in this repository; that part is amended.

### Consequences

- Good, because one implementation of the common checks and of the release
  path serves every repository of the organization.
- Good, because each release line checks with the tool version it pins.
- Good, because the tests that the old tooling could only start in a copy of
  the tree, and that every ordinary test run skipped, now run as ordinary
  tests.
- Good, because the local test runs need no Python; only the pre-tag check
  of a maintainer runs the Python tools of the shared workflows.
- Bad, because a change to a shared check needs a release of the shared
  workflows before this repository can use it.
- Bad, because every run of a database adapter test project now includes a
  tools run of several minutes.
- Bad, because the SQL Server tests that apply a migration run only on an x64
  host, so a developer on another architecture sees them skipped.
- Bad, because D-006 and D-018 describe tooling that no longer exists in this
  repository; their decisions on what is verified remain, their
  implementation sections are history.

### Confirmation

- Every `uses: doka-labs/workflows/...` line under `.github/workflows/` pins
  the same full commit.
- `./eng/testing/test.sh` passes without the removed tools.
- `./eng/testing/test-provider.sh` passes for every target of
  `docker/compose.yml`.
- The package consumer tests pass against packages packed from the tree.
- `eng/pre-tag-check.sh` passes for the version to release.

## Pros and Cons of the Options

### Call the shared workflows and run the product checks as tests

- Good, because nothing is implemented twice.
- Good, because a failed product check names its test instead of a line of a
  script log.
- Bad, because the test projects take longer to run.

### Call the shared workflows and keep the product check scripts

- Good, because the test projects stay as fast as before.
- Bad, because the results of the scripts stay outside the test results and
  the coverage of the release qualification.
- Bad, because the scripts need their own tests against stand-ins for
  `dotnet` and `docker`.

### Keep the repository-owned tooling as decided in D-006 and D-018

- Good, because the repository does not depend on another repository for its
  release.
- Bad, because every sibling repository repeats the same tooling.
- Bad, because a maintenance line cannot check with a tool version of its own.

## More Information

This decision amends D-006, D-007 and D-018: what they verify stays decided,
where it is implemented moves to the shared workflows and to the test
projects.

### Re-evaluation Triggers

- Re-evaluate when a release fails because of a defect in the shared workflows
  that this repository cannot work around by pinning.
- Re-evaluate the place of the tooling tests when a database adapter test
  project becomes too slow for the pull request checks.

### Decision History

- 2026-12-07: Decision recorded with status proposed.
- 2026-12-07: Stated that the pre-tag check of a maintainer still runs the
  Python tools of the shared workflows.
- 2026-12-07: Status changed from proposed to accepted.
- 2026-12-07: Status changed from accepted to implemented.

### Implementation References

- `.github/workflows/ci.yml`
- `.github/workflows/pull-request.yml`
- `.github/workflows/release-candidate.yml`
- `.github/workflows/release-lines.yml`
- `.github/workflows/maintenance.yml`
- `.github/release-policy.json`
- `eng/pre-tag-check.sh`
- `eng/testing/test.sh`
- `eng/testing/test-provider.sh`
- `tests/Shared/Database/Tooling/EfToolingSession.cs`
- `tests/Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests/PackedPackages.cs`

### Sources

- No external sources; repository evidence only.
