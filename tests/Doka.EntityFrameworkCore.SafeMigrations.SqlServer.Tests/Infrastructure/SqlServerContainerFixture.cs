namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>
/// Provides an isolated SQL Server database for each live contract test.
/// </summary>
public sealed class SqlServerContainerFixture : IAsyncDisposable, IDisposable
{
    private const string Password = "SafeMigrations_Test_2026!";
    private readonly Func<MsSqlContainer>? _createContainer;
    private readonly Func<string, CancellationToken, Task>? _createDatabaseAsync;
    private readonly SemaphoreSlim _databaseLifecycleLock = new(1, 1);

    private readonly List<string> _databases = [];
    private readonly Func<Task>? _disposeContainerAsync;
    private readonly Func<string, CancellationToken, Task>? _dropDatabaseAsync;
    private readonly string? _image;

    // WHY: The optional server override stays separate from the computed non-null string it only feeds.
    // ReSharper disable once ReplaceWithFieldKeyword
    private readonly string? _rootConnectionString;

    private readonly SharedContainerStartup _startup;
    private MsSqlContainer? _container;
    private bool _disposed;

    /// <summary>
    /// Creates the pinned SQL Server test container, unless CI supplies another pinned image.
    /// </summary>
    [UsedImplicitly]
    public SqlServerContainerFixture() : this(createContainer: null) { }

    /// <summary>Builds the container with a supplied factory, so a test can observe whether one is ever built.</summary>
    /// <param name="createContainer">The container factory, or the pinned SQL Server image when omitted.</param>
    internal SqlServerContainerFixture(
        Func<MsSqlContainer>? createContainer
    )
    {
        _startup = new SharedContainerStartup(StartContainerAsync);
        var configuredImage = Environment.GetEnvironmentVariable("SAFE_MIGRATIONS_SQLSERVER_IMAGE");
        var image = string.IsNullOrWhiteSpace(configuredImage)
            ? DatabaseImageCatalog.GetImage(DatabaseImageCatalog.DefaultSqlServerTarget)
            : configuredImage.Trim();

        // WHY: Building a container needs a reachable Docker endpoint. xUnit constructs this assembly fixture
        // for every run, so the container is built at the start a test requests, not here.
        _image = image;
        _createContainer = createContainer
            ?? (() => new MsSqlBuilder(image)
                .WithPassword(Password)
                .Build());
    }

    /// <summary>Exercises actual fixture ownership and cleanup with resource-free server callbacks.</summary>
    /// <param name="rootConnectionString">The server connection settings validated before database creation.</param>
    /// <param name="createDatabaseAsync">The callback simulating database creation and its acknowledgement.</param>
    /// <param name="dropDatabaseAsync">The callback confirming an owned database is absent.</param>
    /// <param name="disposeContainerAsync">The callback disposing the simulated container.</param>
    internal SqlServerContainerFixture(
        string rootConnectionString,
        Func<string, CancellationToken, Task> createDatabaseAsync,
        Func<string, CancellationToken, Task> dropDatabaseAsync,
        Func<Task> disposeContainerAsync
    )
    {
        _startup = new SharedContainerStartup(StartContainerAsync);
        ArgumentException.ThrowIfNullOrWhiteSpace(rootConnectionString);
        ArgumentNullException.ThrowIfNull(createDatabaseAsync);
        ArgumentNullException.ThrowIfNull(dropDatabaseAsync);
        ArgumentNullException.ThrowIfNull(disposeContainerAsync);

        _rootConnectionString = rootConnectionString;
        _createDatabaseAsync = createDatabaseAsync;
        _dropDatabaseAsync = dropDatabaseAsync;
        _disposeContainerAsync = disposeContainerAsync;
    }

    private string RootConnectionString => new SqlConnectionStringBuilder(
        _rootConnectionString
        ?? _container?.GetConnectionString()
        ?? throw new InvalidOperationException("The SQL Server fixture has no connection string."))
    {
        InitialCatalog = "master",
        Pooling = false,
        TrustServerCertificate = true,
    }.ConnectionString;

    /// <summary>Gets the major version the server of the fixture's image reports.</summary>
    /// <exception cref="InvalidOperationException">The fixture has no image, or its tag names no known release.</exception>
    internal int ExpectedMajorVersion => ExpectedMajorVersionOf(
        _image ?? throw new InvalidOperationException("This fixture has no native image."));

    /// <summary>
    /// Drops all test databases and then disposes the container.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _startup.SettleAsync(CancellationToken.None);

        if (_createContainer is not null
            && RuntimeInformation.OSArchitecture != Architecture.X64)
        {
            Dispose();

            return;
        }

        var cleanupFailures = new List<Exception>();

        try
        {
            await _databaseLifecycleLock.WaitAsync(CancellationToken.None);

            try
            {
                await DropDatabasesAsync(CancellationToken.None);
            }
            finally
            {
                _databaseLifecycleLock.Release();
            }
        }
        catch (Exception exception)
        {
            cleanupFailures.Add(exception);
        }

        try
        {
            if (_disposeContainerAsync is { } disposeContainerAsync)
            {
                await disposeContainerAsync();
            }
            else if (_container is { } container)
            {
                await container.DisposeAsync();
            }
        }
        catch (Exception exception)
        {
            // WHY: A database cleanup failure must not hide an independent
            // container disposal failure encountered while completing teardown.
            cleanupFailures.Add(exception);
        }
        finally
        {
            Dispose();
        }

        if (cleanupFailures.Count != 0)
        {
            var cleanupFailure = cleanupFailures.Count == 1
                ? cleanupFailures[0]
                : new AggregateException(cleanupFailures);

            throw new InvalidOperationException("SQL Server test-container cleanup failed.", cleanupFailure);
        }
    }

    /// <summary>
    /// Releases synchronization resources after asynchronous disposal.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _databaseLifecycleLock.Dispose();
        _startup.Dispose();
        _disposed = true;
    }

    /// <summary>Starts the SQL Server instance on the first call; every later call returns the same startup.</summary>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared startup keeps running.</param>
    /// <returns>A task completing when the server accepts connections, or immediately off x64.</returns>
    public Task StartAsync(
        CancellationToken cancellationToken
    ) => _startup.EnsureStartedAsync(cancellationToken);

    private async Task StartContainerAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: The image exists for x64 only; on other hosts every live test is skipped.
        if (_createContainer is null
            || RuntimeInformation.OSArchitecture != Architecture.X64)
        {
            return;
        }

        using var startupCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startupCancellation.CancelAfter(TimeSpan.FromMinutes(5));

        // WHY: Recording the container before its start lets the final cleanup release a partial startup.
        _container = _createContainer();
        await _container.StartAsync(startupCancellation.Token);
    }

    /// <summary>
    /// Creates a unique database and returns a connection string scoped to it.
    /// </summary>
    /// <param name="cancellationToken">The token cancelling database creation and acknowledgement.</param>
    /// <returns>The unpooled connection string scoped to the newly owned database.</returns>
    public async Task<string> CreateDatabaseAsync(
        CancellationToken cancellationToken
    )
    {
        if (_createContainer is not null
            && RuntimeInformation.OSArchitecture != Architecture.X64)
        {
            throw new PlatformNotSupportedException("SQL Server Linux containers require an x86-64 host.");
        }

        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            var database = $"sm_{Guid.NewGuid():N}";
            var connectionString = BuildTestConnectionString(RootConnectionString, database);

            // WHY: CREATE can commit even when its acknowledgement is lost or
            // cancelled. Provisional ownership permits guarded cleanup either way.
            _databases.Add(database);

            if (_createDatabaseAsync is { } createDatabaseAsync)
            {
                await createDatabaseAsync(database, cancellationToken);
            }
            else
            {
                await using var connection = new SqlConnection(RootConnectionString);
                await connection.OpenAsync(cancellationToken);

                await using var command = connection.CreateCommand();
                command.CommandText = $"CREATE DATABASE [{database}];";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            return connectionString;
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    /// <summary>
    /// Drops one test database immediately.
    /// </summary>
    /// <remarks>
    /// WHY: Eager cleanup bounds the number of isolated databases retained during the
    /// session. Failed or cancelled drops remain owned for a later retry or final
    /// fixture cleanup.
    /// </remarks>
    /// <param name="connectionString">A connection string returned by <see cref="CreateDatabaseAsync" />.</param>
    /// <param name="cancellationToken">The token cancelling the drop.</param>
    public async Task ReleaseDatabaseAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        if ((_createContainer is not null && RuntimeInformation.OSArchitecture != Architecture.X64) || _disposed)
        {
            return;
        }

        var database = new SqlConnectionStringBuilder(connectionString).InitialCatalog;

        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            await ReleaseOwnedDatabaseAsync(
                _databases,
                database,
                _dropDatabaseAsync ?? DropDatabaseCoreAsync,
                cancellationToken);
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    /// <summary>Maps a SQL Server image reference to the major version its server reports.</summary>
    /// <param name="image">The image reference with a release tag such as <c>2022-latest</c>.</param>
    /// <returns>15 for SQL Server 2019, 16 for 2022 and 17 for 2025.</returns>
    /// <exception cref="InvalidOperationException">The tag names none of these releases.</exception>
    internal static int ExpectedMajorVersionOf(
        string image
    )
    {
        var reference = image
            .Split('@')[0];

        var tag = reference[(reference.LastIndexOf(':') + 1)..];

        return tag switch
        {
            _ when tag.StartsWith("2019-", StringComparison.Ordinal) => 15,
            _ when tag.StartsWith("2022-", StringComparison.Ordinal) => 16,
            _ when tag.StartsWith("2025-", StringComparison.Ordinal) => 17,
            _ => throw new InvalidOperationException(
                "The SQL Server image tag names no release whose server version is known."),
        };
    }

    /// <summary>Leases a database name that the fixture owns but has not created.</summary>
    /// <remarks>
    /// WHY: The EF Core tools and a migration bundle create a missing database themselves. The lease lets a test
    /// take that path while the fixture still drops the database at the end.
    /// </remarks>
    /// <param name="cancellationToken">Cancels lifecycle admission.</param>
    /// <returns>The connection string of the database that does not exist yet.</returns>
    /// <exception cref="PlatformNotSupportedException">The host cannot run the SQL Server image.</exception>
    public async Task<string> ReserveDatabaseAsync(
        CancellationToken cancellationToken
    )
    {
        if (_createContainer is not null
            && RuntimeInformation.OSArchitecture != Architecture.X64)
        {
            throw new PlatformNotSupportedException("SQL Server Linux containers require an x86-64 host.");
        }

        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            var database = $"sm_{Guid.NewGuid():N}";
            _databases.Add(database);

            return BuildTestConnectionString(RootConnectionString, database);
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    /// <summary>Runs a script through <c>sqlcmd</c> inside the container.</summary>
    /// <remarks>
    /// WHY: How the client splits batches at <c>GO</c>, sets <c>QUOTED_IDENTIFIER</c> and stops at an error is
    /// part of what a generated migration script must work with; a driver would not show it. <c>-b</c> ends the
    /// client at the first failed batch and <c>-I</c> enables quoted identifiers as the EF Core tools expect.
    /// </remarks>
    /// <param name="connectionString">A connection string this fixture issued.</param>
    /// <param name="script">The T-SQL script.</param>
    /// <param name="cancellationToken">Cancels the transfer of the script or the client run.</param>
    /// <returns>The exit code and the output of the client.</returns>
    /// <exception cref="InvalidOperationException">
    /// The database is not owned by this fixture, or the fixture has no started container.
    /// </exception>
    internal async Task<TestProcessResult> RunClientScriptAsync(
        string connectionString,
        string script,
        CancellationToken cancellationToken
    )
    {
        var database = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            if (!_databases.Contains(database))
            {
                throw new InvalidOperationException("The database is not owned by this SQL Server fixture.");
            }
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }

        var container = _container
            ?? throw new InvalidOperationException("The SQL Server fixture has no started container.");

        var file = $"/tmp/safemigrations-{Guid.NewGuid():N}.sql";
        await container.CopyAsync(
            Encoding.UTF8.GetBytes(script),
            file,
            0,
            0,
            UnixFileModes.UserRead | UnixFileModes.GroupRead | UnixFileModes.OtherRead,
            cancellationToken);

        // WHY: The images ship the client in one of two directories depending on the release. The limits of 120
        // seconds bound a hang; no check depends on how long a batch takes.
        var result = await container.ExecAsync(
            [
                "sh",
                "-c",
                "for candidate in /opt/mssql-tools18/bin/sqlcmd /opt/mssql-tools/bin/sqlcmd; do "
                + "if [ -x \"$candidate\" ]; then client=\"$candidate\"; break; fi; done; "
                + "if [ -z \"${client:-}\" ]; then echo 'sqlcmd was not found in the image.' >&2; exit 127; fi; "
                + $"\"$client\" -S localhost -U sa -P '{Password}' -C -b -I -l 120 -t 120 -d {database} -i {file}; "
                + $"status=$?; rm -f {file}; exit $status",
            ],
            cancellationToken);

        // WHY: A client whose exit code the container runtime could not report did not provably succeed.
        var exitCode = result.ExitCode
            ?? throw new InvalidOperationException("The container runtime reported no exit code for the client.");

        return new TestProcessResult(checked((int)exitCode), result.Stdout + result.Stderr);
    }

    /// <summary>
    /// Builds an unpooled connection string scoped to one test database.
    /// </summary>
    /// <remarks>
    /// WHY: Some tests change the database collation after login. A later logical open of that
    /// pooled session can fail its reset against the initial login state before test work starts.
    /// Unpooled connections establish a fresh login baseline for each open.
    /// </remarks>
    /// <param name="rootConnectionString">The container connection string before target database settings.</param>
    /// <param name="database">The isolated database name.</param>
    /// <returns>The unpooled connection string for that database.</returns>
    internal static string BuildTestConnectionString(
        string rootConnectionString,
        string database
    ) => new SqlConnectionStringBuilder(rootConnectionString)
    {
        InitialCatalog = database,
        Pooling = false,
        TrustServerCertificate = true,
    }.ConnectionString;

    private async Task DropDatabasesAsync(
        CancellationToken cancellationToken
    )
    {
        if (_databases.Count == 0)
        {
            return;
        }

        if (_dropDatabaseAsync is { } dropDatabaseAsync)
        {
            await DropOwnedDatabasesAsync(_databases, dropDatabaseAsync, cancellationToken);

            return;
        }

        await using var connection = new SqlConnection(RootConnectionString);
        await connection.OpenAsync(cancellationToken);

        await DropOwnedDatabasesAsync(
            _databases,
            (database, token) => DropDatabaseAsync(connection, database, token),
            cancellationToken);
    }

    private async Task DropDatabaseCoreAsync(
        string database,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new SqlConnection(RootConnectionString);
        await connection.OpenAsync(cancellationToken);

        await DropDatabaseAsync(connection, database, cancellationToken);
    }

    /// <summary>
    /// Releases ownership only after the supplied open-and-drop operation succeeds.
    /// </summary>
    /// <remarks>The caller serializes access to the owned database list.</remarks>
    /// <param name="databases">The fixture's outstanding owned databases.</param>
    /// <param name="database">The owned database to release.</param>
    /// <param name="dropDatabaseAsync">The operation confirming the database is absent.</param>
    /// <param name="cancellationToken">The token cancelling cleanup.</param>
    internal static async Task ReleaseOwnedDatabaseAsync(
        List<string> databases,
        string database,
        Func<string, CancellationToken, Task> dropDatabaseAsync,
        CancellationToken cancellationToken
    )
    {
        if (!databases.Contains(database))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        // WHY: A failed open, drop, or acknowledgement must leave the database available
        // to both eager retry and final fixture cleanup.
        await dropDatabaseAsync(database, cancellationToken);
        databases.Remove(database);
    }

    /// <summary>
    /// Removes each successful cleanup while retaining failed and unattempted databases for retry.
    /// </summary>
    /// <remarks>The caller serializes access to the owned database list.</remarks>
    /// <param name="databases">The fixture's outstanding owned databases.</param>
    /// <param name="dropDatabaseAsync">The operation confirming each database is absent.</param>
    /// <param name="cancellationToken">The token cancelling cleanup.</param>
    internal static async Task DropOwnedDatabasesAsync(
        List<string> databases,
        Func<string, CancellationToken, Task> dropDatabaseAsync,
        CancellationToken cancellationToken
    )
    {
        // WHY: Each success removes its list entry, so iteration uses a snapshot rather
        // than clearing all ownership only after the entire batch succeeds.
        foreach (var database in databases.ToArray())
        {
            await ReleaseOwnedDatabaseAsync(databases, database, dropDatabaseAsync, cancellationToken);
        }
    }

    private static async Task DropDatabaseAsync(
        SqlConnection connection,
        string database,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();

        command.CommandText = DropDatabaseCommandText(database);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Builds retry-safe cleanup for a fixture-generated owned database name.
    /// </summary>
    /// <param name="database">The fixture-generated database name.</param>
    /// <returns>The guarded single-user and drop statements.</returns>
    internal static string DropDatabaseCommandText(
        string database
    )
    {
        // WHY: The server can finish DROP before the client observes cancellation or a
        // lost acknowledgement. A retry must also succeed when the database is already absent.

        return $"IF DB_ID(N'{database}') IS NOT NULL BEGIN "
            + $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; "
            + $"DROP DATABASE [{database}]; END;";
    }
}
