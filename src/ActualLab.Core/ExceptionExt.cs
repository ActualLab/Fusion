using System.Runtime.ExceptionServices;
using ActualLab.Rpc;

namespace ActualLab;

/// <summary>
/// Extension methods for <see cref="Exception"/> type and its descendants.
/// </summary>
public static class ExceptionExt
{
    public static bool IsCancellationOf(this Exception error, CancellationToken cancellationToken)
    {
        if (!cancellationToken.IsCancellationRequested)
            return false;

        return error is OperationCanceledException and not RpcRerouteException;
    }

    public static bool IsCancellationOfTimeoutToken(
        this Exception error,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken)
        => !cancellationToken.IsCancellationRequested && error.IsCancellationOf(timeoutToken);

    // Flatten, Any, GetFirstInnerException

    public static IReadOnlyList<Exception> Flatten(this Exception? exception)
    {
        if (exception is null)
            return Array.Empty<Exception>();

        var result = new List<Exception>();
        Traverse(result, exception);
        return result;

        void Traverse(List<Exception> list, Exception ex) {
            if (ex is AggregateException ae) {
                foreach (var e in ae.InnerExceptions)
                    // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                    if (e is not null)
                        Traverse(list, e);
            }
            else if (ex.InnerException is { } ie) // AggregateException.InnerException is InnerExceptions[0]
                Traverse(list, ie);
            list.Add(ex);
        }
    }

    public static bool Any(this Exception? exception, Func<Exception, bool> predicate)
    {
        if (exception is null)
            return false;
        if (predicate.Invoke(exception))
            return true;

        if (exception is AggregateException ae) {
            foreach (var e in ae.InnerExceptions)
                if (Any(e, predicate))
                    return true;

            return false; // AggregateException.InnerException is InnerExceptions[0]
        }

        return exception.InnerException is { } ie && Any(ie, predicate);
    }

    public static Exception GetFirstInnerException(this AggregateException exception)
    {
        while (exception.InnerExceptions.Count > 0) {
            var e = exception.InnerExceptions[0];
            if (e is AggregateException ae)
                exception = ae;
            else
                return e;
        }
        return exception;
    }

    // LogXxx

    public static Exception LogError(this Exception error, ILogger? log)
        => error.LogError(log, error);
    public static T LogError<T>(this Exception error, ILogger? log, T replacement)
    {
#if NET5_0_OR_GREATER
        if (error.StackTrace is null) // SetCurrentStackTrace throws otherwise
            ExceptionDispatchInfo.SetCurrentStackTrace(error);
#endif
        log?.LogError(error, "{Message}", error.Message);
        return replacement;
    }

    public static Exception LogWarning(this Exception error, ILogger? log)
        => error.LogWarning(log, error);
    public static T LogWarning<T>(this Exception error, ILogger? log, T result)
    {
#if NET5_0_OR_GREATER
        if (error.StackTrace is null) // SetCurrentStackTrace throws otherwise
            ExceptionDispatchInfo.SetCurrentStackTrace(error);
#endif
        log?.LogWarning(error, "{Message}", error.Message);
        return result;
    }
}
