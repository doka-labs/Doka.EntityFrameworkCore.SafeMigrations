# Register the adapter

How to add the SafeMigrations adapter to a context for each database, what each adapter requires of the connection, and how a derived context names its canonical model.

## Add the adapter to a context

MySQL and MariaDB use the same SafeMigrations adapter. Doka's server-version
profile determines the active engine capabilities.

```csharp
using Doka.EntityFrameworkCore.MySql;
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.MySql;

services.AddDbContext<AppDbContext>(options =>
{
    options.UseMySql(connectionString, serverVersion);
    options.UseMySqlSafeMigrations();
});
```

SQLite registration is additive to `UseSqlite`:

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.Sqlite;

services.AddDbContext<AppDbContext>(options =>
{
    options.UseSqlite(connectionString);
    options.UseSqliteSafeMigrations();
});
```

SQL Server registration is additive to `UseSqlServer`:

```csharp
using Doka.EntityFrameworkCore.SafeMigrations.SqlServer;

services.AddDbContext<ApplicationDbContext>(options =>
{
    options.UseSqlServer(connectionString);
    options.UseSqlServerSafeMigrations<ApplicationDbContext>();
});
```

See [SQL Server behavior](../sqlserver-behavior.md) for catalog permissions,
provider-specific rejection boundaries, and supported engines.
The EF migrator recovers session-scoped `IDENTITY_INSERT` after command failure
or cancellation. A SQL-script client must recover the same session or discard
it after an attention or timeout; SQL Server `TRY/CATCH` does not catch those
client interruptions.

`UseMySqlSafeMigrations()` declares its user-variable requirement to Doka.
For a provider-owned connection string, Doka supplies `AllowUserVariables=true`
when it was omitted. An explicitly contradictory setting is rejected. Caller-owned `DbConnection` and `MySqlDataSource` inputs
are never mutated and must already use `AllowUserVariables=true` and
`GuidFormat=Binary16`. Doka also requires matched-row semantics
(`UseAffectedRows=false`) on every connection path. SafeMigrations retains a
runtime validation immediately before guarded commands as defense in depth;
errors do not disclose the connection string.

PostgreSQL registration is additive to `UseNpgsql`:

```csharp
using Doka.EntityFrameworkCore.SafeMigrations;
using Doka.EntityFrameworkCore.SafeMigrations.PostgreSql;

services.AddDbContext<AppDbContext>(options =>
{
    options.UseNpgsql(connectionString);
    options.UsePostgreSqlSafeMigrations();
});
```

Applications that deliberately own EF Core's internal service provider must
also register the matching provider services:

```csharp
services.AddEntityFrameworkDokaMySql();
services.AddEntityFrameworkDokaMySqlSafeMigrations();
```

or:

```csharp
services.AddEntityFrameworkNpgsql();
services.AddPostgreSqlSafeMigrations();
```

or:

```csharp
services.AddEntityFrameworkSqlite();
services.AddSqliteSafeMigrations();
```

or:

```csharp
services.AddEntityFrameworkSqlServer();
services.AddSqlServerSafeMigrations();
```

Missing or conflicting SafeMigrations integration fails before target DDL and
before the migration history row is written.

Registration replaces EF Core's scoped `IMigrationsAssembly` so migrations,
the model snapshot, scripts, bundles, and `IMigrator` all use the same
canonical context. The non-generic overload keeps EF's exact runtime-context
behavior. A derived instance context must name its canonical base explicitly:

```csharp
options.UseMySqlSafeMigrations<ApplicationDbContext>();
options.UsePostgreSqlSafeMigrations<ApplicationDbContext>();
options.UseSqliteSafeMigrations<ApplicationDbContext>();
options.UseSqlServerSafeMigrations<ApplicationDbContext>();
```

The canonical type must be assignable from the runtime context. PostgreSQL,
SQLite and SQL Server applications with a custom migrations SQL generator
compose it explicitly; the MySQL adapter has no such overload:

```csharp
options.UsePostgreSqlSafeMigrations<CustomNpgsqlMigrationsSqlGenerator, ApplicationDbContext>();
options.UseSqliteSafeMigrations<CustomSqliteMigrationsSqlGenerator, ApplicationDbContext>();
options.UseSqlServerSafeMigrations<CustomSqlServerMigrationsSqlGenerator, ApplicationDbContext>();
```

## Use one canonical model for several contexts

All application instances may use a runtime class derived from one canonical
`ApplicationDbContext`, but its effective relational model must equal the
canonical migration snapshot. SafeMigrations checks that equality before
preflight when the configured migrations assembly supplies a snapshot. Without
a snapshot,
the runner still fingerprints the runtime model but cannot compare it to a
canonical snapshot. Supply an independently established
`expectedModelFingerprint` when using a snapshot-free explicit contract; a
fingerprint computed from the same unchecked instance is not a target-model
proof. Keep the canonical snapshot in normal EF migration deployments.

Instance-specific schema extensions require a separate `DbContext`, migration
assembly, and history table. A different target model per instance cannot share
one deterministic application migration sequence.

Ensure operations use semantic database-object identity. If the requested name
is absent but a differently named primary key, unique constraint, check
constraint, foreign key, or index has the same complete modeled definition, the
operation is `Matching` and executes as a no-op. If the requested name exists,
its definition is authoritative: any facet drift is `Different` even when a
second alias matches. A differently named object with a different definition
does not suppress normal safe creation. Multiple equivalent aliases remain
non-destructive no-ops. Drop and rename operations always target the exact
physical name; SafeMigrations never drops or renames an alias to enforce a
naming convention. A non-equivalent singleton or an occupied physical
namespace required by provider DDL is `Different`, not `Missing`; the guard
rejects before the server can raise a raw duplicate-object error.
