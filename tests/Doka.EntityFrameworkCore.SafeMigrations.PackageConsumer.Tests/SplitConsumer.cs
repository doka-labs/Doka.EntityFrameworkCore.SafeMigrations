namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Holds what happened when the tools scaffolded into a project without the EF Core design package.</summary>
/// <remarks>A step that did not run because an earlier step failed is null.</remarks>
internal sealed class SplitConsumer
{
    /// <summary>Gets the result of the first restore of the startup project.</summary>
    public TestProcessResult? Restore { get; init; }

    /// <summary>Gets the result of building the startup project.</summary>
    public TestProcessResult? Build { get; set; }

    /// <summary>Gets the result of <c>dotnet ef migrations add</c> with separate target and startup projects.</summary>
    public TestProcessResult? Scaffold { get; set; }

    /// <summary>Gets the migration file in the target project, if the tools wrote one there.</summary>
    public string? Migration { get; set; }

    /// <summary>Gets the result of building the startup project again with the scaffolded migration.</summary>
    public TestProcessResult? BuildAfterScaffold { get; set; }
}
