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
