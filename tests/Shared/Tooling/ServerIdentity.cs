namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Reads which server answered from what the server reports about itself.</summary>
/// <remarks>
/// WHY: The tests choose the provider profile from the pinned version. A server of another family or version
/// behind the same connection would be tested with the wrong profile without any error.
/// </remarks>
internal static partial class ServerIdentity
{
    /// <summary>Returns the version a server reports, in the form its image tag uses.</summary>
    /// <param name="engine">
    /// The expected family: <c>mysql</c>, <c>mariadb</c>, <c>postgres</c> or <c>sqlserver</c>.
    /// </param>
    /// <param name="answer">
    /// The answer in the format of the native client: fields separated by a tab. MySQL and MariaDB answer
    /// <c>SELECT VERSION(), @@version_comment</c>, PostgreSQL answers <c>SELECT version()</c>. SQL Server
    /// answers its major version and its product version, joined by a colon.
    /// </param>
    /// <returns>The version number; for SQL Server the major version.</returns>
    /// <exception cref="FormatException">The answer is not that of a server of the expected family.</exception>
    internal static string ReadVersion(
        string engine,
        string answer
    )
    {
        // WHY: The message never repeats the answer. A banner is text of the server, not a safe diagnostic.
        if (answer.Length == 0
            || answer.Any(static character => char.IsControl(character) && character != '\t'))
        {
            throw new FormatException($"The {engine} server did not report a usable identity.");
        }

        var fields = answer.Split('\t');
        var match = engine switch
        {
            "postgres" when fields.Length == 1 => PostgreSqlBanner()
                .Match(fields[0]),
            "mysql" when fields.Length == 2
                && fields[1]
                    .StartsWith("MySQL ", StringComparison.Ordinal) => MySqlVersion()
                    .Match(fields[0]),
            "mariadb" when fields.Length == 2 => MariaDbVersion()
                .Match(fields[0]),
            "sqlserver" when fields.Length == 1 => SqlServerVersion()
                .Match(fields[0]),
            "postgres" or "mysql" or "mariadb" or "sqlserver" => Match.Empty,
            _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, "Unknown database engine."),
        };

        return match.Success
            ? match.Groups["version"].Value
            : throw new FormatException($"The server did not report the identity of a {engine} server.");
    }

    [GeneratedRegex(@"^PostgreSQL (?<version>[0-9]+\.[0-9]+)( |$)", RegexOptions.CultureInvariant)]
    private static partial Regex PostgreSqlBanner();

    // WHY: The back reference requires the product version to start with the reported major version; a
    // server whose two answers disagree has no usable identity.
    [GeneratedRegex(@"^(?<version>[0-9]+):\k<version>\.[0-9]+\.[0-9]+\.[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SqlServerVersion();

    [GeneratedRegex(@"^(?<version>[0-9]+\.[0-9]+\.[0-9]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex MySqlVersion();

    [GeneratedRegex(
        @"^(?<version>[0-9]+\.[0-9]+\.[0-9]+)-MariaDB(-[A-Za-z0-9.+~_-]+)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex MariaDbVersion();
}
