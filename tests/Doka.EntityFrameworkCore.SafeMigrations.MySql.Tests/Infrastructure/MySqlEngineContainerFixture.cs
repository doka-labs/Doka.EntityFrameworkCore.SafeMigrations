namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>
/// Owns one configured native engine and retains database/login cleanup ownership until release succeeds.
/// </summary>
public sealed class MySqlEngineContainerFixture : IAsyncDisposable, IDisposable
{
    private const string BootstrapDatabase = "bootstrap";
    private const string RootPassword = "rootpw";
    private const string RootUser = "root";

    private static readonly TimeSpan s_startupTimeout = TimeSpan.FromMinutes(3);
    private readonly Func<MySqlContainer> _createContainer;

    private readonly Dictionary<string, string> _createdDatabases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _createdUsers = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _databaseLifecycleLock = new(1, 1);
    private readonly string _engine;
    private readonly SharedContainerStartup _startup;
    private readonly string _version;
    private MySqlContainer? _container;
    private bool _disposed;

    /// <summary>Creates the configured engine without overriding its native table-name mode.</summary>
    [UsedImplicitly]
    public MySqlEngineContainerFixture() : this(lowerCaseTableNames: null) { }

    /// <summary>Creates a dedicated engine with an optional initialization-only table-name mode.</summary>
    /// <param name="lowerCaseTableNames">The native owner-name mode, or null to preserve the image default.</param>
    /// <param name="createContainer">The container factory, or the configured engine image when omitted.</param>
    internal MySqlEngineContainerFixture(
        int? lowerCaseTableNames,
        Func<MySqlContainer>? createContainer = null
    )
    {
        _startup = new SharedContainerStartup(StartContainerAsync);
        if (lowerCaseTableNames is < 0 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(lowerCaseTableNames));
        }

        _engine = ReadEnvironment("SAFE_MIGRATIONS_MYSQL_ENGINE", DatabaseImageCatalog.DefaultMySqlEngine);
        _version = ReadEnvironment("SAFE_MIGRATIONS_MYSQL_VERSION", DatabaseImageCatalog.DefaultMySqlVersion);

        var configuredImage = Environment
            .GetEnvironmentVariable("SAFE_MIGRATIONS_MYSQL_IMAGE")
            ?.Trim();

        var image = DatabaseImageCatalog.Resolve(_engine, _version, configuredImage);

        var builder = new MySqlBuilder(image)
            .WithDatabase(BootstrapDatabase)
            .WithUsername(RootUser)
            .WithPassword(RootPassword);

        if (lowerCaseTableNames is { } ownerMode)
        {
            // WHY: MySQL fixes this mode when its data directory is initialized.
            // A dedicated container avoids mutating or reusing the shared fixture.
            builder = builder.WithCommand(
                "--lower-case-table-names="
                + ownerMode.ToString(CultureInfo.InvariantCulture));
        }

        if (_engine == "mariadb")
        {
            builder = builder.WithWaitStrategy(
                Wait
                    .ForUnixContainer()
                    .UntilCommandIsCompleted(
                        "mariadb",
                        BootstrapDatabase,
                        "--wait",
                        "--silent",
                        "--execute=SELECT 1;"));
        }

        // WHY: Building a container needs a reachable Docker endpoint. xUnit constructs this assembly fixture
        // for every run, so the container is built at the start a test requests, not here.
        _createContainer = createContainer ?? builder.Build;
    }

    /// <summary>Gets the provider version matching the configured native engine.</summary>
    public MySqlServerVersion ServerVersion => _engine switch
    {
        "mysql" => MySqlServerVersion.MySql(ParseVersion(_version)),
        "mariadb" => MySqlServerVersion.MariaDb(ParseVersion(_version)),
        _ => throw new InvalidOperationException($"Unsupported test engine '{_engine}'."),
    };

    /// <summary>Gets whether the configured engine uses MariaDB native contracts.</summary>
    public bool IsMariaDb => _engine == "mariadb";

    private string RootConnectionString => BuildConnectionString(BootstrapDatabase, RootUser, RootPassword);

    private MySqlContainer StartedContainer => _container
        ?? throw new InvalidOperationException("The MySQL fixture was used before a test started it.");

    /// <summary>Gets the engine the fixture was configured with, <c>mysql</c> or <c>mariadb</c>.</summary>
    internal string Engine => _engine;

    /// <summary>Gets the server version the fixture was configured with.</summary>
    internal string EngineVersion => _version;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (!await _startup.SettleAsync(CancellationToken.None))
        {
            Dispose();

            return;
        }

        await MySqlFixtureLifecycle.DisposeAsync(
            DropOwnedDatabasesAsync,
            async () =>
            {
                if (_container is { } container)
                {
                    await container.DisposeAsync();
                }
            },
            Dispose);
    }

    /// <inheritdoc />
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

    /// <summary>Starts the container on the first call; every later call returns the same startup.</summary>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared startup keeps running.</param>
    /// <returns>A task completing when the server accepts connections.</returns>
    public Task StartAsync(
        CancellationToken cancellationToken
    ) => _startup.EnsureStartedAsync(cancellationToken);

    private async Task StartContainerAsync(
        CancellationToken cancellationToken
    )
    {
        using var startupCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startupCancellation.CancelAfter(s_startupTimeout);

        // WHY: Recording the container before its start lets the final cleanup release a partial startup.
        _container = _createContainer();
        await _container.StartAsync(startupCancellation.Token);
    }

    private async Task DropOwnedDatabasesAsync()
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

    /// <summary>Creates a unique database while retaining provisional ownership across native failures.</summary>
    /// <param name="cancellationToken">Cancels lifecycle admission or native database creation.</param>
    /// <returns>The exact root lease used by the test to request database release.</returns>
    public async Task<string> CreateDatabaseAsync(
        CancellationToken cancellationToken
    )
    {
        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            var databaseName = $"sm_{Guid.NewGuid():N}";
            var connectionString = BuildConnectionString(databaseName, RootUser, RootPassword);

            await using var connection = new MySqlConnection(RootConnectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE `{databaseName}`;";
            await MySqlFixtureLifecycle.CreateDatabaseAsync(
                () =>
                {
                    _createdDatabases.Add(databaseName, connectionString);
                    _createdUsers.Add(databaseName, new HashSet<string>(StringComparer.Ordinal));
                },
                async databaseCancellationToken =>
                {
                    await command.ExecuteNonQueryAsync(databaseCancellationToken);
                },
                cancellationToken);

            return connectionString;
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    /// <summary>Creates a unique login restricted to one fixture-owned database.</summary>
    /// <param name="rootConnectionString">The original root lease issued for the owned database.</param>
    /// <param name="cancellationToken">Cancels login creation and privilege assignment.</param>
    /// <returns>The database-scoped login connection string; the fixture retains login cleanup ownership.</returns>
    public async Task<string> CreateLeastPrivilegeConnectionStringAsync(
        string rootConnectionString,
        CancellationToken cancellationToken
    )
    {
        var database = new MySqlConnectionStringBuilder(rootConnectionString).Database;
        var user = $"smu{Guid.NewGuid():N}"[..24];
        var password = $"smp{Guid.NewGuid():N}";

        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            RequireOwnedDatabase(rootConnectionString);

            await using var connection = new MySqlConnection(RootConnectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = connection.CreateCommand();

            // WHY: Even a partial CREATE USER / GRANT failure must retain ownership for safe final cleanup.
            _createdUsers[database]
                .Add(user);

            command.CommandText = $"""
                CREATE USER `{user}`@'%' IDENTIFIED BY '{password}';
                GRANT SELECT,
                INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX, REFERENCES, DROP, CREATE TEMPORARY
                TABLES ON `{database}`.* TO `{user}`@'%';
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);

            return BuildConnectionString(database, user, password);
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    /// <summary>
    /// Releases only an exact database lease issued by this fixture, retaining failed cleanup for disposal.
    /// </summary>
    /// <param name="connectionString">The original root connection string returned during database creation.</param>
    /// <param name="cancellationToken">Cancels resource cleanup.</param>
    public async Task ReleaseDatabaseAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            var database = RequireOwnedDatabase(connectionString);
            await using var connection = new MySqlConnection(RootConnectionString);
            await connection.OpenAsync(cancellationToken);
            await DropDatabaseAndUsersAsync(connection, database, cancellationToken);
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    /// <summary>Drops and creates a database of a lease this fixture issued; the lease stays valid.</summary>
    /// <remarks>
    /// WHY: A scaffolded migration can embed the database name, so a second scenario needs the same database
    /// empty instead of another one.
    /// </remarks>
    /// <param name="connectionString">The original root connection string returned during database creation.</param>
    /// <param name="cancellationToken">Cancels lifecycle admission or the native statements.</param>
    /// <returns>A task that completes when the database exists again and is empty.</returns>
    /// <exception cref="ArgumentException">The lease was not issued by this fixture.</exception>
    public async Task RecreateDatabaseAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        await _databaseLifecycleLock.WaitAsync(cancellationToken);

        try
        {
            var database = RequireOwnedDatabase(connectionString);
            await using var connection = new MySqlConnection(RootConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = $"DROP DATABASE IF EXISTS `{database}`; CREATE DATABASE `{database}`;";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _databaseLifecycleLock.Release();
        }
    }

    /// <summary>Runs a script through the server's own command-line client inside the container.</summary>
    /// <remarks>
    /// WHY: How the client splits statements, handles delimiters and stops at an error is part of what a
    /// generated migration script must work with; a driver would not show it. The client never gets
    /// <c>--force</c>, so it stops at the first failed statement.
    /// </remarks>
    /// <param name="connectionString">The original root connection string returned during database creation.</param>
    /// <param name="script">The SQL script.</param>
    /// <param name="cancellationToken">Cancels the transfer of the script or the client run.</param>
    /// <returns>The exit code and the output of the client.</returns>
    /// <exception cref="ArgumentException">The lease was not issued by this fixture.</exception>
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

        var file = $"/tmp/safemigrations-{Guid.NewGuid():N}.sql";
        var client = IsMariaDb
            ? "mariadb"
            : "mysql";

        await StartedContainer.CopyAsync(
            Encoding.UTF8.GetBytes(script),
            file,
            0,
            0,
            UnixFileModes.UserRead | UnixFileModes.GroupRead | UnixFileModes.OtherRead,
            cancellationToken);

        // WHY: The container API passes no standard input, so the shell redirects the copied file into the client
        // and removes it whatever the client returned.
        var result = await StartedContainer.ExecAsync(
            [
                "sh",
                "-c",
                $"{client} --default-character-set=utf8mb4 -h127.0.0.1 -u{RootUser} -p{RootPassword} --batch "
                + $"{database} < {file}; status=$?; rm -f {file}; exit $status",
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
        var database = new MySqlConnectionStringBuilder(connectionString).Database;

        if (!_createdDatabases.TryGetValue(database, out var ownedConnectionString)
            || !string.Equals(connectionString, ownedConnectionString, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The database lease was not issued by this MySQL fixture.",
                nameof(connectionString));
        }

        return database;
    }

    /// <summary>
    /// Builds a connection string for one database and login.
    /// </summary>
    /// <remarks>
    /// WHY: Pooling stays off although every analysis opens its own connection. Each test
    /// owns a distinct database, so the connector would keep one pool per test instead of
    /// reusing sessions, and the retained pools exhaust the server's connection limit long
    /// before the suite ends. A MySQL login is cheap enough to pay per open.
    /// </remarks>
    /// <param name="database">The target database.</param>
    /// <param name="user">The login used by the caller.</param>
    /// <param name="password">The login password.</param>
    /// <returns>The composed connection string.</returns>
    private string BuildConnectionString(
        string database,
        string user,
        string password
    ) => new MySqlConnectionStringBuilder
    {
        Server = StartedContainer.Hostname,
        Port = StartedContainer.GetMappedPublicPort(MySqlBuilder.MySqlPort),
        UserID = user,
        Password = password,
        Database = database,
        AllowUserVariables = true,
        GuidFormat = ConnectorMySqlGuidFormat.Binary16,
        Pooling = false,
    }.ConnectionString;

    private async Task DropCreatedDatabasesAsync(
        CancellationToken cancellationToken
    )
    {
        if (_createdDatabases.Count == 0)
        {
            return;
        }

        await using var connection = new MySqlConnection(RootConnectionString);
        await connection.OpenAsync(cancellationToken);

        List<Exception>? failures = null;

        // WHY: Retain this explicit materialization/copy path and its collection lowering.
        // ReSharper disable once UseCollectionExpression
        foreach (var database in _createdDatabases.Keys.ToArray())
        {
            try
            {
                await DropDatabaseAndUsersAsync(connection, database, cancellationToken);
            }
            catch (Exception exception)
            {
                (failures ??= []).Add(exception);
            }
        }

        if (failures is not null)
        {
            throw new AggregateException("MySQL owned database cleanup failed.", failures);
        }
    }

    private async Task DropDatabaseAndUsersAsync(
        MySqlConnection connection,
        string database,
        CancellationToken cancellationToken
    )
    {
        await using var dropDatabase = connection.CreateCommand();
        dropDatabase.CommandText = $"DROP DATABASE IF EXISTS `{database}`;";
        await dropDatabase.ExecuteNonQueryAsync(cancellationToken);

        foreach (var user in _createdUsers[database]

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"DROP USER IF EXISTS `{user}`@'%';";
            await command.ExecuteNonQueryAsync(cancellationToken);
            _createdUsers[database]
                .Remove(user);
        }

        // WHY: Ownership is forgotten only after both database and login cleanup succeed, allowing a final retry.
        _createdUsers.Remove(database);
        _createdDatabases.Remove(database);
    }

    private static string ReadEnvironment(
        string name,
        string fallback
    ) => Environment
        .GetEnvironmentVariable(name)
        ?.Trim()
        .ToLowerInvariant() is { Length: > 0 } value
        ? value
        : fallback;

    private static Version ParseVersion(
        string value
    )
    {
        var numeric = value
            .Split('-', StringSplitOptions.RemoveEmptyEntries)[0];

        return Version.Parse(numeric);
    }
}
