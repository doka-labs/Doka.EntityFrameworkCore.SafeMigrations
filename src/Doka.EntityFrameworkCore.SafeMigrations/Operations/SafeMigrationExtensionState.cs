namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>Describes catalog evidence for an extension-owned object group.</summary>
[PublicAPI]
public enum SafeMigrationExtensionState
{
    /// <summary>The evidence cannot establish the complete state.</summary>
    Unknown = 0,

    /// <summary>No member of the group exists.</summary>
    Absent = 1,

    /// <summary>Every member matches the exact definition and ownership.</summary>
    Present = 2,

    /// <summary>The group is incomplete, differs or has another owner.</summary>
    Different = 3,
}
