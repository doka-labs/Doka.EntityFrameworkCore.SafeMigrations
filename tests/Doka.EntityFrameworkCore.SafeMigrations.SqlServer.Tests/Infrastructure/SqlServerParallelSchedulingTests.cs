using Xunit.v3;

namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Verifies SQL Server fixture selection and scheduling without constructing a container.</summary>
public sealed class SqlServerParallelSchedulingTests
{
    /// <summary>Uses independent class collections and at most four parallel workers.</summary>
    [Fact]
    public void Assembly_UsesFourIndependentCollections()
    {
        // Arrange
        var assembly = typeof(SqlServerContainerFixture).Assembly;

        // Act
        var behaviorData = Assert.Single(
            assembly.GetCustomAttributesData(),
            attribute => attribute.AttributeType == typeof(CollectionBehaviorAttribute));

        var parallelization = assembly.GetCustomAttribute<ParallelizationAttribute>();

        // Assert
        Assert.Equal((int)CollectionBehavior.CollectionPerClass, behaviorData.ConstructorArguments[0].Value);
        Assert.NotNull(parallelization);
        Assert.Equal(4, parallelization.GetMaxThreads());
    }

    /// <summary>Restricts exclusivity to the process-total allocation case rather than all live tests.</summary>
    [Fact]
    public void LiveClasses_BorrowFixtureMetadataWithoutBlanketCollectionSerialization()
    {
        // Arrange
        var assemblyTypes = typeof(SqlServerContainerFixture).Assembly.GetTypes();

        // Act
        var liveClasses = assemblyTypes
            .Where(type => !type.IsAbstract
                && typeof(SqlServerIntegrationTestBase).IsAssignableFrom(type))
            .ToArray();

        var collectionClasses = liveClasses
            .Select(static type => (
                Type: type,
                Collection: type
                    .GetCustomAttributesData()
                    .Where(static attribute => attribute.AttributeType == typeof(CollectionAttribute))
                    .Select(static attribute => attribute.ConstructorArguments[0].Value as string)
                    .SingleOrDefault()))
            .Where(static entry => entry.Collection is not null)
            .ToArray();

        var exclusiveClasses = collectionClasses
            .Where(static entry => entry.Collection == ProcessWideTestGroup.Name)
            .Select(static entry => entry.Type)
            .ToArray();

        var toolingClasses = collectionClasses
            .Where(static entry => entry.Collection == SqlServerEfToolingTestGroup.Name)
            .Select(static entry => entry.Type)
            .ToArray();

        var collectionOwners = assemblyTypes
            .Where(type =>
                typeof(ICollectionFixture<SqlServerContainerFixture>).IsAssignableFrom(type))
            .ToArray();

        var allocationCollection = Assert.Single(
            typeof(SqlServerSafeMigrationAllocationIntegrationTests)
                .GetCustomAttributesData(),
            attribute => attribute.AttributeType == typeof(CollectionAttribute));

        var exclusiveDefinition = Assert.Single(
            typeof(ProcessWideTestGroup)
                .GetCustomAttributes(typeof(CollectionDefinitionAttribute), false)
                .Cast<CollectionDefinitionAttribute>());

        // Assert
        Assert.True(liveClasses.Length >= 52);
        Assert.All(
            liveClasses,
            type => Assert.Contains(
                type.GetConstructors(),
                static constructor => constructor
                    .GetParameters()
                    .Any(static parameter => parameter.ParameterType == typeof(SqlServerContainerFixture))));

        Assert.Equal([typeof(SqlServerSafeMigrationAllocationIntegrationTests)], exclusiveClasses);

        // WHY: The only other collection is the EF Core tooling group, whose classes share one tools run and
        // must not work in the same project directory at once.
        Assert.Equal([typeof(SqlServerEfToolingDeploymentTests)], toolingClasses);
        Assert.Equal(exclusiveClasses.Length + toolingClasses.Length, collectionClasses.Length);
        Assert.Equal(ProcessWideTestGroup.Name, allocationCollection.ConstructorArguments[0].Value);
        Assert.True(exclusiveDefinition.DisableParallelization);
        Assert.Empty(collectionOwners);
    }

    /// <summary>Prevents abstract helper ownership from rediscovering the original cases in every leaf.</summary>
    [Fact]
    public void HelperBase_DeclaresNoTestCases()
    {
        // Arrange
        var helperBase = typeof(SqlServerSafeMigrationIntegrationTests);

        // Act
        var declaredTests = helperBase
            .GetMethods()
            .Where(method => method.GetCustomAttributes(typeof(FactAttribute), true)
                    .Length
                != 0)
            .ToArray();

        // Assert
        Assert.True(helperBase.IsAbstract);
        Assert.Empty(declaredTests);
    }

    /// <summary>
    /// The assembly owns one container fixture, and only classes that start it through the integration base receive
    /// it.
    /// </summary>
    [Fact]
    public void FixtureConsumers_StartTheContainerThroughTheIntegrationBase()
    {
        // Arrange
        var assembly = typeof(SqlServerContainerFixture).Assembly;

        // Act
        var registration = Assert.Single(assembly.GetCustomAttributes<AssemblyFixtureAttribute>());
        var consumers = assembly
            .GetTypes()
            .Where(static type => !type.IsAbstract
                && type
                    .GetConstructors()
                    .Any(static constructor => constructor
                        .GetParameters()
                        .Any(static parameter => parameter.ParameterType == typeof(SqlServerContainerFixture))))
            .ToArray();

        // Assert
        Assert.Equal(typeof(SqlServerContainerFixture), registration.AssemblyFixtureType);
        Assert.Contains(typeof(SqlServerSafeMigrationBasicIntegrationTests), consumers);
        Assert.DoesNotContain(typeof(SqlServerOperationMatrixCoverageTests), consumers);
        Assert.All(consumers, static type => Assert.True(typeof(SqlServerIntegrationTestBase).IsAssignableFrom(type)));
    }

    /// <summary>A fixture that no test starts never builds a container, also when it is disposed.</summary>
    [Fact]
    public async Task UnstartedFixture_NeverBuildsAContainer()
    {
        // Arrange
        var constructions = 0;
        var fixture = new SqlServerContainerFixture(() =>
        {
            constructions++;

            throw new InvalidOperationException("An unstarted fixture built a container.");
        });

        // Act
        await fixture.DisposeAsync();

        // Assert
        Assert.Equal(0, constructions);
    }

    /// <summary>The live fact and the live theory skip for the same reason on the same hosts.</summary>
    [Fact]
    public void NativeSkipMetadata_IsTheSameForFactsAndTheories()
    {
        // Arrange
        var nativeHost = RuntimeInformation.OSArchitecture == Architecture.X64;

        // Act
        var fact = new SqlServerLiveFactAttribute();
        var theory = new SqlServerLiveTheoryAttribute();

        // Assert
        Assert.Equal(nativeHost, fact.Skip is null);
        Assert.Equal(fact.Skip, theory.Skip);
    }
}
