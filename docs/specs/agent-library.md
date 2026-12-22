# Agent library

The core exposes `agents.list`, `agents.get`, `agents.save` and `agents.validate` through the Engine façade. Definitions are UTF-8 Markdown with YAML frontmatter. `name` and `description` are required; known fields are checked using JSON Schema. Unknown Claude metadata is preserved without executing hooks, commands, tools or runtimes.

The host uses the operating-system user home (not the profile data directory) and its current working directory as the repository scope. From lowest to highest precedence:

1. `~/.claude/agents`
2. `~/.rolecrew/agents`
3. `<repository>/.claude/agents`
4. `<repository>/.rolecrew/agents`

Only direct `.md` files are loaded. The frontmatter name identifies a definition even when the filename differs. For duplicate names within one folder, the first ordinal filename wins. Invalid definitions remain readable for editing, falling back to a safe filename identifier when their name cannot be read. Validate returns field paths, line hints, messages and suggested fixes.

New definitions save into the user RoleCrew folder. Existing RoleCrew definitions update their existing file. Editing an imported Claude definition creates a RoleCrew override in the same scope; the Claude source is never modified. File writes use a flushed temporary file followed by atomic replacement.

Limits: 256 KiB per definition, 1024 files across all folders, 4096 YAML parser events, and 16 levels of YAML nesting. YAML aliases and linked/reparse paths are rejected. These bounds protect local loading; repository contents must not be concurrently replaced by an untrusted process during a save. Invalid names cannot become paths. No runtime is started by any library operation.

Format reference: https://code.claude.com/docs/en/sub-agents

## Crew files

`crews.list`, `crews.get`, `crews.save` and `crews.validate` read YAML crew files from `~/.rolecrew/crews` and `<repository>/.rolecrew/crews` (project wins; new crews save to the user folder, existing ones are replaced in place). The filename is the crew ID and must equal `name`.

```yaml
name: sales
mode: delegation            # delegation | huddle
description: Lead writes, Reviewer checks.  # Optional one line for the New run card, up to 160 characters
autonomy: approve-key-steps # watch-only | approve-key-steps | approve-everything (default approve-key-steps)
maxTokens: 12000            # Optional token limit for each run of this crew
main: { agent: lead, access: write, runtime: ollama }                 # access: read (default) | write; worktree defaults to main
subagents:
  - { agent: analyst, access: read, instructions: "Check the totals." }
  - { agent: coder, access: write, worktree: second }
```

Huddle crews accept an optional `speakerSelection` setting. The main agent opens the discussion. Each member contributes once per round, using an approved packet that includes the shared thread. The core records each choice and its reason in the thread's Decisions view.

- `round-robin` (default) follows the order in `subagents`.
- `rule-based` selects the first eligible `@agent-id` mentioned in the previous speaker's reply.
- `model-selected` asks the speaking model to nominate an eligible member on the final line of its approved reply, using `Next speaker: <agent-id>`.

An unknown, missing or already-used nominee falls back to roster order. The optional huddle-only `maxRounds` setting accepts integers from 1 to 100 and defaults to one full roster pass, including for older runs. A speaker can finish early by ending its own reply with the exact standalone line `Huddle complete`. An optional huddle-only `completionAgent` restricts this signal to one roster member. Other speakers hand off normally. A running huddle keeps the completion agent from its launch. The core also stops when the next packet would exceed the run or crew budget, including outstanding reservations.

If another turn remains, a reply that repeats a previous contribution pauses the discussion for the owner. The comparison ignores case, punctuation, whitespace and the trailing speaker nomination. The owner can decline to stop or send direction to the next speaker, whose updated packet needs its own approval. The pending question survives restarts and manual pause/resume.

The run keeps its launch roster and pending speaker across restarts. An exact saved packet grant can approve a returning speaker. If a shared packet exceeds 768 KiB after JSON escaping, the huddle stops and asks the owner to start a new one with a shorter summary.

Validation rejects unknown keys, an agent listed twice, an agent missing from the agent library, and any worktree that does not have exactly one writer. Every worktree named by a member (including the default `main`) needs one `access: write` agent, so a worktree with only readers, two writers, or a crew with no writer at all is rejected with a diagnostic naming the worktree. Same YAML safety limits as agent files (256 KiB, no aliases, 16 levels).

In **Crews**, select a saved crew or assign a main agent and subagents to a new one. The inspector saves member instructions and runtime overrides in the crew YAML. The local run launcher supports Ollama and includes instructions in the dispatch preview. Codex app-server and ACP selections can be saved and rehearsed. Starting a local run with either selection reports the incompatible member.

Each run starts with its own token and dollar budgets, including Single agent runs. All agents in a run share those budgets. Before a call, RoleCrew counts the run’s outstanding reservations and recorded usage against both the run and crew limits. Lowering `maxTokens` in the crew file applies to the next reservation, even for a pending preview. Raising it does not increase a run’s launch budget.

**Test with fake agents** calls `crews.test` with the current draft. The core validates the roster and runs one scripted, in-memory turn for each member. **Save crew** writes the file and checks for changes since it was opened. **Save agent** creates a Markdown library definition.

Bug fix, Writer + critic and Analyst debate each start with a 64,000-token limit. After a budget stop, **Run again with a larger budget** doubles the limit for that run only. Changing the crew, goal or folder restores the usual limit. The saved crew file stays unchanged.

## Analyst debate

Choose **Analyst debate** on New run, then enter the workspace, model and question. The Analyst calculates, the Skeptic challenges the evidence and the Editor writes the briefing. They inherit the selected model. The preset uses a single round in roster order and asks for approval before each step. Only the Editor can write files or end the debate early.

The desktop ships the crew YAML and three agent definitions under `Templates` with the core. Project definitions take precedence over the user's library, which takes precedence over the shipped files. Editing a shipped crew saves a personal override.
