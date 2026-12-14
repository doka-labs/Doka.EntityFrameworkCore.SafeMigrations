# Decisions

| ID | Title | Status | Date | Supersedes | Superseded by | Amends | Amended by | Depends on |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [D-001](D-001-package-and-slice-boundaries.md) | Separate provider packages and use hybrid vertical slices | implemented | 2026-12-07 | - | - | - | D-013 | - |
| [D-002](D-002-explicit-convergence-contract.md) | Converge explicit owned objects to one canonical application model | implemented | 2026-11-19 | - | - | - | D-008, D-011, D-013 | - |
| [D-003](D-003-public-provider-integration.md) | Integrate through the public Doka SPI and explicit Npgsql composition | implemented | 2026-12-07 | - | - | - | D-013 | - |
| [D-004](D-004-analysis-and-execution-lifecycle.md) | Separate read-only analysis from guarded execution and recovery | implemented | 2026-11-19 | - | - | - | D-009, D-011, D-012, D-013 | - |
| [D-005](D-005-bounded-evidence-and-privacy.md) | Bound catalog work and separate deployment evidence from telemetry | implemented | 2026-12-07 | - | - | - | D-009, D-010, D-011, D-012, D-013 | - |
| [D-006](D-006-package-qualification-and-release.md) | Qualify untagged source before protected publication | implemented | 2026-12-07 | - | - | - | D-013, D-018, D-021 | - |
| [D-007](D-007-documentation-and-madr.md) | Adopt Doka's MADR document standard without duplicating its toolchain | implemented | 2026-12-07 | - | - | - | D-021 | - |
| [D-008](D-008-automatic-safe-migration-scaffolding.md) | Scaffold source-frozen safe table migrations through EF design services | implemented | 2026-12-07 | - | - | D-002 | D-009, D-010, D-013 | - |
| [D-009](D-009-model-managed-data-convergence.md) | Converge model-managed data through guarded source transitions | implemented | 2026-12-07 | - | - | D-004, D-005, D-008 | D-010, D-013 | - |
| [D-010](D-010-excluded-table-model-managed-data-ownership.md) | Extend excluded-table ownership to model-managed data explicitly | implemented | 2026-12-07 | - | - | D-005, D-008, D-009 | - | - |
| [D-011](D-011-lossless-column-repair-and-actionable-diagnostics.md) | Repair only proven lossless column transitions | implemented | 2026-11-19 | - | - | D-002, D-004, D-005 | D-012 | - |
| [D-012](D-012-self-describing-report-views.md) | Serialize selected report entries as an explicit view | implemented | 2026-11-19 | - | - | D-004, D-005, D-011 | - | - |
| [D-013](D-013-sqlite-provider-and-atomic-rebuilds.md) | Add SQLite through official-provider composition and atomic rebuilds | implemented | 2026-11-19 | - | - | D-001, D-002, D-003, D-004, D-005, D-006, D-008, D-009 | D-020 | - |
| [D-014](D-014-mariadb-catalog-snapshot-for-batched-classification.md) | Snapshot the scoped catalog for batched classification on MariaDB | implemented | 2026-11-19 | - | - | - | - | - |
| [D-015](D-015-owned-atomic-required-column-additions.md) | Own atomic required-column additions and forward recovery | proposed | 2026-12-07 | - | - | - | - | - |
| [D-016](D-016-actionable-diagnostics-and-operation-identity.md) | Share actionable diagnostics and operation identity | proposed | 2026-11-19 | - | - | - | - | - |
| [D-017](D-017-generated-expression-and-dependency-contracts.md) | Generated-expression and dependency contracts | proposed | 2026-11-19 | - | - | - | - | - |
| [D-018](D-018-release-lines-and-monotonic-publication.md) | Separate release-line qualification from publication authority | implemented | 2026-12-07 | - | - | D-006 | D-021 | - |
| [D-019](D-019-explicit-table-storage-contracts.md) | Preserve explicit table storage contracts | proposed | 2026-11-19 | - | - | - | - | - |
| [D-020](D-020-atomic-retiring-table-foreign-keys.md) | Certify foreign keys on atomically retiring tables | proposed | 2026-11-19 | - | - | D-013 | - | - |
| [D-021](D-021-shared-workflows-replace-repository-tooling.md) | Run verification and releases through the shared workflows | implemented | 2026-12-07 | - | - | D-006, D-007, D-018 | - | - |
| [D-022](D-022-typed-extension-groups.md) | Guard typed extension groups at the migration command boundary | implemented | 2026-12-14 | - | - | - | - | - |
| [D-023](D-023-postgresql-19-and-14-retirement.md) | Qualify PostgreSQL 19 and retire PostgreSQL 14 | implemented | 2026-12-14 | - | - | - | - | - |

## Relationships

```mermaid
flowchart LR
    D_008["D-008"] -->|amends| D_002["D-002"]
    D_009["D-009"] -->|amends| D_004["D-004"]
    D_009["D-009"] -->|amends| D_005["D-005"]
    D_009["D-009"] -->|amends| D_008["D-008"]
    D_010["D-010"] -->|amends| D_005["D-005"]
    D_010["D-010"] -->|amends| D_008["D-008"]
    D_010["D-010"] -->|amends| D_009["D-009"]
    D_011["D-011"] -->|amends| D_002["D-002"]
    D_011["D-011"] -->|amends| D_004["D-004"]
    D_011["D-011"] -->|amends| D_005["D-005"]
    D_012["D-012"] -->|amends| D_004["D-004"]
    D_012["D-012"] -->|amends| D_005["D-005"]
    D_012["D-012"] -->|amends| D_011["D-011"]
    D_013["D-013"] -->|amends| D_001["D-001"]
    D_013["D-013"] -->|amends| D_002["D-002"]
    D_013["D-013"] -->|amends| D_003["D-003"]
    D_013["D-013"] -->|amends| D_004["D-004"]
    D_013["D-013"] -->|amends| D_005["D-005"]
    D_013["D-013"] -->|amends| D_006["D-006"]
    D_013["D-013"] -->|amends| D_008["D-008"]
    D_013["D-013"] -->|amends| D_009["D-009"]
    D_018["D-018"] -->|amends| D_006["D-006"]
    D_020["D-020"] -->|amends| D_013["D-013"]
    D_021["D-021"] -->|amends| D_006["D-006"]
    D_021["D-021"] -->|amends| D_007["D-007"]
    D_021["D-021"] -->|amends| D_018["D-018"]
```
