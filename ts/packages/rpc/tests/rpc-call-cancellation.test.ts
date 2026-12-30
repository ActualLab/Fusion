import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import { RpcHub, RpcClientPeer, RpcSystemCalls } from '../src/index.js';
import { RpcTestConnection } from './rpc-test-connection.js';
import { FORMATS, delay } from './rpc-test-helpers.js';

describe.each(FORMATS)('RpcPeer.call cancellation [%s]', (wireFormatKey) => {
    let serverHub: RpcHub;
    let clientHub: RpcHub;
    let conn: RpcTestConnection;
    let receivedMethods: string[];

    beforeEach(() => {
        serverHub = new RpcHub('server-hub');
        clientHub = new RpcHub('client-hub');
        receivedMethods = [];
        const handler = serverHub.systemCallHandler;
        const handle = handler.handle.bind(handler);
        handler.handle = (message, args, peer) => {
            if (message.Method === RpcSystemCalls.cancel)
                receivedMethods.push(message.Method);
            handle(message, args, peer);
        };
        const serviceHost = serverHub.serviceHost;
        serviceHost.dispatch = () => {
            receivedMethods.push('Service.run:1'); // Compact formats pass its hash here
            return new Promise(() => undefined);
        };

        const clientPeer = new RpcClientPeer(clientHub, `ws://test?f=${wireFormatKey}`, false);
        clientHub.addPeer(clientPeer);
        conn = new RpcTestConnection(clientHub, serverHub, clientPeer, wireFormatKey);
    });

    afterEach(() => {
        serverHub.close();
        clientHub.close();
    });

    it('should reject a call with an aborted signal without sending anything', async () => {
        await conn.connect();

        const call = conn.clientPeer.call('Service.run:1', ['x'], { signal: AbortSignal.abort() });

        expect(call.result.isCompleted).toBe(true);
        await expect(call.result.promise).rejects.toMatchObject({ name: 'AbortError' });
        expect(conn.clientPeer.outboundCalls.size).toBe(0);
        await delay(20);
        expect(receivedMethods).toEqual([]);
    });

    it('should send nothing for a call aborted by its own serialization', async () => {
        await conn.connect();
        const abortController = new AbortController();
        const arg = {
            get value(): number {
                abortController.abort();
                return 1;
            },
        };

        const call = conn.clientPeer.call('Service.run:1', [arg], { signal: abortController.signal });

        await expect(call.result.promise).rejects.toMatchObject({ name: 'AbortError' });
        expect(conn.clientPeer.outboundCalls.size).toBe(0);
        await delay(20);
        expect(receivedMethods).toEqual([]);
    });

    it('should send nothing for a call aborted while the peer is disconnected', async () => {
        const abortController = new AbortController();
        const call = conn.clientPeer.call('Service.run:1', ['x'], { signal: abortController.signal });

        abortController.abort();
        await conn.connect();
        await delay(20);

        await expect(call.result.promise).rejects.toMatchObject({ name: 'AbortError' });
        expect(receivedMethods).toEqual([]);
    });

    it('should send $sys.Cancel for a call aborted by the connection while it sends', async () => {
        await conn.connect();
        const abortController = new AbortController();
        const connection = conn.clientPeer.connection!;
        const methodName = conn.clientPeer.wireFormat.isBinary ? 'sendBinary' : 'send';
        const send = connection[methodName].bind(connection) as (data: unknown) => void;
        connection[methodName] = (data: unknown) => {
            send(data);
            abortController.abort();
        };

        const call = conn.clientPeer.call('Service.run:1', ['x'], { signal: abortController.signal });

        await expect(call.result.promise).rejects.toMatchObject({ name: 'AbortError' });
        await delay(20);
        expect(receivedMethods).toEqual(['Service.run:1', RpcSystemCalls.cancel]);
    });

    it('should send $sys.Cancel for a call aborted after it was sent', async () => {
        await conn.connect();
        const abortController = new AbortController();
        const call = conn.clientPeer.call('Service.run:1', ['x'], { signal: abortController.signal });
        await delay(20);

        abortController.abort();
        await delay(20);

        await expect(call.result.promise).rejects.toMatchObject({ name: 'AbortError' });
        expect(receivedMethods).toEqual(['Service.run:1', RpcSystemCalls.cancel]);
    });
});
