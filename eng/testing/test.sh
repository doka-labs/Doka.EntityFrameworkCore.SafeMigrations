#!/usr/bin/env bash

# Runs the test projects that need no database server: the core tests, the
# SQLite adapter tests and the package consumer tests. Without an argument it
# runs all three; with the arguments core, sqlite or package-consumer it runs
# the named ones.

set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
tests="${repo_root}/tests/Doka.EntityFrameworkCore.SafeMigrations"
core_project="${tests}.Tests/Doka.EntityFrameworkCore.SafeMigrations.Tests.csproj"
sqlite_project="${tests}.Sqlite.Tests/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests.csproj"
consumer_project="${tests}.PackageConsumer.Tests/Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests.csproj"

# WHY: Tolerating an unreachable feed suits an offline developer loop, where a warm package cache can still
# satisfy the graph. On a runner it would let a feed outage produce a silently different resolution.
restore_options=(--tl:off)
if [[ "${CI:-false}" != "true" ]]; then
    restore_options+=(--ignore-failed-sources)
fi

results_directory="${SAFE_MIGRATIONS_TEST_RESULTS_DIR:-${repo_root}/artifacts/coverage}"
mkdir -p "${results_directory}"

run_project() {
    local project="$1"
    local name="$2"
    local prefix

    dotnet restore "${project}" "${restore_options[@]}"
    dotnet build "${project}" --configuration Release --no-restore --tl:off

    # WHY: Reserve a new prefix in this directory; a stale report cannot satisfy this invocation.
    prefix="$(mktemp "${results_directory}/${name}-XXXXXXXX")"
    # WHY: With --no-build the test application receives every option dotnet test does not know, and it
    # rejects the MSBuild switch --tl:off. Its own options keep the log free of progress output.
    dotnet test --project "${project}" --configuration Release --no-build --no-restore \
        --no-progress --no-ansi \
        --coverlet \
        --coverlet-output-format cobertura \
        --coverlet-file-prefix "${prefix##*/}" \
        --results-directory "${results_directory}" \
        --report-xunit-trx \
        --report-xunit-trx-filename "${name}.trx"
}

run_package_consumer() {
    # WHY: The package consumer tests start builds of packed packages in other processes and load no product
    # assembly themselves, so a coverage report of their own process would be empty.
    dotnet restore "${consumer_project}" "${restore_options[@]}"
    dotnet build "${consumer_project}" --configuration Release --no-restore --tl:off
    dotnet test --project "${consumer_project}" --configuration Release --no-build --no-restore \
        --no-progress --no-ansi \
        --results-directory "${results_directory}" \
        --report-xunit-trx \
        --report-xunit-trx-filename package-consumer.trx
}

if [[ "$#" -eq 0 ]]; then
    set -- core sqlite package-consumer
fi

for suite in "$@"; do
    case "${suite}" in
        core)
            run_project "${core_project}" core
            ;;
        sqlite)
            run_project "${sqlite_project}" sqlite
            ;;
        package-consumer)
            run_package_consumer
            ;;
        *)
            echo "Unknown suite '${suite}'. Use core, sqlite or package-consumer." >&2
            exit 2
            ;;
    esac
done
