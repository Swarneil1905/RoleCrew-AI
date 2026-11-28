# ADR-0006 · Keep the beta trace local and derive OpenTelemetry spans on export

Recorded November 27, 2026 from the approved Windows beta design.

The owner needs to inspect a handoff, approval or failed turn on an offline machine. An observability collector cannot be a prerequisite for reviewing a run.

**Decision.** The beta Run Inspector reads the committed event record. Run, turn and causation identifiers connect related work. Preserve the recorded usage and timing. Keep diagnostic logs redacted and use hashes and sizes for prompts and file contents. The event store remains the authoritative history.

The `inspector.spans` RPC derives a run span and child agent, chat, tool, handoff and approval spans from the committed journal. A chat spans one runtime turn, since adapters record usage at turn granularity. Pass `writeLocalFile: true` to write an OTLP/JSON trace under the desktop profile’s `exports` directory. The response includes the saved file’s path. Open spans retain a null end time in the inspector. The OTLP snapshot bounds them at the latest recorded event and marks them with `rolecrew.incomplete`.

The export includes token counts, recorded cost and sequence numbers. Only selected metadata, packet hashes and packet sizes enter the trace. Current credential redaction applies to string attributes at export. The exporter writes to disk with no collector or network destination.

**Trade-off.** Building spans at dispatch time would add a second recording path before the beta. Deriving them later keeps replay and inspection consistent. The export will only have the timings and attributes captured in the original events.

**How to verify.** Open a recorded run offline in the Inspector (#44) and trace a delegated turn back to its parent. When #41 lands, export the same run locally and compare span relationships and usage with the source events. Scan the export for a planted credential and confirm the default path makes no network request.
