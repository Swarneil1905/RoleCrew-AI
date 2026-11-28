using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    private static async Task DebateCompletion()
    {
        await CheckWritingPreset("bug-fix", "patch-author", "patch-reviewer");
        await CheckWritingPreset("writer-critic", "draft-writer", "draft-critic");
        const string id = "analyst-debate";
        var folder = Directory.CreateTempSubdirectory("rolecrew-debate-").FullName;
        var crews = new CrewLibrary(folder, folder);
        // All preset roles inherit this model. Make each try to end the discussion, even without a substantive reply.
        using var provider = new HuddleOllama("Huddle complete", true, false, null);
        RunService Engine() => new(folder, m => new ModelRuntime(new(m.Provider, m.Model, m.Endpoint, m.MaxOutputTokens),
            _ => throw new Exception("Local debate requested a key."), provider));
        var runs = Engine();
        try
        {
            var run = runs.Start("ollama:local-lead", "repo", "Review the figures.", null, 0, crews, id).RunId;
            var journal = new SqliteEventStore(Path.Combine(folder, "events.db"));
            foreach (var speaker in new[] { "debate-analyst", "debate-skeptic", "debate-editor" })
            {
                var preview = runs.Preview(run);
                if (runs.Get(run).State != "awaiting_approval" || preview.Request.AgentId != speaker ||
                    runs.PendingApprovals(run).Single().GetProperty("approvalId").GetString() != preview.PreviewId)
                    throw new Exception($"The debate must wait for {speaker}'s dispatch approval.");
                var instruction = speaker == "debate-editor" ? "If the goal is met" : "leave the final reply to debate-editor";
                if (!preview.Request.Packet.Contains(instruction))
                    throw new Exception($"The approved packet gave {speaker} the wrong completion instructions.");
                runs.Approve(preview.PreviewId, preview.ConsentScope);
                await runs.WaitAsync(run).WaitAsync(TimeSpan.FromSeconds(10));
                if (provider.Calls.Last().Packet != preview.Request.Packet) throw new Exception("The debate dispatched a different instruction.");
                if (speaker == "debate-analyst")
                {
                    var yaml = crews.Get(id, default).Yaml;
                    crews.Save(id, yaml.Replace("completionAgent: debate-editor", "completionAgent: debate-skeptic"), default);
                    runs.Dispose();
                    journal.RecoverAfterTakingOwnership();
                    runs = Engine();
                }
            }
            if (runs.Get(run).State != "completed" || provider.Calls.Count != 3 ||
                journal.Read(run).Last().Data.Payload.GetProperty("reason").GetString() != "debate-editor marked the huddle complete.")
                throw new Exception("The shipped editor must finish after both earlier roles.");
        }
        finally { runs.Dispose(); Directory.Delete(folder, true); }
    }

    private static async Task CheckWritingPreset(string id, string author, string reviewer)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-template-").FullName;
        try
        {
            var crews = new CrewLibrary(folder, folder);
            const string draft = "Draft for independent review.";
            using var provider = new HuddleOllama(draft + "\nHuddle complete", true, false, null);
            using var runs = new RunService(folder, m => new ModelRuntime(new(m.Provider, m.Model, m.Endpoint, m.MaxOutputTokens),
                _ => throw new Exception("Local template requested a key."), provider));
            var run = runs.Start("ollama:local-lead", "repo", "Review this sample.", null, 0, crews, id).RunId;
            foreach (var member in new[] { author, reviewer })
            {
                var preview = runs.Preview(run);
                if (preview.Request.AgentId != member || (member == reviewer && !preview.Request.Packet.Contains(draft)))
                    throw new Exception($"{id} lost the approved author-to-reviewer handoff.");
                runs.Approve(preview.PreviewId, preview.ConsentScope);
                await runs.WaitAsync(run).WaitAsync(TimeSpan.FromSeconds(10));
            }
            if (runs.Get(run).State != "completed" || provider.Calls.Count != 2)
                throw new Exception($"{id} did not finish its two approved turns.");
        }
        finally { Directory.Delete(folder, true); }
    }
}
