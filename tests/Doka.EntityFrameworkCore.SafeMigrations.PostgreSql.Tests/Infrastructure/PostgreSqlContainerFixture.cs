namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Owns one assembly-wide PostgreSQL container and the isolated databases requested by its tests.</summary>
public sealed class PostgreSqlContainerFixture : IAsyncDisposable, IDisposable
{
    private const string BootstrapDatabase = "bootstrap";
    private const string Password = "postgrespw";
    private const string Username = "postgres";

    private static readonly TimeSpan s_startupTimeout = TimeSpan.FromMinutes(3);
    private readonly Func<PostgreSqlContainer>? _createContainer;
    private readonly Func<string, CancellationToken, Task> _createDatabase;

    private readonly Dictionary<string, string> _createdDatabases = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _databaseLifecycleLock = new(1, 1);
    private readonly Func<Task> _disposeContainer;
    private readonly Func<string, CancellationToken, Task> _dropDatabase;
    private readonly SharedContainerStartup _startup;
    private readonly Func<string, string> _testConnectionString;
    private readonly string _version;
    private PostgreSqlContainer? _container;
    private bool _disposed;

    /// <summary>Configures the native container from the existing PostgreSQL image and version inputs.</summary>
    [UsedImplicitly]
    public PostgreSqlContainerFixture() : this(createContainer: null) { }

    /// <summary>Builds the container with a supplied factory, so a test can observe whether one is ever built.</summary>
    /// <param name="createContainer">The container factory, or the configured PostgreSQL image when omitted.</param>
    internal PostgreSqlContainerFixture(
        Func<PostgreSqlContainer>? createContainer
    )
    {
        _startup = new SharedContainerStartup(StartContainerAsync);
        _version = Environment
            .GetEnvironmentVariable("SAFE_MIGRATIONS_POSTGRES_VERSION")
            ?.Trim() is { Length: > 0 } value
            ? value
            : DatabaseImageCatalog.DefaultPostgreSqlVersion;

        var configuredImage = Environment
            .GetEnvironmentVariable("SAFE_MIGRATIONS_POSTGRES_IMAGE")
            ?.Trim();

        var image = DatabaseImageCatalog.Resolve("postgres", _version, configuredImage);

        // WHY: Building a container needs a reachable Docker endpoint. xUnit constructs this assembly fixture
        // for every run, so the container is built at the start a test requests, not here.
        _createContainer = createContainer
            ?? (() => new PostgreSqlBuilder(image)
                .WithDatabase(BootstrapDatabase)
                .WithUsername(Username)
                .WithPassword(Password)
                .Build());

        _createDatabase = CreateNativeDatabaseAsync;
        _dropDatabase = DropNativeDatabaseAsync;
        _disposeContainer = DisposeNativeContainerAsync;
        _testConnectionString = TestConnectionString;
    }

    /// <summary>Injects resource-free lifecycle callbacks for database ownership and cleanup contract tests.</summary>
    /// <param name="createDatabase">The physical database creation callback.</param>
    /// <param name="dropDatabase">The idempotent physical database cleanup callback.</param>
    /// <param name="testConnectionString">The connection-string factory evaluated before physical creation.</param>
    /// <param name="disposeContainer">The final container cleanup callback, or no cleanup when omitted.</param>
    internal PostgreSqlContainerFixture(
        Func<string, CancellationToken, Task> createDatabase,
        Func<string, CancellationToken, Task> dropDatabase,
        Func<string, string> testConnectionString,
        Func<Task>? disposeContainer = null
    )
    {
        _startup = new SharedContainerStartup(StartContainerAsync);
        _version = DatabaseImageCatalog.DefaultPostgreSqlVersion;
        _createDatabase = createDatabase;
        _dropDatabase = dropDatabase;
        _disposeContainer = disposeContainer ?? (static () => Task.CompletedTask);
        _testConnectionString = testConnectionString;
    }

    /// <summary>Gets the configured PostgreSQL engine version used by fixture evidence.</summary>
    public Version ServerVersion => Version.Parse(_version);

    private string RootConnectionString
    {
        get
        {
            var container = _container ?? throw new InvalidOperationException("This fixture has no native container.");
            var connectionString = new NpgsqlConnectionStringBuilder(container.GetConnectionString())
            {
                IncludeErrorDetail = true,
                Pooling = false,
            };

            return connectionString.ConnectionString;
        }
    }

    /// <summary>Gets the server version the fixture was configured with.</summary>
    internal string EngineVersion => _version;

    /// <summary>Attempts remaining database and container cleanup while retaining every failure.</summary>
    /// <returns>A task completing after assembly-owned resources have been released.</returns>
    /// <exception cref="InvalidOperationException">Database or container cleanup failed.</exception>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _startup.SettleAsync(CancellationToken.None);

        var cleanupFailures = new List<Exception>();

        try
        {
            await _databaseLifecycleLock.WaitAsync(CancellationToken.None);

            try
            {
                await DropCreatedDatabasesAsync(CancellationToken.None);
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
            await _disposeContainer();
        }
        catch (Exception exception)
        {
            cleanupFailures.Add(exception);
        }
        finally
        {
            Dispose();
        }

        if (cleanupFailures.Count != 0)
        {
            throw new InvalidOperationException(
                "PostgreSQL test-container cleanup failed.",
                new AggregateException("Retained PostgreSQL fixture cleanup failures.", cleanupFailures));
        }
    }

    /// <summary>Disposes the fixture's synchronization resource after asynchronous native cleanup.</summary>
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

    /// <summary>Starts the native container on the first call; every later call returns the same startup.</summary>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared startup keeps running.</param>
    /// <returns>A task completing at native readiness, or immediately for callback-only fixtures.</returns>
    public Task StartAsync(
        CancellationToken cancellationToken
    ) => _startup.EnsureStartedAsync(cancellationToken);

    private async Task StartContainerAsync(
        CancellationToken cancellationToken
    )
    {
        using var startupCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startupCancellation.CancelAfter(s_startupTimeout);

        if (_createContainer is null)
        {
            return;
        }

        // WHY: Recording the container before its start lets the final cleanup release a partial startup.
        _container = _createContainer();
        await _container.StartAsync(startupCancellation.Token);
    }

    /// <summary>
    /// Builds a connection string scoped to one test database.
    /// </summary>
    /// <remarks>
    /// WHY: Pooling stays off although every analysis opens its own connection. Each test
    /// owns a distinct database, so Npgsql would keep one pool per test instead of reusing
    /// sessions, and the retained backends exhaust the server's connection limit long
    /// before the suite ends. A local PostgreSQL login is cheap enough to pay per open.
    /// </remarks>
    /// <param name="database">The isolated database name.</param>
    /// <returns>The connection string for that database.</returns>
    private string TestConnectionString(
        string database
    ) => new NpgsqlConnectionStringBuilder(
        (_container ?? throw new InvalidOperationException("This fixture has no native container."))
        .GetConnectionString())
    {
        IncludeErrorDetail = true,
        Pooling = false,
        Database = database,
    }.ConnectionString;

    /// <summary>Creates a GUID-named database with provisional ownership for uncertain acknowledgements.</summary>
    /// <param name="cancellationToken">The token for lifecycle acquisition and physical creation.</param>
    /// <returns>The original connection string required to release this database.</returns>
    public async Task<string> CreateDatabaseAsync(
        CancellationToken cancellationToken
    )
    {
        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var database = $"sm_{Guid.NewGuid():N}";
            var connectionString = _testConnectionString(database);

            // WHY: Cancellation or a lost acknowledgement can follow a successful server CREATE.
            // A provisional lease preserves that name for final DROP IF EXISTS cleanup.
            _createdDatabases.Add(database, connectionString);
            await _createDatabase(database, cancellationToken);

            return connectionString;
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    private async Task DisposeNativeContainerAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    /// <summary>Releases only a database created by this assembly fixture.</summary>
    /// <remarks>
    /// WHY: Removing ownership only after a successful drop leaves failed cleanup available for final retry.
    /// </remarks>
    /// <param name="connectionString">The original connection string returned when the database was created.</param>
    /// <param name="cancellationToken">The token for the database lifecycle operation.</param>
    /// <returns>A task completing when the owned database has been released.</returns>
    public async Task ReleaseDatabaseAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            var database = RequireOwnedDatabase(connectionString);
            await _dropDatabase(database, cancellationToken);
            _createdDatabases.Remove(database);
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    /// <summary>Drops and creates a database of a lease this fixture issued; the lease stays valid.</summary>
    /// <param name="connectionString">The original connection string returned during database creation.</param>
    /// <param name="cancellationToken">Cancels lifecycle admission or the native statements.</param>
    /// <returns>A task that completes when the database exists again and is empty.</returns>
    /// <exception cref="InvalidOperationException">The lease was not issued by this fixture.</exception>
    public async Task RecreateDatabaseAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            var database = RequireOwnedDatabase(connectionString);
            await _dropDatabase(database, cancellationToken);
            await _createDatabase(database, cancellationToken);
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    /// <summary>Runs a script through <c>psql</c> inside the container.</summary>
    /// <remarks>
    /// WHY: How the client splits statements and stops at an error is part of what a generated migration script
    /// must work with; a driver would not show it. <c>ON_ERROR_STOP</c> makes the client end at the first failed
    /// statement, and <c>-X</c> keeps a startup file of the image out of the run.
    /// </remarks>
    /// <param name="connectionString">The original connection string returned during database creation.</param>
    /// <param name="script">The SQL script.</param>
    /// <param name="cancellationToken">Cancels the transfer of the script or the client run.</param>
    /// <returns>The exit code and the output of the client.</returns>
    /// <exception cref="InvalidOperationException">
    /// The lease was not issued by this fixture, or the fixture has no native container.
    /// </exception>
    internal async Task<TestProcessResult> RunClientScriptAsync(
        string connectionString,
        string script,
        CancellationToken cancellationToken
    )
    {
        string database;
        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            database = RequireOwnedDatabase(connectionString);
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }

        var container = _container ?? throw new InvalidOperationException("This fixture has no native container.");
        var file = $"/tmp/safemigrations-{Guid.NewGuid():N}.sql";
        await container.CopyAsync(
            Encoding.UTF8.GetBytes(script),
            file,
            0,
            0,
            UnixFileModes.UserRead | UnixFileModes.GroupRead | UnixFileModes.OtherRead,
            cancellationToken);

        // WHY: The container API passes no standard input, so the shell redirects the copied file into the client
        // and removes it whatever the client returned.
        var result = await container.ExecAsync(
            [
                "sh",
                "-c",
                $"PGPASSWORD={Password} psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -p 5432 -U {Username} "
                + $"-d {database} < {file}; status=$?; rm -f {file}; exit $status",
            ],
            cancellationToken);

        // WHY: A client whose exit code the container runtime could not report did not provably succeed.
        var exitCode = result.ExitCode
            ?? throw new InvalidOperationException("The container runtime reported no exit code for the client.");

        return new TestProcessResult(checked((int)exitCode), result.Stdout + result.Stderr);
    }

    private string RequireOwnedDatabase(
        string connectionString
    )
    {
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database;

        return database is not null
            && _createdDatabases.TryGetValue(database, out var ownedConnectionString)
            && string.Equals(connectionString, ownedConnectionString, StringComparison.Ordinal)
                ? database
                : throw new InvalidOperationException("The database is not owned by this PostgreSQL fixture.");
    }

    private async Task CreateNativeDatabaseAsync(
        string database,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new NpgsqlConnection(RootConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE \"{database}\";";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task DropNativeDatabaseAsync(
        string database,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new NpgsqlConnection(RootConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var terminate = connection.CreateCommand();
        terminate.CommandText = "SELECT pg_terminate_backend(pid) FROM pg_stat_activity "
            + "WHERE datname = @database AND pid <> pg_backend_pid();";

        terminate.Parameters.AddWithValue("database", database);
        await terminate.ExecuteNonQueryAsync(cancellationToken);

        await using var drop = connection.CreateCommand();
        drop.CommandText = $"DROP DATABASE IF EXISTS \"{database}\";";
        await drop.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task DropCreatedDatabasesAsync(
        CancellationToken cancellationToken
    )
    {
        if (_createdDatabases.Count == 0)
        {
            return;
        }

        var failures = new List<Exception>();
        foreach (var database in _createdDatabases.Keys.ToArray())
        {
            try
            {
                await _dropDatabase(database, cancellationToken);
                _createdDatabases.Remove(database);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        if (failures.Count != 0)
        {
            throw new AggregateException("Owned PostgreSQL databases could not be released.", failures);
        }
    }
}
