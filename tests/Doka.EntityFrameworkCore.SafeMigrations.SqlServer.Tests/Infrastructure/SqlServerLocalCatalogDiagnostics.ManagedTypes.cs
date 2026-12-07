namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

internal static partial class SqlServerLocalCatalogDiagnostics
{
    /// <summary>
    /// Checks metadata refusals on the explicit diagnostic engine without bypassing native test gates.
    /// </summary>
    /// <param name="root">The caller-owned administrative session used to create and remove the probe database.</param>
    /// <param name="rootString">The local server connection settings used for the isolated managed-type probes.</param>
    /// <param name="output">The diagnostic directory receiving managed-type guard evidence.</param>
    /// <param name="cancellationToken">The caller's cancellation for this helper operation.</param>
    private static async Task VerifyManagedTypesAsync(
        SqlConnection root,
        string rootString,
        string output,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var database = await CreateDatabaseAsync(root, cancellationToken: cancellationToken);
        try
        {
            var connectionString = SqlServerContainerFixture.BuildTestConnectionString(rootString, database);
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken: cancellationToken);
            await SqlServerScalarProofRegressionTests.VerifyLocalAsync(
                connection,
                connectionString,
                cancellationToken: cancellationToken);

            await ExecuteAsync(
                connection,
                "CREATE TYPE dbo.guard_alias FROM int;",
                cancellationToken: cancellationToken);

            await using var context = new SafeMigrationDbContext(connectionString);
            var catalog = new SqlServerSafeMigrationCatalogSqlBuilder(
                context.GetService<IRelationalTypeMappingSource>(),
                context.GetService<ISqlGenerationHelper>());

            (string Actual, string Expected, bool Matches)[] contracts =
            [
                ("int", "int", true), ("bigint", "int", false),
                ("nvarchar(40)", "nvarchar(40)", true), ("nvarchar(41)", "nvarchar(40)", false),
                ("nvarchar(max)", "nvarchar(max)", true), ("nvarchar(40)", "nvarchar(max)", false),
                ("varbinary(16)", "varbinary(16)", true), ("varbinary(17)", "varbinary(16)", false),
                ("decimal(9,3)", "decimal(9,3)", true), ("decimal(10,3)", "decimal(9,3)", false),
                ("decimal(9,2)", "decimal(9,3)", false), ("datetime2(4)", "datetime2(4)", true),
                ("datetime2(5)", "datetime2(4)", false), ("dbo.guard_alias", "int", false),
                ("missing_column", "int", false), ("missing_table", "int", false),
            ];

            var evidence = new List<string> { "scalar_binding_freshness_boundary_and_cancellation: verified" };
            foreach (var contract in contracts)
            {
                await ExecuteAsync(
                    connection,
                    "DROP TABLE IF EXISTS dbo.managed_types;",
                    cancellationToken: cancellationToken);

                if (contract.Actual != "missing_table")
                {
                    var column = contract.Actual == "missing_column"
                        ? "OtherValue int"
                        : "Value " + contract.Actual;

                    await ExecuteAsync(
                        connection,
                        "CREATE TABLE dbo.managed_types (Id int NOT NULL PRIMARY KEY, " + column + " NULL);",
                        cancellationToken: cancellationToken);
                }

                var intent = new EnsureModelManagedDataIntent(
                    "managed_types",
                    ["Id"],
                    ["int"],
                    ["Id", "Value"],
                    ["int", contract.Expected],
                    new object?[,] { { 1, null } },
                    null,
                    null);

                var guard = catalog.BuildModelManagedDataAnalysisGuard(intent)
                    .Guard;

                await VerifyManagedGuardAsync(
                    connection,
                    guard,
                    contract.Matches,
                    cancellationToken: cancellationToken);

                evidence.Add(contract.Actual + " -> " + contract.Expected + ": " + contract.Matches);
            }

            await ExecuteAsync(
                connection,
                "CREATE TABLE dbo.identity_types (Id int IDENTITY NOT NULL PRIMARY KEY);",
                cancellationToken: cancellationToken);

            ModelManagedDataIntent[] identities =
            [
                new EnsureModelManagedDataIntent(
                    "identity_types",
                    ["Id"],
                    ["int"],
                    ["Id"],
                    ["int"],
                    new object?[,] { { 1 } },
                    null,
                    null),
                new UpdateModelManagedDataIntent(
                    "identity_types",
                    ["Id"],
                    ["int"],
                    new object?[,] { { 1 } },
                    ["Id"],
                    ["int"],
                    new object?[,] { { 1 } },
                    new object?[,] { { 1 } },
                    null,
                    null),
                new DeleteModelManagedDataIntent(
                    "identity_types",
                    ["Id"],
                    ["int"],
                    new object?[,] { { 1 } },
                    ["Id"],
                    ["int"],
                    new object?[,] { { 1 } },
                    null,
                    []),
            ];

            foreach (var intent in identities)
            {
                var guard = catalog.BuildModelManagedDataAnalysisGuard(intent)
                    .Guard;

                await VerifyManagedGuardAsync(
                    connection,
                    guard,
                    intent is not UpdateModelManagedDataIntent,
                    cancellationToken: cancellationToken);

                evidence.Add(
                    intent.GetType()
                        .Name
                    + ": verified");
            }

            await ExecuteAsync(connection, "CREATE SCHEMA audit;", cancellationToken: cancellationToken);
            await ExecuteAsync(
                connection,
                """
                CREATE TABLE dbo.type_principals (Id int NOT NULL PRIMARY KEY, Code bigint
                NOT NULL); CREATE TABLE dbo.type_dependents (ReferenceId int NULL);
                """,
                cancellationToken: cancellationToken);

            (string Mode, bool Matches)[] dependents =
            [
                ("matching", true), ("wrong_type", false), ("missing_column", false),
                ("missing_table", false), ("conflicting", false),
            ];

            foreach (var dependent in dependents)
            {
                await ExecuteAsync(
                    connection,
                    "DROP TABLE IF EXISTS audit.type_dependents;",
                    cancellationToken: cancellationToken);

                if (dependent.Mode != "missing_table")
                {
                    var column = dependent.Mode switch
                    {
                        "missing_column" => "OtherId int",
                        "wrong_type" => "ReferenceId bigint",
                        _ => "ReferenceId int",
                    };

                    await ExecuteAsync(
                        connection,
                        "CREATE TABLE audit.type_dependents (" + column + " NULL);",
                        cancellationToken: cancellationToken);
                }

                var foreignKeys = new List<ExpectedModelManagedDataForeignKeyDefinition>
                {
                    new("type_dependents", ["ReferenceId"], ["Id"]),
                    new("type_dependents", ["ReferenceId"], ["Id"], "audit"),
                };

                if (dependent.Mode == "conflicting")
                {
                    foreignKeys.Add(
                        new ExpectedModelManagedDataForeignKeyDefinition(
                            "type_dependents",
                            ["ReferenceId"],
                            ["Code"],
                            "dbo"));
                }

                var intent = new DeleteModelManagedDataIntent(
                    "type_principals",
                    ["Id"],
                    ["int"],
                    new object?[,] { { 1 } },
                    ["Id", "Code"],
                    ["int", "bigint"],
                    new object?[,] { { 1, 2L } },
                    null,

                    // WHY: Fluent terminal materialization preserves the existing snapshot and enumeration contract.
                    // ReSharper disable once UseCollectionExpression
                    foreignKeys.ToArray());

                var guard = catalog.BuildModelManagedDataAnalysisGuard(intent)
                    .Guard;

                await VerifyManagedGuardAsync(
                    connection,
                    guard,
                    dependent.Matches,
                    cancellationToken: cancellationToken);

                evidence.Add("dependent " + dependent.Mode + ": " + dependent.Matches);
            }

            await File.WriteAllLinesAsync(
                Path.Combine(output, "managed-type-guards.log"),
                evidence,
                cancellationToken: cancellationToken);
        }
        finally
        {
            await DropDatabaseAsync(root, database);
        }
    }

    /// <summary>Fails on missing, NULL or contradictory physical guard evidence.</summary>
    /// <param name="connection">The caller-owned open session containing the current managed-type fixture.</param>
    /// <param name="guard">The generated scalar guard expression evaluated against the physical fixture.</param>
    /// <param name="expected">Whether the physical fixture is expected to satisfy the guard.</param>
    /// <param name="cancellationToken">The caller's cancellation for this helper operation.</param>
    private static async Task VerifyManagedGuardAsync(
        SqlConnection connection,
        string guard,
        bool expected,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT (" + guard + ");";
        var actual = await command.ExecuteScalarAsync(cancellationToken: cancellationToken);
        Assert.NotNull(actual);
        Assert.Equal(
            expected
                ? 1
                : 0,
            Convert.ToInt32(actual, CultureInfo.InvariantCulture));
    }
}
