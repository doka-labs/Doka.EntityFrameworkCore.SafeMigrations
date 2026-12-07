namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Checks overlapping native database work and test-local teardown without a speed threshold.</summary>
public sealed class PostgreSqlDatabaseIsolationIntegrationTests : PostgreSqlIntegrationTestBase
{
    /// <summary>Uses the assembly-owned native PostgreSQL fixture.</summary>
    /// <param name="fixture">The shared PostgreSQL container fixture.</param>
    public PostgreSqlDatabaseIsolationIntegrationTests(
        PostgreSqlContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Concurrent owners share SQL identities without leaking data or terminating peer sessions.</summary>
    [Fact]
    public async Task ConcurrentDatabaseOwners_RemainIsolatedDuringEagerCleanup()
    {
        // Arrange
        // WHY: DisposeAsync only releases databases; this synchronous scope disposes the owner's semaphore.
        // ReSharper disable once UseAwaitUsing
        using var firstOwner = new DatabaseOwner(Fixture);

        // WHY: DisposeAsync only releases databases; this synchronous scope disposes the owner's semaphore.
        // ReSharper disable once UseAwaitUsing
        using var secondOwner = new DatabaseOwner(Fixture);
        using var cancellation = new CancellationTokenSource();
        var bothWriting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = 0;
        try
        {
            var connectionStrings = await Task.WhenAll(
                firstOwner.CreateAsync(cancellation.Token),
                secondOwner.CreateAsync(cancellation.Token));

            // Act
            var values = await Task.WhenAll(
                WriteAndReadAsync(connectionStrings[0], 17, cancellation.Token),
                WriteAndReadAsync(connectionStrings[1], 29, cancellation.Token));

            await using var survivor = new NpgsqlConnection(connectionStrings[1]);
            await survivor.OpenAsync(cancellation.Token);

            // WHY: This asynchronous release is the tested act; the using scope separately disposes the semaphore.
            // ReSharper disable once DisposeOnUsingVariable
            await firstOwner.DisposeAsync();
            await using var survivingQuery = survivor.CreateCommand();
            survivingQuery.CommandText = "SELECT value FROM parallel_owner;";
            var remainingValue = Convert.ToInt32(
                await survivingQuery.ExecuteScalarAsync(cancellation.Token),
                CultureInfo.InvariantCulture);

            var firstDatabaseName = new NpgsqlConnectionStringBuilder(connectionStrings[0]).Database;
            await using var absenceQuery = survivor.CreateCommand();
            absenceQuery.CommandText = "SELECT COUNT(*) FROM pg_catalog.pg_database WHERE datname = @database;";
            absenceQuery.Parameters.AddWithValue(
                "database",
                firstDatabaseName
                ?? throw new InvalidOperationException("The first owner has no database name."));

            var releasedDatabaseCount = Convert.ToInt32(
                await absenceQuery.ExecuteScalarAsync(cancellation.Token),
                CultureInfo.InvariantCulture);

            // Assert
            Assert.NotEqual(connectionStrings[0], connectionStrings[1]);
            Assert.Equal(2, Volatile.Read(ref ready));
            Assert.Equal([17, 29], values);
            Assert.Equal(29, remainingValue);
            Assert.Equal(0, releasedDatabaseCount);
        }
        finally
        {
            try
            {
                // WHY: This finally releases the owned databases; the using scope separately disposes the semaphore.
                // ReSharper disable once DisposeOnUsingVariable
                await firstOwner.DisposeAsync();
            }
            finally
            {
                // WHY: This finally releases the owned databases; the using scope separately disposes the semaphore.
                // ReSharper disable once DisposeOnUsingVariable
                await secondOwner.DisposeAsync();
            }
        }

        // Writes the supplied value to its isolated fixture database, then waits for the peer
        // barrier before reading the stored value so both database lifetimes overlap.
        async Task<int> WriteAndReadAsync(
            string connectionString,
            int value,
            CancellationToken cancellationToken
        )
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync(cancellationToken);
                await using var setup = connection.CreateCommand();
                setup.CommandText = "CREATE TABLE parallel_owner (value integer NOT NULL); "
                    + "INSERT INTO parallel_owner (value) VALUES (@value);";

                setup.Parameters.AddWithValue("value", value);
                await setup.ExecuteNonQueryAsync(cancellationToken);

                // WHY: Both sessions must be alive after writes before either read is allowed;
                // the barrier proves overlap without measuring machine-dependent elapsed time.
                // Both awaited invocations share this counter on purpose; it is read only after they finish.
                // ReSharper disable once AccessToModifiedClosure
                if (Interlocked.Increment(ref ready) == 2)
                {
                    bothWriting.TrySetResult(true);
                }

                await bothWriting.Task.WaitAsync(cancellationToken);
                await using var query = connection.CreateCommand();
                query.CommandText = "SELECT value FROM parallel_owner;";

                return Convert.ToInt32(
                    await query.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);
            }
            catch (Exception exception)
            {
                // WHY: A failed owner releases the peer barrier before both real tasks are drained.
                bothWriting.TrySetException(exception);

                throw;
            }
        }
    }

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
