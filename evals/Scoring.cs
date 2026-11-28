using System.Globalization;
using RoleCrew.EventStore;

namespace RoleCrew.Evals;

public sealed record EvalCase(string Id, string Kind, string Prompt, decimal?[] Samples, decimal Expected)
{
    public string Goal()
    {
        var data = System.Text.Json.JsonSerializer.Serialize(Samples);
        var question = Kind == "coding"
            ? $"Trace this SQLite query against samples(position, value). Positions start at zero in input order.\n{Prompt}"
            : Prompt;
        return $"{question}\nSamples: {data}\nReturn only the numeric result in decimal notation.";
    }
}

public sealed record TaskResult(string Id, string Kind, string State, decimal Expected, string? LeadAnswer,
    string? FinalAnswer, bool Success, int Turns, decimal? CostUsd, string? MastCategory, string? Evidence);

public static class Scoring
{
    public static TaskResult Measure(EvalCase task, RunSnapshot run)
    {
        string? Answer(string actor) => run.Thread.LastOrDefault(m =>
            m.TurnId != null && m.Complete && m.ActorId == actor)?.Text;
        var lead = Answer("lead");
        var final = Answer("reviewer");
        var turns = run.Turns.Count;
        var receipts = run.Costs.ToLookup(c => c.TurnId);
        decimal? cost = turns == 0 || run.Turns.Any(t => receipts[t.TurnId].Count() != 1)
            || run.Costs.Any(c => c.PriceStatus != "known" || c.Usd == null)
            ? null : run.Costs.Sum(c => decimal.Parse(c.Usd!, CultureInfo.InvariantCulture));
        const NumberStyles number = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        var numeric = decimal.TryParse(final?.Trim(), number, CultureInfo.InvariantCulture, out var answer);
        var success = run.State == "completed" && numeric && answer == task.Expected;
        (string? category, string? evidence) = (null, null);
        if (run.State != "completed")
            evidence = $"Run ended in state {run.State} before grading.";
        else if (!numeric)
            (category, evidence) = ("system design issues", "The reviewer did not submit the required single number.");
        else if (!success && decimal.TryParse(lead?.Trim(), number, CultureInfo.InvariantCulture, out var draft) && draft == task.Expected)
            (category, evidence) = ("inter-agent misalignment", "The reviewer replaced the lead's correct numeric answer.");
        else if (!success)
            (category, evidence) = ("task verification", "The reviewer submitted a value that fails the answer key.");
        return new(task.Id, task.Kind, run.State, task.Expected, lead, final, success, turns, cost, category, evidence);
    }
}
