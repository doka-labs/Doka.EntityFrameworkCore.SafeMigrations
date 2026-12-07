namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Holds one build of an incremental consumer.</summary>
/// <param name="Reference">The tooling reference of this build.</param>
/// <param name="Restore">The result of the restore that evaluates the references again.</param>
/// <param name="Build">The result of the build, or null if the restore failed.</param>
/// <param name="DesignReferenceCount">How often the generated assembly information names the attribute.</param>
/// <param name="Run">The result of running the consumer, or null if the build failed.</param>
internal sealed record IncrementalStep(
    string Reference,
    TestProcessResult Restore,
    TestProcessResult? Build,
    int? DesignReferenceCount,
    TestProcessResult? Run
);
