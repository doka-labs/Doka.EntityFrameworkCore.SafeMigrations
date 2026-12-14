namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

public sealed partial class MySqlExtensionTests
{
    /// <summary>Represents a fixed object with no user-provided SQL.</summary>
    public sealed class ProbeOperation : MigrationOperation
    {
        /// <summary>Gets the target direction persisted by the scaffolder.</summary>
        public bool Remove { get; init; }

        /// <summary>Gets the logical owner even when removal SQL is identical.</summary>
        public string Owner { get; init; } = "original";
    }

    private sealed class SyncHandler : ProbeHandler, ISynchronousSafeMigrationExtension
    {
        public SafeMigrationExtensionEvidence Inspect(
            MigrationOperation operation,
            DbContext context
        )
        {
            using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            Configure(command, false);

            return new SafeMigrationExtensionEvidence(State(command.ExecuteScalar()));
        }

        public void ValidatePrerequisites(
            MigrationOperation operation,
            DbContext context
        ) { }
    }

    private sealed class DuplicateHandler : ProbeHandler;

    private sealed class NewRevision : ProbeHandler
    {
        public override int Version => 2;

        public override IReadOnlyList<string> GenerateCommands(
            MigrationOperation operation
        ) => ["CREATE TABLE sm_probe (id BIGINT NOT NULL PRIMARY KEY)"];
    }

    /// <summary>Identifies the second independently registered test contract.</summary>
    public sealed class SecondOperation : MigrationOperation;

    private sealed class SecondHandler : ProbeHandler
    {
        public override Type OperationType => typeof(SecondOperation);
        public override string ContractId => "independent";

        public override string GenerateCode(
            MigrationOperation operation,
            string builderName
        ) => $"{builderName}.Operations.Add(new global::Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests."
            + "MySqlExtensionTests.SecondOperation());";

        public override bool IsRemoval(
            MigrationOperation operation
        ) => false;

        public override string GetObjectKey(
            MigrationOperation operation
        ) => "other_probe";

        public override IReadOnlyList<string> GenerateCommands(
            MigrationOperation operation
        ) => ["CREATE TABLE other_probe (id INT NOT NULL PRIMARY KEY)"];

        public override async Task<SafeMigrationExtensionEvidence> InspectAsync(
            MigrationOperation operation,
            DbContext context,
            CancellationToken cancellationToken
        ) => new(await ReadAsync(context, true, cancellationToken));
    }

    private class ProbeHandler : ISafeMigrationExtension, IDbContextOptionsExtension
    {
        internal string? Scenario { get; init; }
        public DbContextOptionsExtensionInfo Info => new ProbeInfo(this);

        public void ApplyServices(
            IServiceCollection services
        ) { }

        public void Validate(
            IDbContextOptions options
        ) { }

        public virtual Type OperationType => typeof(ProbeOperation);
        public virtual string ContractId => "probe";
        public virtual int Version => 1;

        public string ProviderName => Scenario == "provider"
            ? "Other"
            : "Doka.EntityFrameworkCore.MySql";

        public virtual string GetObjectKey(
            MigrationOperation operation
        ) => "sm_probe";

        public virtual bool IsRemoval(
            MigrationOperation operation
        ) => ((ProbeOperation)operation).Remove;

        public virtual string GenerateCode(
            MigrationOperation operation,
            string builderName
        )
        {
            var owner = ((ProbeOperation)operation).Owner switch
            {
                "original" => "original",
                "other" => "other",
                _ => throw new InvalidOperationException("Unknown test owner."),
            };

            var value = IsRemoval(operation)
                ? "true"
                : "false";

            return $$"""
                {{builderName}}.Operations.Add(
                    new global::Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests.MySqlExtensionTests.ProbeOperation
                    {
                        Remove = {{value}},
                        Owner = "{{owner}}",
                    });
                """;
        }

        public virtual IReadOnlyList<string> GenerateCommands(
            MigrationOperation operation
        ) => Scenario switch
        {
            "wrong" => ["DO 0"],
            "compound" =>
            [
                "CREATE TABLE sm_probe (id INT NOT NULL PRIMARY KEY)",
                """
                CREATE TRIGGER sm_transform BEFORE INSERT ON sm_probe FOR EACH ROW
                BEGIN
                    SET NEW.id = NEW.id + 1;
                    SET NEW.id = NEW.id * 2;
                END
                """,
                "INSERT INTO sm_probe (id) VALUES (10)",
                "DROP TRIGGER sm_transform",
            ],
            _ when IsRemoval(operation) => ["DROP TABLE sm_probe"],
            _ => ["CREATE TABLE sm_probe (id INT NOT NULL PRIMARY KEY)"],
        };

        public Task ValidatePrerequisitesAsync(
            MigrationOperation operation,
            DbContext context,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Scenario == "prerequisite")
            {
                throw new InvalidOperationException("Missing prerequisite.");
            }

            return Task.CompletedTask;
        }

        public virtual async Task<SafeMigrationExtensionEvidence> InspectAsync(
            MigrationOperation operation,
            DbContext context,
            CancellationToken cancellationToken
        )
        {
            if (Scenario == "unknown")
            {
                return new SafeMigrationExtensionEvidence(
                    SafeMigrationExtensionState.Unknown,
                    new SafeMigrationFacetDifference("visibility", "known", "unknown"));
            }

            var state = await ReadAsync(context, cancellationToken);

            return new SafeMigrationExtensionEvidence(
                state,
                state is SafeMigrationExtensionState.Different
                    ? new SafeMigrationFacetDifference("column", "id", "missing")
                    : null);
        }

        internal static Task<SafeMigrationExtensionState> ReadAsync(
            DbContext context,
            CancellationToken cancellationToken
        ) => ReadAsync(context, false, cancellationToken);

        internal static async Task<SafeMigrationExtensionState> ReadAsync(
            DbContext context,
            bool second,
            CancellationToken cancellationToken
        )
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            Configure(command, second);

            return State(await command.ExecuteScalarAsync(cancellationToken));
        }

        protected static void Configure(
            DbCommand command,
            bool second
        )
        {
            var name = command.CreateParameter();
            name.ParameterName = "@name";
            name.Value = second
                ? "other_probe"
                : "sm_probe";

            command.Parameters.Add(name);
            command.CommandText = """
            SELECT CASE WHEN COUNT(*) = 0 THEN 0
                WHEN COUNT(*) = 1 AND MAX(column_name = 'id' AND data_type = 'int' AND column_key = 'PRI')
                THEN 1 ELSE 2 END
            FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = @name
            """;
        }

        protected static SafeMigrationExtensionState State(
            object? answer
        ) => Convert.ToInt32(answer, CultureInfo.InvariantCulture) switch
        {
            0 => SafeMigrationExtensionState.Absent,
            1 => SafeMigrationExtensionState.Present,
            _ => SafeMigrationExtensionState.Different,
        };

        private sealed class ProbeInfo : DbContextOptionsExtensionInfo
        {
            internal ProbeInfo(
                IDbContextOptionsExtension extension
            ) : base(extension) { }

            public override bool IsDatabaseProvider => false;
            public override string LogFragment => "probe ";
            public override int GetServiceProviderHashCode() => 0;

            public override bool ShouldUseSameServiceProvider(
                DbContextOptionsExtensionInfo other
            ) => other is ProbeInfo;

            public override void PopulateDebugInfo(
                IDictionary<string, string> debugInfo
            ) { }
        }
    }
}
