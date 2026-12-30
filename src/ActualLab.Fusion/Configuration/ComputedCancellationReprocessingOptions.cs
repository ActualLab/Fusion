namespace ActualLab.Fusion;

/// <summary>
/// Configuration for reprocessing compute method calls that fail due to cancellation.
/// </summary>
public sealed record ComputedCancellationReprocessingOptions
{
    public static ComputedCancellationReprocessingOptions Default { get; set; } = new();
    public static ComputedCancellationReprocessingOptions ClientDefault { get; set; } = new() {
        MaxTryCount = 3,
        MaxDuration = TimeSpan.FromSeconds(5),
    };
    public static ComputedCancellationReprocessingOptions None { get; } = new() {
        MaxTryCount = 0,
    };

    // The number of retries, i.e. it doesn't count the original attempt
    public int MaxTryCount { get; init; } = 10;
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromSeconds(2);
    public RetryDelaySeq RetryDelays { get; init; } = RetryDelaySeq.Exp(0.05, 1);
}
