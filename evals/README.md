# Local crew evaluations

Five coding tasks ask the crew to trace SQLite queries over small tables. Five analyst tasks ask for numerical summaries of business data. Each case in [tasks.json](tasks.json) contains its inputs and a hand-checked expected value. The engine sends only the question and inputs to the crew.

## Run from the repository root

Use the .NET 10 SDK. The first restore needs the project's NuGet dependencies.

```powershell
dotnet restore evals --locked-mode
dotnet run --project evals --no-restore -- --output offline-report.json
dotnet run --project evals --no-restore -- --ollama qwen2.5:1.5b --output live-report.json
```

The first run works offline after restore. The second needs the named model already installed in the Ollama service on localhost port 11434. Omit `--output FILE` to print JSON. The command exits 1 if any run fails to complete, and reports wrong answers from completed runs in the JSON.

Both modes create a fresh temporary RoleCrew profile per case, load a lead and reviewer as a round-robin huddle, approve each member's exact dispatch, and read the resulting SQLite journal. The reviewer receives the lead's reply in the shared thread. Each turn has two minutes to finish.

In deterministic mode, an in-process HTTP handler serves the Ollama adapter. Its lead executes the bundled read-only SQL in memory, recognizes common summary statistics, and uses an ordinary mean as its fallback. Its reviewer repeats the lead's answer. The handler emits word counts as synthetic token receipts. In live mode both speakers call the requested model and the adapter reads Ollama's usage receipts.

## Recorded baselines

| Run | Correct | Turns | Provider cost |
| --- | ---: | ---: | ---: |
| [Deterministic calculator](baseline.json) | 9 / 10 | 20 | $0 |
| [Local Ollama, qwen2.5:1.5b](baseline-ollama.json) | 3 / 10 | 20 | $0 |

The deterministic crew returned 24 for the trimmed mean. Removing the two extremes leaves 10, 12 and 14, whose mean is 12. CI reruns all ten huddles and compares their full results with the saved deterministic report.

The live sample used Ollama 0.40.18 and model manifest SHA-256 `65ec06548149b04c096a120e4a6da9d4017ea809c91734ea5631e89f96ddc57b`. Its reviewer corrected the lead's SQL grouping answer from 5 to 2. The reports retain both replies for each task. Live generation uses the adapter's normal model settings and can vary between runs.

## Scoring

A case passes when the run completes and the reviewer's complete reply is a single decimal number equal to the expected result. Turns count recorded agent turns, including failed ones. USD sums the recorded provider charges and excludes hardware and electricity. A missing or unpriced receipt yields `null` for the case and overall cost.

Failed answers receive a rule-based MAST category and an evidence sentence. These are observable grading rules for this dataset. A runtime interruption is recorded separately with its state and no MAST attribution. The category names follow Cemri et al. [Why Do Multi-Agent LLM Systems Fail?](https://papers.nips.cc/paper_files/paper/2025/hash/b1041e52d3be19f0a9bc491657488e4a-Abstract-Datasets_and_Benchmarks_Track.html)

| Observed failure | MAST category |
| --- | --- |
| The reviewer misses the single-number output requirement | System design issues |
| The lead gives the correct single number and the reviewer replaces it with a wrong one | Inter-agent misalignment |
| The reviewer submits another incorrect numeric answer | Task verification |
