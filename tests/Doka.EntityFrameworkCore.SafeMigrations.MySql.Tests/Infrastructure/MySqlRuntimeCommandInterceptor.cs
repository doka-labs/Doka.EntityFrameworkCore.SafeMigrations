namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Measures executed migration commands without retaining SQL or database connection information.</summary>
/// <remarks>
/// The benchmarks link this file alone to count commands. The tests also link the probe part, which implements
/// <see cref="InjectProbe" /> and adds the failure injection and the snapshot the benchmarks do not use.
/// </remarks>
internal sealed partial class MySqlRuntimeCommandInterceptor : DbCommandInterceptor
{
    private const string PreparedSetupStatement = "PREPARE doka_sm_statement FROM @doka_sm_sql;";

    private readonly Dictionary<string, CommandCategory> _categories = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    /// <summary>Gets the number of started commands across all observed categories.</summary>
    public long CommandCount { get; private set; }

    /// <summary>Gets the number of guarded bodies that started executing.</summary>
    public long GuardedBodyCount { get; private set; }

    /// <summary>Lets the test-owned probe alter a real command before it is counted.</summary>
    /// <param name="command">The dispatched command.</param>
    partial void InjectProbe(
        DbCommand command
    );

    /// <summary>Resets counters between initial application and history-only replay.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _categories.Clear();
            CommandCount = 0;
            GuardedBodyCount = 0;
        }
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        Started(command);

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result
    )
    {
        Started(command);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result,
        CancellationToken cancellationToken = default
    )
    {
        Completed(command, eventData.Duration, failed: false);

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public override int NonQueryExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result
    )
    {
        Completed(command, eventData.Duration, failed: false);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        Started(command);

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result
    )
    {
        Started(command);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default
    )
    {
        Completed(command, eventData.Duration, failed: false);

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public override DbDataReader ReaderExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result
    )
    {
        Completed(command, eventData.Duration, failed: false);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default
    )
    {
        Started(command);

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result
    )
    {
        Started(command);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<object?> ScalarExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        object? result,
        CancellationToken cancellationToken = default
    )
    {
        Completed(command, eventData.Duration, failed: false);

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public override object? ScalarExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        object? result
    )
    {
        Completed(command, eventData.Duration, failed: false);

        return result;
    }

    /// <inheritdoc />
    public override Task CommandFailedAsync(
        DbCommand command,
        CommandErrorEventData eventData,
        CancellationToken cancellationToken = default
    )
    {
        Completed(command, eventData.Duration, failed: true);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override void CommandFailed(
        DbCommand command,
        CommandErrorEventData eventData
    ) => Completed(command, eventData.Duration, failed: true);

    /// <inheritdoc />
    public override Task CommandCanceledAsync(
        DbCommand command,
        CommandEndEventData eventData,
        CancellationToken cancellationToken = default
    )
    {
        Completed(command, eventData.Duration, failed: true);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override void CommandCanceled(
        DbCommand command,
        CommandEndEventData eventData
    ) => Completed(command, eventData.Duration, failed: true);

    /// <summary>Counts a real command after giving a test-owned probe the chance to alter it.</summary>
    private void Started(
        DbCommand command
    )
    {
        InjectProbe(command);

        var category = ClassifyCore(command.CommandText);
        var bytes = Encoding.UTF8.GetByteCount(command.CommandText);

        lock (_gate)
        {
            var entry = GetCategory(category);
            entry.Started++;
            entry.PayloadBytes += bytes;
            entry.MaximumPayloadBytes = Math.Max(entry.MaximumPayloadBytes, bytes);
            CommandCount++;
            if (category == "guarded_body")
            {
                GuardedBodyCount++;
            }
        }
    }

    /// <summary>Records provider execution time for successful or aborted command executions.</summary>
    private void Completed(
        DbCommand command,
        TimeSpan duration,
        bool failed
    )
    {
        lock (_gate)
        {
            var entry = GetCategory(ClassifyCore(command.CommandText));
            entry.ElapsedMilliseconds += duration.TotalMilliseconds;
            if (failed)
            {
                entry.Failed++;
            }
            else
            {
                entry.Completed++;
            }
        }
    }

    /// <summary>Gets one of the small, fixed command categories without retaining command text.</summary>
    private CommandCategory GetCategory(
        string name
    )
    {
        if (!_categories.TryGetValue(name, out var category))
        {
            category = new CommandCategory();
            _categories.Add(name, category);
        }

        return category;
    }

    /// <summary>Identifies one dispatched command's purpose without retaining or decoding its SQL.</summary>
    /// <param name="sql">The emitted command text inspected only for fixed ownership markers.</param>
    /// <returns>A fixed category, including a shared category for mixed-purpose setup batches.</returns>
    private static string ClassifyCore(
        string sql
    )
    {
        var commandText = ReadRuntimeCommandText(sql);
        if (commandText.Contains("SET @doka_sm_post_ok", StringComparison.Ordinal))
        {
            return "guarded_body";
        }

        if (commandText.Contains("SET @doka_sm_state = NULL, @doka_sm_action = NULL", StringComparison.Ordinal))
        {
            return "guard_cleanup";
        }

        if (commandText.StartsWith("PREPARE doka_sm_statement FROM 'DO 0'", StringComparison.Ordinal))
        {
            return "prepared_cleanup";
        }

        if (commandText.Contains("doka_sm", StringComparison.Ordinal))
        {
            return ClassifySetup(commandText);
        }

        return "migration_infrastructure";
    }

    /// <summary>Ignores only the exact leading diagnostic marker without copying the measured SQL payload.</summary>
    /// <param name="sql">The actual dispatched command, potentially beginning with owned correlation metadata.</param>
    private static ReadOnlySpan<char> ReadRuntimeCommandText(
        string sql
    )
    {
        var commandText = sql
            .AsSpan()
            .TrimStart();

        if (!MySqlSafeMigrationRuntimeDiagnostic.TryReadMarker(sql, out _, out _))
        {
            return commandText;
        }

        // WHY: Arbitrary comment stripping could hide unknown command shapes;
        // the canonical decoder first validates the complete ordinal and correlation token.
        var markerEnd = commandText.IndexOf("*/", StringComparison.Ordinal) + 2;

        return commandText[markerEnd..]
            .TrimStart();
    }

    /// <summary>Attributes a mixed setup dispatch once rather than inventing per-statement durations.</summary>
    private static string ClassifySetup(
        ReadOnlySpan<char> sql
    )
    {
        string? category = null;
        if (sql.Contains("CREATE TEMPORARY TABLE `__doka_sm_assert`", StringComparison.Ordinal))
        {
            category = "assertion_setup";
        }

        if (sql.Contains("WHERE @doka_sm_action", StringComparison.Ordinal))
        {
            category = CombineSetupCategories(category, "decision_prepare");
        }

        var offset = 0;
        while (offset < sql.Length)
        {
            var assignmentOffset = sql[offset..]
                .IndexOf("SET @doka_sm_", StringComparison.Ordinal);

            if (assignmentOffset < 0)
            {
                break;
            }

            offset += assignmentOffset;

            // WHY: Owned dynamic SQL is hex-encoded. Inspect only emitted assignment markers;
            // PREPARE/EXECUTE/DEALLOCATE stay with their assignment's command-level measurement.
            category = CombineSetupCategories(category, ClassifySetupAssignment(sql[offset..]));
            offset += "SET @doka_sm_".Length;
        }

        if (category is not null)
        {
            return category;
        }

        return sql.StartsWith(PreparedSetupStatement, StringComparison.Ordinal)
            ? "decision_prepare"
            : "other_setup";
    }

    /// <summary>Recognizes the fixed assignment prefixes emitted by the owned operation handler.</summary>
    private static string ClassifySetupAssignment(
        ReadOnlySpan<char> sql
    )
    {
        if (sql.StartsWith("SET @doka_sm_prerequisite_ok =", StringComparison.Ordinal)
            || sql.StartsWith("SET @doka_sm_state = CASE WHEN COALESCE((", StringComparison.Ordinal)
            || sql.StartsWith("SET @doka_sm_state = CASE WHEN NOT @doka_sm_prerequisite_ok", StringComparison.Ordinal)
            || sql.StartsWith("SET @doka_sm_state = CASE WHEN @doka_sm_state IS NOT NULL", StringComparison.Ordinal))
        {
            return "prerequisite_qualification";
        }

        if (sql.StartsWith("SET @doka_sm_transition_eligible =", StringComparison.Ordinal)
            || sql.StartsWith("SET @doka_sm_data_probe_required =", StringComparison.Ordinal)
            || sql.StartsWith("SET @doka_sm_column_repair_eligible =", StringComparison.Ordinal)
            || sql.StartsWith("SET @doka_sm_sql = CASE WHEN @doka_sm_data_probe_required", StringComparison.Ordinal)
            || sql.StartsWith("SET @doka_sm_sql = CASE WHEN @doka_sm_state IS NULL THEN CASE", StringComparison.Ordinal)
            || sql.StartsWith(
                "SET @doka_sm_sql = CASE WHEN @doka_sm_state IS NULL THEN CONVERT(0x"
                + "53454C4543542043415345205748454E204E4F5420434F414C455343452828",
                StringComparison.Ordinal))
        {
            return "column_data_probe";
        }

        if (sql.StartsWith("SET @doka_sm_state =", StringComparison.Ordinal)
            || sql.StartsWith("SET @doka_sm_repair_ok =", StringComparison.Ordinal)
            || sql.StartsWith(
                "SET @doka_sm_sql = CASE WHEN @doka_sm_state IS NULL THEN CONVERT(0x" + "53454C4543542028",
                StringComparison.Ordinal))
        {
            return "state_classification_repair";
        }

        if (sql.StartsWith("SET @doka_sm_action =", StringComparison.Ordinal)
            || sql.StartsWith("SET @doka_sm_sql = CASE WHEN @doka_sm_action =", StringComparison.Ordinal))
        {
            return "decision_prepare";
        }

        return "other_setup";
    }

    /// <summary>Keeps a single aggregate category when concatenated setup crosses purpose boundaries.</summary>
    private static string CombineSetupCategories(
        string? current,
        string next
    ) => current is null || current == next
        ? next
        : "owned_setup_batch";

    /// <summary>Stores bounded aggregate counters for one command purpose.</summary>
    private sealed class CommandCategory
    {
        /// <summary>Gets or sets actual command dispatches.</summary>
        public long Started { get; set; }

        /// <summary>Gets or sets successfully completed commands.</summary>
        public long Completed { get; set; }

        /// <summary>Gets or sets failed or cancelled command executions.</summary>
        public long Failed { get; set; }

        /// <summary>Gets or sets the cumulative UTF-8 command payload.</summary>
        public long PayloadBytes { get; set; }

        /// <summary>Gets or sets the largest individual UTF-8 command payload.</summary>
        public int MaximumPayloadBytes { get; set; }

        /// <summary>Gets or sets cumulative EF-observed provider command duration.</summary>
        public double ElapsedMilliseconds { get; set; }
    }
}
