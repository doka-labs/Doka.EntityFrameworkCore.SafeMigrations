namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Checks extension visibility, rollback and ownership on the native provider.</summary>
public sealed class SqlServerTransactionalExtensionTests : SqlServerIntegrationTestBase
{
    /// <summary>Uses the shared server with an isolated database per test.</summary>
    public SqlServerTransactionalExtensionTests(
        SqlServerContainerFixture fixture
    ) : base(fixture) { }

    [SqlServerLiveFact]
    public async Task ExecuteAsync_ReplayInTransaction_RollsBackInstallation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var services = SqlServerExtensionTests.CreateServices();
        await using var context = SqlServerExtensionTests.CreateContext(services, connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var operations = TransactionalExtensionContract.CreateStream(context);
        var runner = context.GetService<ISafeMigrationRunner>();
        var options = new SafeMigrationRunOptions("probe");
        var before = await runner.AnalyzeAsync(context, operations, options, cancellationToken);
        var command = TransactionalExtensionContract.GenerateSingle(context, operations);
        var connection = context.GetService<IRelationalConnection>();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Act
        // WHY: Replaying the same CREATE in the active transaction must see the uncommitted installation,
        // and the rollback must leave no installation behind for the following verification.
        await command.ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        await command.ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        var installed = await TransactionalExtensionContract.InspectAsync(context, cancellationToken);
        await transaction.RollbackAsync(cancellationToken);
        var after = await runner.VerifyAsync(context, operations, options, cancellationToken);

        // Assert
        Assert.Equal(
            SafeMigrationAction.Apply,
            Assert.Single(before.Assessments)
                .Action);

        Assert.Equal(SafeMigrationExtensionState.Present, installed.State);
        Assert.Equal(SafeMigrationReportStatus.Blocked, after.Status);
        Assert.Equal(
            SafeMigrationObservedState.Missing,
            Assert.Single(after.Assessments)
                .ObservedState);
    }

    [SqlServerLiveFact]
    public async Task ExecuteAsync_ForeignDefinition_RejectsRemoval()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var services = SqlServerExtensionTests.CreateServices();
        await using var context = SqlServerExtensionTests.CreateContext(services, connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("CREATE TABLE sm_guard (foreign_id INT)", cancellationToken);
        var removal = TransactionalExtensionContract.CreateStream(context, remove: true);
        var command = TransactionalExtensionContract.GenerateSingle(context, removal);
        var connection = context.GetService<IRelationalConnection>();

        // Act
        var error = await Record.ExceptionAsync(() => command.ExecuteNonQueryAsync(
            connection,
            cancellationToken: cancellationToken));

        var observed = await TransactionalExtensionContract.InspectAsync(context, cancellationToken);

        // Assert
        Assert.Contains(
            "observed Different",
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.Equal(SafeMigrationExtensionState.Different, observed.State);
    }

    [SqlServerLiveFact]
    public async Task ExecuteAsync_MatchingDefinition_RemovesOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var services = SqlServerExtensionTests.CreateServices();
        await using var context = SqlServerExtensionTests.CreateContext(services, connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = context.GetService<IRelationalConnection>();
        var install = TransactionalExtensionContract.GenerateSingle(
            context,
            TransactionalExtensionContract.CreateStream(context));

        await install.ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        var removal = TransactionalExtensionContract.CreateStream(context, remove: true);
        var drop = TransactionalExtensionContract.GenerateSingle(context, removal);
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        // WHY: The second DROP would fail if replay did not inspect the actual catalog.
        await drop.ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        await drop.ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        var report = await runner.VerifyAsync(
            context,
            removal,
            new SafeMigrationRunOptions("probe"),
            cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.True(
            Assert.Single(report.Assessments)
                .PostconditionSatisfied);
    }
}
