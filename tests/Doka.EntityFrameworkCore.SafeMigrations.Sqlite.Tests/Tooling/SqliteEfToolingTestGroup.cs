namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Groups the tests that look at the products of one run of the EF Core tools.</summary>
/// <remarks>
/// WHY: The classes of the group share the run of <see cref="SqliteEfToolingArtifacts" />; a collection is how
/// xUnit hands one fixture instance to several classes.
/// </remarks>
[CollectionDefinition(Name)]
public sealed class SqliteEfToolingTestGroup : ICollectionFixture<SqliteEfToolingArtifacts>
{
    /// <summary>The name of the collection.</summary>
    public const string Name = "SQLite EF Core tooling";
}
