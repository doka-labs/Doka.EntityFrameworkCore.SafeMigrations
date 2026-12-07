namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Decides whether a SQLite script generation ended through the intended capability guard.</summary>
internal static partial class SqliteScriptRejection
{
    private const string IdempotentMessage =
        "System.NotSupportedException: Generating idempotent scripts for migrations is not currently supported "
        + "for SQLite. See https://go.microsoft.com/fwlink/?LinkId=723262 for more information and examples.";

    /// <summary>Classifies one script generation call.</summary>
    /// <param name="exitCode">The exit code of the EF Core tools.</param>
    /// <param name="output">Everything the tools wrote.</param>
    /// <param name="idempotent">Whether the call asked for an idempotent script.</param>
    /// <param name="outputFileHasContent">Whether the requested script file exists and is not empty.</param>
    /// <returns>How the call ended.</returns>
    public static SqliteScriptRejectionOutcome Classify(
        int exitCode,
        string output,
        bool idempotent,
        bool outputFileHasContent
    )
    {
        if (exitCode == 0)
        {
            return SqliteScriptRejectionOutcome.GeneratedScript;
        }

        // WHY: EF Core's SQLite history repository refuses an idempotent script before SafeMigrations sees the
        // operations. A normal script must still reach the SafeMigrations guard, so that message never counts
        // for it.
        var guarded = SafeMigrationsGuard()
                .IsMatch(output)
            || (idempotent
                && output
                    .Split('\n')
                    .Select(static line => line.TrimEnd('\r'))
                    .Contains(IdempotentMessage, StringComparer.Ordinal)
                && HistoryRepositoryFrame()
                    .IsMatch(output));

        if (!guarded)
        {
            return SqliteScriptRejectionOutcome.UnrelatedFailure;
        }

        return outputFileHasContent
            ? SqliteScriptRejectionOutcome.PartialOutput
            : SqliteScriptRejectionOutcome.Rejected;
    }

    [GeneratedRegex(@"(^|\s)doka_sm_script_unsupported:", RegexOptions.CultureInvariant)]
    private static partial Regex SafeMigrationsGuard();

    [GeneratedRegex(
        @"^\s+at Microsoft\.EntityFrameworkCore\.Sqlite\.Migrations\.Internal\.SqliteHistoryRepository\.GetEndIfScript\(\)($|\s)",
        RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex HistoryRepositoryFrame();
}
