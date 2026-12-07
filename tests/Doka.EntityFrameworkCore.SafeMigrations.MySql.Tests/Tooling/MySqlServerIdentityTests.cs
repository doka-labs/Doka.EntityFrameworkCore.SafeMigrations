namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Verifies that the server behind the fixture is the one the pinned image names.</summary>
public sealed class MySqlServerIdentityTests : MySqlIntegrationTestBase
{
    /// <summary>Uses the assembly-owned engine fixture.</summary>
    /// <param name="fixture">The assembly-owned MySQL or MariaDB container fixture.</param>
    public MySqlServerIdentityTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>The server reports the family and the version the fixture was configured with.</summary>
    [Fact]
    public async Task ServerReportsTheConfiguredEngineAndVersion()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var answer = await ScalarStringAsync(
            database,
            "SELECT CONCAT(VERSION(), '\t', @@version_comment);",
            TestContext.Current.CancellationToken);

        var version = ServerIdentity.ReadVersion(Fixture.Engine, answer);

        // Assert
        Assert.Equal(Fixture.EngineVersion, version);
    }
}
