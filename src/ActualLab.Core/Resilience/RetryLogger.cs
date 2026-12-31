namespace ActualLab.Resilience;

/// <summary>
/// Logs retry-related events such as failed attempts and retry delays.
/// </summary>
public sealed record RetryLogger(
    ILogger? Log,
    [CallerMemberName] string Action = "(unknown)")
{
    public void LogError(Exception error, int failedTryCount, string reason)
        => LogError(error, failedTryCount, null, reason);

    public void LogError(Exception error, int failedTryCount, int? tryCount, string reason)
    {
        if (Log?.IsEnabled(LogLevel.Error) != true)
            return;

        if (tryCount.HasValue)
            Log.LogError(error,
                // ReSharper disable once TemplateIsNotCompileTimeConstantProblem
                "{Action} failed (#{FailedTryCount}/{TryCount}) - {Reason}",
                Action, failedTryCount, tryCount.GetValueOrDefault(), reason);
        else
            Log.LogError(error,
                // ReSharper disable once TemplateIsNotCompileTimeConstantProblem
                "{Action} failed (#{FailedTryCount}) - {Reason}",
                Action, failedTryCount, reason);
    }

    public void LogRetry(Exception error, int failedTryCount, TimeSpan retryDelay)
        => LogRetry(error, failedTryCount, null, retryDelay);

    public void LogRetry(Exception error, int failedTryCount, int? tryCount, TimeSpan retryDelay)
    {
        if (Log?.IsEnabled(LogLevel.Warning) != true)
            return;

        if (retryDelay <= TimeSpan.Zero) {
            if (tryCount.HasValue)
                Log.LogWarning(error,
                    "{Action} failed (#{FailedTryCount}/{TryCount}), will retry",
                    Action, failedTryCount, tryCount.GetValueOrDefault());
            else
                Log.LogWarning(error,
                    "{Action} failed (#{FailedTryCount}), will retry",
                    Action, failedTryCount);
            return;
        }

        if (tryCount.HasValue)
            Log.LogWarning(error,
                "{Action} failed (#{FailedTryCount}/{TryCount}), will retry in {RetryDelay}",
                Action, failedTryCount, tryCount.GetValueOrDefault(), retryDelay.ToShortString());
        else
            Log.LogWarning(error,
                "{Action} failed (#{FailedTryCount}), will retry in {RetryDelay}",
                Action, failedTryCount, retryDelay.ToShortString());
    }
}
