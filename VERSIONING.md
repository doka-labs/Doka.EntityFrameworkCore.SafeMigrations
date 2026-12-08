# Versioning

## Public API

The public API of Doka.EntityFrameworkCore.SafeMigrations is:

- every element listed in `PublicAPI.Shipped.txt` of the five projects under
  `src/`, with the behavior its XML documentation describes;
- the report codes, as [Failure codes](docs/runbooks/failure-codes.md) lists
  them;
- the JSON forms of a report, as the schemas under `schemas/` define them and
  the core package ships them;
- the formats of the model fingerprint and of the operation contract
  fingerprint;
- the names of the activity source, the meter, their activities, instruments
  and tags, as `SafeMigrationDiagnostics` publishes them.

Not part of the public API are `internal` types, including those the core
package exposes to its adapter packages through `InternalsVisibleTo`, the exact
text of generated SQL, and the texts of error and log messages. An application
that reacts to a failure checks the exception type or the report code, not a
message.

## Semantic versioning

Versions follow [Semantic Versioning 2.0.0](https://semver.org/spec/v2.0.0.html):

- a major version changes the public API incompatibly, or moves to the next
  major version of .NET and EF Core;
- a minor version adds to the public API compatibly or deprecates an element;
- a patch version fixes behavior that contradicts the documentation, without
  changing the public API.

## Pre-releases

A pre-release carries the suffix `-rc.N`, for example `11.0.0-rc.1`. A
pre-release is not stable: its public API and behavior can change until the
stable version of the same number.

## Breaking changes

Each of these is a breaking change and needs a new major version:

- **Source:** code that compiled no longer compiles, for example a removed
  overload.
- **Binary:** an application built against the earlier version no longer runs
  without a rebuild, for example a changed return type.
- **Behavior:** the same call gives another result, for example another
  decision of the planner for the same observed state and policy.

Single changes are classified by the
[.NET rules for library changes](https://learn.microsoft.com/dotnet/core/compatibility/library-change-rules).

## Deprecation

An element is deprecated in a minor version with `ObsoleteAttribute` and a
message that names its replacement, listed under `Deprecated` in the
changelog, and removed no earlier than the next major version.

## Public API change detection

`Microsoft.CodeAnalysis.PublicApiAnalyzers` compares every build with
`PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`; a public element missing
from them fails the build, so every change of the public API is visible in a
pull request. Package validation (`EnablePackageValidation`) runs at pack
time and checks the assemblies of each package against each other; after the
first stable release of a major version it also compares each package with the
last stable version of that major on nuget.org.

## Package versions

The five packages are released together with the same version. Their major
version is the major version of .NET and EF Core they target: `11.x` targets
.NET 11 and EF Core 11. Each adapter package depends on exactly the core
package of the same release, for example `[11.0.0]`; no adapter package
depends on another adapter package.
