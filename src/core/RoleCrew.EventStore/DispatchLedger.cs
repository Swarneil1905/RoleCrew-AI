using System.Globalization;
using System.Text.Json;
using RoleCrew.Domain;

namespace RoleCrew.EventStore;

public sealed class DispatchBudgetExceededException(string scope, string limit) : InvalidOperationException($"The next call would exceed the {scope}’s {limit} budget.");

public sealed partial class SqliteEventStore : IDispatchLedger
{
    public Func<string, long?>? ReadCrewTokenLimit { private get; set; }

    private const string DispatchTables = """
        CREATE TABLE IF NOT EXISTS dispatch_previews (
          id TEXT PRIMARY KEY, run_id TEXT NOT NULL, crew_id TEXT NOT NULL, preview TEXT NOT NULL,
          status TEXT NOT NULL, usd TEXT, tokens INTEGER);
        CREATE TABLE IF NOT EXISTS dispatch_limits (
          scope TEXT NOT NULL, id TEXT NOT NULL, usd TEXT NOT NULL, tokens INTEGER NOT NULL,
          PRIMARY KEY(scope,id));
        """;

    public void SavePreview(DispatchPreview preview) => Transaction(true, db =>
    {
        // The saved packet must still hash to exactly what the owner approved.
        // Reject credentials here instead of editing a signed preview on write.
        var request = preview.Request;
        foreach (var value in new[] { preview.PreviewId, preview.PacketHash, preview.ConsentScope, preview.PriceStatus,
            request.Packet, request.RunId, request.CrewId, request.AgentId, request.Provider, request.Model, request.Endpoint })
            contract.CheckId(value);
        db.Execute(DispatchTables);
        db.Execute("INSERT INTO dispatch_previews(id,run_id,crew_id,preview,status) VALUES($p0,$p1,$p2,$p3,'preview')",
            preview.PreviewId, preview.Request.RunId, preview.Request.CrewId, JsonSerializer.Serialize(preview));
        return 0;
    });

    public IReadOnlyList<(string Id, string Text)> OwnerNotes(string runId, string agentId) =>
        UndeliveredNotes(runId, agentId).Select(n => (n.MessageId, n.Text)).ToArray();

    public DispatchPreview GetPreview(string previewId) => Transaction(false, db => ReadPreview(db, previewId));

    private static DispatchPreview ReadPreview(DbSession db, string id) =>
        JsonSerializer.Deserialize<DispatchPreview>((string?)db.Scalar("SELECT preview FROM dispatch_previews WHERE id=$p0", id)
            ?? throw new InvalidOperationException("Unknown dispatch preview."))!;

    public DispatchPreview Reserve(string previewId, string consentScope) =>
        Transaction(true, db => Reserve(db, previewId, consentScope));

    public DispatchPreview AuthorizeRun(string previewId, string consentScope) => Transaction(true, db =>
    {
        var preview = Reserve(db, previewId, consentScope);
        var run = preview.Request.RunId;
        if (State(db, run) != "awaiting_approval")
            throw new InvalidOperationException("This run is no longer awaiting approval.");
        ChangeState(db, run, "running", "Owner approved the exact dispatch preview.", Owner("owner"));
        return preview;
    });

    private DispatchPreview Reserve(DbSession db, string previewId, string consentScope)
    {
        db.Execute(DispatchTables);
        var preview = ReadPreview(db, previewId);
        if (preview.ConsentScope != consentScope || string.IsNullOrEmpty(consentScope))
            throw new InvalidOperationException("Consent does not cover this exact packet and destination.");
        if (!Equals(db.Scalar("SELECT status FROM dispatch_previews WHERE id=$p0", previewId), "preview"))
            throw new InvalidOperationException("This dispatch was already authorized.");
        CheckBudget(db, preview, recordLimits: true);
        db.Execute("UPDATE dispatch_previews SET status='reserved',usd=$p1,tokens=$p2 WHERE id=$p0", previewId,
            Money(preview.EstUsd!.Value), checked(preview.EstTokensIn + preview.EstTokensOut));
        return preview;
    }

    public void CheckBudget(DispatchPreview preview) =>
        Transaction(false, db => { CheckBudget(db, preview, recordLimits: false); return 0; });

    public string? HuddleBudgetStop(DispatchPreview preview)
    {
        try { CheckBudget(preview); }
        catch (DispatchBudgetExceededException ex) { return ex.Message; }
        return null;
    }

    private void CheckBudget(DbSession db, DispatchPreview preview, bool recordLimits)
    {
        if (preview.EstUsd is not { } usd)
            throw new InvalidOperationException("Record a known price before dispatch; unknown is not zero.");
        var request = preview.Request;
        // Both ceilings cover the same calls in this run, including other speakers' reservations.
        long tokens = checked(preview.EstTokensIn + preview.EstTokensOut);
        foreach (var entry in db.Query("SELECT usd,tokens FROM dispatch_previews WHERE run_id=$p0 AND status IN ('reserved','settled')",
            r => (Usd: decimal.Parse(r.GetString(0), CultureInfo.InvariantCulture), Tokens: r.GetInt64(1)), request.RunId))
        {
            usd = checked(usd + entry.Usd);
            tokens = checked(tokens + entry.Tokens);
        }
        Check("run", request.RunBudget);
        Check("crew", request.CrewBudget);

        void Check(string scope, DispatchBudget budget)
        {
            // The old "crew" rows are keyed by crew/model across the profile. Leave them intact.
            var limitScope = scope == "crew" ? "crew-run" : "run";
            // Read the file again before every reservation, even for an existing preview.
            var fileCrew = scope == "crew" && request.CrewId.StartsWith("crew:", StringComparison.Ordinal) && ReadCrewTokenLimit != null;
            var configuredTokens = fileCrew ? ReadCrewTokenLimit!(request.CrewId) : null;
            var limits = db.Query("SELECT usd,tokens FROM dispatch_limits WHERE scope=$p0 AND id=$p1",
                r => new DispatchBudget(decimal.Parse(r.GetString(0), CultureInfo.InvariantCulture), r.GetInt64(1)), limitScope, request.RunId);
            if (limits.Count > 0 && (limits[0].MaxUsd != budget.MaxUsd || (!fileCrew && limits[0].MaxTokens != budget.MaxTokens)))
                throw new InvalidOperationException("Budget changed; create a new approved budget scope.");
            // A one-run increase overrides the cap seen at launch. A later cut still takes effect.
            var tokenCap = request.RaisedFromCrewLimit is long original && configuredTokens >= original ? budget.MaxTokens
                : Math.Min(configuredTokens ?? limits.FirstOrDefault()?.MaxTokens ?? budget.MaxTokens, budget.MaxTokens);
            if (usd > budget.MaxUsd || tokens > tokenCap)
                throw new DispatchBudgetExceededException(scope, usd > budget.MaxUsd
                    ? budget.MaxUsd.ToString(CultureInfo.InvariantCulture) + " USD" : tokenCap + "-token");
            if (!recordLimits) return;
            db.Execute("INSERT OR IGNORE INTO dispatch_limits(scope,id,usd,tokens) VALUES($p0,$p1,$p2,$p3)",
                // Preserve the default for a named crew when its explicit YAML override is later removed.
                // Older files with no override can still use a larger initial launch budget.
                limitScope, request.RunId, Money(budget.MaxUsd), configuredTokens.HasValue ? 16000 : budget.MaxTokens);
        }
    }

    public void Settle(string previewId, long? tokensIn, long? tokensOut, decimal? actualUsd)
    {
        if (tokensIn < 0 || tokensOut < 0 || actualUsd < 0) throw new ArgumentOutOfRangeException(nameof(actualUsd));
        Transaction(true, db =>
        {
            var preview = ReadPreview(db, previewId);
            if (!Equals(db.Scalar("SELECT status FROM dispatch_previews WHERE id=$p0", previewId), "reserved"))
                throw new InvalidOperationException("Only a reserved dispatch can be settled once.");
            // Keep incomplete receipts open for reconciliation. Neither a local
            // zero price nor a missing token count releases the reserved budget.
            var complete = actualUsd.HasValue && tokensIn.HasValue && tokensOut.HasValue;
            var charged = actualUsd ?? preview.EstUsd!.Value;
            var tokens = checked((tokensIn ?? preview.EstTokensIn) + (tokensOut ?? preview.EstTokensOut));
            if (!complete)
            {
                var hold = db.Query("SELECT usd,tokens FROM dispatch_previews WHERE id=$p0",
                    r => (Usd: decimal.Parse(r.GetString(0), CultureInfo.InvariantCulture), Tokens: r.GetInt64(1)), previewId).Single();
                charged = Math.Max(charged, hold.Usd);
                tokens = Math.Max(tokens, hold.Tokens);
            }
            db.Execute("UPDATE dispatch_previews SET status=$p1,usd=$p2,tokens=$p3 WHERE id=$p0",
                previewId, complete ? "settled" : "reserved", Money(charged), tokens);
            return 0;
        });
    }

    private static string Money(decimal amount) => amount.ToString(CultureInfo.InvariantCulture);
}
