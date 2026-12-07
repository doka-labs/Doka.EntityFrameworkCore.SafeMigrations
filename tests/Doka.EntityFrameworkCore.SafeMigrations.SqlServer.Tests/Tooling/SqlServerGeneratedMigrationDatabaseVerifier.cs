namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Reads whether a database holds exactly what the scaffolded migration creates.</summary>
/// <remarks>
/// WHY: The migration history alone can look right after an incomplete or wrong migration. The readback goes
/// through the driver and plain catalog queries, and each fact is checked on its own, so an extra object
/// cannot stand in for a missing one.
/// </remarks>
internal static class SqlServerGeneratedMigrationDatabaseVerifier
{
    private const string CheckConstraint = "ck_scaffolding_generated_bounds";
    private const string Nodes = "OBJECT_ID(N'dbo.scaffolding_generated_nodes', N'U')";

    private static readonly (string Name, string Condition)[] s_facts =
    [
        (
            "seed_row",
            """
            (SELECT COUNT_BIG(*) FROM dbo.scaffolding_users
                WHERE Id = 1 AND Email = N'administrator@example.test' AND DisplayName = N'Administrator') = 1
            """),
        (
            "included_index",
            """
            (SELECT COUNT_BIG(*)
                FROM sys.indexes AS i
                JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                WHERE i.object_id = OBJECT_ID(N'dbo.scaffolding_users')
                    AND i.name = N'IX_scaffolding_users_Email' AND c.name = N'DisplayName'
                    AND ic.is_included_column = 1 AND i.is_unique = 1 AND i.is_disabled = 0) = 1
            """),
        (
            "generated_columns",
            $"""
            {Nodes} IS NOT NULL
            AND (SELECT COUNT_BIG(*) FROM sys.columns WHERE object_id = {Nodes}) = 4
            AND (SELECT COUNT_BIG(*) FROM sys.columns WHERE object_id = {Nodes}
                AND name = N'Id' AND system_type_id = TYPE_ID(N'int')
                AND is_nullable = 0 AND is_computed = 0) = 1
            AND (SELECT COUNT_BIG(*) FROM sys.columns WHERE object_id = {Nodes}
                AND name IN (N'LeftBound', N'RightBound') AND system_type_id = TYPE_ID(N'bigint')
                AND is_nullable = 0 AND is_computed = 0) = 2
            AND (SELECT COUNT_BIG(*) FROM sys.computed_columns WHERE object_id = {Nodes}
                AND name = N'HasDescendants' AND system_type_id = TYPE_ID(N'bit')
                AND is_persisted = 0 AND CHARINDEX(N'CASE', UPPER(definition)) > 0
                AND COLUMNPROPERTY(object_id, name, N'IsDeterministic') = 1) = 1
            """),
        (
            "computed_index",
            $"""
            (SELECT COUNT_BIG(*) FROM sys.indexes AS i
                WHERE i.object_id = {Nodes}
                    AND i.name = N'IX_scaffolding_generated_nodes_HasDescendants_LeftBound_RightBound'
                    AND i.type = 2 AND i.is_unique = 0 AND i.is_disabled = 0 AND i.has_filter = 0
                    AND (SELECT COUNT_BIG(*) FROM sys.index_columns AS k
                        WHERE k.object_id = i.object_id AND k.index_id = i.index_id AND k.key_ordinal > 0) = 3
                    AND EXISTS (SELECT 1 FROM sys.index_columns AS k
                        JOIN sys.columns AS c ON c.object_id = k.object_id AND c.column_id = k.column_id
                        WHERE k.object_id = i.object_id AND k.index_id = i.index_id
                            AND k.key_ordinal = 1 AND k.is_descending_key = 0 AND c.name = N'HasDescendants')
                    AND EXISTS (SELECT 1 FROM sys.index_columns AS k
                        JOIN sys.columns AS c ON c.object_id = k.object_id AND c.column_id = k.column_id
                        WHERE k.object_id = i.object_id AND k.index_id = i.index_id
                            AND k.key_ordinal = 2 AND k.is_descending_key = 0 AND c.name = N'LeftBound')
                    AND EXISTS (SELECT 1 FROM sys.index_columns AS k
                        JOIN sys.columns AS c ON c.object_id = k.object_id AND c.column_id = k.column_id
                        WHERE k.object_id = i.object_id AND k.index_id = i.index_id
                            AND k.key_ordinal = 3 AND k.is_descending_key = 0 AND c.name = N'RightBound')) = 1
            """),
        (
            "check_constraint",
            $"""
            (SELECT COUNT_BIG(*) FROM sys.check_constraints
                WHERE parent_object_id = {Nodes} AND name = N'ck_scaffolding_generated_bounds'
                    AND is_disabled = 0 AND is_not_trusted = 0) = 1
            """),
    ];

    /// <summary>Lists the facts of the migrated state a database does not show.</summary>
    /// <param name="connectionString">The database to read.</param>
    /// <param name="historyTable">The migration history table of the context.</param>
    /// <param name="migrationId">The identifier of the scaffolded migration.</param>
    /// <param name="cancellationToken">Cancels the readback.</param>
    /// <returns>The names of the missing facts; empty when the database is in the migrated state.</returns>
    internal static async Task<IReadOnlyList<string>> FindViolationsAsync(
        string connectionString,
        string historyTable,
        string migrationId,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        List<string> violations = [];
        var history = "dbo.[" + historyTable.Replace("]", "]]", StringComparison.Ordinal) + "]";

        if (!await HoldsAsync(
                connection,
                transaction: null,
                $"""
                (SELECT COUNT_BIG(*) FROM {history}) = 1
                AND (SELECT COUNT_BIG(*) FROM {history} WHERE MigrationId = @migrationId) = 1
                """,
                migrationId,
                cancellationToken))
        {
            violations.Add("migration_history");
        }

        foreach (var (name, condition) in s_facts)
        {
            if (!await HoldsAsync(connection, transaction: null, condition, migrationId, cancellationToken))
            {
                violations.Add(name);
            }
        }

        if (!await ComputesGeneratedValuesAsync(connection, migrationId, cancellationToken))
        {
            violations.Add("generated_values");
        }

        if (!await RejectsInvalidRowAsync(connection, cancellationToken))
        {
            violations.Add("check_enforcement");
        }

        return violations;
    }

    private static async Task<bool> HoldsAsync(
        SqlConnection connection,
        SqlTransaction? transaction,
        string condition,
        string migrationId,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT CASE WHEN {condition} THEN 1 ELSE 0 END;";
        _ = command.Parameters.AddWithValue("@migrationId", migrationId);

        try
        {
            return await command.ExecuteScalarAsync(cancellationToken) is 1;
        }
        catch (SqlException)
        {
            // WHY: A missing table or column is the absence of the fact, the same as a wrong value.
            return false;
        }
    }

    private static async Task<bool> ComputesGeneratedValuesAsync(
        SqlConnection connection,
        string migrationId,
        CancellationToken cancellationToken
    )
    {
        // WHY: The probe rows are synthetic and live in a transaction that is rolled back, so a readback
        // leaves the database as it found it and a replay sees the same state.
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            """
            INSERT INTO dbo.scaffolding_generated_nodes (Id, LeftBound, RightBound)
            VALUES (-2147483001, 10, 11), (-2147483002, 20, 24),
                (-2147483003, 9223372036854775806, 9223372036854775807);
            """;

        try
        {
            _ = await insert.ExecuteNonQueryAsync(cancellationToken);

            return await HoldsAsync(
                connection,
                transaction,
                """
                (SELECT COUNT_BIG(*) FROM dbo.scaffolding_generated_nodes
                    WHERE Id IN (-2147483001, -2147483003) AND HasDescendants = 0) = 2
                AND (SELECT COUNT_BIG(*) FROM dbo.scaffolding_generated_nodes
                    WHERE Id = -2147483002 AND HasDescendants = 1) = 1
                """,
                migrationId,
                cancellationToken);
        }
        catch (SqlException)
        {
            return false;
        }
        finally
        {
            await transaction.RollbackAsync(cancellationToken);
        }
    }

    private static async Task<bool> RejectsInvalidRowAsync(
        SqlConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            "INSERT INTO dbo.scaffolding_generated_nodes (Id, LeftBound, RightBound) VALUES (-2147483004, 30, 30);";

        try
        {
            _ = await insert.ExecuteNonQueryAsync(cancellationToken);

            return false;
        }
        catch (SqlException exception)
        {
            // WHY: Error 547 is a constraint conflict. Only that error naming this constraint shows that the
            // constraint rejected the row; any other failure would also keep the row out.
            return exception.Number == 547
                && exception.Message.Contains(CheckConstraint, StringComparison.Ordinal);
        }
        finally
        {
            await transaction.RollbackAsync(cancellationToken);
        }
    }
}
