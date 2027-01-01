using AwesomeAssertions;
using AwesomeAssertions.Execution;

namespace ActualLab.Testing;

/// <summary>
/// Extension methods for test assertions, providing polling-based
/// "wait until condition is met" helpers.
/// </summary>
public static class TestExt
{
    public static readonly IEnumerable<TimeSpan> DefaultCheckIntervals = Intervals.Fixed(TimeSpan.FromMilliseconds(50));

    public static Func<Task> AsAsyncFunc(this Task task)
        => () => task;
    public static Func<Task<T>> AsAsyncFunc<T>(this Task<T> task)
        => () => task;
    public static Func<Task> AsAsyncFunc(this ValueTask task)
        => task.AsTask().AsAsyncFunc();
    public static Func<Task<T>> AsAsyncFunc<T>(this ValueTask<T> task)
        => task.AsTask().AsAsyncFunc();

    public static Task When(Action condition,
        TimeSpan waitDuration)
        => When(condition, null, waitDuration);

    public static async Task When(Action condition,
        IEnumerable<TimeSpan>? checkIntervals,
        TimeSpan waitDuration)
    {
        using var cts = new CancellationTokenSource(waitDuration);
        await When(condition, checkIntervals, cts.Token).ConfigureAwait(false);
    }

    public static async Task When(Action condition,
        IEnumerable<TimeSpan>? checkIntervals,
        CancellationToken cancellationToken)
    {
        string[]? lastFailures = null;
        foreach (var timeout in checkIntervals ?? DefaultCheckIntervals) {
            ResetAssertionChain();
            using (var scope = new AssertionScope()) {
                try {
                    condition();
                }
                catch (Exception error) {
                    error.Should().BeNull("An exception other than assertion was thrown.");
                }
                if (!scope.HasFailures())
                    return;
                if (!cancellationToken.IsCancellationRequested)
                    lastFailures = scope.Discard();
            }
            await Task.Delay(timeout, cancellationToken).SuppressCancellationAwait(false);
        }
        ThrowFailures(lastFailures);
    }

    public static Task When(Func<Task> condition,
        TimeSpan waitDuration)
        => When(condition, null, waitDuration);

    public static async Task When(Func<Task> condition,
        IEnumerable<TimeSpan>? checkIntervals,
        TimeSpan waitDuration)
    {
        using var cts = new CancellationTokenSource(waitDuration);
        await When(condition, checkIntervals, cts.Token).ConfigureAwait(false);
    }

    public static async Task When(Func<Task> condition,
        IEnumerable<TimeSpan>? checkIntervals,
        CancellationToken cancellationToken)
    {
        string[]? lastFailures = null;
        foreach (var timeout in checkIntervals ?? DefaultCheckIntervals) {
            ResetAssertionChain();
            using (var scope = new AssertionScope()) {
                try {
                    await condition.Invoke().ConfigureAwait(false);
                }
                catch (Exception error) {
                    error.Should().BeNull("An exception other than assertion was thrown.");
                }
                if (!scope.HasFailures())
                    return;
                if (!cancellationToken.IsCancellationRequested)
                    lastFailures = scope.Discard();
            }
            await Task.Delay(timeout, cancellationToken).SuppressCancellationAwait(false);
        }
        ThrowFailures(lastFailures);
    }

    // Assertions supporting .Which / .And leave their chain for the next Should() call, and if they have failed,
    // the assertions of that call are skipped, so the next check would always succeed
    private static void ResetAssertionChain()
        => AssertionChain.GetOrCreate();

    private static void ThrowFailures(string[]? failures)
    {
        if (failures is null)
            return;

        using var scope = new AssertionScope();
        foreach (var failure in failures)
            scope.AddPreFormattedFailure(failure);
    }
}
