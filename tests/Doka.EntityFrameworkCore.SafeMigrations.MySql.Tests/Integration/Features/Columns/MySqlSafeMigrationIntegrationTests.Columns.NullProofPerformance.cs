namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Exercises the ColumnsNullProofPerformance migration contracts in an independent class collection.</summary>
public sealed class MySqlColumnsNullProofPerformanceIntegrationTests : MySqlSafeMigrationIntegrationTests
{
    /// <summary>Uses the assembly-owned engine while retaining per-test database ownership.</summary>
    /// <param name="fixture">The initialized shared native engine.</param>
    public MySqlColumnsNullProofPerformanceIntegrationTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Measures real row reads for the former duplicate proof and the generated shared proof.</summary>
    /// <remarks>Handler reads, not wall time, guard the regression independently of CI hardware.</remarks>
    /// <param name="rowCount">The number of unindexed, non-NULL values that require a complete proof.</param>
    [Theory]
    [InlineData(1000)]
    [InlineData(10000)]
    public async Task RuntimeNullProof_SharedProofReducesExaminedRows(
        int rowCount
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        const string digits = """
            (SELECT 0 d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION
            ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION
            ALL SELECT 8 UNION ALL SELECT 9)
            """;

        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `null_read_rows` (`Id` int NOT NULL PRIMARY KEY, `Value` int
            NULL); INSERT INTO `null_read_rows` SELECT a.d + 10*b.d + 100*c.d + 1000*d.d,
            7 FROM {digits} a CROSS
            JOIN {digits} b CROSS
            JOIN {digits} c CROSS
            JOIN {digits} d LIMIT {rowCount.ToString(CultureInfo.InvariantCulture)};
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        await context.Database.OpenConnectionAsync(CancellationToken.None);
        var operation = new SafeMigrationOperation(
            new EnsureColumnIntent(
                "null_read_rows",
                new ExpectedColumnDefinition("Value", typeof(int), isNullable: false, storeType: "int")),
            SafeMigrationPolicy.RepairIfSafe);

        var command = Assert.Single(
            context
                .GetService<IMigrationsSqlGenerator>()
                .Generate([operation], context.Model));

        var payloads = DecodeNullProofMeasurementPayloads(command.CommandText);
        var proofSql = Assert.Single(
            payloads,
            sql => sql.EndsWith(
                "INTO @doka_sm_nullability_blocked",
                StringComparison.Ordinal));

        var stateSql = Assert.Single(
            payloads,
            sql => sql.StartsWith("SELECT (", StringComparison.Ordinal)
                && sql.EndsWith("INTO @doka_sm_state", StringComparison.Ordinal));

        const string repairPrefix = "SET @doka_sm_repair_ok = CASE WHEN @doka_sm_state = 'different'";
        var repairStart = command.CommandText.IndexOf(repairPrefix, StringComparison.Ordinal);
        var repairEnd = command.CommandText.IndexOf(';', repairStart);
        var repairSql = command.CommandText[repairStart..(repairEnd + 1)];

        const string eligibilityPrefix = "SET @doka_sm_column_repair_eligible = CASE WHEN @doka_sm_state IS NULL "
            + "THEN COALESCE((";

        const string eligibilitySuffix = "), FALSE) ELSE FALSE END, @doka_sm_nullability_blocked = FALSE;";
        var eligibilityStart = command.CommandText.IndexOf(eligibilityPrefix, StringComparison.Ordinal)
            + eligibilityPrefix.Length;

        var eligibilityEnd = command.CommandText.IndexOf(eligibilitySuffix, eligibilityStart, StringComparison.Ordinal);
        var eligibilitySql = command.CommandText[eligibilityStart..eligibilityEnd];

        const string statusPrefix = "SET @doka_sm_add_status = CASE WHEN @doka_sm_state IS NULL THEN (";
        var statusStart = command.CommandText.IndexOf(statusPrefix, StringComparison.Ordinal);
        Assert.True(statusStart >= 0);
        var statusEnd = command.CommandText.IndexOf(';', statusStart);
        Assert.True(statusEnd >= statusStart);
        var statusSql = command.CommandText[statusStart..(statusEnd + 1)];

        // WHY: Expand only the cache references in this generic fixture to retain
        // the former classification/repair double-read behavior. Both paths
        // use the same catalog SQL and unchanged table, excluding DDL rewrite I/O.
        var baselineSql = (stateSql + ";" + repairSql)
            .Replace(
                "@doka_sm_nullability_blocked",
                "EXISTS (SELECT 1 FROM `null_read_rows` WHERE `Value` IS NULL LIMIT 1)",
                StringComparison.Ordinal)
            .Replace("@doka_sm_column_repair_eligible", "(" + eligibilitySql + ")", StringComparison.Ordinal);

        var connection = context.Database.GetDbConnection();

        // Act
        // WHY: Both proof paths consume the protocol's real catalog status.
        // Resolve it outside each measured window rather than inventing an
        // ordinary status or charging catalog setup to only the shared path.
        await ExecuteNullProofMeasurementSqlAsync(
            connection,
            "SET @doka_sm_state = NULL;" + statusSql,
            cancellationToken: CancellationToken.None);

        var baselineStatus = await ContextScalarIntAsync(
            context,
            "SELECT @doka_sm_add_status = 'ordinary';",
            cancellationToken: CancellationToken.None);

        var before = await ReadNullProofHandlerReadsAsync(connection, cancellationToken: CancellationToken.None);
        await ExecuteNullProofMeasurementSqlAsync(connection, baselineSql, cancellationToken: CancellationToken.None);
        var baselineReads = await ReadNullProofHandlerReadsAsync(
                connection,
                cancellationToken: CancellationToken.None)
            - before;

        var baselineAccepted = await ContextScalarIntAsync(
            context,
            "SELECT @doka_sm_state = 'different' AND @doka_sm_repair_ok;",
            cancellationToken: CancellationToken.None);

        await ExecuteNullProofMeasurementSqlAsync(
            connection,
            "SET @doka_sm_state = NULL;" + statusSql,
            cancellationToken: CancellationToken.None);

        var sharedStatus = await ContextScalarIntAsync(
            context,
            "SELECT @doka_sm_add_status = 'ordinary';",
            cancellationToken: CancellationToken.None);

        before = await ReadNullProofHandlerReadsAsync(connection, cancellationToken: CancellationToken.None);
        await ExecuteNullProofMeasurementSqlAsync(
            connection,
            "SET @doka_sm_column_repair_eligible = (" + eligibilitySql + ");",
            cancellationToken: CancellationToken.None);

        await ExecuteNullProofMeasurementSqlAsync(connection, proofSql, cancellationToken: CancellationToken.None);
        await ExecuteNullProofMeasurementSqlAsync(connection, stateSql, cancellationToken: CancellationToken.None);
        await ExecuteNullProofMeasurementSqlAsync(connection, repairSql, cancellationToken: CancellationToken.None);
        var sharedReads = await ReadNullProofHandlerReadsAsync(
                connection,
                cancellationToken: CancellationToken.None)
            - before;

        Console.WriteLine(
            $"NULL-proof row-read evidence: rows={rowCount}, baseline={baselineReads}, shared={sharedReads}");

        // Assert
        Assert.Equal(1, baselineStatus);
        Assert.Equal(1, sharedStatus);
        Assert.Equal(1, baselineAccepted);
        Assert.True(baselineReads >= 2L * rowCount);
        Assert.True(sharedReads >= rowCount);

        // WHY: A few fewer catalog reads must not hide a second full data scan.
        // This compares engine work, not hardware-dependent elapsed time.
        Assert.True(sharedReads <= baselineReads * 3 / 4);
        Assert.Equal(
            1,
            await ContextScalarIntAsync(
                context,
                "SELECT @doka_sm_state = 'different' AND @doka_sm_repair_ok AND NOT @doka_sm_nullability_blocked;",
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            rowCount,
            await ContextScalarIntAsync(
                context,
                "SELECT COUNT(*) FROM `null_read_rows`;",
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            rowCount,
            await ContextScalarIntAsync(
                context,
                "SELECT COUNT(*) FROM `null_read_rows` WHERE `Value` = 7;",
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            1,
            await ContextScalarIntAsync(
                context,
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'null_read_rows'
                AND COLUMN_NAME = 'Value' AND IS_NULLABLE = 'YES';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Reads the selected session's full-scan counter without retaining SQL or connection details.</summary>
    /// <param name="connection">The caller-owned open session whose row-read counter is sampled.</param>
    /// <param name="cancellationToken">The caller's operation cancellation.</param>
    private static async Task<long> ReadNullProofHandlerReadsAsync(
        DbConnection connection,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var command = connection.CreateCommand();
        command.CommandText = "SHOW SESSION STATUS LIKE 'Handler_read_rnd_next';";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The engine did not return its session row-read counter.");
        }

        return long.Parse(reader.GetString(1), CultureInfo.InvariantCulture);
    }

    /// <summary>Executes only proof/classification statements against an already qualified synthetic table.</summary>
    /// <param name="connection">The caller-owned open session used for the measured proof statements.</param>
    /// <param name="sql">The trusted proof or classification SQL to execute within the measurement window.</param>
    /// <param name="cancellationToken">The caller's operation cancellation.</param>
    private static async Task ExecuteNullProofMeasurementSqlAsync(
        DbConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

public abstract partial class MySqlSafeMigrationIntegrationTests
{
    /// <summary>Decodes generated prepared statements for a byte-exact synthetic before/after comparison.</summary>
    protected static List<string> DecodeNullProofMeasurementPayloads(
        string sql
    )
    {
        const string prefix = "CONVERT(0x";
        const string suffix = " USING utf8mb4)";
        List<string> payloads = [];
        var offset = 0;
        while ((offset = sql.IndexOf(prefix, offset, StringComparison.Ordinal)) >= 0)
        {
            var start = offset + prefix.Length;
            var end = sql.IndexOf(suffix, start, StringComparison.Ordinal);
            if (end < 0)
            {
                throw new InvalidOperationException("The generated measurement SQL is unterminated.");
            }

            payloads.Add(Encoding.UTF8.GetString(Convert.FromHexString(sql.AsSpan(start, end - start))));
            offset = end + suffix.Length;
        }

        return payloads;
    }
}
