// .NET counterparts: ActualLab.Net.RetryDelayer, ActualLab.Net.RetryDelay

import { delayAsync } from './delay.js';
import { EventHandlerSet } from './events.js';
import { monotonicClock } from './monotonic-clock.js';
import { RetryDelaySeq } from './retry-delay-seq.js';

export interface RetryDelay {
    readonly promise: Promise<void>;
    readonly endsAt: number; // monotonicClock-based timestamp, 0 = no delay
    readonly isLimitExceeded: boolean;
}

export const RetryDelayNone: RetryDelay = {
    promise: Promise.resolve(),
    endsAt: 0,
    isLimitExceeded: false,
};

export const RetryDelayLimitExceeded: RetryDelay = {
    promise: Promise.resolve(),
    endsAt: 0,
    isLimitExceeded: true,
};

export class RetryDelayer {
    private _cancelController = new AbortController();

    delays: RetryDelaySeq = RetryDelaySeq.fixed(1000);
    limit: number | undefined = undefined;

    readonly cancelDelaysChanged = new EventHandlerSet<void>();

    getDelay(tryIndex: number, cancellationSignal?: AbortSignal): RetryDelay {
        if (this.limit !== undefined && tryIndex >= this.limit)
            return RetryDelayLimitExceeded;

        const delayMs = this.getDelayMs(tryIndex);
        if (tryIndex === 0 || delayMs <= 0)
            return RetryDelayNone;

        const actualDelayMs = Math.max(1, delayMs);
        const endsAt = monotonicClock.nowMs() + actualDelayMs;

        const cancelSignal = this._cancelController.signal;
        const combinedSignal = cancellationSignal
            ? AbortSignal.any([cancellationSignal, cancelSignal])
            : cancelSignal;
        const promise = delayAsync(actualDelayMs, combinedSignal).catch((e: unknown) => {
            // cancelDelays() completes normally (even on a tie with external
            // cancellation, matching the C# catch filter); external cancellation
            // rejects with cancellationSignal.reason (via AbortSignal.any).
            if (!cancelSignal.aborted)
                throw e;
        });

        return { promise, endsAt, isLimitExceeded: false };
    }

    cancelDelays(): void {
        const old = this._cancelController;
        this._cancelController = new AbortController();
        old.abort();
        this.cancelDelaysChanged.trigger();
    }

    // Protected/internal methods

    protected getDelayMs(tryIndex: number): number {
        return this.delays.getDelay(tryIndex);
    }
}
