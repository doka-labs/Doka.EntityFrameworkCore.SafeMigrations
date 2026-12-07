namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Reads whether a database holds exactly what the hand-written convergence migration creates.</summary>
internal static class MySqlConvergenceMigrationDatabaseVerifier
{
    /// <summary>Lists the facts of the migrated state a database does not show.</summary>
    /// <param name="connectionString">The database to read.</param>
    /// <param name="cancellationToken">Cancels the readback.</param>
    /// <returns>The names of the missing facts; empty when the database is in the migrated state.</returns>
    internal static async Task<IReadOnlyList<string>> FindViolationsAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        List<string> violations = [];

        if (!await HoldsAsync(
                connection,
                transaction: null,
                """
                SELECT IF(COUNT(*) = 1 AND MIN(`MigrationId`) = @migrationId, 1, 0)
                FROM `__ApplicationDbContextMigrationsHistory`;
                """,
                cancellationToken))
        {
            violations.Add("migration_history");
        }

        if (!await HoldsAsync(
                connection,
                transaction: null,
                """
                SELECT IF(
                    (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE()
                        AND table_name = 'pipeline_probe' AND column_name = 'Id' AND data_type = 'int'
                        AND is_nullable = 'NO') = 1
                    AND (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE()
                        AND table_name = 'pipeline_state' AND column_name = 'payload' AND data_type = 'varchar'
                        AND character_maximum_length = 80 AND is_nullable = 'NO') = 1, 1, 0);
                """,
                cancellationToken))
        {
            violations.Add("columns");
        }

        // WHY: The probe rows live in a transaction that is rolled back, so a readback leaves the database as
        // it found it and a replay sees the same state.
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (!await HoldsAsync(
                connection,
                transaction,
                """
                INSERT INTO `pipeline_probe` (`Id`) VALUES (1);
                INSERT INTO `pipeline_state` (`Id`, `payload`) VALUES (1, 'tooling');
                SELECT CONCAT(s.`Id`, ':', s.`payload`) = '1:tooling'
                FROM `pipeline_state` s JOIN `pipeline_probe` p ON p.`Id` = s.`Id`;
                """,
                cancellationToken))
        {
            violations.Add("stored_values");
        }

        await transaction.RollbackAsync(cancellationToken);

        return violations;
    }

    private static async Task<bool> HoldsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        _ = command.Parameters.AddWithValue("@migrationId", CoreConvergenceMigration.MigrationIdentifier);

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
}
