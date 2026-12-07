namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Exercises the ModelManagedData migration contracts in an independent class collection.</summary>
public sealed class MySqlModelManagedDataIntegrationTests : MySqlSafeMigrationIntegrationTests
{
    /// <summary>Uses the assembly-owned engine while retaining per-test database ownership.</summary>
    /// <param name="fixture">The initialized shared native engine.</param>
    public MySqlModelManagedDataIntegrationTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Projects a newly created table and its model-managed rows in the same initial deployment.</summary>
    /// <param name="mode">The explicitly selected strict or legacy-convergence scaffolding mode.</param>
    [Theory]
    [InlineData(SafeMigrationScaffoldingMode.Strict)]
    [InlineData(SafeMigrationScaffoldingMode.LegacyConvergence)]
    public async Task NewlyCreatedTableAndModelManagedDataConvergeInOneInitialDeployment(
        SafeMigrationScaffoldingMode mode
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);

        if (mode == SafeMigrationScaffoldingMode.Strict)
        {
            _ = builder.CreateTableIfNotExists(
                "model_initial_roles",
                table => new
                {
                    id = table.Column<int>(type: "int", nullable: false),
                    name = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                },
                constraints: table => table.PrimaryKey("pk_model_initial_roles", value => value.id));
        }
        else
        {
            _ = builder.ConvergeTableFromModel(
                "model_initial_roles",
                table => new
                {
                    id = table.Column<int>(type: "int", nullable: false),
                    name = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                },
                constraints: table => table.PrimaryKey("pk_model_initial_roles", value => value.id));
        }

        _ = builder.EnsureModelManagedDataFromModel(
            "model_initial_roles",
            ["id"],
            ["int"],
            ["id", "name"],
            ["int", "varchar(64)"],
            new object?[,] { { 1, "administrator" } });

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions($"model-data-initial-{mode}"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var replay = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions($"model-data-initial-{mode}-replay"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        // Assert
        var tableAssessment = Assert.Single(
            preflight.Assessments,
            static assessment => assessment.OperationKind == SafeMigrationOperationKind.EnsureTable);

        var dataAssessment = Assert.Single(
            preflight.Assessments,
            static assessment => assessment.OperationKind == SafeMigrationOperationKind.EnsureModelManagedData);

        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.Equal(SafeMigrationObservedState.Missing, tableAssessment.ObservedState);
        Assert.Equal(SafeMigrationAction.Apply, tableAssessment.Action);
        Assert.Equal(SafeMigrationObservedState.Missing, dataAssessment.ObservedState);
        Assert.Equal(SafeMigrationAction.Apply, dataAssessment.Action);
        Assert.Equal("projected_missing", dataAssessment.Code);
        Assert.Equal(SafeMigrationReportStatus.Ready, replay.Status);
        Assert.All(replay.Assessments, assessment => Assert.Equal(SafeMigrationAction.NoOp, assessment.Action));
        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_initial_roles` "
                + "WHERE `id` = 1 AND `name` = 'administrator';",
                cancellationToken: CancellationToken.None));
    }

    /// <summary>
    /// Preserves data-blocked, prerequisite, engine, and dependency rejection boundaries for managed seed writes.
    /// </summary>
    [Fact]
    public async Task ModelManagedDataBlocksUniquePrerequisiteEngineAndUnmodeledDependencyEdges()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `model_edge_roles` (`id` int NOT NULL, `code` varchar(64) NOT
            NULL,
            `name` varchar(64) NULL, PRIMARY KEY (`id`), UNIQUE KEY `ux_model_edge_roles_code`
            (`code`)) ENGINE=InnoDB;CREATE TABLE `model_edge_audit` (`id` int NOT NULL,
            `role_id` int NOT NULL, PRIMARY KEY (`id`), CONSTRAINT `fk_model_edge_audit_role`
            FOREIGN KEY (`role_id`) REFERENCES `model_edge_roles` (`id`) ON DELETE CASCADE)
            ENGINE=InnoDB;CREATE TABLE `model_edge_non_transactional` (`id` int NOT
            NULL,
            `name` varchar(64) NULL, PRIMARY KEY (`id`)) ENGINE=MyISAM;INSERT INTO `model_edge_roles`
            (`id`,
            `code`, `name`) VALUES (1, 'administrator', NULL), (2, 'member', 'Member');INSERT
            INTO `model_edge_audit` (`id`,
            `role_id`) VALUES (11, 1);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var runner = context.GetService<ISafeMigrationRunner>();
        var uniqueCollision = new MigrationBuilder(context.Database.ProviderName!);
        _ = uniqueCollision.EnsureModelManagedDataFromModel(
            "model_edge_roles",
            ["id"],
            ["int"],
            ["id", "code", "name"],
            ["int", "varchar(64)", "varchar(64)"],
            new object?[,] { { 3, "member", "Other member" } },
            uniqueKeys: [new ExpectedModelManagedDataUniqueKeyDefinition(["code"])]);

        var missingPrerequisite = new MigrationBuilder(context.Database.ProviderName!);
        _ = missingPrerequisite.EnsureModelManagedDataFromModel(
            "model_edge_missing",
            ["id"],
            ["int"],
            ["id"],
            ["int"],
            new object?[,] { { 1 } });

        var nonTransactional = new MigrationBuilder(context.Database.ProviderName!);
        _ = nonTransactional.EnsureModelManagedDataFromModel(
            "model_edge_non_transactional",
            ["id"],
            ["int"],
            ["id", "name"],
            ["int", "varchar(64)"],
            new object?[,] { { 1, "value" } });

        var unmodeledDependency = new MigrationBuilder(context.Database.ProviderName!);
        _ = unmodeledDependency.DeleteModelManagedDataFromModel(
            "model_edge_roles",
            ["id"],
            ["int"],
            new object?[,] { { 1 } },
            ["id", "code", "name"],
            ["int", "varchar(64)", "varchar(64)"],
            new object?[,] { { 1, "administrator", null } });

        // Act
        var uniqueReport = await runner.AnalyzeAsync(
            context,
            uniqueCollision.Operations,
            new SafeMigrationRunOptions("model-data-unique-collision"),
            CancellationToken.None);

        var missingReport = await runner.AnalyzeAsync(
            context,
            missingPrerequisite.Operations,
            new SafeMigrationRunOptions("model-data-missing-prerequisite"),
            CancellationToken.None);

        var engineReport = await runner.AnalyzeAsync(
            context,
            nonTransactional.Operations,
            new SafeMigrationRunOptions("model-data-engine"),
            CancellationToken.None);

        var dependencyReport = await runner.AnalyzeAsync(
            context,
            unmodeledDependency.Operations,
            new SafeMigrationRunOptions("model-data-unmodeled-dependency"),
            CancellationToken.None);

        _ = await AssertOwnedGuardFailureAsync(
            operationToken =>
                ExecuteOperationsAsync(context, unmodeledDependency.Operations, operationToken),
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            SafeMigrationObservedState.DataBlocked,
            Assert.Single(uniqueReport.Assessments)
                .ObservedState);

        Assert.Equal(
            SafeMigrationObservedState.PrerequisiteMissing,
            Assert.Single(missingReport.Assessments)
                .ObservedState);

        Assert.Equal(
            SafeMigrationObservedState.Unsupported,
            Assert.Single(engineReport.Assessments)
                .ObservedState);

        Assert.Equal(
            SafeMigrationObservedState.Unsupported,
            Assert.Single(dependencyReport.Assessments)
                .ObservedState);

        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_edge_roles` WHERE `id` = 1 AND `name` IS NULL;",
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_edge_audit` WHERE `role_id` = 1;",
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Preserves mixed source and target rows during a null-aware atomic managed-data update.</summary>
    [Fact]
    public async Task ModelManagedUpdateHandlesNullSourceAndMixedTargetRowsAtomically()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `model_null_roles` (`id` int NOT NULL, `name` varchar(64) NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB;INSERT INTO `model_null_roles` (`id`,
            `name`) VALUES (1, NULL), (2, 'Owner');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var update = new MigrationBuilder(context.Database.ProviderName!);
        _ = update.UpdateModelManagedDataFromModel(
            "model_null_roles",
            ["id"],
            ["int"],
            new object?[,] { { 1 }, { 2 } },
            ["name"],
            ["varchar(64)"],
            new object?[,] { { null }, { "Member" } },
            new object?[,] { { "Owner" }, { "Owner" } });

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzeAsync(
            context,
            update.Operations,
            new SafeMigrationRunOptions("model-data-null-update"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, update.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, update.Operations, CancellationToken.None);

        // Assert
        Assert.Equal(
            SafeMigrationObservedState.TransitionReady,
            Assert.Single(preflight.Assessments)
                .ObservedState);

        Assert.Equal(
            2,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_null_roles` WHERE `name` = 'Owner';",
                cancellationToken: CancellationToken.None));
    }

    /// <summary>
    /// Defers stale parent-dependency evidence after an ordered child deletion instead of inventing referential safety.
    /// </summary>
    [Fact]
    public async Task OrderedChildDeleteDefersStaleParentDependencyEvidence()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `model_roles` (`id` int NOT NULL, `name` varchar(64) NOT NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB;CREATE TABLE `model_user_roles` (`id`
            int NOT NULL,
            `role_id` int NOT NULL, PRIMARY KEY (`id`), CONSTRAINT `fk_model_user_roles_role`
            FOREIGN KEY (`role_id`) REFERENCES `model_roles` (`id`) ON DELETE CASCADE)
            ENGINE=InnoDB;INSERT INTO `model_roles` (`id`,
            `name`) VALUES (1, 'administrator'), (2, 'member');INSERT INTO `model_user_roles`
            (`id`,
            `role_id`) VALUES (11, 1), (21, 2), (22, 2);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var exact = ModelManagedDependencyDeletion(context.Database.ProviderName!, roleId: 1, userRoleId: 11);
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var exactPreflight = await runner.AnalyzeAsync(
            context,
            exact.Operations,
            new SafeMigrationRunOptions("model-data-exact-dependency"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, exact.Operations, CancellationToken.None);

        var unmatched = ModelManagedDependencyDeletion(context.Database.ProviderName!, roleId: 2, userRoleId: 21);
        var unmatchedPreflight = await runner.AnalyzeAsync(
            context,
            unmatched.Operations,
            new SafeMigrationRunOptions("model-data-unmatched-dependency"),
            CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, exactPreflight.Status);
        Assert.Equal(SafeMigrationObservedState.TransitionReady, exactPreflight.Assessments[0].ObservedState);
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, exactPreflight.Assessments[1].Action);
        Assert.Equal("projected_model_managed_data_state_unknown", exactPreflight.Assessments[1].AnalysisCode);
        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_roles` WHERE `id` = 1;",
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_user_roles` WHERE `role_id` = 1;",
                cancellationToken: CancellationToken.None));

        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, unmatchedPreflight.Status);
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, unmatchedPreflight.Assessments[1].Action);
        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_roles` WHERE `id` = 2;",
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            2,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_user_roles` WHERE `role_id` = 2;",
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Preserves the coherent ensure, update, delete and idempotent replay lifecycle.</summary>
    [Fact]
    public async Task ModelManagedDataTransitionsAreIdempotent()
    {
        // Arrange.
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `model_roles` (`id` int NOT NULL, `code` varchar(64) NOT NULL,
            `name` varchar(64) NULL, PRIMARY KEY (`id`), UNIQUE KEY `ux_model_roles_code`
            (`code`)) ENGINE=InnoDB;INSERT INTO `model_roles` (`id`,
            `code`, `name`) VALUES (1, 'administrator', 'Administrator');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var ensure = new MigrationBuilder(context.Database.ProviderName!);
        _ = ensure.EnsureModelManagedDataFromModel(
            "model_roles",
            ["id"],
            ["int"],
            ["id", "code", "name"],
            ["int", "varchar(64)", "varchar(64)"],
            new object?[,] { { 1, "administrator", "Administrator" }, { 2, "member", "Member" } },
            uniqueKeys: [new ExpectedModelManagedDataUniqueKeyDefinition(["code"])]);

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act.
        var ensurePreflight = await runner.AnalyzeAsync(
            context,
            ensure.Operations,
            new SafeMigrationRunOptions("model-data-ensure"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, ensure.Operations, CancellationToken.None);
        var ensureReplay = await runner.AnalyzeAsync(
            context,
            ensure.Operations,
            new SafeMigrationRunOptions("model-data-ensure-replay"),
            CancellationToken.None);

        var update = new MigrationBuilder(context.Database.ProviderName!);
        _ = update.UpdateModelManagedDataFromModel(
            "model_roles",
            ["id"],
            ["int"],
            new object?[,] { { 1 }, { 2 } },
            ["name"],
            ["varchar(64)"],
            new object?[,] { { "Administrator" }, { "Member" } },
            new object?[,] { { "Owner" }, { "Member" } });

        var updatePreflight = await runner.AnalyzeAsync(
            context,
            update.Operations,
            new SafeMigrationRunOptions("model-data-update"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, update.Operations, CancellationToken.None);

        var delete = new MigrationBuilder(context.Database.ProviderName!);
        _ = delete.DeleteModelManagedDataFromModel(
            "model_roles",
            ["id"],
            ["int"],
            new object?[,] { { 1 }, { 99 } },
            ["id", "code", "name"],
            ["int", "varchar(64)", "varchar(64)"],
            new object?[,] { { 1, "administrator", "Owner" }, { 99, "absent", "Absent" } });

        var deletePreflight = await runner.AnalyzeAsync(
            context,
            delete.Operations,
            new SafeMigrationRunOptions("model-data-delete"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, delete.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, delete.Operations, CancellationToken.None);

        // Assert.
        Assert.Equal(SafeMigrationReportStatus.Ready, ensurePreflight.Status);
        Assert.Equal(
            SafeMigrationObservedState.Missing,
            Assert.Single(ensurePreflight.Assessments)
                .ObservedState);

        Assert.Equal(SafeMigrationReportStatus.Ready, ensureReplay.Status);
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(ensureReplay.Assessments)
                .Action);

        Assert.Equal(
            SafeMigrationObservedState.TransitionReady,
            Assert.Single(updatePreflight.Assessments)
                .ObservedState);

        Assert.Equal(
            SafeMigrationObservedState.TransitionReady,
            Assert.Single(deletePreflight.Assessments)
                .ObservedState);

        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_roles` WHERE `id` = 1;",
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_roles` WHERE `id` = 2 AND `name` = 'Member';",
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Rejects source-controlled row drift without overwriting the live value.</summary>
    [Fact]
    public async Task ModelManagedDataEnsureRejectsExistingRowDriftAndPreservesContent()
    {
        // Arrange.
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `model_roles` (`id` int NOT NULL, `code` varchar(64) NOT NULL,
            `name` varchar(64) NULL, PRIMARY KEY (`id`), UNIQUE KEY `ux_model_roles_code`
            (`code`)) ENGINE=InnoDB;INSERT INTO `model_roles` (`id`,
            `code`, `name`) VALUES (3, 'drift', 'Live value');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var drift = new MigrationBuilder(context.Database.ProviderName!);
        _ = drift.EnsureModelManagedDataFromModel(
            "model_roles",
            ["id"],
            ["int"],
            ["id", "code", "name"],
            ["int", "varchar(64)", "varchar(64)"],
            new object?[,] { { 3, "drift", "Source-controlled value" } });

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act.
        var driftPreflight = await runner.AnalyzeAsync(
            context,
            drift.Operations,
            new SafeMigrationRunOptions("model-data-drift"),
            CancellationToken.None);

        _ = await AssertOwnedGuardFailureAsync(
            operationToken =>
                ExecuteOperationsAsync(context, drift.Operations, operationToken),
            cancellationToken: CancellationToken.None);

        // Assert.
        var driftAssessment = Assert.Single(driftPreflight.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, driftPreflight.Status);
        Assert.Equal(SafeMigrationObservedState.Different, driftAssessment.ObservedState);
        Assert.Equal(
            "model_managed_row_content",
            Assert.Single(driftAssessment.Differences)
                .Facet);

        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `model_roles` WHERE `id` = 3 AND `name` = 'Live value';",
                cancellationToken: CancellationToken.None));
    }

    private static MigrationBuilder ModelManagedDependencyDeletion(
        string providerName,
        int roleId,
        int userRoleId
    )
    {
        var builder = new MigrationBuilder(providerName);
        _ = builder.DeleteModelManagedDataFromModel(
            "model_user_roles",
            ["id"],
            ["int"],
            new object?[,] { { userRoleId } },
            ["id", "role_id"],
            ["int", "int"],
            new object?[,] { { userRoleId, roleId } });

        _ = builder.DeleteModelManagedDataFromModel(
            "model_roles",
            ["id"],
            ["int"],
            new object?[,] { { roleId } },
            ["id", "name"],
            ["int", "varchar(64)"],
            new object?[,]
            {
                {
                    roleId,
                    roleId == 1
                        ? "administrator"
                        : "member",
                },
            },
            foreignKeys:
            [
                new ExpectedModelManagedDataForeignKeyDefinition(
                    "model_user_roles",
                    ["role_id"],
                    ["id"]),
            ]);

        return builder;
    }
}
