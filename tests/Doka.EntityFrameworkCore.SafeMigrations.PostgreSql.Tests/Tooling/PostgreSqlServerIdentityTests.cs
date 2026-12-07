namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Verifies that the server behind the fixture is the one the pinned image names.</summary>
public sealed class PostgreSqlServerIdentityTests : PostgreSqlIntegrationTestBase
{
    /// <summary>Uses the assembly-owned container fixture.</summary>
    /// <param name="fixture">The assembly-owned PostgreSQL container fixture.</param>
    public PostgreSqlServerIdentityTests(
        PostgreSqlContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>The server reports the version the fixture was configured with.</summary>
    [Fact]
    public async Task ServerReportsTheConfiguredVersion()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var answer = await ScalarStringAsync(database, "SELECT version();", TestContext.Current.CancellationToken);
        var version = ServerIdentity.ReadVersion("postgres", answer);

        // Assert
        Assert.Equal(Fixture.EngineVersion, version);
    }
}
