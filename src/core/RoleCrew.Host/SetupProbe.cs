using System.Diagnostics;
using System.Text.Json;
using RoleCrew.Protocol;

namespace RoleCrew.Host;

/// <summary>Reports what is installed on this computer. Only fixed arguments are ever run; nothing from the owner or a model reaches a command line.</summary>
public static class SetupProbe
{
    private sealed record Tool(string Name, string Exe, string[] SignInProbe, string Fix);
    private static readonly Tool[] Clis = [
        new Tool("Claude Code", "claude", ["auth", "status"], "Install Claude Code, then run 'claude' once to sign in."),
        new Tool("Codex", "codex", ["login", "status"], "Install the Codex CLI, then run 'codex login'."),
        new Tool("Gemini CLI", "gemini", [], "Install the Gemini CLI, then run 'gemini' once to sign in.")];

    public static async Task<SetupChecks> RunAsync(string ollamaEndpoint, HttpClient http, CancellationToken ct)
    {
        var rows = new List<SetupCheck> { await Ollama(ollamaEndpoint, http, ct), await CheckCli("Git", "git", [], "Install Git for Windows from git-scm.com.", ct) };
        foreach (var cli in Clis) rows.Add(await CheckCli(cli.Name, cli.Exe, cli.SignInProbe, cli.Fix, ct));
        return new() { Checks = rows };
    }

    private static async Task<SetupCheck> Ollama(string endpoint, HttpClient http, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var response = await http.GetAsync(endpoint.TrimEnd('/') + "/api/version", timeout.Token);
            response.EnsureSuccessStatusCode();
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
            var version = body.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
            return new() { Name = "Ollama", Available = true, Detail = "Version " + (version ?? "unknown"), Status = SetupStatus.Found, Fix = "" };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
        {
            return new() { Name = "Ollama", Available = false, Detail = "Not running at " + endpoint, Status = SetupStatus.Missing,
                Fix = "Install Ollama from ollama.com and start it, then check again." };
        }
    }

    private static async Task<SetupCheck> CheckCli(string name, string exe, string[] signIn, string fix, CancellationToken ct)
    {
        var path = Find(exe);
        if (path == null) return new() { Name = name, Available = false, Detail = "Not found on PATH", Status = SetupStatus.Missing, Fix = fix };
        var version = await Run(path, ["--version"], ct);
        var detail = version.Output.Split('\n', 2)[0].Trim();
        if (signIn.Length != 0 && (await Run(path, signIn, ct)).ExitCode != 0)
            return new() { Name = name, Available = true, Detail = detail, Status = SetupStatus.NeedsSignIn, Fix = fix };
        return new() { Name = name, Available = true, Detail = detail.Length == 0 ? "Found" : detail, Status = SetupStatus.Found, Fix = "" };
    }

    internal static string? Find(string exe, string? pathVariable = null, string? pathExt = null)
    {
        var extensions = (pathExt ?? Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var folder in (pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var extension in extensions)
            {
                try { var candidate = Path.Combine(folder.Trim('"'), exe + extension); if (File.Exists(candidate)) return candidate; }
                catch (ArgumentException) { }
            }
        return null;
    }

    private static async Task<(int ExitCode, string Output)> Run(string path, string[] args, CancellationToken ct)
    {
        var start = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var process = Process.Start(start);
        if (process == null) return (-1, "");
        process.StandardInput.Close();
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await output);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            return (-1, "");
        }
    }
}
