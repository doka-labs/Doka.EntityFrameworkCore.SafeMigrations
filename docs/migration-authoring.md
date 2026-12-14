# Migration Authoring Paths

SafeMigrations supports two generated paths and one explicit hand-authored
path. They share the same runtime contracts, but they serve different database
histories and produce visibly different C# source. Review these shapes before
selecting a scaffolding mode so the generated migration is not surprising.

## Choose the path

| Path | Use when | Source written by | Table call | Rollback |
| --- | --- | --- | --- | --- |
| Generated strict migration | The table is new or every existing copy must already match the complete model | `dotnet ef migrations add` | `CreateTableIfNotExists` | `DropTableIfExists` |
| Generated legacy convergence | Installations may contain an absent, empty, or partial copy of the same table | `dotnet ef migrations add` | `ConvergeTableFromModel` | Entire `Down` body throws before DDL |
| Hand-authored convergence | The reviewed expected contract or policy cannot be inferred completely from the EF model | Migration author | `ExpectedTableDefinition` plus `ConvergeTable` | Migration author must reject unsafe rollback |

`Strict` and `LegacyConvergence` are scaffolding modes. The hand-authored path
does not add a third mode; it uses the public builder API directly inside a
migration.

The generated examples below show the representative MySQL/MariaDB shape for
one model. PostgreSQL and SQLite generate the same SafeMigrations method calls
with their own store types and provider annotations. Names, store types,
defaults, constraints, and annotations always come from the consuming
application's EF model.

Every generated migration explicitly imports
`Doka.EntityFrameworkCore.SafeMigrations`. The source therefore resolves its
SafeMigrations extension methods and policy types without relying on project-
level global usings. Existing migration files remain source-frozen and are not
retrofitted; add the explicit import during review if an older file lacks it.

## Generated strict migration

Strict scaffolding is the default:

```csharp
options.UseMySqlSafeMigrations();
// or: options.UsePostgreSqlSafeMigrations();
// or: options.UseSqliteSafeMigrations();
```

Create the migration normally:

```bash
dotnet ef migrations add AddUsers
```

For an integer identity, tenant identifier, required email, unique email index,
and composite tenant/email index, the generated migration has this shape:

```csharp
using Doka.EntityFrameworkCore.MySql;
using Doka.EntityFrameworkCore.SafeMigrations;
using Microsoft.EntityFrameworkCore.Migrations;

public partial class AddUsers : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTableIfNotExists(
            name: "users",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation(
                        "Doka:MySql:ValueGenerationStrategy",
                        MySqlValueGenerationStrategy.AutoIncrement),
                TenantId = table.Column<int>(type: "int", nullable: false)
                    .Annotation(
                        "Doka:MySql:ValueGenerationStrategy",
                        MySqlValueGenerationStrategy.None),
                Email = table.Column<string>(
                        type: "varchar(320)",
                        maxLength: 320,
                        nullable: false)
                    .Annotation(
                        "Doka:MySql:ValueGenerationStrategy",
                        MySqlValueGenerationStrategy.None),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_users", value => value.Id);
            });

        migrationBuilder.CreateIndexIfNotExistsFromModel(
            name: "IX_users_Email",
            table: "users",
            column: "Email",
            unique: true);

        migrationBuilder.CreateCompositeIndexWithPrefixesIfNotExistsFromModel(
            name: "IX_users_TenantId_Email",
            table: "users",
            columns: ["TenantId", "Email"],
            prefixLengths: [0, 191]);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTableIfExists(
            name: "users");
    }
}
```

`CreateTableIfNotExists` treats the table as one complete owned definition. An
absent table is created. An existing matching table is a no-op. An existing
table with a missing or incompatible owned child is rejected rather than
silently accepted as equivalent.

The generated index calls are evaluated independently under the same
missing/matching/different contract. `DropTableIfExists` makes only absence
idempotent; it is still destructive when the table exists.

EF may emit a primary key, unique constraint, check constraint, or foreign key
outside `CreateTable`, for example when dependency ordering breaks a table
cycle. SafeMigrations rewrites those standalone adds to the corresponding
`*IfNotExists` call with source-frozen `ThrowIfDifferent`, and rewrites their
drops to `*IfExists`. A semantically matching object under another physical
name is a no-op; same-name drift and namespace collisions remain blocked.
Provider annotations that the immutable constraint definitions cannot carry,
implicit foreign-key principal columns, and opaque check SQL stop scaffolding.
Strict batch analysis and replay bind the table to the ordered constraint
transition envelope. Initial, intermediate, and terminal definitions are
allowed; only continuously present definitions are required; any unrelated
physical shape remains drift. The immediate create-table postcondition remains
limited to constraints emitted with `CreateTable`, so a dependency-ordered
foreign key is not required before its own operation runs.
MySQL/MariaDB, PostgreSQL, SQLite, and SQL Server runtime generation validate
the same known index and constraint transitions as preflight. The MySQL/MariaDB adapter carries the
complete ordered catalog even though Doka invokes extension handlers one
operation at a time. Preflight, generated runtime SQL, replay, and postflight
therefore enforce the same dependency order.

For a hand-authored `DropColumnIfExists`, drop every known dependent primary
key, unique constraint, check constraint, foreign key, and index explicitly
before dropping the column. Recreate each dependency afterward when it belongs
to the terminal model. SafeMigrations rejects an unresolved dependency before
analysis or DDL because providers do not share one implicit outcome:
[PostgreSQL drops local indexes and table constraints involving the column](https://www.postgresql.org/docs/current/sql-altertable.html),
while [MySQL removes the column from every participating index and drops the
index only when no key parts remain](https://dev.mysql.com/doc/refman/8.4/en/alter-table.html).
Structured checks, expression keys, and filters are inspected by identifier;
opaque expressions remain unknown and therefore require an explicit drop.
This is an intentional upgrade-time behavior change for pending hand-authored
migrations: operation streams that previously relied on provider-specific
implicit dependency removal now stop before emitting DDL and must be reordered.

When EF scaffolds an index replacement as `DropIndex` followed by
`CreateIndex`, SafeMigrations writes `DropIndexIfExists` followed by the
appropriate safe create helper. Preflight preserves this operation order: an
accepted exact-name drop makes the replacement target missing, but it does not
override a data-blocked unique index, an unsupported physical key, a missing
prerequisite, or an exact-name definition mismatch that is unrelated to the
accepted drop.

The composite example assumes that Doka attached `.HasPrefixLength(0, 191)` to
the EF model. SafeMigrations reads that metadata through Doka's typed public
contract and writes it as an explicit argument. Zero preserves the complete
`TenantId` key; 191 limits `Email` using MySQL's character-prefix semantics.
The consumed provider annotation is not copied onto the outer safe operation.
Without prefix metadata, the ordinary
`CreateCompositeIndexIfNotExistsFromModel` call remains unchanged.

## Generated check constraints

EF Core supplies check constraints to a migration generator as provider SQL.
SafeMigrations accepts generated SQL only when it can translate the complete
expression into the provider-neutral `SafeMigrationSql` tree. The bounded
grammar covers quoted or unquoted identifiers, typed string/numeric/Boolean/
null literals, parentheses, unary arithmetic and `NOT`, arithmetic and
comparison operators, `AND`/`OR`, `IS NULL`, `BETWEEN`, `IN`, function calls,
`CAST`, `COLLATE`, and current date/time values.

Searched `CASE WHEN <condition> THEN <result> ... [ELSE <result>] END`
preserves branch order and conditional evaluation. A missing `ELSE` means SQL
`NULL`; it is not replaced with a default. SQL Server's two-argument
`CONVERT(<store-type>, <expression>)` is captured as a typed cast, not as a
function with a column-name argument. That captured syntax retains SQL Server
provenance: other providers reject it with `structured_convert_dialect` rather
than confusing it with their differently ordered native CONVERT syntax.
Public `SafeMigrationSql.Cast` remains the portable typed construction API.
Style arguments and simple
`CASE <operand> WHEN ...` remain outside the grammar. Parsing is bounded to
16,384 UTF-16 code units, 1,024 tokens, 64 nesting levels and 256 items per
list or searched-CASE clause sequence.

The generated `AddCheckConstraintIfNotExists` call reparses its complete SQL
into the same immutable tree when the migration executes. Inline table checks
and independently captured EF check operations use that translation too.
Validation during scaffolding therefore survives the source-code roundtrip;
an expression outside the grammar does not acquire structured status merely
because it came from EF.

Successful capture retains the validated original SQL alongside the tree.
Native DDL uses that exact source instead of reconstructing provider SQL from
CLR literal types. For example, SQL Server can type a bare large integer
token differently from an explicitly cast `bigint`, changing division and
comparison results. The source spelling, numeric-token provenance and parsed
structure therefore remain part of equivalence and contract fingerprints.
The tree supplies dependency and capability proofs; retaining source is not a
trust bypass. Unsupported dialect quoting, function/type roles or native
catalog representations still reject. A supported identifier rename changes
only proven identifier-role tokens, not literal content or arithmetic typing.
Captured unary `+` is not silently erased: its native operator role cannot
inherit the operand's proof merely because the ordinary parser can simplify it.

The `storeType` supplied to `SafeMigrationSql.Literal` or
`SafeMigrationSql.Cast` is a provider store type, not raw SQL. The
MySQL/MariaDB renderer maps column aliases into their common CAST grammar:
signed integer aliases become `SIGNED`, unsigned integer aliases become
`UNSIGNED`, `char`/`varchar`/text aliases become `CHAR`, and supported binary,
decimal, floating-point, date, datetime, and time shapes receive a canonical
target. Precision, scale, and fractional-second bounds are validated. Types
whose semantics cannot be represented identically on both engines fail closed
with `structured_cast_type`; arbitrary type clauses are never copied into SQL.
This follows the official [MySQL CAST grammar](https://dev.mysql.com/doc/refman/8.4/en/cast-functions.html)
and [MariaDB CAST grammar](https://mariadb.com/docs/server/reference/sql-functions/string-functions/cast).

A typed null remains typed: MySQL/MariaDB render `CAST(NULL AS <type>)`, while
PostgreSQL renders `NULL::<type>`. Use an untyped `SafeMigrationSql.Literal(null)`
only when provider type inference is intentional.

PostgreSQL validates each structured literal or cast store type through
Npgsql's relational type mapping. SafeMigrations then emits documented built-in
aliases in their catalog-canonical form. Aliases such as `int4` therefore
round-trip the catalog's `integer` spelling. Unknown types and values with
appended SQL grammar are `Unsupported` with `structured_cast_type` before DDL.
PostgreSQL `float` without a precision maps to `double precision`;
`float(1)` through `float(24)` map to `real`, while `float(25)` through
`float(53)` map to `double precision`. Other precisions fail closed before DDL,
and array forms retain the same scalar semantics. This preserves PostgreSQL's
native type system without treating a caller-supplied type name as unchecked
SQL, and follows PostgreSQL's official
[type-cast syntax](https://www.postgresql.org/docs/current/sql-expressions.html#SQL-SYNTAX-TYPE-CASTS).
The precision boundaries follow the official
[floating-point type definition](https://www.postgresql.org/docs/current/datatype-numeric.html#DATATYPE-FLOAT).

Comments, parameters, multiple statements, subqueries, opaque provider
operators, provider-dependent backslash escapes, malformed input, excessive
nesting, oversized lists, and expressions larger than the documented parser
bound fail during scaffolding. Delimited identifiers and strings use only SQL
delimiter doubling. The exception identifies the check constraint and stable
parse-failure category. It never emits a migration that would later fail solely
because the generated check remained opaque.

For SQL outside the bounded grammar, express the reviewed semantics explicitly:

```csharp
var check = ExpectedCheckConstraintDefinition.FromExpression(
    "ck_orders_amount",
    "orders",
    SafeMigrationSql.Binary(
        SafeMigrationSql.Identifier("amount"),
        SafeMigrationSqlBinaryOperator.GreaterThanOrEqual,
        SafeMigrationSql.Literal(0)));

migrationBuilder.EnsureCheckConstraint(
    check,
    SafeMigrationPolicy.ThrowIfDifferent);
```

EF Core's `HasCheckConstraint` contract intentionally accepts provider SQL;
therefore SafeMigrations, rather than EF, owns this stricter structural
translation boundary. See the official
[EF Core check-constraint documentation](https://learn.microsoft.com/en-us/ef/core/modeling/indexes#check-constraints),
[MySQL string-literal contract](https://dev.mysql.com/doc/refman/8.4/en/string-literals.html),
and [PostgreSQL lexical contract](https://www.postgresql.org/docs/current/sql-syntax-lexical.html).

The same bounded parser captures SQL defaults exposed by EF through
`ColumnOperation.DefaultValueSql`. A generated value such as
`CURRENT_TIMESTAMP(6)` is stored as a structured expression and compared
semantically with the live catalog. Capture preserves numeric source tokens and
refuses to grant portable meaning to unproven quoted function/type names or
overloadable operator roles. It never silently turns a quoted native function
into an unquoted built-in. Such source remains opaque: the provider's existing
opaque-source contract either retains exact native SQL or rejects it with
`opaque_sql_expression`. SafeMigrations never executes an unknown expression
merely to infer equivalence.

Corrected numeric-default capture can change an affected operation-contract
fingerprint because the preserved source tokens now participate in identity,
as they already do for captured CHECK/generated source. The fingerprint format,
public API and migration history are unchanged. Regenerate and review affected
fingerprint-bound approvals; do not substitute an old digest to bypass the
corrected contract. Explicitly authored typed-expression contracts retain their
existing identity.

Binary expression literals own their input bytes. `SafeMigrationSqlLiteralExpression.Value`
returns a defensive copy for a `byte[]`; changing either the original input or
that returned array does not mutate the expression, its containing definition,
or its contract fingerprint.

## Generated columns

EF `ComputedColumnSql`, including the value captured by a `*FromModel`
callback, is translated through the same bounded grammar as SQL defaults and
CHECKs. Successful translation stores an immutable `ComputedExpression` and
retains validated native source for DDL and exact identity;
unrecognized SQL remains opaque and rejects with `opaque_sql_expression`.
Parsing proves structure, not engine eligibility, determinism, result type or
non-nullability. Providers retain their independent gates for those facets.

The design rationale and explicitly selected alternatives are recorded in
[D-017](decisions/D-017-generated-expression-and-dependency-contracts.md).

Hand-authored definitions can use `computedExpression` directly. For example,
the following searched CASE keeps the maximum signed integer out of the
increment branch:

```csharp
var left = SafeMigrationSql.Identifier("left_bound");
var next = SafeMigrationSql.Case(
    [new SafeMigrationSqlCaseWhenClause(
        SafeMigrationSql.Binary(
            left,
            SafeMigrationSqlBinaryOperator.Equal,
            SafeMigrationSql.Literal(long.MaxValue)),
        left)],
    SafeMigrationSql.Binary(
        left,
        SafeMigrationSqlBinaryOperator.Add,
        SafeMigrationSql.Literal(1)));
```

Do not replace a conditional overflow guard with an `AND` predicate and assume
SQL evaluation order will protect arithmetic. Neither parsing nor catalog
comparison evaluates the expression over application rows to establish its
identity. Generation does not add helper CHECKs, inject replacement values or
silently change virtual columns to stored columns.

| Provider | Generated-column contract |
| --- | --- |
| MySQL | Compare the declared type, generated expression, nullability and virtual/stored form independently. |
| MariaDB | Keep native nullable metadata; required integral results need an independent bounded non-null proof. |
| PostgreSQL | Require explicit stored generation, bound operand types and exact native expression identity. |
| SQLite | Emit declared facets on safe CREATE, direct ADD and owned rebuild; direct STORED ADD remains unsupported. |
| SQL Server | Verify native inferred type/nullability/storage separately from required-result and index proofs. |

Provider details: [MySQL/MariaDB](mysql-mariadb-ddl-behavior.md#generated-columns),
[PostgreSQL](postgresql-behavior.md#generated-columns),
[SQLite](sqlite-behavior.md#generated-columns),
and [SQL Server](sqlserver-behavior.md#computed-columns).

The MariaDB and SQL Server proofs do not reinterpret every nullable generated
catalog entry as required. They must prove the exact supported expression and
its currently bound operands; unknown or null-producing forms stay rejected.
Changing an operand's type, nullability or generation can invalidate an earlier
proof during ordered preflight. A later index or constraint retains its own
physical, data and expression prerequisites. A successful create is not blanket
authorization for every index or a later ordinary-to-generated alteration.

Source-column removal must leave no generated dependent behind. Remove or
replace a dependent generated definition explicitly before dropping its source.
SafeMigrations never inserts `CASCADE` or silently removes another column.
`generated_column_drop_dependency` identifies an established surviving
dependency; `generated_column_drop_unproven` means the current surviving set
cannot be certified, not that a particular offending dependent was found.
Dropping the generated column itself does not count its own expression as a
surviving dependency. Missing-source replay remains a no-op.

A complete accepted generated-member set is separate from a complete physical
row-layout or empty-table proof. Known removals update that set; opaque effects
and unverified owner lifetimes cannot establish nondependency. MySQL/MariaDB
also recheck the complete native surviving generated set before accepting an
authored candidate. The terminal EF model is not evidence that the database
already has that shape. MariaDB can separately prove the physical source name
absent from all surviving native expressions, without accepting unknown model
facets or certifying an empty generated set. Possible textual occurrences still
need complete dependency evidence. These checks do not promise an atomic barrier against
arbitrary concurrent schema changes or make a whole migration transactional.

## Model-managed data from `HasData`

EF Core calls `HasData` model-managed data. Keep its declaration in
`OnModelCreating` and create migrations normally:

```csharp
modelBuilder.Entity<Role>().HasData(
    new Role
    {
        Id = 1,
        Name = "Administrator",
    });
```

```bash
dotnet ef migrations add AddAdministratorRole
```

With SafeMigrations scaffolding enabled, the generated `Up` method does not
contain raw `InsertData`, `UpdateData`, or `DeleteData` calls. A new row has
this representative source-frozen shape:

```csharp
migrationBuilder.EnsureModelManagedDataFromModel(
    table: "Roles",
    keyColumns: ["Id"],
    keyColumnTypes: ["int"],
    columns: ["Id", "Name"],
    columnTypes: ["int", "varchar(128)"],
    values: new object[,]
    {
        { 1, "Administrator" },
    });
```

Changing the same row in the model produces a compare-and-swap update. The
old values come from the inverse model difference; they are not read from a
developer database while the migration is scaffolded:

```csharp
migrationBuilder.UpdateModelManagedDataFromModel(
    table: "Roles",
    keyColumns: ["Id"],
    keyColumnTypes: ["int"],
    keyValues: new object[,]
    {
        { 1 },
    },
    columns: ["Name"],
    columnTypes: ["varchar(128)"],
    oldValues: new object[,]
    {
        { "Administrator" },
    },
    newValues: new object[,]
    {
        { "System administrator" },
    });
```

Removing the row produces a delete containing its complete captured source
state and source-model incoming dependencies:

```csharp
migrationBuilder.DeleteModelManagedDataFromModel(
    table: "Roles",
    keyColumns: ["Id"],
    keyColumnTypes: ["int"],
    keyValues: new object[,]
    {
        { 1 },
    },
    columns: ["Id", "Name"],
    columnTypes: ["int", "varchar(128)"],
    oldValues: new object[,]
    {
        { 1, "Administrator" },
    },
    foreignKeys:
    [
        new ExpectedModelManagedDataForeignKeyDefinition(
            table: "UserRoles",
            columns: ["RoleId"],
            principalColumns: ["Id"]),
    ]);
```

The generated calls have fixed fail-closed semantics in both scaffolding
modes:

- ensure inserts only an absent primary-key row; an equal row is a no-op and a
  different row is rejected;
- update changes only a row whose key and captured old managed values still
  match; an already-target row is a no-op;
- delete removes only a row whose complete captured source values still match
  and whose incoming dependencies would not be changed implicitly;
- every applied transition validates its target state before completing;
- multiple rows are partitioned deterministically into at most 128 rows and
  4,096 value cells per generated operation.

An initial migration may create a table and populate its `HasData` rows in the
same ordered operation stream. Preflight treats a preceding accepted table
creation as proof that the complete projected table is empty, so the generated
ensure is `Missing`/`Apply`. That proof is intentionally narrow: existing
tables remain catalog-backed, and ordinary data operations, opaque SQL,
incomplete columns, or a partially known row invalidate the inference.

The providers use null-safe comparisons for captured values. MySQL and MariaDB
use `<=>` for keys and ordinary scalar values; PostgreSQL uses `IS NOT DISTINCT
FROM`. Native JSON uses document equality: MySQL compares the stored document
with the expected value cast to JSON, MariaDB wraps `JSON_EQUALS` in explicit
SQL-NULL branches, and PostgreSQL casts both `json` and `jsonb` operands to
`jsonb` before comparison. Formatting and object-member order are therefore
insignificant, but array order, duplicate elements, JSON `null`, and SQL `NULL`
remain distinct. A text column containing JSON-like text remains textual.
SafeMigrations deliberately does not use `INSERT IGNORE`, `ON DUPLICATE KEY
UPDATE`, `ON CONFLICT DO UPDATE`, or a generic merge operation. Those shortcuts
can select a different unique conflict or change trigger behavior without
proving the model-managed primary-key contract.

Each non-null value selects its relational mapping from the captured store type
and its original CLR type. The provider mapping then applies its configured
converter before producing a command parameter or SQL literal. This is required
for shapes such as `char(1)`, enum values, and Doka Char36 or Binary16 Guid
storage; choosing a mapping from the store type alone can select an incompatible
provider CLR type. This follows EF Core 10.0.11's
[`RelationalTypeMapping.GenerateSqlLiteral`](https://github.com/dotnet/efcore/blob/v10.0.11/src/EFCore.Relational/Storage/RelationalTypeMapping.cs)
contract (retrieved 2026-09-05).

The values are source-controlled in the EF model, snapshot, generated
migration, and generated SQL script. Do not place secrets, per-environment
values, mutable operational data, temporary test data, or large datasets in
`HasData`. Use EF Core `UseSeeding`/`UseAsyncSeeding` or an application-owned
bootstrap workflow for those cases. See the official
[EF Core model-managed-data guidance](https://learn.microsoft.com/en-us/ef/core/modeling/data-seeding).

SafeMigrations never rewrites or reinterprets existing migration source. An
ordinary EF operation in an older migration reaches the configured provider
unchanged by SafeMigrations; the report lists it as not analyzed. Only
migrations scaffolded after the upgrade use the safe builder calls. Never
replace an already applied migration; express the correction as a new forward
migration.

New scaffolding rejects hand-authored raw data operations because SafeMigrations
cannot prove their model origin or reconstruct missing old values. Operations
in already published migrations remain provider-owned and are reported as
`provider_owned_not_analyzed` rather than being reinterpreted.

### Excluded-table ownership in an extended application context

An `ExtendedApplicationDbContext` that inherits `ApplicationDbContext` mappings
may exclude those relational tables from its own migration lineage. EF can
still calculate model-managed operations from inherited `HasData` declarations,
so table exclusion alone is not a complete data-ownership statement.

Configure `ExcludeModelManagedDataForExcludedTables()` on that extended context
when another migration lineage owns both the excluded schema and its managed
data. The option is default-off, applies symmetrically to forward and inverse
model differences, and fails closed on unresolved or changing ownership. It
does not modify existing migrations or remove shared entities from the runtime
model. The [ownership guide](model-managed-data-ownership.md) defines the
context, project, snapshot, history, command, and review boundaries.

## Generated legacy convergence

Select legacy convergence only while scaffolding a reviewed baseline for
heterogeneous existing installations:

```csharp
options.UseMySqlSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(
            SafeMigrationPolicy.RepairIfSafe);
});
```

PostgreSQL uses the same option:

```csharp
options.UsePostgreSqlSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(
            SafeMigrationPolicy.RepairIfSafe);
});
```

SQLite uses the same option:

```csharp
options.UseSqliteSafeMigrations(safeMigrations =>
{
    safeMigrations
        .UseScaffoldingMode(
            SafeMigrationScaffoldingMode.LegacyConvergence)
        .UseLegacyConvergencePolicy(
            SafeMigrationPolicy.RepairIfSafe);
});
```

Then scaffold the baseline:

```bash
dotnet ef migrations add CoreLegacyConvergence
```

For the same EF model, the generated migration has this shape:

```csharp
using System;
using Doka.EntityFrameworkCore.MySql;
using Doka.EntityFrameworkCore.SafeMigrations;
using Microsoft.EntityFrameworkCore.Migrations;

public partial class CoreLegacyConvergence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.ConvergeTableFromModel(
            name: "users",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation(
                        "Doka:MySql:ValueGenerationStrategy",
                        MySqlValueGenerationStrategy.AutoIncrement),
                TenantId = table.Column<int>(type: "int", nullable: false)
                    .Annotation(
                        "Doka:MySql:ValueGenerationStrategy",
                        MySqlValueGenerationStrategy.None),
                Email = table.Column<string>(
                        type: "varchar(320)",
                        maxLength: 320,
                        nullable: false)
                    .Annotation(
                        "Doka:MySql:ValueGenerationStrategy",
                        MySqlValueGenerationStrategy.None),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_users", value => value.Id);
            },
            policy: SafeMigrationPolicy.RepairIfSafe);

        migrationBuilder.CreateIndexIfNotExistsFromModel(
            name: "IX_users_Email",
            table: "users",
            column: "Email",
            unique: true);

        migrationBuilder.CreateCompositeIndexWithPrefixesIfNotExistsFromModel(
            name: "IX_users_TenantId_Email",
            table: "users",
            columns: ["TenantId", "Email"],
            prefixLengths: [0, 191]);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException(
            "A legacy-convergence migration cannot be rolled back safely "
            + "because SafeMigrations cannot prove which database objects "
            + "predated the migration.");
    }
}
```

`ConvergeTableFromModel` does not stop after noticing that `users` exists. It
captures EF's complete typed table operation and converts it to an immutable
expected definition. SafeMigrations then emits an existence-only table
container followed by separate column and constraint contracts. The generated
index calls remain separate operations.

Consequently, an absent table is created, a partial table receives only
proven-safe missing children, and an incompatible existing child blocks before
its target DDL. Unknown extra objects are preserved and reported. An unsafe
`NOT NULL` addition without a usable default remains blocked rather than being
forced onto existing rows.

The policy is a literal part of the generated migration. Without
`UseLegacyConvergencePolicy`, the generated argument is
`SafeMigrationPolicy.ThrowIfDifferent`. With the explicit `RepairIfSafe`
configuration above, ordinary existing columns can converge nullability,
default, and comment drift plus a provider-proven ordinary `VARCHAR` widening
or live-data-verified narrowing. MySQL/MariaDB can also repair a
declared-domain-safe `VARCHAR` to text-family transition, text-family widening,
a live-data-verified text-to-`VARCHAR(n)` transition, or the exact compatible
Boolean transition `BIT(1) -> TINYINT(1)`. PostgreSQL independently
qualifies `character varying` length transitions and has no equivalent Boolean
conversion.

A widening needs no row scan but must preserve the character family,
collation, generated/identity/row-version state, provider metadata, and all
dependent indexes or constraints. A text target must contain the complete
declared source byte domain. Every ordinary dependent index over that target
must retain an explicit prefix; SafeMigrations never invents one. A narrowing
groups and deduplicates
`CHAR_LENGTH`/`char_length` existence probes by table and repeats its proof
immediately before DDL. One overlength value is
`DataBlocked / varchar_narrowing_value_too_long`; the value itself is never
returned. A timeout, cancellation, incomplete proof, or concurrent violating
write cannot become approval or truncation.

Doka's typed metadata contract must recognize every MySQL/MariaDB annotation
and prove it consistent with the column shape. Existing `NULL` rows make a
`NOT NULL` repair `DataBlocked` unless a structurally proven non-null default
permits Doka's guarded backfill. Character-family, collation, generated,
identity, row-version, malformed, contradictory, or unsupported drift rejects
before target DDL. MySQL and MariaDB use Doka's complete `MODIFY COLUMN`
definition; PostgreSQL uses its provider-rendered type and facet statements.
Accepted length and Boolean repairs report `TableRewritePossible`, so a
maintenance-window decision remains separate from the losslessness decision.

The default must be a non-null literal or a parsed, typed SQL expression with
a structural non-null proof, such as a current value or `COALESCE` with a proven
non-null argument. Raw SQL text, casts, binary arithmetic, and column
references cannot justify the backfill.

Generated `AlterColumnIfDifferentFromModel` retains the reviewed old and target
definitions in both scaffolding modes. Under `RepairIfSafe`, explicit alterations
use the same provider-qualified type transitions as column convergence, but
only when the old definition matches. A matching target is a no-op; a missing
source is not created. Do not remove old-definition metadata or rewrite an
already published migration to bypass a rejected proof.
For a MySQL/MariaDB type-changing default backfill, the literal replacement must
also fit both the old and target domains under strict conversion. PostgreSQL
does not backfill existing null rows through this repair path.

For supported MySQL/MariaDB and PostgreSQL signed-integer widenings, use explicit
old/target definitions with `RepairIfSafe` and unchanged non-type facets. Remove
blocking native dependencies before the alteration and declare reviewed
replacement indexes/CHECKs afterward. Already absent removals do not certify a
changed source: each resumed alteration needs its own native source proof.
See the [MySQL/MariaDB](mysql-mariadb-ddl-behavior.md#lossless-signed-integer-alterations)
and [PostgreSQL](postgresql-behavior.md#lossless-signed-integer-alterations) limits.

For SQL Server integer widenings, use explicit old/target definitions and
`RepairIfSafe`; preserve identity and default semantics. Drop blocking keys,
indexes and constraints before changing their columns, then ensure their
reviewed target definitions. A later drop is not permission to alter early.
Simple integer CHECKs can validate populated tables without treating SQL
UNKNOWN as a violation. Other expression families, unproven storage and
incompatible dependencies remain rejected; see
[SQL Server boundaries](sqlserver-behavior.md#lossless-integer-alterations-and-check-validation).

Ordered preflight projects accepted safe operations into later safe
prerequisites. A recognized deterministic postcondition of an ordinary EF
operation, for example an `AddColumnOperation` followed by an index, can still
produce `projected_missing` rather than the catalog's historical
`prerequisite_missing`; the ordinary operation itself remains unanalyzed.

For newly scaffolded migration source, raw hand-authored insert, update, and
delete-data operations, raw SQL, `AlterTable`, sequences, and unknown operations
reject the source stream before it is published. Previously compiled ordinary
EF operations remain provider-owned at runtime. Newly scaffolded `HasData`
operations use the source-frozen model-managed contract above. Use that contract
or a separate audited data workflow instead of relying on an unproven operation
between structural prerequisites.

For unique indexes on an existing table, projection applies a stricter data
safety proof. A newly added key column must be nullable, non-computed, and have
no non-null default, while the index must retain default null-distinct
semantics. Unknown columns, non-null defaults, computed values, and
`NULLS NOT DISTINCT` remain `prerequisite_missing`. Runtime guards and
postflight remain authoritative for the actual database state.

Legacy convergence applies the same ordered-proof boundary to table
constraints. An accepted primary key, unique constraint, check, foreign key, or
index remains visible to later operations even when the existing table has no
complete projected definition. Primary keys and checks over newly added
required columns require the provider's empty-table proof. Unique constraints
and foreign keys may also use a newly added nullable, non-computed column whose
default preserves `NULL` for every existing row. A foreign key additionally
requires an accepted primary or unique key with the exact declared principal-
column order and physically compatible dependent/principal column storage.
Missing keys, reversed composite order, incompatible storage, non-null
defaults, computed columns, and intervening provider data operations remain
blocked. A semantic no-op is bound to the unique physical object that supplied
the match. Dropping or renaming that object invalidates every bound alias;
unrelated physical candidate keys and constraints remain available to following
operations. Ambiguous physical identity is not projected as later prerequisite
evidence.

An ordered `Drop*IfExists` followed by the corresponding ensure is represented
as a real replacement, not as a live-catalog no-op. This applies to primary
keys, unique constraints, checks, foreign keys, and indexes with the same name
or a uniquely resolved semantic alias. Keep any data transformation before a
new data-validating constraint explicit: DML between the drop and ensure
invalidates the pre-batch row proof and blocks the preflight. An unresolved
physical alias or a changed column/key prerequisite likewise fails closed.

SQL Server additionally invalidates later row certificates when accepted
executable safe or typed provider DDL can invoke an enabled DDL trigger, or
trigger absence cannot be proved with the current metadata visibility. Those
assessments use `ValidateAtRuntime` with their DDL origin instead of claiming
read-only readiness or rejecting solely because server visibility is missing.
The existing runtime guard checks the actual ordered rows immediately before
the affected operation; it can still reject and roll back. No-op DDL does not
invalidate rows, and independent permission, identity, and support blockers
remain blocking. See
[SQL Server row-proof freshness](sqlserver-behavior.md#lossless-integer-alterations-and-check-validation).

The generated `Down` body applies to the entire migration. It throws before any
destructive DDL because the migration cannot prove which table, column,
constraint, or index existed before the baseline.

After the intended legacy baseline sequence has been scaffolded and reviewed,
return the registration to the no-argument strict default. Changing the option
affects only migrations scaffolded afterwards; it never reinterprets existing
migration source.

## Hand-authored expected definition

Before automatic scaffolding existed, convergence migrations constructed an
`ExpectedTableDefinition` explicitly and passed it to `ConvergeTable`. That API
remains supported for a reviewed contract that cannot be inferred faithfully
from the current EF model.

```csharp
using System;
using Doka.EntityFrameworkCore.SafeMigrations;
using Microsoft.EntityFrameworkCore.Migrations;

public partial class HandAuthoredLegacyConvergence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var users = new ExpectedTableDefinition(
            "users",
            [
                new ExpectedColumnDefinition("id", typeof(Guid), isNullable: false),
                new ExpectedColumnDefinition("tenant_id", typeof(Guid), isNullable: false),
                new ExpectedColumnDefinition(
                    "email",
                    typeof(string),
                    isNullable: false,
                    maxLength: 320),
            ],
            primaryKey: new ExpectedPrimaryKeyDefinition(
                "pk_users",
                "users",
                ["id"]));

        var indexes = new ExpectedIndexDefinition[]
        {
            new(
                "ix_users_email",
                "users",
                [new ExpectedIndexKeyDefinition(column: "email")],
                unique: true),
            new(
                "ix_users_tenant_id_email",
                "users",
                [
                    new ExpectedIndexKeyDefinition(column: "tenant_id"),
                    new ExpectedIndexKeyDefinition(column: "email"),
                ]),
        };

        migrationBuilder.ConvergeTable(users, indexes);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException(
            "A hand-authored legacy-convergence migration cannot be "
            + "rolled back safely.");
    }
}
```

The author owns the completeness and correctness of every manually supplied
facet, name, constraint, index, and policy. Provider-owned identity annotations
are captured automatically by the generated model path but are not public
hand-authored definition inputs. Use `ConvergeTableFromModel` when those facets
must come from provider scaffolding; do not manually translate generated EF
table source into expected-definition constructors.

Doka 10.3.0 may attach `ClientGuid` to a scaffolded application-converted Guid
key. SafeMigrations preserves it but compares the column as non-
`AUTO_INCREMENT`, so both strict and legacy-convergence preflight can apply a
missing relationship graph and recognize its idempotent replay. HiLo and
unmodeled provider column facets remain unsupported before target DDL.

## MySQL and MariaDB index limits

Before applying a missing BTREE index, SafeMigrations evaluates its physical
key width against the live InnoDB row format and page size. Character prefixes
are counted in characters and converted through the column character set;
binary prefixes are counted in bytes. A prefix is rejected when it exceeds the
declared column width or targets a scalar key. Full `TEXT`/`BLOB`, expression
keys, unknown store families, and non-BTREE missing-index shapes reject when
their physical width cannot be proven.

`index_prefix_required_for_key_limit` means the modeled ordinary key is wider
than the live InnoDB limit. Add the intended `.HasPrefixLength(...)` to the EF
model, scaffold a new migration, and review the resulting explicit
`prefixLengths` argument. `index_key_length_unverifiable` means the shape has no
bounded proof in the adapter; author a reviewed provider-specific transition
instead of relying on a later server error. SafeMigrations never invents a
prefix because doing so can change uniqueness and query semantics.

When an earlier accepted operation changes an indexed column, preflight
recomputes the target key rather than reusing the live catalog width. Composite
keys combine each projected part with bounded live evidence for unchanged
parts. A valid widening such as `varchar(700)` to `varchar(800)` followed by an
explicit 768-character `utf8mb4` prefix is therefore evaluated against the
target definition. A prefix beyond the target column, an over-limit composite
key, an unsupported engine, or an unverifiable shape remains blocked before
the preceding mutation executes. Unique indexes additionally retain the live
duplicate-row gate.

These limits follow the official
[MySQL InnoDB limits](https://dev.mysql.com/doc/refman/8.4/en/innodb-limits.html)
and [column-prefix semantics](https://dev.mysql.com/doc/refman/8.4/en/column-indexes.html)
(primary sources; retrieved 2026-09-12).

MySQL and MariaDB implement a unique constraint through a unique index. An
ordered drop of either representation therefore invalidates both views before
a later ensure is classified. An ordinary index cannot use the reserved name
`PRIMARY`, and exact-name conflicts are evaluated before semantic aliases.
SafeMigrations validates missing and replacement indexes, primary keys, and
unique constraints against the table's physical byte limit and maximum of 16
key parts before any preceding DDL is executed. Composite primary and unique-
key matching uses ordinal catalog rows rather than `GROUP_CONCAT`, so long
identifier lists do not inherit the session aggregation limit.

`ConvergeTable` and `ConvergeTableFromModel` reach the same object-granular
convergence implementation. Their difference is how the immutable expected
definition is obtained:

| Entry point | Expected definition source | Intended author |
| --- | --- | --- |
| `ConvergeTableFromModel` | Complete EF `CreateTableOperation`, including supported provider annotations | SafeMigrations scaffolder |
| `ConvergeTable` | Explicit `ExpectedTableDefinition` and optional index definitions | Migration author |

## Typed extension groups

Use a dedicated EF `MigrationOperation` subclass for a physical object group
whose complete definition belongs to your application or library. Implement
`ISafeMigrationExtension` on an immutable `IDbContextOptionsExtension` and
register it on both the design-time and runtime options builders. A handler
must select a unique operation type and contract ID and operate exclusively on its own
objects. Register only trusted implementations. The handler supplies
executable C# and provider commands.

Return a stable object key, validate the provider and all operation fields,
and emit exactly one typed operation in `GenerateCode`. Return one complete
statement per item in `GenerateCommands`. Keep command generation
deterministic across machines. The scaffolder binds the operation to the
handler revision and an ordered definition fingerprint. Editing a historical
operation, changing the SQL or omitting the matching handler blocks replay.
For a new revision, register another immutable options extension with the
same operation type and ID and a higher version. Scaffolding selects the
highest revision. Keep old registrations available for historical replay.
Never change an existing revision's output, including whitespace in the
generated C# for the fixed builder name `migrationBuilder`. Include every
ownership and definition field even when removal uses only an object name.
Use a new operation type and contract for an unrelated object family.

Inspect the full object group and ownership without modifying the database.
Return `Present` only for an exact match and `Absent` only for complete
absence. Return `Different` or `Unknown` with a bounded metadata difference
when the group cannot be accepted. Avoid user data, connection details and
SQL in diagnostics. Validate prerequisites against the active context.
Never take over transaction control or dispose the borrowed connection.

Use `Database.MigrateAsync` under exclusive schema maintenance. All four adapters
support online extension groups. Each handler must target its exact EF provider
and supply commands and catalog checks valid for that provider. A handler for
one dialect cannot be replayed against another. Offline scripts cannot execute
these guarded groups.

| Provider | Execution contract |
| --- | --- |
| MySQL and MariaDB | DDL can commit each statement. Inspect and reconcile partial installations before retrying. |
| PostgreSQL | Use transaction-compatible DDL. Commands that require execution outside a transaction are unsupported. |
| SQLite | Each group separates rebuild batches and invalidates cached catalog evidence. |
| SQL Server | Session quarantine checks also apply to previously generated extension commands. |

For PostgreSQL, SQLite and SQL Server the commands participate in EF's current
transaction. Bind any direct ADO.NET inspection command to the borrowed connection
and `context.Database.CurrentTransaction?.GetDbTransaction()`. The handler must
never commit or roll back that transaction. Validate prerequisites again after
any preceding migration operations that change the schema.

For synchronous EF execution, implement `ISynchronousSafeMigrationExtension`
as well. Provide native synchronous checks with the same evidence rules.
An asynchronous-only handler rejects a synchronous call before its own DDL.
Use the asynchronous entry point for the whole migration when any group
requires it. Earlier MySQL statements may already have committed.

An unknown, partial or foreign object group requires investigation. Stop
deployment, compare the live definitions and owner with the intended group,
and restore or reconcile the group under exclusive maintenance. Run the
preflight again and verify the resulting state after execution. Never use
raw SQL as a substitute for missing registration or failed evidence.

## Review before deployment

For every generated or hand-authored migration:

1. Review the complete generated C# source and verify that the selected path is
   visible in the method names.
2. Verify names, schemas, store types, nullability, defaults, constraints,
   indexes, provider annotations, and the complete `Down` body.
3. Run SafeMigrations preflight against every independently deployed instance;
   one matching instance is not evidence for another instance.
4. Resolve every `Different`, `Unsupported`, or blocked assessment before
   allowing target DDL.
5. Preserve the reviewed migration source. A later scaffolding-mode change does
   not and must not mutate its contract.

See [deployment and recovery](runbooks/deployment-and-recovery.md) for the
instance-by-instance operational sequence and [API reference](api-reference.md)
for the complete builder surface.
