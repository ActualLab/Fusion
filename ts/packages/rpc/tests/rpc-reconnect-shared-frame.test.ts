// A .NET server batches messages, so its handshake and `$sys.Reconnect` may share a frame. A client peer
// becomes connected asynchronously, i.e. after both messages are processed.
import { describe, it, expect, afterEach, vi } from 'vitest';
import {
    RpcHub,
    RpcClientPeer,
    RpcSystemCalls,
    serializeFrame,
    serializeMessage,
    type WebSocketLike,
} from '../src/index.js';

// Replies to the client's handshake with the given frame
class ScriptedWebSocket implements WebSocketLike {
    readyState = 0;
    onopen: ((ev: unknown) => void) | null = null;
    onmessage: ((ev: { data: unknown }) => void) | null = null;
    onclose: ((ev: { code: number; reason: string }) => void) | null = null;
    onerror: ((ev: unknown) => void) | null = null;
    readonly sent: string[] = [];

    constructor(private readonly _reply: string) {
        setTimeout(() => {
            this.readyState = 1;
            this.onopen?.(undefined);
        }, 0);
    }

    send(data: string): void {
        this.sent.push(data);
        if (data.includes(RpcSystemCalls.handshake))
            setTimeout(() => this.onmessage?.({ data: this._reply }), 0);
    }

    close(code?: number, reason?: string): void {
        if (this.readyState >= 2) return;
        this.readyState = 3;
        this.onclose?.({ code: code ?? 1000, reason: reason ?? '' });
    }
}

const handshake = serializeMessage(
    { Method: RpcSystemCalls.handshake },
    [{ RemotePeerId: 'server-peer', RemoteHubId: 'server-hub', ProtocolVersion: 2, Index: 1 }]);
const reconnect = serializeMessage({ Method: RpcSystemCalls.reconnect, RelatedId: 7 }, [1, {}]);

describe('$sys.Reconnect in one frame with the handshake', () => {
    let peer: RpcClientPeer | undefined;
    let hub: RpcHub | undefined;

    afterEach(() => {
        peer?.close();
        hub?.close();
    });

    function connect(reply: string): ScriptedWebSocket {
        const ws = new ScriptedWebSocket(reply);
        hub = new RpcHub('client-hub');
        peer = new RpcClientPeer(hub, 'ws://test', false);
        peer.webSocketFactory = () => ws;
        peer.start();
        return ws;
    }

    it('is answered once the client is connected', async () => {
        const ws = connect(serializeFrame([handshake, reconnect]));

        await vi.waitFor(() => expect(ws.sent.some(x => x.includes(RpcSystemCalls.ok))).toBe(true));
    });

    it('does not cause an unhandled rejection if it fails', async () => {
        const onUnhandledRejection = vi.fn();
        process.on('unhandledRejection', onUnhandledRejection);
        try {
            const ws = connect(serializeFrame([handshake, reconnect]));
            const sender = vi.spyOn(hub!.systemCallSender, 'ok')
                .mockImplementation(() => { throw new Error('ok failed'); });
            await vi.waitFor(() => expect(sender).toHaveBeenCalled());
            await new Promise(resolve => setTimeout(resolve, 20));
            expect(onUnhandledRejection).not.toHaveBeenCalled();
            expect(peer!.isConnected).toBe(true);
            expect(ws.readyState).toBe(1);
        } finally {
            process.off('unhandledRejection', onUnhandledRejection);
        }
    });

    it('is ignored if it comes before the handshake', async () => {
        const ws = connect(serializeFrame([reconnect, handshake]));

        await vi.waitFor(() => expect(peer!.isConnected).toBe(true));
        await new Promise(resolve => setTimeout(resolve, 20));
        expect(ws.sent.some(x => x.includes(RpcSystemCalls.ok))).toBe(false);
    });
});
