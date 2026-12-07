namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Holds what the EF Core tools must scaffold for the tooling contexts of a database adapter.</summary>
internal static class ScaffoldedSourceExpectations
{
    private const string SafeMigrationsImport = "using Doka.EntityFrameworkCore.SafeMigrations;";

    private static readonly string[] s_plainDataCalls =
    [
        "migrationBuilder.InsertData(",
        "migrationBuilder.UpdateData(",
        "migrationBuilder.DeleteData(",
    ];

    /// <summary>Gets the rule for a migration of the Core ownership lineage.</summary>
    internal static ScaffoldedSourceExpectation CoreOwnershipMigration { get; } = new(
        ["table: \"ownership_core_roles\""],
        ["ownership_custom_profiles"]);

    /// <summary>Gets the rule for a migration of the custom ownership lineage.</summary>
    internal static ScaffoldedSourceExpectation CustomOwnershipMigration { get; } = new(
        ["ownership_custom_profiles"],
        ["table: \"ownership_core_roles\"", "name: \"ownership_core_roles\""]);

    /// <summary>Gets the rule for the model snapshot of the custom ownership lineage.</summary>
    internal static ScaffoldedSourceExpectation CustomOwnershipSnapshot { get; } = new(
        ["ownership_core_roles", "ExcludeFromMigrations"],
        []);

    /// <summary>Gets the rule for the table operations of the strict initial migration.</summary>
    internal static ScaffoldedSourceExpectation StrictInitialTables { get; } = new(
        [
            "migrationBuilder.CreateTableIfNotExists(",
            "migrationBuilder.CreateIndexIfNotExistsFromModel(",
            "migrationBuilder.DropTableIfExists(",
        ],
        ["migrationBuilder.CreateTable("]);

    /// <summary>Gets the rule for the discriminator metadata of a scaffolding snapshot.</summary>
    internal static ScaffoldedSourceExpectation DiscriminatorSnapshot { get; } = new(
        [
            "HasDiscriminator<int>(\"Discriminator\")",
            ".IsComplete(false)",
            ".HasValue(0)",
            ".HasValue(1)",
            "HasDiscriminator<string>(\"AttributedDiscriminator\")",
            ".HasValue(\"json-named\")",
            ".HasValue(\"contract-named\")",
            ".HasValue(\"Fallback\")",
        ],
        []);

    /// <summary>Gets the rule for a source scaffolded while the transition members were ignored.</summary>
    internal static ScaffoldedSourceExpectation IgnoredTransitionMembers { get; } = new(
        [],
        ["RequestMetadata", "RequestId", "scaffolding_transition_requests"]);

    /// <summary>Gets the rule for a data transition migration.</summary>
    internal static ScaffoldedSourceExpectation DataTransition { get; } = new(
        [
            "RequestMetadata",
            "RequestId",
            "scaffolding_transition_requests",
            "migrationBuilder.EnsureModelManagedDataFromModel(",
            "migrationBuilder.UpdateModelManagedDataFromModel(",
            "migrationBuilder.DeleteModelManagedDataFromModel(",
            "migrationBuilder.AddColumnIfNotExistsFromModel(",
            "migrationBuilder.DropColumnIfExists(",
            "migrationBuilder.RenameColumnIfExists(",
        ],
        s_plainDataCalls)
    {
        OnExactlyOneLine = [SafeMigrationsImport],
    };

    /// <summary>Gets the rule for the rollback of the legacy data transition.</summary>
    internal static ScaffoldedSourceExpectation LegacyRollbackRejection { get; } = new(
        ["throw new global::System.NotSupportedException("],
        []);

    /// <summary>Gets the rule for the convergence operations of the legacy initial migration.</summary>
    internal static ScaffoldedSourceExpectation LegacyInitialConvergence { get; } = new(
        [
            "migrationBuilder.ConvergeTableFromModel(",
            "policy: global::Doka.EntityFrameworkCore.SafeMigrations.SafeMigrationPolicy.RepairIfSafe",
            "migrationBuilder.CreateIndexIfNotExistsFromModel(",
            "throw new global::System.NotSupportedException(",
        ],

        // WHY: The prefix also covers DropTableIfExists; a legacy rollback must not drop a table in any form.
        ["migrationBuilder.DropTable"]);

    /// <summary>Returns the rule for the model content of an initial migration.</summary>
    /// <param name="mySql">Whether the adapter is the MySQL adapter; otherwise PostgreSQL.</param>
    /// <returns>The rule.</returns>
    internal static ScaffoldedSourceExpectation InitialModelContent(
        bool mySql
    ) => new(
        [
            "scaffolding_generated_nodes",
            "HasDescendants",
            "CASE WHEN",
            "ck_scaffolding_generated_bounds",
            "scaffolding_work_items",
            "Discriminator",
            "scaffolding_attributed_work_items",
            "AttributedDiscriminator",
            mySql
                ? "migrationBuilder.CreateCompositeIndexWithPrefixesIfNotExistsFromModel("
                : "migrationBuilder.CreateCompositeIndexIfNotExistsFromModel(",
            "migrationBuilder.EnsureModelManagedDataFromModel(",
            "migrationBuilder.AddForeignKeyIfNotExists(",
        ],
        ["migrationBuilder.AddForeignKey(", .. s_plainDataCalls]);

    /// <summary>Returns the rule for the form of an initial migration source.</summary>
    /// <param name="mySql">Whether the adapter is the MySQL adapter; otherwise PostgreSQL.</param>
    /// <returns>The rule.</returns>
    internal static ScaffoldedSourceExpectation InitialSourceForm(
        bool mySql
    ) => new(
        mySql
            ? [SafeMigrationsImport, "Doka:MySql:ValueGenerationStrategy", "MySqlValueGenerationStrategy.AutoIncrement"]
            :
            [
                SafeMigrationsImport,
                "Npgsql:ValueGenerationStrategy",
                "NpgsqlValueGenerationStrategy.IdentityByDefaultColumn",
            ],

        // WHY: An array creation with a type inference is what the analyzers of the repository reject, and
        // nullable syntax does not compile in a migration source, which EF Core emits with nullable disabled.
        ["new[] {", "object?["])
    {
        FileScopedNamespace = true,
    };

    /// <summary>Gets the rule for the current-database schema and the index prefixes of the MySQL adapter.</summary>
    internal static ScaffoldedSourceExpectation MySqlSchemaAndIndexPrefixes { get; } = new(
        ["migrationBuilder.EnsureSchemaExists(", "prefixLengths: [0, 64]"],

        // WHY: The index prefix annotation is consumed by the scaffolder; left on the operation it would be
        // applied a second time.
        ["migrationBuilder.EnsureSchema(", "Doka:MySql:IndexPrefixLength"]);
}
