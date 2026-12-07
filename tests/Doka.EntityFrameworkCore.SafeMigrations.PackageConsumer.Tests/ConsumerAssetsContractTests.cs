namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Verifies that the graph contract reports each kind of deviation and nothing else.</summary>
public sealed class ConsumerAssetsContractTests
{
    private const string Core = "Doka.EntityFrameworkCore.SafeMigrations";

    private static readonly Dictionary<string, string> s_pins = new(StringComparer.Ordinal)
    {
        ["MySqlConnector"] = "2.6.2",
        ["Microsoft.Data.SqlClient"] = "6.1.8",
        ["System.Security.Cryptography.Pkcs"] = "10.0.15",
    };

    /// <summary>Supplies one change of a conforming graph with the one violation it causes.</summary>
    public static TheoryData<string, string, string, string?, string> Deviations => new()
    {
        { "SqlServer", "Design", Core + "/1.0.0", Core + "/1.0.0=project", "not a package: " + Core + "/1.0.0" },
        { "SqlServer", "Design", Core + "/1.0.0", null, "missing: " + Core },
        {
            "SqlServer",
            "Design",
            "",
            "Npgsql.EntityFrameworkCore.PostgreSQL/10.0.4=package",
            "foreign adapter package: Npgsql.EntityFrameworkCore.PostgreSQL"
        },
        {
            "SqlServer",
            "Design",
            "Microsoft.Data.SqlClient/6.1.8",
            "Microsoft.Data.SqlClient/6.1.7=package",
            "not at the reviewed version: Microsoft.Data.SqlClient/6.1.8"
        },
        {
            "SqlServer",
            "Design",
            "System.Security.Cryptography.Pkcs/10.0.15",
            null,
            "not at the reviewed version: System.Security.Cryptography.Pkcs/10.0.15"
        },
        {
            "MySql",
            "Design",
            "MySqlConnector/2.6.2",
            "MySqlConnector/2.6.1=package",
            "not at the reviewed version: MySqlConnector/2.6.2"
        },
        {
            "SqlServer",
            "Design",
            "",
            "Microsoft.EntityFrameworkCore.Tools/10.0.15=package",
            "Microsoft.EntityFrameworkCore.Tools: expected absent"
        },
        {
            "SqlServer",
            "None",
            "",
            "Microsoft.EntityFrameworkCore.Design/10.0.15=package",
            "Microsoft.EntityFrameworkCore.Design: expected absent"
        },
        {
            "SqlServer",
            "DesignWithoutSafeBuildAssets",
            "Microsoft.EntityFrameworkCore.Design/10.0.15",
            null,
            "Microsoft.EntityFrameworkCore.Design: expected present"
        },
        {
            "SqlServer",
            "Tools",
            "Microsoft.EntityFrameworkCore.Tools/10.0.15",
            null,
            "Microsoft.EntityFrameworkCore.Tools: expected present"
        },
    };

    /// <summary>The graph of each adapter and profile, as the packages resolve it, has no violation.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the consumer.</param>
    [Theory]
    [InlineData("MySql", "Design")]
    [InlineData("MySql", "None")]
    [InlineData("PostgreSql", "Tools")]
    [InlineData("Sqlite", "DesignWithoutSafeBuildAssets")]
    [InlineData("SqlServer", "Design")]
    [InlineData("SqlServer", "None")]
    public void FindViolations_AcceptsTheGraphOfTheAdapterAndProfile(
        string provider,
        string profile
    )
    {
        // Arrange
        var libraries = Conforming(provider, profile);

        // Act
        var violations = ConsumerAssetsContract.FindViolations(provider, profile, libraries, s_pins);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>Each deviation is reported on its own.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the consumer.</param>
    /// <param name="removed">The library to take out of the conforming graph, or an empty text.</param>
    /// <param name="added">The library to add as <c>id/version=kind</c>, or null.</param>
    /// <param name="violation">The one violation to report.</param>
    [Theory]
    [MemberData(nameof(Deviations))]
    public void FindViolations_ReportsEachDeviationOnItsOwn(
        string provider,
        string profile,
        string removed,
        string? added,
        string violation
    )
    {
        // Arrange
        var libraries = Conforming(provider, profile);
        _ = libraries.Remove(removed);

        if (added?.Split('=') is [var key, var kind])
        {
            libraries[key] = kind;
        }

        // Act
        var violations = ConsumerAssetsContract.FindViolations(provider, profile, libraries, s_pins);

        // Assert
        Assert.Equal([violation], violations);
    }

    /// <summary>The libraries of an assets file are read with their kind.</summary>
    [Fact]
    public void ReadLibraries_ReadsIdVersionAndKind()
    {
        // Arrange
        const string assets =
            """
            {
              "version": 3,
              "libraries": {
                "MySqlConnector/2.6.2": { "sha512": "x", "type": "package", "path": "mysqlconnector/2.6.2" },
                "Product/1.0.0": { "type": "project", "path": "../Product/Product.csproj" }
              }
            }
            """;

        // Act
        var libraries = ConsumerAssetsContract.ReadLibraries(assets);

        // Assert
        Assert.Equal(2, libraries.Count);
        Assert.Equal("package", libraries["MySqlConnector/2.6.2"]);
        Assert.Equal("project", libraries["Product/1.0.0"]);
    }

    private static Dictionary<string, string> Conforming(
        string provider,
        string profile
    )
    {
        List<string> keys = [Core + "/1.0.0", Core + "." + provider + "/1.0.0"];

        keys.AddRange(
            provider switch
            {
                "MySql" => ["Doka.EntityFrameworkCore.MySql/10.7.1", "MySqlConnector/2.6.2"],
                "PostgreSql" => ["Npgsql.EntityFrameworkCore.PostgreSQL/10.0.4"],
                "Sqlite" =>
                [
                    "Microsoft.EntityFrameworkCore.Sqlite/10.0.15",
                    "Microsoft.EntityFrameworkCore.Sqlite.Core/10.0.15",
                ],
                _ =>
                [
                    "Microsoft.EntityFrameworkCore.SqlServer/10.0.15",
                    "Microsoft.Data.SqlClient/6.1.8",
                    "System.Security.Cryptography.Pkcs/10.0.15",
                ],
            });

        if (profile != PackageConsumerProfile.None)
        {
            keys.Add("Microsoft.EntityFrameworkCore.Design/10.0.15");
        }

        if (profile == PackageConsumerProfile.Tools)
        {
            keys.Add("Microsoft.EntityFrameworkCore.Tools/10.0.15");
        }

        return keys.ToDictionary(static key => key, static _ => "package", StringComparer.Ordinal);
    }
}
