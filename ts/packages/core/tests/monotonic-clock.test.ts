import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MonotonicClock, RetryDelayer, RetryDelaySeq, debounce, startTimer, throttle } from '../src/index.js';

let wallMs = 0;
let perfMs = 0;

beforeEach(() => {
    wallMs = 1_700_000_000_000;
    perfMs = 100;
    vi.spyOn(Date, 'now').mockImplementation(() => wallMs);
    vi.spyOn(performance, 'now').mockImplementation(() => perfMs);
});

afterEach(() => {
    vi.restoreAllMocks();
});

function advance(wallDelta: number, perfDelta = wallDelta): void {
    wallMs += wallDelta;
    perfMs += perfDelta;
}

describe('MonotonicClock', () => {
    it('should follow performance.now() from the Date.now() it started at', () => {
        const clock = new MonotonicClock();
        expect(clock.nowMs()).toBe(wallMs);
        advance(100);
        expect(clock.now()).toEqual({ timeMs: wallMs, epoch: 0 });
    });

    it('should count sleep once', () => {
        const clock = new MonotonicClock();
        advance(10_000, 100);
        expect(clock.now()).toEqual({ timeMs: wallMs, epoch: 1 });
        advance(100);
        expect(clock.now()).toEqual({ timeMs: wallMs, epoch: 1 });
    });

    it('should ignore a backward date change and keep the awake time before it', () => {
        const clock = new MonotonicClock();
        const start = clock.nowMs();
        advance(-3_600_000, 5_000);
        expect(clock.now()).toEqual({ timeMs: start + 5_000, epoch: 1 });
    });

    it('should count a sleep that follows a backward date change', () => {
        const clock = new MonotonicClock();
        const start = clock.nowMs();
        advance(-3_600_000, 0);
        clock.nowMs();
        advance(600_000, 0);
        expect(clock.nowMs()).toBe(start + 600_000);
    });

    it('should ignore both date changes and sleep when forward jumps are not accepted', () => {
        const clock = new MonotonicClock({ acceptForwardWallClockJumps: false });
        const start = clock.nowMs();
        advance(10_000, 100);
        expect(clock.now()).toEqual({ timeMs: start + 100, epoch: 1 });
    });

    it('should apply minTickMs only when the clocks are frozen', () => {
        const clock = new MonotonicClock({ minTickMs: 33 });
        const start = clock.nowMs();
        expect(clock.nowMs()).toBe(start + 33);
        advance(10_000, 10_000);
        expect(clock.nowMs()).toBe(wallMs);
    });

    it('should not go back or jump when performance.now() is reset', () => {
        const clock = new MonotonicClock();
        const start = clock.nowMs();
        perfMs = 0;
        expect(clock.nowMs()).toBe(start);
        advance(100);
        expect(clock.nowMs()).toBe(start + 100);
    });
});

describe('MonotonicClock reading', () => {
    it.each([1, 100])('should not count a pause between the two clock readings as a sleep (%i pauses)', pauseCount => {
        const clock = new MonotonicClock();
        const start = clock.nowMs();
        let isFirstRead = true;
        vi.spyOn(performance, 'now').mockImplementation(() => {
            const result = perfMs;
            if (isFirstRead && pauseCount-- > 0)
                advance(2000); // Right before Date.now()
            isFirstRead = !isFirstRead;
            return result;
        });
        const startPerfMs = perfMs;
        const time1 = clock.nowMs();
        expect(time1 - start).toBeLessThanOrEqual(perfMs - startPerfMs);
        pauseCount = 0;
        expect(clock.nowMs() - start).toBe(perfMs - startPerfMs);
    });
});

describe('timers', () => {
    beforeEach(() => {
        vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    });

    afterEach(() => {
        vi.useRealTimers();
    });

    /** Advances the timers along with the clocks. */
    function run(ms: number): void {
        for (; ms > 0; ms -= 1000) {
            advance(1000);
            vi.advanceTimersByTime(1000);
        }
    }

    const starters: [string, (callback: () => void) => void][] = [
        ['startTimer', callback => { startTimer(callback, 60_000); }],
        ['throttle', callback => { throttle(callback, 60_000, 'delayHead')(); }],
        ['debounce', callback => { debounce(callback, 60_000)(); }],
    ];

    it.each(starters)('%s should fire on time', (_, start) => {
        let callCount = 0;
        start(() => callCount++);
        run(59_000);
        expect(callCount).toBe(0);
        run(1000);
        expect(callCount).toBe(1);
    });

    it.each(starters)('%s should fire within 10s after a sleep', (_, start) => {
        let callCount = 0;
        start(() => callCount++);
        run(5000);
        advance(3_600_000, 0);
        run(10_000);
        expect(callCount).toBe(1);
    });

    it.each(starters)('%s should not be delayed by a backward date change', (_, start) => {
        let callCount = 0;
        start(() => callCount++);
        advance(-3_600_000, 0);
        run(60_000);
        expect(callCount).toBe(1);
    });

    it('debounce.reset() should dispose the timer', () => {
        const debounced = debounce(() => undefined, 60_000);
        debounced();
        debounced.reset();
        expect(vi.getTimerCount()).toBe(0);
    });

    it('a cancelled timer should not fire', () => {
        let callCount = 0;
        const cancel = startTimer(() => callCount++, 60_000);
        run(25_000);
        cancel();
        run(60_000);
        expect(callCount).toBe(0);
        expect(vi.getTimerCount()).toBe(0);
    });

    it('RetryDelayer should end its delay within 10s after a sleep', async () => {
        const delayer = new RetryDelayer();
        delayer.delays = RetryDelaySeq.fixed(60_000, 0);
        let isCompleted = false;
        void delayer.getDelay(1).promise.then(() => isCompleted = true);
        run(5000);
        advance(3_600_000, 0);
        run(10_000);
        await Promise.resolve();
        await Promise.resolve();
        expect(isCompleted).toBe(true);
    });
});

describe('debounce', () => {
    it('should not be blocked by a backward date change', () => {
        vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
        try {
            let callCount = 0;
            const fn = debounce(() => callCount++, 1000);
            fn();
            advance(-3_600_000, 1000);
            vi.advanceTimersByTime(1000);
            expect(callCount).toBe(1);
        }
        finally {
            vi.useRealTimers();
        }
    });
});
