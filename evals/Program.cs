using System.Text.Json;
using RoleCrew.Evals;

string? model = null, output = null;
for (var i = 0; i < args.Length; i += 2)
{
    if (i + 1 >= args.Length) return Usage();
    switch (args[i])
    {
        case "--ollama" when model == null: model = args[i + 1]; break;
        case "--output" when output == null: output = args[i + 1]; break;
        default: return Usage();
    }
}
var report = await Evaluation.RunAsync(model);
var json = JsonSerializer.Serialize(report, Evaluation.Json);
if (output == null) Console.WriteLine(json);
else File.WriteAllText(output, json + "\n");
return report.Results.Any(r => r.State != "completed") ? 1 : 0;

static int Usage()
{
    Console.Error.WriteLine("Usage: dotnet run --project evals -- [--ollama MODEL] [--output FILE]");
    return 2;
}
