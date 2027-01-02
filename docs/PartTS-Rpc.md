# @actuallab/rpc

The RPC package provides WebSocket-based communication with .NET `ActualLab.Rpc` servers.
It handles connection management, serialization, streaming, reconnection,
and the system call protocol.

See [ActualLab.Rpc in .NET](./PartR.md) for the full conceptual overview.


## Key Differences from .NET

| Aspect | .NET | TypeScript |
|--------|------|------------|
| **Service definition** | Reflection on C# interfaces | Explicit `defineRpcService()` or `@rpcService`/`@rpcMethod` decorators |
| **Client creation** | DI: `fusion.AddClient<T>()` | `hub.addClient<T>(peer, def)` |
| **Transport** | Pluggable (WebSocket, WebTransport) | WebSocket only (browser + Node.js) |
| **Serialization** | MessagePack (default), System.Text.Json; MemoryPack, Newtonsoft.Json via packages | JSON (`json7np` by default, `json5np`) or MessagePack (`msgpack6`/`msgpack6c`/`msgpack7`/`msgpack7c`); no MemoryPack, no polymorphism |
| **Reconnection** | `RpcClientPeerReconnectDelayer` profiles | Exponential backoff: 100 ms &rarr; 10 s max |
| **Middleware** | `IRpcMiddleware[]` pipeline | Direct dispatch (no middleware) |
| **Versioning** | API version sets in handshake | No versioning |


## Defining Services

There are two ways to define RPC services:

### Option 1: defineRpcService (Recommended for Clients)

```ts
import { defineRpcService, RpcType } from "@actuallab/rpc";

const SimpleServiceDef = defineRpcService("ISimpleService", {
  // Regular method: (message: string) → string
  Greet:   { args: [""] },

  // Streaming method: () → RpcStream<number>
  Counter: { args: [], returns: RpcType.stream },

  // Fire-and-forget: (message: string) → void
  Ping:    { args: [""], returns: RpcType.noWait },
});
```

Each method entry specifies:

| Field | Description |
|-------|-------------|
| `args` | Array of example values (used only for `args.length` to determine argument count) |
| `returns` | Optional: `RpcType.stream`, `RpcType.noWait`, or omit for regular |
| `callTypeId` | Optional: custom call type (used by `@actuallab/fusion-rpc` for compute calls) |
| `wireArgCount` | Optional: override wire argument count (default: `args.length + 1` to account for `CancellationToken`) |

### Option 2: Decorators (for Server Implementations)

```ts
import { rpcService, rpcMethod, RpcType } from "@actuallab/rpc";

@rpcService("ISimpleService")
abstract class ISimpleService {
  @rpcMethod()
  greet(message: string): Promise<string> { throw ""; }

  @rpcMethod({ returns: RpcType.stream })
  counter(): Promise<AsyncIterable<number>> { throw ""; }

  @rpcMethod({ returns: RpcType.noWait })
  ping(message: string): void { throw ""; }
}
```

::: tip
Decorator-based definitions work with both `RpcHub.addClient()` and `RpcHub.addService()` &mdash;
the hub extracts the service definition from decorator metadata automatically.
:::


## RpcHub

Central coordinator that manages peers, services, and configuration.

```ts
import { RpcHub } from "@actuallab/rpc";

const hub = new RpcHub();

// Register a server-side service implementation
hub.addService(SimpleServiceDef, {
  Greet: (message: string) => `Hello, ${message}!`,
  Counter: async function*() {
    for (let i = 0; ; i++) {
      yield i;
      await new Promise(r => setTimeout(r, 100));
    }
  },
  Ping: (message: string) => { console.log(`Ping: ${message}`); },
});

// Create a client proxy
const peer = hub.getClientPeer("ws://localhost:5005/rpc/ws");
const client = hub.addClient<ISimpleService>(peer, SimpleServiceDef);

hub.close();  // Close all peers
```

| Member | Description |
|--------|-------------|
| `.hubId` | Auto-generated UUID |
| `.peers` | `Map<string, RpcPeer>` of all managed peers |
| `.reconnectDelayer` | Shared `RpcClientPeerReconnectDelayer` &mdash; exponential backoff for all client peers |
| `.serviceHost` | Dispatches inbound calls to registered service implementations |
| `.systemCallSender` | Sends the `$sys.*` calls; its `errorFilter` reshapes what a remote peer sees of a local error |
| `.addPeer(peer)` | Register a peer |
| `.getPeer(ref)` | Get or create a peer (client or server based on `ref` prefix) |
| `.getClientPeer(ref)` | Get or create a client peer |
| `.getServerPeer(ref)` | Get or create a server peer |
| `.addService(def, impl)` | Register a service implementation |
| `.addClient<T>(peer, def)` | Create a typed client proxy on a peer |
| `.close()` | Close all peers |

### Error Filtering

When a TS host *serves* RPC, a handler's exception message is forwarded to the caller verbatim
by default &mdash; and Node error text routinely embeds absolute paths, connection strings and
hostnames. `hub.systemCallSender.errorFilter` reshapes it; `genericErrorFilter` replaces every
message with a fixed generic one:

```ts
import { genericErrorFilter } from "@actuallab/rpc";

hub.systemCallSender.errorFilter = genericErrorFilter;
```

The default stays pass-through, so nothing changes unless you opt in.


## RpcClientPeer

Client-side peer that manages a WebSocket connection with automatic reconnection.

```ts
import {
  RpcClientPeer,
  RpcConnectionState,
  RpcRefBuilder,
  type WebSocketLike,
} from "@actuallab/rpc";

// Browser: constructor auto-starts the reconnect loop (mustStart defaults to true)
const peer = new RpcClientPeer(hub, "ws://localhost:5005/rpc/ws");

// Node.js / tests: pass mustStart=false so you can set webSocketFactory first.
// RpcRefBuilder.forClient bakes the wire format into the URL as ?f=...
import WebSocket from "ws";
const peer2 = new RpcClientPeer(
  hub,
  RpcRefBuilder.forClient("ws://localhost:5005/rpc/ws", "msgpack6"),
  false);
peer2.webSocketFactory = url => new WebSocket(url) as unknown as WebSocketLike;
peer2.start();

// Wait for the first successful connection + handshake
await peer2.whenConnected();

// React to state transitions
peer.connectionStateChanged.add(state => {
  if (state === RpcConnectionState.Connected) console.log("Connected");
  else if (state === RpcConnectionState.Disconnected) console.log("Disconnected");
});
peer.peerChanged.add(() => console.log("Server restarted"));

// Connection state snapshot
peer.isConnected;          // boolean — underlying WS is open
peer.connectionState;      // RpcConnectionState: Disconnected | Connecting | Connected
peer.whenRunning;          // Promise<void> — resolves when the reconnect loop exits (after close())
```

### Connection Lifecycle

1. `peer.start()` (or auto-start via `mustStart = true`) kicks off the reconnect loop
2. Opens a WebSocket to the URL + query params (`clientId`, `f=json7np`, and &mdash; once a
   reconnect secret is held &mdash; `c` and `p`; see [Reconnect proof](#reconnect-proof))
3. Exchanges handshakes with the server; state flips to `Connected` **after** the handshake
4. Detects server restarts via `RemotePeerId` comparison (`peerChanged` event) &mdash; a new
   server-side peer with the same hub still counts as a change
5. On disconnect, waits (via `hub.reconnectDelayer`), then reconnects
6. Outbound calls made while disconnected are buffered and sent on reconnect

### Reconnection

The reconnect delayer lives on the hub and is shared by all client peers &mdash;
set it once to apply everywhere.

```ts
// Default exponential backoff: 100 ms → 10 s
hub.reconnectDelayer;

// Force immediate reconnection for every client peer on the hub
hub.reconnectDelayer.cancelDelays();

// Per-peer reconnect countdown
peer.reconnectsAt;  // timestamp (ms, relative to monotonicClock.nowMs()) or 0
peer.reconnectsAtChanged.add(() => { /* update UI */ });
```

A successful handshake normally resets the backoff. The exception is a **premature disconnect**:
if a connection lives less than `prematureDisconnectTimeoutMs` (15 s) before dropping, the growing
try-index is *kept* rather than reset, so a server that crash-loops right after each handshake sees
increasing reconnect delays instead of a ~10×/s reconnect storm.

### Terminal errors

If the server rejects the client's wire format (close code 4001), the peer triggers `unsupportedFormat` and stops
for good. `hub.terminalErrorDetector` changes that: it gets the peer and the error, and if it returns `false`, the peer
keeps its calls and streams, and reconnects with the usual backoff. It's the counterpart of .NET
`RpcPeerOptions.TerminalErrorDetector`. Set it before the hub's peers are created, or set
`peer.terminalErrorDetector` to override it for a single peer.

```ts
import { RpcWireFormatError } from "@actuallab/rpc";

// Retry if the server rejects a v7 format: during a rolling update, it may not know it yet
hub.terminalErrorDetector = (peer, error) =>
    error instanceof RpcWireFormatError && !peer.wireFormat.key.startsWith("msgpack7");
```

### Reconnect proof

The connect URL's `clientId` is the whole peer-selection key on the server, so anyone who
learns it (proxy logs, browser history, `Referer` chains) could otherwise evict or hijack the
live connection. To close that, the server mints a per-peer secret and delivers it in a **6th
`RpcHandshake` field**, `Secret` (array index 5; `Secret` / `secret` on the object form) &mdash;
over the established WebSocket, never in a URL. Every subsequent connect attempt then carries:

| Param | Value |
|---|---|
| `c` | monotonic counter, canonical decimal, incremented **once per connect attempt** |
| `p` | `Base64Url_NoPad(HMAC_SHA256(UTF8(secret), UTF8(clientId + "\n" + c)))` — unpadded, 43 chars |

The separator is a single LF (`0x0A`), and the HMAC key is the UTF-8 secret token itself, not its
base64url-decoded bytes — `computeReconnectProof` in `reconnect-proof.ts` and .NET's
`RpcReconnectProof.Compute` are pinned to the same test vector.

The secret lives on the `RpcClientPeer` instance and is **never** persisted — not to
`localStorage`, `sessionStorage`, or a cookie. A tab reload mints a new `clientId` anyway, so a
persisted secret could not be useful. A handshake carrying a secret always overwrites the stored
one (so a client that reached a different replica adopts that replica's secret); a handshake
without one leaves it alone.

The TS client only *consumes* secrets — `RpcServerPeer` never issues one, so the handshake TS
sends stays 5 elements wide, which .NET readers tolerate.

`crypto.subtle` is `undefined` in an insecure browser context (plain `http` on a non-localhost
host). There, `peer.computeReconnectProof()` returns `undefined`, warns **once**, and the client
connects with the legacy no-proof URL. The server rejects such a reconnect while it still holds the
client's peer, unless its `RequireReconnectProof` option is `false` (the default is `true`). Serve RPC
over `https`, or turn that option off.

`sanitizeUrl` redacts `p`, `clientId`, and `session` before a connect URL reaches the log.


## RpcServerPeer

Server-side peer that wraps an accepted connection.

```ts
import { RpcServerPeer, RpcWebSocketConnection } from "@actuallab/rpc";

// Accept incoming WebSocket (e.g., in a Node.js server)
const ref = `server://${crypto.randomUUID()}`;
const peer = hub.getServerPeer(ref);
const conn = new RpcWebSocketConnection(ws);
peer.accept(conn);
```


## RpcStream\<T\>

Client-side stream consumer &mdash; implements `AsyncIterable<T>` for `for await...of`.
See [RpcStream in .NET](./PartR-RpcStream.md) for the full conceptual overview.

```ts
// Assuming Counter() returns RpcStream<number>
const stream = await client.Counter();

for await (const item of stream) {
  console.log(item);  // 0, 1, 2, ...
  if (item > 10) break;
}
```

### Key Characteristics

| Feature | Behavior |
|---------|----------|
| Enumeration | Can only be iterated **once** |
| Flow control | Built-in ack-based backpressure (`ackPeriod`, `ackAdvance`; optional `bufferSize` for local pre-buffering, and `batchSize` for the number of ready items sent in one message). The advertised acknowledgement window is enforced on receive &mdash; a server that overruns it fails the stream with `$sys.AckEnd` |
| Reconnection | Automatically resumes from last received index |
| Nested streams | Converted explicitly with `toRpcStream()` &mdash; **not** auto-resolved |
| Cancellation | `break` from `for await` sends `AckEnd` to the server |

### Nested Streams

A method whose `returns` is `RpcType.stream` still hands back a live `RpcStream` &mdash; that
case is declared, so the client knows to convert. A stream reference **nested inside an
ordinary result** is different: since v14.2 it arrives as the raw wire value, and you convert
it yourself with `toRpcStream(value, peer)`:

```ts
import { toRpcStream } from "@actuallab/rpc";

// .NET service returns Table<int> with an RpcStream<Row<int>> Rows field
const table = await client.GetTable("My Table");
console.log(table.Title);
const rows = toRpcStream<Row>(table.Rows, peer)!;  // null if it isn't a stream reference
for await (const row of rows) {
  const items = toRpcStream<number>(row.Items, peer)!;
  for await (const item of items) {
    console.log(item);
  }
}
```

> **Breaking change (v14.2).** `resolveStreamRefs` is gone, and with it the automatic
> conversion. It walked every regular result and replaced any string of 4&ndash;6
> comma-separated parts whose first three parsed as integers with a live `RpcStream` &mdash;
> so `"1,2,3,4"`, a CSV row or a coordinate tuple all turned into streams. TypeScript has no
> typed method definitions, so that shape heuristic is unfixable in principle and the wire
> format can't change; deciding that a value *is* a stream is therefore the caller's job.
> `toRpcStream` returns `null` when the value isn't a stream reference, and it recognises both
> the comma-separated string the text formats use and the object shape the binary ones use
> (the old inference never handled the latter). Registration is deferred to the first
> iteration, so a converted-but-never-enumerated stream leases nothing on either peer.


## Fire-and-Forget (NoWait)

Methods marked with `RpcType.noWait` send a message without waiting for a response.
The call is silently dropped if the peer is disconnected.

```ts
// Define
const def = defineRpcService("INotifier", {
  Notify: { args: [""], returns: RpcType.noWait },
});

// Use — returns void (synchronous)
client.Notify("something happened");
```


## RpcPeerStateMonitor

High-level connection state monitor with `JustConnected`/`JustDisconnected` transitions &mdash;
useful for building connection status UI.

```ts
import { RpcPeerStateMonitor, RpcPeerStateKind } from "@actuallab/rpc";

const monitor = new RpcPeerStateMonitor(peer);

monitor.stateChanged.add((state) => {
  switch (state.kind) {
    case RpcPeerStateKind.Connected:
      // Stable connection (after JustConnected grace period)
      break;
    case RpcPeerStateKind.JustConnected:
      // Just connected (within 1.5s of connect)
      break;
    case RpcPeerStateKind.JustDisconnected:
      // Just disconnected (within 3s of disconnect)
      break;
    case RpcPeerStateKind.Disconnected:
      // Fully disconnected
      console.log(`Reconnects in: ${state.reconnectsIn}ms`);
      break;
  }
});

// Clean up
monitor.dispose();
```

| State | Description |
|-------|-------------|
| `JustConnected` | Within 1.5 seconds of connecting |
| `Connected` | Stably connected |
| `JustDisconnected` | Within 3 seconds of disconnecting (hides brief blips) |
| `Disconnected` | Fully disconnected; `state.reconnectsIn` shows countdown |

The `JustConnected` and `JustDisconnected` states provide grace periods
so the UI can avoid flashing connection status changes during brief network blips.


## Call Timeouts and Limits

A per-peer maintenance loop enforces outbound call timeouts (`RpcCallTimeouts`) so a
connected-but-stuck server can't hang a caller forever.

```ts
import { RpcCallTimeouts } from "@actuallab/rpc";

RpcCallTimeouts.None;     // both timeouts Infinity — the query default
RpcCallTimeouts.Command;  // 1.5 s connect / 10 s run — the command default
```

The port has no query/command classification (no `RpcMethodKind`), so the **default is unbounded**
(the .NET query default); apply `RpcCallTimeouts.Command` per call or per method def where you want
the command-style bounds. `connectTimeoutMs` bounds how long a call waits for a live connection
before it's sent; `runTimeoutMs` bounds how long a sent call may stay unanswered.

Connection-lifecycle timing lives on `RpcLimits`, overridable process-wide (`RpcLimits.Default`),
per-hub (`hub.limits`), or per-peer (the matching `*Ms` field before `start()`):

```ts
import { RpcLimits } from "@actuallab/rpc";

// Relax the keep-alive watchdog to 5 min so a debugger-paused .NET server
// isn't force-closed every 25 s (opt in explicitly — decision D4).
RpcLimits.Default = RpcLimits.Debug;
```

Notable fields: `keepAliveTimeoutMs` (25 s dead-link watchdog; 5 min in the `Debug` preset),
`prematureDisconnectTimeoutMs` (15 s), `connectTimeoutMs`/`handshakeTimeoutMs` (10 s each),
`serverPeerCloseTimeoutMs` (180 s before an idle server peer is removed), and
`completedInboundCallsLimit` (1000 retained completed inbound calls for duplicate-frame dedup).


## Wire Protocol

The TypeScript port uses the same wire format as .NET `ActualLab.Rpc`:

- Messages are JSON objects with `Method`, `RelatedId`, `CallType`, and `Headers` fields
- Arguments follow the envelope, separated by `\x02` (ARG_DELIMITER)
- Multiple messages per frame, separated by `\x03` (FRAME_DELIMITER)
- Default wire format: `json7np` (System.Text.Json without polymorphic type wrapping);
  `json5np` and the binary MessagePack formats `msgpack6`/`msgpack6c`/`msgpack7`/`msgpack7c` are also supported
  (select via the `?f=` URL key). Compression isn't. MemoryPack (`mempack*`) is **not** supported &mdash; the resolver throws for it.
  Polymorphic payloads are not decoded either; they fail loudly rather than corrupting a frame.

System calls use `$sys.*` method names (`$sys.Ok`, `$sys.Error`, `$sys.Cancel`,
`$sys.KeepAlive`, `$sys.Disconnect`, `$sys.I`, `$sys.B`, `$sys.End`, `$sys.Ack`, `$sys.AckEnd`).
An inbound `$sys.Cancel` now aborts the running handler via an `AbortSignal` and suppresses its
response; the TS peer also sends `$sys.Disconnect` when it's acked about an object it no longer
tracks, so the counterpart fails fast instead of hanging.
