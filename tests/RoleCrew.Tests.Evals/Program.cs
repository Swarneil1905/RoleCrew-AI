using System.Text.Json;
using System.Text.Json.Nodes;
using RoleCrew.Evals;
using RoleCrew.EventStore;

static void Check(bool condition, string failure)
{
    if (!condition) throw new Exception(failure);
}

var task = new EvalCase("test", "analyst", "Return the range.", [3, 8], 5);
var turns = new[] { "lead", "reviewer" }.Select(id => new Turn(id, id, id, "preview", default, false, "completed")).ToArray();
RunSnapshot Snapshot(string lead, string review, params Usage[] costs) => new("completed", 0, turns,
    [new("owner", null, "owner", null, "5", true), new("a", "lead", "lead", null, lead, true),
     new("b", "reviewer", "reviewer", null, review, true)], [], costs, []);

var ok = Scoring.Measure(task, Snapshot("4", "5.0", new("lead", 1, 2, "0.10", "known"), new("reviewer", 3, 4, "0.02", "known")));
Check(ok.Success && ok.CostUsd == 0.12m && ok.Turns == 2 && ok.MastCategory == null, "score must use final answer and actual receipts");
var ignored = Scoring.Measure(task, Snapshot("5", "4", new Usage("lead", 1, 2, "0", "known")));
Check(!ignored.Success && ignored.MastCategory == "inter-agent misalignment" && ignored.CostUsd == null, "lost correct lead answer or missing receipt");
var wrong = Scoring.Measure(task, Snapshot("3", "3"));
Check(!wrong.Success && wrong.MastCategory == "task verification", "reviewer accepted an incorrect result");
var malformed = Scoring.Measure(task, Snapshot("3", "It could be 5 or 8"));
Check(!malformed.Success && malformed.MastCategory == "system design issues", "answer format must be enforced");
var failed = Scoring.Measure(task, Snapshot("5", "5") with { State = "failed" });
Check(!failed.Success && failed.MastCategory == null, "runtime failures need a separate execution outcome");

var report = await Evaluation.RunAsync(null);
Check(report.Results.Length == 10 && report.Results.Select(r => r.Id).Distinct().Count() == 10, "ten distinct tasks");
Check(report.Results.Count(r => r.Kind == "coding") == 5 && report.Results.Count(r => r.Kind == "analyst") == 5, "both task families");
Check(report.Results.All(r => r.State == "completed" && r.Turns == 2 && r.CostUsd == 0), "test the actual crew, both turns and metering");
var expected = JsonNode.Parse(File.ReadAllText("evals/baseline.json"));
Check(JsonNode.DeepEquals(expected, JsonSerializer.SerializeToNode(report, Evaluation.Json)), "rerun differs from the committed baseline");
Console.WriteLine("PASS eval grading, incomplete costs, MAST categories, ten local huddles and saved baseline");
