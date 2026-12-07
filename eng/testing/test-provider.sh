#!/usr/bin/env bash

# Builds and runs the tests of one database adapter against one pinned server
# of docker/compose.yml. The tests start that server themselves with
# Testcontainers.

set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
if [[ "$#" -ne 2 ]]; then
    echo "Usage: $0 <target> <results-directory>" >&2
    exit 2
fi

target="$1"
results_directory="$2"

# WHY: docker/compose.yml is the one place that pins the images. Read the image of the service as data; the
# service line is followed by its image line.
image="$(awk -v service="  ${target}:" '$0 == service { found = 1; next } found && $1 == "image:" { print $2; exit }' \
    "${repo_root}/docker/compose.yml")"
if [[ -z "${image}" ]]; then
    echo "docker/compose.yml pins no image for the target '${target}'." >&2
    exit 2
fi

tag="${image%@*}"
version="${tag##*:}"
case "${target}" in
    mysql*)
        provider=MySql
        export SAFE_MIGRATIONS_MYSQL_ENGINE=mysql
        export SAFE_MIGRATIONS_MYSQL_VERSION="${version}"
        export SAFE_MIGRATIONS_MYSQL_IMAGE="${image}"
        ;;
    mariadb*)
        provider=MySql
        export SAFE_MIGRATIONS_MYSQL_ENGINE=mariadb
        export SAFE_MIGRATIONS_MYSQL_VERSION="${version}"
        export SAFE_MIGRATIONS_MYSQL_IMAGE="${image}"
        ;;
    postgres*)
        provider=PostgreSql
        export SAFE_MIGRATIONS_POSTGRES_VERSION="${version}"
        export SAFE_MIGRATIONS_POSTGRES_IMAGE="${image}"
        ;;
    sqlserver*)
        provider=SqlServer
        export SAFE_MIGRATIONS_SQLSERVER_IMAGE="${image}"
        ;;
    *)
        echo "Unsupported target '${target}'." >&2
        exit 2
        ;;
esac

if [[ "${results_directory}" != /* ]]; then
    results_directory="${repo_root}/${results_directory}"
fi

mkdir -p "${results_directory}"
name="Doka.EntityFrameworkCore.SafeMigrations.${provider}.Tests"
project="${repo_root}/tests/${name}/${name}.csproj"

# WHY: Tolerating an unreachable feed suits an offline developer loop, where a warm package cache can still
# satisfy the graph. On a runner it would let a feed outage produce a silently different resolution.
restore_options=(--tl:off)
if [[ "${CI:-false}" != "true" ]]; then
    restore_options+=(--ignore-failed-sources)
fi

dotnet restore "${project}" "${restore_options[@]}"
dotnet build "${project}" --configuration Release --no-restore --tl:off

# WHY: Reserve a new prefix in this directory; a stale report cannot satisfy this invocation.
prefix="$(mktemp "${results_directory}/${target}-XXXXXXXX")"
# WHY: With --no-build the test application receives every option dotnet test does not know, and it
# rejects the MSBuild switch --tl:off. Its own options keep the log free of progress output.
dotnet test --project "${project}" --configuration Release --no-build --no-restore \
    --no-progress --no-ansi \
    --coverlet \
    --coverlet-output-format cobertura \
    --coverlet-file-prefix "${prefix##*/}" \
    --results-directory "${results_directory}" \
    --report-xunit-trx \
    --report-xunit-trx-filename "${target}.trx"
