import { describe, it, expect } from 'vitest';
import {
    RpcMessagePackWireFormatV7,
    RpcMethodRegistry,
    RpcWireFormat,
    computeMethodHash,
} from '../src/index.js';

const bytes = (...parts: (number | string | number[])[]): Uint8Array =>
    new Uint8Array(parts.flatMap(p => typeof p === 'string' ? [...new TextEncoder().encode(p)] : p));

describe('V7 binary format', () => {
    const registry = new RpcMethodRegistry();
    registry.register('Svc.get:1');
    const cases = [['msgpack7', false], ['msgpack7c', true]] as const;

    it.each(cases)('should resolve %s format', (key, isCompact) => {
        const format = RpcWireFormat.get(key);
        expect(format).toBeInstanceOf(RpcMessagePackWireFormatV7);
        expect(format.key).toBe(key);
        expect(format.isBinary).toBe(true);
        expect(format.isCompact).toBe(isCompact);
    });

    it('should write the expected bytes', () => {
        const message = { CallType: 1, RelatedId: 5, Method: 'Svc.get:1' };

        const wire = RpcWireFormat.MessagePackV7.serializeMessage(message, [7]);
        const compactWire = RpcWireFormat.MessagePackV7C.serializeMessage(message, [7], undefined, registry);

        const hash = computeMethodHash('Svc.get:1') >>> 0;
        const hashBytes = [0, 8, 16, 24].map(shift => (hash >>> shift) & 0xff);
        expect(wire).toEqual(bytes(0x01, 10, 9, 'Svc.get:1', 1, 7));
        expect(compactWire).toEqual(bytes(0x01, 10, hashBytes, 1, 7));
        expect(RpcWireFormat.MessagePackV7.serializeMessage(message, [])).toEqual(bytes(0x09, 10, 9, 'Svc.get:1'));
    });

    it.each(cases)('should round-trip a frame of %s messages', key => {
        const format = RpcWireFormat.get(key);
        const ids = [5, 6, 3, 2 ** 31, 2 ** 40 + 1, 0];
        const messages = ids.map(id => format.serializeMessage(
            { CallType: 1, RelatedId: id, Method: 'Svc.get:1' }, ['x'.repeat(200), id], undefined, registry
        ) as Uint8Array);

        const results = format.splitBinaryFrame(format.serializeBinaryFrame(messages), undefined, registry);

        expect(results.map(x => x.message)).toEqual(
            ids.map(id => ({ CallType: 1, RelatedId: id, Method: 'Svc.get:1' })));
        expect(results.map(x => x.args)).toEqual(ids.map(id => ['x'.repeat(200), id]));
    });

    it('should support RelatedIds below 2^52 and reject others', () => {
        const format = RpcWireFormat.MessagePackV7;
        const write = (id: number) => format.serializeMessage({ RelatedId: id, Method: 'a' }, []) as Uint8Array;
        const maxId = 2 ** 52 - 1;

        for (const id of [maxId, -maxId])
            expect(format.splitBinaryFrame(write(id))[0].message.RelatedId).toBe(id);
        for (const id of [2 ** 52, -(2 ** 52), 0.5, NaN, Infinity])
            expect(() => write(id)).toThrow(/must be an integer/);
        expect(() => format.serializeBinaryFrame([write(-1), write(maxId)])).toThrow(/must be an integer/);
        // The second message has RelatedId = maxId + 1
        expect(format.splitBinaryFrame(bytes([...write(maxId)], [0x18, 2]))).toHaveLength(1);
    });

    it('should read relative RelatedIds, omitted methods, and skip headers', () => {
        const zigzagNot = (code: number) => code * 2 + 1; // zigzag(~code)
        const frame = bytes(
            // 4 headers: a 9-byte hash, a text one, a binary one, and a fixed-size trace parent
            0x80, 20, 1, 'a', 1, 7,
            zigzagNot(9), new Array<number>(9).fill(0xff),
            2, 'h', 4, 'hi',
            2, 'b', zigzagNot(3), [1, 2, 3],
            zigzagNot(34), new Array<number>(25).fill(0xff),
            // The same method, RelatedId: +1, 2 headers: a hash with explicit size, and a text trace state
            0x50, 2, 1, 8, zigzagNot(33), zigzagNot(40), new Array<number>(40).fill(0xff), zigzagNot(36), 2, 's',
            // The same method, RelatedId: -3, no arguments
            0x18, 5,
            // Another method, 7 headers: empty hashes
            0xe0, 7, 2, 1, 'b', 1, 9, new Array<number>(7).fill(1));

        const results = RpcWireFormat.MessagePackV7.splitBinaryFrame(frame);

        expect(results).toEqual([
            { message: { CallType: 0, RelatedId: 10, Method: 'a' }, args: [7] },
            { message: { CallType: 0, RelatedId: 11, Method: 'a' }, args: [8] },
            { message: { CallType: 0, RelatedId: 8, Method: 'a' }, args: [] },
            { message: { CallType: 0, RelatedId: 9, Method: 'b' }, args: [9] },
        ]);
    });

    it.each([
        ['the same method in the first message', bytes(0x18, 2)],
        ['an unknown header code', bytes(0x28, 2, 1, 'a', 37 * 2 + 1, 0)],
        ['an endless number', bytes(0x00, new Array<number>(20).fill(0x80))],
        ['a number above 2^53', bytes(0x00, new Array<number>(9).fill(0xff), 1)],
        ['an oversized method', bytes(0x00, 2, 100, 'a')],
        ['oversized arguments', bytes(0x00, 2, 1, 'a', 100, 1)],
        ['an oversized header', bytes(0x28, 2, 1, 'a', 2, 'h', 100)],
        ['a truncated hash', bytes(0x28, 2, 1, 'a', 9 * 2 + 1, 1)],
        ['no extra byte with the header count', bytes(0xe0)],
        ['32 headers', bytes(0xe8, 32, 2, 1, 'a', new Array<number>(32).fill(1))],
    ])('should drop a message with %s, but keep the ones before it', (_, badMessage) => {
        const format = RpcWireFormat.MessagePackV7;
        const good = bytes(0x00, 2, 1, 'a', 1, 7);

        expect(format.splitBinaryFrame(badMessage)).toEqual([]);
        if (badMessage[0] !== 0x18)
            expect(format.splitBinaryFrame(bytes([...good], [...badMessage]))).toHaveLength(1);
    });

    it('should support call types 0..7 and reject others', () => {
        const format = RpcWireFormat.MessagePackV7;
        const write = (callType: number) =>
            format.serializeMessage({ CallType: callType, RelatedId: 1, Method: 'a' }, [7]) as Uint8Array;

        expect(format.splitBinaryFrame(write(7))[0].message.CallType).toBe(7);
        for (const callType of [8, 256, -1, 0.5])
            expect(() => write(callType)).toThrow(/must be an integer/);
    });

    it('should read a small header count stored in the extra byte', () => {
        const results = RpcWireFormat.MessagePackV7.splitBinaryFrame(
            bytes(0xe0, 2, 2, 1, 'a', 1, 7, 1, 1, 0x18, 2));

        expect(results.map(x => x.args)).toEqual([[7], []]);
    });

    it('should never read past a truncated frame', () => {
        const format = RpcWireFormat.MessagePackV7;
        const frame = format.serializeMessage({ RelatedId: 1, Method: 'Svc.get:1' }, ['hello']) as Uint8Array;
        for (let length = 1; length < frame.length; length++)
            expect(format.splitBinaryFrame(frame.subarray(0, length))).toEqual([]);
    });
});
