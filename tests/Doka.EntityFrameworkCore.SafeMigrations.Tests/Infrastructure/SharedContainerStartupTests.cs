namespace Doka.EntityFrameworkCore.SafeMigrations.Tests;

/// <summary>Verifies that an assembly-owned container starts once, on request, and never without one.</summary>
public sealed class SharedContainerStartupTests
{
    /// <summary>Creating the startup and settling it does not start the container.</summary>
    [Fact]
    public async Task SettleAsync_WithoutARequest_DoesNotStartAndReportsNoStartup()
    {
        // Arrange
        var starts = 0;
        using var startup = new SharedContainerStartup(_ =>
        {
            starts++;

            return Task.CompletedTask;
        });

        // Act
        var requested = await startup.SettleAsync(CancellationToken.None);

        // Assert
        Assert.False(requested);
        Assert.Equal(0, starts);
    }

    /// <summary>Concurrent and later callers share the one startup of the first caller.</summary>
    [Fact]
    public async Task EnsureStartedAsync_FromSeveralCallers_StartsOnce()
    {
        // Arrange
        var starts = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var startup = new SharedContainerStartup(_ =>
        {
            Interlocked.Increment(ref starts);

            return release.Task;
        });

        // Act
        var callers = Enumerable
            .Range(0, 16)
            .Select(_ => Task.Run(

                // WHY: Task.WhenAll below awaits every caller task before the using scope of startup ends.
                // ReSharper disable once AccessToDisposedClosure
                () => startup.EnsureStartedAsync(CancellationToken.None),
                TestContext.Current.CancellationToken))
            .ToArray();

        var pending = startup.EnsureStartedAsync(CancellationToken.None);
        var pendingBeforeRelease = pending.IsCompleted;
        release.SetResult();
        await Task.WhenAll(callers);
        await pending;
        await startup.EnsureStartedAsync(CancellationToken.None);

        // Assert
        Assert.False(pendingBeforeRelease);
        Assert.Equal(1, starts);
        Assert.True(await startup.SettleAsync(CancellationToken.None));
    }

    /// <summary>A start that throws before its first await fails every caller with that exception, once.</summary>
    [Fact]
    public async Task EnsureStartedAsync_WhenTheStartThrowsSynchronously_FailsEveryCallerWithTheSameException()
    {
        // Arrange
        var starts = 0;
        var failure = new InvalidOperationException("synchronous start sentinel");
        using var startup = new SharedContainerStartup(_ =>
        {
            starts++;

            throw failure;
        });

        // Act
        var first = await Record.ExceptionAsync(() => startup.EnsureStartedAsync(CancellationToken.None));
        var second = await Record.ExceptionAsync(() => startup.EnsureStartedAsync(CancellationToken.None));

        // Assert
        Assert.Same(failure, first);
        Assert.Same(failure, second);
        Assert.Equal(1, starts);
    }

    /// <summary>A start that fails later fails every caller with that exception, once.</summary>
    [Fact]
    public async Task EnsureStartedAsync_WhenTheStartFailsLater_FailsEveryCallerWithTheSameException()
    {
        // Arrange
        var starts = 0;
        var failure = new InvalidOperationException("asynchronous start sentinel");
        using var startup = new SharedContainerStartup(_ =>
        {
            starts++;

            return Task.FromException(failure);
        });

        // Act
        var first = await Record.ExceptionAsync(() => startup.EnsureStartedAsync(CancellationToken.None));
        var second = await Record.ExceptionAsync(() => startup.EnsureStartedAsync(CancellationToken.None));

        // Assert
        Assert.Same(failure, first);
        Assert.Same(failure, second);
        Assert.Equal(1, starts);
    }

    /// <summary>Settling a failed startup reports it as requested and does not throw its failure again.</summary>
    [Fact]
    public async Task SettleAsync_AfterAFailedStartup_ReportsTheRequestWithoutThrowing()
    {
        // Arrange
        using var startup = new SharedContainerStartup(static _
            => Task.FromException(new InvalidOperationException("failed start sentinel")));

        var failure = await Record.ExceptionAsync(() => startup.EnsureStartedAsync(CancellationToken.None));

        // Act
        var requested = await startup.SettleAsync(CancellationToken.None);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.True(requested);
    }

    /// <summary>Settling waits for a startup that is still running, so cleanup cannot race it.</summary>
    [Fact]
    public async Task SettleAsync_WhileTheStartupRuns_CompletesOnlyAfterIt()
    {
        // Arrange
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var startup = new SharedContainerStartup(_ => release.Task);
        var started = startup.EnsureStartedAsync(CancellationToken.None);

        // Act
        var settling = startup.SettleAsync(CancellationToken.None);
        var settledBeforeRelease = settling.IsCompleted;
        release.SetResult();
        var requested = await settling;
        await started;

        // Assert
        Assert.False(settledBeforeRelease);
        Assert.True(requested);
    }

    /// <summary>A canceled caller stops waiting, while the shared startup keeps running for the others.</summary>
    [Fact]
    public async Task EnsureStartedAsync_WhenOneCallerIsCanceled_KeepsTheSharedStartupRunning()
    {
        // Arrange
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startToken = CancellationToken.None;
        using var startup = new SharedContainerStartup(token =>
        {
            startToken = token;

            return release.Task;
        });

        using var caller = new CancellationTokenSource();
        var canceledWait = startup.EnsureStartedAsync(caller.Token);
        var otherWait = startup.EnsureStartedAsync(CancellationToken.None);

        // Act
        await caller.CancelAsync();
        var canceled = await Record.ExceptionAsync(() => canceledWait);
        var startCanceledByCaller = startToken.IsCancellationRequested;
        release.SetResult();
        await otherWait;

        // Assert
        Assert.IsType<TaskCanceledException>(canceled);
        Assert.False(startCanceledByCaller);
    }

    /// <summary>Settling cancels the token of a startup that still runs, and only then.</summary>
    [Fact]
    public async Task SettleAsync_WhileTheStartupRuns_CancelsItsToken()
    {
        // Arrange
        var startToken = CancellationToken.None;
        using var startup = new SharedContainerStartup(token =>
        {
            startToken = token;

            return Task.Delay(Timeout.InfiniteTimeSpan, token);
        });

        var started = startup.EnsureStartedAsync(CancellationToken.None);
        var canceledBeforeSettling = startToken.IsCancellationRequested;

        // Act
        var requested = await startup.SettleAsync(CancellationToken.None);
        var failure = await Record.ExceptionAsync(() => started);

        // Assert
        Assert.False(canceledBeforeSettling);
        Assert.True(requested);
        Assert.True(startToken.IsCancellationRequested);
        Assert.IsType<TaskCanceledException>(failure);
    }
}
