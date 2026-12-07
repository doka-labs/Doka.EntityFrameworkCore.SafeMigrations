namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Reads whether a database holds exactly what the scaffolded initial migration creates.</summary>
/// <remarks>
/// WHY: The readback goes through the driver and plain catalog queries, independent of EF Core and of
/// SafeMigrations. Each fact is checked on its own, so one that holds cannot stand in for one that does not.
/// </remarks>
internal static class PostgreSqlGeneratedMigrationDatabaseVerifier
{
    private const string CheckConstraint = "ck_scaffolding_generated_bounds";

    private static readonly (string Name, string Sql)[] s_facts =
    [
        (
            "migration_history",
            """
            SELECT COUNT(*) = 1 AND MIN("MigrationId") = @migrationId FROM "__EFMigrationsHistory";
            """),
        (
            "seed_row",
            """
            SELECT COALESCE(string_agg("Id"::text || ':' || "TenantId"::text || ':' || "Email", ',' ORDER BY "Id"), '')
                = '1:7:administrator@example.test'
            FROM scaffolding_users;
            """),
        (
            "generated_column",
            """
            SELECT COUNT(*) = 1 FROM pg_attribute a
            WHERE a.attrelid = 'scaffolding_generated_nodes'::regclass AND a.attname = 'HasDescendants'
                AND a.atttypid = 'boolean'::regtype AND a.attgenerated = 's'
                AND pg_get_expr(
                    (SELECT adbin FROM pg_attrdef WHERE adrelid = a.attrelid AND adnum = a.attnum),
                    a.attrelid) LIKE '%CASE%';
            """),
        (
            "composite_index",
            """
            SELECT COUNT(*) = 1 FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid
            WHERE i.indrelid = 'scaffolding_generated_nodes'::regclass AND c.relname = @indexName
                AND i.indisvalid AND i.indisready AND NOT i.indisunique AND i.indnatts = 3
                AND (SELECT string_agg(a.attname, ',' ORDER BY k.ordinality)
                    FROM unnest(i.indkey) WITH ORDINALITY k(attnum, ordinality)
                    JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = k.attnum)
                    = 'HasDescendants,LeftBound,RightBound';
            """),
        (
            "check_constraint",
            """
            SELECT COUNT(*) = 1 FROM pg_constraint
            WHERE conrelid = 'scaffolding_generated_nodes'::regclass
                AND conname = 'ck_scaffolding_generated_bounds' AND contype = 'c' AND convalidated;
            """),
        (
            "discriminator_columns",
            """
            SELECT
                (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = 'public'
                    AND table_name = 'scaffolding_work_items' AND column_name = 'Discriminator'
                    AND data_type = 'integer') = 1
                AND (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = 'public'
                    AND table_name = 'scaffolding_attributed_work_items'
                    AND column_name = 'AttributedDiscriminator' AND data_type = 'character varying') = 1;
            """),
        (
            "cyclic_foreign_keys",
            """
            SELECT COUNT(*) = 2 FROM pg_constraint
            WHERE contype = 'f'
                AND conrelid IN ('scaffolding_cycle_left'::regclass, 'scaffolding_cycle_right'::regclass);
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
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        List<string> violations = [];

        foreach (var (name, sql) in s_facts)
        {
            if (!await HoldsAsync(connection, sql, migrationId, indexName, cancellationToken))
            {
                violations.Add(name);
            }
        }

        if (!await ComputesGeneratedValuesAsync(connection, cancellationToken))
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
        NpgsqlConnection connection,
        string sql,
        string migrationId,
        string indexName,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        if (sql.Contains("@migrationId", StringComparison.Ordinal))
        {
            _ = command.Parameters.AddWithValue("migrationId", migrationId);
        }

        if (sql.Contains("@indexName", StringComparison.Ordinal))
        {
            _ = command.Parameters.AddWithValue("indexName", indexName);
        }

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

    private static async Task<bool> ComputesGeneratedValuesAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken
    )
    {
        // WHY: The probe rows live in a transaction that is rolled back, so a readback leaves the database as
        // it found it and a replay sees the same state.
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            """
            INSERT INTO scaffolding_generated_nodes ("Id", "LeftBound", "RightBound")
            VALUES (100, 1, 2), (101, 1, 4), (102, 9223372036854775806, 9223372036854775807);
            """;

        await using var read = connection.CreateCommand();
        read.Transaction = transaction;
        read.CommandText =
            """
            SELECT string_agg("Id"::text || ':' || "HasDescendants"::integer::text, ',' ORDER BY "Id")
                = '100:0,101:1,102:0'
            FROM scaffolding_generated_nodes WHERE "Id" IN (100, 101, 102);
            """;

        try
        {
            _ = await insert.ExecuteNonQueryAsync(cancellationToken);

            return await read.ExecuteScalarAsync(cancellationToken) is true;
        }
        catch (PostgresException)
        {
            return false;
        }
        finally
        {
            await transaction.RollbackAsync(cancellationToken);
        }
    }

    private static async Task<bool> RejectsInvalidRowAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            """INSERT INTO scaffolding_generated_nodes ("Id", "LeftBound", "RightBound") VALUES (103, 5, 5);""";

        try
        {
            _ = await insert.ExecuteNonQueryAsync(cancellationToken);

            return false;
        }
        catch (PostgresException exception)
        {
            // WHY: Only a failure of this constraint shows that the constraint rejected the row; any other
            // failure would also keep the row out.
            return exception.ConstraintName == CheckConstraint;
        }
        finally
        {
            await transaction.RollbackAsync(cancellationToken);
        }
    }
}
