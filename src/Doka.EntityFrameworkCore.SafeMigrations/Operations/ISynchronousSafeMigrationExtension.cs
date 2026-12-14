namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>Provides native synchronous catalog checks for synchronous EF migration execution.</summary>
/// <remarks>Both forms must inspect the same objects and enforce the same ownership contract.</remarks>
[PublicAPI]
public interface ISynchronousSafeMigrationExtension : ISafeMigrationExtension
{
    /// <summary>Reads the entire group and verifies ownership on the borrowed migration connection.</summary>
    SafeMigrationExtensionEvidence Inspect(
        MigrationOperation operation,
        DbContext context
    );

    /// <summary>Throws before the first command if this group cannot be installed or removed safely.</summary>
    void ValidatePrerequisites(
        MigrationOperation operation,
        DbContext context
    );
}
