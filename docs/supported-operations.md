# Supported operations

The operation families of the packages and the expression model of their definitions.

## Operation families

The sealed `SafeMigrationOperation` envelope covers all of these families:

- ensure and drop schema
- ensure, drop, and rename table
- ensure, drop, rename, and alter column
- ensure, drop, and rename index
- ensure and drop primary key
- ensure and drop unique constraint
- ensure and drop check constraint
- ensure and drop foreign key

Expected definitions snapshot all input collections and model relevant facets.
Defaults distinguish no default, literal `null`, typed literals, and SQL
expressions. Provider catalog queries are parameterized; identifiers and DDL
are rendered through provider SQL services.

SQL-bearing definitions should use the typed `SafeMigrationSql` expression
tree. Typed identifiers, literals, operators, null tests, ranges, lists,
functions, casts, collations, and current date/time values can be rendered for
DDL and compared structurally against provider catalog output. For example:

```csharp
var nonNegative = ExpectedCheckConstraintDefinition.FromExpression(
    "ck_orders_total_non_negative",
    "orders",
    SafeMigrationSql.Binary(
        SafeMigrationSql.Identifier("total"),
        SafeMigrationSqlBinaryOperator.GreaterThanOrEqual,
        SafeMigrationSql.Literal(0)));
```

On MySQL and MariaDB, a typed literal or `Cast` store type is mapped to the
bounded CAST grammar shared by both engines. Integer column aliases such as
`int` and `bigint unsigned` render as `SIGNED` and `UNSIGNED`; string column
aliases render through `CHAR`. A type without an exact common mapping is
classified as `structured_cast_type` before target DDL instead of being copied
into SQL. A typed `null` retains its requested type on every provider.
PostgreSQL validates the requested store type through Npgsql's relational type
mapping, then SafeMigrations renders documented built-in aliases in their
catalog-canonical form in `CAST` or `::<type>` syntax. This prevents drift
between aliases such as `int4` and `integer` and uses the same fail-closed
classification for unknown type grammar. PostgreSQL `float` and `float(p)` are
normalized according to their documented binary-precision ranges before type
mapping, including array forms.

EF-scaffolded check constraints using this bounded grammar are converted to
the same structured tree automatically. Unsupported SQL stops scaffolding
before a migration file is accepted; use an explicit `FromExpression`
definition for a reviewed equivalent. The complete authoring behavior and
failure boundary are documented in
[Migration authoring paths](migration-authoring.md#generated-check-constraints).

Computed columns captured from EF use the same bounded expression grammar,
including searched `CASE`. Generated-column type, nullability, storage and
index eligibility remain provider-specific; see
[generated columns](migration-authoring.md#generated-columns).

Legacy raw SQL remains representable as opaque input, but opaque expressions
cannot authorize `Matching`; they are classified with
`opaque_sql_expression`. After an identifier rename, an affected opaque facet
is classified with `opaque_expression_rename_projection`. This is deliberate:
neither provider guesses semantic equivalence from SQL text.

MySQL and MariaDB do not provide PostgreSQL-style schema namespaces, so schema
metadata on a MySQL/MariaDB table is a database qualifier. SafeMigrations
accepts an explicit qualifier only when it exactly equals `DATABASE()` for the
active connection. That qualifier and an omitted qualifier share one physical
identity during catalog analysis, ordered projection, DDL, and model-managed
data, including postflight final-writer reduction and generated transition
catalogs. Because SQL generation has no connection, a generated stream merges
a sole explicit qualifier with omitted qualifiers only while applying that
qualifier as a runtime guard to every SafeMigrations command in the stream. A
foreign or ambiguous stream therefore fails before its first SafeMigrations
mutation.
`EnsureSchema` for the selected database is an idempotent no-op. A different
qualifier fails with `database_qualifier_mismatch` before prerequisite or data
queries, and database drops remain unsupported. Database identity uses exact
casing rather than the environment-specific `lower_case_table_names`
behavior. No qualifier is silently removed or redirected to the current
database.

Provider-specific features such as PostgreSQL filtered, included,
operator-class, collation, descending, and null-distinctness index facets are
explicit rather than silently degraded. An omitted column collation means the
exact provider-inferred effective default, never an ignored comparison facet.
SQL Server scaffolding preserves included non-key index columns through the
public `CreateIndexWithIncludesIfNotExistsFromModel` and
`CreateCompositeIndexWithIncludesIfNotExistsFromModel` operations; filtered and
descending index facets remain part of the reviewed index definition.
Index key direction and null order distinguish provider default from explicit
`ASC`, `DESC`, `NULLS FIRST`, and `NULLS LAST`.

Collation identity is structured rather than dot-split text:

```csharp
var collation = new SafeMigrationCollationIdentifier(
    name: "tenant.collation",
    schema: "collation_catalog");
```

PostgreSQL resolves the exact schema/name identity to its catalog OID. MySQL
and MariaDB accept unqualified collation names; a schema-qualified identity is
classified as `schema_qualified_collation` before target DDL because those
engines do not expose PostgreSQL-style collation namespaces.
