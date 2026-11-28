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

    private static async Task ExpectRefusalAsync(Func<Task> action, string message)
    {
        try { await action(); }
        catch (InvalidOperationException) { return; }
        catch (ArgumentException) { return; }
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

            // 6b. M1: an artifact stored before a secret was registered is refused at forward time, before any preview exists.
            var armed = false;
            var late = await DelegateOnce(Sub("late"), input, "x", (s, a) =>
            {
                var hash = a.Put(JsonDocument.Parse("{\"kind\":\"report\",\"summary\":\"has " + Marker + "\",\"findings\":[],"
                    + "\"trace\":{\"runId\":\"sales\",\"handoffId\":\"h0\",\"fromAgent\":\"lead\",\"toAgent\":\"analyst\",\"workerTurnId\":\"t0\",\"fromSeq\":1,\"toSeq\":2}}").RootElement);
                s.Append(Run, s.LastSequence(Run), new EventData("seed-event", "rolecrew.artifact.recorded", new("system", null),
                    DateTimeOffset.UnixEpoch, JsonSerializer.SerializeToElement(new { artifactId = "seed-artifact", kind = "report", blobHash = hash })));
                armed = true;
            }, redact: text => armed ? Redactor(text) : text);
            Expect(late.Error != null && late.Previews.Count == 0 && late.Worker.Inputs.Count == 0 &&
                !late.Store.Read(Run).Any(e => e.Data.Type == "rolecrew.dispatch.previewed"), "A late-registered secret in an attachment reached consent or the worker.");

            // 7. Production entry point: RunService.DelegateAsync with owner decisions through the Host approval RPCs.
            var profile = Sub("service");
            var seen = new List<string>();
            using var stop = new CancellationTokenSource();
            using var engine = new RunService(profile, selection =>
            {
                seen.Add(selection.Provider + "/" + selection.Model + "@" + selection.Endpoint);
                return new FakeRuntime(new Dictionary<string, string> { ["ollama:analyst"] = "turns: [[{text: \"D8 is a refund.\"}, {usage: {tokensIn: 8, tokensOut: 6}}]]" },
                    TimeProvider.System, () => Guid.NewGuid().ToString("N"));
            });
            var host = new HostMethods(stop, new ProfileCredentials(profile), engine);
            var raw = new SqliteEventStore(Path.Combine(profile, "events.db"));
            EventData Owner(string type, object payload) => new(Guid.NewGuid().ToString("N"), type, new("user", "owner"), DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload));
            (string Run, AttemptLease Lease, DispatchPreview Lead) MakeRun(string name, TimeSpan ttl)
            {
                raw.Append(name, 0, Owner("run.created", new { crewId = "ollama:lead", crewSnapshotHash = "x", goal = Goal, workspace = "sales" }));
                var lead = new RoleCrew.Policy.DispatchPolicy(raw).Prepare(new(name, "ollama:lead", "ollama:lead", "ollama", "lead",
                    "http://localhost:11434", Goal, 4096, 0, 0, new(0, 100000), new(0, 100000)));
                // The run's own dispatch, published and approved as RunService.Start does.
                raw.PublishDispatch(name, JsonSerializer.SerializeToElement(new { previewId = lead.PreviewId, agentId = "ollama:lead", provider = "ollama", model = "lead",
                    packetHash = lead.PacketHash, estTokensIn = lead.EstTokensIn, estTokensOut = lead.EstTokensOut, estUsd = "0", consent = "Review required",
                    rule = (string?)null, packet = Goal, endpoint = "http://localhost:11434", consentScope = lead.ConsentScope }),
                    JsonSerializer.SerializeToElement(new { approvalId = lead.PreviewId, previewId = lead.PreviewId, agentId = "ollama:lead", kind = "every_step",
                        detail = "Send the instruction to lead", files = Array.Empty<string>(), estUsd = "0", rule = "Review.", savableRuleId = "rule-" + name }), "planned");
                raw.ApproveDispatch(lead.PreviewId, lead.ConsentScope, JsonSerializer.SerializeToElement(new { savableRuleId = "rule-" + name }), null, false, null);
                return (name, raw.Acquire(name, "lead-turn", "ollama:lead", lead.PreviewId, ttl, AttemptEffect.ReadOnly), lead);
            }
            async Task<string> PendingId(string name)
            {
                for (var i = 0; i < 200; i++)
                {
                    var pending = (await host.ApprovalsListAsync(new() { RunId = name }, default)).Approvals;
                    if (pending.Count == 1) return pending[0].ApprovalId;
                    await Task.Delay(25);
                }
                throw new Exception("The handoff never asked the owner.");
            }
            Task Decide(string id, bool approve, string? scope) => host.ApprovalsDecideAsync(new() { ApprovalId = id,
                Decision = approve ? RoleCrew.Protocol.ApprovalDecision.Approve : RoleCrew.Protocol.ApprovalDecision.Reject, ConsentScope = scope }, default);
            string ScopeOf(string id) => engine.PreviewJson(id).GetProperty("consentScope").GetString()!;
            string StateOf(string name) => engine.Get(name).State;

            var main = MakeRun("svc-run", TimeSpan.FromMinutes(5));
            raw.AppendTurn(main.Lease, raw.LastSequence(main.Run), new EventData("runtime-delegate", "tool.started",
                new("agent", "ollama:lead"), DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(new {
                    turnId = main.Lease.TurnId, toolCallId = "provider-call-1", name = "delegate", argsDigest = "fixture"
                }), CausationId: main.Lease.LeaseId));
            var running = engine.DelegateAsync(main.Run, main.Lease, "ollama:analyst", "Explain D8.", [], "report", default);
            var approvalId = await PendingId(main.Run);
            var shownPacket = engine.PreviewJson(approvalId);
            Expect(shownPacket.GetProperty("previewId").GetString() == approvalId && shownPacket.GetProperty("packet").GetString() == "Explain D8." &&
                shownPacket.GetProperty("model").GetString() == "analyst" && shownPacket.GetProperty("provider").GetString() == "ollama",
                "The Host preview does not show the worker packet and destination.");
            // M2: a decision naming some other preview (the lead's own) is refused and does not consume the pending slot.
            await ExpectRefusalAsync(() => Decide(main.Lead.PreviewId, true, main.Lead.ConsentScope), "A decision for another preview was accepted.");
            Expect(!running.IsCompleted && seen.Count == 0 && StateOf(main.Run) == "awaiting_approval", "A wrong id consumed the handoff slot.");
            await Decide(approvalId, true, shownPacket.GetProperty("consentScope").GetString());
            await ExpectRefusalAsync(() => Decide(approvalId, true, shownPacket.GetProperty("consentScope").GetString()), "A second decision was accepted.");
            var result = await running;
            var trace = engine.InspectSpans(main.Run, default);
            Expect(trace.Single(s => s.Name == "handoff").ParentSpanId == trace.Single(s => s.Name == "execute_tool").SpanId,
                "A runtime tool call with its own ID lost its delegated handoff.");
            Expect(result.Reply == "D8 is a refund." && result.ArtifactId.Length > 0 && seen is ["ollama/analyst@http://localhost:11434"],
                "RunService delegation did not use the approved destination or return the reply.");
            // The local worker reports tokens but no dollar amount. Its approved rates were zero.
            // Across a reopen, the run should have room for all but its lead reservation and those 14 tokens.
            var reopened = new RoleCrew.Policy.DispatchPolicy(new SqliteEventStore(Path.Combine(profile, "events.db")));
            var available = main.Lead.Request.RunBudget.MaxTokens - main.Lead.EstTokensIn - main.Lead.EstTokensOut - 14;
            var probe = main.Lead.Request with { CrewId = "receipt-check", Packet = "", MaxOutputTokens = checked((int)(available - 64)) };
            var over = reopened.Prepare(probe with { MaxOutputTokens = probe.MaxOutputTokens + 1 });
            ExpectRefusal<InvalidOperationException>(() => reopened.Authorize(over.PreviewId, over.ConsentScope), "Worker usage was undercharged.");
            var exact = reopened.Prepare(probe);
            reopened.Authorize(exact.PreviewId, exact.ConsentScope);
            var recorded = raw.Read(main.Run).Single(e => e.Data.Type == "rolecrew.artifact.recorded").Data.Payload;
            Expect(recorded.GetProperty("artifactId").GetString() == result.ArtifactId &&
                (await host.InspectorBlobAsync(new() { Hash = recorded.GetProperty("blobHash").GetString()! }, default)).Content.Contains("D8 is a refund."),
                "The delegated artifact is not readable through inspector.blob.");
            // L4: the run's own preview, not the handoff packet, drives resume.
            Expect(engine.PreviewJson(main.Run).GetProperty("previewId").GetString() == main.Lead.PreviewId, "Preview(run) returned a handoff packet.");
            await engine.PauseAsync(main.Run);
            engine.Resume(main.Run);
            Expect(raw.Read(main.Run).Last(e => e.Data.Type == "rolecrew.dispatch.previewed").Data.Payload.GetProperty("packet").GetString() == Goal,
                "Resume republished a handoff packet as the run's dispatch.");

            // M2: reject, cancellation and an answer for the wrong scope each settle the approval and run; the packet never launches.
            foreach (var how in new[] { "reject", "cancel", "scope" })
            {
                var r = MakeRun("svc-" + how, TimeSpan.FromMinutes(5));
                using var cancel = new CancellationTokenSource();
                var before = seen.Count;
                var attempt = engine.DelegateAsync(r.Run, r.Lease, "ollama:analyst", "Explain D9.", [], "report", cancel.Token);
                var id = await PendingId(r.Run);
                var scope = ScopeOf(id);
                if (how == "reject") await Decide(id, false, null);
                else if (how == "cancel") cancel.Cancel();
                else await Decide(id, true, "wrong-" + scope);
                try { await attempt; throw new Exception("The handoff survived " + how); }
                catch (Exception error) when (error is InvalidOperationException or OperationCanceledException) { }
                Expect(StateOf(r.Run) == "cancelled" && (await host.ApprovalsListAsync(new() { RunId = r.Run }, default)).Approvals.Count == 0,
                    "The run or its approval was left unsettled after " + how);
                await ExpectRefusalAsync(() => Decide(id, true, scope), "A late approval was accepted after " + how);
                Expect(seen.Count == before && !raw.Read(r.Run).Any(e => e.Data.Type == "turn.started" && e.Data.Payload.GetProperty("turnId").GetString() != "lead-turn"),
                    "A refused packet was dispatched after " + how);
            }

            // L3: the lead's attempt expired while the owner decided; nothing is reserved or sent.
            var shortLived = MakeRun("svc-expired", TimeSpan.FromMilliseconds(600));
            var expiring = engine.DelegateAsync(shortLived.Run, shortLived.Lease, "ollama:analyst", "Explain D10.", [], "report", default);
            var expiringId = await PendingId(shortLived.Run);
            await Task.Delay(900);
            await Decide(expiringId, true, ScopeOf(expiringId));
            try { await expiring; throw new Exception("An expired lease sent a packet."); } catch (InvalidOperationException) { }
            Expect(StateOf(shortLived.Run) == "cancelled" && seen.Count == 1, "An expired attempt left the run unsettled or started a worker.");
            // Nothing was reserved: the packet is still unauthorized in the ledger (reserving it now would fail if it had been).
            new RoleCrew.Policy.DispatchPolicy(raw).Authorize(expiringId, ScopeOf(expiringId));

            // L5: worker model names are validated.
            foreach (var bad in new[] { "ollama:bad model", "ollama:x@evil", "ollama:", "ollama:a\nb", "ollama:" + new string('a', 200) })
            {
                var again = MakeRun("svc-bad-" + Math.Abs(bad.GetHashCode()), TimeSpan.FromMinutes(5));
                await ExpectRefusalAsync(() => engine.DelegateAsync(again.Run, again.Lease, bad, "t", [], "report", default),
                    "Accepted worker " + bad);
            }

            // L7: the hash pattern is anchored, and stale temporary files are removed.
            var pathStore = new SqliteEventStore(Path.Combine(Sub("pattern"), "events.db"));
            var patternArtifacts = new ArtifactStore(Path.Combine(Sub("pattern"), "artifacts"), pathStore);
            var stale = Path.Combine(Sub("pattern"), "artifacts");
            Directory.CreateDirectory(stale);
            var staleFile = Path.Combine(stale, new string('b', 64) + ".cafe.tmp");
            File.WriteAllText(staleFile, "partial");
            File.SetLastWriteTimeUtc(staleFile, DateTime.UtcNow.AddHours(-3));
            var kept = patternArtifacts.Put(JsonDocument.Parse("""{"kind":"report","summary":"s","findings":[],"trace":{"runId":"r","handoffId":"h","fromAgent":"a","toAgent":"b","workerTurnId":"t","fromSeq":1,"toSeq":2}}""").RootElement);
            ExpectRefusal<ArtifactIntegrityException>(() => patternArtifacts.Read(kept + "\n"), "A trailing newline passed the hash pattern.");
            Expect(!File.Exists(staleFile), "A stale temporary file was kept.");
            Console.WriteLine("PASS handoff packet consent, decoded credential screening, artifact integrity and RunService.DelegateAsync");
        }
        finally { folder.Delete(true); }
    }
}
