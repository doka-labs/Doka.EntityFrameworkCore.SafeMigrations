namespace Doka.EntityFrameworkCore.SafeMigrations.Tests;

/// <summary>Verifies how a child program is started, fed, observed and ended.</summary>
public sealed class TestProcessTests
{
    private const string Shell = "/bin/sh";

    /// <summary>A finished program reports its exit code and what it wrote to both streams.</summary>
    [Fact]
    public async Task RunAsync_ReturnsExitCodeAndBothOutputStreams()
    {
        // Arrange
        string[] arguments = ["-c", "printf out; printf err >&2; exit 3"];

        // Act
        var result = await TestProcess.RunAsync(
            Shell,
            arguments,
            Path.GetTempPath(),
            environment: null,
            standardInput: null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(3, result.ExitCode);
        Assert.Equal("outerr", result.Output);
    }

    /// <summary>Standard input reaches the program and is closed, so a reader of it ends.</summary>
    [Fact]
    public async Task RunAsync_WritesStandardInputAndClosesIt()
    {
        // Arrange
        string[] arguments = ["-c", "cat"];

        // Act
        var result = await TestProcess.RunAsync(
            Shell,
            arguments,
            Path.GetTempPath(),
            environment: null,
            "SELECT 1;\n",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("SELECT 1;\n", result.Output);
    }

    /// <summary>A given variable is set, a null value removes an inherited one, and the tool language is fixed.</summary>
    [Fact]
    public async Task RunAsync_SetsRemovesAndFixesEnvironmentVariables()
    {
        // Arrange
        const string inherited = "SAFE_MIGRATIONS_TEST_PROCESS_INHERITED";
        Environment.SetEnvironmentVariable(inherited, "from-the-shell");
        string[] arguments =
        [
            "-c",
            $"printf '%s|%s|%s|%s' \"$SAFE_MIGRATIONS_TEST_PROCESS_SET\" \"${{{inherited}-unset}}\" "
            + "\"$DOTNET_CLI_UI_LANGUAGE\" \"$LC_ALL\"",
        ];

        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["SAFE_MIGRATIONS_TEST_PROCESS_SET"] = "given",
            [inherited] = null,
        };

        try
        {
            // Act
            var result = await TestProcess.RunAsync(
                Shell,
                arguments,
                Path.GetTempPath(),
                environment,
                standardInput: null,
                TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal("given|unset|en-US|C", result.Output);
        }
        finally
        {
            Environment.SetEnvironmentVariable(inherited, null);
        }
    }

    /// <summary>The program starts in the given directory.</summary>
    [Fact]
    public async Task RunAsync_StartsInTheWorkingDirectory()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory("safemigrations-process-");
        await File.WriteAllTextAsync(
            Path.Combine(directory.FullName, "only-here.txt"),
            string.Empty,
            TestContext.Current.CancellationToken);

        string[] arguments = ["-c", "ls"];

        try
        {
            // Act
            var result = await TestProcess.RunAsync(
                Shell,
                arguments,
                directory.FullName,
                environment: null,
                standardInput: null,
                TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal("only-here.txt\n", result.Output);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>A program that does not exist is reported instead of being treated as a failed run.</summary>
    [Fact]
    public async Task RunAsync_WhenTheProgramDoesNotExist_Throws()
    {
        // Arrange
        var missing = Path.Combine(
            Path.GetTempPath(),
            "safemigrations-no-such-program-"
            + Guid
                .NewGuid()
                .ToString("N"));

        // Act
        var failure = await Record.ExceptionAsync(() => TestProcess.RunAsync(
            missing,
            [],
            Path.GetTempPath(),
            environment: null,
            standardInput: null,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<Win32Exception>(failure, exactMatch: false);
    }

    /// <summary>Cancellation ends the wait and the program, so nothing keeps running behind the test.</summary>
    [Fact]
    public async Task RunAsync_WhenCanceled_EndsTheProgram()
    {
        // Arrange
        var marker = Path.Combine(
            Path.GetTempPath(),
            "safemigrations-process-"
            + Guid
                .NewGuid()
                .ToString("N"));

        string[] arguments = ["-c", $"printf '%s' \"$$\" > '{marker}.tmp'; mv '{marker}.tmp' '{marker}'; exec cat"];
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        try
        {
            // Act
            // WHY: The run never ends on its own: its standard input stays open until the runner closes it, and
            // the runner is still writing the endless input below when the cancellation arrives.
            var run = TestProcess.RunAsync(
                Shell,
                arguments,
                Path.GetTempPath(),
                environment: null,
                new string('x', 64 * 1024 * 1024),
                cancellation.Token);

            while (!File.Exists(marker))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
            }

            var processId = int.Parse(
                await File.ReadAllTextAsync(marker, TestContext.Current.CancellationToken),
                CultureInfo.InvariantCulture);

            using var program = Process.GetProcessById(processId);
            await cancellation.CancelAsync();
            var failure = await Record.ExceptionAsync(() => run);
            await program.WaitForExitAsync(TestContext.Current.CancellationToken);

            // Assert
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
            Assert.True(program.HasExited);
        }
        finally
        {
            File.Delete(marker);
        }
    }
}
