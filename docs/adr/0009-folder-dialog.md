# ADR 0009: The renderer picks a folder through one narrow preload call

Status: accepted (UI-31)

## Context

The new-run screen must not ask people to type a workspace path. The renderer has no file-system access and must not gain any. Choosing a folder needs the operating system's dialog, which only the main process can open.

## Decision

The preload script exposes `window.rolecrewFolders.choose()`. It calls one IPC channel, `rolecrew:choose-folder`. The main process checks that the call comes from the workbench frame, opens the system folder dialog, and returns the chosen path as a string, or `null` when the person cancels. Nothing else crosses: no listing, no reading, no file handles.

`window.rolecrew` is unchanged. The folder call is a separate object so the protocol surface stays exactly `request` and `subscribe`.

## Consequences

The renderer learns one path the person just chose, which it then sends to the core as the workspace. The core still validates and opens the workspace. A renderer that is compromised could open the dialog, but it cannot choose for the person or read what is in the folder.
