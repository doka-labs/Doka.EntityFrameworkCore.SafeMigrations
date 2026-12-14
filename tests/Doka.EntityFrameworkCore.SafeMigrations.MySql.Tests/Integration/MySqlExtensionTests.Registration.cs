namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

public sealed partial class MySqlExtensionTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("revision")]
    [InlineData("second")]
    [InlineData("sync")]
    [InlineData("duplicate")]
    public async Task Create_ExtensionProfile_OwnsItsServiceProvider(
        string scenario
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        await using var context = Create(connectionString, scenario);

        // Assert
        var options = context.GetService<IDbContextOptions>();
        var core = Assert.IsType<CoreOptionsExtension>(options.FindExtension<CoreOptionsExtension>());
        Assert.NotNull(core.InternalServiceProvider);
    }

    [Fact]
    public async Task Generate_MultipleRevisions_AuthorsLatestRevision()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var context = Create(connectionString, "revision");

        // Act
        var operations = Compile(context, new ProbeOperation());

        // Assert
        var envelope = Assert.IsType<SafeMigrationExtensionOperation>(Assert.Single(operations));
        Assert.Equal(2, envelope.Version);
        Assert.Equal("probe", envelope.ContractId);
    }

    [Fact]
    public async Task ExecuteAsync_MultipleRevisions_UsesOriginalRevision()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await CreateDatabaseAsync(cancellationToken);
        await using var context = Create(connectionString, "revision");
        await context.Database.OpenConnectionAsync(cancellationToken);
        var original = Stream();

        // Act
        await ExecuteOperationsAsync(context, original, cancellationToken);
        var state = await ProbeHandler.ReadAsync(context, cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationExtensionState.Present, state);
    }

    [Theory]
    [InlineData("duplicate", "Ambiguous")]
    [InlineData("provider", "Incompatible")]
    public async Task Generate_InvalidHandlerAfterValidPrefix_DoesNotPublishPartialSource(
        string problem,
        string expected
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var context = Create(connectionString, problem);
        var output = new IndentedStringBuilder();
        output.Append("existing");
        MigrationOperation[] operations = [new DropTableOperation { Name = "prefix" }, new ProbeOperation()];

        // Act
        // WHY: Record executes the generator synchronously while the context is alive.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => GenerateSource(context, operations, output));

        // Assert
        Assert.Contains(
            expected,
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.Equal("existing", output.ToString());
    }

    [Fact]
    public async Task Generate_RawSqlWithRegisteredHandler_RefusesSource()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var context = Create(connectionString);
        var output = new IndentedStringBuilder();
        var operation = new SqlOperation { Sql = "CREATE TABLE sm_probe (id INT NOT NULL PRIMARY KEY)" };

        // Act
        // WHY: Record executes the generator synchronously while the context is alive.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => GenerateSource(context, [operation], output));

        // Assert
        Assert.IsType<NotSupportedException>(error);
        Assert.Equal(0, output.Length);
    }
}
