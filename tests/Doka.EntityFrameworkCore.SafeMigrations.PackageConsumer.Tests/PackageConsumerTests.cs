namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Verifies what the packed packages deliver to a project that consumes nothing but them.</summary>
/// <remarks>
/// WHY: The consumers restore into one packages folder and build in one directory tree, so these tests run
/// alone and one after another.
/// </remarks>
[Collection(ProcessWideTestGroup.Name)]
public sealed partial class PackageConsumerTests : IClassFixture<PackedPackages>
{
    private readonly PackedPackages _packages;

    /// <summary>Receives the packed packages and the consumers built against them.</summary>
    /// <param name="packages">The shared packages fixture.</param>
    public PackageConsumerTests(
        PackedPackages packages
    )
    {
        _packages = packages;
    }

    /// <summary>Supplies every database adapter.</summary>
    public static TheoryData<string> Providers => [.. PackageConsumerProfile.Providers];

    /// <summary>Supplies every database adapter with every design-time profile.</summary>
    public static TheoryData<string, string> Cells => new(Combine(PackageConsumerProfile.All));

    /// <summary>Supplies every database adapter with the profiles that can scaffold.</summary>
    public static TheoryData<string, string> DesignTimeCells => new(Combine(PackageConsumerProfile.DesignTime));

    /// <summary>The core package accepts EF Core from an inclusive lower up to an exclusive upper bound.</summary>
    [Fact]
    public async Task CorePackageDeclaresABoundedEfCoreRange()
    {
        // Arrange
        var staging = await _packages.GetStagingAsync(TestContext.Current.CancellationToken);

        // Act
        var bounded = EfCoreDependencyRange.TryReadLowerBound(staging.CoreNuspec, out var lowerBound);

        // Assert
        Assert.True(bounded);
        Assert.Equal(staging.EfCoreVersion, lowerBound);
    }

    /// <summary>The consumer resolves the packages of its adapter and profile and no others.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the consumer.</param>
    [Theory]
    [MemberData(nameof(Cells))]
    public async Task ConsumerResolvesItsProviderGraphAndNothingElse(
        string provider,
        string profile
    )
    {
        // Arrange
        var staging = await _packages.GetStagingAsync(TestContext.Current.CancellationToken);
        var cell = await _packages.GetCellAsync(provider, profile, TestContext.Current.CancellationToken);
        var assetsFile = Assert.IsType<string>(cell.AssetsFile);

        // Act
        var libraries = ConsumerAssetsContract.ReadLibraries(
            await File.ReadAllTextAsync(assetsFile, TestContext.Current.CancellationToken));

        var violations = ConsumerAssetsContract.FindViolations(provider, profile, libraries, staging.PinnedVersions);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>
    /// The consumer compiles against the packaged API, and the compiled program finds every packaged contract it
    /// checks, including the design-time registration its profile calls for.
    /// </summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the consumer.</param>
    [Theory]
    [MemberData(nameof(Cells))]
    public async Task ConsumerProgramVerifiesThePackagedContracts(
        string provider,
        string profile
    )
    {
        // Arrange
        var packages = _packages;

        // Act
        var cell = await packages.GetCellAsync(provider, profile, TestContext.Current.CancellationToken);

        // Assert
        var run = Assert.IsType<TestProcessResult>(cell.Run ?? cell.Build ?? cell.Restore);
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.NotNull(cell.Run);
    }

    private static IEnumerable<(string Provider, string Profile)> Combine(
        string[] profiles
    ) => PackageConsumerProfile.Providers.SelectMany(provider => profiles.Select(profile => (provider, profile)));
}
