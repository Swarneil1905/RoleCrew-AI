# Workbench copy guide

Use the saved agent name when reporting who acted. Name the file, command, destination or decision the owner can recognize. The same event gets the same wording in the thread, Review and the Run Inspector.

## Agent state

Read the recorded state. Elapsed time alone cannot tell the owner whether an agent is thinking, working or blocked.

| Label | Show it when | Visible cue | Example detail |
|---|---|---|---|
| Idle | The agent has no assigned work. | Hollow circle | No task assigned. |
| Thinking | A model request has started and the first output has yet to arrive. | Spinner | Analyst is preparing a reply. |
| Working | Output is streaming or a tool is running. | Filled circle | Reviewer is running `dotnet test`. |
| Waiting for you | An approval or question is open and the owner can answer it now. | Triangle | Lead wants to write two files. |
| Blocked | Work cannot continue until a prerequisite is fixed. | Square | Reviewer needs a connection. Open Connections. |
| Done | The agent finished its assigned part of this run. | Check | Analyst returned the sales report. |
| Failed | The agent's turn ended with an error. | Cross | Analyst lost its connection. Open the turn details. |

Show the word beside its icon. In a compact tree row, include the word in the row’s accessible name. During streaming, announce a short summary at most once every two seconds. Announce a newly required decision immediately, once.

Keep the run state separate. A completed subagent can say **Done** while the run still says **Running**. An owner pause is **Paused**, and an owner stop is **Stopped**. If the app restarts with an uncertain write, show **Waiting for you** with the detail “The run stopped before Lead confirmed the write. Check the files before deciding whether to retry.”

## Ask for approval

Build the row from the pending request and its dispatch preview. Use the same agent, operation and scope when the row opens in Review.

| Row content | What to say |
|---|---|
| Title | “{Agent} wants to {verb} {object}.” Use the actual command for a command request. |
| Scope | Name the worktree or directory and affected paths. For a cloud call, name the destination and who bills the key. Provide the full file list or command before approval. |
| Cost | Show the estimate and token count when known. Use “$0.31 est.” before a call and the settled amount afterward. Use “Price unknown” for an unpriced call. Identify a local model with “Runs on this computer” when its endpoint is local. |
| Reason | “Asked because: {matched rule}.” Examples include the first write in this run, starting a subagent, a shell command or the crew asking before every step. Show the actual budget threshold when it triggered the request. |
| Actions | **Approve**, **Show what will be sent**, **Edit instruction**, **Reject with note**. Offer **Always allow for this crew** only for a rule the owner can save. Confirm the exact agent, action and scope before saving it. |

Example approval with illustrative values:

> **Lead wants to write two files.**\
> Worktree `sales-report` · `report.md`, `totals.csv`\
> $0.08 est. · 1,200 estimated tokens\
> Asked because: first write in this run.\
> **Approve** · **Show what will be sent** · **Reject with note**

After a decision, report what happened: “You approved Lead’s write to `sales-report`.” After rejection, show the owner’s note with the decision. Reserve “Lead wrote two files” for a confirmed write.

## Errors and recovery

Pair the observed failure with an action available in that state. Keep raw exceptions, credentials and command output out of user-facing summaries. The Inspector can show a stable diagnostic code.

| Condition | Message | Action |
|---|---|---|
| Cloud key rejected | Anthropic rejected the saved key. Open Connections to replace it. | Open Connections |
| Local endpoint unavailable | RoleCrew couldn’t reach Ollama. Start Ollama, then test the connection. | Test connection |
| CLI signed out | Codex needs you to sign in. Open the sign-in instructions, then test the connection. | Open instructions |
| Rate limit with a scheduled retry | The provider is rate limiting this run. The next retry is in {remaining time}. | View run |
| Budget exceeded | The next call would exceed the run’s {limit} budget. Review the budget before continuing. | Review budget |
| Conflicting writers | {Agent} is writing to {worktree}. Choose a different worktree for {other agent}. | Open crew setup |
| Database write failed | RoleCrew couldn’t save this change. Check free disk space, then restart RoleCrew. | Open diagnostics |

Only give a countdown when a retry is scheduled. If a write may already have happened, the first action is to inspect the affected files. In examples and empty states, use **Crew**, **Main agent**, **Subagent**, **Run**, **Thread**, **Handoff**, **Ledger** and **Approval** consistently.
