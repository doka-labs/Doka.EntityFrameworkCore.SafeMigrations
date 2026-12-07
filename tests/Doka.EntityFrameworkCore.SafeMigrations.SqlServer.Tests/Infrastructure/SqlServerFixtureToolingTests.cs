namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Verifies the fixture's database reservation, version mapping and lease check without a server.</summary>
public sealed class SqlServerFixtureToolingTests
{
    private const string RootConnectionString =
        "Server=127.0.0.1,1433;User ID=sa;Password=unused;TrustServerCertificate=True";

    /// <summary>The tag of each supported image maps to the major version its server reports.</summary>
    /// <param name="image">The image reference.</param>
    /// <param name="expected">The major version of that release.</param>
    [Theory]
    [InlineData("mcr.microsoft.com/mssql/server:2019-latest", 15)]
    [InlineData("mcr.microsoft.com/mssql/server:2022-latest", 16)]
    [InlineData("mcr.microsoft.com/mssql/server:2025-latest", 17)]
    [InlineData(
        "mcr.microsoft.com/mssql/server:2022-latest@sha256:"
        + "11927f5edc5122658e90b3a80ee36e8aef779310bf771415c1d89271859c73fd",
        16)]
    [InlineData("registry.example:5000/mssql/server:2025-CU1-ubuntu-24.04", 17)]
    public void ExpectedMajorVersionOf_MapsTheReleaseOfTheTag(
        string image,
        int expected
    )
    {
        // Arrange
        var reference = image;

        // Act
        var major = SqlServerContainerFixture.ExpectedMajorVersionOf(reference);

        // Assert
        Assert.Equal(expected, major);
    }

    /// <summary>An image whose tag names no known release is reported instead of guessed.</summary>
    /// <param name="image">The image reference.</param>
    [Theory]
    [InlineData("mcr.microsoft.com/mssql/server:latest")]
    [InlineData("mcr.microsoft.com/mssql/server:2017-latest")]
    [InlineData("mcr.microsoft.com/mssql/server")]
    public void ExpectedMajorVersionOf_WithAnUnknownRelease_Throws(
        string image
    )
    {
        // Arrange
        var reference = image;

        // Act
        var failure = Record.Exception(() => SqlServerContainerFixture.ExpectedMajorVersionOf(reference));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    /// <summary>A reserved database is owned and dropped at the end, but never created by the fixture.</summary>
    [Fact]
    public async Task ReserveDatabaseAsync_OwnsTheNameWithoutCreatingTheDatabase()
    {
        // Arrange
        var events = new List<string>();
        var fixture = CreateFixture(events);

        // Act
        var connectionString = await fixture.ReserveDatabaseAsync(CancellationToken.None);
        var eventsAfterReservation = events.ToArray();
        await fixture.DisposeAsync();

        // Assert
        var database = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        Assert.StartsWith("sm_", database, StringComparison.Ordinal);
        Assert.Empty(eventsAfterReservation);
        Assert.Equal(["drop " + database, "container"], events);
    }

    /// <summary>A script for a database the fixture does not own is refused.</summary>
    [Fact]
    public async Task RunClientScriptAsync_ForAnUnownedDatabase_Throws()
    {
        // Arrange
        var events = new List<string>();
        await using var fixture = CreateFixture(events);
        var foreign = SqlServerContainerFixture.BuildTestConnectionString(RootConnectionString, "master");

        // Act
        var failure = await Record.ExceptionAsync(() => fixture.RunClientScriptAsync(
            foreign,
            "SELECT 1;",
            CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Empty(events);
    }

    /// <summary>A script for an owned database needs a started container and says so.</summary>
    [Fact]
    public async Task RunClientScriptAsync_WithoutAStartedContainer_Throws()
    {
        // Arrange
        var events = new List<string>();
        await using var fixture = CreateFixture(events);
        var owned = await fixture.ReserveDatabaseAsync(CancellationToken.None);

        // Act
        var failure = await Record.ExceptionAsync(() => fixture.RunClientScriptAsync(
            owned,
            "SELECT 1;",
            CancellationToken.None));

        // Assert
        var exception = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("no started container", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A fixture built from callbacks has no image and reports that instead of a version.</summary>
    [Fact]
    public async Task ExpectedMajorVersion_WithoutAnImage_Throws()
    {
        // Arrange
        var events = new List<string>();
        await using var fixture = CreateFixture(events);

        Exception? failure = null;

        // Act
        try
        {
            _ = fixture.ExpectedMajorVersion;
        }
        catch (InvalidOperationException exception)
        {
            failure = exception;
        }

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    private static SqlServerContainerFixture CreateFixture(
        List<string> events
    ) => new(
        RootConnectionString,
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
        () =>
        {
            events.Add("container");

            return Task.CompletedTask;
        });
}
