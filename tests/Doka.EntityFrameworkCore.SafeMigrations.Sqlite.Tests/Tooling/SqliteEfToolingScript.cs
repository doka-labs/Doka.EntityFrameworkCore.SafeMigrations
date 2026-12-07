namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Carries how one <c>dotnet ef migrations script</c> call ended.</summary>
/// <param name="Result">The exit code and the output of the tools.</param>
/// <param name="OutputFileHasContent">Whether the requested script file exists and is not empty.</param>
internal sealed record SqliteEfToolingScript(
    TestProcessResult Result,
    bool OutputFileHasContent
);
