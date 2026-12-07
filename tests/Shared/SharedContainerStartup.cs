namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Starts an assembly-owned container once, when the first test that needs it asks for it.</summary>
/// <remarks>
/// WHY: xUnit initializes an assembly fixture before any test of the assembly runs, also when no selected test
/// uses it. Starting on first use keeps a selection without database tests independent of Docker.
/// https://xunit.net/docs/shared-context
/// </remarks>
internal sealed class SharedContainerStartup : IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Func<CancellationToken, Task> _start;
    private Task? _startup;

    /// <summary>Creates the startup for one container.</summary>
    /// <param name="start">
    /// Starts the container. Its token is canceled when the startup is settled, never by a single test, because
    /// every test of the assembly shares the result.
    /// </param>
    public SharedContainerStartup(
        Func<CancellationToken, Task> start
    )
    {
        _start = start;
    }

    /// <inheritdoc />
    public void Dispose() => _lifetime.Dispose();

    /// <summary>Starts the container on the first call and lets every caller wait for the same startup.</summary>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared startup keeps running.</param>
    /// <returns>A task completing with the shared startup; a failed startup fails every caller the same way.</returns>
    public Task EnsureStartedAsync(
        CancellationToken cancellationToken
    )
    {
        TaskCompletionSource<Task>? admission = null;
        Task startup;

        lock (_gate)
        {
            if (_startup is null)
            {
                // WHY: The start callback can run synchronously for a while. Publishing the shared task first
                // keeps other test classes from waiting on the gate while it runs.
                admission = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
                _startup = admission.Task.Unwrap();
            }

            startup = _startup;
        }

        if (admission is not null)
        {
            try
            {
                admission.SetResult(_start(_lifetime.Token));
            }
            catch (Exception exception)
            {
                admission.SetException(exception);
            }
        }

        return startup.WaitAsync(cancellationToken);
    }

    /// <summary>Stops a startup that still runs and waits until it has ended, whatever its outcome.</summary>
    /// <param name="cancellationToken">Cancels the wait; the caller then releases resources at its own risk.</param>
    /// <returns>
    /// <see langword="true" /> when a startup was requested, so the container may hold resources to release.
    /// </returns>
    public async Task<bool> SettleAsync(
        CancellationToken cancellationToken
    )
    {
        Task? startup;

        lock (_gate)
        {
            startup = _startup;
        }

        if (startup is null)
        {
            return false;
        }

        await _lifetime
            .CancelAsync()
            .ConfigureAwait(false);

        // WHY: Cleanup must not race a startup that still runs; its failure was already reported to the tests.
        await startup
            .ContinueWith(
                static _ => { },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default)
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        return true;
    }
}
