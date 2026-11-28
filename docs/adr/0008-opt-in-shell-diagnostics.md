# ADR-0008 · Keep crash counts on the device until the owner shares them

Settings offers an opt-in reliability report for each desktop profile. Electron main records the app version and four cumulative counts. Sessions begin when collection starts or an opted-in app opens. An open session marker left by the previous process counts as an unexpected shutdown, which can include a power loss. The other two counts come from renderer failure notifications and core reconnection attempts.

The shell observes these lifecycle events even when the core is unavailable. A separate preload surface lets only the trusted Workbench frame read its report, change consent, copy a report built by main, or open the project's fixed GitHub feedback URL. The core's generated run protocol remains independent of shell health. The report contains no free-form text, prompts, keys, paths, file contents, stacks, process dumps, device IDs, workspace names or timestamps.

With collection off, the shell creates no diagnostics file. With collection on, it atomically replaces a small JSON file under Electron's user-data directory. Turning collection off removes the saved counts. On launch, an incomplete temporary write cannot establish consent. No telemetry collector runs. The owner can inspect and copy the report, open a blank feedback issue and decide whether to paste and publish it.
