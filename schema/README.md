# Protocol schema

`protocol.schema.json` defines the versioned JSON-RPC 2.0 contract for the Windows desktop and core. Edit this file when changing a method or an event. Run the generator and include both the C# records and TypeScript types in the same change.

From the checkout root, with the .NET 10 SDK and Node 22.12+ in the Node 22 line:

```sh
dotnet restore tests/ProtocolRoundTrip/ProtocolRoundTrip.csproj --locked-mode
cd schema
npm ci
npm run codegen
npm test
```

The Windows protocol workflow regenerates both peers, checks for drift, type-checks the TypeScript caller and runs the C# → TypeScript → C# round trip. Tests use local processes and synthetic messages.

## Reading the wire

- Requests use string IDs. Each method branch in `RpcRequest` defines its parameters and names its result schema in `x-result`. A success reply carries the matching request ID. Use the outstanding request to select its result type. A failure uses the JSON-RPC error envelope.
- `system.hello` carries `clientVersion` in the request and `protocolVersion` in the result. Validate SemVer on both peers and compare major versions. Authentication, framing and invoking handlers belong to #18.
- Each event has its own payload version. In version 1 an event batch contains contiguous sequence numbers for one run. JavaScript-safe integers carry counters. USD values use decimal strings with up to 18 integral and nine fractional digits. An unknown price can carry a null amount.
- `schema/wire.ts` and `RoleCrew.Protocol.ProtocolWire` validate messages before returning typed values. The `resultSchemas` keys identify the allowed request methods. Use the generated types under `src/app/protocol/generated/` in the renderer. Keep the schema validator and privileged dispatcher on the bridge side.
- Keep tokens and write-only credentials out of error messages and logs. The contract fixtures contain disposable values.
- Timestamps use UTC with uppercase `T`, seconds from 00 to 59, up to seven fractional digits, and a `Z` or `+00:00` suffix. This profile preserves .NET tick precision on both peers.

## Named pipe transport

Host receives one bootstrap JSON line on inherited stdin: `{ "pipeName": "rolecrew-<random-id>", "launchToken": "<32+ characters>", "profilePath": "<absolute profile folder>" }`. It prints `READY` only after the current-user-only Windows pipe is listening. EOF cancels active requests and event streams and exits. Secrets must never be supplied as process arguments or logged.

Frames are UTF-8 JSON with `Content-Length: <byte length>\r\n\r\n` and a 1 MiB body limit. Every connection must first authenticate with `system.hello`; incompatible major versions and invalid tokens fail before dispatch. The schema-generated C# `RpcServerStub` defaults unsupported operations to method-not-found. The host currently implements hello, ping, shutdown and committed event subscriptions; it does not execute arbitrary commands.

`src/app/main/pipe-client.cjs` provides `PipeClient.connect(pipePath, launchToken)`, `request(method, params, { signal }?)`, `on('batch', listener)` and `close()`. The generated TypeScript `RpcClient` supplies typed parameter/result dispatch over a transport. `rpc.cancel` cancels a pending request on the same connection; `events.unsubscribe` drains the selected subscription before acknowledging. Use `events.subscribe` with a run ID and the last applied `afterSeq` to resume. A connection permits one subscription per run, at most 32 subscriptions and 128 concurrent requests. The core streams only committed contiguous records from `<profilePath>/events.db`; the client disconnects on sequence gaps. Reconnect and re-subscribe using the application's last applied cursor.

Windows CI builds `RoleCrew.Tests.Transport` and runs `node --test tests/desktop/transport.test.cjs` against real named pipes and SQLite, covering authentication, version rejection, malformed frames, request/reply, cancellation, replay, unsubscribe/re-subscribe and Host stdin shutdown. No runtime/provider credentials are needed.

## Run summaries and approvals in 1.2

Run summaries carry the roster captured for that run, timestamps, current plan or huddle progress, pending approval count and latest recorded worktree branch. USD values are decimal strings. A missing or unpriced usage receipt gives a null total. A null budget means the journal predates recorded dollar limits. An empty step label means the run has no recorded plan or huddle. Historical runs can have a partial roster.

Send `approvals.list` with `{}` for the pending inbox across runs, newest request first. Supplying `{runId}` restricts it to that run. Each response row carries its owning run ID.

The handshake negotiates summary shapes per connection. A 1.1 client receives the five original fields and its original run-creation event shape. A 1.2 client and core exchange rich summaries. Pass the version returned by `system.hello` to `parseResponse` or `ProtocolWire.ReadResponse` when decoding replies from an older core.
