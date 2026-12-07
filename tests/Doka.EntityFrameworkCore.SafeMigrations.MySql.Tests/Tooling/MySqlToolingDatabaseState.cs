namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Reads the state the tooling scenarios leave in a database, through the driver.</summary>
internal static class MySqlToolingDatabaseState
{
    /// <summary>The rows and history counts after both ownership lineages reached their target state.</summary>
    internal const string OwnershipTarget = "1:owner,3:auditor|10:1:premium,12:3:audit|2|2";

    /// <summary>The state after the custom lineage was rolled back and the Core lineage stayed.</summary>
    internal const string OwnershipCoreOnly = "2|2|0|0";

    /// <summary>The rows of the data transition before the transition.</summary>
    internal const string TransitionSource = "1:administrator@example.test,2:member@example.test|0:0:0:0";

    /// <summary>The rows of the data transition after the transition.</summary>
    internal const string TransitionTarget = "1:owner@example.test,3:auditor@example.test|1:1:1:1";

    /// <summary>Reads the rows and the history counts of both ownership lineages.</summary>
    /// <param name="connectionString">The database to read.</param>
    /// <param name="cancellationToken">Cancels the readback.</param>
    /// <returns>Core rows, custom rows, Core history count and custom history count, separated by bars.</returns>
    internal static Task<string> ReadOwnershipAsync(
        string connectionString,
        CancellationToken cancellationToken
    ) => ReadAsync(
        connectionString,
        """
        SELECT CONCAT_WS('|',
            (SELECT COALESCE(GROUP_CONCAT(CONCAT(`Id`, ':', `Name`) ORDER BY `Id` SEPARATOR ','), '')
                FROM `ownership_core_roles`),
            (SELECT COALESCE(GROUP_CONCAT(CONCAT(`Id`, ':', `CoreRoleId`, ':', `Name`) ORDER BY `Id` SEPARATOR ','), '')
                FROM `ownership_custom_profiles`),
            (SELECT COUNT(*) FROM `__SafeMigrationsCoreHistory`),
            (SELECT COUNT(*) FROM `__SafeMigrationsCustomHistory`));
        """,
        cancellationToken);

    /// <summary>Reads what a rollback of the custom lineage must leave behind.</summary>
    /// <param name="connectionString">The database to read.</param>
    /// <param name="cancellationToken">Cancels the readback.</param>
    /// <returns>
    /// Core row count, Core history count, custom history count and whether the custom table exists, separated
    /// by bars.
    /// </returns>
    internal static Task<string> ReadOwnershipAfterCustomRollbackAsync(
        string connectionString,
        CancellationToken cancellationToken
    ) => ReadAsync(
        connectionString,
        """
        SELECT CONCAT_WS('|',
            (SELECT COUNT(*) FROM `ownership_core_roles`),
            (SELECT COUNT(*) FROM `__SafeMigrationsCoreHistory`),
            (SELECT COUNT(*) FROM `__SafeMigrationsCustomHistory`),
            (SELECT COUNT(*) FROM information_schema.tables
                WHERE table_schema = DATABASE() AND table_name = 'ownership_custom_profiles'));
        """,
        cancellationToken);

    /// <summary>Reads the rows and the mapped members of the data transition model.</summary>
    /// <param name="connectionString">The database to read.</param>
    /// <param name="cancellationToken">Cancels the readback.</param>
    /// <returns>
    /// The user rows, then whether the request table, the two request columns and the foreign key exist.
    /// </returns>
    internal static Task<string> ReadTransitionAsync(
        string connectionString,
        CancellationToken cancellationToken
    ) => ReadAsync(
        connectionString,
        """
        SELECT CONCAT(
            (SELECT COALESCE(GROUP_CONCAT(CONCAT(`id`, ':', `email`) ORDER BY `id` SEPARATOR ','), '')
                FROM `scaffolding_transition_users`),
            '|',
            EXISTS (SELECT 1 FROM information_schema.tables
                WHERE table_schema = DATABASE() AND table_name = 'scaffolding_transition_requests'),
            ':',
            EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = DATABASE()
                AND table_name = 'scaffolding_transition_users' AND column_name = 'RequestMetadata'),
            ':',
            EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = DATABASE()
                AND table_name = 'scaffolding_transition_users' AND column_name = 'RequestId'),
            ':',
            EXISTS (SELECT 1 FROM information_schema.key_column_usage WHERE constraint_schema = DATABASE()
                AND table_name = 'scaffolding_transition_users'
                AND referenced_table_name = 'scaffolding_transition_requests'));
        """,
        cancellationToken);

    private static async Task<string> ReadAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        return Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture)
            ?? "<null>";
    }
}
