namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

public sealed partial class MySqlExtensionTests
{
    [Fact]
    public async Task ExecuteNonQuery_SynchronousHandler_VerifiesInstalledTable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString, "sync");
        await context.Database.OpenConnectionAsync(cancellationToken);
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var command = Assert.Single(generator.Generate(Stream(), context.Model));
        var connection = context.GetService<IRelationalConnection>();

        // Act
        // WHY: This exercises EF's synchronous command contract independently of the async handler.
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        command.ExecuteNonQuery(connection);
        var state = await ProbeHandler.ReadAsync(context, cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationExtensionState.Present, state);
    }

    [Fact]
    public async Task ExecuteNonQuery_AsyncOnlyHandler_RejectsBeforeGroupDdl()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var command = Assert.Single(generator.Generate(Stream(), context.Model));
        var connection = context.GetService<IRelationalConnection>();

        // Act
        // WHY: Only synchronous dispatch can expose an accidental blocking bridge.
        var failure = Record.Exception(() => command.ExecuteNonQuery(connection));
        var state = await ProbeHandler.ReadAsync(context, cancellationToken);

        // Assert
        Assert.Contains(
            "asynchronous migration",
            Assert.IsType<NotSupportedException>(failure)
                .Message);

        Assert.Equal(SafeMigrationExtensionState.Absent, state);
    }
}
