namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Verifies bounded complete dependency transport without application-row probes.</summary>
public sealed class MySqlColumnDependencyTransportTests
{
    /// <summary>All supported boxed native types preserve exact zero/one boolean evidence.</summary>
    /// <param name="caseId">The stable identifier of the exact provider-returned metadata type and value.</param>
    /// <param name="expected">The corresponding boolean fact.</param>
    [Theory]
    [InlineData("bool-false", false)]
    [InlineData("bool-true", true)]
    [InlineData("sbyte-zero", false)]
    [InlineData("sbyte-one", true)]
    [InlineData("byte-zero", false)]
    [InlineData("byte-one", true)]
    [InlineData("short-zero", false)]
    [InlineData("short-one", true)]
    [InlineData("ushort-zero", false)]
    [InlineData("ushort-one", true)]
    [InlineData("int-zero", false)]
    [InlineData("int-one", true)]
    [InlineData("uint-zero", false)]
    [InlineData("uint-one", true)]
    [InlineData("long-zero", false)]
    [InlineData("long-one", true)]
    [InlineData("ulong-zero", false)]
    [InlineData("ulong-one", true)]
    public async Task NativeBooleanMetadataPreservesPrimaryFact(
        string caseId,
        bool expected
    )
    {
        // Arrange
        var value = BooleanMetadataValue(caseId);
        var requests = Requests(2);
        await using var connection = new CatalogStatementTestConnection(
            true,
            (sql, _) =>
            {
                var rows = Results(sql, requests);
                rows
                    .Rows[4][3] = value;

                return rows;
            });

        bool? captured = null;

        // Act
        await MySqlSafeMigrationProviderAnalyzer.ReadColumnDependenciesAsync(
            connection,
            requests,
            4 * 1024 * 1024,
            71,
            (ordinal, primary, _) =>
            {
                if (ordinal == 1)
                {
                    captured = primary;
                }
            },
            CancellationToken.None);

        // Assert
        Assert.Equal(expected, captured);
        Assert.Equal(1, connection.ReadersDisposed);
        Assert.Equal(1, connection.BatchesDisposed);
    }

    /// <summary>Nonboolean numeric values and unsupported types reject the complete statement.</summary>
    /// <param name="caseId">The stable identifier of the malformed metadata type and value.</param>
    [Theory]
    [InlineData("sbyte-negative-one")]
    [InlineData("sbyte-two")]
    [InlineData("byte-two")]
    [InlineData("short-negative-one")]
    [InlineData("short-two")]
    [InlineData("ushort-two")]
    [InlineData("int-negative-one")]
    [InlineData("int-two")]
    [InlineData("uint-two")]
    [InlineData("long-negative-one")]
    [InlineData("long-two")]
    [InlineData("ulong-two")]
    [InlineData("single-one")]
    [InlineData("double-one")]
    [InlineData("decimal-one")]
    [InlineData("char-one")]
    [InlineData("string-one")]
    [InlineData("dbnull")]
    public async Task InvalidBooleanMetadataPublishesNoFacts(
        string caseId
    )
    {
        // Arrange
        var value = BooleanMetadataValue(caseId);
        var requests = Requests(2);
        await using var connection = new CatalogStatementTestConnection(
            true,
            (sql, _) =>
            {
                var rows = Results(sql, requests);
                rows
                    .Rows[4][3] = value;

                return rows;
            });

        var observed = 0;

        // Act
        var exception = await Record.ExceptionAsync(() =>
            MySqlSafeMigrationProviderAnalyzer.ReadColumnDependenciesAsync(
                connection,
                requests,
                4 * 1024 * 1024,
                71,
                (_, _, _) => observed++,
                CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(0, observed);
        Assert.Equal(1, connection.ReadersDisposed);
        Assert.Equal(1, connection.BatchesDisposed);
    }

    /// <summary>Creates an exact boxed metadata value without making it a serialized theory argument.</summary>
    /// <param name="caseId">The stable case identifier declared by the metadata theories.</param>
    /// <returns>The exact primitive box, string, or database-null sentinel for the requested case.</returns>
    private static object BooleanMetadataValue(
        string caseId
    ) => caseId switch
    {
        "bool-false" => false,
        "bool-true" => true,
        "sbyte-zero" => (sbyte)0,
        "sbyte-one" => (sbyte)1,
        "byte-zero" => (byte)0,
        "byte-one" => (byte)1,
        "short-zero" => (short)0,
        "short-one" => (short)1,
        "ushort-zero" => (ushort)0,
        "ushort-one" => (ushort)1,
        "int-zero" => 0,
        "int-one" => 1,
        "uint-zero" => 0U,
        "uint-one" => 1U,
        "long-zero" => 0L,
        "long-one" => 1L,
        "ulong-zero" => 0UL,
        "ulong-one" => 1UL,
        "sbyte-negative-one" => (sbyte)-1,
        "sbyte-two" => (sbyte)2,
        "byte-two" => (byte)2,
        "short-negative-one" => (short)-1,
        "short-two" => (short)2,
        "ushort-two" => (ushort)2,
        "int-negative-one" => -1,
        "int-two" => 2,
        "uint-two" => 2U,
        "long-negative-one" => -1L,
        "long-two" => 2L,
        "ulong-two" => 2UL,
        "single-one" => 1F,
        "double-one" => 1D,
        "decimal-one" => 1M,
        "char-one" => '1',
        "string-one" => "1",
        "dbnull" => DBNull.Value,
        _ => throw new ArgumentOutOfRangeException(nameof(caseId), caseId, "Unknown metadata case."),
    };

    /// <summary>Four mixed repairs share one statement and preserve complete dependency facts.</summary>
    /// <param name="native">Whether native batching or sequential fallback carries the statement.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedRequestsShareOneCompleteStatement(
        bool native
    )
    {
        // Arrange
        var requests = Requests(4);
        await using var connection = new CatalogStatementTestConnection(
            native,
            (sql, _) => Results(sql, requests));

        Dictionary<int, (bool Primary, IReadOnlySet<string>? Names)> facts = [];

        // Act
        await MySqlSafeMigrationProviderAnalyzer.ReadColumnDependenciesAsync(
            connection,
            requests,
            4 * 1024 * 1024,
            71,
            (ordinal, primary, names) => facts.Add(ordinal, (primary, names)),
            CancellationToken.None);

        // Assert
        var submission = Assert.Single(connection.Submissions);
        Assert.StartsWith(
            MySqlSafeMigrationProviderAnalyzer.ColumnDependencyQueryMarker,
            submission.Sql,
            StringComparison.Ordinal);

        Assert.Contains(
            "rc.DELETE_RULE = 'SET NULL' OR rc.UPDATE_RULE = 'SET NULL'",
            submission.Sql,
            StringComparison.Ordinal);

        Assert.Contains("CONSTRAINT_TYPE = 'PRIMARY KEY'", submission.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("GROUP_CONCAT", submission.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("JSON_ARRAYAGG", submission.Sql, StringComparison.Ordinal);
        Assert.Equal(4, facts.Count);
        Assert.True(facts[1].Primary);
        Assert.False(facts[3].Primary);
        Assert.Null(facts[2].Names);
        var names = Assert.IsType<IReadOnlySet<string>>(facts[0].Names, exactMatch: false);
        Assert.True(names.SetEquals(["fk_delete_0", "fk_update_0"]));
        Assert.True(names.Contains("FK_DELETE_0"));
        Assert.IsType<FrozenSet<string>>(names, exactMatch: false);
        Assert.Equal(71, submission.Timeout);
        Assert.Equal(ConnectionState.Open, connection.State);
    }

    /// <summary>Published FK facts cannot change through a mutable-interface cast by another consumer.</summary>
    [Fact]
    public async Task PublishedForeignKeyFactsRejectMutation()
    {
        // Arrange
        var requests = Requests(1);
        await using var connection = new CatalogStatementTestConnection(
            true,
            (sql, _) => Results(sql, requests));

        IReadOnlySet<string>? captured = null;
        await MySqlSafeMigrationProviderAnalyzer.ReadColumnDependenciesAsync(
            connection,
            requests,
            4 * 1024 * 1024,
            71,
            (_, _, names) => captured = names,
            CancellationToken.None);

        var names = Assert.IsType<ISet<string>>(captured, exactMatch: false);

        // WHY: Retain this explicit materialization/copy path and its collection lowering.
        // ReSharper disable once UseCollectionExpression
        var original = names.ToArray();

        // Act
        var exception = Record.Exception(() => names.Add("not_catalogued"));

        // Assert
        Assert.IsType<NotSupportedException>(exception);
        Assert.True(
            Assert.IsType<ICollection<string>>(names, exactMatch: false)
                .IsReadOnly);

        Assert.True(names.SetEquals(original));
    }

    /// <summary>Large captures preserve 32-request statement and eight-statement transport limits.</summary>
    /// <param name="native">Whether native batching or sequential fallback carries the capture.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LargeCapturePreservesBoundedStatements(
        bool native
    )
    {
        // Arrange
        var requests = Requests(290);
        await using var connection = new CatalogStatementTestConnection(
            native,
            (sql, _) => Results(sql, requests));

        HashSet<int> observed = [];
        int[] expectedBatches = native
            ? [8, 2]
            : [];

        // Act
        await MySqlSafeMigrationProviderAnalyzer.ReadColumnDependenciesAsync(
            connection,
            requests,
            4 * 1024 * 1024,
            71,
            (ordinal, _, _) => Assert.True(observed.Add(ordinal)),
            CancellationToken.None);

        // Assert
        Assert.Equal(290, observed.Count);
        Assert.Equal(10, connection.Submissions.Count);
        Assert.Equal(expectedBatches, connection.BatchCounts);
        Assert.All(
            connection.Submissions,
            submission =>
            {
                Assert.InRange(
                    Ordinals(submission.Sql)
                        .Length,
                    1,
                    32);

                Assert.InRange(submission.Parameters.Count, 1, 33);
                Assert.Equal(71, submission.Timeout);
            });

        Assert.Equal(
            native
                ? 2
                : 10,
            connection.ReadersDisposed);

        Assert.Equal(
            native
                ? 2
                : 0,
            connection.BatchesDisposed);
    }

    /// <summary>Payload-qualified splitting retains every request and rolls back unused parameters.</summary>
    [Fact]
    public async Task SmallPacketBudgetSplitsWithoutLosingRequests()
    {
        // Arrange
        var requests = Requests(40, new string('x', 100));
        await using var connection = new CatalogStatementTestConnection(
            true,
            (sql, _) => Results(sql, requests));

        HashSet<int> observed = [];

        // Act
        await MySqlSafeMigrationProviderAnalyzer.ReadColumnDependenciesAsync(
            connection,
            requests,
            6500,
            71,
            (ordinal, _, _) => Assert.True(observed.Add(ordinal)),
            CancellationToken.None);

        // Assert
        Assert.Equal(40, observed.Count);
        Assert.True(connection.Submissions.Count > 2);
        Assert.All(
            connection.Submissions,
            submission => Assert.InRange(
                Encoding.UTF8.GetByteCount(submission.Sql)
                + submission.Parameters.Sum(parameter => Encoding.UTF8.GetByteCount((string)parameter.Value!) + 32),
                1,
                6500));
    }

    /// <summary>Malformed rows never publish even the earlier valid facts of the same statement.</summary>
    /// <param name="fault">The injected ordinal, sentinel, role, boolean, name or shape failure.</param>
    [Theory]
    [InlineData("missing-sentinel")]
    [InlineData("duplicate-sentinel")]
    [InlineData("missing-primary")]
    [InlineData("duplicate-primary")]
    [InlineData("bad-ordinal")]
    [InlineData("bad-role")]
    [InlineData("bad-target")]
    [InlineData("truthy-primary")]
    [InlineData("string-primary")]
    [InlineData("decimal-primary")]
    [InlineData("empty-name")]
    [InlineData("duplicate-name")]
    [InlineData("wrong-width")]
    public async Task MalformedEvidencePublishesNoStatementFacts(
        string fault
    )
    {
        // Arrange
        var requests = Requests(4);
        await using var connection = new CatalogStatementTestConnection(
            true,
            (sql, _) => Results(sql, requests, fault));

        var observed = 0;

        // Act
        var exception = await Record.ExceptionAsync(() =>
            MySqlSafeMigrationProviderAnalyzer.ReadColumnDependenciesAsync(
                connection,
                requests,
                4 * 1024 * 1024,
                71,
                (_, _, _) => observed++,
                CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(0, observed);
        Assert.Equal(1, connection.ReadersDisposed);
        Assert.Equal(1, connection.BatchesDisposed);
    }

    /// <summary>Cancellation inside the reader releases resources without publishing incomplete facts.</summary>
    /// <param name="native">Whether native batching or sequential fallback carries the capture.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationPublishesNoIncompleteFacts(
        bool native
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var requests = Requests(4);
        var reads = 0;
        await using var connection = new CatalogStatementTestConnection(
            native,
            (sql, _) => Results(sql, requests))
        {
            BeforeRead = () =>
            {
                if (++reads == 3)
                {
                    // WHY: BeforeRead runs only inside the awaited read below, before the token source is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    cancellation.Cancel();
                }
            },
        };

        var observed = 0;

        // Act
        var exception = await Record.ExceptionAsync(() =>
            MySqlSafeMigrationProviderAnalyzer.ReadColumnDependenciesAsync(
                connection,
                requests,
                4 * 1024 * 1024,
                71,
                (_, _, _) => observed++,
                cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
        Assert.Equal(0, observed);
        Assert.Equal(1, connection.ReadersDisposed);
        Assert.Equal(
            native
                ? 1
                : 0,
            connection.BatchesDisposed);
    }

    /// <summary>Physical dedup uses verified schema aliases and CI members without merging raw table owners.</summary>
    [Fact]
    public void RepeatedTargetsRetainReferenceBoundConsumers()
    {
        // Arrange
        var original = Operation("items", "owner", nullable: false);
        var alias = Operation("items", "OWNER", nullable: false, schema: "selected");
        SafeMigrationOperation[] operations =
        [
            original, alias, original, alias,
            Operation("items", "owner", nullable: true),
            Operation("ITEMS", "owner", nullable: false),
        ];

        var analyses = operations
            .Select(static _ => Safe())

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        // Act
        var capture = MySqlSafeMigrationProviderAnalyzer.CreateColumnDependencyRequests(
            operations,
            analyses,
            "selected");

        // Assert
        Assert.Equal(3, capture.Requests.Count);
        Assert.Same(original, capture.Requests[0].Operation);
        var consumers = Assert.Single(
            Assert.IsType<IReadOnlyDictionary<int,
                HashSet<SafeMigrationOperation>>>(capture.Aliases, exactMatch: false));

        Assert.Equal(0, consumers.Key);
        Assert.Same(alias, Assert.Single(consumers.Value));
        Assert.True(capture.Requests[1].Nullable);
        Assert.Equal("ITEMS", capture.Requests[2].Table);
    }

    /// <summary>Matching, unsupported, unsafe and foreign requests never enter dependency transport.</summary>
    [Fact]
    public async Task IneligibleSourcesSubmitNoCommands()
    {
        // Arrange
        SafeMigrationOperation[] operations =
        [
            Operation("items", "a", false), Operation("items", "b", false), Operation("items", "c", false),
            Operation("items", "d", false, "foreign"),
        ];

        SafeMigrationProviderAnalysis[] analyses =
        [
            new(SafeMigrationObservedState.Matching, SafeMigrationRepairCapability.None, true, "matching"),
            new(SafeMigrationObservedState.Unsupported, SafeMigrationRepairCapability.None, false, "unsupported"),
            new(SafeMigrationObservedState.Different, SafeMigrationRepairCapability.None, false, "different"),
            Safe(),
        ];

        var capture = MySqlSafeMigrationProviderAnalyzer.CreateColumnDependencyRequests(
            operations,
            analyses,
            "selected");

        await using var connection = new CatalogStatementTestConnection(
            true,
            static (_, _) => throw new InvalidOperationException("No dependency query was expected."));

        // Act
        await MySqlSafeMigrationProviderAnalyzer.ReadColumnDependenciesAsync(
            connection,
            capture.Requests,
            4 * 1024 * 1024,
            71,
            static (_, _, _) => throw new InvalidOperationException(),
            CancellationToken.None);

        // Assert
        Assert.Empty(capture.Requests);
        Assert.Empty(connection.Submissions);
    }

    /// <summary>Creates mixed native-role requests without opening a real server connection.</summary>
    /// <param name="count">The number of reference-distinct physical requests.</param>
    /// <param name="table">The untouched authored owner.</param>
    /// <returns>The mixed PRIMARY/SET NULL source requests.</returns>
    private static MySqlColumnDependencyRequest[] Requests(
        int count,
        string table = "items"
    ) => Enumerable
        .Range(0, count)
        .Select(index => new MySqlColumnDependencyRequest(
            Operation(table, "column_" + index.ToString(CultureInfo.InvariantCulture), index % 2 == 1),
            table,
            "column_" + index.ToString(CultureInfo.InvariantCulture),
            index % 2 == 1,
            index))

        // WHY: Retain this explicit materialization/copy path and its collection lowering.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Creates a reference-distinct repair envelope for a physical target.</summary>
    /// <param name="table">The untouched authored owner.</param>
    /// <param name="column">The requested column.</param>
    /// <param name="nullable">The requested target nullability.</param>
    /// <param name="schema">The optional current-database qualifier.</param>
    /// <returns>The immutable repair envelope.</returns>
    private static SafeMigrationOperation Operation(
        string table,
        string column,
        bool nullable,
        string? schema = null
    ) => new(
        new EnsureColumnIntent(
            table,
            new ExpectedColumnDefinition(column, typeof(int), nullable, "int"),
            schema),
        SafeMigrationPolicy.RepairIfSafe);

    /// <summary>Supplies a source-proven safe repair independently of dependency metadata.</summary>
    /// <returns>The independently qualified source result.</returns>
    private static SafeMigrationProviderAnalysis Safe() => new(
        SafeMigrationObservedState.Different,
        SafeMigrationRepairCapability.Safe,
        false,
        "safe");

    /// <summary>Extracts only the tagged request-source ordinals, independent of row-result contents.</summary>
    /// <param name="sql">The bounded tagged statement.</param>
    /// <returns>The distinct sorted statement-local request identities.</returns>
    private static int[] Ordinals(
        string sql
    ) => Regex
        .Matches(
            sql,
            @"SELECT (\d+) AS request_ordinal,")
        .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
        .Distinct()
        .Order()

        // WHY: Retain this explicit materialization/copy path and its collection lowering.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Returns explicit statement-local dependency rows and adversarial protocol variants.</summary>
    /// <param name="sql">The tagged request statement.</param>
    /// <param name="requests">The immutable full input stream.</param>
    /// <param name="fault">The optional adversarial evidence variant.</param>
    /// <returns>The explicit statement-local metadata table.</returns>
    private static DataTable Results(
        string sql,
        MySqlColumnDependencyRequest[] requests,
        string? fault = null
    )
    {
        var rows = new DataTable();
        rows.Columns.Add("ordinal", typeof(int));
        rows.Columns.Add("kind", typeof(int));
        rows.Columns.Add("nullable", typeof(object));
        rows.Columns.Add("primary", typeof(object));
        rows.Columns.Add("name", typeof(string));
        foreach (var ordinal in Ordinals(sql))
        {
            var nullable = requests[ordinal].Nullable;
            rows.Rows.Add(
                ordinal,
                0,
                nullable
                    ? 1L
                    : 0L,
                DBNull.Value,
                DBNull.Value);

            if (nullable)
            {
                rows.Rows.Add(
                    ordinal,
                    1,
                    1L,
                    ordinal % 4 == 1
                        ? 1L
                        : 0L,
                    DBNull.Value);
            }
            else if (ordinal % 4 == 0)
            {
                rows.Rows.Add(
                    ordinal,
                    2,
                    0L,
                    DBNull.Value,
                    "fk_delete_" + ordinal.ToString(CultureInfo.InvariantCulture));

                rows.Rows.Add(
                    ordinal,
                    2,
                    0L,
                    DBNull.Value,
                    "fk_update_" + ordinal.ToString(CultureInfo.InvariantCulture));
            }
        }

        switch (fault)
        {
            case "missing-sentinel": rows.Rows.RemoveAt(0); break;
            case "duplicate-sentinel":
                var sentinel = rows.NewRow();
                sentinel.ItemArray = rows.Rows[0].ItemArray;
                rows.Rows.InsertAt(sentinel, 1);
                break;
            case "missing-primary": rows.Rows.RemoveAt(4); break;
            case "duplicate-primary":
                var primary = rows.NewRow();
                primary.ItemArray = rows.Rows[4].ItemArray;
                rows.Rows.InsertAt(primary, 5);
                break;
            case "bad-ordinal":
                rows
                    .Rows[0][0] = 99; break;
            case "bad-role":
                rows
                    .Rows[0][1] = 9; break;
            case "bad-target":
                rows
                    .Rows[0][2] = true; break;
            case "truthy-primary":
                rows
                    .Rows[4][3] = 2L; break;
            case "string-primary":
                rows
                    .Rows[4][3] = "1"; break;
            case "decimal-primary":
                rows
                    .Rows[4][3] = 1m; break;
            case "empty-name":
                rows
                    .Rows[1][4] = string.Empty; break;
            case "duplicate-name":
                rows
                    .Rows[2][4] = "FK_DELETE_0"; break;
            case "wrong-width": rows.Columns.Add("extra", typeof(int)); break;
        }

        return rows;
    }
}
