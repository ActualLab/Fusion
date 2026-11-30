const MaxReadAttempts = 5;
const MaxReadDurationMs = 50;

export type MonotonicTime = Readonly<{
    /** Monotonic time, in milliseconds. Starts at `Date.now()`, but isn't a date. */
    timeMs: number;
    /** Bumped when the clock detects a sleep or a date change. */
    epoch: number;
}>;

export type MonotonicClockOptions = Readonly<{
    /** Drift between `Date.now()` and `performance.now()` deltas that is treated as a sleep or a date change. */
    driftThresholdMs?: number;
    /** Forward progress per reading when the underlying clocks did not advance. */
    minTickMs?: number;
    /** When false, sleep isn't counted where `performance.now()` doesn't count it,
     *  but date changes never affect the clock. */
    acceptForwardWallClockJumps?: boolean;
}>;

/**
 * A clock that never goes backward. It follows `performance.now()` and adds the periods when `Date.now()`
 * ran ahead of it, i.e. sleep. A forward date change looks exactly like a sleep; a backward one has no effect.
 */
export class MonotonicClock {
    private readonly _driftThresholdMs: number;
    private readonly _minTickMs: number;
    private readonly _mustAcceptForwardJumps: boolean;

    private _wallMs = 0;
    private _perfMs = 0;
    private _sourceMs: number;
    private _timeMs: number;
    private _epoch = 0;

    constructor(options: MonotonicClockOptions = {}) {
        this._driftThresholdMs = options.driftThresholdMs ?? 500;
        this._minTickMs = options.minTickMs ?? 0;
        this._mustAcceptForwardJumps = options.acceptForwardWallClockJumps ?? true;
        this._readClocks();
        this._sourceMs = this._timeMs = this._wallMs;
    }

    get epoch(): number {
        return this._epoch;
    }

    /** Same as `now().timeMs`, but w/o allocations. */
    nowMs(): number {
        const lastWallMs = this._wallMs;
        const lastPerfMs = this._perfMs;
        const isReadPaused = !this._readClocks();
        // It can go back only when it's replaced, e.g. by fake timers
        const isPerfReset = this._perfMs < lastPerfMs;
        const perfDelta = isPerfReset ? 0 : this._perfMs - lastPerfMs;
        if (isReadPaused && !isPerfReset)
            this._wallMs = lastWallMs + perfDelta; // The next reading decides if there was a drift

        const drift = isPerfReset ? 0 : this._wallMs - lastWallMs - perfDelta;

        let delta = perfDelta;
        if (Math.abs(drift) >= this._driftThresholdMs) {
            this._epoch++;
            if (drift > 0 && this._mustAcceptForwardJumps)
                delta += drift;
        }
        this._sourceMs += delta;
        this._timeMs = this._sourceMs > this._timeMs ? this._sourceMs : this._timeMs + this._minTickMs;
        return this._timeMs;
    }

    now(): MonotonicTime {
        const timeMs = this.nowMs();
        return { timeMs, epoch: this._epoch };
    }

    // Private methods

    // Returns false if there was a pause between the two readings, so they don't match
    private _readClocks(): boolean {
        for (let attempt = 0; attempt < MaxReadAttempts; attempt++) {
            this._perfMs = performance.now();
            this._wallMs = Date.now();
            if (performance.now() - this._perfMs <= MaxReadDurationMs)
                return true;
        }
        return false;
    }
}

/** The shared clock of this realm. Its readings must not be persisted, sent elsewhere, or compared with `Date.now()`. */
export const monotonicClock = new MonotonicClock();

/** Same as `monotonicClock`, but ignores date changes and counts sleep only where `performance.now()` does. */
export const awakeClock = new MonotonicClock({ acceptForwardWallClockJumps: false });
