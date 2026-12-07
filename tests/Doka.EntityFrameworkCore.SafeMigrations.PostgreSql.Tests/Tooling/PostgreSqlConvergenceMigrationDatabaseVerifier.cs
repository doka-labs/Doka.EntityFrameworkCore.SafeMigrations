namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Reads whether a database holds exactly what the hand-written convergence migration creates.</summary>
internal static class PostgreSqlConvergenceMigrationDatabaseVerifier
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
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        List<string> violations = [];

        if (!await HoldsAsync(
                connection,
                transaction: null,
                $"""
                SELECT COUNT(*) = 1 AND MIN("MigrationId") = '{CoreConvergenceMigration.MigrationIdentifier}'
                FROM "__ApplicationDbContextMigrationsHistory";
                """,
                cancellationToken))
        {
            violations.Add("migration_history");
        }

        if (!await HoldsAsync(
                connection,
                transaction: null,
                """
                SELECT
                    (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = 'public'
                        AND table_name = 'pipeline_probe' AND column_name = 'Id' AND data_type = 'integer'
                        AND is_nullable = 'NO') = 1
                    AND (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = 'public'
                        AND table_name = 'pipeline_state' AND column_name = 'payload'
                        AND data_type = 'character varying' AND character_maximum_length = 80
                        AND is_nullable = 'NO') = 1;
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
                WITH probe AS (INSERT INTO pipeline_probe ("Id") VALUES (1) RETURNING "Id"),
                    state AS (INSERT INTO pipeline_state ("Id", payload) VALUES (1, 'tooling') RETURNING "Id", payload)
                SELECT s."Id"::text || ':' || s.payload = '1:tooling' FROM state s JOIN probe p ON p."Id" = s."Id";
                """,
                cancellationToken))
        {
            violations.Add("stored_values");
        }

        await transaction.RollbackAsync(cancellationToken);

        return violations;
    }

    private static async Task<bool> HoldsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        try
        {
            return await command.ExecuteScalarAsync(cancellationToken) is true;
        }
        catch (PostgresException)
        {
            // WHY: A missing table or column is the absence of the fact, the same as a wrong value.
            return false;
        }
    }
}
