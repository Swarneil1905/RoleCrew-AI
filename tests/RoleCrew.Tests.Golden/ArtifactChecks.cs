using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.Domain;
using RoleCrew.EventStore;
using RoleCrew.Policy;
using RoleCrew.Host;
using RoleCrew.Runtimes.Model;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private sealed record Delegated(SqliteEventStore Store, ArtifactStore Artifacts, ObservedSession Worker, Exception? Error,
        List<DispatchPreview> Previews, DispatchPolicy Policy);

    private static readonly DispatchRequest WorkerDestination = new(Run, "team", "analyst", "fixture-provider", "fixture-model",
        "http://fixture.invalid:1", "", 4096, 0, 0, new(0, 100000), new(0, 100000));

    private static string Quoted(string text) => JsonSerializer.Serialize(text);

    private static async Task<Delegated> DelegateOnce(string folder, string args, string workerReply,
        Action<SqliteEventStore, ArtifactStore>? seed = null, Func<SqliteEventStore, ArtifactStore>? artifactsFor = null,
        Func<DispatchPreview, string?>? owner = null, Func<string, string>? redact = null, Action? afterSeed = null)
    {
        int id = 0;
        string NextId() => $"art-{++id:D3}";
        var clock = new FixtureClock();
        var store = new SqliteEventStore(Path.Combine(folder, "events.db"), clock, nextEventId: NextId, redact: redact);
        var artifacts = artifactsFor?.Invoke(store) ?? new ArtifactStore(Path.Combine(folder, "artifacts"), store);
        var scripts = new Dictionary<string, string> {
            ["lead"] = "turns: [[{tool: {name: delegate, args: " + Quoted(args) + "}}], [{text: Done}]]",
            ["analyst"] = "turns: [[{text: " + Quoted(workerReply) + "}]]" };
        var runtime = new FakeRuntime(scripts, clock, NextId);
        await using var lead = new ObservedSession(await runtime.StartSessionAsync(new("lead"), default));
        var worker = new ObservedSession(await runtime.StartSessionAsync(new("analyst"), default));
        EventData Owner(string type, object payload) => new(NextId(), type, new("user", "owner"), clock.GetUtcNow(), JsonSerializer.SerializeToElement(payload));
        store.Append(Run, 0, Owner("run.created", new { crewId = "team", crewSnapshotHash = "fixture", goal = Goal, workspace = "sales" }),
            Owner("run.state_changed", new { from = "planned", to = "running", reason = "owner started" }));
        seed?.Invoke(store, artifacts);
        var policy = new DispatchPolicy(store);
        var previews = new List<DispatchPreview>();
        Task<string?> Consent(DispatchPreview preview, CancellationToken ct)
        {
            previews.Add(preview);
            // The owner sees exactly this journaled packet and its pending approval before answering.
            var shown = store.Read(Run).Last(e => e.Data.Type == "rolecrew.dispatch.previewed").Data.Payload;
            Expect(shown.GetProperty("packet").GetString() == preview.Request.Packet && shown.GetProperty("model").GetString() == "fixture-model" &&
                shown.GetProperty("provider").GetString() == "fixture-provider" && shown.GetProperty("endpoint").GetString() == "http://fixture.invalid:1" &&
                shown.GetProperty("agentId").GetString() == "analyst" && shown.GetProperty("packetHash").GetString() == preview.PacketHash,
                "The consent preview does not show the exact packet and destination.");
            Expect(store.PendingApprovals(Run).Any(a => a.GetProperty("approvalId").GetString() == preview.PreviewId), "No pending approval for the handoff packet.");
            afterSeed?.Invoke();
            return Task.FromResult(owner == null ? preview.ConsentScope : owner(preview));
        }
        var round = new DelegationRound(store, clock, NextId, artifacts, policy, Consent);
        try
        {
            await round.RunAsync(Run, Goal, new("lead", lead, "lead-preview"), new("analyst", worker, WorkerDestination), default);
            return new(store, artifacts, worker, null, previews, policy);
        }
        catch (InvalidOperationException error) { return new(store, artifacts, worker, error, previews, policy); }
    }

    private static void SeedArtifact(SqliteEventStore store, ArtifactStore artifacts)
    {
        var hash = artifacts.Put(JsonDocument.Parse("""
            {"kind":"report","summary":"Seeded earlier finding.","findings":[],
             "trace":{"runId":"sales","handoffId":"h0","fromAgent":"lead","toAgent":"analyst","workerTurnId":"t0","fromSeq":1,"toSeq":2}}
            """).RootElement);
        store.Append(Run, store.LastSequence(Run), new EventData("seed-event", "rolecrew.artifact.recorded", new("system", null),
            DateTimeOffset.UnixEpoch, JsonSerializer.SerializeToElement(new { artifactId = "seed-artifact", kind = "report", blobHash = hash })));
    }

    private static void Expect(bool ok, string message) { if (!ok) throw new Exception(message); }

    private static async Task ArtifactChecks()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-artifacts-");
        try
        {
            string Sub(string name) => Directory.CreateDirectory(Path.Combine(folder.FullName, name)).FullName;
            const string trace = """{"runId":"sales","handoffId":"h","fromAgent":"a","toAgent":"b","workerTurnId":"t","fromSeq":1,"toSeq":2}""";
            var good = new[] {
                $$"""{"kind":"plan","goal":"g","steps":[{"title":"s","detail":"d"}],"trace":{{trace}}}""",
                $$"""{"kind":"report","summary":"s","findings":["f"],"trace":{{trace}}}""",
                $$"""{"kind":"diff","files":[{"path":"a.cs","patch":"@@"}],"trace":{{trace}}}""",
                $$"""{"kind":"review","verdict":"approve","summary":"s","findings":[{"severity":"info","message":"m","path":null}],"trace":{{trace}}}""" };
            var bad = new[] {
                $$"""{"kind":"plan","goal":"g","steps":[],"trace":{{trace}}}""",
                $$"""{"kind":"review","verdict":"maybe","summary":"s","findings":[],"trace":{{trace}}}""",
                $$"""{"kind":"diff","files":[{"path":"a.cs","patch":"@@"}],"extra":1,"trace":{{trace}}}""",
                $$"""{"kind":"note","trace":{{trace}}}""",
                """{"kind":"report","summary":"s","findings":[]}""",
                """{"kind":"report","summary":"s","findings":[],"trace":{"runId":"sales","handoffId":"h","fromAgent":"a","toAgent":"b","workerTurnId":"t","fromSeq":5,"toSeq":2}}""" };
            foreach (var item in good) ArtifactStore.Validate(JsonDocument.Parse(item).RootElement);
            foreach (var item in bad)
            {
                try { ArtifactStore.Validate(JsonDocument.Parse(item).RootElement); throw new Exception("Accepted invalid artifact: " + item); }
                catch (InvalidOperationException) { }
            }

            // Default Report wraps the worker's actual reply and links the handoff to its trace range.
            var report = await DelegateOnce(Sub("report"), """{"agentId":"analyst","task":"Explain D8.","inputs":[]}""", "D8 is a refund.");
            Expect(report.Error == null, "Report delegation failed: " + report.Error);
            var events = report.Store.Read(Run);
            var recorded = events.Single(e => e.Data.Type == "rolecrew.artifact.recorded");
            var started = events.Single(e => e.Data.Type == "rolecrew.handoff.started");
            var completed = events.Single(e => e.Data.Type == "rolecrew.handoff.completed");
            var payload = recorded.Data.Payload;
            Expect(payload.GetProperty("kind").GetString() == "report" && recorded.Seq < completed.Seq, "Artifact was not recorded before the handoff completed.");
            Expect(completed.Data.Payload.GetProperty("artifactId").GetString() == payload.GetProperty("artifactId").GetString(), "Handoff does not name its artifact.");
            var body = JsonDocument.Parse(report.Artifacts.Read(payload.GetProperty("blobHash").GetString()!)).RootElement;
            ArtifactStore.Validate(body);
            Expect(body.GetProperty("summary").GetString() == "D8 is a refund.", "Report lost the worker answer.");
            var link = body.GetProperty("trace");
            var workerEnd = events.Single(e => e.Data.Type == "turn.completed" && e.Data.Payload.GetProperty("turnId").GetString() == "worker-" + started.Data.Payload.GetProperty("handoffId").GetString());
            Expect(link.GetProperty("handoffId").GetString() == started.Data.Payload.GetProperty("handoffId").GetString() &&
                link.GetProperty("fromSeq").GetInt64() == started.Seq && link.GetProperty("toSeq").GetInt64() == workerEnd.Seq &&
                link.GetProperty("workerTurnId").GetString() == "worker-" + started.Data.Payload.GetProperty("handoffId").GetString() && link.GetProperty("runId").GetString() == Run,
                "Artifact trace does not span handoff start to the worker's last event.");

            // Typed kinds require a conforming JSON reply.
            var plan = await DelegateOnce(Sub("plan"), """{"agentId":"analyst","task":"Plan it.","inputs":[],"artifact":"plan"}""",
                """{"goal":"Ship","steps":[{"title":"Write tests","detail":"first"}]}""");
            Expect(plan.Error == null && JsonDocument.Parse(plan.Artifacts.Read(plan.Store.Read(Run).Single(e => e.Data.Type == "rolecrew.artifact.recorded")
                .Data.Payload.GetProperty("blobHash").GetString()!)).RootElement.GetProperty("steps").GetArrayLength() == 1, "Plan artifact missing: " + plan.Error);
            var review = await DelegateOnce(Sub("review"), """{"agentId":"analyst","task":"Review it.","inputs":[],"artifact":"review"}""", "Looks fine to me.");
            Expect(review.Error != null, "Prose was accepted as a Review.");
            var rejected = review.Store.Read(Run);
            var failedHandoff = rejected.Single(e => e.Data.Type == "rolecrew.handoff.completed").Data.Payload;
            Expect(!rejected.Any(e => e.Data.Type == "rolecrew.artifact.recorded") &&
                failedHandoff.GetProperty("status").GetString() == "failed" && failedHandoff.GetProperty("artifactId").ValueKind == JsonValueKind.Null,
                "An invalid artifact must fail the handoff without recording it.");
            var unknownKind = await DelegateOnce(Sub("kind"), """{"agentId":"analyst","task":"x","inputs":[],"artifact":"memo"}""", "x");
            Expect(unknownKind.Error != null && unknownKind.Worker.Inputs.Count == 0, "Unknown artifact kind reached the worker.");

            // Inputs are artifact ids from this run; their content reaches the worker.
            var unknownInput = await DelegateOnce(Sub("noinput"), """{"agentId":"analyst","task":"Use it.","inputs":["ghost"]}""", "x");
            Expect(unknownInput.Error != null && unknownInput.Worker.Inputs.Count == 0, "An unknown input artifact reached the worker.");
            var withInput = await DelegateOnce(Sub("input"), """{"agentId":"analyst","task":"Use it.","inputs":["seed-artifact"]}""", "Used.", SeedArtifact);
            Expect(withInput.Error == null && withInput.Worker.Inputs is [var sent] && sent.StartsWith("Use it.") && sent.Contains("Seeded earlier finding."),
                "The input artifact did not reach the worker: " + withInput.Error);

            // Production host path: RunService profile folder, the Host RPC, and the same SQLite file.
            var profile = Sub("host");
            using var stop = new CancellationTokenSource();
            string? protectedText = null;
            using var engine = new RunService(profile, _ => throw new InvalidOperationException("No dispatch expected."),
                text => protectedText == null ? text : text.Replace(protectedText, "[REDACTED]", StringComparison.Ordinal));
            var host = new HostMethods(stop, new ProfileCredentials(profile), engine);
            var hosted = await DelegateOnce(profile, """{"agentId":"analyst","task":"Explain D8.","inputs":[]}""", "D8 is a refund.", artifactsFor: _ => engine.Artifacts);
            var hash = hosted.Store.Read(Run).Single(e => e.Data.Type == "rolecrew.artifact.recorded").Data.Payload.GetProperty("blobHash").GetString()!;
            var blob = await host.InspectorBlobAsync(new() { Hash = hash }, default);
            Expect(JsonDocument.Parse(blob.Content).RootElement.GetProperty("trace").GetProperty("runId").GetString() == Run, "inspector.blob did not return the artifact.");
            protectedText = "D8 is a refund.";
            try { await host.InspectorBlobAsync(new() { Hash = hash }, default); throw new Exception("Inspector returned content protected since the artifact was written."); }
            catch (InvalidOperationException) { }
            foreach (var wrong in new[] { "..\\events.db", "../x", new string('0', 64), "" })
            {
                try { await host.InspectorBlobAsync(new() { Hash = wrong }, default); throw new Exception("inspector.blob accepted " + wrong); }
                catch (InvalidOperationException) { }
            }
            var secret = "sk-proj-" + new string('Z', 32);
            try { engine.Artifacts.Put(JsonDocument.Parse(good[1].Replace("\"s\"", "\"" + secret + "\"")).RootElement); throw new Exception("Stored a credential."); }
            catch (InvalidOperationException) { }
            Console.WriteLine("PASS delegate artifacts validate, record, link to the handoff trace, and read back through Host inspector.blob");
        }
        finally { folder.Delete(true); }
    }
}
