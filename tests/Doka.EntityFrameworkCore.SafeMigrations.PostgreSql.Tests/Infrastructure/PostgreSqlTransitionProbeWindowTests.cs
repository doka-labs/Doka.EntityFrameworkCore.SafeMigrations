namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Preserves ordered narrowing eligibility while building only bounded transition SQL windows.</summary>
public sealed class PostgreSqlTransitionProbeWindowTests
{
    /// <summary>Reset clears every observation only after the prior probe resources have been disposed.</summary>
    /// <param name="native">Whether the deterministic transport uses native batching.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResetCaptures_ClearsSubmissionsBatchesAndAllDisposalCounters(
        bool native
    )
    {
        // Arrange
        await using var context = OfflineContext();
        await using var connection = new CatalogStatementTestConnection(native, EligibilityRows);
        var operations = Operations(33);
        _ = await ResolveAsync(
            Analyzer(context),
            connection,
            operations,
            new SafeMigrationObservedState?[33],
            CancellationToken.None);

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT 0, TRUE, FALSE;";
            await using var reader = await command.ExecuteReaderAsync(CancellationToken.None);
            _ = await reader.ReadAsync(CancellationToken.None);
        }

        await using (await connection.BeginTransactionAsync(CancellationToken.None)) { }

        var before = (
            Commands: connection.CommandsDisposed,
            Batches: connection.BatchesDisposed,
            Readers: connection.ReadersDisposed,
            Transactions: connection.TransactionsDisposed);

        var hadSubmissions = connection.Submissions.Count > 0;
        var hadBatches = connection.BatchCounts.Count > 0;

        // Act
        connection.ResetCaptures();
        connection.ResetCaptures();

        // Assert
        Assert.True(hadSubmissions);
        Assert.Equal(native, hadBatches);
        Assert.True(before.Commands > 0);
        Assert.Equal(native, before.Batches > 0);
        Assert.True(before.Readers > 0);
        Assert.Equal(1, before.Transactions);
        Assert.Empty(connection.Submissions);
        Assert.Empty(connection.BatchCounts);
        Assert.Equal(0, connection.CommandsDisposed);
        Assert.Equal(0, connection.BatchesDisposed);
        Assert.Equal(0, connection.ReadersDisposed);
        Assert.Equal(0, connection.TransactionsDisposed);
        Assert.Equal(ConnectionState.Open, connection.State);
    }

    /// <summary>Reset makes replay observations invocation-local without changing SQL, results or transport.</summary>
    /// <param name="native">Whether the deterministic transport uses native batching.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResetCaptures_ReplayRetainsExactOutputWithoutAccumulatingObservations(
        bool native
    )
    {
        // Arrange
        await using var context = OfflineContext();
        var analyzer = Analyzer(context);
        var operations = Operations(33);
        var states = new SafeMigrationObservedState?[33];
        await using var connection = new CatalogStatementTestConnection(native, EligibilityRows);
        var first = await ResolveAsync(analyzer, connection, operations, states, CancellationToken.None);
        var sql = connection
            .Submissions
            .Select(static submission => submission.Sql)
            .ToArray();

        var batches = connection.BatchCounts.ToArray();
        var disposals = (connection.CommandsDisposed, connection.BatchesDisposed, connection.ReadersDisposed);

        // Act
        connection.ResetCaptures();
        var replay = await ResolveAsync(analyzer, connection, operations, states, CancellationToken.None);

        // Assert
        Assert.Equal(sql, connection.Submissions.Select(static submission => submission.Sql));
        Assert.Equal(batches, connection.BatchCounts);
        Assert.Equal(disposals, (connection.CommandsDisposed, connection.BatchesDisposed, connection.ReadersDisposed));
        Assert.Equal(first.Length, replay.Length);
        for (var ordinal = 0; ordinal < first.Length; ordinal++)
        {
            Assert.Equal(first.GetValue(ordinal), replay.GetValue(ordinal));
        }

        Assert.Equal(0, connection.TransactionsDisposed);
        Assert.Equal(ConnectionState.Open, connection.State);
    }

    /// <summary>Each bounded statement preserves the original eligibility SQL and operation ordinals.</summary>
    /// <param name="count">The candidate count surrounding the transport boundary.</param>
    /// <param name="native">Whether the deterministic connection provides native batching.</param>
    [Theory]
    [InlineData(31, true)]
    [InlineData(31, false)]
    [InlineData(32, true)]
    [InlineData(32, false)]
    [InlineData(33, true)]
    [InlineData(33, false)]
    [InlineData(511, true)]
    [InlineData(511, false)]
    [InlineData(512, true)]
    [InlineData(512, false)]
    [InlineData(513, true)]
    [InlineData(513, false)]
    [InlineData(4097, true)]
    [InlineData(4097, false)]
    public async Task EligibilityWindows_PreserveMaterializedSqlAndExactResults(
        int count,
        bool native
    )
    {
        // Arrange
        await using var context = OfflineContext();
        var analyzer = Analyzer(context);
        var builder = new PostgreSqlSafeMigrationCatalogSqlBuilder(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        var operations = Operations(count);
        var expected = operations
            .Chunk(SafeMigrationCatalogQueryLimits.MaximumOperationsPerStatement)
            .Select((chunk, window) => string.Join(
                    SafeMigrationCatalogQueryLimits.Separator,
                    chunk.Select((operation, index) => EligibilitySql(
                        builder,
                        operation,
                        window * SafeMigrationCatalogQueryLimits.MaximumOperationsPerStatement + index)))
                + SafeMigrationCatalogQueryLimits.Trailer)
            .ToArray();

        await using var connection = new CatalogStatementTestConnection(native, EligibilityRows);

        // Act
        var result = await ResolveAsync(
            analyzer,
            connection,
            operations,
            new SafeMigrationObservedState?[count],
            CancellationToken.None);

        // Assert
        Assert.Equal(expected, connection.Submissions.Select(static submission => submission.Sql));
        Assert.Equal(count, result.Length);
        for (var ordinal = 0; ordinal < count; ordinal++)
        {
            Assert.Equal(ordinal % 3 != 0, Fact(result.GetValue(ordinal), "IsTransitionEligible"));
            Assert.False(Fact(result.GetValue(ordinal), "IsRequired"));
            Assert.False(Fact(result.GetValue(ordinal), "IsBlocked"));
        }

        Assert.All(
            connection.Submissions,
            static submission =>
            {
                Assert.Equal(71, submission.Timeout);
                Assert.Empty(submission.Parameters);
                Assert.InRange(
                    Encoding.UTF8.GetByteCount(submission.Sql),
                    1,
                    SafeMigrationCatalogQueryLimits.MaximumUtf8PayloadBytes);
            });

        Assert.Equal(
            native
                ? (expected.Length + 7) / 8
                : expected.Length,
            connection.ReadersDisposed);

        Assert.Equal(ConnectionState.Open, connection.State);
    }

    /// <summary>Deduplication reuses exact contracts without losing skipped or repeated ordinal slots.</summary>
    [Fact]
    public async Task EligibilityWindows_KeepDeduplicatedAndShortCircuitedSlotsDistinct()
    {
        // Arrange
        await using var context = OfflineContext();
        var operations = Operations(514);
        operations[512] = operations[1];
        operations[513] = operations[2];
        var states = new SafeMigrationObservedState?[operations.Length];
        states[0] = SafeMigrationObservedState.PrerequisiteMissing;
        states[511] = SafeMigrationObservedState.Unsupported;
        await using var connection = new CatalogStatementTestConnection(true, EligibilityRows);

        // Act
        var result = await ResolveAsync(Analyzer(context), connection, operations, states, CancellationToken.None);

        // Assert
        Assert.Null(result.GetValue(0));
        Assert.Null(result.GetValue(511));
        Assert.Equal(result.GetValue(1), result.GetValue(512));
        Assert.Equal(result.GetValue(2), result.GetValue(513));
        Assert.Equal(16, connection.Submissions.Count);
        var ordinals = connection
            .Submissions
            .SelectMany(static submission => Ordinals(submission.Sql))
            .ToArray();

        Assert.Equal(Enumerable.Range(1, 510), ordinals);
        Assert.DoesNotContain(512, ordinals);
        Assert.DoesNotContain(513, ordinals);
    }

    /// <summary>Shared row facts never replace distinct physical source-contract eligibility.</summary>
    /// <param name="native">Whether the connection transports both phases in native batches.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EligibilityWindows_RowFactsKeepIndependentSourceContracts(
        bool native
    )
    {
        // Arrange
        await using var context = OfflineContext();
        var first = new SafeMigrationOperation(
            new AlterColumnIntent(
                "window_rows",
                new ExpectedColumnDefinition("alpha", typeof(string), true, "character varying(40)"),
                new ExpectedColumnDefinition("alpha", typeof(string), true, "character varying(80)")),
            SafeMigrationPolicy.RepairIfSafe);

        var otherSource = new SafeMigrationOperation(
            new AlterColumnIntent(
                "window_rows",
                new ExpectedColumnDefinition("alpha", typeof(string), true, "character varying(40)"),
                new ExpectedColumnDefinition("alpha", typeof(string), true, "character varying(60)")),
            SafeMigrationPolicy.RepairIfSafe);

        var otherColumn = new SafeMigrationOperation(
            new AlterColumnIntent(
                "window_rows",
                new ExpectedColumnDefinition("beta", typeof(string), true, "character varying(10)"),
                new ExpectedColumnDefinition("beta", typeof(string), true, "character varying(80)")),
            SafeMigrationPolicy.RepairIfSafe);

        SafeMigrationOperation[] operations = [first, otherSource, otherColumn, first];
        await using var connection = new CatalogStatementTestConnection(
            native,
            (sql, parameters) =>
            {
                if (sql.StartsWith("SELECT COALESCE(bool_or(", StringComparison.Ordinal))
                {
                    var facts = new DataTable();
                    facts.Columns.Add("alpha", typeof(bool));
                    facts.Columns.Add("beta", typeof(bool));
                    facts.Rows.Add(true, false);

                    return facts;
                }

                var rows = EligibilityRows(sql, parameters);
                foreach (DataRow row in rows.Rows)
                {
                    row[1] = (int)row[0] != 1;
                    row[2] = true;
                }

                return rows;
            });

        // Act
        var result = await ResolveAsync(
            Analyzer(context),
            connection,
            operations,
            new SafeMigrationObservedState?[operations.Length],
            CancellationToken.None);

        // Assert
        Assert.True(Fact(result.GetValue(0), "IsTransitionEligible"));
        Assert.True(Fact(result.GetValue(0), "IsRequired"));
        Assert.True(Fact(result.GetValue(0), "IsBlocked"));
        Assert.False(Fact(result.GetValue(1), "IsTransitionEligible"));
        Assert.False(Fact(result.GetValue(1), "IsRequired"));
        Assert.False(Fact(result.GetValue(1), "IsBlocked"));
        Assert.True(Fact(result.GetValue(2), "IsTransitionEligible"));
        Assert.True(Fact(result.GetValue(2), "IsRequired"));
        Assert.False(Fact(result.GetValue(2), "IsBlocked"));
        Assert.Equal(result.GetValue(0), result.GetValue(3));
        Assert.Equal(2, connection.Submissions.Count);
        Assert.Equal(
            "SELECT COALESCE(bool_or(alpha IS NOT NULL AND char_length(alpha) > 40), FALSE), "
            + "COALESCE(bool_or(beta IS NOT NULL AND char_length(beta) > 10), FALSE) FROM window_rows;",
            connection.Submissions[1].Sql);
    }

    /// <summary>A corrupt eligibility window cannot assign a physical proof to the wrong operation.</summary>
    /// <param name="fault">The injected ordinal or result-cardinality fault.</param>
    /// <param name="native">Whether the deterministic connection uses native transport.</param>
    /// <param name="capture">Whether diagnostic observations are retained.</param>
    [Theory]
    [InlineData("ordinal", true, true)]
    [InlineData("ordinal", false, true)]
    [InlineData("missing", true, true)]
    [InlineData("missing", false, true)]
    [InlineData("extra", true, true)]
    [InlineData("extra", false, true)]
    [InlineData("ordinal", true, false)]
    [InlineData("ordinal", false, false)]
    [InlineData("missing", true, false)]
    [InlineData("missing", false, false)]
    [InlineData("extra", true, false)]
    [InlineData("extra", false, false)]
    public async Task EligibilityWindows_RejectUnownedOrIncompleteRows(
        string fault,
        bool native,
        bool capture
    )
    {
        // Arrange
        await using var context = OfflineContext();
        await using var connection = new CatalogStatementTestConnection(
            native,
            (sql, parameters) =>
            {
                var rows = EligibilityRows(sql, parameters);
                if (fault == "ordinal")
                {
                    rows
                        .Rows[0][0] = -1;
                }
                else if (fault == "missing")
                {
                    rows.Rows.RemoveAt(rows.Rows.Count - 1);
                }
                else
                {
                    rows.Rows.Add(999, true, false);
                }

                return rows;
            }) { CaptureObservations = capture };

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(
            Analyzer(context),
            connection,
            Operations(513),
            new SafeMigrationObservedState?[513],
            CancellationToken.None));

        // Assert
        Assert.Equal(
            capture
                ? 1
                : 0,
            connection.ReadersDisposed);

        Assert.Equal(
            native && capture
                ? 1
                : 0,
            connection.BatchesDisposed);

        Assert.Equal(ConnectionState.Open, connection.State);
    }

    /// <summary>Cancellation within a window rejects the entire phase rather than returning partial evidence.</summary>
    /// <param name="native">Whether the deterministic connection uses native transport.</param>
    /// <param name="capture">Whether diagnostic observations are retained.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task EligibilityWindows_CancellationDisposesTransportWithoutPartialEvidence(
        bool native,
        bool capture
    )
    {
        // Arrange
        await using var context = OfflineContext();
        using var cancellation = new CancellationTokenSource();
        var reads = 0;
        await using var connection = new CatalogStatementTestConnection(native, EligibilityRows)
        {
            CaptureObservations = capture,
            BeforeRead = () =>
            {
                if (++reads == 2)
                {
                    // WHY: BeforeRead runs only inside the awaited read below, before the token source is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    cancellation.Cancel();
                }
            },
        };

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ResolveAsync(
            Analyzer(context),
            connection,
            Operations(513),
            new SafeMigrationObservedState?[513],
            cancellation.Token));

        // Assert
        Assert.Equal(
            capture
                ? 1
                : 0,
            connection.ReadersDisposed);

        Assert.Equal(
            native && capture
                ? 1
                : 0,
            connection.BatchesDisposed);

        Assert.Equal(ConnectionState.Open, connection.State);
    }

    /// <summary>Empty invocations and repeated operation identities never retain earlier eligibility facts.</summary>
    /// <param name="native">Whether the deterministic connection uses native transport.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EligibilityWindows_ResetEvidenceAcrossRepeatedAndEmptyInvocations(
        bool native
    )
    {
        // Arrange
        await using var context = OfflineContext();
        var analyzer = Analyzer(context);
        var operations = Operations(33);
        var eligible = false;
        await using var connection = new CatalogStatementTestConnection(
            native,
            (sql, parameters) =>
            {
                var rows = EligibilityRows(sql, parameters);
                foreach (DataRow row in rows.Rows)
                {
                    // WHY: The row callback must observe the eligibility switched between the two awaited resolutions.
                    // ReSharper disable once AccessToModifiedClosure
                    row[1] = eligible;
                }

                return rows;
            });

        // Act
        var first = await ResolveAsync(
            analyzer,
            connection,
            operations,
            new SafeMigrationObservedState?[operations.Length],
            CancellationToken.None);

        var beforeEmpty = connection.Submissions.Count;
        var empty = await ResolveAsync(analyzer, connection, [], [], CancellationToken.None);
        var afterEmpty = connection.Submissions.Count;
        eligible = true;
        var repeated = await ResolveAsync(
            analyzer,
            connection,
            operations,
            new SafeMigrationObservedState?[operations.Length],
            CancellationToken.None);

        // Assert
        Assert.Empty(empty);
        Assert.Equal(beforeEmpty, afterEmpty);
        Assert.Equal(beforeEmpty * 2, connection.Submissions.Count);
        Assert.Equal(operations.Length, first.Length);
        Assert.Equal(operations.Length, repeated.Length);
        for (var ordinal = 0; ordinal < operations.Length; ordinal++)
        {
            Assert.False(Fact(first.GetValue(ordinal), "IsTransitionEligible"));
            Assert.True(Fact(repeated.GetValue(ordinal), "IsTransitionEligible"));
            Assert.False(Fact(repeated.GetValue(ordinal), "IsRequired"));
            Assert.False(Fact(repeated.GetValue(ordinal), "IsBlocked"));
        }
    }

    private static SafeMigrationDbContext OfflineContext() => new(
        "Host=127.0.0.1;Database=unused;Username=unused",
        registerSafeMigrations: false);

    private static PostgreSqlSafeMigrationProviderAnalyzer Analyzer(
        DbContext context
    ) => new(
        context.GetService<IRelationalTypeMappingSource>(),
        context.GetService<ISqlGenerationHelper>());

    private static SafeMigrationOperation[] Operations(
        int count
    ) => Enumerable
        .Range(0, count)
        .Select(static index => new SafeMigrationOperation(
            new AlterColumnIntent(
                "window_rows",
                new ExpectedColumnDefinition($"value_{index:D5}", typeof(string), true, "character varying(40)"),
                new ExpectedColumnDefinition($"value_{index:D5}", typeof(string), true, "character varying(80)")),
            SafeMigrationPolicy.RepairIfSafe))

        // WHY: Retain explicit fluent materialization and its independently owned result snapshot.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string EligibilitySql(
        PostgreSqlSafeMigrationCatalogSqlBuilder builder,
        SafeMigrationOperation operation,
        int ordinal
    )
    {
        var probe = builder.Build(operation, includeTransitionEvidence: true)
                .DataProbe
            ?? throw new InvalidOperationException("The test operation must have a narrowing proof.");

        return $"""
            SELECT {ordinal.ToString(CultureInfo.InvariantCulture)},
            COALESCE(({probe.TransitionInvariantExpression}),
            FALSE), COALESCE(({probe.NarrowingExpression}), FALSE)
            """;
    }

    private static DataTable EligibilityRows(
        string sql,
        IReadOnlyList<DbParameter> parameters
    )
    {
        var rows = new DataTable();
        rows.Columns.Add("ordinal", typeof(int));
        rows.Columns.Add("eligible", typeof(bool));
        rows.Columns.Add("narrowing", typeof(bool));
        foreach (var ordinal in Ordinals(sql))
        {
            rows.Rows.Add(ordinal, ordinal % 3 != 0, false);
        }

        return rows;
    }

    private static IEnumerable<int> Ordinals(
        string sql
    )
    {
        foreach (var selection in sql.Split(SafeMigrationCatalogQueryLimits.Separator))
        {
            var start = selection.IndexOf("SELECT ", StringComparison.Ordinal) + 7;
            var end = selection.IndexOf(',', start);

            yield return int.Parse(selection.AsSpan(start, end - start), CultureInfo.InvariantCulture);
        }
    }

    private static bool Fact(
        object? result,
        string name
    )
    {
        Assert.NotNull(result);

        return Assert.IsType<bool>(
            result
                .GetType()
                .GetProperty(name)!.GetValue(result));
    }

    /// <summary>Exercises the real private phase without adding an unused production API solely for tests.</summary>
    private static async Task<Array> ResolveAsync(
        PostgreSqlSafeMigrationProviderAnalyzer analyzer,
        DbConnection connection,
        IReadOnlyList<SafeMigrationOperation> operations,
        SafeMigrationObservedState?[] states,
        CancellationToken cancellationToken
    )
    {
        var method = typeof(PostgreSqlSafeMigrationProviderAnalyzer).GetMethod(
                "ResolveDataProbeResultsAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The narrowing resolution method is absent.");

        var task = (Task)(method.Invoke(analyzer, [connection, operations, states, 71, cancellationToken])
            ?? throw new InvalidOperationException("The narrowing resolution task is absent."));

        await task;

        return (Array)(task
                .GetType()
                .GetProperty("Result")!.GetValue(task)
            ?? throw new InvalidOperationException("The narrowing resolution result is absent."));
    }
}
