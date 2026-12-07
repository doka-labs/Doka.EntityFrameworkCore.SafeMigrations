namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Tells a tooling run which test project it scaffolds for and which server it works against.</summary>
/// <param name="ProjectName">The name of the database adapter's test project.</param>
/// <param name="Engine">The server family, used as the directory name of the scaffolded files.</param>
/// <param name="EngineEnvironment">The variables the design-time factories read to select the server.</param>
/// <param name="CreateDatabaseAsync">Creates an empty database on the server and returns its connection string.</param>
internal sealed record EfToolingInputs(
    string ProjectName,
    string Engine,
    IReadOnlyDictionary<string, string?> EngineEnvironment,
    Func<CancellationToken, Task<string>> CreateDatabaseAsync
);
