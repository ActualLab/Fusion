namespace ActualLab.Resilience.Internal;

/// <summary>
/// A <see cref="ChaosMaker"/> that introduces a random delay.
/// </summary>
public sealed record DelayChaosMaker(RandomTimeSpan Duration, ChaosMaker? Next = null) : ChaosMaker
{
    public override string ToString()
        => Next is null
            ? $"Delay({Duration})"
            : $"{Next}.Delayed({Duration})";

    public override async Task Act(object context, CancellationToken cancellationToken)
    {
        await Task.Delay(Duration.Next(), cancellationToken).ConfigureAwait(false);
        if (Next is not null)
            await Next.Act(context, cancellationToken).ConfigureAwait(false);
    }

    public static implicit operator DelayChaosMaker(TimeSpan duration) => new(duration);
    public static implicit operator DelayChaosMaker(RandomTimeSpan duration) => new(duration);
}
