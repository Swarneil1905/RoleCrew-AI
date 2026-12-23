using System.Text;
using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static readonly string Project = Path.Combine("tests", "RoleCrew.Tests.Golden");
    private const string Goal = "Explain the surprising refund.";
    private const string Run = "sales";
    private sealed class FixtureClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static async Task<int> Main(string[] args)
    {
        if (!(args is [] or ["--update-golden"])) throw new ArgumentException("Expected no arguments or --update-golden.");
        if (!File.Exists(Path.Combine(Project, "RoleCrew.Tests.Golden.csproj")))
            throw new InvalidOperationException("Run the golden test from the repository root.");
        await RejectionChecks();
        CheckUnifiedDiff();
        await CheckWriteEndings();
        await ReplyChecks();
        await ApprovedReviewChecks();
        LedgerChecks();
        LedgerCycleChecks(args is ["--update-golden"]);
        await LedgerRunChecks();
        await AgentLibraryChecks();
        await RepeatedBudgetChecks();
        await RaisedBudgetChecks();
        await CrewLibraryChecks();
        await TemplateInstructionChecks();
        CrewInspectorChecks();
        await WorkspaceToolChecks();
        await WriteProposalChecks();
        await HuddleChecks();
        await HuddleToolChecks();
        await KeepChangesChecks();
        await RunEngineChecks();
        await ArtifactChecks();
        await HandoffSecurityChecks();
        await AutonomyChecks();
        await AutonomyLaunchChecks();
        await InterruptEngineChecks();
        await OwnerInputChecks();
        await HostModelChecks();
        await ConnectionChecks();
        await ModelCatalogChecks();
        await MixedModelChecks();
        await OllamaPullChecks();
        await CrewMcpChecks();
        await PatchHistory.Verify();
        var files = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var scripts = new Dictionary<string, string> {
            ["lead"] = File.ReadAllText(Path.Combine(files, "lead.yaml")),
            ["analyst"] = File.ReadAllText(Path.Combine(files, "analyst.yaml"))
        };
        var actual = await RunScenario(scripts);
        var replay = await RunScenario(scripts);
        if (!actual.AsSpan().SequenceEqual(replay)) throw new Exception("Two isolated runs produced different journals.");
        await RunScenario(new(scripts) { ["analyst"] = "turns: [[{error: timeout}]]" }, Outcome.Failed);
        await RunScenario(scripts, Outcome.Cancelled);
        await RunScenario(scripts, Outcome.Expired);
        var path = Path.Combine(Project, "delegation.jsonl");
        if (args is ["--update-golden"])
        {
            File.WriteAllBytes(path, actual);
            Console.WriteLine("Updated " + path);
            return 0;
        }
        if (!File.Exists(path))
        {
            Console.Error.WriteLine("Missing golden transcript. Use --update-golden to create it explicitly.");
            return 1;
        }
        var expected = File.ReadAllBytes(path);
        if (!actual.AsSpan().SequenceEqual(expected))
        {
            var offset = 0;
            while (offset < Math.Min(expected.Length, actual.Length) && expected[offset] == actual[offset]) offset++;
            var line = 1 + actual.Take(offset).Count(b => b == 10);
            Console.Error.WriteLine($"Delegation journal differs at byte {offset}, line {line}. Review the change before running --update-golden.");
            return 1;
        }
        Console.WriteLine("PASS two independent SQLite journals match the committed delegation transcript byte for byte.");
        return 0;
    }

    private sealed class ObservedSession(IAgentSession session, Func<Task>? afterFirstEvent = null) : IAgentSession
    {
        internal List<string> Inputs { get; } = [];
        public async IAsyncEnumerable<RuntimeEvent> SendAsync(TurnInput input,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Inputs.Add(input.Text);
            bool first = true;
            await foreach (var item in session.SendAsync(input, ct))
            {
                yield return item;
                if (first && afterFirstEvent != null) await afterFirstEvent();
                first = false;
            }
        }
        public Task RespondAsync(string id, ApprovalDecision decision, CancellationToken ct) => session.RespondAsync(id, decision, ct);
        public Task CancelAsync(CancellationToken ct) => session.CancelAsync(ct);
        public ValueTask DisposeAsync() => session.DisposeAsync();
    }

    private enum Outcome { Completed, Failed, Cancelled, Expired }

    private static async Task<byte[]> RunScenario(Dictionary<string, string> scripts, Outcome outcome = Outcome.Completed)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-golden-");
        try
        {
            int id = 0;
            string NextId() => $"fixture-{++id:D3}";
            var clock = new FixtureClock();
            var database = Path.Combine(folder.FullName, "events.db");
            var store = new SqliteEventStore(database, clock, nextEventId: NextId);
            var runtime = new FakeRuntime(scripts, clock, NextId);
            await using var lead = new ObservedSession(await runtime.StartSessionAsync(new("lead"), default));
            var workerSession = await runtime.StartSessionAsync(new("analyst"), default);
            await using var worker = new ObservedSession(workerSession, outcome switch {
                Outcome.Cancelled => () => workerSession.CancelAsync(default),
                Outcome.Expired => () => { clock.Now = clock.Now.AddHours(1); return Task.CompletedTask; },
                _ => null
            });
            EventData OwnerEvent(string type, object payload) => new(NextId(), type, new("user","owner"),
                clock.GetUtcNow(), JsonSerializer.SerializeToElement(payload));
            store.Append(Run, 0, OwnerEvent("run.created", new { crewId="team", crewSnapshotHash="fixture", goal=Goal, workspace="sales" }),
                OwnerEvent("run.state_changed", new { from="planned", to="running", reason="owner started" }));
            var round = new DelegationRound(store, clock, NextId, new ArtifactStore(Path.Combine(folder.FullName, "artifacts"), store),
                new RoleCrew.Policy.DispatchPolicy(store), (preview, _) => Task.FromResult<string?>(preview.ConsentScope));
            try
            {
                await round.RunAsync(Run, Goal, new("lead", lead, "lead-preview"), new("analyst", worker, WorkerDestination), default);
            }
            catch (Exception error) when (outcome != Outcome.Completed && error is InvalidOperationException or OperationCanceledException)
            {
                store.Rebuild();
                var journal = store.Read(Run);
                var state = store.Snapshot(Run);
                var status = outcome switch { Outcome.Expired => "retryable", Outcome.Cancelled => "cancelled", _ => "failed" };
                if (lead.Inputs is not [Goal] || state.Turns.Count != 2 || state.Turns.Any(t => t.Status != status))
                    throw new Exception("Unexpected turn state after " + outcome);
                if (outcome == Outcome.Expired)
                {
                    if (state.State != "paused" || journal.Count(e => e.Data.Type == "turn.interrupted") != 2)
                        throw new Exception("Expired leases did not enter recovery.");
                }
                else
                {
                    var code = outcome == Outcome.Cancelled ? "run.cancelled" : "provider.unreachable";
                    if ((error is OperationCanceledException) != (outcome == Outcome.Cancelled) ||
                        !journal.Any(e => e.Data.Type == "error.recorded" && e.Data.Payload.GetProperty("code").GetString() == code) ||
                        journal.Single(e => e.Data.Type == "rolecrew.handoff.completed").Data.Payload.GetProperty("status").GetString() != status)
                        throw new Exception("Unexpected handoff outcome after " + outcome);
                }
                return [];
            }
            if (outcome != Outcome.Completed) throw new Exception("Expected " + outcome);
            if (worker.Inputs is not ["Explain the refund at Sales!D8."] ||
                lead.Inputs is not [Goal, "Sales!D8 records a refund of €42."])
                throw new Exception("The delegated task or the worker's actual answer did not reach its recipient.");
            store.Append(Run, store.LastSequence(Run), new EventData(NextId(), "run.state_changed", new("system", null),
                clock.GetUtcNow(), JsonSerializer.SerializeToElement(new { from = "running", to = "completed", reason = "round finished" })));
            var reopened = new SqliteEventStore(database, clock);
            await VerifyRunTrace(folder.FullName);
            var snapshot = reopened.Snapshot(Run);
            if (snapshot.State != "completed" || snapshot.Turns.Count != 3 || snapshot.Turns.Any(t => t.Status != "completed") ||
                snapshot.Thread.Count != 3 || snapshot.Thread.Any(m => !m.Complete))
                throw new Exception("The persisted turns and messages are incomplete.");
            using (var inspect = new RunService(folder.FullName, _ => throw new Exception("Replay reached a provider."),
                value => value.Replace("refund of €42", "[REDACTED]")))
            using (var stop = new CancellationTokenSource())
            {
                var host = new RoleCrew.Host.HostMethods(stop, new RoleCrew.Runtimes.Model.ProfileCredentials(folder.FullName), inspect);
                var transcript = await host.RunsExportAsync(new() { RunId = Run }, default);
                var replay = await host.RunsExportAsync(new() { RunId = Run, Replay = true }, default);
                var output = File.ReadAllText(transcript.ArtifactId);
                using var played = JsonDocument.Parse(File.ReadAllText(replay.ArtifactId));
                var turns = played.RootElement.GetProperty("turns");
                if (replay.ReplayedTurns != 3 || turns[0].GetProperty("simulatedTools")[0].GetProperty("name").GetString() != "delegate" ||
                    !turns[1].GetProperty("text").GetString()!.Contains("[REDACTED]") ||
                    !output.Contains("[REDACTED]") || output.Contains("consentScope") ||
                    played.RootElement.GetProperty("throughSeq").GetInt64() != snapshot.LastSeq || reopened.LastSequence(Run) != snapshot.LastSeq)
                    throw new Exception("Fake-agent delegation replay lost a turn or revealed newly registered credentials.");
            }
            // Preview ids and consent scopes are random by design; the journal keeps them as stable placeholders.
            var random = reopened.Read(Run).Where(e => e.Data.Type == "rolecrew.dispatch.previewed").SelectMany(e => new[] {
                e.Data.Payload.GetProperty("previewId").GetString()!, e.Data.Payload.GetProperty("consentScope").GetString()! }).ToArray();
            string Stable(string line) { for (var i = 0; i < random.Length; i++) line = line.Replace(random[i], (i % 2 == 0 ? "preview-" : "scope-") + (i / 2 + 1)); return line; }
            var lines = reopened.Read(Run).Select(e => Stable(JsonSerializer.Serialize(new {
                runId=e.RunId, seq=e.Seq, eventId=e.Data.EventId, type=e.Data.Type, version=e.Data.Version,
                actor=new { kind=e.Data.Actor.Kind, id=e.Data.Actor.Id }, at=e.Data.At.UtcDateTime,
                causationId=e.Data.CausationId, correlationId=e.Data.CorrelationId, payload=e.Data.Payload
            })));
            return Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n");
        }
        finally { folder.Delete(true); }
    }
}
