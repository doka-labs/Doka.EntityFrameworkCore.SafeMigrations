namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Verifies that the server behind the fixture is the release the pinned image names.</summary>
public sealed class SqlServerServerIdentityTests : SqlServerIntegrationTestBase
{
    /// <summary>Uses the assembly-owned container fixture.</summary>
    /// <param name="fixture">The assembly-owned SQL Server container fixture.</param>
    public SqlServerServerIdentityTests(
        SqlServerContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>The server reports the major version of the release the image tag names.</summary>
    /// <remarks>
    /// WHY: The year in an image tag is a label, not evidence. The major version and the full product version
    /// the server reports must both agree with it.
    /// </remarks>
    [SqlServerLiveFact]
    public async Task ServerReportsTheConfiguredMajorVersion()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        string answer;

        // Act
        await using (var connection = new SqlConnection(database))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT CONCAT(
                    CONVERT(varchar(10), SERVERPROPERTY('ProductMajorVersion')),
                    ':',
                    CONVERT(varchar(30), SERVERPROPERTY('ProductVersion')));
                """;

            answer = Convert.ToString(
                    await command.ExecuteScalarAsync(TestContext.Current.CancellationToken),
                    CultureInfo.InvariantCulture)
                ?? string.Empty;
        }

        var major = ServerIdentity.ReadVersion("sqlserver", answer);

        // Assert
        Assert.Equal(Fixture.ExpectedMajorVersion.ToString(CultureInfo.InvariantCulture), major);
    }
}
