using Xunit.v3;

namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Locks the scheduling and ownership boundaries without constructing a native engine.</summary>
public sealed class MySqlParallelTestStructureTests
{
    /// <summary>
    /// The runnable families are independent collections, not inherited copies of abstract-base facts.
    /// </summary>
    [Fact]
    public void FeatureClassesRetainFixtureContractWithoutInheritedRunnableMethods()
    {
        // Arrange
        var helperOwner = typeof(MySqlSafeMigrationIntegrationTests);
        var featureClasses = helperOwner
            .Assembly
            .GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(helperOwner))

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        // Act
        var inheritedTests = helperOwner
            .GetMethods()
            .Where(method => method
                .GetCustomAttributes<FactAttribute>()
                .Any())

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        var declaredTests = featureClasses
            .SelectMany(type =>
                type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method
                .GetCustomAttributes<FactAttribute>()
                .Any())

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        var checkBypassMethod = typeof(MySqlColumnsAtomicRequiredAddConcurrencyIntegrationTests).GetMethod(
            nameof(MySqlColumnsAtomicRequiredAddConcurrencyIntegrationTests
                .AtomicRequiredAddConcurrencyPreservesNullAndBarrierAfterWriterCheckBypass));

        var projectedProtectionMethod = typeof(MySqlColumnsRequiredDefaultsProjectedAddsIntegrationTests).GetMethod(
            nameof(MySqlColumnsRequiredDefaultsProjectedAddsIntegrationTests
                .RequiredDefaultProjectedNoDefaultAddRejectsDisabledMariaCheckProtection));

        var unrelatedTimeoutMethod = typeof(MySqlPerformanceIntegrationTests).GetMethod(
            nameof(MySqlPerformanceIntegrationTests.Analyzer_CommandTimeoutAssertionRejectsUnrelatedNativeFailure));

        // Assert
        Assert.True(helperOwner.IsAbstract);
        Assert.Empty(inheritedTests);

        // WHY: Exact feature-family coverage includes custom Fact subclasses; approximate counts can hide omissions.
        Assert.Equal(84, featureClasses.Length);

        // WHY: The native timeout's unrelated-error negative control adds one selectable method;
        // theory case splits retain the original method identities rather than multiplying this count.
        // Generated tooling facts are not integration-helper subclasses and do not belong to this count.
        Assert.Equal(659, declaredTests.Length);
        Assert.Equal(
            659,
            declaredTests
                .Select(method => method.Name)
                .Distinct(StringComparer.Ordinal)
                .Count());

        Assert.NotNull(checkBypassMethod);
        Assert.Equal(typeof(MySqlColumnsAtomicRequiredAddConcurrencyIntegrationTests), checkBypassMethod.DeclaringType);
        Assert.NotNull(projectedProtectionMethod);
        Assert.Equal(
            typeof(MySqlColumnsRequiredDefaultsProjectedAddsIntegrationTests),
            projectedProtectionMethod.DeclaringType);

        Assert.NotNull(unrelatedTimeoutMethod);
        Assert.Equal(typeof(MySqlPerformanceIntegrationTests), unrelatedTimeoutMethod.DeclaringType);

        Assert.Contains(typeof(MySqlTablesIntegrationTests), featureClasses);
        Assert.Contains(typeof(MySqlInnoDbTableIntegrationTests), featureClasses);
        Assert.Contains(typeof(MySqlColumnsIntegrationTests), featureClasses);
        Assert.Contains(typeof(MySqlPerformanceIntegrationTests), featureClasses);
        Assert.Contains(typeof(MySqlGeneratedCaseIntegrationTests), featureClasses);
        Assert.Contains(typeof(MySqlProvider106IntegrationTests), featureClasses);
        Assert.Contains(typeof(MySqlIndependentColumnDropIntegrationTests), featureClasses);
        Assert.Contains(typeof(MySqlIndexDropIntegerWideningIntegrationTests), featureClasses);
        Assert.All(
            featureClasses,
            type =>
            {
                Assert.True(typeof(MySqlIntegrationTestBase).IsAssignableFrom(type));
                Assert.NotNull(type.GetConstructor([typeof(MySqlEngineContainerFixture)]));
                Assert.All(
                    type
                        .GetMethods()
                        .Where(method => method
                            .GetCustomAttributes<FactAttribute>()
                            .Any()),
                    method => Assert.Equal(type, method.DeclaringType));
            });
    }

    /// <summary>
    /// The assembly owns one engine fixture, and only classes that start it through the integration base receive it.
    /// </summary>
    [Fact]
    public void EveryFixtureConsumerStartsTheEngineThroughTheIntegrationBase()
    {
        // Arrange
        var assembly = typeof(MySqlEngineContainerFixture).Assembly;

        // Act
        var registration = Assert.Single(assembly.GetCustomAttributes<AssemblyFixtureAttribute>());
        var consumers = assembly
            .GetTypes()
            .Where(static type => !type.IsAbstract
                && type
                    .GetConstructors()
                    .Any(static constructor => constructor
                        .GetParameters()
                        .Any(static parameter => parameter.ParameterType == typeof(MySqlEngineContainerFixture))))
            .ToArray();

        // Assert
        Assert.Equal(typeof(MySqlEngineContainerFixture), registration.AssemblyFixtureType);
        Assert.Contains(typeof(MySqlTablesIntegrationTests), consumers);
        Assert.DoesNotContain(typeof(MySqlRuntimeDiagnosticsTests), consumers);
        Assert.All(consumers, static type => Assert.True(typeof(MySqlIntegrationTestBase).IsAssignableFrom(type)));
    }

    /// <summary>A fixture that no test starts never builds a container, also when it is disposed.</summary>
    [Fact]
    public async Task UnstartedFixtureNeverBuildsAContainer()
    {
        // Arrange
        var constructions = 0;
        var fixture = new MySqlEngineContainerFixture(
            lowerCaseTableNames: null,
            () =>
            {
                constructions++;

                throw new InvalidOperationException("An unstarted fixture built a container.");
            });

        // Act
        await fixture.DisposeAsync();

        // Assert
        Assert.Equal(0, constructions);
    }

    /// <summary>A failed container build is reported to every caller of the shared startup.</summary>
    [Fact]
    public async Task FailedContainerBuildFailsEveryStartOnce()
    {
        // Arrange
        var constructions = 0;
        var fixture = new MySqlEngineContainerFixture(
            lowerCaseTableNames: null,
            () =>
            {
                constructions++;

                throw new InvalidOperationException("container build sentinel");
            });

        // Act
        var first = await Record.ExceptionAsync(() => fixture.StartAsync(TestContext.Current.CancellationToken));
        var second = await Record.ExceptionAsync(() => fixture.StartAsync(TestContext.Current.CancellationToken));
        await fixture.DisposeAsync();

        // Assert
        Assert.Equal(1, constructions);
        Assert.IsType<InvalidOperationException>(first);
        Assert.Same(first, second);
    }

    /// <summary>
    /// Only process-wide retention and process-total measurement contracts opt out of class parallelism.
    /// </summary>
    [Fact]
    public void OnlyProvenProcessWideContractsUseExclusiveCollection()
    {
        // Arrange
        var assembly = typeof(MySqlEngineContainerFixture).Assembly;
        var parallelization = assembly.GetCustomAttribute<ParallelizationAttribute>();
        var definition = typeof(ProcessWideTestGroup).GetCustomAttribute<CollectionDefinitionAttribute>();

        // Act
        var exclusiveClasses = assembly
            .GetTypes()
            .Where(type => type
                .GetCustomAttributesData()
                .Where(attribute => attribute.AttributeType == typeof(CollectionAttribute))
                .Select(attribute => attribute.ConstructorArguments[0].Value as string)
                .Contains(ProcessWideTestGroup.Name))

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        // Assert
        Assert.NotNull(parallelization);
        Assert.Equal(4, parallelization.GetMaxThreads());
        Assert.NotNull(definition);
        Assert.True(definition.DisableParallelization);
        Assert.Equal(
            new[] { typeof(MySqlProcessWidePerformanceIntegrationTests), typeof(MySqlRuntimeDiagnosticsRetentionTests) }
                .OrderBy(type => type.Name, StringComparer.Ordinal),
            exclusiveClasses.OrderBy(type => type.Name, StringComparer.Ordinal));

        Assert.Equal(
            nameof(MySqlProcessWidePerformanceIntegrationTests
                .ModelManagedData_FiftyThousandMixedRowsConvergeAndReplayIdempotently),
            Assert.Single(
                    typeof(MySqlProcessWidePerformanceIntegrationTests).GetMethods(),
                    method => method
                        .GetCustomAttributes<FactAttribute>()
                        .Any())
                .Name);

        Assert.Null(typeof(MySqlPerformanceIntegrationTests).GetCustomAttribute<CollectionAttribute>());
        Assert.Null(typeof(MySqlRuntimeDiagnosticsTests).GetCustomAttribute<CollectionAttribute>());
    }
}
