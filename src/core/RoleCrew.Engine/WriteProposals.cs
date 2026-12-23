using System.Text.Json;
using RoleCrew.Domain;
using RoleCrew.EventStore;
using RoleCrew.Policy;
using RoleCrew.Runtimes;
using RoleCrew.Workspaces;

namespace RoleCrew.Engine;

// A writer proposes a whole file. The owner reviews the diff, and an approved change is one commit on the writer's own branch.
public sealed partial class RunService
{
    private readonly Dictionary<string, WorkspaceManager> managers = new();
    private readonly Dictionary<(string Run, string Agent), WriterWorkspace> writers = new();
    private readonly SemaphoreSlim writerGate = new(1, 1);

    private bool IsWriter(string run, string agent)
    {
        var created = store.RunCreated(run);
        bool Writes(JsonElement member) => member.GetProperty("agentId").GetString() == agent &&
            member.TryGetProperty("writes", out var flag) && flag.ValueKind == JsonValueKind.True;
        return created.TryGetProperty("lead", out var lead) && lead.ValueKind == JsonValueKind.Object && Writes(lead) ||
            created.TryGetProperty("workers", out var workers) && workers.ValueKind == JsonValueKind.Array && workers.EnumerateArray().Any(Writes);
    }

    private async Task<(WorkspaceManager Manager, WriterWorkspace Space)> WriterFor(AttemptLease lease, string agent, CancellationToken ct)
    {
        await writerGate.WaitAsync(ct);
        try
        {
            if (!managers.TryGetValue(lease.RunId, out var manager))
                managers[lease.RunId] = manager = new(Repository(lease.RunId), Path.Combine(worktreeRoot, lease.RunId));
            if (writers.TryGetValue((lease.RunId, agent), out var known)) return (manager, known);
            var branch = $"rolecrew/{lease.RunId}/{agent}";
            var space = await manager.CreateWriterAsync(agent, branch, ct);
            writers[(lease.RunId, agent)] = space;
            lock (gate) WriteTurn(lease, "rolecrew.workspace.lease_granted", new { agentId = agent, branch, worktreePath = space.RootPath }, agent);
            return (manager, space);
        }
        finally { writerGate.Release(); }
    }

    private async Task<ToolResult> ProposeWriteAsync(AttemptLease lease, DispatchPreview preview, JsonElement args, CancellationToken ct)
    {
        var agent = preview.Request.AgentId;
        if (!IsWriter(lease.RunId, agent)) throw new FormatException("This agent cannot write. Ask the writer to make the change.");
        string Text(string key) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String && value.GetString() is { } text ? text : throw new FormatException($"Give a {key}.");
        string path = Text("path"), content = Text("content");
        if (content.Length > 256 * 1024) throw new FormatException("Propose files under 256 KB.");
        var (manager, space) = await WriterFor(lease, agent, ct);
        string? before;
        try { before = await manager.ReadWriterFileAsync(space, path, ct); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        { throw new FormatException(e is ArgumentException ? "Use a literal path relative to the workspace root, with forward slashes." : e.Message); }
        if (before != null && LineEndings.Normalize(before) == LineEndings.Normalize(content))
            throw new FormatException("This file already has that content.");
        var (patch, added, removed) = UnifiedDiff.Make(before ?? "", content);
        if (added == 0 && removed == 0) throw new FormatException("This change only touches line endings or the final newline, which the diff cannot show. Propose a change to the text.");
        var proposal = lease.TurnId + "/" + nextId();
        void Record(string state) { lock (gate) WriteTurn(lease, "rolecrew.workspace.diff_updated", new { proposalId = proposal, state,
            files = new[] { new { path, added, removed, patch } }, added, removed }, agent); }
        Record("proposed");
        var answer = await AskAsync(lease, preview, GateStep.Write, "write", $"Write {path}", [path], gated: false, ct, proposal);
        if (answer.Decision != ApprovalDecision.Approve)
        {
            Record("rejected");
            var feedback = string.IsNullOrWhiteSpace(answer.Note)
                ? "The owner declined this change. Do not retry it unless asked."
                : $"The owner declined this change and wrote the following note.\n\n{answer.Note}\n\nFollow that direction. You may propose a revised change.";
            return new(feedback, EndBatch: true);
        }
        string commit;
        try { commit = await manager.ApplyWriteAsync(space, path, content, $"{agent}: update {path}", ValueTuple.Create(before), ct); }
        catch (InvalidOperationException e) { Record("failed"); throw new FormatException(e.Message); }
        Record("applied");
        return new($"Applied and committed on {space.Branch} ({commit[..8]}).");
    }

    // Removes each writer's worktree. The branch with its commits stays for the owner to merge.
    private void ReleaseWriters()
    {
        foreach (var ((run, _), space) in writers.ToArray())
            try { managers[run].RemoveWriterAsync(space).GetAwaiter().GetResult(); } catch (Exception) { /* a dirty worktree stays for the owner */ }
        writers.Clear();
    }
}
