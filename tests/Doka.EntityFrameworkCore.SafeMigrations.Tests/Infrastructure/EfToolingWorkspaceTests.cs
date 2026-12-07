namespace Doka.EntityFrameworkCore.SafeMigrations.Tests;

/// <summary>Verifies what the tooling workspace copies, finds, passes to the tools and removes.</summary>
public sealed class EfToolingWorkspaceTests
{
    /// <summary>The copy holds the source files and none of the version control, build or editor directories.</summary>
    [Fact]
    public async Task CreateAsync_CopiesSourcesWithoutBuildOutputAndVersionControl()
    {
        // Arrange
        var source = Directory.CreateTempSubdirectory("safemigrations-source-");
        string[] kept = ["Directory.Build.props", "src/Product/Product.cs", "tests/Product.Tests/Nested/Case.cs"];
        string[] excluded =
        [
            ".git/config",
            "artifacts/bin/Product.dll",
            "src/Product/bin/Debug/Product.dll",
            "src/Product/obj/project.assets.json",
            "tests/Product.Tests/TestResults/run.trx",
            "benchmarks/BenchmarkDotNet.Artifacts/results.md",
            ".fastembed_cache/model.bin",
            ".idea/workspace.xml",
            ".vs/state.json",
        ];

        foreach (var file in kept.Concat(excluded))
        {
            var path = Path.Combine(source.FullName, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? source.FullName);
            await File.WriteAllTextAsync(path, file, TestContext.Current.CancellationToken);
        }

        try
        {
            // Act
            await using var workspace = await EfToolingWorkspace.CreateAsync(
                source.FullName,
                TestContext.Current.CancellationToken);

            var copied = Directory
                .EnumerateFiles(workspace.Root, "*", SearchOption.AllDirectories)
                .Select(file => Path
                    .GetRelativePath(workspace.Root, file)
                    .Replace('\\', '/'))
                .Order(StringComparer.Ordinal)
                .ToArray();

            var content = await File.ReadAllTextAsync(
                Path.Combine(workspace.Root, "src", "Product", "Product.cs"),
                TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(kept.Order(StringComparer.Ordinal), copied);
            Assert.Equal("src/Product/Product.cs", content);
        }
        finally
        {
            source.Delete(recursive: true);
        }
    }

    /// <summary>Disposing the workspace removes the copy and leaves the source tree in place.</summary>
    [Fact]
    public async Task DisposeAsync_RemovesTheCopyOnly()
    {
        // Arrange
        var source = Directory.CreateTempSubdirectory("safemigrations-source-");
        await File.WriteAllTextAsync(
            Path.Combine(source.FullName, "kept.txt"),
            "kept",
            TestContext.Current.CancellationToken);

        try
        {
            var workspace = await EfToolingWorkspace.CreateAsync(
                source.FullName,
                TestContext.Current.CancellationToken);

            var root = workspace.Root;
            var existedBefore = Directory.Exists(root);

            // Act
            await workspace.DisposeAsync();
            await workspace.DisposeAsync();

            // Assert
            Assert.True(existedBefore);
            Assert.False(Directory.Exists(root));
            Assert.True(File.Exists(Path.Combine(source.FullName, "kept.txt")));
        }
        finally
        {
            source.Delete(recursive: true);
        }
    }

    /// <summary>Every tools call runs the manifest tool without building, in the test's own configuration.</summary>
    [Fact]
    public void EfArguments_AppendConfigurationAndNoBuildToEveryCall()
    {
        // Arrange
        string[] arguments = ["migrations", "add", "Probe", "--project", "tests/Product.Tests"];

        // Act
        var actual = EfToolingWorkspace.EfArguments(arguments);

        // Assert
        Assert.Equal(
            [
                "tool",
                "run",
                "dotnet-ef",
                "--",
                "migrations",
                "add",
                "Probe",
                "--project",
                "tests/Product.Tests",
                "--configuration",
                EfToolingWorkspace.Configuration,
                "--no-build",
            ],
            actual);
    }

    /// <summary>The one generated file with the suffix is found, and its name gives the migration identifier.</summary>
    [Fact]
    public async Task FindGenerated_WithOneMatch_ReturnsTheFileAndItsMigrationId()
    {
        // Arrange
        var source = Directory.CreateTempSubdirectory("safemigrations-source-");
        Directory.CreateDirectory(Path.Combine(source.FullName, "Migrations"));
        string[] files = ["20261207000000_Probe.cs", "20261207000000_Probe.Designer.cs", "ProbeSnapshot.cs"];

        foreach (var file in files)
        {
            await File.WriteAllTextAsync(
                Path.Combine(source.FullName, "Migrations", file),
                string.Empty,
                TestContext.Current.CancellationToken);
        }

        try
        {
            await using var workspace = await EfToolingWorkspace.CreateAsync(
                source.FullName,
                TestContext.Current.CancellationToken);

            // Act
            var file = workspace.FindGenerated("Migrations", "_Probe.cs");
            var migrationId = EfToolingWorkspace.MigrationId(file);

            // Assert
            Assert.Equal(Path.Combine(workspace.Root, "Migrations", "20261207000000_Probe.cs"), file);
            Assert.Equal("20261207000000_Probe", migrationId);
        }
        finally
        {
            source.Delete(recursive: true);
        }
    }

    /// <summary>No match, several matches and a missing directory are each reported instead of guessed.</summary>
    /// <param name="directory">The directory to search.</param>
    /// <param name="suffix">The suffix to match.</param>
    [Theory]
    [InlineData("Migrations", "_Missing.cs")]
    [InlineData("Migrations", ".cs")]
    [InlineData("NoSuchDirectory", "_Probe.cs")]
    public async Task FindGenerated_WithoutExactlyOneMatch_Throws(
        string directory,
        string suffix
    )
    {
        // Arrange
        var source = Directory.CreateTempSubdirectory("safemigrations-source-");
        Directory.CreateDirectory(Path.Combine(source.FullName, "Migrations"));
        string[] files = ["20261207000000_Probe.cs", "20261207000001_Other.cs"];

        foreach (var file in files)
        {
            await File.WriteAllTextAsync(
                Path.Combine(source.FullName, "Migrations", file),
                string.Empty,
                TestContext.Current.CancellationToken);
        }

        try
        {
            await using var workspace = await EfToolingWorkspace.CreateAsync(
                source.FullName,
                TestContext.Current.CancellationToken);

            Exception? failure = null;

            // Act
            try
            {
                _ = workspace.FindGenerated(directory, suffix);
            }
            catch (InvalidOperationException exception)
            {
                failure = exception;
            }

            // Assert
            Assert.IsType<InvalidOperationException>(failure);
        }
        finally
        {
            source.Delete(recursive: true);
        }
    }

    /// <summary>A program that succeeded passes through; a failed one is reported with its output.</summary>
    [Fact]
    public void RequireSuccess_ReturnsASuccessAndReportsAFailureWithItsOutput()
    {
        // Arrange
        var success = new TestProcessResult(0, "built");
        var failed = new TestProcessResult(1, "error CS0001: sentinel");

        // Act
        var passed = EfToolingWorkspace.RequireSuccess(success, "dotnet build");
        var failure = Record.Exception(() => EfToolingWorkspace.RequireSuccess(failed, "dotnet build"));

        // Assert
        Assert.Same(success, passed);
        var exception = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("dotnet build exited with code 1", exception.Message, StringComparison.Ordinal);
        Assert.Contains("error CS0001: sentinel", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>The repository of the running tests is found, and its tree state is readable through Git.</summary>
    [Fact]
    public async Task ReadSourceTreeStateAsync_ReportsANewUntrackedFileOfTheRepository()
    {
        // Arrange
        var root = EfToolingWorkspace.FindRepositoryRoot();
        var repository = Directory.CreateTempSubdirectory("safemigrations-repository-");

        try
        {
            EfToolingWorkspace.RequireSuccess(
                await TestProcess.RunAsync(
                    "git",
                    ["init", "--quiet"],
                    repository.FullName,
                    environment: null,
                    standardInput: null,
                    TestContext.Current.CancellationToken),
                "git init");

            var clean = await EfToolingWorkspace.ReadSourceTreeStateAsync(
                repository.FullName,
                TestContext.Current.CancellationToken);

            await File.WriteAllTextAsync(
                Path.Combine(repository.FullName, "generated.cs"),
                string.Empty,
                TestContext.Current.CancellationToken);

            // Act
            var changed = await EfToolingWorkspace.ReadSourceTreeStateAsync(
                repository.FullName,
                TestContext.Current.CancellationToken);

            // Assert
            Assert.True(File.Exists(Path.Combine(root, "Doka.EntityFrameworkCore.SafeMigrations.slnx")));
            Assert.Equal(string.Empty, clean);
            Assert.Equal("?? generated.cs\n", changed);
        }
        finally
        {
            repository.Delete(recursive: true);
        }
    }
}
