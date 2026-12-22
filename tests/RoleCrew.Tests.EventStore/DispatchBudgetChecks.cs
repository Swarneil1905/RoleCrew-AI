using System.Text.Json;
using Microsoft.Data.Sqlite;
using RoleCrew.Domain;
using RoleCrew.EventStore;

internal static partial class Program
{
    private static void ReopenBlockedProfile()
    {
        using var temp = new TemporaryFolder();
        var db = Open(temp.Path);
        DispatchPreview Preview(string run, decimal usd) => new("preview-" + run,
            new(run, "crew", "agent", "test", "model", "https://provider.invalid", "hello", 50,
                0, 0, new(usd, 1000), new(usd, 1000)), "hash", 50, 50, 0, "consent", "known");

        // v0.4.0 could settle more tokens than it reserved, exhausting the shared 1,000-token cap.
        foreach (var run in new[] { "first", "second" })
        {
            db.Append(run, 0, Creation().Select(e => e with { EventId = run + e.EventId }).ToArray());
            var preview = Preview(run, 0);
            db.SavePreview(preview);
            db.Reserve(preview.PreviewId, preview.ConsentScope);
            db.Settle(preview.PreviewId, 500, 100, 0);
        }
        var history = JsonSerializer.Serialize(db.Read("first").Concat(db.Read("second")));
        using (var sql = new SqliteConnection("Data Source=" + Path.Combine(temp.Path, "rolecrew.db")))
        {
            sql.Open();
            using var cmd = sql.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO dispatch_limits(scope,id,usd,tokens) VALUES('crew','crew','0',1000)";
            cmd.ExecuteNonQuery();
        }

        db = Open(temp.Path);
        foreach (var run in new[] { "fresh", "paid" })
        {
            db.Append(run, 0, Creation().Select(e => e with { EventId = run + e.EventId }).ToArray());
            var preview = Preview(run, run == "paid" ? 1 : 0);
            db.SavePreview(preview);
            Check(db.HuddleBudgetStop(preview) == null, "old crew spend and dollar limit do not block " + run);
            db.Reserve(preview.PreviewId, preview.ConsentScope);
        }
        Check(JsonSerializer.Serialize(db.Read("first").Concat(db.Read("second"))) == history,
            "reopening a blocked profile preserves both runs' events");
    }
}
