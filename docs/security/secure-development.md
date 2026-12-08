# Secure development

## Review the boundary that changed

A pull request that changes a trust boundary of the
[security design](security-design.md#trust-boundaries) updates the threats,
controls and assurance cases there and the invariants in
[SECURITY.md](../../SECURITY.md) in the same pull request; the review checks
that the controls still hold. Merging follows the rulesets in
[Repository settings](../operations/repository-settings.md#rulesets-and-required-checks).

A fix of a security or correctness defect reproduces the cause with synthetic
input, adds a test that fails on the old behavior and one for the legitimate
case on every affected database line, and corrects the owning code; it does
not suppress a diagnostic, loosen a policy or lower a threshold.

## Developer knowledge

The [contributing guide](../../CONTRIBUTING.md) lists the product rules, the
[architecture decisions](../decisions/README.md) record the reasons behind
each contract, and the security design names the threats a change must keep
in mind.

## Input validation

| Untrusted input | Where it is checked | Evidence |
| --- | --- | --- |
| Definitions of a migration: names, types, facets and policies | validated when the operation is built; an invalid definition throws before any SQL exists | [definition tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/SafeMigrationDefinitionTests.cs) |
| SQL expressions of defaults, computed columns and CHECK constraints | a bounded parser that accepts the modeled grammar and reports everything else as unsupported | [expression parser tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Expressions/SafeMigrationSqlExpressionParserTests.cs) |
| Object names and values read from a database catalog | never concatenated into analysis SQL: they stay parameters, and identifiers of a command pass the SQL generation helper of the provider | [catalog probe tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Analysis/SafeMigrationCatalogProbeBatchTests.cs), [property tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Properties/SafeMigrationContractPropertyTests.cs) |
| Provider annotations of a column or an index | an allowlist of modeled annotations; an unknown, malformed or contradictory one is rejected | [column annotation tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests/Unit/MySqlSafeMigrationColumnAnnotationTests.cs) |
| Migration operations that the design-time tools receive from EF Core | only the documented operation shapes are rewritten; an unknown shape stops the scaffolding | [scaffolding tests](../../tests/Doka.EntityFrameworkCore.SafeMigrations.Tests/Unit/Scaffolding/SafeMigrationScaffoldingTests.Annotations.cs) |

Each check accepts what is valid and rejects the rest; none is a list of
forbidden values. Raw SQL and ordinary EF Core operations of a migration are
not input of the packages and are not checked.

## Hardening

| Mechanism | Where it is turned on |
| --- | --- |
| Nullable reference types, analyzers at `latest-Recommended` and warnings as errors | `Directory.Build.props` |
| Public API files, so that every change of the public API is visible | `src/Directory.Build.props` |
| No `unsafe` code in the packages | no project sets `AllowUnsafeBlocks` |
| An unknown or unproven database state is never treated as a match | [assurance case](security-design.md#unknown-state-authorizes-no-convergence) |
| A safe operation without its adapter stops before target DDL | [assurance case](security-design.md#analysis-and-history-keep-separate-authority) |
| Bounded catalog queries and explicit cancellation | [assurance case](security-design.md#resource-and-failure-bounds-stay-explicit) |
| Telemetry without credentials, SQL, object names or row values | [assurance case](security-design.md#telemetry-carries-no-protected-content) |

The packages make no trimming or NativeAOT promise, so the trim and AOT
analyzers are not enabled.

## Static analysis and dependency review

| Check | Where it runs | What it blocks |
| --- | --- | --- |
| .NET analyzers at `latest-Recommended` with warnings as errors, and the public API files | every build, locally and in CI | a build with an analyzer warning or an undeclared public API change |
| Code style (`code-style.yml`) | `.github/workflows/ci.yml` | the required check `required / Required` |
| Architecture document (`architecture-document.yml`), which holds the package boundaries against the code | `.github/workflows/ci.yml` | the required check `required / Required` |
| CodeQL default setup for C# and GitHub Actions | GitHub code scanning on pull requests and weekly | a merge with an error or a high or critical security alert (ruleset `main`) |
| Workflow lint: actionlint, zizmor and shellcheck (`workflow-lint.yml`) | `.github/workflows/ci.yml` | the required check `required / Required` |
| Dependency review (`dependency-review.yml`) | `.github/workflows/dependency-review.yml` on pull requests | the required check `dependency-review / Review` for a new dependency with an advisory of high or critical severity or with a license outside the allowed set |
| NuGet audit of every project for direct and transitive advisories of every severity (`dependency-audit.yml`) | `.github/workflows/dependency-audit.yml`, every night | nothing in regular builds, which show an advisory as a warning; the audit run fails and shows the advisory |
| Locked restore of the committed `packages.lock.json` files | every CI build | a build whose resolved packages differ from the reviewed lock files |
| Dependabot updates for NuGet, the .NET SDK, GitHub Actions and the database images | `.github/dependabot.yml` | nothing; each update runs the CI |
| OpenSSF Scorecard | `.github/workflows/scorecard.yml`, every week | nothing; the results appear in code scanning |

The audit covers known NuGet advisories for the dependency graphs of the
projects. It does not find unknown vulnerabilities, and it does not cover the
installed SDK and runtime, the implementations of GitHub Actions or the
operating system of the database images; those follow the advisories of their
vendors and the Dependabot updates.

The dependency review allows the licenses Apache-2.0, BSD-2-Clause,
BSD-3-Clause, CC0-1.0, ISC, MIT, MIT-0, PostgreSQL and Unlicense. Two packages
have a reviewed license file instead of such an expression and are allowed at
exactly one version each, named in `.github/workflows/dependency-review.yml`:
`Microsoft.Data.SqlClient.SNI.runtime` 7.1.2 of the SQL Server driver stack,
whose license file is the same as that of the earlier reviewed 6.0.3, and
`SQLite` 3.53.4, the native library of the default SQLite bundle that the
tests, benchmarks and the sample use. Any other version of them fails the
review until its license is reviewed. The SQL Server package references the
driver package and bundles none of its binaries; the SQLite package references
no native bundle.

An update of the EF Core design or tools packages also changes the source
that the scaffolder generates; the EF Core tooling tests and the package
consumer tests run the strict and the legacy scaffolding of every adapter
against it.

For each finding of an audit:

1. Identify the exact package and version, the advisory and the direct or
   transitive dependency path in the report.
2. Distinguish a real advisory from unavailable data or an incomplete
   restore; a result counts as clean only when the advisory source was
   reachable.
3. Review a compatible update or a higher package floor. Do not silence the
   audit or add a blanket suppression.
4. Run the audit and the tests again. A passing audit alone is no evidence of
   compatibility.

A failed audit is visible in GitHub Actions; it opens no issue and no pull
request.

## Dynamic analysis evidence

The adapter tests run against real servers of every database line in
containers and cover conflicting definitions and data, failures in the
middle of a migration, retries and cancellation. Property tests with FsCheck
generate and shrink inputs for the order and canonical form of fingerprints,
the equivalence of structured expressions, the rendering of identifiers and
the rejection of fragments of another provider. The EF Core tooling tests
scaffold migrations, build them and apply their scripts and bundles to a
server. The
[test ownership](../support-and-qualification.md#test-ownership) lists the
projects. No fuzzing runs.

## Cryptographic boundary

The packages encrypt and decrypt nothing and handle no passwords or keys;
the driver of each provider owns TLS and authentication. The core uses
SHA-256 from the base class library for the model fingerprint and the
operation contract fingerprint, and the SQL Server adapter uses it for the
fingerprint of a constraint contract and for the names of the SQL variables it
generates for computed columns. These hashes detect a changed definition or
derive a fixed-length name; they protect no secret. Signing of tags,
packages and attestations happens in the release workflows, not in the
libraries.

## Reports, advisories, and credentials

- Vulnerabilities are reported privately as the
  [security policy](../../SECURITY.md) describes; private vulnerability
  reporting is enabled for the repository.
- A finding of the dependency audit is handled as the list under
  [Static analysis and dependency review](#static-analysis-and-dependency-review)
  describes.
- Secret scanning with push protection is enabled for the repository.
- The repository holds no credentials of a real system. The database
  services of `docker/compose.yml` use known test passwords and listen on
  the IPv4 loopback address only. The release obtains a short-lived nuget.org
  API key through Trusted Publishing in the publish job; the only stored
  secret is the nuget.org user name `NUGET_USER` of the `nuget` environment.
- If a real credential is exposed, it is revoked at its issuer first;
  deleting a line or rewriting history does not revoke a key. An incident
  that involves source, signing, nuget.org ownership or CI credentials stops
  publication until the affected authority is established again.

## Primary sources

- [GitHub: About code scanning with CodeQL](https://docs.github.com/en/code-security/code-scanning/introduction-to-code-scanning/about-code-scanning-with-codeql)
- [GitHub: About dependency review](https://docs.github.com/en/code-security/supply-chain-security/understanding-your-software-supply-chain/about-dependency-review)
- [NuGet: Auditing package dependencies](https://learn.microsoft.com/nuget/concepts/auditing-packages)
- [GitHub: About secret scanning](https://docs.github.com/en/code-security/secret-scanning/introduction/about-secret-scanning)
- [NuGet: Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
- [FsCheck: Running tests](https://fscheck.github.io/FsCheck/RunningTests.html)
