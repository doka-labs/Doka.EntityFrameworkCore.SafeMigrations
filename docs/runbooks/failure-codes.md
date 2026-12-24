# Failure-code runbook

SafeMigrations report codes are stable, low-cardinality machine values. Object
names may appear in protected report fields but never as metric tags. Always
correlate a code with operation ordinal, kind, provider environment, model and
contract fingerprints, and the protected deployment record.

## Which code appears in a report

Provider analysis, the public decision planner, the run report, and database
errors are distinct contracts. Report schema version 3 exposes all three
layers explicitly:

- `AnalysisCode` is the provider observation or capability result;
- `DecisionCode` is the provider-neutral planner result; and
- `Code` is the backward-compatible aggregate code selected for the assessment.

`SafeMigrationAssessment.Code` is selected by the runner as follows; do not
treat all codes below as interchangeable:

| Assessment | Code source |
| --- | --- |
| Ordinary EF/provider operation | `provider_owned_not_analyzed` |
| Superseded postflight safe operation | `postcondition_superseded` |
| Blocked postflight | `postcondition_failed` |
| Blocked preflight with `Unsupported` state | The analyzer's specific unsupported reason, or `classified_unsupported` |
| Other blocked preflight | The rejecting planner decision code |
| Deferred preflight safe operation | `runtime_validation_required`; the specific cause remains in `AnalysisCode` and the preceding operation in `DeferredOrigin` |
| Non-blocked safe operation | The analyzer/projection code, not the accepting planner decision code |

Use report status, observed state, action, and postcondition together. A code
prefix does not by itself establish whether deployment is permitted. The
[runner](../../src/Doka.EntityFrameworkCore.SafeMigrations/Analysis/SafeMigrationRunner.cs)
owns this mapping; the [planner](../../src/Doka.EntityFrameworkCore.SafeMigrations/Planning/SafeMigrationDecisionPlanner.cs)
returns a separate `SafeMigrationDecision.Code`.

## Blocking decision codes

| Code | Meaning | Required response |
| --- | --- | --- |
| `unsupported` | The active engine cannot represent the operation or requested facet. | Stop. Remove the unsupported intent or change the reviewed support contract; do not emit provider-specific ad-hoc SQL as a bypass. |
| `data_blocked` | Existing rows violate a uniqueness, nullability, check, or foreign-key precondition. | Keep target DDL unapplied. Repair data through an audited, idempotent transformation, rerun preflight, then migrate. |
| `prerequisite_missing` | A required table or referenced column does not exist, so dependent state or data checks cannot be evaluated safely. | Add or converge the prerequisite first. Do not reinterpret the result as an empty table or a data violation. |
| `different_reject` | An ensure target exists with a different definition under `ThrowIfDifferent`. | Compare each expected/live facet. Correct drift or author an explicit safe transition. |
| `different_no_safe_repair` | `RepairIfSafe` was requested but no allowlisted repair passed. | Do not widen the allowlist for this instance. Author a reviewed migration/backfill or restore the expected definition. |
| `wrong_object_kind` | A drop target has a conflicting kind or ownership, such as an index belonging to another table. | Stop and identify ownership. Never drop it by name alone. |
| `rename_target_conflict` | Rename is rejected because of target occupancy, source kind, or source table ownership. | Inspect both identities; do not infer merge/equivalence or assume that a free target is sufficient. |
| `alter_target_missing` | An alter operation cannot find its target column. | Use an explicit ensure/add path if absence is valid, otherwise correct drift. |
| `alter_not_approved` | Live column differs and the policy is not `RepairIfSafe`, or the old definition/lossless transition is not proven. | Check policy and evidence; correct `oldDefinition` only if the catalog proves it, otherwise design a reviewed forward transition. |

`RejectUnsupported`, `RejectDifferent`, `RejectDataBlocked`, and
`RejectPrerequisiteMissing` are the corresponding `SafeMigrationAction`
values.

For a sparse `ADD nullable column -> CREATE index -> ADD foreign key` stream,
an unchanged live principal need not be converged again. Projection combines
requested native metadata with preceding accepted operations. A remaining
`prerequisite_missing` can mean an absent member, unusable reference key,
incompatible endpoint or invalidated physical lifetime; it does not mean
nullable rows are orphans. Check the provider metadata, operation order and
actual captured column/default contract. A target model, future addition or
matching key shape alone is not native prerequisite evidence. See
[sparse live prerequisites](../implementation-design.md#sparse-live-constraint-prerequisites).

For an explicitly authored MySQL/MariaDB InnoDB table contract,
`table_storage_engine_different` means the native storage engine does not
satisfy that requirement. The `table_storage_engine` difference identifies the
expected and bounded actual engine; no policy converts it automatically.
`table_storage_engine_metadata` rejects unsupported or malformed table metadata,
not application rows. `projected_table_storage_engine_unproven` means a preceding
unannotated creation does not establish the later explicit engine requirement.
Declare the engine on the creation rather than weakening policy. See
[explicit InnoDB contracts](../mysql-mariadb-ddl-behavior.md#explicit-innodb-table-contracts).

`structured_check_operand_type` rejects a PostgreSQL CHECK whose structured
operand types are independently incompatible. `projected_check_binding_unproven`
keeps an unresolved sparse binding blocked; a present column does not prove
that every expression or overload is valid. Inspect the declared operand types
and exact structured expression, not application values or function results.
This includes uncertified variadic binding/postcondition forms and ordinary
calls beyond the native reported argument limit; it does not label them as
violating application rows.

Generated-column capability refusals are not data-violation reports:

- `generated_column_dependency_missing` and
  `generated_column_dependency_qualification` mean that a generated expression's
  source column is absent or cannot be bound to its supported owner. Inspect the
  ordered source metadata; parsing an identifier does not establish its lifetime.
- `structured_convert_dialect` rejects a parsed CONVERT form belonging to another
  SQL dialect. Argument order and native type interpretation are not interchangeable.
- `captured_expression_dialect_unverified` rejects authored identifier quoting
  whose native interpretation has not been certified. Use native quoting or the
  structured API; apparent identifier delimiters inside strings are not identifiers.
- `computed_column_operand_identity_unproven` rejects distinct SQL Server input
  identities that the private tempdb compiler scope cannot distinguish. Compatible
  alias spellings remain supported; conflicting identifier collations are not
  permission to merge genuinely different columns.
- `generated_column_nullability` means a required MariaDB generated result lacks
  the bounded semantic non-null proof. Inspect every result branch and the
  actual ordinary operand types/nullability; nullable catalog metadata is not a
  reason to disable comparison.
- `generated_column_identity_dependency` rejects a MySQL generated reference
  to an `AUTO_INCREMENT` source. It is not a NULL-data report.
- `generated_column_rename_dependency` rejects a MySQL source rename while a
  generated column reads the old name and the migration does not alter that
  column. Alter it after the rename, in the same migration; the rename then
  restates both in one statement.
  `generated_column_rename_unproven` means the complete current dependency set
  is unproved, not that a particular offending dependent has been found.
- `default_expression_column_dependency`, `check_constraint_column_dependency`
  and `functional_index_column_dependency` reject a rename or removal of a
  column that a default expression, CHECK constraint or functional index of the
  same table reads. Alter the default after the rename in the same migration;
  drop the CHECK constraint or index first and add it again.
- `column_rename_dependent_mismatch` means that a dependent column differs from
  the old definition in the migration. Correct the drift or the migration.
- `generated_column_drop_dependency` identifies a surviving generated reference
  to a column requested for removal. Explicitly remove or replace the dependent
  definition first; SafeMigrations does not cascade it away.
  `generated_column_drop_unproven` means that the surviving generated set cannot
  be certified. Inspect current native definitions and ordered lifetimes; do
  not infer a particular dependency or offending application row from this code.
  MariaDB's native source-name absence proof and SQLite's native identifier
  scanner can establish independence outside the full expression grammar;
  ambiguous occurrences still need stronger dependency evidence.
  PostgreSQL also uses it when required dependency visibility, explicit table
  locking, a fresh runtime snapshot or a supported non-hierarchical owner cannot
  be established. See the [PostgreSQL DROP contract](../postgresql-behavior.md#generated-columns);
  SafeMigrations never grants rights or changes isolation to make the guard pass.
- `projected_check_source_dependency` and its `_unproven` variant retain SQL
  Server's native source-rename/removal boundary for accepted CHECK dependencies.
  Inspect the constraint lifetime, not application rows.
- `column_drop_dependency` and `generated_column_drop_other_dependency` retain
  an independent SQL Server dependency or protected table restriction. They do
  not identify a particular index, constraint or application row. Source
  presence is not dependency absence; only exact accepted native-qualified
  removals can discharge their own blockers.
  `projected_generated_column_drop_dependency` identifies a still-accepted
  generated source dependency. `projected_column_drop_safe` records the
  separate positive proof after exact prerequisite removal, not a guard bypass.
- `table_rebuild_foreign_key_violation` identifies a native SQLite integrity
  failure in retained rebuild relationships. An unchanged source confirmation
  does not repair it. Earlier row effects instead require fresh ordered runtime
  validation under `projected_data_state_unknown`; unknown current rows must
  not be diagnosed as a proven retained violation.
- `captured_expression_literal_catalog_unverifiable` rejects a captured
  literal whose native catalog identity cannot be retained exactly. A lossy
  display is not proof that two expressions are equal.
- `generated_expression_assignment` rejects an unsupported generated-result
  literal assignment. Use a supported target and literal form rather than
  bypassing the native binding check.
- `generated_case_operand_type` means a PostgreSQL generated CASE has a known
  incompatible or unsupported operand/result binding.
  `projected_generated_case_binding_unproven` retains an unresolved ordered
  binding instead of borrowing a proposed target-model type.
- `projected_generated_case_target_occupied` means an accepted earlier operation
  already occupies the requested PostgreSQL CHECK target name when ordered
  CASE binding is requalified. This is `Different` without a repair certificate,
  not an operand-type or row-data violation. Inspect the accepted constraint
  lifetime and author an explicit reviewed transition; SafeMigrations does not
  overwrite the occupying constraint. `ThrowIfDifferent` and `RepairIfSafe`
  reject this state; `ExistenceOnly` retains its deliberately weaker no-op policy.
- `generated_column_nondeterministic_expression` means that the generated
  expression lacks the supported deterministic contract on MySQL/MariaDB.
  Native acceptance of some MariaDB virtual expressions does not certify their
  persisted or indexed forms. Use a supported deterministic expression rather
  than substituting a clock value or bypassing the capability check.
- `computed_expression_unproven` and
  `computed_column_nullability_unproven` reject unsupported SQL Server computed
  semantics or an unproved required result.
  `computed_column_native_type_unproven` means native compilation did not prove
  the requested result metadata. Inspect the expression, supported physical
  operand metadata and temporary-object permissions rather than increasing the
  command timeout or forcing persistence.
- `virtual_generated_column` on PostgreSQL and `stored_generated_column_add`
  on SQLite identify explicit provider storage-form boundaries; they do not
  invite a silent change of storage mode.

See the provider-specific
[generated-column contracts](../migration-authoring.md#generated-columns).
Successful parsing alone does not waive any of these gates.

`index_input_operator_class` rejects a PostgreSQL physical index-key input
whose native type/operator-class or requested access-method flags are
incompatible. For example, an ordinary default Btree key on `json` is not
supported, while `jsonb` has a native default class. This is not a row violation.
`index_input_binding_unproven` keeps unresolved current native key inputs
blocked. Inspect the actual accepted column type, method and explicit class;
do not substitute an INCLUDE column or a computed expression's operand type
for its result type. An operator-class certificate does not evaluate user
support functions or guarantee that every application value is comparable.

`foreign_key_multi_valued_supporting_index` rejects a MySQL FK with unsafe
multi-valued child-index coverage. Native successful creation is not proof of
working referential integrity. Explicitly remove the actual affected FK before
removing that index, then validate any replacement FK against current rows.
Matching aliases and index removal do not certify old-row integrity.

`projected_foreign_key_supporting_index_name_collision` means a MySQL/MariaDB
FK would need an automatic child index whose name is occupied by an incompatible
index in the accepted owner lifetime. The projected result is `Different` with
no repair capability. `ThrowIfDifferent` and `RepairIfSafe` reject it;
`ExistenceOnly` retains its deliberately weaker no-op contract. Inspect the
actual supporting-index prefix and occupant, then author an explicit valid
removal or a reviewed free identity. Do not assume dropping an FK removes its
index or that an equivalent no-op alias frees the physical name.

`varchar_narrowing_value_too_long` is an `AnalysisCode` for a specific
`DataBlocked` result. At least one non-null value exceeds the target character
length. The report deliberately contains no value, key, or fragment. Correct
the data through an audited transformation or retain a compatible target
length, then rerun preflight. Never enable provider truncation or `IGNORE`.

`unsupported` is the planner's generic rejection; a blocked preflight report
retains the analyzer's more specific reason instead. `postcondition_failed` is
a runner code for a false final condition in postflight. Keep writes fenced,
preserve catalog/history evidence, and use the recovery runbook if it occurs;
it does not prove that every earlier migration command completed.

## Runtime database error identity

Runtime guards preserve the same categories at the database boundary:

| MySQL/MariaDB constraint identity | PostgreSQL SQLSTATE/message | SQL Server error number/message | Meaning |
| --- | --- | --- | --- |
| `doka_sm_different` | `P1001` / `doka_sm_different` | `51001` / `doka_sm_different` | Definition mismatch or unapproved repair. |
| `doka_sm_unsupported` | `P1002` / `doka_sm_unsupported` | `51002` / `doka_sm_unsupported` | Active engine capability rejects the operation. |
| `doka_sm_data_blocked` | `P1003` / `doka_sm_data_blocked` | `51003` / `doka_sm_data_blocked` | Existing data violates a precondition. |
| `doka_sm_prerequisite_missing` | `P1004` / `doka_sm_prerequisite_missing` | `51004` / `doka_sm_prerequisite_missing` | A required table or referenced column is absent; dependent expressions were not evaluated. |
| `doka_sm_postcondition` | `P1005` / `doka_sm_postcondition` | `51005` / `doka_sm_postcondition` | Target DDL ran but final catalog condition is false. |

MySQL/MariaDB uses unique constraints on a session-local temporary assertion
table because the shared qualified MySQL prepared-statement path cannot use
`SIGNAL`. The managed command boundary associates a failure only with an exact
command-local correlation and its owned assertion key, after native cleanup.
It raises `SafeMigrationExecutionException` with table/column or FK identity,
reason and next step; the original native exception remains in `InnerException`.
An exactly identified required-add staging CHECK violation can also be associated
with its owning operation, without assuming that concurrency caused the failure.
Unrelated duplicate keys or CHECK failures remain native exceptions.
PostgreSQL uses private application SQLSTATE values in the provider `DO` block.
PostgreSQL exposes the category through SQLSTATE. MySQL/MariaDB uses duplicate
key error 1062 for these assertions; that number alone does not identify a
SafeMigrations rejection. Do not classify arbitrary native errors from a
`doka_sm_*` name alone; use the managed owned-guard contract. SQL scripts emit
a bounded failure-only diagnostic result before owned decision assertions; the
client must display that result. Native DDL errors, including staging CHECK errors
that abort the DDL itself, remain native in scripts. Do not export the full
provider error message into public telemetry.
PostgreSQL identity-first failures retain `P1002 / doka_sm_unsupported`:
DETAIL `schema_search_path_mismatch` means that native owner resolution is not
the proven current-schema binding. DETAIL `schema_alias_transition_invalid`
means a runtime-selected current-schema alias would violate the ordered
index/constraint transition contract. Explicitly qualify the intended owners or
correct the transition, respectively; neither code invites an altered search
path, skipped dependency drop or guard bypass.
DETAIL `schema_identity_changed_during_execution` accompanies
`P1005 / doka_sm_postcondition` when a PostgreSQL trigger/function changes the
command-local schema identity or a surviving native binding during Apply/Repair.
Rollback is required; inspect that effect and the actual owner before retrying.
The guard does not require names intentionally consumed by DROP/RENAME to remain
bound and does not authorize changing search_path to conceal the mismatch.
SQL Server raises the bounded category through `THROW` with the corresponding
51001-51005 error number. Do not interpret unrelated SQL Server errors as
SafeMigrations assertions merely because they occur during a migration.
SQL Server seed-session ownership additionally uses error 51007:
`doka_sm_identity_scope_in_use` rejects an occupied private scope marker before
overwriting it, and `doka_sm_identity_acquisition_unproven` refuses uncertain
ON acquisition after interruption. These are scope failures, not planner state
codes. Preserve the original error and its sanitized recovery status, discard
the quarantined context and retry on a clean migration session. Before seed-body
dispatch the wrapper never issues OFF or physically closes a caller's session;
after dispatch, failed or uncertain acquisition recovery makes that session
unusable. Do not issue speculative OFF against caller-owned state. See
[owned identity cleanup](../sqlserver-behavior.md#owned-identity-insert-cleanup).
For a check or default constraint created by a directly executed script, an
interruption between DDL and its physical provenance stamp leaves an
unverified object. A later `doka_sm_different` is intentional: inspect and
recover the partial migration rather than accepting a matching name or SQL
text as ownership proof.

SQLite guarded commands raise an `InvalidOperationException` containing the
bounded analysis and decision codes before target DDL. A structural batch runs
inside one transaction, so the exception category is evidence for rollback,
not permission to skip postflight or backup verification.

<a id="non-blocking-assessment-codes"></a>

## Analyzer and projection codes

These describe observed or projected state, including blocking states. Report
selection follows the mapping above. In particular, a blocked preflight
data/prerequisite result uses its planner rejection code.

| Code | Meaning |
| --- | --- |
| `classified_missing` | Live analyzer observed absence. |
| `classified_matching` | Live analyzer observed the target definition. |
| `classified_different` | Live analyzer observed drift; the policy determines whether this blocks. |
| `classified_unsupported` | Provider classified unsupported without a more specific static reason; remains the blocked preflight report code. |
| `classified_data_blocked` | Provider classified a data precondition failure; a blocked preflight report uses `data_blocked`. |
| `classified_prerequisite_missing` | Provider proved a required table or referenced column is absent without evaluating dependent SQL. |
| `projected_missing` | Preflight projection observes absence after applying earlier accepted operations virtually. |
| `projected_matching` | Preflight projection observes a match after earlier accepted operations virtually. |
| `projected_different` | Preflight projection observes a conflict between ordered operations. |
| `projected_live_foreign_key_prerequisites_requalified` | An exact accepted physical removal discharged a dynamic native FK blocker. Structural compatibility, surviving reference keys and current rows still require independent proof; the code alone does not authorize creation. |
| `projected_live_drop_index_prerequisites_requalified` | Exact accepted dependency removals discharged a dynamic native index-drop blocker and captured index presence was requalified. Normal owner, tombstone, provider-risk and runtime checks remain authoritative. |
| `projected_column_transition_safe` | Provider-specific evidence proves the exact ordered column transition, including its physical limits and current row-safety requirements. The explicit repair policy still controls execution. |
| `projected_retained_column_domain_safe` | MySQL/MariaDB proves the ordered transition using an original declared value domain preserved by earlier certified widening, with fresh row evidence and cumulative physical/dependency checks. A model declaration alone is not this proof. |
| `projected_column_transition` | PostgreSQL classified a projected column transition using its supported type and row-safety contract. Inspect the observed state and repair capability; the code alone does not approve an alteration. |
| `incoming_foreign_key_key_dependency` | SQL Server proved the exact PK/UNIQUE kind but an incoming FK references its backing index. Only accepted removals of that key's actual references can discharge this immutable conflict. |
| `projected_incoming_key_references_removed` | Accepted ordered removals discharged the captured backing-key references. Wrong-kind, surviving and unbound projected references are not promoted. |
| `projected_foreign_key_prerequisites_ready` | SQL Server proved the bounded standalone-FK path from an accepted fresh, initially empty child to an unchanged captured live principal candidate key with exact compatible column storage. The projected state is `Missing`; row mutations, unknown state, and independent permission/support failures are not discharged. Runtime rechecks remain authoritative. |
| `projected_foreign_key_replacement_safe` | MySQL/MariaDB proved an exact owned FK replacement from compatible endpoint storage, a complete principal candidate key and an orphan-free row certificate after accepted removal. Only value-preserving nullability changes may retain that certificate. Runtime rechecks endpoint/column presence, orphan data and SET NULL nullability; the exact storage/key certificate is specific to preflight replacement. |
| `projected_foreign_key_replacement_data_blocked` | The exact MySQL/MariaDB FK replacement's qualified row probe found an orphan. The blocked assessment uses `data_blocked`; correct the data through an audited transformation before executing the preceding drop or replacement. |
| `projected_foreign_key_replacement_matching` | Another captured physical FK still matches the exact MySQL/MariaDB replacement after the accepted drop. The ensure remains a no-op bound to the surviving `MatchedObjectName`; dropping the requested name does not remove that alias. |
| `projected_foreign_key_set_null_unrepresentable` | A captured MySQL/MariaDB replacement requests SET NULL on a required projected local column, including an earlier accepted Ensure repair. The analysis is `Different` without repair capability; stale original nullability and matching/missing state cannot authorize the FK. Make the reviewed local column nullable first or select a compatible referential action. |
| `column_set_null_dependency` | MySQL/MariaDB found a retained local SET NULL FK incompatible with a required-target Ensure repair or explicit nullable-to-required alteration (`Different` without repair capability). The owned atomic-add classifier also refuses such a dependency conservatively as `Unsupported`; qualified engines reject creating that action on its CHECK column, so this is not an ordinary staging state. Remove each exact owned DELETE/UPDATE SET NULL dependency before ordinary tightening; NULL-free rows or an explicit default cannot discharge it. Runtime checks before any backfill UPDATE or column DDL. |
| `column_primary_key_dependency` | MySQL/MariaDB found retained PRIMARY membership incompatible with a nullable-target Ensure repair or explicit alteration. The analysis is `Different` without repair capability. An accepted primary-key removal can discharge membership before a source-proven same-layout relaxation, without requiring whole-table convergence; an empty-table or lossless-domain proof cannot make a retained primary-key part nullable. Runtime rechecks the live key and exact source before repair. |
| `column_atomic_add_unavailable` | A missing or exactly staged no-default required-column addition cannot satisfy the supported intrinsic shape, InnoDB, strict conversion or CHECK-enforcement contract. The state is `Unsupported`; no unguarded native ADD, invented default or session-setting change is substituted. Completed matching columns retain their ordinary comparison path. |
| `column_required_sql_add_unavailable` | A missing required-column addition with an authored SQL default cannot satisfy InnoDB and strict conversion, or required TIMESTAMP lacks explicit-default semantics. The state is `Unsupported`; the adapter neither invents a replacement value nor changes session settings. This missing-only qualification does not reject an already matching target. Independent engine/default representability still applies; structurally known SQL NULL cannot populate existing rows, and native ADD atomically validates other supported defaults without turning them into non-null backfill proofs. |
| `column_native_enum_mode_conflict` | A non-matching column/table target has mode-sensitive ENUM/SET members and a backslash-containing native comment scope, but the original session lacks NO_BACKSLASH_ESCAPES. The state is `Unsupported`: native setup could otherwise publish a different member domain than cleanup/Verify sees. Table or any-column comments can affect the whole CREATE scope. Exact matching remains a no-op; no domain rewrite or new mode write is substituted. Standard-only escaped-quote staging has the separate original-mode/no-opaque-setup boundary and is not authorized by this diagnostic. |
| `column_atomic_add_guard_conflict` | The deterministic required-add guard name is occupied without its exact nullable owner/target/enforced CHECK contract, including a required target with a residual staging CHECK. Existing columns are `Different` with repair excluded: Throw/Repair reject, while ExistenceOnly retains its deliberate no-op without resume or artifact removal. A collision with an absent target column is `Unsupported` under every policy. Preserve the object and inspect ownership; its prefix never authorizes removal or hiding. |
| `column_atomic_add_resume` | The exact owned required-add staging identity was recognized. Inspect observed state: fresh NULL and environment qualification still control application. Eligible recovery is `Missing`/`Apply`, may retain explicit writer rows and proves no table emptiness for later PK/FK operations. NULL data remains blocking, and failure retains the CHECK for forward recovery. |
| `projected_required_add_rows_unproven` | MySQL/MariaDB cannot prove the current row contract for an ordered required-column addition without a structurally non-null replacement. The analysis is `PrerequisiteMissing`; the blocked decision is `prerequisite_missing`, not a claimed data violation. Obtain a fresh operation-bound row proof or author an explicit reviewed backfill. Resume recognition, a column tombstone or an earlier table lifetime does not establish emptiness; do not bypass the runtime guard or reuse stale row evidence. |
| `projected_constraint_name_occupied` | SQL Server found the requested constraint's schema-scoped object name occupied by a live object or an earlier accepted table/PK/UNIQUE/CHECK/FK. Standalone-FK prerequisite promotion cannot erase this `Different` conflict; `ThrowIfDifferent` and `RepairIfSafe` produce `RejectDifferent`, while `ExistenceOnly` retains its deliberate no-op semantics. Inspect the occupant before authoring a reviewed free identity or explicit valid removal. |
| `projected_constraint_identity_unknown` | An accepted physical removal invalidated unbound semantic table-member evidence in that owner/constraint family. The underlying projected state is `PrerequisiteMissing`; with its actual drop origin the assessment requires fresh runtime validation instead of reusing stale Matching/Different evidence. Unrelated families and real physical bindings retain their proofs. Inspect the originating drop and require exact live identity; an authored alias, anonymous member or ambiguous witness is not a physical name. |
| `column_integer_widening_safe` | SQL Server proved the exact source, integer domain, declared-row storage and surviving dependency contract. Only an explicit repair policy authorizes the alteration. |
| `integer_widening_unproven` | PostgreSQL cannot prove the integer alteration's required catalog visibility, explicit lock authority or fresh runtime snapshot. Repairs require a qualified exact-owner lock and READ COMMITTED reclassification; a matching target remains a no-op without that repair lock. No privileges or transaction isolation are changed automatically. |
| `projected_column_transition_unproven` | The accepted old definition is known, but physical capacity, dependency safety, or current row evidence does not establish the requested conversion. Inspect the ordered source and provider limits; an empty-table proof alone does not establish physical feasibility. |
| `projected_data_state_unknown` | Earlier data operations or backfill-capable alterations invalidated a projected or live pre-batch row-safety proof. Provider-generated updates can fire triggers on other tables. The public blocked assessment uses `prerequisite_missing`; do not execute the dependent operation without a separately provable post-DML state. |
| `projected_ddl_trigger_data_unknown` | SQL Server observed an enabled database or server DDL trigger. Accepted executable DDL invalidated later row certificates; the assessment uses `ValidateAtRuntime` with the DDL `DeferredOrigin`, not a claimed observed state or postcondition. The runtime guard checks fresh rows immediately before its operation. |
| `projected_ddl_trigger_structure_unknown` | SQL Server DDL-trigger effects leave later physical metadata or dependency certificates stale. A dropped index can be replaced by another dependency; runtime must classify the actual ordered catalog. |
| `projected_ddl_visibility_structure_unknown` | SQL Server cannot certify trigger absence and therefore cannot reuse later structural metadata after executable DDL. Inspect visibility and the DDL origin; no permission grant or bypass is implied. |
| `projected_event_trigger_state_unknown` | PostgreSQL session-active event triggers can change rows and schema after preceding DDL. Later assessments use `ValidateAtRuntime` with that DDL origin. |
| `projected_event_trigger_visibility_unknown` | PostgreSQL catalog access cannot establish event-trigger absence. Later captured state after executable DDL requires fresh runtime classification. |
| `projected_dml_trigger_structure_unknown` | PostgreSQL or SQL Server observed active user DML triggers which can execute unrelated DDL, including through FK cascades. Later physical metadata requires runtime classification with the actual DML origin. |
| `projected_dml_trigger_data_unknown` | SQL Server DML-trigger effects invalidate a later row-dependent contract. Runtime checks fresh rows and metadata; independently unsupported target-trigger contracts still block. |
| `projected_dml_trigger_visibility_unknown` | PostgreSQL cannot inspect the user-trigger catalog to prove absence. Executable DML invalidates later physical state; no permission grant or trigger-absence certificate is implied. |
| `projected_ddl_visibility_data_unknown` | SQL Server cannot prove DDL-trigger absence with the effective database VIEW DEFINITION and server VIEW ANY DEFINITION visibility. After accepted executable DDL, later row-dependent evidence is deferred with its DDL origin. This does not assert that a trigger exists, grant rights, or waive independent blockers. |
| `projected_provider_postcondition_unknown` | A preceding provider-specific deferred structural operation has no accepted physical postcondition. Later supported safe operations remain `ValidateAtRuntime`, with the first deferred structural operation as `DeferredOrigin`; no table, column, or candidate key is invented. Independent live `Unsupported` results, including permission and capability refusals, and invariant identifier mismatches remain blocking. Only a provider-certified mutable native-resolution mismatch after its established identity-changing origin can defer separately. Deferred model-managed writes alone do not establish this structural boundary. |
| `projected_schema_identity_state_unknown` | An executed PostgreSQL schema change or captured trigger-risk effect may have altered the effective unqualified owner. Later supported unqualified operations retain that operation's origin and require fresh runtime identity/classification; an initial native-resolution mismatch can be mutable after this boundary, but an invariant unsupported contract cannot. Explicit qualifiers and independent support refusals remain authoritative. |
| `projected_structure_state_unknown` | Projected structure is unknown after an opaque or unresolved mutation. After raw SQL, a later safe assessment instead uses `runtime_validation_required` with the SQL origin; uncertified unresolved transitions remain blocked. |
| `projected_key_after_column_drop_unproven` | A certified independent column removal retained its owner and surviving member facts, not the resulting key/index namespace. The opted-in provider must qualify exact rows and physical shape or require actual-origin runtime validation; this marker is not permission to create a key. |
| `primary_key_replacement_data_blocked` | The requested replacement PRIMARY has NULL or duplicate key values even though the old, differently shaped PRIMARY exists. Correct the data before executing the destructive removal prefix; old-key uniqueness is not replacement-key evidence. |
| `projected_key_values_require_runtime` | New key values or a DROP-transformed index identity cannot be determined from the original read-only snapshot. The assessment requires runtime validation and names the real preceding operation in `DeferredOrigin`; it is not a successful data or namespace proof. |
| `runtime_validation_required` | Earlier raw SQL, unconfined writes, discarded seed-row evidence, provider DDL row uncertainty, or new key values/DROP-transformed index identities prevent a read-only classification. The guarded runtime analysis must decide against the actual ordered catalog, rows, and dependencies. |
| `projected_dependency_handoff` | Historical pre-10.4.8 count-only delete handoff; superseded by fresh runtime validation because intervening triggers can invalidate original dependency counts. |
| `projected_model_managed_data_state_unknown` | Earlier unconfined writes or discarded row evidence prevent read-only seed classification. Inspect `DeferredOrigin`; the existing runtime guard checks actual rows and dependencies in order. |
| `projected_model_managed_dependency_unmodeled` | An accepted incoming FK is absent from the delete's source-frozen dependency shapes. Preflight rejects the delete before its runtime guard would reject that unmodeled dependency. |
| `postcondition_superseded` | A later safe operation is the final writer for the same exact catalog resource. The earlier ordered assessment remains visible and has a satisfied effective postcondition; provider-owned operations can never produce this code. |
| `postcondition_identity_unproven` | PostgreSQL postflight cannot establish an earlier unqualified owner or referenced table across a later opaque/schema or captured callback-risk boundary from final current-schema metadata. Its effective postcondition is false and it cannot supply final-writer supersession, even when live lookup reports matching/absence. Preserve applied source/history; obtain an explicitly qualified, reviewed final-state verification contract rather than guessing the historical owner. |
| `provider_owned_not_analyzed` | Ordinary EF/provider operation is present and is not classified as safe. A recognized deterministic table/column postcondition may be projected conditionally into a later safe prerequisite. Typed insert/update/delete-data operations retain those structural facts but invalidate data-safety proofs; the provider operation itself remains unanalyzed. |

For SQLite, `primary_key_key_semantics` and `unique_key_semantics` are values in
`Differences[].Facet`, not independent `AnalysisCode` or `DecisionCode` values.
Their analysis remains `classified_different`; the policy selects the actual
decision. Expected `declared_column_collations_ascending` versus actual
`different` means the native key's equality or sort semantics do not match the
declared-column contract. Inspect the native key columns, declared collations
and directions before authoring a transition. A key with a different collation
is not interchangeable merely because its column names match, and `NOCASE`
cannot silently certify another FK candidate-key equality contract.

`projected_structure_state_unknown` also covers an object removal or rename whose
physical identity could not be resolved. The live catalog snapshot predates that
mutation, so later operations are rejected with `prerequisite_missing` instead
of reusing stale matching or different evidence. Split the migration or express
the transition with supported safe operations.

When a report is `ReadyWithProviderOperations`, supply independent
postconditions for every `provider_owned_not_analyzed` operation before
deployment approval. A later `projected_missing` result proves only that its
safe prerequisite follows if the preceding provider operation succeeds; it
does not waive that independent evidence.
Typed EF data operations preserve only structural prerequisites for a later
non-unique index when no provider user-trigger risk invalidates that structure.
A data-dependent unique index or additive constraint remains
blocked even when the live analyzer observed absence before the ordered data
operation. A later structural provider operation cannot clear that uncertainty.
If an unrecognized provider operation separates the prerequisite from the safe
operation, projection facts are discarded and the later operation remains
blocked when its state cannot be proven. Raw SQL in an ordered pending stream
also discards those facts. Later safe operations whose state is unprovable are
marked `ValidateAtRuntime` with the SQL origin instead of claiming a physically
missing prerequisite. Immutable unsupported contracts remain blocked.
`BlockingOnly` excludes the deferred actions; use
`NonMatching` to inspect them. `ThrowIfBlocked()` permits their report status,
but cannot approve the raw SQL or promise that runtime guards will pass.

The `projected_ddl_*_data_unknown`, `projected_ddl_*_structure_unknown`,
`projected_event_trigger_*_unknown` and `projected_dml_trigger_*_unknown` codes
retain the same aggregate report contract and selections, with the actual
preceding DDL or DML as their origin. Check which
case applies: a known enabled trigger is different from permission-filtered
metadata. Do not treat an empty server-trigger catalog under limited visibility
as proof of absence, grant server rights automatically, or skip the runtime
guard. Independent support, identity, and operation-permission refusals remain
blockers. See [SQL Server behavior](../sqlserver-behavior.md#lossless-integer-alterations-and-check-validation).

An accepted exact-name index drop can project a following ordinary column
BTREE ensure to `projected_missing`. It cannot override
`projected_data_state_unknown`, a physical-key unsupported result,
`data_blocked`, `prerequisite_missing`, or unrelated exact-name index drift.
If replacement preflight blocks, do not execute the preceding
ordinary drop independently; correct the target definition or live data first.

## Facet differences and operational impact

Schema-version-3 assessments may contain up to 16 bounded typed differences.
Use these to identify the exact mismatch before changing a migration:

Ordered FK or index name lists longer than 256 characters appear as labelled
`sha256:` values on MySQL/MariaDB and `md5:` values on PostgreSQL. They are
bounded deterministic diagnostic digests only. Compare them to confirm drift,
then use the migration definition and protected catalog query to inspect the
complete ordered identities.

| Facet | Meaning |
| --- | --- |
| `column_store_type` | Live and target canonical store types differ. |
| `column_max_length` | Live and target character limits differ. |
| `column_nullability` | Live and target nullability differ. |
| `column_collation` | Live and target effective collations differ. |
| `column_default_kind` | Default categories differ without rendering arbitrary SQL. |
| `column_default_digest` | Default content differs; compare only the privacy-safe digest. |
| `column_value_generation` | Generated, identity, row-version, or provider generation differs. |
| `foreign_key_column_order` | Ordered dependent-column identities differ. |
| `foreign_key_principal_column_order` | Ordered principal-column identities differ. |
| `foreign_key_delete_behavior` | Referential delete actions differ. |
| `foreign_key_update_behavior` | Referential update actions differ. |
| `index_key_order` | Ordered index key identities differ. |
| `index_prefix_length` | MySQL/MariaDB key-prefix lengths differ. |
| `model_managed_row_content` | A protected managed row differs; keys and values are redacted. |

`OperationalImpact` is independent of the policy decision. In particular,
`TableRewritePossible` means the accepted transition is lossless but may copy
or rebuild a table, rebuild indexes, or wait for a lock. It is not evidence of
online or zero-downtime DDL. `Unknown` means SafeMigrations can prove the data
transition but cannot prove a narrower execution shape for the selected server;
an accepted repair is never reported as `NotApplicable`.

`SafeMigrationPreflightException` is the optional exception-oriented host
boundary. Call `report.ThrowIfBlocked()` after analysis. The exception message
contains only a bounded deterministic first-conflict summary; its `Report`
property retains the complete immutable assessment set. Do not log or publish
that complete report without applying its protected-evidence controls.

For operator-facing failure artifacts, call
`SafeMigrationReportJson.SerializeToUtf8Bytes(report,
SafeMigrationReportSelection.BlockingOnly)`. Preflight views contain exactly
the four reject actions; postflight views contain failed safe postconditions.
The view preserves source ordinals and difference evidence while excluding
non-blockers and unexpected objects. Use `NonMatching` when preserved
unexpected objects or accepted-but-not-converged assessments are relevant.
Validate the result against `safe-migration-report-view-v3`; it is not a
schema-v4 report with entries silently removed. `SafeMigrationReportText` provides
a bounded, table-aware alternative for operator reading. See
[diagnostic context and privacy](../diagnostics.md).

## Accepting planner decision codes

These are the public planner's decision codes, not the normal code values in
non-blocked run assessments. The report exposes the corresponding `Action`
alongside the analyzer/projection code.

| Code | Meaning |
| --- | --- |
| `missing_apply` | Ensure target is absent and target DDL is planned. |
| `matching_noop` | Existing target matches; no DDL is required. |
| `existing_existence_noop` | Existing object is intentionally accepted under explicit existence-only semantics. |
| `different_repair` | A proven lossless repair and its preconditions passed. |
| `missing_noop` | Drop target is absent; no DDL is required. |
| `existing_drop` | Drop target exists with the expected kind and will be removed. |
| `source_missing_noop` | Rename source is absent; no rename is performed. Independently check the destination; rename postflight proves source absence only. |
| `source_exists_rename` | Rename source exists and target is free. |

## SQLite data-analysis reason codes

SQLite reports bounded, provider-specific evidence for data-blocked states.
The public planner still emits `data_blocked`; the protected assessment retains
one of these `AnalysisCode` values so remediation can target the failed proof
without exposing row values.

| Code | Meaning |
| --- | --- |
| `required_column_has_rows` | A required added column has no safe value for existing rows. |
| `column_contains_nulls` | Existing rows contain `NULL` while the target column is required. |
| `primary_key_invalid_values` | A proposed primary key contains `NULL` or duplicate tuples. |
| `unique_constraint_duplicate_values` | Existing rows violate the requested unique constraint. |
| `unique_index_duplicate_values` | Existing rows violate the requested unique index, including its key collations. |
| `check_constraint_violated` | Existing rows violate the requested check expression. |
| `foreign_key_orphans` | Existing dependent rows have no matching principal key. |
| `table_rebuild_foreign_key_violation` | A retained foreign key already has an orphan in the relationship closure affected by a table rebuild. Repair the data before rebuilding. |
| `model_managed_unique_collision` | A model-managed target row would violate a live unique key. |
| `model_managed_dependency` | A model-managed delete would leave a dependent row. |

A check that references a column added earlier in the same SQLite structural
segment reports the ordinary `classified_prerequisite_missing` analysis on a
populated table. Materialize the column in an earlier migration so preflight
can evaluate the check against the resulting live rows.

## Stable unsupported reason codes

An unsupported preflight assessment retains the provider's bounded reason
instead of collapsing every case into one message. The current built-in
adapters emit these static reasons. A listed provider is the producer of that
code, not a claim that the feature is absent from every version of that engine.

| Code | Provider | Meaning |
| --- | --- | --- |
| `opaque_sql_expression` | All | Raw/provider-fragment SQL has no provable typed catalog equivalence. |
| `opaque_expression_rename_projection` | All | An earlier rename affected an opaque facet that cannot be safely rewritten. |
| `column_type_mapping` | All | The expected column has no supported relational type mapping. |
| `index_prefix_length` | All | Prefix-length keys are not supported by the selected provider/capability. |
| `index_prefix_required_for_key_limit` | MySQL/MariaDB | An unprefixed variable-width key exceeds the InnoDB limit. |
| `index_prefix_exceeds_target_column` | MySQL/MariaDB | A projected prefix exceeds the target column width. |
| `index_key_exceeds_physical_limit` | MySQL/MariaDB | The projected key exceeds the InnoDB physical limit. |
| `index_too_many_key_parts` | MySQL/MariaDB | The index exceeds the InnoDB limit of 16 key parts. |
| `index_storage_engine_unsupported` | MySQL/MariaDB | The target table does not use InnoDB. |
| `index_key_length_unverifiable` | MySQL/MariaDB | A missing expression, non-BTREE, text/blob, unknown-type, or otherwise unbounded index shape has no provable physical key width. |
| `index_replacement_data_blocked` | All | An accepted exact-name index drop is followed by a unique replacement whose live key values contain duplicates. Preflight preserves this evidence and blocks before executing the drop. |
| `index_name_reserved_primary` | MySQL/MariaDB | An ordinary index uses the provider-reserved primary-key name `PRIMARY`. |
| `primary_key_exceeds_physical_limit` | MySQL/MariaDB | The full primary key exceeds the target InnoDB byte limit. |
| `primary_key_too_many_columns` | MySQL/MariaDB | The primary key exceeds the InnoDB limit of 16 columns. |
| `primary_key_storage_engine_unsupported` | MySQL/MariaDB | The target table does not use InnoDB, so the primary-key feasibility contract cannot be applied. |
| `primary_key_length_unverifiable` | MySQL/MariaDB | The projected full primary-key width cannot be proved from the available table and column shape. |
| `unique_constraint_exceeds_physical_limit` | MySQL/MariaDB | The full unique constraint exceeds the target InnoDB byte limit. |
| `unique_constraint_too_many_columns` | MySQL/MariaDB | The unique constraint exceeds the InnoDB limit of 16 columns. |
| `unique_constraint_storage_engine_unsupported` | MySQL/MariaDB | The target table does not use InnoDB, so the unique-key feasibility contract cannot be applied. |
| `unique_constraint_length_unverifiable` | MySQL/MariaDB | The projected full unique-key width cannot be proved from the available table and column shape. |
| `unique_constraint_replacement_data_blocked` | MySQL/MariaDB | A same-name index or constraint replacement would encounter duplicate target keys after its accepted drop. |
| `schema_operations` | MySQL/MariaDB | A selected-database drop or PostgreSQL-style independent schema operation is not supported. |
| `database_qualifier_mismatch` | MySQL/MariaDB | An explicit object/database qualifier, including a foreign database drop, does not exactly equal the database selected by the active connection. |
| `schema_qualified_collation` | MySQL/MariaDB, SQLite | A column collation supplies a schema-qualified identity. |
| `schema_search_path_mismatch` | PostgreSQL | A queried/surviving unqualified owner or referenced relation resolves outside the effective current schema, or no current schema is available. Fresh analysis/runtime reject before protected work; creation-target and nonexecuting consuming-source absence retain their separate contracts. An earlier identity-changing ordered effect can defer the initial mutable mismatch for fresh runtime validation. Explicitly qualify intended references; a fallback or TEMP shadow is not a matching alias. |
| `literal_default_catalog_representation` | MySQL/MariaDB | The literal default cannot be represented and compared reliably through that catalog/profile. |
| `generated_column` | MySQL/MariaDB | The active profile lacks the requested stored/virtual generated-column capability. |
| `expression_default` | MySQL/MariaDB | The active profile lacks expression-default capability. |
| `check_constraint` | MySQL/MariaDB | The active profile lacks the required check-constraint capability. |
| `filtered_index` | MySQL/MariaDB | The active profile does not support a filtered index. |
| `functional_index` | MySQL/MariaDB | The active profile does not support expression index keys. |
| `index_null_order` | MySQL/MariaDB | Explicit index-key null ordering is not supported by the adapter. |
| `index_sort_order` | MySQL/MariaDB | Explicit ordering is requested for a HASH index. |
| `descending_index` | MySQL/MariaDB | The active profile lacks descending-index capability. |
| `included_columns` | MySQL/MariaDB | Included/non-key index columns are not supported by the adapter. |
| `nulls_not_distinct` | MySQL/MariaDB | A nulls-not-distinct index contract is not supported by the adapter. |
| `index_key_collation` | MySQL/MariaDB | An explicit per-key index collation is not supported by the adapter. |
| `operator_class` | MySQL/MariaDB | PostgreSQL-style index operator classes are not supported. |
| `virtual_generated_column` | PostgreSQL | The adapter rejects an explicitly virtual computed column. |
| `catalog_metadata_not_visible` | SQL Server | Catalog visibility cannot prove the target state under the current principal. |
| `dependency_catalog_permission` | SQL Server | Database VIEW DEFINITION and SELECT on sys.sql_expression_dependencies are not both proven. Restore the reviewed least-privilege access or retain the blocked operation; no rights are granted automatically. |
| `column_alter_write_permission` | SQL Server | An approved integer/text ALTER lacks effective table UPDATE permission. Authorize the intended row-rewriting DDL explicitly or retain the existing column; an exact matching NoOp needs no UPDATE grant. |
| `column_alter_read_permission` | SQL Server | A row-bearing text ALTER lacks effective table SELECT permission. Authorize the intended data proof explicitly; both analysis and runtime reject before binding, including an exact matching replay. |
| `column_widening_storage_unproven` | SQL Server | The conservative old-plus-target row bound or supported storage lineage is not proven. Do not infer feasibility from the target column width alone. |
| `column_nullability_data_unproven` | SQL Server | Required row SELECT access is not proven for a nullable-to-required alteration. No NULL absence certificate is inferred. |
| `check_row_data_unproven` | SQL Server | CHECK validation cannot read the required rows under the effective principal. Preserve the blocked operation until the reviewed row-read contract is available. |
| `check_column_type_unproven` | SQL Server | A predicate operand lacks the ordinary physical integer contract required for the populated-table CHECK allowlist. |
| `check_prerequisite_missing` | SQL Server | The CHECK table or one of its referenced columns is absent; do not bind the predicate or infer truth from missing metadata. |
| `default_schema_mismatch` | SQL Server | An unqualified safe operation is ambiguous because the caller's default schema is not `dbo`; specify a schema. |
| `identifier_collation_unproven` | SQL Server | Catalog identifier equality cannot be established under the active collation contract. |
| `table_unproven_facet` | SQL Server | A table facet has no bounded catalog-equivalence proof. |
| `provider_column_annotation` | SQL Server | An unrecognized provider column annotation cannot be preserved safely. |
| `column_unproven_facet` | SQL Server | A column facet cannot be represented in the bounded catalog comparison. |
| `default_expression_unproven` | SQL Server | A SQL default expression lacks a bounded equivalence proof. |
| `index_unproven_facet` | SQL Server | An index facet cannot be represented in the bounded catalog comparison. |
| `model_managed_store_type` | SQL Server | A model-managed column store type is not supported by the typed data contract. |
| `model_managed_value_mapping` | SQL Server | A model-managed value cannot be mapped to a typed SQL literal. |
| `stored_generated_column_add` | SQLite | SQLite cannot add a STORED generated column through `ALTER TABLE ADD COLUMN`. |
| `sqlite_version` | SQLite | The connected engine is older than the EF Core SQLite provider support floor. |
| `operation_kind` | SQLite | The adapter has no qualified contract for the requested operation kind. |
| `check_expression` | SQLite | A check expression cannot be parsed into the bounded SQLite expression contract. |
| `virtual_table` | SQLite | The target is a virtual table outside the ordinary table convergence contract. |
| `database_qualifier_mismatch` | SQLite | A qualifier identifies an attached database instead of `main`. |
| `schema_operations` | SQLite | Dropping a schema/database is outside the adapter contract. |
| `legacy_alter_table` | SQLite | `PRAGMA legacy_alter_table` is enabled, so a rename cannot prove that dependent SQL is rewritten. |
| `table_drop_foreign_key_dependency` | SQLite | An external incoming foreign key remains in the projected ordered state when the table drop is reached; its referential actions could mutate another table. |
| `table_comments` | SQLite | SQLite cannot preserve the requested table comment facet. |
| `column_comments` | SQLite | SQLite cannot preserve the requested column comment facet. |
| `row_version` | SQLite | SQLite has no database-generated row-version facet matching the definition. |
| `column_provider_annotation` | SQLite | The column carries an unmodeled provider annotation. |
| `index_provider_option` | SQLite | The index carries an unmodeled provider option. |
| `index_key_provider_option` | SQLite | An index key carries an unmodeled provider option. |
| `model_managed_unmodeled_dependency` | SQLite | A model-managed delete has a live dependency outside the target model contract. |
| `table_rebuild_model_missing` | SQLite | No terminal EF model table proves rebuild ownership. |
| `table_rebuild_unmanaged_column` | SQLite | The live table has a column outside the owned model. |
| `table_rebuild_unmanaged_index` | SQLite | The live table has an unmodeled, expression, or partial index. |
| `table_rebuild_unmanaged_primary_key` | SQLite | The live primary key is not represented by the model contract. |
| `table_rebuild_unmanaged_unique_constraint` | SQLite | A live unique constraint is not represented by the model contract. |
| `table_rebuild_unmanaged_check_constraint` | SQLite | A live check is not represented by the model contract. |
| `table_rebuild_unmanaged_foreign_key` | SQLite | A live foreign key is not represented by the model contract. |
| `table_rebuild_unmodeled_target_column` | SQLite | A target-model column is absent without an ordered add proof. |
| `table_rebuild_unmodeled_target_index` | SQLite | A target-model index is absent without an ordered add proof. |
| `table_rebuild_unmodeled_target_primary_key` | SQLite | The target primary key is absent without an ordered add proof. |
| `table_rebuild_unmodeled_target_unique_constraint` | SQLite | A target unique constraint is absent without an ordered add proof. |
| `table_rebuild_unmodeled_target_check_constraint` | SQLite | A target check is absent without an ordered add proof. |
| `table_rebuild_unmodeled_target_foreign_key` | SQLite | A target foreign key is absent without an ordered add proof. |
| `table_rebuild_column_drift` | SQLite | A live column has unowned physical-facet drift that a rebuild would normalize. |
| `table_rebuild_index_drift` | SQLite | A live index has unowned key, uniqueness, filter, or collation drift. |
| `table_rebuild_primary_key_drift` | SQLite | A live primary key has unowned name, order, direction, or collation drift. |
| `table_rebuild_unique_constraint_drift` | SQLite | A live unique constraint has unowned name or key-facet drift. |
| `table_rebuild_check_constraint_drift` | SQLite | A semantically matching live check has unowned physical-name drift. |
| `table_rebuild_foreign_key_drift` | SQLite | A semantically matching live foreign key has unowned physical-name drift. |
| `table_rebuild_provider_constraint_option` | SQLite | Live constraint SQL uses an option that the EF target model cannot prove and preserve. |
| `table_rebuild_trigger` | SQLite | A trigger owned outside the EF model would be lost by rebuild. |
| `table_rebuild_view` | SQLite | A view references the rebuilt table and has no safe recreation contract. |
| `strict_table_rebuild` | SQLite | Rebuilding a `STRICT` table is not qualified. |
| `without_rowid_table_rebuild` | SQLite | Rebuilding a `WITHOUT ROWID` table is not qualified. |

PostgreSQL also evaluates capabilities dynamically. A nulls-not-distinct index
before PostgreSQL 15, or ordering on an access method without `can_order`,
produces `classified_unsupported` rather than a new static reason above.

The provider catalog builders and their feature slices own the reasons:
[MySQL/MariaDB](../../src/Doka.EntityFrameworkCore.SafeMigrations.MySql/SqlGeneration/MySqlSafeMigrationCatalogSqlBuilder.cs)
[PostgreSQL](../../src/Doka.EntityFrameworkCore.SafeMigrations.PostgreSql/SqlGeneration/PostgreSqlSafeMigrationCatalogSqlBuilder.cs),
[SQLite](../../src/Doka.EntityFrameworkCore.SafeMigrations.Sqlite/Analysis/SqliteSafeMigrationProviderAnalyzer.cs),
and [SQL Server](../../src/Doka.EntityFrameworkCore.SafeMigrations.SqlServer/SqlGeneration/SqlServerSafeMigrationCatalogSqlBuilder.cs).
For an unknown reason, stop automated rollout, record the actual package/engine
versions, and investigate a documentation gap, version mismatch, or defect.
Do not assume that an undocumented string alone proves a new runtime contract.

## Diagnose index and constraint definition drift

The assessment code remains low-cardinality and therefore never embeds live
object names, widths, or SQL fragments. The protected assessment still carries
the expected table/index/constraint identity. Retrieve live candidates only in
the controlled deployment session and retain the result with the deployment
record; do not copy it into metric labels. A differently named object with the
same complete semantic definition is `Matching`; never drop or rename it merely
to align naming. An object with the expected name and a different definition is
authoritative drift and cannot be hidden by a second matching alias. A
`Different` result can also mean that a provider-required physical namespace is
occupied: PostgreSQL index, index-rename target, or primary/unique backing-index
relation names; MySQL CHECK or foreign-key symbols; or MariaDB foreign-key
symbols before 12.1. Inspect the owning object; do not drop it automatically
merely to free the name.

For `index_prefix_required_for_key_limit` or
`index_key_length_unverifiable`, inspect the live MySQL/MariaDB table and key
columns:

```sql
SELECT
    t.ENGINE,
    t.ROW_FORMAT,
    @@innodb_page_size AS innodb_page_size,
    c.COLUMN_NAME,
    c.DATA_TYPE,
    c.CHARACTER_MAXIMUM_LENGTH,
    c.CHARACTER_OCTET_LENGTH,
    c.CHARACTER_SET_NAME,
    c.NUMERIC_PRECISION,
    c.NUMERIC_SCALE,
    c.DATETIME_PRECISION
FROM INFORMATION_SCHEMA.TABLES AS t
JOIN INFORMATION_SCHEMA.COLUMNS AS c
    ON c.TABLE_SCHEMA = t.TABLE_SCHEMA
    AND c.TABLE_NAME = t.TABLE_NAME
WHERE t.TABLE_SCHEMA = DATABASE()
    AND t.TABLE_NAME = '<expected_table>'
    AND c.COLUMN_NAME IN ('<key_column_1>', '<key_column_2>')
ORDER BY c.ORDINAL_POSITION;
```

Compare those values with the generated `prefixLengths` argument and the
reviewed EF model. A zero entry means the complete key. Do not copy a prefix
from another installation: character set, row format, page size, and intended
uniqueness semantics are part of the decision.

If an expected index is reported `Different` while an equivalent differently
named index exists, inspect the object with the exact expected name first. Its
definition takes precedence. An equivalent alias, including an InnoDB foreign-
key support index, satisfies the ensure only when the expected name itself is
absent. Never rename or drop a candidate solely because it has the same keys.

To diagnose MySQL/MariaDB foreign-key definition drift, list each physical
candidate independently:

```sql
SELECT
    rc.CONSTRAINT_NAME,
    rc.UPDATE_RULE,
    rc.DELETE_RULE,
    kcu.ORDINAL_POSITION,
    kcu.COLUMN_NAME,
    kcu.REFERENCED_TABLE_SCHEMA,
    kcu.REFERENCED_TABLE_NAME,
    kcu.REFERENCED_COLUMN_NAME
FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS AS rc
JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS kcu
    ON kcu.CONSTRAINT_SCHEMA = rc.CONSTRAINT_SCHEMA
    AND kcu.TABLE_NAME = rc.TABLE_NAME
    AND kcu.CONSTRAINT_NAME = rc.CONSTRAINT_NAME
WHERE rc.CONSTRAINT_SCHEMA = DATABASE()
    AND rc.TABLE_NAME = '<expected_table>'
ORDER BY rc.CONSTRAINT_NAME, kcu.ORDINAL_POSITION;
```

For unique/check/index identity or facet drift, inspect the corresponding
catalog without copying live expressions into logs. MySQL exposes check
enforcement and index visibility; MariaDB exposes the table identity of a check
and whether an index is ignored:

```sql
-- MySQL
SELECT tc.TABLE_NAME, tc.CONSTRAINT_NAME, tc.CONSTRAINT_TYPE, tc.ENFORCED
FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS AS tc
WHERE tc.CONSTRAINT_SCHEMA = DATABASE()
    AND tc.TABLE_NAME = '<expected_table>';

SELECT s.INDEX_NAME, s.SEQ_IN_INDEX, s.COLUMN_NAME, s.NON_UNIQUE,
    s.INDEX_TYPE, s.SUB_PART, s.COLLATION, s.IS_VISIBLE
FROM INFORMATION_SCHEMA.STATISTICS AS s
WHERE s.TABLE_SCHEMA = DATABASE()
    AND s.TABLE_NAME = '<expected_table>'
ORDER BY s.INDEX_NAME, s.SEQ_IN_INDEX;
```

```sql
-- MariaDB
SELECT cc.TABLE_NAME, cc.CONSTRAINT_NAME, cc.CHECK_CLAUSE
FROM INFORMATION_SCHEMA.CHECK_CONSTRAINTS AS cc
WHERE cc.CONSTRAINT_SCHEMA = DATABASE()
    AND cc.TABLE_NAME = '<expected_table>';

SELECT s.INDEX_NAME, s.SEQ_IN_INDEX, s.COLUMN_NAME, s.NON_UNIQUE,
    s.INDEX_TYPE, s.SUB_PART, s.COLLATION, s.IGNORED
FROM INFORMATION_SCHEMA.STATISTICS AS s
WHERE s.TABLE_SCHEMA = DATABASE()
    AND s.TABLE_NAME = '<expected_table>'
ORDER BY s.INDEX_NAME, s.SEQ_IN_INDEX;
```

For PostgreSQL constraint identity or facet conflicts, query the catalog in the
expected schema:

```sql
SELECT
    c.conname,
    c.contype,
    c.convalidated,
    c.condeferrable,
    c.condeferred,
    c.conislocal,
    c.coninhcount,
    c.conparentid,
    pg_get_constraintdef(c.oid, true) AS definition
FROM pg_catalog.pg_constraint AS c
JOIN pg_catalog.pg_class AS t ON t.oid = c.conrelid
JOIN pg_catalog.pg_namespace AS n ON n.oid = t.relnamespace
WHERE n.nspname = '<expected_schema>'
    AND t.relname = '<expected_table>'
    AND c.contype IN ('p', 'u', 'c', 'f')
ORDER BY c.contype, c.conname;
```

For PostgreSQL index drift, retain health and ownership evidence together:

```sql
SELECT
    idx.relname,
    idx.relkind,
    i.indisvalid,
    i.indisready,
    i.indislive,
    parent.oid IS NOT NULL AS attached_to_parent,
    owner.conname AS owning_constraint,
    pg_get_indexdef(i.indexrelid) AS definition
FROM pg_catalog.pg_index AS i
JOIN pg_catalog.pg_class AS idx ON idx.oid = i.indexrelid
JOIN pg_catalog.pg_class AS tbl ON tbl.oid = i.indrelid
JOIN pg_catalog.pg_namespace AS n ON n.oid = idx.relnamespace
LEFT JOIN pg_catalog.pg_inherits AS parent ON parent.inhrelid = i.indexrelid
LEFT JOIN pg_catalog.pg_constraint AS owner
    ON owner.conindid = i.indexrelid
    AND owner.conrelid = i.indrelid
    AND owner.contype IN ('p', 'u', 'x')
WHERE n.nspname = '<expected_schema>'
    AND tbl.relname = '<expected_table>'
ORDER BY idx.relname;
```

Resolve definition drift explicitly. If the exact expected name is wrong,
repair or replace that object only after its dependencies and data integrity
have been independently verified. If only the physical name differs and every
modeled facet matches, retain the object: the ensure is already satisfied and
must remain a non-destructive no-op.

## Unexpected-object inventory codes

The following codes report additive live objects outside the supplied
canonical owned definitions:

- `unexpected_table`;
- `unexpected_column`;
- `unexpected_index`;
- `unexpected_primary_key`;
- `unexpected_unique_constraint`;
- `unexpected_check_constraint`;
- `unexpected_foreign_key`.

They are informational inventory and never authorize deletion, rename, or
semantic equivalence. Escalate only when an unexpected object conflicts with
the intended migration or violates organizational schema ownership.

## Telemetry failure codes

`safe_migrations.run.failure.count` uses the bounded failure-code vocabulary
below. See [observability](observability.md#measurement-boundary) for which
runner regions emit it; not every preflight rejection is a failure metric.

<a id="model_contract_mismatch"></a>
<a id="provider_command_failed"></a>
<a id="input_contract_invalid"></a>
<a id="runtime_contract_invalid"></a>
<a id="unexpected_failure"></a>

| Code | Source | Response |
| --- | --- | --- |
| `model_contract_mismatch` | Derived runtime model differs from canonical migration snapshot/fingerprint. | Stop before catalog analysis; move instance-specific mappings to a separate context or restore the canonical model. |
| `provider_command_failed` | Provider catalog or command returned a `DbException`. | Inspect protected provider error code, permissions, availability, lock state, and exact server version. |
| `input_contract_invalid` | A definition, option, enum, or identifier violated construction rules. | Correct migration source; do not retry unchanged. |
| `runtime_contract_invalid` | Adapter registration, provider identity, generated classifier boundary, or runtime invariant is invalid. | Stop; verify package graph and exactly one matching adapter registration. |
| `unexpected_failure` | Exception is outside the classified families. | Treat as a defect/incident, preserve evidence, and do not auto-retry until bounded. |

## Stop-the-line conditions

Always stop automated rollout for:

- any `Blocked` report;
- model or contract fingerprint mismatch;
- missing or conflicting provider adapter;
- postcondition failure;
- an existing NuGet package that differs from qualified release bytes;
- unknown provider state or failure code;
- evidence of destructive or unbounded data change.

Continue only after the underlying cause is fixed, preflight is repeated for
the same instance, and the reviewed deployment contract remains unchanged.
