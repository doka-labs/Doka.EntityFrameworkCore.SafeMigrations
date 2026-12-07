namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Reads whether a database holds exactly what the scaffolded initial migration creates.</summary>
/// <remarks>
/// WHY: The readback goes through the driver and plain catalog queries, independent of EF Core and of
/// SafeMigrations. Each fact is checked on its own, so one that holds cannot stand in for one that does not.
/// </remarks>
internal static class MySqlGeneratedMigrationDatabaseVerifier
{
    private const string CheckConstraint = "ck_scaffolding_generated_bounds";

    private static readonly (string Name, string Sql)[] s_facts =
    [
        (
            "migration_history",
            "SELECT IF(COUNT(*) = 1 AND MIN(`MigrationId`) = @migrationId, 1, 0) FROM `__EFMigrationsHistory`;"),
        (
            "seed_row",
            """
            SELECT COALESCE(GROUP_CONCAT(CONCAT(`Id`, ':', `TenantId`, ':', `Email`) ORDER BY `Id` SEPARATOR ','), '')
                = '1:7:administrator@example.test'
            FROM `scaffolding_users`;
            """),
        (
            "generated_column",
            """
            SELECT COUNT(*) FROM information_schema.columns
            WHERE table_schema = DATABASE() AND table_name = 'scaffolding_generated_nodes'
                AND column_name = 'HasDescendants' AND data_type = 'tinyint'
                AND LOWER(extra) LIKE '%virtual generated%' AND LOWER(generation_expression) LIKE '%case%';
            """),
        (
            "composite_index",
            """
            SELECT COUNT(*) FROM (
                SELECT index_name FROM information_schema.statistics
                WHERE table_schema = DATABASE() AND table_name = 'scaffolding_generated_nodes'
                    AND index_name = @indexName
                GROUP BY index_name
                HAVING COUNT(*) = 3 AND MIN(non_unique) = 1
                    AND GROUP_CONCAT(column_name ORDER BY seq_in_index SEPARATOR ',')
                        = 'HasDescendants,LeftBound,RightBound'
                    AND SUM(sub_part IS NOT NULL) = 0) exact_index;
            """),
        (
            "check_constraint",
            """
            SELECT COUNT(*) FROM information_schema.table_constraints
            WHERE constraint_schema = DATABASE() AND table_name = 'scaffolding_generated_nodes'
                AND constraint_name = 'ck_scaffolding_generated_bounds' AND constraint_type = 'CHECK';
            """),
        (
            "discriminator_columns",
            """
            SELECT IF(
                (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE()
                    AND table_name = 'scaffolding_work_items' AND column_name = 'Discriminator'
                    AND data_type = 'int') = 1
                AND (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE()
                    AND table_name = 'scaffolding_attributed_work_items'
                    AND column_name = 'AttributedDiscriminator' AND data_type = 'varchar') = 1, 1, 0);
            """),
        (
            "cyclic_foreign_keys",
            """
            SELECT IF(COUNT(*) = 2, 1, 0) FROM information_schema.referential_constraints
            WHERE constraint_schema = DATABASE()
                AND table_name IN ('scaffolding_cycle_left', 'scaffolding_cycle_right');
            """),
    ];

    /// <summary>Lists the facts of the migrated state a database does not show.</summary>
    /// <param name="connectionString">The database to read.</param>
    /// <param name="migrationId">The identifier of the scaffolded initial migration.</param>
    /// <param name="indexName">The name the migration gives the composite index of the generated-nodes table.</param>
    /// <param name="cancellationToken">Cancels the readback.</param>
    /// <returns>The names of the missing facts; empty when the database is in the migrated state.</returns>
    internal static async Task<IReadOnlyList<string>> FindViolationsAsync(
        string connectionString,
        string migrationId,
        string indexName,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        List<string> violations = [];

        foreach (var (name, sql) in s_facts)
        {
            if (!await HoldsAsync(connection, transaction: null, sql, migrationId, indexName, cancellationToken))
            {
                violations.Add(name);
            }
        }

        // WHY: The probe rows live in a transaction that is rolled back, so a readback leaves the database as
        // it found it and a replay sees the same state.
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (!await HoldsAsync(
                connection,
                transaction,
                """
                INSERT INTO `scaffolding_generated_nodes` (`Id`, `LeftBound`, `RightBound`)
                VALUES (100, 1, 2), (101, 1, 4), (102, 9223372036854775806, 9223372036854775807);
                SELECT GROUP_CONCAT(CONCAT(`Id`, ':', `HasDescendants`) ORDER BY `Id` SEPARATOR ',')
                    = '100:0,101:1,102:0'
                FROM `scaffolding_generated_nodes` WHERE `Id` IN (100, 101, 102);
                """,
                migrationId,
                indexName,
                cancellationToken))
        {
            violations.Add("generated_values");
        }

        if (!await RejectsInvalidRowAsync(connection, transaction, cancellationToken))
        {
            violations.Add("check_enforcement");
        }

        await transaction.RollbackAsync(cancellationToken);

        return violations;
    }

    private static async Task<bool> HoldsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        string migrationId,
        string indexName,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        _ = command.Parameters.AddWithValue("@migrationId", migrationId);
        _ = command.Parameters.AddWithValue("@indexName", indexName);

        try
        {
            return await command.ExecuteScalarAsync(cancellationToken) is { } value
                && value is not DBNull
                && Convert.ToInt64(value, CultureInfo.InvariantCulture) == 1;
        }
        catch (MySqlException)
        {
            // WHY: A missing table or column is the absence of the fact, the same as a wrong value.
            return false;
        }
    }

    private static async Task<bool> RejectsInvalidRowAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        CancellationToken cancellationToken
    )
    {
        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            "INSERT INTO `scaffolding_generated_nodes` (`Id`, `LeftBound`, `RightBound`) VALUES (103, 5, 5);";

        try
        {
            _ = await insert.ExecuteNonQueryAsync(cancellationToken);

            return false;
        }
        catch (MySqlException exception)
        {
            // WHY: Only a failure that names the constraint shows that the constraint rejected the row; any
            // other failure would also keep the row out.
            return exception.Message.Contains(CheckConstraint, StringComparison.Ordinal);
        }
    }
}
