# ADR-0006 · Keep the beta trace local and derive OpenTelemetry spans on export

Recorded November 27, 2026 from the approved Windows beta design.

The owner needs to inspect a handoff, approval or failed turn on an offline machine. An observability collector cannot be a prerequisite for reviewing a run.

**Decision.** The beta Run Inspector reads the committed event record. Run, turn and causation identifiers connect related work. Preserve the recorded usage and timing. Keep diagnostic logs redacted and use hashes and sizes for prompts and file contents. The event store remains the authoritative history.

OpenTelemetry GenAI is the format for a later export in #41. That exporter maps recorded operations into spans, defaults to local output and applies redaction before writing. Sending telemetry off the machine requires separate user consent. Beta startup and run execution require no exporter or collector.

**Trade-off.** Building spans at dispatch time would add a second recording path before the beta. Deriving them later keeps replay and inspection consistent. The export will only have the timings and attributes captured in the original events.

**How to verify.** Open a recorded run offline in the Inspector (#44) and trace a delegated turn back to its parent. When #41 lands, export the same run locally and compare span relationships and usage with the source events. Scan the export for a planted credential and confirm the default path makes no network request.
