---
id: D-023
status: implemented
date: 2026-12-14
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "PostgreSQL release lines of the support matrix"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-023 -- Qualify PostgreSQL 19 and retire PostgreSQL 14

## Context and Problem Statement

PostgreSQL 19.0 was released on 2026-11-19, and PostgreSQL 14 reached its
upstream end of life on 2026-11-12. The support matrix still declared 14
through 18. Which PostgreSQL lines should the next releases of both package
lines support?

## Decision Drivers

- Support every line the PostgreSQL project maintains.
- Test each supported line against its own pinned image.
- Keep no line in the matrix that no longer receives upstream fixes.

## Considered Options

- Add 19 and remove 14
- Add 19 and keep 14 as compatibility coverage

## Decision Outcome

Chosen option: "Add 19 and remove 14", because 15 through 19 are exactly the
lines the PostgreSQL project maintains. `docker/compose.yml` pins
`postgres:19.0` by tag and index digest, and the PostgreSQL tests run against
it as their own CI job. The PostgreSQL 14 pin and job are removed. The adapter
keeps reading the catalogs of older servers, but no release qualifies them.

### Consequences

- Good, because the matrix covers the newest PostgreSQL line.
- Good, because every tested line receives upstream fixes.
- Bad, because an application on PostgreSQL 14 must upgrade its server to
  stay inside the support matrix.

### Confirmation

- Run the PostgreSQL tests against each pinned line, including 19.0.

## Pros and Cons of the Options

### Add 19 and remove 14

- Good, because the matrix and the upstream support window agree.
- Bad, because 14 users lose qualification with the next release.

### Add 19 and keep 14 as compatibility coverage

- Good, because 14 users keep qualified releases.
- Bad, because the matrix keeps a line without security fixes.

## More Information

### Re-evaluation Triggers

- Re-evaluate when PostgreSQL releases a new major version.
- Re-evaluate when a supported line reaches its upstream end of life.

### Decision History

- 2026-12-14: Decision recorded with status proposed.
- 2026-12-14: Status changed from proposed to accepted.
- 2026-12-14: Status changed from accepted to implemented.

### Implementation References

- [compose.yml](../../docker/compose.yml)
- [tests-postgres.yml](../../.github/workflows/tests-postgres.yml)
- [Support and qualification](../support-and-qualification.md)

### Sources

- [PostgreSQL versioning policy](https://www.postgresql.org/support/versioning/) (primary source; retrieved 2026-12-14)
