using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Host;
using RoleCrew.Runtimes.Fake;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

// Consent for the exact worker packet, credential screening of decoded values, and artifact integrity.
internal static partial class Program
{
    private const string Marker = "SYN&THETIC-VAULT-9f3a"; // Synthetic. The ampersand is escaped when serialized.
    private static string Redactor(string text) => text.Replace(Marker, "[REDACTED]", StringComparison.Ordinal);

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void ExpectRefusal<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception(message);
    }

    private static async Task HandoffSecurityChecks()
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-handoff-");
        try
        {
            string Sub(string name) => Directory.CreateDirectory(Path.Combine(folder.FullName, name)).FullName;
            const string input = """{"agentId":"analyst","task":"Use it.","inputs":["seed-artifact"]}""";

            // 1. The authorized bytes are the final packet: task plus expanded attachment, bound by hash.
            var dir = Sub("packet");
            string? blobPath = null;
            var first = await DelegateOnce(dir, input, "Used.", SeedArtifact, owner: null,
                afterSeed: () => File.AppendAllText(blobPath ??= Directory.GetFiles(Path.Combine(dir, "artifacts")).Single(), " tampered after approval"));
            Expect(first.Error == null && first.Previews.Count == 1, "Approved handoff failed: " + first.Error);
            var preview = first.Previews[0];
            Expect(first.Worker.Inputs is [var delivered] && delivered == preview.Request.Packet && Sha(delivered) == preview.PacketHash &&
                delivered.StartsWith("Use it.") && delivered.Contains("Seeded earlier finding."),
                "The worker did not receive exactly the approved packet.");
            Expect(first.Store.Read(Run).Any(e => e.Data.Type == "rolecrew.approval.decided" &&
                e.Data.Payload.GetProperty("approvalId").GetString() == preview.PreviewId && e.Data.Actor.Kind == "user"),
                "The owner decision for the packet was not journaled.");

            // 2. A changed attachment makes a different packet, hash and scope; the old consent cannot authorize it.
            var second = await DelegateOnce(Sub("changed"), input, "Used.", (s, a) =>
            {
                var hash = a.Put(JsonDocument.Parse("""
                    {"kind":"report","summary":"A different finding.","findings":[],
                     "trace":{"runId":"sales","handoffId":"h0","fromAgent":"lead","toAgent":"analyst","workerTurnId":"t0","fromSeq":1,"toSeq":2}}
                    """).RootElement);
                s.Append(Run, s.LastSequence(Run), new EventData("seed-event", "rolecrew.artifact.recorded", new("system", null),
                    DateTimeOffset.UnixEpoch, JsonSerializer.SerializeToElement(new { artifactId = "seed-artifact", kind = "report", blobHash = hash })));
            });
            var changed = second.Previews.Single();
            Expect(changed.PacketHash != preview.PacketHash && changed.ConsentScope != preview.ConsentScope, "A changed attachment kept its consent.");
            ExpectRefusal<InvalidOperationException>(() => second.Policy.Authorize(changed.PreviewId, preview.ConsentScope), "Old consent authorized a new packet.");

            // 3. A consent answer for some other preview or scope, or a rejection, sends nothing.
            var wrong = await DelegateOnce(Sub("wrongscope"), input, "x", SeedArtifact, owner: p => preview.ConsentScope);
            Expect(wrong.Error != null && wrong.Worker.Inputs.Count == 0, "A stale consent scope dispatched the packet.");
            var rejected = await DelegateOnce(Sub("rejected"), input, "x", SeedArtifact, owner: _ => null);
            Expect(rejected.Error != null && rejected.Worker.Inputs.Count == 0, "A rejected packet was sent.");

            // 4. Tampered and truncated blobs are refused before they can be forwarded.
            var tamperDir = Sub("tamper");
            var tampered = await DelegateOnce(tamperDir, input, "x", (s, a) =>
            {
                SeedArtifact(s, a);
                File.AppendAllText(Directory.GetFiles(Path.Combine(tamperDir, "artifacts")).Single(), " ");
            });
            Expect(tampered.Error != null && tampered.Worker.Inputs.Count == 0 && tampered.Previews.Count == 0, "A tampered attachment reached consent or the worker.");
            var truncDir = Sub("truncate");
            var truncated = await DelegateOnce(truncDir, input, "x", (s, a) =>
            {
                SeedArtifact(s, a);
                var file = Directory.GetFiles(Path.Combine(truncDir, "artifacts")).Single();
                File.WriteAllBytes(file, File.ReadAllBytes(file)[..20]);
            });
            Expect(truncated.Error != null && truncated.Worker.Inputs.Count == 0 && truncated.Previews.Count == 0, "A truncated attachment reached consent or the worker.");
            var store = new SqliteEventStore(Path.Combine(Sub("integrity"), "events.db"));
            var artifacts = new ArtifactStore(Path.Combine(Sub("integrity"), "artifacts"), store);
            var hash = artifacts.Put(JsonDocument.Parse(
                """{"kind":"report","summary":"s","findings":[],"trace":{"runId":"r","handoffId":"h","fromAgent":"a","toAgent":"b","workerTurnId":"t","fromSeq":1,"toSeq":2}}""").RootElement);
            Expect(artifacts.Put(JsonDocument.Parse(artifacts.Read(hash)).RootElement) == hash, "Equal content must keep its hash.");
            var path = Path.Combine(Sub("integrity"), "artifacts", hash + ".json");
            var good = File.ReadAllBytes(path);
            File.WriteAllBytes(path, good[..(good.Length / 2)]);
            ExpectRefusal<ArtifactIntegrityException>(() => artifacts.Read(hash), "A truncated file was returned.");
            File.WriteAllBytes(path, good.Select(b => b == (byte)'s' ? (byte)'t' : b).ToArray());
            ExpectRefusal<ArtifactIntegrityException>(() => artifacts.Read(hash), "A modified file was returned.");
            artifacts.Put(JsonDocument.Parse(Encoding.UTF8.GetString(good)).RootElement); // Replacing a corrupt file repairs it.
            Expect(artifacts.Read(hash) == Encoding.UTF8.GetString(good), "A corrupt target was not repaired.");
            File.WriteAllBytes(Path.Combine(Sub("integrity"), "artifacts", new string('a', 64) + ".json"), good);
            ExpectRefusal<ArtifactIntegrityException>(() => artifacts.Read(new string('a', 64)), "A file under the wrong hash was returned.");
            Expect(Directory.GetFiles(Path.Combine(Sub("integrity"), "artifacts"), "*.tmp").Length == 0, "A temporary file was left behind.");

            // 5. Credential screening sees decoded values and property names, not their escaped JSON text.
            var screened = new ArtifactStore(Path.Combine(Sub("screen"), "artifacts"),
                new SqliteEventStore(Path.Combine(Sub("screen"), "events.db"), redact: Redactor));
            const string head = """{"kind":"report","trace":{"runId":"r","handoffId":"h","fromAgent":"a","toAgent":"b","workerTurnId":"t","fromSeq":1,"toSeq":2},""";
            foreach (var body in new[] {
                """ "summary":"x @@u0053YN@@u0026THETIC-VAULT-9f3a y","findings":[]} """,
                """ "summary":"s","findings":["@@u0053YN@@u0026THETIC-VAULT-9f3a"]} """,
                """ "summary":"s","findings":[],"n":{"@@u0053YN@@u0026THETIC-VAULT-9f3a":1}} """ })
            {
                var text = (head + body.Trim()).Replace("@@", "\\");
                Expect(!text.Contains(Marker), "The synthetic marker must appear only escaped in the test input.");
                ExpectRefusal<InvalidOperationException>(() => screened.Put(JsonDocument.Parse(text).RootElement), "A hidden credential was stored: " + body);
            }
            Expect(!Directory.Exists(Path.Combine(Sub("screen"), "artifacts")) || Directory.GetFiles(Path.Combine(Sub("screen"), "artifacts")).Length == 0,
                "A refused artifact left a file.");

            // 6. Duplicate artifact ids in the journal do not break delegation (first record wins).
            var dup = await DelegateOnce(Sub("dup"), input, "ok", (s, a) =>
            {
                SeedArtifact(s, a);
                var again = s.Read(Run).Last(e => e.Data.Type == "rolecrew.artifact.recorded").Data;
                s.Append(Run, s.LastSequence(Run), again with { EventId = "seed-event-2" });
            });
            Expect(dup.Error == null && dup.Worker.Inputs.Count == 1, "Duplicate artifact ids broke delegation: " + dup.Error);

            // 7. Production entry point: RunService.DelegateAsync with owner decisions through the Host approval RPCs.
            var profile = Sub("service");
            var seen = new List<string>();
            using var stop = new CancellationTokenSource();
            using var engine = new RunService(profile, selection =>
            {
                seen.Add(selection.Provider + "/" + selection.Model + "@" + selection.Endpoint);
                return new FakeRuntime(new Dictionary<string, string> { ["ollama:analyst"] = "turns: [[{text: \"D8 is a refund.\"}]]" },
                    TimeProvider.System, () => Guid.NewGuid().ToString("N"));
            });
            var host = new HostMethods(stop, new ProfileCredentials(profile), engine);
            var raw = new SqliteEventStore(Path.Combine(profile, "events.db"));
            EventData Owner(string type, object payload) => new(Guid.NewGuid().ToString("N"), type, new("user", "owner"), DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload));
            var run = "svc-run";
            raw.Append(run, 0, Owner("run.created", new { crewId = "ollama:lead", crewSnapshotHash = "x", goal = Goal, workspace = "sales" }),
                Owner("run.state_changed", new { from = "planned", to = "running", reason = "owner started" }));
            var leadPreview = new RoleCrew.Policy.DispatchPolicy(raw).Prepare(new(run, "ollama:lead", "ollama:lead", "ollama", "lead",
                "http://localhost:11434", Goal, 4096, 0, 0, new(0, 100000), new(0, 100000)));
            var lease = raw.Acquire(run, "lead-turn", "ollama:lead", leadPreview.PreviewId, TimeSpan.FromMinutes(5), AttemptEffect.ReadOnly);
            async Task<string> OwnerDecides()
            {
                for (var i = 0; i < 200; i++)
                {
                    var pending = (await host.ApprovalsListAsync(new() { RunId = run }, default)).Approvals;
                    if (pending.Count == 1) return pending[0].ApprovalId;
                    await Task.Delay(25);
                }
                throw new Exception("The handoff never asked the owner.");
            }
            var running = engine.DelegateAsync(run, lease, "ollama:analyst", "Explain D8.", [], "report", default);
            var approvalId = await OwnerDecides();
            var shownPacket = engine.PreviewJson(run);
            Expect(shownPacket.GetProperty("previewId").GetString() == approvalId && shownPacket.GetProperty("packet").GetString() == "Explain D8." &&
                shownPacket.GetProperty("model").GetString() == "analyst" && shownPacket.GetProperty("provider").GetString() == "ollama",
                "The Host preview does not show the worker packet and destination.");
            await host.ApprovalsDecideAsync(new() { ApprovalId = approvalId, Decision = RoleCrew.Protocol.ApprovalDecision.Approve,
                ConsentScope = shownPacket.GetProperty("consentScope").GetString() }, default);
            var result = await running;
            Expect(result.Reply == "D8 is a refund." && result.ArtifactId.Length > 0 && seen is ["ollama/analyst@http://localhost:11434"],
                "RunService delegation did not use the approved destination or return the reply.");
            var recorded = raw.Read(run).Single(e => e.Data.Type == "rolecrew.artifact.recorded").Data.Payload;
            Expect(recorded.GetProperty("artifactId").GetString() == result.ArtifactId &&
                (await host.InspectorBlobAsync(new() { Hash = recorded.GetProperty("blobHash").GetString()! }, default)).Content.Contains("D8 is a refund."),
                "The delegated artifact is not readable through inspector.blob.");
            // A second delegation answered with the first consent scope is refused and sends nothing.
            var stale = engine.DelegateAsync(run, lease, "ollama:analyst", "Explain D9.", [], "report", default);
            var secondId = await OwnerDecides();
            await host.ApprovalsDecideAsync(new() { ApprovalId = secondId, Decision = RoleCrew.Protocol.ApprovalDecision.Approve,
                ConsentScope = shownPacket.GetProperty("consentScope").GetString() }, default);
            try { await stale; throw new Exception("A stale consent scope authorized a new handoff."); }
            catch (InvalidOperationException) { }
            Expect(seen.Count == 1, "A refused handoff started a worker session.");
            Console.WriteLine("PASS handoff packet consent, decoded credential screening, artifact integrity and RunService.DelegateAsync");
        }
        finally { folder.Delete(true); }
    }
}
