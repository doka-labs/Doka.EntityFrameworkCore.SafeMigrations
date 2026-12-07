namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Names how a <c>dotnet ef migrations script</c> call for SQLite ended.</summary>
public enum SqliteScriptRejectionOutcome
{
    /// <summary>The call failed through the intended capability guard and left no script.</summary>
    Rejected,

    /// <summary>The call succeeded, although SQLite cannot express the safe operations as a static script.</summary>
    GeneratedScript,

    /// <summary>The call failed for another reason than the capability guard.</summary>
    UnrelatedFailure,

    /// <summary>The call failed through the guard but left script text behind.</summary>
    PartialOutput,
}
