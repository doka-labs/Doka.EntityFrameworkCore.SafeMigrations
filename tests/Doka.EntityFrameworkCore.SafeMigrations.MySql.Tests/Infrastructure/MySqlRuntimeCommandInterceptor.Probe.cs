namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

internal sealed partial class MySqlRuntimeCommandInterceptor
{
    private const string PreparedSetupGroup = PreparedSetupStatement
        + "EXECUTE doka_sm_statement;DEALLOCATE PREPARE doka_sm_statement;";

    private bool _injectCompactedPrepareGroup;
    private bool _injectDataProbeGroup;
    private bool _injectNullabilityProbeGroup;
    private string? _setupInjection;

    /// <summary>Gets whether the failure probe reached real acquired setup resources.</summary>
    public bool SetupWasInjected { get; private set; }

    /// <summary>Gets the real provider timeout on the command selected for the setup probe.</summary>
    public int? InjectedCommandTimeout { get; private set; }

    /// <summary>Gets whether injection targeted three prepared setup statements in one dispatched command.</summary>
    public bool CompactedPrepareGroupWasInjected { get; private set; }

    /// <summary>Gets whether injection reached the fused data probe instead of another prepared group.</summary>
    public bool DataProbePrepareGroupWasInjected { get; private set; }

    /// <summary>Gets whether injection reached the operation-local NULL-proof prepared group.</summary>
    public bool NullabilityProbePrepareGroupWasInjected { get; private set; }

    /// <summary>Gets the original grouped command size before adding the test-owned failure probe.</summary>
    public int? OriginalCompactedPrepareGroupPayloadBytes { get; private set; }

    /// <summary>Injects SQL once after assertion setup to probe failure cleanup on the actual migration path.</summary>
    /// <param name="sql">The test-owned failure or delay statement.</param>
    public void InjectFirstSetup(
        string sql
    )
    {
        _setupInjection = sql;
        _injectCompactedPrepareGroup = false;
        _injectDataProbeGroup = false;
        _injectNullabilityProbeGroup = false;
    }

    /// <summary>Injects SQL after acquired PREPARE within a real compacted setup command.</summary>
    /// <param name="sql">The test-owned failure or blocking statements followed by their sentinel.</param>
    public void InjectFirstCompactedPrepareGroup(
        string sql
    )
    {
        _setupInjection = sql;
        _injectCompactedPrepareGroup = true;
        _injectDataProbeGroup = false;
        _injectNullabilityProbeGroup = false;
    }

    /// <summary>Interrupts the fused data probe after PREPARE acquires its session resources.</summary>
    /// <param name="sql">The test-owned failure or blocking statements followed by their sentinel.</param>
    public void InjectFirstCompactedDataProbeGroup(
        string sql
    )
    {
        _setupInjection = sql;
        _injectCompactedPrepareGroup = true;
        _injectDataProbeGroup = true;
        _injectNullabilityProbeGroup = false;
    }

    /// <summary>Interrupts the NULL-proof group after its prepared statement is acquired.</summary>
    /// <param name="sql">The test-owned failure or blocking statements followed by their sentinel.</param>
    public void InjectFirstCompactedNullabilityProbeGroup(
        string sql
    )
    {
        _setupInjection = sql;
        _injectCompactedPrepareGroup = true;
        _injectDataProbeGroup = false;
        _injectNullabilityProbeGroup = true;
    }

    /// <summary>Returns a bounded aggregate snapshot for durable, non-sensitive performance evidence.</summary>
    /// <returns>The counters and durations grouped by command purpose.</returns>
    public object Snapshot()
    {
        lock (_gate)
        {
            return new
            {
                CommandCount,
                GuardedBodyCount,
                categories = _categories.ToDictionary(
                    static item => item.Key,
                    static item => new
                    {
                        item.Value.Started,
                        item.Value.Completed,
                        item.Value.Failed,
                        item.Value.PayloadBytes,
                        item.Value.MaximumPayloadBytes,
                        item.Value.ElapsedMilliseconds,
                    }),
            };
        }
    }

    /// <summary>Identifies one dispatched command's purpose without retaining or decoding its SQL.</summary>
    /// <param name="sql">The emitted command text inspected only for fixed ownership markers.</param>
    /// <returns>A fixed category, including a shared category for mixed-purpose setup batches.</returns>
    internal static string Classify(
        string sql
    ) => ClassifyCore(sql);

    /// <summary>Applies the one-shot acquired-resource probe when requested.</summary>
    /// <param name="command">The dispatched command.</param>
    partial void InjectProbe(
        DbCommand command
    )
    {
        if (_setupInjection is not null)
        {
            if (_injectCompactedPrepareGroup)
            {
                var assignmentPrefix = _injectNullabilityProbeGroup
                    ? "SET @doka_sm_column_repair_eligible ="
                    : _injectDataProbeGroup
                        ? "SET @doka_sm_sql = CASE WHEN @doka_sm_data_probe_required"
                        : "SET @doka_sm_sql =";

                var assignmentOffset = command.CommandText.IndexOf(assignmentPrefix, StringComparison.Ordinal);
                var offset = assignmentOffset < 0
                    ? -1
                    : command.CommandText.IndexOf(PreparedSetupGroup, assignmentOffset, StringComparison.Ordinal);

                if (offset >= 0)
                {
                    // WHY: The assignment and contiguous triple must share the actual dispatch;
                    // an isolated short PREPARE group cannot prove the fused large-command boundary.
                    OriginalCompactedPrepareGroupPayloadBytes = Encoding.UTF8.GetByteCount(command.CommandText);
                    command.CommandText = command.CommandText.Insert(
                        offset + PreparedSetupStatement.Length,
                        "\n" + _setupInjection + "\n");

                    CompactedPrepareGroupWasInjected = true;
                    DataProbePrepareGroupWasInjected = _injectDataProbeGroup;
                    NullabilityProbePrepareGroupWasInjected = _injectNullabilityProbeGroup;
                    CompleteSetupInjection(command);
                }
            }
            else if (ReadRuntimeCommandText(command.CommandText)
                .StartsWith("DROP TEMPORARY TABLE IF EXISTS `__doka_sm_assert`", StringComparison.Ordinal))
            {
                // WHY: Inject after real setup rather than suppress execution so acquired resources must be unwound.
                command.CommandText += "\n" + _setupInjection;
                CompleteSetupInjection(command);
            }
        }
    }

    /// <summary>Records one-shot probe consumption only when the selected real command is dispatched.</summary>
    private void CompleteSetupInjection(
        DbCommand command
    )
    {
        _setupInjection = null;
        SetupWasInjected = true;
        InjectedCommandTimeout = command.CommandTimeout;
    }
}
