namespace Doka.EntityFrameworkCore.SafeMigrations.Tests;

/// <summary>Verifies bounded scheduling and strict ownership of sparse catalog results.</summary>
public sealed class SafeMigrationCatalogWorkOrderTests
{
    /// <summary>Resolved gaps do not split live work or renumber operation identities.</summary>
    [Fact]
    public void Create_PacksUnresolvedWorkAcrossGapsWithoutRenumbering()
    {
        // Arrange
        var calls = new int[12];

        // Act
        var ordinals = SafeMigrationCatalogWorkOrder.Create(
            calls.Length,
            ordinal =>
            {
                calls[ordinal]++;

                return ordinal % 3 != 1;
            },
            CancellationToken.None);

        // Assert
        Assert.Equal([0, 2, 3, 5, 6, 8, 9, 11], ordinals);
        Assert.All(calls, static count => Assert.Equal(1, count));
    }

    /// <summary>Empty and fully resolved captures produce no submitted work.</summary>
    /// <param name="count">The number of already resolved operations in the capture.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(512)]
    public void Create_ReturnsEmptyForResolvedCaptures(
        int count
    )
    {
        // Arrange
        var calls = 0;

        // Act
        var ordinals = SafeMigrationCatalogWorkOrder.Create(
            count,
            _ =>
            {
                calls++;

                return false;
            },
            CancellationToken.None);

        // Assert
        Assert.Empty(ordinals);
        Assert.Equal(count, calls);
    }

    /// <summary>The largest supported capture preserves every original ordinal.</summary>
    [Fact]
    public void Create_AcceptsTheExactCaptureBound()
    {
        // Arrange
        var count = SafeMigrationCatalogQueryLimits.MaximumOperationsPerPlanCapture;

        // Act
        var ordinals = SafeMigrationCatalogWorkOrder.Create(count, static _ => true, CancellationToken.None);

        // Assert
        Assert.Equal(Enumerable.Range(0, count), ordinals);
    }

    /// <summary>Unbounded or invalid captures are rejected before invoking the predicate.</summary>
    /// <param name="count">The invalid number of operations supplied by the caller.</param>
    [Theory]
    [InlineData(-1)]
    [InlineData(513)]
    [InlineData(int.MaxValue)]
    public void Create_RejectsInvalidCaptureBoundsBeforeInvokingThePredicate(
        int count
    )
    {
        // Arrange
        var calls = 0;

        // Act
        var exception = Record.Exception(() => SafeMigrationCatalogWorkOrder.Create(
            count,
            _ => ++calls > 0,
            CancellationToken.None));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(exception);
        Assert.Equal(0, calls);
    }

    /// <summary>A missing predicate cannot silently select no work.</summary>
    [Fact]
    public void Create_RejectsANullPredicate()
    {
        // Arrange
        const int count = 0;

        // Act
        var exception = Record.Exception(() => SafeMigrationCatalogWorkOrder.Create(
            count,
            null!,
            CancellationToken.None));

        // Assert
        Assert.IsType<ArgumentNullException>(exception);
    }

    /// <summary>A cancelled capture invokes no predicates, including for an empty capture.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(512)]
    public void Create_ObservesCancellationBeforeSelection(
        int count
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var calls = 0;

        // Act
        var exception = Record.Exception(() => SafeMigrationCatalogWorkOrder.Create(
            count,
            _ => ++calls > 0,

            // WHY: Record.Exception completes this callback before the using scope of cancellation ends.
            // ReSharper disable once AccessToDisposedClosure
            cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(exception);
        Assert.Equal(0, calls);
    }

    /// <summary>Cancellation during selection prevents submitting the partially selected batch.</summary>
    [Fact]
    public void Create_ObservesCancellationDuringSelection()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var calls = 0;

        // Act
        var exception = Record.Exception(() => SafeMigrationCatalogWorkOrder.Create(
            512,
            ordinal =>
            {
                calls++;
                if (ordinal == 7)
                {
                    // WHY: Record.Exception completes this callback before the using scope of cancellation ends.
                    // ReSharper disable once AccessToDisposedClosure
                    cancellation.Cancel();
                }

                return true;
            },

            // WHY: Record.Exception completes this callback before the using scope of cancellation ends.
            // ReSharper disable once AccessToDisposedClosure
            cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(exception);
        Assert.Equal(8, calls);
    }

    /// <summary>Cancellation by the final predicate cannot publish a fully selected capture.</summary>
    [Fact]
    public void Create_ObservesCancellationAfterTheFinalPredicate()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var calls = 0;

        // Act
        var exception = Record.Exception(() => SafeMigrationCatalogWorkOrder.Create(
            1,
            _ =>
            {
                calls++;

                // WHY: Record.Exception completes this callback before the using scope of cancellation ends.
                // ReSharper disable once AccessToDisposedClosure
                cancellation.Cancel();

                return true;
            },

            // WHY: Record.Exception completes this callback before the using scope of cancellation ends.
            // ReSharper disable once AccessToDisposedClosure
            cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(exception);
        Assert.Equal(1, calls);
    }

    /// <summary>Identity validation accepts sparse submitted ordinals in their original order.</summary>
    [Fact]
    public void ValidateResultOrdinal_AcceptsTheNextSubmittedIdentity()
    {
        // Arrange
        int[] submitted = [512, 514, 519];
        var consumed = 1;

        // Act
        SafeMigrationCatalogWorkOrder.ValidateResultOrdinal(514, submitted, ref consumed);

        // Assert
        Assert.Equal(2, consumed);
    }

    /// <summary>A short-circuit slot, duplicate, reordered result, or extra row cannot steal evidence.</summary>
    [Theory]
    [InlineData(513, 1)]
    [InlineData(512, 1)]
    [InlineData(519, 1)]
    [InlineData(519, 3)]
    [InlineData(-1, 0)]
    [InlineData(512, -1)]
    public void ValidateResultOrdinal_RejectsUnownedResultsWithoutAdvancing(
        int ordinal,
        int initialConsumed
    )
    {
        // Arrange
        int[] submitted = [512, 514, 519];
        var consumed = initialConsumed;

        // Act
        var exception = Record.Exception(() =>
            SafeMigrationCatalogWorkOrder.ValidateResultOrdinal(ordinal, submitted, ref consumed));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(initialConsumed, consumed);
    }

    /// <summary>Completion requires precisely the number of submitted results.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void ValidateCompletion_AcceptsExactCounts(
        int count
    )
    {
        // Arrange
        var submitted = Enumerable
            .Range(0, count)
            .ToArray();

        // Act
        var exception = Record.Exception(() => SafeMigrationCatalogWorkOrder.ValidateCompletion(count, submitted));

        // Assert
        Assert.Null(exception);
    }

    /// <summary>Missing or extra results fail closed even when their ordinals were individually valid.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public void ValidateCompletion_RejectsMissingOrExtraRows(
        int consumed
    )
    {
        // Arrange
        int[] submitted = [512, 514, 519];

        // Act
        var exception = Record.Exception(() => SafeMigrationCatalogWorkOrder.ValidateCompletion(consumed, submitted));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
    }
}
