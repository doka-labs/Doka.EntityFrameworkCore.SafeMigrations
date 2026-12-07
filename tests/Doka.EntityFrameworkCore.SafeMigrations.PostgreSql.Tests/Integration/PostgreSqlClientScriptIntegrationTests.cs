namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Verifies how the fixture runs scripts through <c>psql</c> and recreates a database.</summary>
public sealed class PostgreSqlClientScriptIntegrationTests : PostgreSqlIntegrationTestBase
{
    /// <summary>Uses the assembly-owned container fixture.</summary>
    /// <param name="fixture">The assembly-owned PostgreSQL container fixture.</param>
    public PostgreSqlClientScriptIntegrationTests(
        PostgreSqlContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>A script with several statements and a dollar-quoted block runs in the leased database.</summary>
    [Fact]
    public async Task RunClientScriptAsync_RunsEveryStatementInTheLeasedDatabase()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        const string script = """
            CREATE TABLE client_script (id integer NOT NULL PRIMARY KEY, label varchar(20) NOT NULL);
            DO $$
            BEGIN
                INSERT INTO client_script (id, label) VALUES (1, 'first');
                INSERT INTO client_script (id, label) VALUES (2, 'second');
            END
            $$;
            """;

        // Act
        var result = await Fixture.RunClientScriptAsync(
            connectionString,
            script,
            TestContext.Current.CancellationToken);

        var rows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM client_script;",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(2, rows);
    }

    /// <summary>The client stops at a failed statement and reports the failure through its exit code.</summary>
    [Fact]
    public async Task RunClientScriptAsync_StopsAtAFailedStatement()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        const string script = """
            CREATE TABLE before_failure (id integer NOT NULL PRIMARY KEY);
            DO $$ BEGIN RAISE EXCEPTION 'expected script failure'; END $$;
            CREATE TABLE after_failure (id integer NOT NULL PRIMARY KEY);
            """;

        // Act
        var result = await Fixture.RunClientScriptAsync(
            connectionString,
            script,
            TestContext.Current.CancellationToken);

        var created = await ScalarIntAsync(
            connectionString,
            """
            SELECT COUNT(*) FROM information_schema.tables
            WHERE table_schema = 'public' AND table_name IN ('before_failure', 'after_failure');
            """,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("expected script failure", result.Output, StringComparison.Ordinal);
        Assert.Equal(1, created);
    }

    /// <summary>Recreating a database empties it and keeps its lease usable.</summary>
    [Fact]
    public async Task RecreateDatabaseAsync_EmptiesTheDatabaseAndKeepsTheLease()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE recreated (id integer NOT NULL PRIMARY KEY);",
            TestContext.Current.CancellationToken);

        // Act
        await Fixture.RecreateDatabaseAsync(connectionString, TestContext.Current.CancellationToken);
        var tables = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'public';",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, tables);
    }

    /// <summary>A connection string the fixture did not issue is refused before anything runs.</summary>
    [Fact]
    public async Task ClientScriptAndRecreate_RefuseALeaseOfAnotherOwner()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        var foreign = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" }.ConnectionString;

        // Act
        var scriptFailure = await Record.ExceptionAsync(() => Fixture.RunClientScriptAsync(
            foreign,
            "CREATE TABLE refused (id integer);",
            TestContext.Current.CancellationToken));

        var recreateFailure = await Record.ExceptionAsync(() => Fixture.RecreateDatabaseAsync(
            foreign,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(scriptFailure);
        Assert.IsType<InvalidOperationException>(recreateFailure);
    }

    /// <summary>The fixture exposes the version it resolved its image for.</summary>
    [Fact]
    public async Task EngineVersion_MatchesTheRunningServer()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var serverVersion = await ScalarStringAsync(
            connectionString,
            "SHOW server_version;",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.StartsWith(Fixture.EngineVersion, serverVersion, StringComparison.Ordinal);
    }
}
