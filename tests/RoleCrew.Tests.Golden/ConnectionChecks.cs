using System.Diagnostics;
using System.Net;
using System.Text;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Host;
using RoleCrew.Protocol;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;
internal static partial class Program
{
    private sealed class ModelListFixture(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Authorization;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
    private sealed class OfflineFixture : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => throw new HttpRequestException("offline");
    }
    private static void RefusesAppend(Action work)
    {
        try { work(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("The store accepted an event on the wrong stream.");
    }
    private static async Task ExpectThrows<T>(Func<Task> work, string message) where T : Exception
    {
        try { await work(); }
        catch (T) { return; }
        throw new Exception(message);
    }
    private static void Git(string folder, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in new[] { "-c", "user.name=t", "-c", "user.email=t@example.com" }.Concat(args)) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Expect(process.ExitCode == 0, "git " + args[0] + " failed");
    }

    private static async Task ConnectionChecks()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Path.Combine(Path.GetTempPath(), "rolecrew-conn-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var key = "sk-proj-" + new string('K', 32);
        var credentials = new ProfileCredentials(folder);
        try
        {
            using var stop = new CancellationTokenSource();
            using var engine = new RunService(folder, _ => throw new InvalidOperationException(), credentials.Scrub);
            var profile = new ProfileConnections(folder, credentials.Scrub);
            ConnectionService Service(HttpMessageHandler handler) => new(profile, credentials, handler);
            HostMethods Host(HttpMessageHandler handler) => new(stop, credentials, engine) { Connections = Service(handler) };

            var host = Host(new ModelListFixture(HttpStatusCode.OK, "{}"));
            var first = (await host.ConnectionsListAsync(new(), default)).Connections;
            Expect(first.Count == 1 && first[0].ConnectionId == "ollama" && first[0].Endpoint == "http://localhost:11434" && !first[0].CredentialStored,
                "a new profile lists one local Ollama connection");
            Expect((await host.ConnectionsListAsync(new(), default)).Connections.Count == 1, "seeding happens once");
            Expect((await host.RunsListAsync(new(), default)).Runs.Count == 0, "the profile stream is not a run");

            var added = await host.ConnectionsAddAsync(new() { Provider = "openai", Endpoint = "", Label = "" }, default);
            Expect(added.ConnectionId == "openai" && added.Endpoint == "https://api.openai.com/v1" && !added.CredentialStored, "adding a provider uses its default endpoint");
            await ExpectThrows<InvalidOperationException>(() => host.ConnectionsAddAsync(new() { Provider = "openai", Endpoint = "", Label = "" }, default), "duplicate provider accepted");
            await ExpectThrows<ArgumentException>(() => host.ConnectionsAddAsync(new() { Provider = "nope", Endpoint = "", Label = "" }, default), "unknown provider accepted");
            await ExpectThrows<ArgumentException>(() => host.ConnectionsAddAsync(new() { Provider = "deepseek", Endpoint = "http://api.example.com", Label = "" }, default), "plain HTTP cloud endpoint accepted");

            var noKey = await host.ConnectionsTestAsync(new() { ConnectionId = "openai" }, default);
            Expect(!noKey.Reachable && noKey.Code == "provider.auth" && noKey.Message == "OpenAI needs a key. Add it in Models.", "missing key names the fix");

            await host.ConnectionsSetKeyAsync(new() { ConnectionId = "openai", Key = key }, default);
            var rejected = Host(new ModelListFixture(HttpStatusCode.Unauthorized, "{}"));
            var bad = await rejected.ConnectionsTestAsync(new() { ConnectionId = "openai" }, default);
            Expect(!bad.Reachable && bad.Code == "provider.auth" && bad.Message == "OpenAI rejected the key. Replace it in Models.", "bad key reports provider.auth with the fix");

            var good = new ModelListFixture(HttpStatusCode.OK, """{"data":[{"id":"a"},{"id":"b"},{"id":"c"}]}""");
            var ok = await Host(good).ConnectionsTestAsync(new() { ConnectionId = "openai" }, default);
            Expect(ok.Reachable && ok.ModelCount == 3 && ok.Code == null && good.Authorization == "Bearer " + key, "a good key lists models");
            var local = await Host(new ModelListFixture(HttpStatusCode.OK, """{"models":[{"name":"llama"}]}""")).ConnectionsTestAsync(new() { ConnectionId = "ollama" }, default);
            Expect(local.Reachable && local.ModelCount == 1, "Ollama counts tags");
            var offline = await Host(new OfflineFixture()).ConnectionsTestAsync(new() { ConnectionId = "ollama" }, default);
            Expect(!offline.Reachable && offline.Code == "provider.unreachable" && offline.Message.Contains("Start Ollama"), "an offline Ollama names the fix");
            await ExpectThrows<KeyNotFoundException>(() => host.ConnectionsTestAsync(new() { ConnectionId = "ghost" }, default), "unknown connection tested");
            Expect((await host.ConnectionsListAsync(new(), default)).Connections.Single(c => c.ConnectionId == "openai").CredentialStored, "stored key is reported without its value");
            var listed = (await host.ConnectionsListAsync(new(), default)).Connections.Single(c => c.ConnectionId == "openai");
            Expect(listed.CredentialChangedAt is { Length: > 10 } && listed.CredentialChangedAt.EndsWith('Z'), "the key change time is reported");
            Expect((await host.ConnectionsListAsync(new(), default)).Connections.Single(c => c.ConnectionId == "ollama").CredentialChangedAt == null, "no key, no change time");
            await ExpectThrows<KeyNotFoundException>(() => host.ConnectionsSetKeyAsync(new() { ConnectionId = "ghost", Key = key }, default), "key for an unknown connection");

            var store = new SqliteEventStore(Path.Combine(folder, "events.db"));
            var types = store.Read("profile").Select(e => e.Data.Type).ToArray();
            Expect(types.Contains("connection.added") && types.Contains("connection.tested") && !types.Contains("connection.removed"), "connection changes are events");
            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var bytes = new byte[stream.Length]; stream.ReadExactly(bytes);
                    Expect(!Encoding.UTF8.GetString(bytes).Contains(key), "profile files never contain the provider key");
                }
            Expect(!System.Text.Json.JsonSerializer.Serialize(await host.ConnectionsListAsync(new(), default)).Contains(key), "results never contain the key");

            await host.ConnectionsRemoveAsync(new() { ConnectionId = "openai" }, default);
            Expect(credentials.Read("openai") == null, "removing a connection deletes its stored key");
            Expect((await host.ConnectionsListAsync(new(), default)).Connections.Select(c => c.ConnectionId).SequenceEqual(["ollama"]), "removed connection is gone");
            await ExpectThrows<KeyNotFoundException>(() => host.ConnectionsRemoveAsync(new() { ConnectionId = "openai" }, default), "removed twice");
            store.Rebuild();
            Expect(store.Connections().Select(c => c.ConnectionId).SequenceEqual(["ollama"]) && store.Read("profile").Any(e => e.Data.Type == "connection.removed"),
                "the projection rebuilds from events and history is kept");
            RefusesAppend(() => store.Append("profile", store.LastSequence("profile"), Ev("x", "turn.started", new { })));
            RefusesAppend(() => store.Append("sales", 0, Ev("y", "connection.added", new { connectionId = "z", provider = "ollama", endpoint = "e", label = "l" })));

            var none = await host.SystemLastChecksAsync(new(), default);
            Expect(none.Checks.Count == 0 && none.CheckedAt == null, "before any check there is no last result");
            var fresh = await host.SystemChecksAsync(new(), default);
            var checks = fresh.Checks;
            var last = await host.SystemLastChecksAsync(new(), default);
            Expect(fresh.CheckedAt != null && last.CheckedAt == fresh.CheckedAt && last.Checks.Count == checks.Count, "the last check result is kept with its time");
            Expect(checks.Select(c => c.Name).SequenceEqual(["Ollama", "Git", "Claude Code", "Codex", "Gemini CLI"]), "system checks list every tool");
            Expect(checks.All(c => (c.Status == SetupStatus.Found) == (c.Fix.Length == 0) && c.Available == (c.Status != SetupStatus.Missing)), "found rows have no fix and others name one");

            await WorkspaceChecks(host, folder);
            Console.WriteLine("PASS connections, setup checks and workspaces: contract, redaction, events and rebuild");
        }
        finally
        {
            credentials.Delete("openai");
            // Git marks object files read-only; clear that before deleting.
            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                try { File.SetAttributes(file, FileAttributes.Normal); } catch (IOException) { }
            try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static EventData Ev(string id, string type, object payload) =>
        new(id, type, new("user", "owner"), DateTimeOffset.UnixEpoch.AddYears(56), System.Text.Json.JsonSerializer.SerializeToElement(payload));

    private static async Task WorkspaceChecks(HostMethods host, string root)
    {
        var repo = Path.Combine(root, "repo");
        Directory.CreateDirectory(repo);
        Git(repo, "init", "-b", "main");
        File.WriteAllText(Path.Combine(repo, "a.txt"), "one\n");
        Git(repo, "add", "a.txt"); Git(repo, "commit", "-m", "start");
        File.WriteAllText(Path.Combine(repo, "a.txt"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(repo, "b.txt"), "new\n");
        var opened = await host.WorkspacesOpenAsync(new() { Path = repo }, default);
        Expect(opened.Branch == "main" && opened.Path == repo, "a repository reports its branch");
        Expect(opened.Files.Single(f => f.Path == "a.txt") is { Added: 1, Removed: 0 } && opened.Files.Any(f => f.Path == "b.txt"), "dirty files are listed with counts");
        Expect((await host.WorkspacesOpenAsync(new() { Path = repo }, default)).WorkspaceId == opened.WorkspaceId, "reopening gives the same id");
        Expect((await host.WorkspacesStatusAsync(new() { WorkspaceId = opened.WorkspaceId }, default)).Files.Count == 2, "status reads the current state");
        var plain = Path.Combine(root, "plain"); Directory.CreateDirectory(plain);
        var folderOnly = await host.WorkspacesOpenAsync(new() { Path = plain }, default);
        Expect(folderOnly.Branch == null && folderOnly.Files.Count == 0, "a plain folder has no branch");
        // QA-09: New run says at once whether the folder is a repository, and offers one a level down.
        Expect(opened.IsRepository == true && folderOnly.IsRepository == false && folderOnly.NestedRepository == null, "a plain folder is reported as one");
        var wrapper = await host.WorkspacesOpenAsync(new() { Path = root }, default);
        Expect(wrapper.IsRepository == false && wrapper.NestedRepository == repo, "a repository one level down is offered");
        await ExpectThrows<DirectoryNotFoundException>(() => host.WorkspacesOpenAsync(new() { Path = Path.Combine(root, "missing") }, default), "missing folder accepted");
        await ExpectThrows<ArgumentException>(() => host.WorkspacesOpenAsync(new() { Path = "relative" }, default), "relative path accepted");
        await ExpectThrows<KeyNotFoundException>(() => host.WorkspacesStatusAsync(new() { WorkspaceId = "ws-unknown" }, default), "unknown workspace");
    }
}
