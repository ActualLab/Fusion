import { monotonicClock } from './monotonic-clock.js';

const MaxTimerSliceMs = 10_000;

/** A one-shot `setTimeout` that rechecks `monotonicClock` at least every 10s, so if the device sleeps past
 *  the due time, it fires at most 10s after the wake. Returns a function that cancels it. */
export function startTimer(callback: () => void, ms: number): () => void {
    const endsAt = monotonicClock.nowMs() + ms;
    let timer: ReturnType<typeof setTimeout>;
    let maxDelayMs = ms;
    schedule(ms);
    return () => clearTimeout(timer);

    function schedule(delayMs: number): void {
        const sliceMs = Math.min(Math.max(0, delayMs), MaxTimerSliceMs);
        maxDelayMs -= sliceMs;
        timer = setTimeout(() => {
            const remainingMs = Math.min(maxDelayMs, endsAt - monotonicClock.nowMs());
            if (remainingMs > 0)
                schedule(remainingMs);
            else
                callback();
        }, sliceMs);
    }
}

/** Resolves after `ms` milliseconds, or rejects with `signal.reason` if
 *  `signal` aborts first (including when it is already aborted). */
export function delayAsync(ms: number, signal?: AbortSignal): Promise<void> {
    if (signal?.aborted)
        // eslint-disable-next-line @typescript-eslint/prefer-promise-reject-errors -- mirrors signal.throwIfAborted(): the rejection value IS signal.reason.
        return Promise.reject(signal.reason);

    return new Promise<void>((resolve, reject) => {
        const onAbort = () => {
            cancelTimer();
            // eslint-disable-next-line @typescript-eslint/prefer-promise-reject-errors -- see delayAsync's already-aborted branch.
            reject(signal!.reason);
        };
        const cancelTimer = startTimer(() => {
            signal?.removeEventListener('abort', onAbort);
            resolve();
        }, ms);
        signal?.addEventListener('abort', onAbort, { once: true });
    });
}

/** Resolves with `value` after `ms` milliseconds. */
export function delayAsyncWith<T>(ms: number, value: T): Promise<T> {
    return new Promise<T>(resolve => {
        startTimer(() => resolve(value), ms);
    });
}
