namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Holds what happened when one consumer was restored, built, run and scaffolded.</summary>
/// <remarks>A step that did not run, because an earlier step failed or it does not apply, is null.</remarks>
/// <param name="provider">The database adapter of the consumer.</param>
/// <param name="profile">The design-time profile of the consumer.</param>
internal sealed class ConsumerCell(
    string provider,
    string profile
)
{
    /// <summary>Gets the database adapter of the consumer.</summary>
    public string Provider { get; } = provider;

    /// <summary>Gets the design-time profile of the consumer.</summary>
    public string Profile { get; } = profile;

    /// <summary>Gets the result of the first restore, which writes the lock file of the consumer.</summary>
    public TestProcessResult? Restore { get; set; }

    /// <summary>Gets the assets file of the restored consumer.</summary>
    public string? AssetsFile { get; set; }

    /// <summary>Gets the result of building the consumer.</summary>
    public TestProcessResult? Build { get; set; }

    /// <summary>Gets the result of running the consumer with the expectation that fits its profile.</summary>
    public TestProcessResult? Run { get; set; }

    /// <summary>Gets the result of <c>dotnet ef migrations add</c> in the consumer.</summary>
    public TestProcessResult? Scaffold { get; set; }

    /// <summary>Gets the source files the tools left in the scaffolding directory.</summary>
    public IReadOnlyList<string> ScaffoldedSources { get; set; } = [];

    /// <summary>Gets the scaffolded migration file, if the tools wrote one.</summary>
    public string? Migration { get; set; }

    /// <summary>Gets the result of building the consumer again with the scaffolded migration.</summary>
    public TestProcessResult? BuildAfterScaffold { get; set; }
}
