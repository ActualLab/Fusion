namespace ActualLab.Fusion;

/// <summary>
/// Global settings describing how computed values produced by disposed
/// <see cref="ComputedState"/>-s and compute services (see <see cref="IHasDisposeStatus"/>) behave.
/// </summary>
public static class ComputedSourceDisposePolicy
{
    // How long the last output of a disposed source stays consistent. It's the default
    // ComputedState's GracefulDisposeDelay, and ComputedGraphPruner invalidates the outputs
    // of disposed compute services with this delay once it finds them.
    public static TimeSpan InvalidationDelay { get; set; } = TimeSpan.FromSeconds(10);
    // How long any recompute of a disposed source takes before it fails with SourceDisposedException.
    // It must exceed InvalidationDelay, so the consumers disposed along with the source
    // get cancelled before that.
    public static TimeSpan ErrorDelay { get; set; } = TimeSpan.FromSeconds(20);
}
