using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using RoleCrew.CrewMcp;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Fake;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task CrewMcpChecks()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            const string script = "turns: [[{text: working}, {delayMs: 20000}, {text: done}]]";
            using var engine = new RunService(folder, _ => new FakeRuntime(new Dictionary<string, string> { ["assistant"] = script },
                TimeProvider.System, () => Guid.NewGuid().ToString("N")));
            var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
            async Task<(string Run, string Token)> Live(string goal)
            {
                var run = engine.Start("ollama:crew", "repo", goal, 200000).RunId;
                var preview = engine.Preview(run);
                engine.Approve(preview.PreviewId, preview.ConsentScope);
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                while (engine.CrewToken(run) == null) await Task.Delay(10, limit.Token);
                return (run, engine.CrewToken(run)!);
            }
            var a = await Live("first");
            var b = await Live("second");
            if (a.Token == b.Token) throw new Exception("Two runs share a crew token.");

            static string Call(string tool, object args, int id = 1) => JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method = "tools/call",
                @params = new { name = tool, arguments = args } });
            async Task<JsonElement> Send(string token, string line) =>
                JsonDocument.Parse((await engine.Crew.HandleAsync(token, line, default))!).RootElement.Clone();
            static bool Failed(JsonElement r) => r.TryGetProperty("error", out _) || r.GetProperty("result").GetProperty("isError").GetBoolean();

            var names = (await Send(a.Token, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}"))
                .GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Order().ToArray();
            if (!names.SequenceEqual(["ask_human", "delegate", "post_message", "request_review", "update_ledger"]))
                throw new Exception("Wrong crew tool set.");

            // Authority: unknown token, and a valid token naming a different run, both write nothing.
            // The fake turn streams text concurrently, so count only what the tools write.
            int Tooled(string run) => store.Read(run).Count(e => e.Data.Type is "message.user_posted" or "rolecrew.ledger.updated" && e.Data.Actor.Kind == "agent");
            var before = (Tooled(a.Run), Tooled(b.Run));
            if (!Failed(await Send("forged", Call("post_message", new { text = "x" }))) ||
                !Failed(await Send(a.Token, Call("post_message", new { runId = b.Run, text = "x" }))) ||
                !Failed(await Send(b.Token, Call("update_ledger", new { runId = a.Run, section = "facts", op = "append", value = "x" }))) ||
                (Tooled(a.Run), Tooled(b.Run)) != before)
                throw new Exception("A call crossed runs.");

            if (Failed(await Send(a.Token, Call("post_message", new { to = new[] { "analyst" }, text = "hello" }))) ||
                Failed(await Send(a.Token, Call("update_ledger", new { section = "facts", op = "append", value = "fact one" }))))
                throw new Exception("Valid tool call failed.");
            if (!Failed(await Send(a.Token, Call("update_ledger", new { section = "nope", op = "append", value = "x" }))))
                throw new Exception("Bad ledger section accepted.");
            var one = store.Snapshot(a.Run);
            if (!one.Thread.Any(m => m.Text == "hello") || one.Ledger.Single().Value != "fact one" ||
                store.Snapshot(b.Run).Ledger.Count != 0 || store.Snapshot(b.Run).Thread.Any(m => m.Text == "hello"))
                throw new Exception("Tool events landed in the wrong run.");

            // ask_human waits for the owner's decision on a real approval.
            var ask = Send(a.Token, Call("ask_human", new { question = "Ship it?" }, 2));
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (engine.PendingApprovals(a.Run).Count == 0) await Task.Delay(10, wait.Token);
            var row = engine.PendingApprovals(a.Run)[0];
            if (!row.GetProperty("detail").GetString()!.Contains("Ship it?") || ask.IsCompleted)
                throw new Exception("Question did not wait for the owner.");
            engine.Decide(row.GetProperty("approvalId").GetString()!, "approve", "Yes, ship", null, null);
            var answer = (await ask.WaitAsync(TimeSpan.FromSeconds(10))).GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
            if (!answer.Contains("Yes, ship") || !answer.Contains("approve")) throw new Exception("Owner answer not returned.");

            // delegate forwards to the configured path with the bound run and agent; unset is refused.
            if (!Failed(await Send(a.Token, Call("delegate", new { agentId = "analyst", task = "t" })))) throw new Exception("Delegate ran unconfigured.");
            CrewScope? seen = null;
            engine.Delegation = (scope, agent, task, _) => { seen = scope; return Task.FromResult(agent + ":" + task); };
            var forwarded = await Send(b.Token, Call("delegate", new { agentId = "analyst", task = "t" }));
            if (Failed(forwarded) || seen?.RunId != b.Run || seen.AgentId != "assistant") throw new Exception("Delegate was not forwarded in scope.");

            // The shim transport requires a live token on its first line.
            var pipeName = "rolecrew-test-" + Guid.NewGuid().ToString("N");
            using var serve = new CancellationTokenSource();
            _ = CrewMcpPipe.ServeAsync(engine.Crew, pipeName, serve.Token, TimeSpan.FromMilliseconds(500)).ContinueWith(_ => { });
            async Task<string?> OverPipe(string token, string line)
            {
                using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await client.ConnectAsync(5000);
                using var reader = new StreamReader(client, new UTF8Encoding(false));
                var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                try
                {
                    await writer.WriteLineAsync(token);
                    await writer.WriteLineAsync(line);
                    return await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (IOException) { return null; } // the core hung up on a forged token
            }
            if (await OverPipe(a.Token, Call("post_message", new { text = "via pipe" })) is not { } ok || !ok.Contains("Posted"))
                throw new Exception("Pipe call failed.");
            if (await OverPipe("forged", Call("post_message", new { text = "x" })) != null) throw new Exception("Pipe accepted a forged token.");
            // Unexpected failures (here a delegation path that throws) answer -32603 without internals, and the connection lives on.
            engine.Delegation = (_, _, _, _) => throw new IOException("C:/secret/path " + a.Token);
            using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await client.ConnectAsync(5000);
                using var reader = new StreamReader(client, new UTF8Encoding(false));
                var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                await writer.WriteLineAsync(a.Token);
                await writer.WriteLineAsync(Call("delegate", new { agentId = "analyst", task = "t" }));
                var failure = JsonDocument.Parse((await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))!).RootElement;
                var text = failure.GetProperty("error").GetProperty("message").GetString()!;
                if (failure.GetProperty("error").GetProperty("code").GetInt32() != -32603 || text.Contains("secret") || text.Contains(a.Token))
                    throw new Exception("Unexpected failure leaked or used the wrong code.");
                await writer.WriteLineAsync(Call("post_message", new { text = "still here" }));
                if (!(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))!.Contains("Posted")) throw new Exception("Connection died after a failure.");
            }

            // Pipe hardening: oversized token, silent client, and a vanished client cancelling its pending call.
            if (await OverPipe(new string('x', 500), Call("post_message", new { text = "x" })) != null) throw new Exception("Oversized token line accepted.");
            using (var silent = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await silent.ConnectAsync(5000);
                using var reader = new StreamReader(silent, new UTF8Encoding(false));
                if (await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) != null) throw new Exception("Silent client was answered.");
            }
            var cancelled = new TaskCompletionSource();
            engine.Delegation = async (_, _, _, ct) =>
            {
                try { await Task.Delay(Timeout.Infinite, ct); } catch (OperationCanceledException) { cancelled.SetResult(); throw; }
                return "";
            };
            using (var gone = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await gone.ConnectAsync(5000);
                var writer = new StreamWriter(gone, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                await writer.WriteLineAsync(a.Token);
                await writer.WriteLineAsync(Call("delegate", new { agentId = "analyst", task = "t" }));
                await Task.Delay(200);
            }
            await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // A relaunched turn replaces the run's token; the old turn's revoke cannot kill the new one.
            var first = engine.Crew.Issue(new(a.Run, "assistant", "t1", "l1"));
            var second = engine.Crew.Issue(new(a.Run, "assistant", "t2", "l2"));
            engine.Crew.Revoke(first);
            if (engine.Crew.IsValid(first) || !engine.Crew.IsValid(second)) throw new Exception("Overlapping turns share authority.");
            engine.Crew.Revoke(second);
            serve.Cancel();

            await engine.StopAsync(a.Run);
            await engine.StopAsync(b.Run);
            if (engine.CrewToken(a.Run) != null || !Failed(await Send(a.Token, Call("post_message", new { text = "late" }))))
                throw new Exception("Token survived its turn.");
            Console.WriteLine("PASS crew MCP tools are bound to their run, write wire events, and reject other runs");
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }
}
