namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Verifies that a migration the tools scaffolded can be executed by the running test process.</summary>
[Collection(SqliteEfToolingTestGroup.Name)]
public sealed class SqliteScaffoldedMigrationLoadingTests
{
    private const string ProjectName = "Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests";
    private const string Provider = "Microsoft.EntityFrameworkCore.Sqlite";
    private readonly SqliteEfToolingArtifacts _artifacts;

    /// <summary>Receives the products of the shared tools run.</summary>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public SqliteScaffoldedMigrationLoadingTests(
        SqliteEfToolingArtifacts artifacts
    )
    {
        _artifacts = artifacts;
    }

    /// <summary>The scaffolded operations are objects of the SafeMigrations types of the running process.</summary>
    [Fact]
    public async Task ScaffoldedMigrationYieldsOperationsOfTheLoadedSafeMigrationsTypes()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var assembly = ScaffoldedMigrationAssembly.PathOf(run.WorkspaceRoot, ProjectName);

        // Act
        var operations = ScaffoldedMigrationAssembly.ReadUpOperations(assembly, "SqliteStrictToolingProbe", Provider);

        // Assert
        Assert.Contains(operations, static operation => operation is SafeMigrationOperation);
        Assert.DoesNotContain(operations, static operation => operation is CreateTableOperation);
    }

    /// <summary>A migration name the workspace build does not contain is reported, not answered with nothing.</summary>
    [Fact]
    public async Task UnknownMigrationNameIsRejected()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var assembly = ScaffoldedMigrationAssembly.PathOf(run.WorkspaceRoot, ProjectName);

        // Act
        var exception = Record.Exception(()
            => ScaffoldedMigrationAssembly.ReadUpOperations(assembly, "MissingProbe", Provider));

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("found 0", failure.Message, StringComparison.Ordinal);
    }
}
