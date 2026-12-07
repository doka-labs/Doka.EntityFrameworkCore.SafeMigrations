namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Verifies which EF Core dependency declarations count as a bounded range.</summary>
public sealed class EfCoreDependencyRangeTests
{
    /// <summary>A range with an inclusive lower and an exclusive upper bound yields its lower bound.</summary>
    /// <param name="range">The declared version range.</param>
    [Theory]
    [InlineData("[10.0.15, 10.1.0)")]
    [InlineData("[10.0.15,10.1.0)")]
    public void TryReadLowerBound_ReadsABoundedRange(
        string range
    )
    {
        // Arrange
        var nuspec = Nuspec($"""<dependency id="Microsoft.EntityFrameworkCore.Relational" version="{range}" />""");

        // Act
        var bounded = EfCoreDependencyRange.TryReadLowerBound(nuspec, out var lowerBound);

        // Assert
        Assert.True(bounded);
        Assert.Equal("10.0.15", lowerBound);
    }

    /// <summary>A missing dependency, an open range or an exact version is not a bounded range.</summary>
    /// <param name="dependencies">The dependency elements of the manifest.</param>
    [Theory]
    [InlineData("")]
    [InlineData("""<dependency id="Microsoft.EntityFrameworkCore" version="[10.0.15, 10.1.0)" />""")]
    [InlineData("""<dependency id="Microsoft.EntityFrameworkCore.Relational" version="10.0.15" />""")]
    [InlineData("""<dependency id="Microsoft.EntityFrameworkCore.Relational" version="[10.0.15, )" />""")]
    [InlineData("""<dependency id="Microsoft.EntityFrameworkCore.Relational" version="[10.0.15]" />""")]
    [InlineData("""<dependency id="Microsoft.EntityFrameworkCore.Relational" version="(10.0.15, 10.1.0)" />""")]
    [InlineData("""<dependency id="Microsoft.EntityFrameworkCore.Relational" version="[10.0.15, 10.1.0]" />""")]
    [InlineData(
        """
        <dependency id="Microsoft.EntityFrameworkCore.Relational" version="[10.0.15, 10.1.0)" />
        <dependency id="Microsoft.EntityFrameworkCore.Relational" version="[10.0.14, 10.1.0)" />
        """)]
    public void TryReadLowerBound_RejectsEveryOtherDeclaration(
        string dependencies
    )
    {
        // Arrange
        var nuspec = Nuspec(dependencies);

        // Act
        var bounded = EfCoreDependencyRange.TryReadLowerBound(nuspec, out var lowerBound);

        // Assert
        Assert.False(bounded);
        Assert.Equal(string.Empty, lowerBound);
    }

    private static string Nuspec(
        string dependencies
    ) =>
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
          <metadata>
            <dependencies>
              <group targetFramework="net10.0">
                {dependencies}
              </group>
            </dependencies>
          </metadata>
        </package>
        """;
}
