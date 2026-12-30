using System.Diagnostics;
using ActualLab.Fusion.Diagnostics;
using ActualLab.Fusion.Operations.Internal;
using ActualLab.OS;
using ActualLab.Resilience;
using Errors = ActualLab.Internal.Errors;

namespace ActualLab.Fusion.Operations.Reprocessing;

/// <summary>
/// Tries to reprocess commands that failed with a reprocessable (transient) error.
/// Must be a transient service.
/// </summary>
public interface IOperationReprocessor : ICommandHandler<ICommand>
{
    // The Uuid of the operation being (re)processed, preserved across retries so a retry
    // that re-executes an already-committed operation is detected via its unique-Uuid violation.
    public string? OperationUuid { get; }

    public void MarkTransient(Exception error, Transiency transiency);
    public Transiency GetTransiency(IReadOnlyList<Exception> allErrors);
    public bool WillRetry(IReadOnlyList<Exception> allErrors, out Transiency transiency);
}

/// <summary>
/// Tries to reprocess commands that failed with a reprocessable (transient) error.
/// Must be a transient service.
/// </summary>
public class OperationReprocessor : IOperationReprocessor
{
    /// <summary>
    /// Configuration options for <see cref="OperationReprocessor"/>.
    /// </summary>
    public record Options
    {
        public static Options Default { get; set; } = new();

        public int MaxRetryCount { get; init; } = 3;
        public RetryDelaySeq RetryDelays { get; init; } = RetryDelaySeq.Exp(0.50, 3, 0.33);
        public MomentClock? DelayClock { get; init; }
        public Func<ICommand, CommandContext, bool> Filter { get; init; } = DefaultFilter;

        public static bool DefaultFilter(ICommand command, CommandContext context)
        {
            if (!RuntimeInfo.IsServer)
                return false; // Only server can do the reprocessing
            if (command is IDelegatingCommand)
                return false; // No reprocessing for IDelegatingCommand

            // No reprocessing for commands running from scoped Commander instances,
            // i.e., no reprocessing for UI commands:
            // - the underlying backend commands are anyway reprocessed on the server side
            // - so reprocessing UI commands means N*N times reprocessing.
            return !context.Commander.Services.IsScoped();
        }
    }

    protected Dictionary<Exception, Transiency> KnownTransiencies { get; } = new();
    protected CommandContext CommandContext { get; set; } = null!;
    protected int TryIndex { get; set; }
    protected Exception? LastError { get; set; }

    public string? OperationUuid { get; protected set; }

    protected IServiceProvider Services { get; }
    protected TransiencyResolver<IOperationReprocessor> TransiencyResolver
        => field ??= Services.TransiencyResolver<IOperationReprocessor>();
    protected ILogger Log => field ??= Services.LogFor(GetType());

    public MomentClock DelayClock => field ??= Settings.DelayClock ?? Services.Clocks().CpuClock;
    public Options Settings { get; }

    // ReSharper disable once ConvertToPrimaryConstructor
    public OperationReprocessor(Options settings, IServiceProvider services)
    {
        Services = services;
        Settings = settings;
    }

    public void MarkTransient(Exception error, Transiency transiency)
    {
        if (!transiency.IsAnyTransient())
            throw new ArgumentOutOfRangeException(nameof(transiency));

        lock (KnownTransiencies)
            KnownTransiencies[error] = transiency;
    }

    public virtual Transiency GetTransiency(IReadOnlyList<Exception> allErrors)
    {
        lock (KnownTransiencies) {
            // ReSharper disable once PossibleMultipleEnumeration
            foreach (var error in allErrors)
                if (KnownTransiencies.TryGetValue(error, out var transiency))
                    return transiency;
        }
        // ReSharper disable once PossibleMultipleEnumeration
        foreach (var error in allErrors) {
            var transiency = TransiencyResolver.Invoke(error);
            if (!transiency.IsAnyTransient())
                continue;

            lock (KnownTransiencies) {
                // MarkTransient could classify it while TransiencyResolver was running
                if (KnownTransiencies.TryGetValue(error, out var knownTransiency))
                    return knownTransiency;

                KnownTransiencies.Add(error, transiency);
            }
            return transiency;
        }
        return Transiency.Unknown;
    }

    public virtual bool WillRetry(IReadOnlyList<Exception> allErrors, out Transiency transiency)
    {
        transiency = GetTransiency(allErrors);
        if (!transiency.IsAnyTransient())
            return false;

        if (transiency is not Transiency.SuperTransient && TryIndex >= Settings.MaxRetryCount) {
            RecordRetry(transiency, "exhausted");
            return false;
        }

        var operation = CommandContext.TryGetOperation();
        if (operation is not { Scope: not TransientOperationScope })
            return false;

        if (operation.Scope is { IsCommitted: true }) {
            RecordRetry(transiency, "suppressed_committed");
            Log.LogWarning(
                "No retry: operation '{OperationUuid}' is already committed - retry suppressed to avoid double execution",
                operation.Uuid);
            return false;
        }
        return true;
    }

    [CommandFilter(Priority = FusionOperationsCommandHandlerPriority.OperationReprocessor)]
    public virtual async Task OnCommand(ICommand command, CommandContext context, CancellationToken cancellationToken)
    {
        var isReprocessingAllowed =
            context.IsOutermost // Should be a top-level command
            && command is not ISystemCommand // No reprocessing for system commands
            && context.TryGetOperation() is null // Operation isn't started yet
            && Settings.Filter.Invoke(command, context);
        if (!isReprocessingAllowed) {
            await context.InvokeRemainingHandlers(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (CommandContext is not null)
            throw Errors.InternalError(
                $"{GetType().GetName()} cannot be used more than once in the same command execution pipeline.");
        CommandContext = context;

        context.Items.KeylessSet((IOperationReprocessor)this);
        var itemsBackup = context.Items.Snapshot;
        var executionStateBackup = context.ExecutionState;
        while (true) {
            try {
                await context.InvokeRemainingHandlers(cancellationToken).ConfigureAwait(false);
                LastError = null;
                break;
            }
            catch (Exception error) when (!error.IsCancellationOf(cancellationToken)) {
                LastError = error;
                var operation = context.TryGetOperation();
                if (operation is null)
                    throw; // No Operation -> no retry
                if (!this.WillRetry(error, out var transiency))
                    throw; // The error can't be reprocessed -> no retry

                if (transiency is not Transiency.SuperTransient)
                    TryIndex++;
                OperationUuid = operation.Uuid; // Preserve it so the next attempt reuses the same Uuid
                context.ChangeOperation(null);
                context.Items.Snapshot = itemsBackup;
                context.ExecutionState = executionStateBackup;
                var delay = Settings.RetryDelays[Math.Max(1, TryIndex)];
                RecordRetry(transiency, "scheduled");
                RecordRetryDelay(transiency, delay);
                Log.LogWarning(
                    "Retry #{TryIndex}/{MaxTryCount} on {Error}: {Command} with {Delay} delay",
                    TryIndex, Settings.MaxRetryCount,
                    new ExceptionInfo(error), command, delay.ToShortString());
                await DelayClock.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Private methods

    private void RecordRetry(Transiency transiency, string outcome)
    {
        if (FusionInstruments.OperationRetryCount.IfEnabled() is not { } retryCounter)
            return;

        var tags = new TagList {
            { "command.name", CommandContext.UntypedCommand.GetType().GetName() },
            { "transiency", GetTransiencyName(transiency) },
            { "outcome", outcome },
        };
        retryCounter.Add(1, tags);
    }

    private void RecordRetryDelay(Transiency transiency, TimeSpan delay)
    {
        if (FusionInstruments.OperationRetryDelay.IfEnabled() is not { } retryDelayHistogram)
            return;

        var tags = new TagList {
            { "command.name", CommandContext.UntypedCommand.GetType().GetName() },
            { "transiency", GetTransiencyName(transiency) },
        };
        retryDelayHistogram.Record(delay.TotalMilliseconds, tags);
    }

    private static string GetTransiencyName(Transiency transiency)
        => transiency switch {
            Transiency.Transient => "transient",
            Transiency.SuperTransient => "super_transient",
            _ => "unknown",
        };
}
