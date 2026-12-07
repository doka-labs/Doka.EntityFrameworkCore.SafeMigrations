namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Runs an external program to its end and returns what it wrote.</summary>
internal static class TestProcess
{
    /// <summary>Starts a program, feeds its standard input and waits for its exit.</summary>
    /// <param name="fileName">The program to start.</param>
    /// <param name="arguments">The arguments, each passed as its own value.</param>
    /// <param name="workingDirectory">The directory the program starts in.</param>
    /// <param name="environment">
    /// Environment variables for the program on top of those of this process, or null. A null value removes the
    /// variable, so a value of the developer's shell cannot reach the program.
    /// </param>
    /// <param name="standardInput">Text written to the program's standard input, or null.</param>
    /// <param name="cancellationToken">The token to observe while the program runs; cancellation ends it.</param>
    /// <returns>The exit code and the output of the program.</returns>
    /// <exception cref="InvalidOperationException">The program could not be started.</exception>
    public static async Task<TestProcessResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment,
        string? standardInput,
        CancellationToken cancellationToken
    )
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // WHY: Several checks compare the text a tool prints; a localized tool or shell would change that text
        // without any change in the product.
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        startInfo.Environment["LC_ALL"] = "C";
        startInfo.Environment["LANG"] = "C";

        if (environment is not null)
        {
            foreach (var (name, value) in environment)
            {
                if (value is null)
                {
                    startInfo.Environment.Remove(name);
                }
                else
                {
                    startInfo.Environment[name] = value;
                }
            }
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"The program {fileName} could not be started.");

        try
        {
            // WHY: Both pipes drain while the program runs; a full pipe would block it.
            var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var standardError = process.StandardError.ReadToEndAsync(cancellationToken);

            if (standardInput is not null)
            {
                await process.StandardInput.WriteAsync(standardInput.AsMemory(), cancellationToken);
            }

            process.StandardInput.Close();
            await process.WaitForExitAsync(cancellationToken);

            return new TestProcessResult(process.ExitCode, await standardOutput + await standardError);
        }
        finally
        {
            // WHY: A canceled wait must not leave the program and its children running behind the test.
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
