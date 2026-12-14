namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Exercises the public extension boundary with a provider-local test table.</summary>
public sealed partial class MySqlExtensionTests : MySqlIntegrationTestBase
{
    /// <summary>Uses the shared test engine with a fresh schema per test.</summary>
    public MySqlExtensionTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    [Fact]
    public async Task Generate_RoundTrip_RetainsUpDownAndReplayContracts()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var install = new IndentedStringBuilder();
        var remove = new IndentedStringBuilder();
        GenerateSource(context, [new ProbeOperation()], install);
        GenerateSource(context, [new ProbeOperation { Remove = true }], remove);
        var migration = LoadMigration(install, remove);
        var up = migration.UpOperations;
        var down = migration.DownOperations;

        // Act
        // WHY: A single history-free replay sequence proves idempotence in both directions.
        await ExecuteOperationsAsync(context, up, cancellationToken);
        await ExecuteOperationsAsync(context, up, cancellationToken);
        var installed = await ProbeHandler.ReadAsync(context, cancellationToken);
        await ExecuteOperationsAsync(context, down, cancellationToken);
        await ExecuteOperationsAsync(context, down, cancellationToken);
        var removed = await ProbeHandler.ReadAsync(context, cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationExtensionState.Present, installed);
        Assert.Equal(SafeMigrationExtensionState.Absent, removed);
    }

    [Fact]
    public async Task AnalyzeAsync_PendingInstall_DoesNotModifyCatalog()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            Stream(),
            new SafeMigrationRunOptions("probe"),
            cancellationToken);

        var state = await ProbeHandler.ReadAsync(context, cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationExtensionState.Absent, state);
        Assert.Equal(
            SafeMigrationAction.Apply,
            Assert.Single(report.Assessments)
                .Action);
    }

    [Fact]
    public async Task VerifyAsync_AbsentTable_BlocksInstallPostcondition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.VerifyAsync(
            context,
            Stream(),
            new SafeMigrationRunOptions("probe"),
            cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.False(
            Assert.Single(report.Assessments)
                .PostconditionSatisfied);
    }

    [Fact]
    public async Task ExecuteAsync_FailedPostcondition_StopsBeforeNextOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString, "wrong");
        await context.Database.OpenConnectionAsync(cancellationToken);

        var operations = Stream(scenario: "wrong");
        var remaining = new MigrationBuilder(context.Database.ProviderName!);
        remaining.CreateTableIfNotExists("sm_probe", static table => new { id = table.Column<int>(type: "int") });
        operations.AddRange(remaining.Operations);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(context, operations, cancellationToken));
        var state = await ProbeHandler.ReadAsync(context, cancellationToken);

        // Assert
        Assert.Contains(
            "observed Absent",
            Assert.IsType<InvalidOperationException>(failure)
                .Message);

        Assert.Equal(SafeMigrationExtensionState.Absent, state);
    }

    [Fact]
    public async Task ExecuteAsync_ForeignDefinition_RejectsRemoval()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await ExecuteSqlAsync(connectionString, "CREATE TABLE sm_probe (other_column INT)", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            Stream(remove: true),
            cancellationToken));

        var state = await ProbeHandler.ReadAsync(context, cancellationToken);

        // Assert
        Assert.Contains(
            "observed Different",
            Assert.IsType<InvalidOperationException>(failure)
                .Message);

        Assert.Contains("column: expected 'id', observed 'missing'", failure.Message);
        Assert.Equal(SafeMigrationExtensionState.Different, state);
    }

    [Fact]
    public async Task AnalyzeAsync_ForeignDefinition_ReportsBoundedDifference()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        var runner = context.GetService<ISafeMigrationRunner>();
        await ExecuteSqlAsync(connectionString, "CREATE TABLE sm_probe (other_column INT)", cancellationToken);

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            Stream(remove: true),
            new SafeMigrationRunOptions("drift"),
            cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
        Assert.Equal(
            "column",
            Assert.Single(assessment.Differences)
                .Facet);
    }

    [Fact]
    public async Task Generate_MissingHandler_RejectsBeforeExecution()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var context = Create(connectionString, "missing");
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var model = context.Model;
        var operations = Stream();

        // Act
        var failure = Record.Exception(() => generator.Generate(operations, model));

        // Assert
        Assert.IsType<NotSupportedException>(failure);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("provider")]
    [InlineData("version")]
    [InlineData("wrong")]
    public async Task Generate_UnqualifiedExtension_RejectsBeforeExecution(
        string problem
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var context = Create(connectionString, problem);
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var model = context.Model;
        var operations = Stream(
            version: problem == "version"
                ? 2
                : 1);

        // Act
        var failure = Record.Exception(() => generator.Generate(operations, model));

        // Assert
        var expected = problem switch
        {
            "duplicate" => "Ambiguous",
            "version" => "revision 2",
            "provider" => "Incompatible",
            "wrong" => "changed the definition",
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        };

        Assert.Contains(
            expected,
            Assert.IsType<InvalidOperationException>(failure)
                .Message);
    }

    [Fact]
    public void Bind_RawSql_RejectsBypass()
    {
        // Arrange
        var builder = new MigrationBuilder("Doka.EntityFrameworkCore.MySql");
        builder.Sql("SELECT 1");

        // Act
        var failure = Record.Exception(() => SafeMigrationExtensions.Bind(builder, "probe", 1, new string('0', 64)));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Fact]
    public async Task ExecuteAsync_IndependentHandlers_ApplyBothContractsInOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString, "second");
        await context.Database.OpenConnectionAsync(cancellationToken);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.Operations.AddRange(Stream());
        builder.Operations.Add(new SecondOperation());
        var plan = new SafeMigrationExtensionPlan(new SecondHandler(), builder.Operations[^1]);
        SafeMigrationExtensions.Bind(builder, "independent", 1, plan.Fingerprint);

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken);
        var first = await ProbeHandler.ReadAsync(context, cancellationToken);
        var second = await ProbeHandler.ReadAsync(context, true, cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationExtensionState.Present, first);
        Assert.Equal(SafeMigrationExtensionState.Present, second);
    }

    [Fact]
    public async Task AnalyzeAsync_RemoveThenInstall_DefersPrerequisitesUntilExecution()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var runner = context.GetService<ISafeMigrationRunner>();
        await ExecuteOperationsAsync(context, Stream(), cancellationToken);

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            [.. Stream(remove: true), .. Stream()],
            new SafeMigrationRunOptions("rebuild"),
            cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, report.Status);
        Assert.Equal(SafeMigrationAction.Apply, report.Assessments[0].Action);
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, report.Assessments[1].Action);
    }

    [Fact]
    public async Task AnalyzeAsync_ProjectedInstall_NeverCertifiesLaterOwnershipFromPresenceAlone()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString);
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            [.. Stream(), .. Stream()],
            new SafeMigrationRunOptions("replay"),
            cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, report.Status);
        Assert.Equal(SafeMigrationAction.Apply, report.Assessments[0].Action);
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, report.Assessments[1].Action);
        Assert.Null(report.Assessments[1].ObservedState);
    }

    [Fact]
    public async Task Generate_ScriptRequest_RefusesUnguardedSql()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var context = Create(connectionString);
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var model = context.Model;

        // Act
        var failure = Record.Exception(() => generator.Generate(
            Stream(),
            model,
            MigrationsSqlGenerationOptions.Script));

        // Assert
        Assert.IsType<NotSupportedException>(failure);
    }
}
