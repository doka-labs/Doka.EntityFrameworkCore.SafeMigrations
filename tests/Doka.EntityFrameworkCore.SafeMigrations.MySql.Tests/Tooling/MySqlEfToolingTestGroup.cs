namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Groups the tests that look at the products of one run of the EF Core tools.</summary>
/// <remarks>
/// WHY: The classes of the group share the run of <see cref="MySqlEfToolingArtifacts" />, and two tools calls
/// must not work in the same project directory at once. A collection is how xUnit hands one fixture instance
/// to several classes and runs them one after another.
/// </remarks>
[CollectionDefinition(Name)]
public sealed class MySqlEfToolingTestGroup : ICollectionFixture<MySqlEfToolingArtifacts>
{
    /// <summary>The name of the collection.</summary>
    public const string Name = "MySQL EF Core tooling";
}
