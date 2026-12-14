namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Checks extension authoring and command generation without requiring a running server.</summary>
public sealed class SqlServerExtensionTests
{
    private const string OfflineConnectionString = "Server=localhost;Database=offline;Integrated Security=true";

    [Fact]
    public void Generate_OrdinarySqlAroundGroup_PreservesTransactionAndOrder()
    {
        // Arrange
        using var services = CreateServices();
        using var context = CreateContext(services, OfflineConnectionString);
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var operations = TransactionalExtensionContract.CreateStream(context);
        operations.Insert(0, new SqlOperation { Sql = "SELECT 1;" });
        operations.Add(new SqlOperation { Sql = "SELECT 2;" });

        // Act
        var commands = generator.Generate(operations, context.Model);

        // Assert
        Assert.Equal(3, commands.Count);
        Assert.Contains("SELECT 1", commands[0].CommandText);
        Assert.False(commands[1].TransactionSuppressed);
        Assert.Contains("SELECT 2", commands[2].CommandText);
    }

    [Fact]
    public void Generate_OfflineScript_RejectsUncheckedGroup()
    {
        // Arrange
        using var services = CreateServices();
        using var context = CreateContext(services, OfflineConnectionString);
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var operations = TransactionalExtensionContract.CreateStream(context);

        // Act
        // WHY: Record executes the generator synchronously while the context is alive.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => generator.Generate(
            operations,
            context.Model,
            MigrationsSqlGenerationOptions.Script));

        // Assert
        Assert.Contains(
            "online execution",
            Assert.IsType<NotSupportedException>(error)
                .Message);
    }

    [Fact]
    public void Generate_RegisteredHandler_BindsScaffoldedOperation()
    {
        // Arrange
        using var services = CreateServices();
        using var context = CreateContext(services, OfflineConnectionString);
        using var designTime = TransactionalExtensionContract.CreateDesignTimeServices(context);
        var generator = designTime.GetRequiredService<ICSharpMigrationOperationGenerator>();
        var source = new IndentedStringBuilder();

        // Act
        generator.Generate("builder", [new TransactionalProbeOperation()], source);

        // Assert
        var code = source.ToString();
        Assert.Contains(nameof(TransactionalProbeOperation), code);
        Assert.Contains("SafeMigrationExtensions.Bind", code);
        Assert.Contains("transactional-probe", code);
    }

    internal static ServiceProvider CreateServices() => new ServiceCollection()
        .AddEntityFrameworkSqlServer()
        .AddSqlServerSafeMigrations()
        .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

    internal static DbContext CreateContext(
        ServiceProvider services,
        string connectionString
    )
    {
        const string inspection = """
            SELECT CASE WHEN COUNT(*) = 0 THEN 0
                WHEN COUNT(*) = 1 AND MAX(CASE WHEN column_name = 'owned_id' THEN 1 ELSE 0 END) = 1 THEN 1
                ELSE 2 END
            FROM information_schema.columns
            WHERE table_schema = 'dbo' AND table_name = 'sm_guard'
            """;

        var builder = new DbContextOptionsBuilder();
        builder.UseSqlServer(connectionString);
        builder.UseSqlServerSafeMigrations();
        builder.UseInternalServiceProvider(services);
        var options = (IDbContextOptionsBuilderInfrastructure)builder;
        options.AddOrUpdateExtension(new TransactionalProbe("Microsoft.EntityFrameworkCore.SqlServer", inspection));

        return new DbContext(builder.Options);
    }
}
