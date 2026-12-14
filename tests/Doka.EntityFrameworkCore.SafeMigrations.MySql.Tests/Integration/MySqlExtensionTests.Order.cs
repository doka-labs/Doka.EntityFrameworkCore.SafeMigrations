namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

public sealed partial class MySqlExtensionTests
{
    [Fact]
    public async Task ExecuteAsync_StandardOperationsAroundGroup_PreservesBothOrdinals()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateTableIfNotExists("first_table", static table => new { Id = table.Column<int>(type: "int") });
        builder.Operations.AddRange(Stream());
        builder.CreateTableIfNotExists("last_table", static table => new { Id = table.Column<int>(type: "int") });

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken);
        var tables = await context
            .Database
            .SqlQueryRaw<string>(
                """
                SELECT table_name AS Value FROM information_schema.tables
                WHERE table_schema = DATABASE() AND table_name IN ('first_table', 'sm_probe', 'last_table')
                ORDER BY table_name
                """)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(["first_table", "last_table", "sm_probe"], tables);
    }

    [Fact]
    public async Task AnalyzeAsync_StandardOperationAfterExtension_DefersUntilCatalogCanBeObserved()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.Operations.AddRange(Stream());
        builder.CreateTableIfNotExists("sm_probe", static table => new { id = table.Column<int>(type: "int") });
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("ordered"),
            cancellationToken);

        var state = await ProbeHandler.ReadAsync(context, cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, report.Status);
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, report.Assessments[1].Action);
        Assert.Equal(SafeMigrationExtensionState.Absent, state);
    }

    [Theory]
    [InlineData("unknown", "observed Unknown")]
    [InlineData("prerequisite", "Missing prerequisite.")]
    public async Task ExecuteAsync_UnqualifiedGroup_DoesNotInstall(
        string scenario,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString, scenario);
        await context.Database.OpenConnectionAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ExecuteOperationsAsync(context, Stream(), cancellationToken));
        var state = await ProbeHandler.ReadAsync(context, cancellationToken);

        // Assert
        Assert.Contains(
            expected,
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.Equal(SafeMigrationExtensionState.Absent, state);
    }

    [Fact]
    public async Task Generate_ChangedOwnerWithIdenticalDropStatement_RejectsHistoricalDefinition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        var operation = new ProbeOperation { Remove = true };
        var original = new SafeMigrationExtensionPlan(new ProbeHandler(), operation);
        builder.Operations.Add(
            new ProbeOperation
            {
                Remove = true,
                Owner = "other",
            });

        SafeMigrationExtensions.Bind(builder, "probe", 1, original.Fingerprint);
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var model = context.Model;

        // Act
        var error = Record.Exception(() => generator.Generate(builder.Operations, model));

        // Assert
        Assert.Contains(
            "changed the definition",
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Fact]
    public async Task ExecuteAsync_CompoundCommand_PreservesBoundariesAndOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString, "compound");
        await context.Database.OpenConnectionAsync(cancellationToken);
        var operations = Stream(scenario: "compound");

        // Act
        await ExecuteOperationsAsync(context, operations, cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SELECT id FROM sm_probe";
        var id = await command.ExecuteScalarAsync(cancellationToken);

        // Assert
        Assert.Equal(22, Assert.IsType<int>(id));
    }
}
