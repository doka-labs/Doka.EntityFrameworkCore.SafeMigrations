namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Verifies public Doka contracts without retaining offline server profiles in EF's global cache.</summary>
public sealed class DokaPackageContractTests : IDisposable
{
    private readonly ServiceProvider _services;

    /// <summary>Owns one provider reused by all contexts within the current test case.</summary>
    public DokaPackageContractTests()
    {
        // WHY: Offline versions differ from the concurrently selected live engine.
        // Explicit ownership preserves exact native options without retaining global variants.
        _services = new ServiceCollection()
            .AddEntityFrameworkDokaMySql()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    /// <summary>Releases the provider after the test's contexts have left their using scopes.</summary>
    public void Dispose() => _services.Dispose();

    /// <summary>
    /// Preserves application-converted GUID relationships without imposing an unrelated native GUID format.
    /// </summary>
    [Fact]
    public void ApplicationConvertedGuidRelationship_EmitsCatalogNeutralClientGuidAnnotation()
    {
        // Arrange
        using var context = CreateApplicationConvertedGuidContext();
        var model = context
            .GetService<IDesignTimeModel>()
            .Model
            .GetRelationalModel();

        // Act
        var operations = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, model);

        // Assert
        var root = Assert.Single(
            operations.OfType<CreateTableOperation>(),
            operation => operation.Name == "application_guid_roots");

        var branch = Assert.Single(
            operations.OfType<CreateTableOperation>(),
            operation => operation.Name == "application_guid_branches");

        var leaf = Assert.Single(
            operations.OfType<CreateTableOperation>(),
            operation => operation.Name == "application_guid_leaves");

        var columns = new[]
        {
            Assert.Single(root.Columns, column => column.Name == "id"),
            Assert.Single(branch.Columns, column => column.Name == "id"),
            Assert.Single(leaf.Columns, column => column.Name == "branch_id"),
        };

        Assert.All(
            columns,
            column =>
            {
                Assert.Equal(typeof(string), column.ClrType);
                Assert.Equal("varchar(36)", column.ColumnType);
                Assert.Null(column["Doka:MySql:GuidFormat"]);
            });

        Assert.Equal(
            MySqlValueGenerationStrategy.ClientGuid,
            columns[0]["Doka:MySql:ValueGenerationStrategy"]);
    }

    /// <summary>Uses Doka's shape-preserving native rename for annotated historical column operations.</summary>
    /// <param name="isMariaDb">Whether the selected physical contract belongs to MariaDB rather than MySQL.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnnotatedColumnRename_UsesShapePreservingNativeDokaSql(
        bool isMariaDb
    )
    {
        // Arrange
        using var context = CreateContext(CreateServerVersion(isMariaDb));
        var operation = new RenameColumnOperation
        {
            Name = "old_code",
            NewName = "new_code",
            Table = "users",
            ["Doka:MySql:CharSet"] = "utf8mb4",
            ["Relational:Collation"] = "utf8mb4_unicode_ci",
        };

        // Act
        var compatibility = SafeMigrationOperationCompatibility.Normalize(
            operation,
            MySqlSafeMigrationProviderOperationAdapter.Instance);

        var sql = string.Concat(
            context
                .GetService<IMigrationsSqlGenerator>()
                .Generate([operation], context.Model)
                .Select(static command => command.CommandText));

        // Assert
        Assert.Equal(SafeMigrationOperationCompatibilityKind.Safe, compatibility.Kind);
        Assert.IsType<RenameColumnIntent>(
            Assert.IsType<SafeMigrationOperation>(compatibility.Operation)
                .Intent);

        Assert.Contains("RENAME COLUMN `old_code` TO `new_code`", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("CHANGE COLUMN", sql, StringComparison.Ordinal);
    }

    /// <summary>Snapshots command fragments and preserves their declared setup, body, and cleanup order.</summary>
    [Fact]
    public void ScopedCommand_SnapshotsInputsAndExposesExecutionOrder()
    {
        // Arrange
        string[] setup = ["SET @first = 1;", "SET @second = 2;"];
        string[] cleanup = ["SET @first = NULL;", "SET @second = NULL;"];

        // Act
        var command = MySqlMigrationCommandSpec.CreateScoped(setup, "DO 0;", cleanup, transactionSuppressed: true);

        setup[0] = "SELECT 1;";
        cleanup[0] = "SELECT 2;";

        // Assert
        Assert.True(command.TransactionSuppressed);
        Assert.Collection(
            command.Fragments,
            fragment => AssertFragment(fragment, MySqlMigrationCommandFragmentKind.Setup, "SET @first = 1;"),
            fragment => AssertFragment(fragment, MySqlMigrationCommandFragmentKind.Setup, "SET @second = 2;"),
            fragment => AssertFragment(fragment, MySqlMigrationCommandFragmentKind.Body, "DO 0;"),
            fragment => AssertFragment(fragment, MySqlMigrationCommandFragmentKind.Cleanup, "SET @second = NULL;"),
            fragment => AssertFragment(fragment, MySqlMigrationCommandFragmentKind.Cleanup, "SET @first = NULL;"));

        Assert.Equal(
            command.CommandText,
            string.Concat(command.Fragments.Select(static fragment => fragment.CommandText.ToString())));
    }

    /// <summary>Preserves ordinary provider command boundaries when no scoped cleanup is required.</summary>
    [Fact]
    public void MultiCommandBaselineWithoutCleanup_PreservesProviderBoundaries()
    {
        // Arrange
        MySqlMigrationCommandSpec[] commands =
        [
            MySqlMigrationCommandSpec.Create("SELECT 1;", transactionSuppressed: true),
            MySqlMigrationCommandSpec.Create("SELECT 2;", transactionSuppressed: true),
        ];

        // Act
        var exception =
            Record.Exception(() => MySqlSafeMigrationOperationHandler.ValidateMultiCommandCleanup(commands));

        // Assert
        Assert.Null(exception);
    }

    /// <summary>
    /// Rejects a multi-command cleanup scope before any guarded body could execute without its cleanup contract.
    /// </summary>
    [Fact]
    public void MultiCommandBaselineWithCleanup_RejectsBeforeGuardedExecution()
    {
        // Arrange
        MySqlMigrationCommandSpec[] commands =
        [
            MySqlMigrationCommandSpec.CreateScoped(
                ["SET @value = 1;"],
                "SELECT @value;",
                ["SET @value = NULL;"],
                transactionSuppressed: true),
            MySqlMigrationCommandSpec.Create("SELECT 2;", transactionSuppressed: true),
        ];

        // Act
        var exception =
            Record.Exception(() => MySqlSafeMigrationOperationHandler.ValidateMultiCommandCleanup(commands));

        // Assert
        var invalidOperation = Assert.IsType<InvalidOperationException>(exception);

        Assert.Contains("provider cleanup", invalidOperation.Message, StringComparison.Ordinal);
    }

    /// <summary>Renders the supported MySQL temporal values as invariant executable literals.</summary>
    [Fact]
    public void MySqlTemporalMappings_RenderExecutableInvariantLiterals()
    {
        using var context = CreateContext(MySqlServerVersion.MySql(new Version(8, 4, 11)));

        AssertTemporalMappings(context);
    }

    /// <summary>Renders the supported MariaDB temporal values as invariant executable literals.</summary>
    [Fact]
    public void MariaDbTemporalMappings_RenderExecutableInvariantLiterals()
    {
        using var context = CreateContext(MySqlServerVersion.MariaDb(new Version(10, 11, 18)));

        AssertTemporalMappings(context);
    }

    /// <summary>Rejects required-column conversion without an application-authored backfill.</summary>
    /// <param name="isMariaDb">Whether the selected physical contract belongs to MariaDB rather than MySQL.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NullableToRequiredColumn_RejectsMissingApplicationBackfill(
        bool isMariaDb
    )
    {
        // Arrange
        using var context = CreateContext(CreateServerVersion(isMariaDb));
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var operation = CreateNullableTimestampRepair();

        // Act
        // WHY: Record.Exception executes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedException = Record.Exception(() => generator.Generate([operation], context.Model));

        // Assert
        var exception = Assert.IsType<InvalidOperationException>(capturedException);
        Assert.Contains(nameof(AlterColumnOperation), exception.Message, StringComparison.Ordinal);
        Assert.Contains("explicit DefaultValue or DefaultValueSql", exception.Message, StringComparison.Ordinal);
        Assert.Contains("application contract", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Entries", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("OccurredAt", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Rejects a CLR timestamp backfill where the native contract requires explicit SQL.</summary>
    /// <param name="isMariaDb">Whether the selected physical contract belongs to MariaDB rather than MySQL.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NullableToRequiredTimestamp_RejectsClrLiteralBackfill(
        bool isMariaDb
    )
    {
        // Arrange
        using var context = CreateContext(CreateServerVersion(isMariaDb));
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var operation = CreateNullableTimestampRepair();
        operation.DefaultValue = new DateTime(
            2026,
            8,
            21,
            12,
            34,
            56,
            DateTimeKind.Unspecified);

        // Act
        // WHY: Record.Exception executes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedException = Record.Exception(() => generator.Generate([operation], context.Model));

        // Assert
        var exception = Assert.IsType<InvalidOperationException>(capturedException);
        Assert.Contains("requires DefaultValueSql", exception.Message, StringComparison.Ordinal);
        Assert.Contains("session time zone", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Entries", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("OccurredAt", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Preserves an explicit timestamp SQL backfill before the required-column alteration.</summary>
    /// <param name="isMariaDb">Whether the selected physical contract belongs to MariaDB rather than MySQL.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NullableToRequiredTimestamp_AcceptsExplicitSqlBackfill(
        bool isMariaDb
    )
    {
        // Arrange
        using var context = CreateContext(CreateServerVersion(isMariaDb));
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var operation = CreateNullableTimestampRepair();
        operation.DefaultValueSql = "CURRENT_TIMESTAMP(6)";

        // Act
        var sql = string.Concat(
            generator
                .Generate([operation], context.Model)
                .Select(static command => command.CommandText));

        // Assert
        Assert.Contains(
            "UPDATE `Entries` SET `OccurredAt` = CURRENT_TIMESTAMP(6) WHERE `OccurredAt` IS NULL;",
            sql,
            StringComparison.Ordinal);

        Assert.Contains("MODIFY COLUMN `OccurredAt` timestamp(6) NOT NULL", sql, StringComparison.OrdinalIgnoreCase);
    }

    private DbContext CreateContext(
        MySqlServerVersion serverVersion
    )
    {
        var options = new DbContextOptionsBuilder<DbContext>()
            .UseMySql(
                "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test;Allow User Variables=true",
                serverVersion)
            .UseInternalServiceProvider(_services)
            .Options;

        return new DbContext(options);
    }

    private ApplicationConvertedGuidContext CreateApplicationConvertedGuidContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationConvertedGuidContext>()
            .UseMySql(
                "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test",
                MySqlServerVersion.MySql(new Version(8, 4, 11)))
            .UseInternalServiceProvider(_services)
            .Options;

        return new ApplicationConvertedGuidContext(options);
    }

    private static MySqlServerVersion CreateServerVersion(
        bool isMariaDb
    ) => isMariaDb
        ? MySqlServerVersion.MariaDb(new Version(10, 11, 18))
        : MySqlServerVersion.MySql(new Version(8, 4, 11));

    private static AlterColumnOperation CreateNullableTimestampRepair() => new()
    {
        Table = "Entries",
        Name = "OccurredAt",
        ClrType = typeof(DateTime),
        ColumnType = "timestamp(6)",
        IsNullable = false,
        OldColumn =
        {
            ClrType = typeof(DateTime),
            ColumnType = "timestamp(6)",
            IsNullable = true,
        },
    };

    private static void AssertTemporalMappings(
        DbContext context
    )
    {
        // Arrange
        var generator = context.GetService<IMigrationsSqlGenerator>();
        MigrationOperation[] operations =
        [
            new AddColumnOperation
            {
                Table = "Entries",
                Name = "CreatedOn",
                ClrType = typeof(DateOnly),
                ColumnType = "date",
                IsNullable = false,
                DefaultValue = new DateOnly(2026, 8, 21),
            },
            new AddColumnOperation
            {
                Table = "Entries",
                Name = "CreatedAt",
                ClrType = typeof(TimeOnly),
                ColumnType = "time(6)",
                IsNullable = false,
                DefaultValue = new TimeOnly(12, 34, 56),
            },
        ];

        // Act
        var sql = string.Concat(
            generator
                .Generate(operations, context.Model)
                .Select(static command => command.CommandText));

        // Assert
        Assert.Contains("DEFAULT (DATE '2026-08-21')", sql, StringComparison.Ordinal);
        Assert.Contains("DEFAULT (TIME '12:34:56", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DEFAULT DATE ", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DEFAULT TIME ", sql, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertFragment(
        MySqlMigrationCommandFragment fragment,
        MySqlMigrationCommandFragmentKind expectedKind,
        string expectedCommandText
    )
    {
        Assert.Equal(expectedKind, fragment.Kind);
        Assert.Equal(expectedCommandText, fragment.CommandText.ToString());
    }

    private sealed class ApplicationConvertedGuidContext : DbContext
    {
        /// <summary>Initializes the explicit dependencies of this isolated test helper.</summary>
        /// <param name="options">The isolated model and provider options.</param>
        public ApplicationConvertedGuidContext(
            DbContextOptions<ApplicationConvertedGuidContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder.Entity<ApplicationGuidRoot>(entity =>
            {
                entity.ToTable("application_guid_roots");
                entity.HasKey(value => value.Id);

                entity
                    .Property(value => value.Id)
                    .HasColumnName("id")
                    .HasColumnType("varchar(36)")
                    .HasMaxLength(36)
                    .HasConversion<string>();
            });

            modelBuilder.Entity<ApplicationGuidBranch>(entity =>
            {
                entity.ToTable("application_guid_branches");
                entity.HasKey(value => value.Id);
                entity
                    .Property(value => value.Id)
                    .HasColumnName("id");

                entity
                    .HasOne(value => value.Root)
                    .WithOne()
                    .HasForeignKey<ApplicationGuidBranch>(value => value.Id);
            });

            modelBuilder.Entity<ApplicationGuidLeaf>(entity =>
            {
                entity.ToTable("application_guid_leaves");
                entity.HasKey(value => value.Id);
                entity
                    .Property(value => value.Id)
                    .HasColumnName("id");

                entity
                    .Property(value => value.BranchId)
                    .HasColumnName("branch_id");

                entity
                    .HasOne(value => value.Branch)
                    .WithMany()
                    .HasForeignKey(value => value.BranchId);
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ApplicationGuidRoot
    {
        public Guid Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ApplicationGuidBranch
    {
        public Guid Id { get; set; }

        public ApplicationGuidRoot Root { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ApplicationGuidLeaf
    {
        public int Id { get; set; }

        public Guid BranchId { get; set; }

        public ApplicationGuidBranch Branch { get; set; } = null!;
    }
}
