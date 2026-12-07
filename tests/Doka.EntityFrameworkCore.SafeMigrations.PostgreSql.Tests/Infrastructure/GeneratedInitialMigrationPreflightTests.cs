namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Reports generated lifecycle, discriminator filtering and discriminator writes independently.</summary>
[Collection(PostgreSqlEfToolingTestGroup.Name)]
public sealed class GeneratedInitialMigrationPreflightTests : PostgreSqlIntegrationTestBase
{
    private readonly PostgreSqlEfToolingArtifacts _artifacts;

    /// <summary>Receives the server and the products of the shared tools run.</summary>
    /// <param name="fixture">The shared database server.</param>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public GeneratedInitialMigrationPreflightTests(
        PostgreSqlContainerFixture fixture,
        PostgreSqlEfToolingArtifacts artifacts
    ) : base(fixture)
    {
        _artifacts = artifacts;
    }

    /// <summary>Preserves the strict initial application, idempotent replay and verification scenario.</summary>
    [Fact]
    public Task StrictGeneratedInitialMigrationConvergesThroughPreflightAndReplay() => VerifyLifecycleAsync(
        legacy: false,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Preserves the legacy initial application, idempotent replay and verification scenario.</summary>
    [Fact]
    public Task LegacyGeneratedInitialMigrationConvergesThroughPreflightAndReplay() => VerifyLifecycleAsync(
        legacy: true,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Excludes unknown numeric discriminator rows in the strict profile.</summary>
    [Fact]
    public Task StrictGeneratedNumericDiscriminatorFiltersUnknownRows() => VerifyNumericFilteringAsync(
        legacy: false,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Excludes unknown numeric discriminator rows in the legacy profile.</summary>
    [Fact]
    public Task LegacyGeneratedNumericDiscriminatorFiltersUnknownRows() => VerifyNumericFilteringAsync(
        legacy: true,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>
    /// Resolves attributed string discriminator values and excludes unknown rows in the strict profile.
    /// </summary>
    [Fact]
    public Task StrictGeneratedAttributedDiscriminatorFiltersUnknownRows() => VerifyAttributedFilteringAsync(
        legacy: false,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>
    /// Resolves attributed string discriminator values and excludes unknown rows in the legacy profile.
    /// </summary>
    [Fact]
    public Task LegacyGeneratedAttributedDiscriminatorFiltersUnknownRows() => VerifyAttributedFilteringAsync(
        legacy: true,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Persists converted attributed discriminator values in the strict profile.</summary>
    [Fact]
    public Task StrictGeneratedAttributedDiscriminatorWritesConvertedValues() => VerifyAttributedWritesAsync(
        legacy: false,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Persists converted attributed discriminator values in the legacy profile.</summary>
    [Fact]
    public Task LegacyGeneratedAttributedDiscriminatorWritesConvertedValues() => VerifyAttributedWritesAsync(
        legacy: true,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Asserts the lifecycle the scaffolded initial migration went through on an empty database.</summary>
    /// <param name="legacy">Whether the independently provisioned legacy profile is selected.</param>
    /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
    /// <returns>The asynchronous fixture operation or observation.</returns>
    private async Task VerifyLifecycleAsync(
        bool legacy,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Arrange
        var artifacts = _artifacts;

        // Act
        var observation = await artifacts.GetGeneratedLifecycleAsync(Fixture, legacy, cancellationToken);

        // Assert
        var dataAssessment = Assert.Single(
            observation.Preflight.Assessments,
            static assessment => assessment.OperationKind == SafeMigrationOperationKind.EnsureModelManagedData);

        GeneratedInitialMigrationFixture.AssertReady(observation.Preflight);
        Assert.Equal(SafeMigrationObservedState.Missing, dataAssessment.ObservedState);
        Assert.Equal(SafeMigrationAction.Apply, dataAssessment.Action);
        Assert.Equal("projected_missing", dataAssessment.Code);
        GeneratedInitialMigrationFixture.AssertReady(observation.Replay);
        Assert.All(
            observation.Replay.Assessments,
            static assessment =>
            {
                Assert.True(
                    assessment is
                    {
                        ObservedState: SafeMigrationObservedState.Matching,
                        Action: SafeMigrationAction.NoOp,
                    },
                    $"Replay operation {assessment.Ordinal} ({assessment.OperationKind} "
                    + $"{assessment.ObjectName}) was {assessment.ObservedState}/{assessment.Action}; "
                    + $"analysis={assessment.AnalysisCode}; decision={assessment.DecisionCode}.");
            });

        Assert.Equal(SafeMigrationReportStatus.Ready, observation.Postflight.Status);
        Assert.All(observation.Postflight.Assessments, assessment => Assert.True(assessment.PostconditionSatisfied));
        Assert.Equal(1, observation.SeedCount);
    }

    /// <summary>Exercises numeric query filtering with transaction-owned rows independent of other contracts.</summary>
    /// <param name="legacy">Whether the independently provisioned legacy profile is selected.</param>
    /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
    /// <returns>The asynchronous fixture operation or observation.</returns>
    private async Task VerifyNumericFilteringAsync(
        bool legacy,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Arrange
        await using var context = await _artifacts.CreateAppliedGeneratedContextAsync(
            Fixture,
            legacy,
            cancellationToken);

        // WHY: The probe rows stay in a transaction; the database of a mode serves every test of the group.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Act
        _ = await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "scaffolding_work_items" ("Id", "Caption", "Discriminator")
            VALUES (1,
            'Known', 0), (2, 'External', 1), (3, 'Future', 2);
            """,
            cancellationToken);

        var baseCount = await context
            .Set<SafeMigrationScaffoldingWorkItem>()
            .CountAsync(cancellationToken);

        var taskCount = await context
            .Set<SafeMigrationScaffoldingTask>()
            .CountAsync(cancellationToken);

        var externalCount = await context
            .Set<SafeMigrationScaffoldingExternalWorkItem>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(2, baseCount);
        Assert.Equal(1, taskCount);
        Assert.Equal(1, externalCount);
    }

    /// <summary>Exercises attributed read filtering without relying on the separate writer's row population.</summary>
    /// <param name="legacy">Whether the independently provisioned legacy profile is selected.</param>
    /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
    /// <returns>The asynchronous fixture operation or observation.</returns>
    private async Task VerifyAttributedFilteringAsync(
        bool legacy,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Arrange
        await using var context = await _artifacts.CreateAppliedGeneratedContextAsync(
            Fixture,
            legacy,
            cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Act
        _ = await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "scaffolding_attributed_work_items" ("Id", "Caption", "AttributedDiscriminator")
            VALUES (11,
            'Json', 'json-named'), (12, 'Contract', 'contract-named'), (13, 'Fallback',
            'Fallback'), (14, 'Future', 'future-value');
            """,
            cancellationToken);

        var baseCount = await context
            .Set<SafeMigrationAttributedWorkItem>()
            .CountAsync(cancellationToken);

        var jsonCount = await context
            .Set<SafeMigrationJsonNamedWorkItem>()
            .CountAsync(cancellationToken);

        var contractCount = await context
            .Set<SafeMigrationContractNamedWorkItem>()
            .CountAsync(cancellationToken);

        var fallbackCount = await context
            .Set<SafeMigrationFallbackNamedWorkItem>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(3, baseCount);
        Assert.Equal(1, jsonCount);
        Assert.Equal(1, contractCount);
        Assert.Equal(1, fallbackCount);
    }

    /// <summary>
    /// Exercises converted writes independently of filtering's unknown-row and preexisting-row inputs.
    /// </summary>
    /// <param name="legacy">Whether the independently provisioned legacy profile is selected.</param>
    /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
    /// <returns>The asynchronous fixture operation or observation.</returns>
    private async Task VerifyAttributedWritesAsync(
        bool legacy,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Arrange
        await using var context = await _artifacts.CreateAppliedGeneratedContextAsync(
            Fixture,
            legacy,
            cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Act
        context.AddRange(
            new SafeMigrationJsonNamedWorkItem
            {
                Id = 15,
                Caption = "Converted JSON name",
            },
            new SafeMigrationContractNamedWorkItem
            {
                Id = 16,
                Caption = "Converted contract name",
            },
            new SafeMigrationFallbackNamedWorkItem
            {
                Id = 17,
                Caption = "Converted fallback name",
            });

        _ = await context.SaveChangesAsync(cancellationToken);
        var baseCount = await context
            .Set<SafeMigrationAttributedWorkItem>()
            .CountAsync(cancellationToken);

        var jsonCount = await context
            .Set<SafeMigrationJsonNamedWorkItem>()
            .CountAsync(cancellationToken);

        var contractCount = await context
            .Set<SafeMigrationContractNamedWorkItem>()
            .CountAsync(cancellationToken);

        var fallbackCount = await context
            .Set<SafeMigrationFallbackNamedWorkItem>()
            .CountAsync(cancellationToken);

        var convertedCount = await ScalarIntAsync(
            context,
            """
            SELECT COUNT(*) FROM "scaffolding_attributed_work_items"
            WHERE ("Id" = 15 AND "AttributedDiscriminator" = 'json-named')
            OR ("Id" = 16 AND "AttributedDiscriminator" = 'contract-named')
            OR ("Id" = 17 AND "AttributedDiscriminator" = 'Fallback');
            """,
            cancellationToken: cancellationToken);

        // Assert
        Assert.Equal(3, baseCount);
        Assert.Equal(1, jsonCount);
        Assert.Equal(1, contractCount);
        Assert.Equal(1, fallbackCount);
        Assert.Equal(3, convertedCount);
    }

    /// <summary>Reads exact stored discriminator values in the current test's transaction.</summary>
    /// <param name="context">The configured fixture context.</param>
    /// <param name="sql">The source-controlled fixture SQL.</param>
    /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
    /// <returns>The asynchronous fixture operation or observation.</returns>
    private static async Task<int> ScalarIntAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var connection = context.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }
}

/// <summary>Runs freshly generated migration contracts only inside the dedicated EF tooling gate.</summary>
