// V7 binary format (msgpack7, msgpack7c).
//
// .NET counterpart: RpcByteMessageSerializerV7. A message is written relative to the previous one
// in the same frame: RelatedId is a difference, and the method is omitted if it's the same.
//
// Layout:
//   [byte 0: CallTypeId (3 bits) | NoArgumentsFlag | SameMethodFlag | (HeaderCount << 5)]
//   [1-byte header count, if HeaderCount in byte 0 is 7]
//   [VarInt relatedId difference]
//   [LVarSpan method name | 4-byte LE method hash | nothing if SameMethodFlag is set]
//   [VarUint argLen] [argData] - nothing if NoArgumentsFlag is set
//   [headers]
//
// Signed varints are zigzag-encoded.
//
// This client sends every message in its own frame, so serializeBinaryMessageV7 always writes
// the first message of a frame, and serializeBinaryFrameV7 adjusts the ones that follow it.

import type { Encoder, Decoder } from '@msgpack/msgpack';
import { getLogs } from './logging.js';
import type { RpcMessage } from './rpc-message.js';
import type { RpcMethodRegistry } from './rpc-method-registry.js';
import { computeMethodHash } from './rpc-xxhash3.js';
import {
    defaultBinaryDecoder,
    defaultBinaryEncoder,
    requireInBounds,
} from './rpc-serialization.js';

const { warnLog } = getLogs('RpcSerialization');

const CALL_TYPE_MASK = 0x07;
const NO_ARGUMENTS_FLAG = 0x08;
const SAME_METHOD_FLAG = 0x10;
const HEADER_COUNT_SHIFT = 5;
const EXTENDED_HEADER_COUNT = 7;
const MAX_HEADER_COUNT = 31;

// Codes of well-known headers, see RpcByteMessageSerializerV7. 0..32 is a hash of that many bytes.
const HASH_CODE = 33;
const FIXED_SIZE_TRACE_PARENT_CODE = 34;
const TRACE_STATE_CODE = 36;
const BINARY_TRACE_PARENT_SIZE = 25;

// The zigzag encoding of a larger number isn't a safe integer
const MAX_VAR_INT = 2 ** 52 - 1;

const textEncoder = new TextEncoder();
const textDecoder = new TextDecoder();

export function serializeBinaryMessageV7(
    message: RpcMessage,
    args: unknown[] | undefined,
    isCompact: boolean,
    registry?: RpcMethodRegistry,
    encoder: Encoder = defaultBinaryEncoder
): Uint8Array {
    const callType = message.CallType ?? 0;
    if ((callType & CALL_TYPE_MASK) !== callType)
        throw new Error(`Can't write CallType ${callType}: it must be an integer between 0 and ${CALL_TYPE_MASK}.`);

    const argBufs = (args ?? []).map(arg => encoder.encode(arg));
    const argDataLen = argBufs.reduce((sum, buf) => sum + buf.length, 0);
    const relatedId = toZigzag(message.RelatedId ?? 0);
    const methodName = message.Method ?? '';
    const methodBytes = isCompact ? undefined : textEncoder.encode(methodName);
    const methodSize = methodBytes ? varUintSize(methodBytes.length) + methodBytes.length : 4;

    const out = new Uint8Array(
        1 + varUintSize(relatedId) + methodSize + (argDataLen === 0 ? 0 : varUintSize(argDataLen) + argDataLen));
    let pos = 0;
    out[pos++] = callType | (argDataLen === 0 ? NO_ARGUMENTS_FLAG : 0);
    pos = writeVarUint(out, pos, relatedId);
    if (methodBytes) {
        pos = writeVarUint(out, pos, methodBytes.length);
        out.set(methodBytes, pos);
        pos += methodBytes.length;
    }
    else {
        const hash = registry?.requireHash(methodName) ?? computeMethodHash(methodName);
        new DataView(out.buffer).setUint32(pos, hash >>> 0, true);
        pos += 4;
    }
    if (argDataLen !== 0)
        pos = writeVarUint(out, pos, argDataLen);
    for (const buf of argBufs) {
        out.set(buf, pos);
        pos += buf.length;
    }
    return out;
}

/** Combines the messages produced by `serializeBinaryMessageV7` into a single frame. */
export function serializeBinaryFrameV7(messages: Uint8Array[]): Uint8Array {
    const out = new Uint8Array(messages.reduce((sum, m) => sum + m.length + 8, 0));
    let pos = 0;
    let previousRelatedId = 0;
    for (const message of messages) {
        const relatedId = readVarInt(message, 1); // There are no headers, so byte 0 is the whole prefix
        out[pos++] = message[0];
        pos = writeVarUint(out, pos, toZigzag(relatedId.value - previousRelatedId));
        out.set(message.subarray(relatedId.end), pos);
        pos += message.length - relatedId.end;
        previousRelatedId = relatedId.value;
    }
    return out.subarray(0, pos);
}

/** `previousMessage` is the previous message in the same frame. */
export function deserializeBinaryMessageV7(
    data: Uint8Array,
    offset: number,
    isCompact: boolean,
    previousMessage?: RpcMessage,
    registry?: RpcMethodRegistry,
    decoder: Decoder = defaultBinaryDecoder
): { message: RpcMessage; args: unknown[]; bytesRead: number } {
    let pos = requireInBounds(data, offset, 1, 'envelope');
    const prefix = data[offset];
    let headerCount = prefix >> HEADER_COUNT_SHIFT;
    if (headerCount === EXTENDED_HEADER_COUNT) {
        pos = requireInBounds(data, pos, 1, 'header count');
        headerCount = data[pos - 1];
        if (headerCount > MAX_HEADER_COUNT)
            throw new Error('Invalid binary RPC message: too many headers.');
    }

    const relatedIdDiff = readVarInt(data, pos);
    pos = relatedIdDiff.end;
    const relatedId = (previousMessage?.RelatedId ?? 0) + relatedIdDiff.value;
    if (Math.abs(relatedId) > MAX_VAR_INT)
        throw new Error('Invalid binary RPC message: RelatedId is too large.');

    let method: string | undefined;
    if ((prefix & SAME_METHOD_FLAG) !== 0) {
        if (!previousMessage)
            throw new Error('Invalid binary RPC message: the first message in a frame must specify its method.');

        method = previousMessage.Method;
    }
    else if (isCompact) {
        const end = requireInBounds(data, pos, 4, 'method hash');
        const hash = new DataView(data.buffer, data.byteOffset, data.byteLength).getUint32(pos, true);
        method = registry?.getName(hash | 0) ?? `<hash:0x${hash.toString(16).padStart(8, '0')}>`;
        pos = end;
    }
    else {
        const size = readVarUint(data, pos);
        const end = requireInBounds(data, size.end, size.value, 'method');
        method = textDecoder.decode(data.subarray(size.end, end));
        pos = end;
    }

    let args: unknown[] = [];
    if ((prefix & NO_ARGUMENTS_FLAG) === 0) {
        const argDataLen = readVarUint(data, pos);
        pos = requireInBounds(data, argDataLen.end, argDataLen.value, 'argument data');
        args = [...decoder.decodeMulti(data.subarray(argDataLen.end, pos))];
    }

    for (let i = 0; i < headerCount; i++)
        pos = skipHeader(data, pos);

    const message: RpcMessage = {
        Method: method,
        RelatedId: relatedId,
        CallType: prefix & CALL_TYPE_MASK,
    };
    return { message, args, bytesRead: pos - offset };
}

export function splitBinaryFrameV7(
    frame: Uint8Array,
    isCompact: boolean,
    registry?: RpcMethodRegistry,
    decoder: Decoder = defaultBinaryDecoder
): { message: RpcMessage; args: unknown[] }[] {
    const results: { message: RpcMessage; args: unknown[] }[] = [];
    let previousMessage: RpcMessage | undefined;
    let offset = 0;
    while (offset < frame.length) {
        try {
            const { message, args, bytesRead } = deserializeBinaryMessageV7(
                frame, offset, isCompact, previousMessage, registry, decoder);
            results.push({ message, args });
            previousMessage = message;
            offset += bytesRead;
        }
        catch (e) {
            // The messages before this one are still valid, and the ones after it can't be located
            warnLog?.log(`Failed to parse a V7 binary message at offset ${offset}:`, e);
            break;
        }
    }
    return results;
}

// Private functions

// This client doesn't use headers, but .NET peers may send them
function skipHeader(data: Uint8Array, pos: number): number {
    const key = readVarInt(data, pos);
    pos = key.end;
    if (key.value >= 0)
        pos = requireInBounds(data, pos, key.value, 'header key');
    else {
        const code = -key.value - 1;
        if (code < HASH_CODE)
            return requireInBounds(data, pos, code, 'header value');
        if (code === FIXED_SIZE_TRACE_PARENT_CODE)
            return requireInBounds(data, pos, BINARY_TRACE_PARENT_SIZE, 'header value');
        if (code > TRACE_STATE_CODE)
            throw new Error(`Invalid binary RPC message: unknown header code ${code}.`);
    }

    const size = readVarInt(data, pos);
    return requireInBounds(data, size.end, size.value >= 0 ? size.value : -size.value - 1, 'header value');
}

// RelatedId doesn't fit into 32 bits, so varints are processed w/o bitwise operators,
// which are 32-bit in JavaScript

function toZigzag(value: number): number {
    if (!Number.isInteger(value) || Math.abs(value) > MAX_VAR_INT)
        throw new Error(`Can't write ${value}: it must be an integer above -2^52 and below 2^52.`);

    return value >= 0 ? value * 2 : -value * 2 - 1;
}

function varUintSize(value: number): number {
    let size = 1;
    for (; value >= 0x80; value = Math.floor(value / 0x80))
        size++;
    return size;
}

function writeVarUint(out: Uint8Array, pos: number, value: number): number {
    for (; value >= 0x80; value = Math.floor(value / 0x80))
        out[pos++] = (value % 0x80) | 0x80;
    out[pos++] = value;
    return pos;
}

function readVarUint(data: Uint8Array, pos: number): { value: number; end: number } {
    let value = 0;
    for (let scale = 1; pos < data.length; scale *= 0x80) {
        const byte = data[pos++];
        value += (byte & 0x7f) * scale;
        if (!Number.isSafeInteger(value))
            throw new Error('Invalid binary RPC message: a number is too large.');
        if (byte < 0x80)
            return { value, end: pos };
        if (scale > Number.MAX_SAFE_INTEGER)
            break;
    }
    throw new Error('Invalid binary RPC message: malformed number.');
}

function readVarInt(data: Uint8Array, pos: number): { value: number; end: number } {
    const { value, end } = readVarUint(data, pos);
    return { value: value % 2 === 0 ? value / 2 : -(value + 1) / 2, end };
}
