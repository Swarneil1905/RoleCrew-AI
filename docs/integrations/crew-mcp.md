# Crew tools

For a live model run, select a saved crew in the Workbench, choose its local Ollama model, and review the first dispatch packet. The lead can post a message, update the ledger, delegate to a configured worker, request a review, or ask the owner a question. The Workbench shows the worker packet for approval before sending it.

To check the CLI transport, run the built host from its output directory:

```powershell
.\RoleCrew.Core.exe --check-crew-mcp
```

The preflight uses a disposable run lease and the shipped standard-input/output relay to discover the five crew tools. It makes no model requests. A CLI client starts the relay with `--crew-mcp` when the host supplies a turn-scoped pipe and token.

The Codex adapter has a subprocess fixture for read-only thread configuration, local model selection, and relay arguments. Workbench refuses a `codex-local:` lead because the host cannot yet authorize and account for each model request made inside that CLI. Live crew inference uses the host-managed Ollama runtime.
