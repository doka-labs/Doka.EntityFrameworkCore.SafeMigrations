namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Checks database ownership and cleanup without constructing a native container.</summary>
public sealed class PostgreSqlDatabaseOwnershipTests
{
    /// <summary>Releasing one test's GUID database leaves the other database owned until final cleanup.</summary>
    [Fact]
    public async Task ReleaseDatabase_DropsOnlyItsOwnedDatabase()
    {
        // Arrange
        var dropped = new List<string>();

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = CreateFixture(dropped);
        var first = await fixture.CreateDatabaseAsync(CancellationToken.None);
        var second = await fixture.CreateDatabaseAsync(CancellationToken.None);
        var firstName = DatabaseName(first);
        var secondName = DatabaseName(second);

        // Act
        await fixture.ReleaseDatabaseAsync(first, CancellationToken.None);
        var droppedBeforeFinalCleanup = dropped.ToArray();

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        Assert.NotEqual(firstName, secondName);
        Assert.StartsWith("sm_", firstName, StringComparison.Ordinal);
        Assert.True(Guid.TryParseExact(firstName[3..], "N", out _));
        Assert.Equal([firstName], droppedBeforeFinalCleanup);
        Assert.Equal([firstName, secondName], dropped);
    }

    /// <summary>Neither a foreign endpoint nor a database outside the ownership ledger may be dropped.</summary>
    /// <param name="foreignEndpoint">Whether to reuse an owned name on a different endpoint.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReleaseDatabase_RejectsForeignOwnership(
        bool foreignEndpoint
    )
    {
        // Arrange
        var dropped = new List<string>();

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = CreateFixture(dropped);
        var owned = await fixture.CreateDatabaseAsync(CancellationToken.None);
        var foreign = new NpgsqlConnectionStringBuilder(owned);
        if (foreignEndpoint)
        {
            foreign.Host = "another-server";
        }
        else
        {
            foreign.Database = "bootstrap";
        }

        // Act
        var observed = await Record.ExceptionAsync(() =>
            fixture.ReleaseDatabaseAsync(foreign.ConnectionString, CancellationToken.None));

        var droppedBeforeFinalCleanup = dropped.ToArray();

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(observed);
        Assert.Contains("not owned", failure.Message, StringComparison.Ordinal);
        Assert.Empty(droppedBeforeFinalCleanup);
        Assert.Equal([DatabaseName(owned)], dropped);
    }

    /// <summary>Failed eager cleanup remains in the fixture ledger and is retried at assembly teardown.</summary>
    [Fact]
    public async Task ReleaseDatabase_RetainsFailedDropForFinalRetry()
    {
        // Arrange
        var attempts = new List<string>();

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new PostgreSqlContainerFixture(
            static (_, _) => Task.CompletedTask,
            (database, _) =>
            {
                attempts.Add(database);
                return attempts.Count == 1
                    ? Task.FromException(new InvalidOperationException("drop sentinel"))
                    : Task.CompletedTask;
            },
            ConnectionString);

        var owned = await fixture.CreateDatabaseAsync(CancellationToken.None);

        // Act
        var observed = await Record.ExceptionAsync(() =>
            fixture.ReleaseDatabaseAsync(owned, CancellationToken.None));

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(observed);
        Assert.Equal("drop sentinel", failure.Message);
        Assert.Equal([DatabaseName(owned), DatabaseName(owned)], attempts);
    }

    /// <summary>A failed CREATE acknowledgement retains its provisional name for idempotent final cleanup.</summary>
    /// <param name="physicalCreateSucceeded">
    /// Whether the server created the database before acknowledgement failed.
    /// </param>
    /// <param name="canceled">Whether the acknowledgement failure is cancellation.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CreateDatabase_RetainsFailedAttemptForFinalCleanup(
        bool physicalCreateSucceeded,
        bool canceled
    )
    {
        // Arrange
        var attempts = new List<string>();
        var dropped = new List<string>();
        var physicalDatabases = new HashSet<string>(StringComparer.Ordinal);
        Exception sentinel = canceled
            ? new OperationCanceledException("CREATE cancellation sentinel")
            : new InvalidOperationException("CREATE acknowledgement sentinel");

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new PostgreSqlContainerFixture(
            (database, _) =>
            {
                attempts.Add(database);
                if (physicalCreateSucceeded)
                {
                    physicalDatabases.Add(database);
                }

                return Task.FromException(sentinel);
            },
            (database, _) =>
            {
                dropped.Add(database);
                physicalDatabases.Remove(database);

                return Task.CompletedTask;
            },
            ConnectionString);

        // Act
        var failure = await Record.ExceptionAsync(() => fixture.CreateDatabaseAsync(CancellationToken.None));
        var physicalDatabasesBeforeCleanup = physicalDatabases.ToArray();

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        Assert.Same(sentinel, failure);
        Assert.Single(attempts);
        Assert.Equal(
            physicalCreateSucceeded
                ? 1
                : 0,
            physicalDatabasesBeforeCleanup.Length);

        Assert.Equal(attempts, dropped);
        Assert.Empty(physicalDatabases);
    }

    /// <summary>A connection-string factory failure must happen before any physical database creation.</summary>
    [Fact]
    public async Task CreateDatabase_FactoryFailureCannotCreateAnUntrackedDatabase()
    {
        // Arrange
        var creations = 0;
        var drops = 0;
        var preparations = 0;
        var sentinel = new InvalidOperationException("connection factory sentinel");

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new PostgreSqlContainerFixture(
            (_, _) =>
            {
                creations++;
                return Task.CompletedTask;
            },
            (_, _) =>
            {
                drops++;
                return Task.CompletedTask;
            },
            _ =>
            {
                preparations++;
                throw sentinel;
            });

        // Act
        var observed = await Record.ExceptionAsync(() =>
            fixture.CreateDatabaseAsync(CancellationToken.None));

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(observed);
        Assert.Same(sentinel, failure);
        Assert.Equal(1, preparations);
        Assert.Equal(0, creations);
        Assert.Equal(0, drops);
    }

    /// <summary>
    /// Cancellation before the lifecycle gate neither registers a lease nor calls creation delegates.
    /// </summary>
    [Fact]
    public async Task CreateDatabase_PreCanceledGateDoesNotRegisterOwnership()
    {
        // Arrange
        var preparations = 0;
        var creations = 0;
        var drops = 0;

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new PostgreSqlContainerFixture(
            (_, _) =>
            {
                creations++;
                return Task.CompletedTask;
            },
            (_, _) =>
            {
                drops++;
                return Task.CompletedTask;
            },
            database =>
            {
                preparations++;
                return ConnectionString(database);
            });

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        var failure = await Record.ExceptionAsync(() => fixture.CreateDatabaseAsync(cancellation.Token));

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal(0, preparations);
        Assert.Equal(0, creations);
        Assert.Equal(0, drops);
    }

    /// <summary>Database and container cleanup failures both survive while every owned database is attempted.</summary>
    [Fact]
    public async Task FinalCleanup_PreservesDatabaseAndContainerFailures()
    {
        // Arrange
        var stages = new List<string>();
        var databaseFailure = new InvalidOperationException("database cleanup sentinel");
        var containerFailure = new InvalidOperationException("container cleanup sentinel");

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new PostgreSqlContainerFixture(
            static (_, _) => Task.CompletedTask,
            (database, _) =>
            {
                stages.Add(database);
                return stages.Count == 1
                    ? Task.FromException(databaseFailure)
                    : Task.CompletedTask;
            },
            ConnectionString,
            disposeContainer: () =>
            {
                stages.Add("container");
                return Task.FromException(containerFailure);
            });

        var first = await fixture.CreateDatabaseAsync(CancellationToken.None);
        var second = await fixture.CreateDatabaseAsync(CancellationToken.None);

        // Act
        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        var observed = await Record.ExceptionAsync(async () => await fixture.DisposeAsync());

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(observed);
        var retainedFailures = Assert
            .IsType<AggregateException>(failure.InnerException)
            .Flatten()
            .InnerExceptions;

        Assert.Equal([DatabaseName(first), DatabaseName(second), "container"], stages);
        Assert.Equal(2, retainedFailures.Count);
        Assert.Contains(databaseFailure, retainedFailures);
        Assert.Contains(containerFailure, retainedFailures);
    }

    /// <summary>Independent test instances eagerly release only their own databases.</summary>
    [Fact]
    public async Task TestCleanup_DoesNotReleaseAnotherTestInstance()
    {
        // Arrange
        var dropped = new List<string>();

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = CreateFixture(dropped);

        // WHY: DisposeAsync only releases databases; this synchronous scope disposes the owner's semaphore.
        // ReSharper disable once UseAwaitUsing
        using var firstOwner = new DatabaseOwner(fixture);

        // WHY: DisposeAsync only releases databases; this synchronous scope disposes the owner's semaphore.
        // ReSharper disable once UseAwaitUsing
        using var secondOwner = new DatabaseOwner(fixture);
        var databases = await Task.WhenAll(
            firstOwner.CreateAsync(
                cancellationToken: CancellationToken.None),
            secondOwner.CreateAsync(
                cancellationToken: CancellationToken.None));

        // Act
        // WHY: This asynchronous release is the tested act; the using scope separately disposes the semaphore.
        // ReSharper disable once DisposeOnUsingVariable
        await firstOwner.DisposeAsync();
        var droppedBeforeOtherTestCleanup = dropped.ToArray();

        // WHY: This asynchronous release is the tested act; the using scope separately disposes the semaphore.
        // ReSharper disable once DisposeOnUsingVariable
        await secondOwner.DisposeAsync();

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        Assert.Equal([DatabaseName(databases[0])], droppedBeforeOtherTestCleanup);
        Assert.Equal([DatabaseName(databases[0]), DatabaseName(databases[1])], dropped);
    }

    /// <summary>A failed test-local drop does not prevent releasing its other databases or final retry.</summary>
    [Fact]
    public async Task TestCleanup_AttemptsRemainingDatabasesAndRetainsFailure()
    {
        // Arrange
        var attempts = new List<string>();

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new PostgreSqlContainerFixture(
            static (_, _) => Task.CompletedTask,
            (database, _) =>
            {
                attempts.Add(database);
                return attempts.Count == 1
                    ? Task.FromException(new InvalidOperationException("test cleanup sentinel"))
                    : Task.CompletedTask;
            },
            ConnectionString);

        // WHY: DisposeAsync only releases databases; this synchronous scope disposes the owner's semaphore.
        // ReSharper disable once UseAwaitUsing
        using var owner = new DatabaseOwner(fixture);
        var first = await owner.CreateAsync(cancellationToken: CancellationToken.None);
        var second = await owner.CreateAsync(cancellationToken: CancellationToken.None);

        // Act
        // WHY: This asynchronous release is the tested act; the using scope separately disposes the semaphore.
        // ReSharper disable once DisposeOnUsingVariable
        var observed = await Record.ExceptionAsync(async () => await owner.DisposeAsync());
        var attemptsBeforeFinalCleanup = attempts.ToArray();

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        var failure = Assert.IsType<AggregateException>(observed);
        Assert.Equal(
            "test cleanup sentinel",
            Assert.Single(failure.InnerExceptions)
                .Message);

        Assert.Equal([DatabaseName(first), DatabaseName(second)], attemptsBeforeFinalCleanup);
        Assert.Equal([DatabaseName(first), DatabaseName(second), DatabaseName(first)], attempts);
    }

    /// <summary>Cancellation while waiting for a lifecycle operation cannot acquire or leak a database.</summary>
    [Fact]
    public async Task CreateDatabase_CanceledWaitDoesNotLeakOwnership()
    {
        // Arrange
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var created = new List<string>();
        var dropped = new List<string>();

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new PostgreSqlContainerFixture(
            async (database, _) =>
            {
                created.Add(database);
                entered.TrySetResult(true);
                await release.Task;
            },
            (database, _) =>
            {
                dropped.Add(database);
                return Task.CompletedTask;
            },
            ConnectionString);

        using var cancellation = new CancellationTokenSource();
        var canceledObservation = Task.FromResult<Exception?>(null);
        Exception? primaryFailure = null;
        Exception? failure;

        // Act
        var first = fixture.CreateDatabaseAsync(CancellationToken.None);
        try
        {
            await Task.WhenAny(entered.Task, first);
            if (!entered.Task.IsCompleted)
            {
                await first;

                throw new InvalidOperationException(
                    "The database owner completed without entering its create callback.");
            }

            await entered.Task;
            var canceled = fixture.CreateDatabaseAsync(cancellation.Token);
            canceledObservation = Record
                .ExceptionAsync(() => canceled)
                .AsTask();

            await cancellation.CancelAsync();
            failure = await canceledObservation;
        }
        catch (Exception exception)
        {
            primaryFailure = exception;

            throw;
        }
        finally
        {
            await OwnedTestOperationCleanup.CompleteAsync(
                primaryFailure,
                Task.WhenAll(first, canceledObservation),
                () =>
                {
                    release.TrySetResult(true);

                    return Task.CompletedTask;
                },
                cancellation);
        }

        var owned = await first;

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal([DatabaseName(owned)], created);
        Assert.Equal(created, dropped);
    }

    /// <summary>A completed test owner cannot allocate a database after its cleanup boundary.</summary>
    [Fact]
    public async Task TestCleanup_RejectsDatabaseCreationAfterCompletion()
    {
        // Arrange
        var creations = 0;

        // WHY: Act owns async fixture teardown; this using only releases its synchronizer on early exit.
        // ReSharper disable once UseAwaitUsing
        using var fixture = new PostgreSqlContainerFixture(
            (_, _) =>
            {
                creations++;
                return Task.CompletedTask;
            },
            static (_, _) => Task.CompletedTask,
            ConnectionString);

        // WHY: DisposeAsync only releases databases; this synchronous scope disposes the owner's semaphore.
        // ReSharper disable once UseAwaitUsing
        using var owner = new DatabaseOwner(fixture);

        // WHY: This release arranges the completed owner; the using scope separately disposes the semaphore.
        // ReSharper disable once DisposeOnUsingVariable
        await owner.DisposeAsync();

        // Act
        var observed = await Record.ExceptionAsync(() => owner.CreateAsync(
            CancellationToken.None));

        // WHY: This asynchronous teardown is the tested act; the using scope only releases the synchronizer.
        // ReSharper disable once DisposeOnUsingVariable
        await fixture.DisposeAsync();

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(observed);
        Assert.Contains("completed test", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, creations);
    }

    /// <summary>Recreating a leased database drops and creates exactly that database and keeps it owned.</summary>
    [Fact]
    public async Task RecreateDatabase_DropsAndCreatesTheLeasedDatabaseAndKeepsItOwned()
    {
        // Arrange
        var events = new List<string>();
        await using var fixture = new PostgreSqlContainerFixture(
            (database, _) =>
            {
                events.Add("create " + database);

                return Task.CompletedTask;
            },
            (database, _) =>
            {
                events.Add("drop " + database);

                return Task.CompletedTask;
            },
            ConnectionString);

        var lease = await fixture.CreateDatabaseAsync(CancellationToken.None);
        var name = DatabaseName(lease);
        events.Clear();

        // Act
        await fixture.RecreateDatabaseAsync(lease, CancellationToken.None);
        var eventsAfterRecreate = events.ToArray();
        await fixture.ReleaseDatabaseAsync(lease, CancellationToken.None);

        // Assert
        Assert.Equal(["drop " + name, "create " + name], eventsAfterRecreate);
        Assert.Equal(["drop " + name, "create " + name, "drop " + name], events);
    }

    /// <summary>Recreating and running a script refuse a database this fixture did not lease.</summary>
    [Fact]
    public async Task RecreateAndClientScript_RefuseAnUnownedDatabaseWithoutTouchingIt()
    {
        // Arrange
        var dropped = new List<string>();
        await using var fixture = CreateFixture(dropped);
        var foreign = ConnectionString("sm_not_leased");

        // Act
        var recreateFailure = await Record.ExceptionAsync(() => fixture.RecreateDatabaseAsync(
            foreign,
            CancellationToken.None));

        var scriptFailure = await Record.ExceptionAsync(() => fixture.RunClientScriptAsync(
            foreign,
            "SELECT 1;",
            CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(recreateFailure);
        Assert.IsType<InvalidOperationException>(scriptFailure);
        Assert.Empty(dropped);
    }

    private static PostgreSqlContainerFixture CreateFixture(
        List<string> dropped
    ) => new(
        static (_, _) => Task.CompletedTask,
        (database, _) =>
        {
            dropped.Add(database);
            return Task.CompletedTask;
        },
        ConnectionString);

    private static string ConnectionString(
        string database
    ) => new NpgsqlConnectionStringBuilder
    {
        Host = "127.0.0.1",
        Database = database,
        Pooling = false,
    }.ConnectionString;

    private static string DatabaseName(
        string connectionString
    ) => new NpgsqlConnectionStringBuilder(connectionString).Database
        ?? throw new InvalidOperationException("The fake fixture did not assign a database.");

    private sealed class DatabaseOwner : PostgreSqlIntegrationTestBase
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        public DatabaseOwner(
            PostgreSqlContainerFixture fixture
        ) : base(fixture) { }

        /// <summary>Creates an isolated database owned by this test-local lifetime.</summary>
        /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
        /// <returns>The asynchronous fixture operation or observation.</returns>
        public Task<string> CreateAsync(
            CancellationToken cancellationToken
        ) => CreateDatabaseAsync(cancellationToken);
    }
}
