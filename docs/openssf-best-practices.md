# OpenSSF Best Practices criteria

## Status

The [OpenSSF Best Practices project 14265](https://www.bestpractices.dev/projects/14265)
reports Passing; the README links its live badge. Passing is a self-assessment
of the maintainer, not an independent audit. The project entry is the authority
for the submitted answers.

The [Scorecard workflow](../.github/workflows/scorecard.yml) runs every Monday
and on dispatch from `main`, publishes its result to the Scorecard API and
uploads it to code scanning. The [Scorecard annotations](../.scorecard.yml)
explain why the pinned-dependency check does not apply to the dependency ranges
of a library. The live Scorecard viewer holds the current score; this document
does not repeat it.

The tables below cover the 126 distinct criteria of the Passing, Silver and
Gold levels in the
[criteria file](https://github.com/ossf/best-practices-badge/blob/880f1cb943a815f4418980391360d47e707321fa/criteria/criteria.yml)
of the project. A criterion that returns at a higher level with a stricter text
is listed once.

## Met

| Criteria | Place in this repository |
| --- | --- |
| `description_good`, `interact`, `documentation_basics`, `documentation_quick_start`, `english` | [README](../README.md), the package READMEs under `src/` |
| `sites_https`, `discussion`, `repo_public`, `repo_track`, `repo_interim`, `repo_distributed` | the public Git repository on GitHub with issues and pull requests |
| `maintained`, `maintenance_or_update` | [Maintenance](support-and-qualification.md#maintenance), [Breaking changes](../VERSIONING.md#breaking-changes), [Deprecation](../VERSIONING.md#deprecation) |
| `contribution`, `contribution_requirements`, `test_policy`, `test_policy_mandated`, `tests_are_added`, `tests_documented_added`, `regression_tests_added50`, `code_review_standards` | the [Doka Labs contributing guide](https://github.com/doka-labs/.github/blob/main/CONTRIBUTING.md), [Contributing](../CONTRIBUTING.md) |
| `floss_license`, `floss_license_osi`, `license_location` | [LICENSE](../LICENSE), the MIT license expression of every package |
| `documentation_interface` | the [API reference](https://doka-labs.github.io/Doka.EntityFrameworkCore.SafeMigrations/) |
| `version_unique`, `version_semver`, `version_tags`, `version_tags_signed` | [Versioning](../VERSIONING.md), [Release process](release-process.md), [Release publication](operations/release-publication.md) |
| `release_notes`, `release_notes_vulns` | [Changelog](../CHANGELOG.md), [Security fixes](release-governance.md#security-fixes) |
| `report_process`, `report_tracker`, `report_archive`, `vulnerability_report_process`, `vulnerability_report_private`, `vulnerability_response_process`, `vulnerability_report_credit`, `vulnerabilities_fixed_60_days`, `vulnerabilities_critical_fixed` | the Doka Labs [support guide](https://github.com/doka-labs/.github/blob/main/SUPPORT.md) and [security policy](https://github.com/doka-labs/.github/blob/main/SECURITY.md), [Support](../SUPPORT.md), [Security policy](../SECURITY.md) |
| `report_responses`, `enhancement_responses`, `vulnerability_report_response` | the response targets of the Doka Labs security policy and the history of the issue tracker |
| `governance`, `roles_responsibilities`, `code_of_conduct` | the Doka Labs [governance](https://github.com/doka-labs/.github/blob/main/GOVERNANCE.md) and [code of conduct](https://github.com/doka-labs/.github/blob/main/CODE_OF_CONDUCT.md) |
| `documentation_roadmap` | [Roadmap](../ROADMAP.md) |
| `documentation_architecture` | [Architecture](architecture.md) |
| `documentation_security`, `assurance_case`, `implement_secure_design` | [Security policy](../SECURITY.md), [Assurance cases](security/security-design.md#assurance-cases) |
| `know_secure_design`, `know_common_errors` | [Developer knowledge](security/secure-development.md#developer-knowledge) |
| `documentation_current` | a pull request that changes behavior, supported versions, the release or the repository settings changes the documents in the same pull request |
| `build`, `build_common_tools`, `build_floss_tools`, `build_preserve_debug`, `installation_common`, `installation_development_quick` | [Prerequisites](../CONTRIBUTING.md#prerequisites), [Build](../CONTRIBUTING.md#build), the installation in the [README](../README.md) |
| `test`, `test_invocation`, `test_most`, `test_continuous_integration`, `automated_integration_testing` | [Tests](../CONTRIBUTING.md#tests), [Test ownership](support-and-qualification.md#test-ownership), [Required behavioral coverage](support-and-qualification.md#required-behavioral-coverage), the [CI workflow](../.github/workflows/ci.yml) |
| `test_statement_coverage80`, `test_statement_coverage90` | the line coverage floor of every package is 90 % or more; see [Required behavioral coverage](support-and-qualification.md#required-behavioral-coverage) |
| `warnings`, `warnings_fixed`, `warnings_strict`, `coding_standards`, `coding_standards_enforced` | warnings as errors and analyzers in [Hardening](security/secure-development.md#hardening), the code style check in [Required engineering gates](../CONTRIBUTING.md#required-engineering-gates) |
| `external_dependencies`, `dependency_monitoring`, `updateable_reused_components`, `interfaces_current` | [Static analysis and dependency review](security/secure-development.md#static-analysis-and-dependency-review) |
| `static_analysis`, `static_analysis_common_vulnerabilities`, `static_analysis_fixed`, `static_analysis_often`, `no_leaked_credentials` | [Static analysis and dependency review](security/secure-development.md#static-analysis-and-dependency-review), [Code scanning](operations/repository-settings.md#code-scanning) |
| `dynamic_analysis`, `dynamic_analysis_fixed` | [Dynamic analysis evidence](security/secure-development.md#dynamic-analysis-evidence) |
| `input_validation`, `hardening` | [Input validation](security/secure-development.md#input-validation), [Hardening](security/secure-development.md#hardening) |
| `crypto_published`, `crypto_call`, `crypto_floss`, `crypto_working`, `crypto_weaknesses`, `crypto_random`, `crypto_credential_agility`, `crypto_used_network`, `crypto_tls12`, `crypto_certificate_verification`, `crypto_verification_private` | [Cryptographic boundary](security/secure-development.md#cryptographic-boundary) |
| `signed_releases`, `delivery_mitm`, `delivery_unsigned` | [Release process](release-process.md), [Verify a release](security/release-verification.md) |

## Open

| Criteria | State |
| --- | --- |
| `build_repeatable`, `build_reproducible` | `Deterministic`, `ContinuousIntegrationBuild` and committed lock files are set; no check builds the packages twice and compares them |
| `copyright_per_file`, `license_per_file` | the source files carry no `SPDX-FileCopyrightText` and `SPDX-License-Identifier` headers |
| `accessibility_best_practices` | every diagram carries `accTitle` and `accDescr`; the Doka Labs organization has no accessibility statement yet |

## Not met

| Criteria | Reason |
| --- | --- |
| `bus_factor`, `access_continuity`, `two_person_review`, `contributors_unassociated` | the project has one maintainer; the governance claims no continuity |
| `achieve_passing`, `achieve_silver`, `documentation_achievements` | Passing is achieved; Silver and Gold are not assessed |
| `test_branch_coverage80` | the branch coverage floor of three packages is 75 %; see [Required behavioral coverage](support-and-qualification.md#required-behavioral-coverage) |
| `dco` | no contributions from others so far |
| `small_tasks` | no maintained issues for new contributors |
| `internationalization` | libraries without a user interface; message texts are not a contract ([Versioning](../VERSIONING.md)) |
| `build_standard_variables`, `build_non_recursive`, `installation_standard_variables`, `dynamic_analysis_unsafe` | apply to native builds and memory-unsafe languages |
| `crypto_keylength`, `crypto_pfs`, `crypto_password_storage`, `crypto_algorithm_agility`, `sites_password_security` | the packages negotiate no keys and store no passwords; see [Cryptographic boundary](security/secure-development.md#cryptographic-boundary) |
| `dynamic_analysis_enable_assertions` | not adopted |
| `security_review` | not adopted: a dated self-review of the only maintainer proves nothing beyond the [assurance cases](security/security-design.md#assurance-cases) and [review triggers](security/security-design.md#review-triggers) |

## Primary sources

- [OpenSSF Best Practices criteria](https://www.bestpractices.dev/en/criteria)
- [Criteria file of the Best Practices badge](https://github.com/ossf/best-practices-badge/blob/880f1cb943a815f4418980391360d47e707321fa/criteria/criteria.yml)
- [OpenSSF Scorecard checks](https://github.com/ossf/scorecard/blob/main/docs/checks.md)
