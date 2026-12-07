using Xunit.v3;

namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Checks the PostgreSQL assembly's scheduling and selected-case activation contract.</summary>
public sealed class PostgreSqlTestParallelismTests
{
    /// <summary>The assembly chooses per-class collections and at most four parallel workers.</summary>
    [Fact]
    public void AssemblyScheduling_UsesPerClassCollectionsAndFourWorkers()
    {
        // Arrange
        var assembly = typeof(PostgreSqlTestParallelismTests).Assembly;

        // Act
        var behavior = Assert.Single(
            assembly.GetCustomAttributesData(),
            static attribute =>
                attribute.AttributeType == typeof(CollectionBehaviorAttribute));

        var parallelization = assembly.GetCustomAttribute<ParallelizationAttribute>();

        // Assert
        Assert.Equal((int)CollectionBehavior.CollectionPerClass, behavior.ConstructorArguments[0].Value);
        Assert.NotNull(parallelization);
        Assert.Equal(4, parallelization.GetMaxThreads());
    }

    /// <summary>Only actual process-total allocation windows share the exclusive collection.</summary>
    [Fact]
    public void ExclusiveCollections_ContainOnlyProcessTotalAllocationCases()
    {
        // Arrange
        var collections = typeof(PostgreSqlTestParallelismTests)
            .Assembly
            .GetTypes()
            .Select(static type => (
                Type: type,
                Collection: type
                    .GetCustomAttributesData()
                    .Where(static attribute => attribute.AttributeType == typeof(CollectionAttribute))
                    .Select(static attribute => attribute.ConstructorArguments[0].Value as string)
                    .SingleOrDefault()))
            .Where(static entry => entry.Collection is not null)
            .ToArray();

        var classes = collections
            .Where(static entry => entry.Collection == ProcessWideTestGroup.Name)
            .Select(static entry => entry.Type)
            .ToArray();

        var columnAttribution = typeof(PostgreSqlColumnAttributionIntegrationTests);
        var columnCase = columnAttribution.GetMethod(
                nameof(PostgreSqlColumnAttributionIntegrationTests
                    .ColumnAttribution_PairedPlainAndMixedCatalogRuntimeFixtures))
            ?? throw new InvalidOperationException("The functional column-attribution case is missing.");

        // Act
        var methods = classes
            .SelectMany(static type => type.GetMethods())
            .Where(static method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .Select(static method => method.Name)
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToArray();

        // Assert
        Assert.Equal(typeof(PostgreSqlModelManagedDataAllocationIntegrationTests), Assert.Single(classes));

        // WHY: The only other collection is the EF Core tooling group, whose classes share one tools run and
        // must not work in the same project directory at once.
        Assert.All(
            collections.Where(static entry => entry.Collection != ProcessWideTestGroup.Name),
            static entry => Assert.Equal(PostgreSqlEfToolingTestGroup.Name, entry.Collection));

        Assert.Equal(
            [
                "ModelManagedData_FiftyThousandMixedRowsConvergeAndReplayIdempotently",
            ],
            methods);

        Assert.Null(typeof(PostgreSqlPerformanceIntegrationTests).GetCustomAttribute<CollectionAttribute>());

        // WHY: Statistical attribution moved to BenchmarkDotNet; all sixteen functional cases remain parallel.
        Assert.Null(columnAttribution.GetCustomAttribute<CollectionAttribute>());
        Assert.IsType<TheoryAttribute>(columnCase.GetCustomAttribute<FactAttribute>());
        Assert.Equal(
            16,
            columnCase
                .GetCustomAttributes<InlineDataAttribute>()
                .Count());
    }

    /// <summary>The original helper/model owner declares no tests that could be inherited twice.</summary>
    [Fact]
    public void FeatureClasses_DeclareIndependentCasesAndPreserveModelOwners()
    {
        // Arrange
        var originalOwner = typeof(PostgreSqlSafeMigrationIntegrationTests);
        var featureClasses = originalOwner
            .Assembly
            .GetTypes()
            .Where(type => !type.IsAbstract && originalOwner.IsAssignableFrom(type))
            .ToArray();

        // Act
        var declaredCases = featureClasses
            .SelectMany(static type => type.GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(static method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .ToArray();

        var inheritedCases = originalOwner
            .GetMethods()
            .Where(static method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .ToArray();

        var nestedTypes = originalOwner
            .GetNestedTypes(BindingFlags.NonPublic)
            .Where(static type => !type.IsDefined(
                typeof(CompilerGeneratedAttribute),
                inherit: false))
            .Select(static type => type.Name)
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToArray();

        // Assert
        Assert.True(originalOwner.IsAbstract);
        Assert.Empty(inheritedCases);
        Assert.Equal(53, featureClasses.Length);

        // WHY: The independent pre-cancellation and complete literal-contract cases add two unique methods.
        Assert.Equal(330, declaredCases.Length);
        Assert.Equal(
            330,
            declaredCases
                .Select(static method => method.Name)
                .Distinct(StringComparer.Ordinal)
                .Count());

        Assert.All(
            featureClasses,
            static type => Assert.True(typeof(PostgreSqlIntegrationTestBase).IsAssignableFrom(type)));

        Assert.Equal(
            [
                "BlockingProviderAnalyzer", "CountingDbConnection", "DerivedEntity", "MatchingDerivedContext",
                "SchemaChangingDerivedContext", "SnapshotFreeContext", "SnapshotFreeEntry",
                "StandaloneForeignKeyContext", "TransitionChild", "TransitionParent", "UnmappedValue",
            ],
            nestedTypes);
    }

    /// <summary>
    /// The assembly owns one container fixture, and only classes that start it through the integration base receive
    /// it.
    /// </summary>
    [Fact]
    public void FixtureConsumers_StartTheContainerThroughTheIntegrationBase()
    {
        // Arrange
        var assembly = typeof(PostgreSqlContainerFixture).Assembly;

        // Act
        var registration = Assert.Single(assembly.GetCustomAttributes<AssemblyFixtureAttribute>());
        var consumers = assembly
            .GetTypes()
            .Where(static type => !type.IsAbstract
                && type
                    .GetConstructors()
                    .Any(static constructor => constructor
                        .GetParameters()
                        .Any(static parameter => parameter.ParameterType == typeof(PostgreSqlContainerFixture))))
            .ToArray();

        // Assert
        Assert.Equal(typeof(PostgreSqlContainerFixture), registration.AssemblyFixtureType);
        Assert.Contains(typeof(PostgreSqlColumnsIntegrationTests), consumers);
        Assert.DoesNotContain(typeof(PostgreSqlTestParallelismTests), consumers);
        Assert.All(consumers, static type => Assert.True(typeof(PostgreSqlIntegrationTestBase).IsAssignableFrom(type)));
    }

    /// <summary>A fixture that no test starts never builds a container, also when it is disposed.</summary>
    [Fact]
    public async Task UnstartedFixture_NeverBuildsAContainer()
    {
        // Arrange
        var constructions = 0;
        var fixture = new PostgreSqlContainerFixture(() =>
        {
            constructions++;

            throw new InvalidOperationException("An unstarted fixture built a container.");
        });

        // Act
        await fixture.DisposeAsync();

        // Assert
        Assert.Equal(0, constructions);
    }
}
