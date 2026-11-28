# Run Inspector

Select a run and open **Panel → Trace**. Select an operation to inspect its timestamps, input and output tokens, recorded USD cost, attributes and event sequence numbers. A recorded preview links to a copy of the approved packet scrubbed with the current credential settings. A completed handoff links to its returned artifact.

**Export transcript** saves a local JSON file containing the messages, event timeline and selected operation metadata through the displayed run’s committed history at export time. The core assembles text deltas before applying current credential redaction. Consent scopes, provider endpoints and file bodies stay outside the transcript. The result displays the saved file’s path under the desktop profile’s `exports` directory.

**Replay with fake agents** reads one committed snapshot and opens a separate scripted fake session for each recorded turn attempt. The replay includes the fake agents’ emitted text and simulated, completed tool calls, with each attempt’s original outcome alongside it. The saved replay identifies the last source sequence. An active or interrupted attempt replays the output already recorded. The original run stays available for inspection.

The protocol methods are `inspector.spans({runId})` for the tree, `inspector.blob({previewId})` for a redacted packet, `inspector.blob({hash})` for a returned artifact, `runs.export({runId})` for a transcript, and `runs.export({runId, replay: true})` for a fake-agent replay. Both export modes return a local file path in `artifactId`.
