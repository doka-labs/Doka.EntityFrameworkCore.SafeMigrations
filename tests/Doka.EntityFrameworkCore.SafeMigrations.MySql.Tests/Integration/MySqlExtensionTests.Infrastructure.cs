namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

public sealed partial class MySqlExtensionTests
{
    private SafeMigrationDbContext Create(
        string connectionString,
        string? scenario = null
    )
    {
        var builder = new DbContextOptionsBuilder<SafeMigrationDbContext>();
        builder.UseMySql(connectionString, Fixture.ServerVersion);
        builder.UseMySqlSafeMigrations();
        var options = (IDbContextOptionsBuilderInfrastructure)builder;
        if (scenario == "sync")
        {
            options.AddOrUpdateExtension(new SyncHandler());
        }
        else if (scenario != "missing")
        {
            options.AddOrUpdateExtension(new ProbeHandler { Scenario = scenario });
        }

        if (scenario == "second")
        {
            options.AddOrUpdateExtension(new SecondHandler());
        }

        if (scenario == "revision")
        {
            options.AddOrUpdateExtension(new NewRevision());
        }

        if (scenario == "duplicate")
        {
            options.AddOrUpdateExtension(new DuplicateHandler());
        }

        return SafeMigrationDbContext.CreateOwned(builder);
    }

    private static List<MigrationOperation> Stream(
        bool remove = false,
        int version = 1,
        string? scenario = null
    )
    {
        var builder = new MigrationBuilder("Doka.EntityFrameworkCore.MySql");
        builder.Operations.Add(new ProbeOperation { Remove = remove });
        var plan = new SafeMigrationExtensionPlan(new ProbeHandler { Scenario = scenario }, builder.Operations[^1]);
        SafeMigrationExtensions.Bind(builder, "probe", version, plan.Fingerprint);

        return builder.Operations;
    }

    private static IReadOnlyList<MigrationOperation> Compile(
        DbContext context,
        MigrationOperation operation
    )
    {
        var source = new IndentedStringBuilder();
        GenerateSource(context, [operation], source);

        return LoadMigration(source)
            .UpOperations;
    }

    private static void GenerateSource(
        DbContext context,
        IReadOnlyList<MigrationOperation> operations,
        IndentedStringBuilder source
    )
    {
        var services = new ServiceCollection();
        services.AddEntityFrameworkDesignTimeServices();
        services.AddDbContextDesignTimeServices(context);
        new MySqlDesignTimeServices().ConfigureDesignTimeServices(services);
        new MySqlSafeMigrationDesignTimeServices().ConfigureDesignTimeServices(services);
        using var design = services.BuildServiceProvider();
        var generator = design.GetRequiredService<ICSharpMigrationOperationGenerator>();
        generator.Generate("builder", operations, source);
    }

    private static Migration LoadMigration(
        IndentedStringBuilder source,
        IndentedStringBuilder? down = null
    )
    {
        var assembly = MySqlGeneratedMigrationCompiler.Compile(
            $$"""
            using Microsoft.EntityFrameworkCore.Migrations;
            public sealed class ProbeMigration : Migration
            {
                protected override void Up(MigrationBuilder builder)
                {
                    {{source}}
                }

                protected override void Down(MigrationBuilder builder)
                {
                    {{down}}
                }
            }
            """);

        return (Migration)Activator.CreateInstance(assembly.GetType("ProbeMigration", true)!)!;
    }
}
