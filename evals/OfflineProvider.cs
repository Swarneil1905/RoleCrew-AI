using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RoleCrew.Evals;

// Only the bundled task SQL executes, in an in-memory database. Model replies are always plain text.
internal sealed class OfflineProvider(string kind, string prompt, decimal?[] samples, string goal) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        var packet = body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
        if (!packet.Contains(goal, StringComparison.Ordinal)) throw new InvalidDataException("Task missing from approved packet.");
        var roleInstruction = packet.Split("\n\n", 3)[1];
        string reply;
        if (roleInstruction.StartsWith("You are lead.", StringComparison.Ordinal))
            reply = Solve().ToString(CultureInfo.InvariantCulture);
        else if (roleInstruction.StartsWith("You are reviewer.", StringComparison.Ordinal))
        {
            const string marker = "\n\nlead: ";
            var split = packet.LastIndexOf(marker, StringComparison.Ordinal);
            if (split < 0 || string.IsNullOrWhiteSpace(packet[(split + marker.Length)..]))
                throw new InvalidDataException("The reviewer needs a lead reply in the shared thread.");
            reply = packet[(split + marker.Length)..].Trim();
        }
        else throw new InvalidDataException("Missing evaluation speaker in the approved packet.");
        var response = JsonSerializer.Serialize(new { done = true, message = new { content = reply },
            prompt_eval_count = Words(packet), eval_count = Words(reply) });
        return new(HttpStatusCode.OK) { Content = new StringContent(response + "\n", Encoding.UTF8, "application/x-ndjson") };
    }

    private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private decimal Solve()
    {
        if (kind == "coding")
        {
            using var db = new SqliteConnection("Data Source=:memory:");
            db.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = "WITH samples(position, value) AS (SELECT key, value FROM json_each($data)) " + prompt;
            sql.Parameters.AddWithValue("$data", JsonSerializer.Serialize(samples));
            return Convert.ToDecimal(sql.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        var values = samples.Select(v => v!.Value).ToArray();
        if (prompt.Contains("total", StringComparison.Ordinal)) return values.Sum();
        if (prompt.Contains("range", StringComparison.Ordinal)) return values.Max() - values.Min();
        if (prompt.Contains("change", StringComparison.Ordinal)) return values[^1] - values[0];
        if (prompt.Contains("median", StringComparison.Ordinal))
        {
            Array.Sort(values);
            return (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
        }
        return values.Average();
    }
}
