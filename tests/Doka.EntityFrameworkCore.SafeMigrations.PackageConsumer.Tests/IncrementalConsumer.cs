namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Holds what happened when one consumer changed its tooling reference in the same output paths.</summary>
internal sealed class IncrementalConsumer
{
    /// <summary>Gets one entry per tooling reference the consumer was built with, in order.</summary>
    public List<IncrementalStep> Steps { get; } = [];

    /// <summary>Gets the result of <c>dotnet ef migrations add</c> while the design-time profile was active.</summary>
    public TestProcessResult? Scaffold { get; set; }

    /// <summary>Gets the scaffolded migration file, if the tools wrote one.</summary>
    public string? Migration { get; set; }
}
