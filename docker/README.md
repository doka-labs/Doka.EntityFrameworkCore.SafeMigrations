# Database images

## Images

`compose.yml` pins every image by tag and by the digest of its
multi-platform index; no other file holds a pin. The SQL Server images exist
for x64 only.

| Service | Image | Used by |
| --- | --- | --- |
| `mysql84` | `mysql:8.4.13` | MySQL adapter tests and benchmarks |
| `mysql97` | `mysql:9.7.4` | MySQL adapter tests and benchmarks |
| `mariadb1011` | `mariadb:10.11.20` | MySQL adapter tests and benchmarks |
| `mariadb114` | `mariadb:11.4.14` | MySQL adapter tests and benchmarks |
| `mariadb118` | `mariadb:11.8.10` | MySQL adapter tests and benchmarks |
| `mariadb123` | `mariadb:12.3.4` | MySQL adapter tests and benchmarks |
| `postgres14` | `postgres:14.25` | PostgreSQL adapter tests and benchmarks |
| `postgres15` | `postgres:15.20` | PostgreSQL adapter tests and benchmarks |
| `postgres16` | `postgres:16.16` | PostgreSQL adapter tests and benchmarks |
| `postgres17` | `postgres:17.12` | PostgreSQL adapter tests and benchmarks |
| `postgres18` | `postgres:18.7` | PostgreSQL adapter tests and benchmarks |
| `sqlserver2019` | `mcr.microsoft.com/mssql/server:2019-latest` | SQL Server adapter tests and benchmarks |
| `sqlserver2022` | `mcr.microsoft.com/mssql/server:2022-latest` | SQL Server adapter tests and benchmarks |
| `sqlserver2025` | `mcr.microsoft.com/mssql/server:2025-latest` | SQL Server adapter tests and benchmarks |

## How tests use the images

Every test and benchmark application embeds `compose.yml` as a resource and
reads the `image:` line of a service. The tests start that image themselves
in a container on a free port and remove the container when the run ends;
they do not use the Compose services below, and no server outlives a run.

## Update an image

Change the tag and the digest of the service in the same commit as the test
changes the new version needs. The current index digest of a tag:

```sh
docker buildx imagetools inspect mariadb:12.3.4 --format '{{json .Manifest.Digest}}'
```

Expected: the digest of the multi-platform index in quotes, `"sha256:..."`;
without the quotes it is the value after `@` in the `image:` line.

Verify the new pin as `repository@sha256:digest`, without the tag: with a tag
the command follows the tag first, and a republished tag would reject a pin
that is still valid.

```sh
docker manifest inspect mariadb@sha256:627879448e584e4483ca080e2278c504e222324a745185b4e313a4e9a5ae3bba
```

Expected: the JSON of the index with
`"mediaType": "application/vnd.oci.image.index.v1+json"` and its `manifests`
list; a digest the registry does not hold prints `no such manifest`.

## Run a database locally

Start a service and wait until it is healthy:

```sh
docker compose -f docker/compose.yml up -d --wait mariadb123
```

Expected: `Container doka-safemigrations-mariadb123-1 Healthy`. Replace
`mariadb123` with any service from [Images](#images). The services are for
checking a result by hand and for running an application against an existing
server. The SQL Server services have no health check; `--wait` returns for
them when the container runs.

## Connect from an IDE

| Service | Host and port | Database | User | Password |
| --- | --- | --- | --- | --- |
| `mysql84` | `127.0.0.1:36084` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `mysql97` | `127.0.0.1:36097` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `mariadb1011` | `127.0.0.1:36011` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `mariadb114` | `127.0.0.1:36114` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `mariadb118` | `127.0.0.1:36118` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `mariadb123` | `127.0.0.1:36123` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `postgres14` | `127.0.0.1:56414` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `postgres15` | `127.0.0.1:56415` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `postgres16` | `127.0.0.1:56416` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `postgres17` | `127.0.0.1:56417` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `postgres18` | `127.0.0.1:56418` | `safemigrations` | `safemigrations` | `safemigrations-local` |
| `sqlserver2019` | `127.0.0.1:51419` | `master` | `sa` | `SafeMigrations-local-1` |
| `sqlserver2022` | `127.0.0.1:51422` | `master` | `sa` | `SafeMigrations-local-1` |
| `sqlserver2025` | `127.0.0.1:51425` | `master` | `sa` | `SafeMigrations-local-1` |

The MySQL and MariaDB servers also accept the user `root` with the password
`safemigrations-local-root`. These are local defaults for development; the
variables `SAFE_MIGRATIONS_DEV_DATABASE`, `SAFE_MIGRATIONS_DEV_USER`,
`SAFE_MIGRATIONS_DEV_PASSWORD`, `SAFE_MIGRATIONS_DEV_ROOT_PASSWORD` and
`SAFE_MIGRATIONS_DEV_SQLSERVER_PASSWORD` override them, and one variable per
service, for example `SAFE_MIGRATIONS_DEV_MYSQL84_PORT`, overrides its port.

## Stop and clean up

```sh
docker compose -f docker/compose.yml down
```

Expected: the command exits with code 0. It stops the servers and keeps their
data. This command deletes the data as well:

```sh
docker compose -f docker/compose.yml down --volumes
```

Expected: the command exits with code 0.
