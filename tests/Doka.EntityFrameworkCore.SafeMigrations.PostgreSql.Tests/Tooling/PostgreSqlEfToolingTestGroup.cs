namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Groups the tests that look at the products of one run of the EF Core tools.</summary>
/// <remarks>
/// WHY: The classes of the group share the run of <see cref="PostgreSqlEfToolingArtifacts" />, and two tools calls
/// must not work in the same project directory at once. A collection is how xUnit hands one fixture instance
/// to several classes and runs them one after another.
/// </remarks>
[CollectionDefinition(Name)]
public sealed class PostgreSqlEfToolingTestGroup : ICollectionFixture<PostgreSqlEfToolingArtifacts>
{
    /// <summary>The name of the collection.</summary>
    public const string Name = "PostgreSQL EF Core tooling";
}
