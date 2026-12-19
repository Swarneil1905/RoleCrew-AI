# Desktop UI fixtures

From a Windows checkout, install the locked app dependencies with `npm ci --prefix src/app`. Open a named fixture with:

```powershell
npm start --prefix src/app -- --fixture bug-fix-waiting
```

| Fixture | Starting screen data |
| --- | --- |
| `bug-fix-waiting` | Open “Fix the returns calculation.” A three-member crew has proposed a patch to `src/Returns.cs`. The first writer is waiting for the owner’s approval. Open **Changes** for the diff or **Show what will be sent** for the packet. |
| `analyst-debate-done` | Open the completed warehouse analysis. The Analyst, Skeptic and Editor have all run. Select the Editor’s conclusion to see its source excerpts. |
| `empty-profile` | The core is online with the built-in crew catalog and an empty run history. |
| `core-offline` | The shell opens without a core connection. The run list offers a retry. |
| `showcase` | The README captures. A mixed-model bug-fix crew waits on a write, an earlier analysis is Done, and one finished run stands for each ending: stopped at its round limit, stopped by its budget, stalled, failed and stopped by the owner. Open “Draft the key rotation runbook.” to see a Stopped run with its reason. |
| `mockup-v02` | The sample data of the v0.2 mockups, used by `--compare`. Anthropic and OpenRouter are added next to Ollama. The Bug fix crew has Lead, Researcher and Reviewer. “CSV import drops the first row” waits on a write to `Sales.cs` and `SalesChecks.cs`; “Vault key rotation docs” and “Flaky lease test” are Done. Not yet in the fixture: the Q3 churn brief and the running run, Codex as the Reviewer, and the mockups' spend figures. |

Each launch uses a fresh `rolecrew-ui-fixture-*` folder in the operating system’s temporary directory. The folder is removed after Electron exits. The core reads its crew library and journal from that folder. Scripted turns run through FakeRuntime, dispatch policy, SQLite and the usual IPC subscription. They use fictional data, a fixed starting time and repeatable event identifiers. The fixture runtime never dispatches to a provider. Pipe authentication and MCP session tokens still use fresh random values.

## Capture a change

```powershell
npm run test:screens --prefix src/app
```

To compare with the v0.2 targets, add `-- --compare`. It opens the `mockup-v02` fixture and captures each of the eight target screens at 1440×900 and writes `app | target` images to `artifacts/screens/compare/` (CI uploads them as the `screen-compare` artifact). They are for a person to read, not a pixel gate.

The v0.3 targets have a pixel gate. `npm run test:screens --prefix src/app -- --compare --set v0.3` checks every screen marked done in `docs/design/mockups/v0.3/screens.json`; see that folder's README.

```powershell
npm run test:screens --prefix src/app -- --compare
```

Playwright drives the installed Electron development binary at 1280×800 and 1920×1080 CSS pixels. It selects Workbench and Native and exercises the empty, waiting, completed and offline states. The tests check that each capture has the requested pixel dimensions. They clean up their temporary profiles after closing Electron. PNGs go under `artifacts/ui-screens/`. In a PR, link the **ui-screens** artifact from its Windows checks run and name the relevant files. Compare the arrangement and content with the matching mockup.

## Extend a fixture

1. Add the fixture name to the development launcher in `tests/desktop/start-fixture.cjs` and the development-only argument list in the Host. Define its preset, script and target state in `tests/desktop/UiFixture.cs`.
2. Use the core’s run and approval APIs to reach that state. Give new agents distinct script entries. Add a fixture step to FakeRuntime only when the existing steps cannot express the desired runtime event.
3. In `tests/desktop/screens.cjs`, open the relevant screen, wait for the visible result and capture it in both layouts and sizes. Add its starting state to the table above.

The development build opts in with `RoleCrewUiFixtures=true`. Windows packaging excludes the fixture source and launcher. The installer smoke test starts both shipped executables with the fixture switch and checks that they reject it before normal startup.
