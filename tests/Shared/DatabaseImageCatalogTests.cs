namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Checks embedded native image identities and strict parser behavior without starting Docker.</summary>
public sealed class DatabaseImageCatalogTests
{
    /// <summary>Every supported native target exists in the consuming assembly's canonical resource.</summary>
    /// <param name="target">The immutable qualification-stage name.</param>
    /// <param name="tag">The native repository and version preserved from qualification.</param>
    [Theory]
    [InlineData("mysql84", "mysql:8.4.13")]
    [InlineData("mysql97", "mysql:9.7.4")]
    [InlineData("mariadb1011", "mariadb:10.11.20")]
    [InlineData("mariadb114", "mariadb:11.4.14")]
    [InlineData("mariadb118", "mariadb:11.8.10")]
    [InlineData("mariadb123", "mariadb:12.3.4")]
    [InlineData("postgres14", "postgres:14.25")]
    [InlineData("postgres15", "postgres:15.20")]
    [InlineData("postgres16", "postgres:16.16")]
    [InlineData("postgres17", "postgres:17.12")]
    [InlineData("postgres18", "postgres:18.7")]
    [InlineData("sqlserver2019", "mcr.microsoft.com/mssql/server:2019-latest")]
    [InlineData("sqlserver2022", "mcr.microsoft.com/mssql/server:2022-latest")]
    [InlineData("sqlserver2025", "mcr.microsoft.com/mssql/server:2025-latest")]
    public void GetImage_DeclaredTargetResolvesExactTaggedDigest(
        string target,
        string tag
    )
    {
        // Arrange
        var prefix = tag + "@sha256:";

        // Act
        var image = DatabaseImageCatalog.GetImage(target);

        // Assert
        Assert.StartsWith(prefix, image, StringComparison.Ordinal);
        Assert.Equal(prefix.Length + 64, image.Length);
        Assert.All(
            image[prefix.Length..],
            static character =>
                Assert.True(character is >= '0' and <= '9' or >= 'a' and <= 'f'));
    }

    /// <summary>An undeclared stage cannot silently select a mutable or unrelated image.</summary>
    [Fact]
    public void GetImage_UnknownTargetRejectsSelection()
    {
        // Arrange
        const string target = "missing";

        // Act
        var failure = Record.Exception(() => DatabaseImageCatalog.GetImage(target));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    /// <summary>Explicit image overrides remain authoritative instead of being replaced by a default.</summary>
    /// <param name="configuredImage">The deliberately selected user image.</param>
    [Theory]
    [InlineData("private.example/custom:local")]
    [InlineData("  private.example/custom@sha256:0123456789  ")]
    public void Resolve_ExplicitImagePreservesExistingOverride(
        string configuredImage
    )
    {
        // Arrange
        var expected = configuredImage.Trim();

        // Act
        var image = DatabaseImageCatalog.Resolve("mariadb", "12.3.4", configuredImage);

        // Assert
        Assert.Equal(expected, image);
    }

    /// <summary>Supported version-only selections use the same immutable reference as the canonical target.</summary>
    /// <param name="configuredImage">An absent or whitespace-only override.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Resolve_SupportedVersionUsesCanonicalPin(
        string? configuredImage
    )
    {
        // Arrange
        var expected = DatabaseImageCatalog.GetImage("mariadb123");

        // Act
        var image = DatabaseImageCatalog.Resolve("mariadb", "12.3.4", configuredImage);

        // Assert
        Assert.Equal(expected, image);
    }

    /// <summary>Deliberately unlisted engine versions retain the preexisting explicit-version escape.</summary>
    [Fact]
    public void Resolve_ExplicitUnlistedVersionDoesNotSubstituteSupportedVersion()
    {
        // Arrange
        const string version = "99.0.1";

        // Act
        var image = DatabaseImageCatalog.Resolve("postgres", version, null);

        // Assert
        Assert.Equal("postgres:99.0.1", image);
    }

    /// <summary>Comments, line endings, other keys and other sections do not create targets or change an image.</summary>
    [Fact]
    public void Parse_CommentsOtherKeysAndOtherSectionsPreserveOnlyDeclaredTargets()
    {
        // Arrange
        var image = "mysql:8.4.13@sha256:" + new string('a', 64);
        using var reader = new StringReader(
            "name: product\r\n\r\n# services:\r\n#   hidden:\r\n#     image: hidden\r\n"
            + "services:\r\n  mysql84:\r\n    # image: commented\r\n"
            + $"    image: {image}\r\n    environment:\r\n      image: \"a value named image\"\r\n"
            + "volumes:\r\n  mysql84-data:\r\n");

        // Act
        var images = DatabaseImageCatalog.Parse(reader);

        // Assert
        var entry = Assert.Single(images);
        Assert.Equal("mysql84", entry.Key);
        Assert.Equal(image, entry.Value);
    }

    /// <summary>Every malformed service invalidates the file even after a valid service.</summary>
    /// <param name="invalid">The lines of a service that must be rejected.</param>
    [Theory]
    [InlineData("  mysql97:\n    command: [--verbose]\n")]
    [InlineData("  mysql97:\n    image: mysql:9.7.4\n")]
    [InlineData(
        "  mysql97:\n    image: mysql@sha256:"
        + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n")]
    [InlineData(
        "  mysql97:\n    image: mysql:9.7.4@sha256:"
        + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\n")]
    [InlineData(
        "  mysql97:\n    image: mysql:9.7.4@sha256:"
        + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n")]
    [InlineData(
        "  invalid_name:\n    image: mysql:9.7.4@sha256:"
        + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n")]
    [InlineData(
        "  mysql97:\n    image: mysql:9.7.4@sha256:"
        + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa # note\n")]
    [InlineData(
        "  mysql97:\n    image: mysql:9.7.4@sha256:"
        + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n    image: mysql:9.7.4@sha256:"
        + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n")]
    [InlineData(
        "  mysql97:\n    build:\n      target: mysql97\n    image: mysql:9.7.4@sha256:"
        + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n")]
    [InlineData("  mysql97\n")]
    public void Parse_InvalidServiceCannotHideBehindValidService(
        string invalid
    )
    {
        // Arrange
        var valid = "services:\n  mysql84:\n    image: mysql:8.4.13@sha256:" + new string('b', 64) + "\n";
        using var reader = new StringReader(valid + invalid);

        // Act
        // WHY: Record.Exception invokes its synchronous callback before returning; the reader remains owned here.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => DatabaseImageCatalog.Parse(reader));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    /// <summary>A service name that occurs twice is rejected even when both pin the same image.</summary>
    [Fact]
    public void Parse_DuplicateServiceRejectsFile()
    {
        // Arrange
        var service = "  mysql84:\n    image: mysql:8.4.13@sha256:" + new string('a', 64) + "\n";
        using var reader = new StringReader("services:\n" + service + service);

        // Act
        // WHY: Record.Exception finishes the parser callback before this method disposes its reader.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => DatabaseImageCatalog.Parse(reader));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    /// <summary>A file without a pinned service cannot establish an image inventory.</summary>
    /// <param name="file">The candidate file without a service.</param>
    [Theory]
    [InlineData("")]
    [InlineData("# No services\n\n")]
    [InlineData("services:\n")]
    [InlineData(
        "volumes:\n  mysql84:\n    image: mysql:8.4.13@sha256:"
        + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n")]
    public void Parse_FileWithoutServiceRejectsInventory(
        string file
    )
    {
        // Arrange
        using var reader = new StringReader(file);

        // Act
        // WHY: The synchronous parser callback cannot survive Record.Exception or reach the reader after disposal.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => DatabaseImageCatalog.Parse(reader));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }
}
