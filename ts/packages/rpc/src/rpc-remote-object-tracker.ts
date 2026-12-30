import { getLogs } from './logging.js';
import type { IRpcObject } from './rpc-object.js';

const { warnLog } = getLogs('RpcRemoteObjectTracker');

export class RpcRemoteObjectTracker {
    private _objects = new Map<number, IRpcObject>();

    register(obj: IRpcObject): void {
        const localId = obj.id.localId;
        const existing = this._objects.get(localId);
        if (existing === obj)
            return;

        // A different live object shares this localId — happens after switching
        // to another peer instance (e.g. via LB). Disconnect the stale one first.
        if (existing !== undefined)
            existing.disconnect();

        this._objects.set(localId, obj);
    }

    get(localId: number): IRpcObject | undefined {
        return this._objects.get(localId);
    }

    keys(): IterableIterator<number> {
        return this._objects.keys();
    }

    unregister(obj: IRpcObject): void {
        const localId = obj.id.localId;
        if (this._objects.get(localId) === obj)
            this._objects.delete(localId);
    }

    getAll(): IRpcObject[] {
        return [...this._objects.values()];
    }

    disconnectAll(objects = this.getAll()): void {
        for (const obj of objects) {
            obj.disconnect();
            this.unregister(obj);
        }
    }

    reconnectAll(objects = this.getAll()): void {
        for (const obj of objects) {
            if (this._objects.get(obj.id.localId) !== obj)
                continue; // Removed or replaced meanwhile

            try {
                if (obj.allowReconnect) obj.reconnect();
                else obj.disconnect();
            }
            catch (e) {
                warnLog?.log(`Failed to reconnect ${obj.id.localId}, disconnecting it`, e);
                try {
                    obj.disconnect();
                }
                catch (e2) {
                    warnLog?.log(`Failed to disconnect ${obj.id.localId}`, e2);
                }
            }
        }
    }
}
