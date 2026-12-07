namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Verifies demand-driven collation capture without trusting name-derived encodings.</summary>
public sealed class MySqlAlterCollationCaptureTests
{
    /// <summary>Ordinary column operations do not introduce charset queries.</summary>
    [Fact]
    public async Task NoBackfillTransitionPerformsNoProbe()
    {
        // Arrange
        await using var connection = new CatalogStatementTestConnection(true, Results);
        SafeMigrationOperation[] operations =
        [
            new(
                new EnsureColumnIntent("records", Column("longtext", false, null)),
                SafeMigrationPolicy.ThrowIfDifferent),
            new(
                new AlterColumnIntent(
                    "records",
                    Column("varchar(80)", false, "latin1_bin"),
                    Column("varchar(80)", true, "latin1_bin")),
                SafeMigrationPolicy.RepairIfSafe),
        ];

        // Act
        var result = await Capture(connection, operations, cancellationToken: CancellationToken.None);

        // Assert
        Assert.Empty(result);
        Assert.Empty(connection.Submissions);
    }

    /// <summary>Repeated references share one bound catalog query and retain its exact encoding.</summary>
    [Fact]
    public async Task ExplicitCollationIsResolvedOnce()
    {
        // Arrange
        await using var connection = new CatalogStatementTestConnection(true, Results);
        var operations = Enumerable
            .Repeat(Operation("latin1_bin"), 1000)

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        // Act
        var result = await Capture(connection, operations, cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            "latin1",
            Assert.Single(result)
                .Value);

        var statement = Assert.Single(connection.Submissions);
        Assert.Single(statement.Parameters);
        Assert.Equal(71, statement.Timeout);
        Assert.Equal(1, connection.ReadersDisposed);
    }

    /// <summary>An absent catalog collation remains unresolved instead of using a guessed prefix.</summary>
    [Fact]
    public async Task UnknownCollationDoesNotProduceEvidence()
    {
        // Arrange
        await using var connection = new CatalogStatementTestConnection(true, (_, _) => EmptyResults());

        // Act
        var result = await Capture(connection, [Operation("unknown_bin")], cancellationToken: CancellationToken.None);

        // Assert
        Assert.Empty(result);
        Assert.Single(connection.Submissions);
    }

    /// <summary>Foreign or duplicate result rows cannot enter a shared proof map.</summary>
    /// <param name="duplicate">Whether to inject a duplicate rather than a foreign identity.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MalformedCollationOwnershipIsRejected(
        bool duplicate
    )
    {
        // Arrange
        await using var connection = new CatalogStatementTestConnection(
            true,
            (sql, parameters) =>
            {
                var result = Results(sql, parameters);
                result.Rows.Add(
                    duplicate
                        ? "latin1_bin"
                        : "unowned_bin",
                    "latin1");

                return result;
            });

        // Act
        var exception = await Record.ExceptionAsync(() => Capture(
            connection,
            [Operation("latin1_bin")],
            cancellationToken: CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(1, connection.ReadersDisposed);
    }

    /// <summary>Performs the capture test operation with explicit cancellation.</summary>
    /// <param name="connection">The connection for this operation.</param>
    /// <param name="operations">The operations for this operation.</param>
    /// <param name="cancellationToken">The caller's operation cancellation.</param>
    private static Task<IReadOnlyDictionary<string, string>> Capture(
        DbConnection connection,
        IReadOnlyList<SafeMigrationOperation> operations,
        CancellationToken cancellationToken
    ) => MySqlSafeMigrationProviderAnalyzer.ReadProjectedAlterCollationCharacterSetsAsync(
        connection,
        operations,
        4 * 1024 * 1024,
        71,
        cancellationToken);

    private static SafeMigrationOperation Operation(
        string collation
    ) => new(
        new AlterColumnIntent("records", Column("varchar(80)", false, collation), Column("longtext", true, collation)),
        SafeMigrationPolicy.RepairIfSafe);

    private static ExpectedColumnDefinition Column(
        string type,
        bool nullable,
        string? collation
    ) => new(
        "value",
        typeof(string),
        isNullable: nullable,
        storeType: type,
        defaultValue: nullable
            ? SafeMigrationDefaultValue.None
            : SafeMigrationDefaultValue.Literal("seed"),
        collation: collation is null
            ? null
            : new SafeMigrationCollationIdentifier(collation));

    private static DataTable Results(
        string _,
        IReadOnlyList<DbParameter> parameters
    )
    {
        var result = EmptyResults();
        foreach (var parameter in parameters)
        {
            result.Rows.Add(parameter.Value, "latin1");
        }

        return result;
    }

    private static DataTable EmptyResults()
    {
        var result = new DataTable { Locale = CultureInfo.InvariantCulture };
        result.Columns.Add("collation", typeof(string));
        result.Columns.Add("charset", typeof(string));

        return result;
    }
}
