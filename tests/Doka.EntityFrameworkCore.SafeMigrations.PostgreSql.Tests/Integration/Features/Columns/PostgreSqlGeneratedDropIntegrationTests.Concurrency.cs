namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Verifies PostgreSQL Generated Drop Integration contracts in independently owned test state.</summary>
public sealed partial class PostgreSqlGeneratedDropIntegrationTests
{
    /// <summary>
    /// A generated dependency committed while DROP waits must be reclassified under the acquired owner lock.
    /// </summary>
    [Fact]
    public async Task ConcurrentGeneratedAdditionCannotBeSilentlyRemovedBySourceDrop()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE generated_drop(source integer, unrelated integer); "
            + "INSERT INTO generated_drop VALUES(2,9);",
            cancellationToken: CancellationToken.None);

        await using var writer = new NpgsqlConnection(connectionString);
        await writer.OpenAsync(TestContext.Current.CancellationToken);
        await using var transaction = await writer.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var add = writer.CreateCommand();
        add.CommandText = "ALTER TABLE generated_drop ADD COLUMN derived integer "
            + "GENERATED ALWAYS AS(source+1) STORED;";

        await add.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        await using var context = CreateContext(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken: TestContext.Current.CancellationToken);
        var dropPid = Assert.IsType<NpgsqlConnection>(context.Database.GetDbConnection())
            .ProcessID;

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("source", "generated_drop");
        using var cancellation = new CancellationTokenSource();

        // Act
        var failure = await PostgreSqlOwnedConcurrentAttempt.RunAsync(
            cancellationToken => ExecuteOperationsAsync(context, builder.Operations, cancellationToken),
            (pending, cancellationToken) => WaitForDropOwnerLockAsync(
                connectionString,
                dropPid,
                pending,
                cancellationToken),
            transaction.CommitAsync,
            () => transaction.RollbackAsync(CancellationToken.None),
            cancellation,
            cancellation.Token);

        // Assert
        Assert.Equal(
            "P1001",
            Assert.IsType<PostgresException>(failure)
                .SqlState);

        Assert.Equal(
            "2:9:3",
            await ScalarStringAsync(
                connectionString,
                "SELECT source::text || ':' || unrelated::text || ':' || derived::text FROM generated_drop;",
                cancellationToken: cancellation.Token));
    }

    /// <summary>Coordinates on native lock state instead of a CPU-dependent delay or runtime threshold.</summary>
    private static async Task WaitForDropOwnerLockAsync(
        string connectionString,
        int processId,
        Task pending,
        CancellationToken cancellationToken
    )
    {
        await using var observer = new NpgsqlConnection(connectionString);
        await observer.OpenAsync(cancellationToken);
        await using var command = observer.CreateCommand();
        command.CommandText = """
        SELECT EXISTS(SELECT 1 FROM pg_catalog.pg_locks WHERE pid=$1
        AND relation='generated_drop'::regclass
        AND mode='AccessExclusiveLock'
        AND NOT granted);
        """;

        command.Parameters.AddWithValue(processId);
        while (!pending.IsCompleted)
        {
            if (await command.ExecuteScalarAsync(cancellationToken) is true)
            {
                return;
            }

            await Task.Delay(10, cancellationToken);
        }

        throw new InvalidOperationException("The native DROP completed before acquiring its conflicting owner lock.");
    }
}
