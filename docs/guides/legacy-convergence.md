# Converge legacy databases

How one migration sequence brings databases with different starting schemas to the same model, and which repairs a policy can approve.

## Converge tables from the model

The automatically scaffolded `ConvergeTableFromModel` call solves the case
where one instance has no table, another has an empty copied table, and a third
has only some columns or constraints. It snapshots EF's typed table definition
and emits one existence-only table-container operation followed by granular
operations for every owned column and constraint. Scaffolded indexes follow as
their own safe operations. Those children use the policy written into the
generated call; the default is `ThrowIfDifferent`. With explicit
`RepairIfSafe`, an ordinary existing column may also use a provider-proven,
lossless `VARCHAR` widening or data-verified narrowing. MySQL and MariaDB also
accept a declared-domain-safe transition from `VARCHAR` into the `TEXT` family,
a widening within that family, or a live-data-verified transition from a text
type to `VARCHAR(n)`. They may additionally repair the exact Boolean transition
`BIT(1) -> TINYINT(1)`.
PostgreSQL independently qualifies `character varying` widening and narrowing;
the Boolean transition does not apply there. Narrowing performs a grouped live
character-length scan and repeats its proof at execution. One overlength value,
an incomplete proof, or concurrent violating data stops without truncation.
SafeMigrations separately reports that accepted column DDL may rewrite a table;
data safety is not an online-DDL promise.

Explicit `AlterColumnIfDifferent` and generated
`AlterColumnIfDifferentFromModel` calls use the same provider-qualified
transition families under `RepairIfSafe`, with an additional exact old-definition
check. A missing or different source definition never authorizes an alteration;
an already matching target remains a no-op. This applies to ordinary strict
migrations as well as legacy-convergence streams. SQLite and SQL Server keep
their own provider-specific alteration contracts.

MySQL/MariaDB and PostgreSQL also qualify explicit built-in signed-integer
widening with exact old-source and native storage/dependency proofs. Accepted
ordinary index removals and certified sibling transitions retain only bounded
column evidence, not complete key authority. See the provider-specific
[MySQL/MariaDB](../mysql-mariadb-ddl-behavior.md#lossless-signed-integer-alterations)
and [PostgreSQL](../postgresql-behavior.md#lossless-signed-integer-alterations) boundaries.

SQL Server also supports explicit lossless `tinyint -> smallint/int/bigint`,
`smallint -> int/bigint`, and `int -> bigint` alterations under `RepairIfSafe`.
The exact source, unchanged defaults and identity semantics, supported storage,
and absence of blocking dependencies must be proved. Drop dependent objects
explicitly before changing their columns; recreate their reviewed target
contracts afterward. Populated tables can receive simple nonthrowing integer
CHECK predicates after a FALSE-only validation. See
[SQL Server transition boundaries](../sqlserver-behavior.md#lossless-integer-alterations-and-check-validation).

All other pre-existing requirements remain: the resolved character family,
collation, generated/identity state, row-version state, provider metadata, and
dependent indexes or constraints must be fully understood and compatible. A
normal MySQL/MariaDB index over a target text column must retain an explicit
prefix; a full key blocks repair. A MySQL/MariaDB character column on either
side of a foreign key remains blocked because the required coupled type
transition is outside a single-column repair.
PostgreSQL preserves compatible ordinary foreign keys across its independently
qualified length change. Doka's exact Boolean conversion accepts only absent,
null, false, or true literal defaults. An expression default or a foreign-key
dependency keeps the Boolean transition blocked because a single-column repair
cannot prove that separate behavioral or coupled-type contract.
Doka's typed metadata must recognize every MySQL/MariaDB annotation.
Unknown, malformed, contradictory, or unsupported metadata rejects. Existing
`NULL` rows make a `NOT NULL` repair `DataBlocked` unless a structurally proven
non-null default permits Doka's guarded backfill. Other type-family,
collation, computed/generated, identity, row-version, and unsupported
provider-metadata drift rejects without mutation. The table container alone
never hides missing children.

A structurally proven non-null default is a non-null literal or a parsed,
typed SQL expression whose shape proves a non-null result, such as a current
value or `COALESCE` with a proven non-null argument. Raw SQL text, casts,
binary arithmetic, and ordinary column references do not provide that proof.
For an explicit MySQL/MariaDB type-changing alteration with default backfill,
non-nullness alone is insufficient: the replacement must be a supported literal
that fits both the old and target domains, with strict conversion enabled.

SQLite uses the official provider's model-owned rebuild path for changes that
the engine cannot alter directly. A rebuild is accepted only when the terminal
model owns every live and target column, index, primary key, unique constraint,
check, and foreign key. Unknown triggers, referencing views, virtual tables,
expression or partial indexes, `STRICT`, and `WITHOUT ROWID` reject before DDL.
Table drops project external incoming foreign keys across ordered creates,
renames, replacements, and drops; self-references disappear with their table.
For a rebuild, foreign-key enforcement is disabled before the local transaction
starts, the official provider rebuild runs inside that transaction, and final
postconditions must pass before commit. When enforcement was enabled before the
rebuild, the affected relationship closure must also pass `foreign_key_check`.
The original mode is restored afterwards. The rebuild unit is atomic; EF's
separate migration-history write is not part of that local transaction. See
[SQLite behavior](../sqlite-behavior.md).

`ExpectedTableDefinition` and `ConvergeTable` remain available for advanced
hand-authored contracts, for example when a reviewed migration needs a policy
or expected definition that cannot be inferred from the current EF model. They
are no longer required boilerplate for the normal first convergence migration.
The [migration authoring guide](../migration-authoring.md) compares both
convergence forms with the generated strict default.

For an existing table, missing nullable or default-bearing columns can be
added. Unsafe `NOT NULL` additions, conflicting definitions, duplicate unique
values, orphaned foreign keys, and violated checks stop before their target
DDL. Unknown extra objects are reported and preserved.

The convergence baseline should be forward-only. Its `Down` method must reject
automatic reconstruction of an unknown legacy origin; recovery uses a tested
backup/restore path or a forward fix.
