namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Holds how the generation of one migration script ended and where the script is.</summary>
/// <param name="Generation">The result of <c>dotnet ef migrations script</c>.</param>
/// <param name="File">The file the tools were told to write.</param>
internal sealed record EfToolingScript(
    TestProcessResult Generation,
    string File
);
