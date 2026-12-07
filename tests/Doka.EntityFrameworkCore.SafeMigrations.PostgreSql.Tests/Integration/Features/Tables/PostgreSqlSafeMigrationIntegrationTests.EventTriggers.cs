namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Runs the EventTriggers PostgreSQL feature cases independently.</summary>
public sealed class PostgreSqlEventTriggersIntegrationTests : PostgreSqlSafeMigrationIntegrationTests
{
    /// <summary>Uses the assembly-owned container for this feature.</summary>
    /// <param name="fixture">The shared PostgreSQL container fixture.</param>
    public PostgreSqlEventTriggersIntegrationTests(
        PostgreSqlContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Event and DML activation retain independent bits when native operators are qualified.</summary>
    /// <param name="eventEnabled">Whether an active event trigger exists in the isolated database.</param>
    /// <param name="dmlEnabled">Whether an unrelated active row trigger exists in that same database.</param>
    /// <param name="catalogReadable">Whether generated-dependency metadata is readable in the same scalar.</param>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task EventTriggers_ActivationRemainsIndependentOfUnrelatedDmlTrigger(
        bool eventEnabled,
        bool dmlEnabled,
        bool catalogReadable
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        if (dmlEnabled)
        {
            await ExecuteSqlAsync(
                connectionString,
                """
                CREATE TABLE activation_dml_rows (id integer); CREATE FUNCTION activation_dml_noop()
                RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END; $$; CREATE TRIGGER
                activation_dml_noop BEFORE INSERT ON activation_dml_rows FOR EACH ROW EXECUTE
                FUNCTION activation_dml_noop();
                """,
                cancellationToken: CancellationToken.None);
        }

        if (eventEnabled)
        {
            await InstallEventTriggerAsync(
                connectionString,
                "PERFORM 1;",
                "ENABLE",
                cancellationToken: CancellationToken.None);
        }

        var role = catalogReadable
            ? null
            : "activation_reader_"
            + Guid
                .NewGuid()
                .ToString("N");

        if (role is not null)
        {
            await ExecuteSqlAsync(
                connectionString,
                $"""
                CREATE ROLE {role}; GRANT USAGE, CREATE ON SCHEMA public
                TO {role}; REVOKE SELECT ON pg_catalog.pg_depend FROM
                PUBLIC;
                """,
                cancellationToken: CancellationToken.None);
        }

        try
        {
            await using var context = CreateContext(connectionString);
            if (role is not null)
            {
                await context.Database.OpenConnectionAsync(cancellationToken: TestContext.Current.CancellationToken);
                await context.Database.ExecuteSqlAsync(
                    $"SELECT pg_catalog.set_config('role', {role}, false);",
                    cancellationToken: TestContext.Current.CancellationToken);
            }

            var builder = new MigrationBuilder(context.Database.ProviderName!);
            AppendEventTriggerCreate(builder, typedCreate: false);
            AppendEventTriggerCheck(builder);

            // Act
            var report = await context
                .GetService<ISafeMigrationRunner>()
                .AnalyzeAsync(
                    context,
                    builder.Operations,
                    new SafeMigrationRunOptions("postgresql-independent-trigger-activation"),
                    CancellationToken.None);

            // Assert
            Assert.Equal(
                eventEnabled
                    ? SafeMigrationReportStatus.RuntimeValidationRequired
                    : SafeMigrationReportStatus.Ready,
                report.Status);

            Assert.Equal(
                eventEnabled
                    ? SafeMigrationAction.ValidateAtRuntime
                    : SafeMigrationAction.Apply,
                report.Assessments[1].Action);

            if (eventEnabled)
            {
                Assert.Equal("projected_event_trigger_state_unknown", report.Assessments[1].AnalysisCode);
            }
            else
            {
                Assert.Null(report.Assessments[1].DeferredOrigin);
            }
        }
        finally
        {
            if (role is not null)
            {
                await ExecuteSqlAsync(
                    connectionString,
                    "REVOKE USAGE, CREATE ON SCHEMA public FROM " + role + "; DROP ROLE " + role + ";",
                    cancellationToken: CancellationToken.None);
            }
        }
    }

    /// <summary>Event-trigger writes invalidate the empty-table certificate before a later CHECK.</summary>
    /// <param name="typedCreate">Whether creation is an ordinary EF operation rather than a safe operation.</param>
    /// <param name="enabledMode">The origin-session activation mode.</param>
    [Theory]
    [InlineData(false, "ENABLE")]
    [InlineData(true, "ENABLE")]
    [InlineData(false, "ENABLE ALWAYS")]
    public async Task EventTriggers_CreateThenCheckDefersTriggerRows(
        bool typedCreate,
        string enabledMode
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await InstallEventTriggerAsync(
            connectionString,
            "INSERT INTO event_created_values VALUES (-1);",
            enabledMode,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCreate(builder, typedCreate);
        AppendEventTriggerCheck(builder);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-rows"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, [builder.Operations[0]], CancellationToken.None);
        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            [builder.Operations[1]],
            CancellationToken.None));

        var rows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM event_created_values WHERE id=-1;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, report.Status);
        var assessment = report.Assessments[1];
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, assessment.Action);
        Assert.Equal("projected_event_trigger_state_unknown", assessment.AnalysisCode);
        Assert.Equal(
            0,
            Assert.IsType<SafeMigrationDeferredOrigin>(assessment.DeferredOrigin)
                .OperationOrdinal);

        Assert.Equal(
            "P1003",
            Assert.IsType<PostgresException>(exception)
                .SqlState);

        Assert.Equal(1, rows);
    }

    /// <summary>Disabled and inactive replica triggers do not erase an ordinary creation proof.</summary>
    /// <param name="enabledMode">The event trigger activation mode for an origin session.</param>
    [Theory]
    [InlineData("DISABLE")]
    [InlineData("ENABLE REPLICA")]
    public async Task EventTriggers_InactiveTriggerRetainsReady(
        string enabledMode
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await InstallEventTriggerAsync(
            connectionString,
            "INSERT INTO event_created_values VALUES (-1);",
            enabledMode,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCreate(builder, typedCreate: false);
        AppendEventTriggerCheck(builder);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-inactive"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        var rows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM event_created_values;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.All(report.Assessments, static assessment => Assert.Null(assessment.DeferredOrigin));
        Assert.Equal(0, rows);
    }

    /// <summary>Trigger DDL invalidates an index match even when the preceding table itself remains valid.</summary>
    [Fact]
    public async Task EventTriggers_CreateThenEnsureIndexDefersStructuralMatch()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE event_existing_values(id integer NOT NULL, value integer);
            CREATE INDEX ix_event_existing ON event_existing_values(id);
            """,
            cancellationToken: CancellationToken.None);

        await InstallEventTriggerAsync(
            connectionString,
            "DROP INDEX ix_event_existing; "
            + "CREATE INDEX ix_event_existing ON event_existing_values(value);",
            "ENABLE",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCreate(builder, typedCreate: false);
        builder.CreateIndexIfNotExists("ix_event_existing", "event_existing_values", ["id"]);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-structure"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, [builder.Operations[0]], CancellationToken.None);
        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            [builder.Operations[1]],
            CancellationToken.None));

        var changed = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM pg_catalog.pg_indexes "
            + "WHERE indexname='ix_event_existing' AND indexdef LIKE '%(value)%';",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, report.Status);
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, report.Assessments[1].Action);
        Assert.Equal("projected_event_trigger_state_unknown", report.Assessments[1].AnalysisCode);
        Assert.Equal(
            "P1001",
            Assert.IsType<PostgresException>(exception)
                .SqlState);

        Assert.Equal(1, changed);
    }

    /// <summary>A matching safe CREATE emits no DDL and therefore preserves the later CHECK proof.</summary>
    [Fact]
    public async Task EventTriggers_MatchingCreateRetainsReady()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE event_created_values(id integer NOT NULL);",
            cancellationToken: CancellationToken.None);

        await InstallEventTriggerAsync(
            connectionString,
            "INSERT INTO event_created_values VALUES (-1);",
            "ENABLE",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCreate(builder, typedCreate: false);
        AppendEventTriggerCheck(builder);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-noop"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        var rows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM event_created_values;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(SafeMigrationAction.NoOp, report.Assessments[0].Action);
        Assert.Equal(SafeMigrationAction.Apply, report.Assessments[1].Action);
        Assert.All(report.Assessments, static assessment => Assert.Null(assessment.DeferredOrigin));
        Assert.Equal(0, rows);
    }

    /// <summary>Unsupported operation contracts stay blocked even after trigger-risk creation.</summary>
    [Fact]
    public async Task EventTriggers_UnsupportedExpressionRemainsBlocked()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await InstallEventTriggerAsync(
            connectionString,
            "INSERT INTO event_created_values VALUES (-1);",
            "ENABLE",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCreate(builder, typedCreate: false);

        // WHY: The SQL helper now structurally parses this simple predicate.
        // Only an explicitly opaque definition exercises unsupported-contract precedence.
        builder.EnsureCheckConstraint(
            new ExpectedCheckConstraintDefinition(
                "ck_event_values",
                "event_created_values",
                "id > 0"),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-unsupported"),
                CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, report.Assessments[1].Action);
        Assert.Null(report.Assessments[1].DeferredOrigin);
    }

    /// <summary>Provenance uses the complete stream ordinal, including preceding ordinary EF data operations.</summary>
    [Fact]
    public async Task EventTriggers_OriginCountsOrdinaryPrefix()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE event_prefix(id integer NOT NULL);",
            cancellationToken: CancellationToken.None);

        await InstallEventTriggerAsync(
            connectionString,
            "INSERT INTO event_created_values VALUES (-1);",
            "ENABLE",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.InsertData("event_prefix", "id", 1);
        AppendEventTriggerCreate(builder, typedCreate: false);
        AppendEventTriggerCheck(builder);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-ordinal"),
                CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, report.Status);
        Assert.Equal(SafeMigrationAction.Apply, report.Assessments[1].Action);
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, report.Assessments[2].Action);
        var origin = Assert.IsType<SafeMigrationDeferredOrigin>(report.Assessments[2].DeferredOrigin);

        Assert.Equal(1, origin.OperationOrdinal);
    }

    /// <summary>Activation follows replication-role rules rather than the trigger's enabled flag alone.</summary>
    /// <param name="enabledMode">The trigger activation clause.</param>
    /// <param name="replicationRole">The session role used by both analysis and execution.</param>
    /// <param name="fires">Whether PostgreSQL actually invokes the fixture function.</param>
    [Theory]
    [InlineData("ENABLE", "local", true)]
    [InlineData("ENABLE", "replica", false)]
    [InlineData("ENABLE REPLICA", "replica", true)]
    [InlineData("ENABLE ALWAYS", "replica", true)]
    public async Task EventTriggers_ActivationRespectsReplicationRole(
        string enabledMode,
        string replicationRole,
        bool fires
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await InstallEventTriggerAsync(
            connectionString,
            "INSERT INTO event_created_values VALUES (-1);",
            enabledMode,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken: TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"SELECT pg_catalog.set_config('session_replication_role', {replicationRole}, false);",
            cancellationToken: TestContext.Current.CancellationToken);

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCreate(builder, typedCreate: false);
        AppendEventTriggerCheck(builder);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-replication"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, [builder.Operations[0]], CancellationToken.None);
        var rows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM event_created_values;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            fires
                ? SafeMigrationReportStatus.RuntimeValidationRequired
                : SafeMigrationReportStatus.Ready,
            report.Status);

        Assert.Equal(
            fires
                ? SafeMigrationAction.ValidateAtRuntime
                : SafeMigrationAction.Apply,
            report.Assessments[1].Action);

        Assert.Equal(
            fires
                ? 1
                : 0,
            rows);
    }

    /// <summary>Session-wide disabling certifies absence; versions without that option retain trigger risk.</summary>
    [Fact]
    public async Task EventTriggers_SessionDisableOrMissingOptionUsesActualServerSetting()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await InstallEventTriggerAsync(
            connectionString,
            "INSERT INTO event_created_values VALUES (-1);",
            "ENABLE",
            cancellationToken: CancellationToken.None);

        var hasOption = await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM pg_catalog.pg_settings WHERE name='event_triggers';",
                cancellationToken: CancellationToken.None)
            != 0;

        await using var context = CreateContext(connectionString);
        await context.Database.OpenConnectionAsync(cancellationToken: TestContext.Current.CancellationToken);
        if (hasOption)
        {
            await context.Database.ExecuteSqlRawAsync(
                "SET event_triggers=off;",
                cancellationToken: TestContext.Current.CancellationToken);
        }

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCreate(builder, typedCreate: false);
        AppendEventTriggerCheck(builder);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-session-disable"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, [builder.Operations[0]], CancellationToken.None);
        var rows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM event_created_values;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            hasOption
                ? SafeMigrationReportStatus.Ready
                : SafeMigrationReportStatus.RuntimeValidationRequired,
            report.Status);

        Assert.Equal(
            hasOption
                ? SafeMigrationAction.Apply
                : SafeMigrationAction.ValidateAtRuntime,
            report.Assessments[1].Action);

        Assert.Equal(
            hasOption
                ? 0
                : 1,
            rows);
    }

    /// <summary>Revoked catalog visibility defers unknown effects rather than proving no trigger exists.</summary>
    [Fact]
    public async Task EventTriggers_RevokedCatalogVisibilityRequiresRuntimeValidation()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        var role = "event_reader_"
            + Guid
                .NewGuid()
                .ToString("N");

        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE ROLE {role} LOGIN PASSWORD 'event-reader-fixture';
            GRANT USAGE,
            CREATE ON SCHEMA public TO {role}; REVOKE SELECT ON
            pg_catalog.pg_event_trigger FROM PUBLIC;
            """,
            cancellationToken: CancellationToken.None);

        var readerConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Username = role,
            Password = "event-reader-fixture",
        }.ConnectionString;

        await using var context = CreateContext(readerConnectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCreate(builder, typedCreate: false);
        AppendEventTriggerCheck(builder);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-visibility"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        var rows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM event_created_values;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, report.Status);
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, report.Assessments[1].Action);
        Assert.Equal("projected_event_trigger_visibility_unknown", report.Assessments[1].AnalysisCode);
        var origin = Assert.IsType<SafeMigrationDeferredOrigin>(report.Assessments[1].DeferredOrigin);

        Assert.Equal(0, origin.OperationOrdinal);
        Assert.Equal(0, rows);
    }

    /// <summary>
    /// Trigger evidence and the preceding DDL origin belong to one analysis, not the scoped analyzer lifetime.
    /// </summary>
    [Fact]
    public async Task EventTriggers_DisablingBetweenAnalysesClearsCapturedOrigin()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await InstallEventTriggerAsync(
            connectionString,
            "INSERT INTO event_created_values VALUES (-1);",
            "ENABLE",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCreate(builder, typedCreate: false);
        AppendEventTriggerCheck(builder);
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var enabled = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("postgresql-event-trigger-invocation-enabled"),
            CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            "ALTER EVENT TRIGGER event_fixture DISABLE;",
            cancellationToken: CancellationToken.None);

        var disabled = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("postgresql-event-trigger-invocation-disabled"),
            CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, enabled.Status);
        Assert.NotNull(enabled.Assessments[1].DeferredOrigin);
        Assert.Equal(SafeMigrationReportStatus.Ready, disabled.Status);
        Assert.All(disabled.Assessments, static assessment => Assert.Null(assessment.DeferredOrigin));
    }

    /// <summary>
    /// Initial live row violations stay blocked until an actual preceding operation invalidates evidence.
    /// </summary>
    [Fact]
    public async Task EventTriggers_InitialLiveViolationRemainsBlocked()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE event_created_values(id integer NOT NULL); INSERT INTO event_created_values VALUES(-1);",
            cancellationToken: CancellationToken.None);

        await InstallEventTriggerAsync(
            connectionString,
            "INSERT INTO event_created_values VALUES (-1);",
            "ENABLE",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        AppendEventTriggerCheck(builder);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-event-trigger-initial-live-violation"),
                CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            CancellationToken.None));

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(
            SafeMigrationAction.RejectDataBlocked,
            Assert.Single(report.Assessments)
                .Action);

        Assert.Null(report.Assessments[0].DeferredOrigin);
        Assert.Equal(
            "P1003",
            Assert.IsType<PostgresException>(exception)
                .SqlState);
    }

    /// <summary>The sql_drop family can recreate a dropped owner before the next safe operation.</summary>
    [Fact]
    public async Task EventTriggers_DropRecreatesOwnerAndDefersStaleTombstone()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE event_drop_owner(id integer NOT NULL); CREATE FUNCTION event_drop_trigger_fixture()
            {"RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN IF EXISTS "
                + "(SELECT 1 FROM pg_catalog.pg_event_trigger_dropped_objects() "
                + "WHERE object_type='table' AND schema_name='public' AND object_name='event_drop_owner') "
                + "THEN CREATE TABLE event_drop_owner(id integer NOT NULL, recreated_value integer NULL); "
                + "END IF; END; $$;"}
            CREATE EVENT TRIGGER event_drop_fixture ON sql_drop EXECUTE FUNCTION event_drop_trigger_fixture();
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropTable("event_drop_owner");
        builder.AddColumnIfNotExists<int>("recreated_value", "event_drop_owner", type: "integer", nullable: true);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("postgresql-sql-drop-recreated-owner"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, [builder.Operations[0]], CancellationToken.None);
        var actual = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                [builder.Operations[1]],
                new SafeMigrationRunOptions("postgresql-sql-drop-actual-owner"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, [builder.Operations[1]], CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.RuntimeValidationRequired, report.Status);
        Assert.Equal(SafeMigrationAction.ValidateAtRuntime, report.Assessments[1].Action);
        Assert.Equal("projected_event_trigger_state_unknown", report.Assessments[1].AnalysisCode);
        var origin = Assert.IsType<SafeMigrationDeferredOrigin>(report.Assessments[1].DeferredOrigin);

        Assert.Equal(0, origin.OperationOrdinal);
        Assert.Equal(typeof(DropTableOperation).FullName, origin.OperationType);
        Assert.Equal(SafeMigrationReportStatus.Ready, actual.Status);
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(actual.Assessments)
                .Action);
    }

    /// <summary>Installs an isolated CREATE TABLE event trigger with caller-selected effects and activation.</summary>
    /// <param name="connectionString">The database owned by this test.</param>
    /// <param name="effect">The fixed fixture SQL run after creation.</param>
    /// <param name="enabledMode">The PostgreSQL activation clause.</param>
    /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
    /// <returns>The asynchronous fixture operation or observation.</returns>
    private static Task InstallEventTriggerAsync(
        string connectionString,
        string effect,
        string enabledMode,
        CancellationToken cancellationToken
    ) => ExecuteSqlAsync(
        connectionString,
        $"""
        CREATE FUNCTION event_trigger_fixture() RETURNS event_trigger LANGUAGE plpgsql AS
        $$ BEGIN {effect} END; $$; CREATE EVENT TRIGGER event_fixture ON ddl_command_end
        WHEN TAG IN ('CREATE TABLE') EXECUTE FUNCTION event_trigger_fixture(); ALTER EVENT TRIGGER
        event_fixture {enabledMode};
        """,
        cancellationToken: cancellationToken);

    /// <summary>Appends the structured CHECK whose row proof must survive only certified earlier effects.</summary>
    /// <param name="builder">The ordered fixture operation stream.</param>
    private static void AppendEventTriggerCheck(
        MigrationBuilder builder
    ) => builder.EnsureCheckConstraint(
        ExpectedCheckConstraintDefinition.FromExpression(
            "ck_event_values",
            "event_created_values",
            SqlColumnAndInt("id", SafeMigrationSqlBinaryOperator.GreaterThan, 0)),
        SafeMigrationPolicy.ThrowIfDifferent);

    /// <summary>Appends the same table contract through either supported authoring path.</summary>
    /// <param name="builder">The ordered fixture operation stream.</param>
    /// <param name="typedCreate">Whether EF owns the unwrapped creation operation.</param>
    private static void AppendEventTriggerCreate(
        MigrationBuilder builder,
        bool typedCreate
    )
    {
        if (typedCreate)
        {
            builder.CreateTable(
                "event_created_values",
                table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                });
        }
        else
        {
            builder.CreateTableIfNotExists(
                "event_created_values",
                table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                });
        }
    }
}
