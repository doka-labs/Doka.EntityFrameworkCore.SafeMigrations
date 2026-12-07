namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Verifies actual fixture ownership across uncertain database creation without a container.</summary>
public sealed class SqlServerDatabaseCreationTests
{
    private const string RootConnectionString =
        "Server=127.0.0.1,1433;Database=master;Integrated Security=True;Pooling=True;TrustServerCertificate=False;";

    /// <summary>
    /// Cancels diagnostic creation before admission, while an active request reaches its command.
    /// </summary>
    /// <param name="preCanceled">Whether the caller canceled before database-creation admission.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiagnosticCreationChecksCancellationBeforeCommandAdmission(
        bool preCanceled
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await using var connection = new SqlConnection();
        if (preCanceled)
        {
            await cancellation.CancelAsync();
        }

        var creation = typeof(SqlServerLocalCatalogDiagnostics).GetMethod(
            "CreateDatabaseAsync",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        // Act
        var exception = await Record.ExceptionAsync(() => (Task<string>)creation.Invoke(
            null,
            [connection, cancellation.Token])!);

        // Assert
        if (preCanceled)
        {
            var canceled = Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            Assert.Equal(cancellation.Token, canceled.CancellationToken);
        }
        else
        {
            // WHY: The deliberately unopened connection proves that an active request reaches native dispatch,
            // not an unconditional cancellation stub. It can neither connect nor create a database.
            Assert.IsType<InvalidOperationException>(exception);
        }

        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    /// <summary>Retains uncertain server outcomes until idempotent fixture cleanup confirms absence.</summary>
    /// <param name="serverCreatedDatabase">Whether the server applied DDL before the response failed.</param>
    /// <param name="cancelResponse">Whether cancellation replaces the creation acknowledgement.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Create_UncertainResponseRetainsProvisionalOwnershipForCleanup(
        bool serverCreatedDatabase,
        bool cancelResponse
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var expected = new InvalidOperationException("Injected lost CREATE acknowledgement.");
        var physicalDatabases = new HashSet<string>(StringComparer.Ordinal);
        var createdNames = new List<string>();
        var droppedNames = new List<string>();
        var cleanupTokens = new List<CancellationToken>();
        var containerDisposals = 0;

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new SqlServerContainerFixture(
            RootConnectionString,
            (database, token) =>
            {
                createdNames.Add(database);

                if (serverCreatedDatabase)
                {
                    physicalDatabases.Add(database);
                }

                if (!cancelResponse)
                {
                    return Task.FromException(expected);
                }

                // WHY: This fixture, declared later, is disposed first; its callback runs only in the awaited creation.
                // ReSharper disable once AccessToDisposedClosure
                cancellation.Cancel();

                return Task.FromCanceled(token);
            },
            (database, token) =>
            {
                droppedNames.Add(database);
                cleanupTokens.Add(token);
                physicalDatabases.Remove(database);

                return Task.CompletedTask;
            },
            () =>
            {
                containerDisposals++;

                return Task.CompletedTask;
            });

        // Act
        var observed = await Record.ExceptionAsync(() => fixture.CreateDatabaseAsync(cancellation.Token));
        var createdBeforeCleanup = physicalDatabases.Count;

        // WHY: Act owns the awaited fixture teardown; the using above only covers an early exit.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        if (cancelResponse)
        {
            Assert.Equal(
                cancellation.Token,
                Assert.IsType<OperationCanceledException>(observed, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.Same(expected, observed);
        }

        var database = Assert.Single(createdNames);

        Assert.Equal(
            serverCreatedDatabase
                ? 1
                : 0,
            createdBeforeCleanup);

        Assert.StartsWith("sm_", database, StringComparison.Ordinal);
        Assert.True(Guid.TryParseExact(database.AsSpan(3), "N", out _));
        Assert.Equal(createdNames, droppedNames);
        Assert.Equal([CancellationToken.None], cleanupTokens);
        Assert.Empty(physicalDatabases);
        Assert.Equal(1, containerDisposals);
    }

    /// <summary>Validates the target before calling CREATE and keeps independent database names.</summary>
    [Fact]
    public async Task Create_SuccessReturnsValidatedDistinctTargetsAndCleanupOwnsBoth()
    {
        // Arrange
        var createdNames = new List<string>();
        var droppedNames = new List<string>();

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new SqlServerContainerFixture(
            RootConnectionString,
            (database, _) =>
            {
                createdNames.Add(database);

                return Task.CompletedTask;
            },
            (database, _) =>
            {
                droppedNames.Add(database);

                return Task.CompletedTask;
            },
            () => Task.CompletedTask);

        // Act
        var first = new SqlConnectionStringBuilder(
            await fixture.CreateDatabaseAsync(
                cancellationToken: CancellationToken.None));

        var second = new SqlConnectionStringBuilder(
            await fixture.CreateDatabaseAsync(
                cancellationToken: CancellationToken.None));

        // WHY: Act owns the awaited fixture teardown; the using above only covers an early exit.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        Assert.NotEqual(first.InitialCatalog, second.InitialCatalog);
        Assert.Equal([first.InitialCatalog, second.InitialCatalog], createdNames);
        Assert.Equal(createdNames, droppedNames);
        Assert.False(first.Pooling);
        Assert.False(second.Pooling);
        Assert.True(first.TrustServerCertificate);
        Assert.True(second.TrustServerCertificate);
    }

    /// <summary>Rejects an invalid target before server work or provisional ownership begins.</summary>
    [Fact]
    public async Task Create_InvalidConnectionStringDoesNotInvokeCreateOrOwnADatabase()
    {
        // Arrange
        var createAttempts = 0;
        var dropAttempts = 0;
        var containerDisposals = 0;

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new SqlServerContainerFixture(
            "unsupported_fixture_setting=true",
            (_, _) =>
            {
                createAttempts++;

                return Task.CompletedTask;
            },
            (_, _) =>
            {
                dropAttempts++;

                return Task.CompletedTask;
            },
            () =>
            {
                containerDisposals++;

                return Task.CompletedTask;
            });

        // Act
        var observed = await Record.ExceptionAsync(() => fixture.CreateDatabaseAsync(
            cancellationToken: CancellationToken.None));

        // WHY: Act owns the awaited fixture teardown; the using above only covers an early exit.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        Assert.IsType<ArgumentException>(observed);
        Assert.Equal(0, createAttempts);
        Assert.Equal(0, dropAttempts);
        Assert.Equal(1, containerDisposals);
    }

    /// <summary>Cancellation before acquiring the lifecycle lock never owns a database.</summary>
    [Fact]
    public async Task Create_AlreadyCanceledRequestDoesNotInvokeCreateOrOwnADatabase()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var createAttempts = 0;
        var dropAttempts = 0;

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new SqlServerContainerFixture(
            RootConnectionString,
            (_, _) =>
            {
                createAttempts++;

                return Task.CompletedTask;
            },
            (_, _) =>
            {
                dropAttempts++;

                return Task.CompletedTask;
            },
            () => Task.CompletedTask);

        // Act
        var observed = await Record.ExceptionAsync(() => fixture.CreateDatabaseAsync(cancellation.Token));

        // WHY: Act owns the awaited fixture teardown; the using above only covers an early exit.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(observed, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0, createAttempts);
        Assert.Equal(0, dropAttempts);
    }

    /// <summary>A cancelled lock waiter neither creates a database nor releases the first caller's lock.</summary>
    [Fact]
    public async Task Create_CanceledLockWaiterDoesNotStealOwnershipOrInvokeServerWork()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var createdNames = new List<string>();
        var droppedNames = new List<string>();

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new SqlServerContainerFixture(
            RootConnectionString,
            (database, _) =>
            {
                createdNames.Add(database);
                firstEntered.SetResult();

                return finishFirst.Task;
            },
            (database, _) =>
            {
                droppedNames.Add(database);

                return Task.CompletedTask;
            },
            () => Task.CompletedTask);

        // Act
        var firstCreation = fixture.CreateDatabaseAsync(cancellationToken: CancellationToken.None);
        await firstEntered.Task;
        var waitingCreation = fixture.CreateDatabaseAsync(cancellation.Token);
        var waitedForLock = !waitingCreation.IsCompleted;
        await cancellation.CancelAsync();
        var observed = await Record.ExceptionAsync(() => waitingCreation);
        var attemptsBeforeFirstCompleted = createdNames.Count;
        finishFirst.SetResult();
        var first = new SqlConnectionStringBuilder(await firstCreation);

        // WHY: Act owns the awaited fixture teardown; the using above only covers an early exit.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        Assert.True(waitedForLock);
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(observed, exactMatch: false)
                .CancellationToken);

        Assert.Equal(1, attemptsBeforeFirstCompleted);
        Assert.Equal([first.InitialCatalog], createdNames);
        Assert.Equal(createdNames, droppedNames);
    }
}
