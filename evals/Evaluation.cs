using System.Text.Json;
using RoleCrew.Engine;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Model;

namespace RoleCrew.Evals;

public sealed record Report(string Mode, string Model, int Passed, int Total, int Turns, decimal? CostUsd, TaskResult[] Results);

public static class Evaluation
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static async Task<Report> RunAsync(string? ollamaModel)
    {
        using var resource = typeof(Evaluation).Assembly.GetManifestResourceStream("tasks.json")!;
        var tasks = JsonSerializer.Deserialize<EvalCase[]>(resource, Json)!;
        var model = ollamaModel ?? "offline-calculator";
        var results = new List<TaskResult>();
        foreach (var task in tasks)
            results.Add(await RunTaskAsync(task, model, ollamaModel == null));
        return new(ollamaModel == null ? "deterministic" : "live-ollama", model, results.Count(r => r.Success),
            results.Count, results.Sum(r => r.Turns), results.All(r => r.CostUsd.HasValue) ? results.Sum(r => r.CostUsd) : null, results.ToArray());
    }

    private static async Task<TaskResult> RunTaskAsync(EvalCase task, string model, bool offline)
    {
        var folder = Directory.CreateTempSubdirectory("rolecrew-eval-");
        try
        {
            var agents = new AgentLibrary(folder.FullName, folder.FullName);
            var crews = new CrewLibrary(folder.FullName, folder.FullName);
            foreach (var id in new[] { "lead", "reviewer" })
                agents.Save(id, $"---\nname: {id}\ndescription: Evaluation member\nmodel: inherit\n---\nSolve the task.", default);
            crews.Save("eval", """
                name: eval
                mode: huddle
                speakerSelection: round-robin
                main:
                  agent: lead
                  instructions: Solve the task and give your numeric answer.
                  access: write
                subagents:
                  - agent: reviewer
                    instructions: Check the lead's answer. Return only the final number.
                    access: read
                """, default);
            var goal = task.Goal();
            using var runs = new RunService(folder.FullName, selection => new ModelRuntime(
                new(selection.Provider, selection.Model, selection.Endpoint, selection.MaxOutputTokens),
                _ => throw new InvalidOperationException("Local evaluations have no credentials."),
                offline ? new OfflineProvider(task.Kind, task.Prompt, task.Samples, goal) : null));
            var run = runs.Start("ollama:" + model, Path.Combine(folder.FullName, "no-repository"), goal, 100_000, 0, crews, "eval").RunId;
            foreach (var speaker in new[] { "lead", "reviewer" })
            {
                if (runs.Get(run).State != "awaiting_approval") break;
                var preview = runs.Preview(run);
                if (preview.Request.AgentId != speaker) throw new InvalidOperationException("Unexpected evaluation speaker.");
                runs.Approve(preview.PreviewId, preview.ConsentScope);
                try { await runs.WaitAsync(run).WaitAsync(TimeSpan.FromMinutes(2)); }
                catch (TimeoutException) { await runs.StopAsync(run); break; }
            }
            var store = new SqliteEventStore(Path.Combine(folder.FullName, "events.db"));
            return Scoring.Measure(task, store.Snapshot(run));
        }
        finally { folder.Delete(recursive: true); }
    }
}
