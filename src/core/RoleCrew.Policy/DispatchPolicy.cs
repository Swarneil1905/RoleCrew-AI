using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoleCrew.Domain;

namespace RoleCrew.Policy;

public sealed class DispatchPolicy(IDispatchLedger ledger, Func<string>? nextId = null)
{
    public DispatchPreview Prepare(DispatchRequest request) => Prepare(request, includeNotes: true);

    // The approved packet already includes owner notes. A retry must preserve its bytes.
    public DispatchPreview PrepareRetry(DispatchPreview previous) => Prepare(previous.Request, includeNotes: false);

    private DispatchPreview Prepare(DispatchRequest request, bool includeNotes)
    {
        if (new[] { request.RunId, request.CrewId, request.AgentId, request.Provider, request.Model, request.Endpoint }
                .Any(string.IsNullOrWhiteSpace) || request.Packet == null || request.MaxOutputTokens <= 0 ||
            request.ToolSchemaBytes < 0 || request.InputUsdPerMillion < 0 || request.OutputUsdPerMillion < 0 ||
            request.RunBudget.MaxUsd < 0 || request.CrewBudget.MaxUsd < 0 ||
            request.RunBudget.MaxTokens < 0 || request.CrewBudget.MaxTokens < 0)
            throw new ArgumentException("A destination, packet, output cap and nonnegative budgets/prices are required.");
        if (includeNotes) request = request with { Packet = WithOwnerNotes(request) };
        // UTF-8 byte count plus message framing is a conservative text-token bound, not chars/4.
        long input = checked(Encoding.UTF8.GetByteCount(request.Packet) + 64L + request.ToolSchemaBytes);
        // A small budget still gets its first call: the output cap and its reservation shrink to fit the whole budget after the input.
        // Later calls are not shrunk by earlier spend; one that no longer fits ends the run as Stopped (budget).
        var budget = Math.Min(request.RunBudget.MaxTokens, request.CrewBudget.MaxTokens);
        if (budget - input < request.MaxOutputTokens) request = request with { MaxOutputTokens = (int)Math.Max(1, budget - input) };
        decimal? cost = request.InputUsdPerMillion.HasValue && request.OutputUsdPerMillion.HasValue
            ? checked((input * request.InputUsdPerMillion.Value + request.MaxOutputTokens * request.OutputUsdPerMillion.Value) / 1_000_000m)
            : null;
        var id = nextId?.Invoke() ?? Guid.NewGuid().ToString("N");
        var preview = new DispatchPreview(id, request, Hash(request.Packet), input, request.MaxOutputTokens, cost,
            Hash(JsonSerializer.Serialize(new { id, request, input, cost })), cost.HasValue ? "known" : "unknown");
        ledger.SavePreview(preview);
        return preview;
    }

    // The marker keeps a re-prepared packet (resume, retry) from carrying the same note twice.
    private string WithOwnerNotes(DispatchRequest request)
    {
        var packet = request.Packet;
        if (string.IsNullOrWhiteSpace(request.RunId) || string.IsNullOrWhiteSpace(request.AgentId) || packet == null) return packet!;
        foreach (var (id, text) in ledger.OwnerNotes(request.RunId, request.AgentId))
            if (!packet.Contains($"[owner note {id}]")) packet += $"\n\n[owner note {id}]\n{text}";
        return packet;
    }

    public DispatchPreview GetPreview(string previewId) => ledger.GetPreview(previewId);
    public DispatchPreview Authorize(string previewId, string consentScope) => ledger.Reserve(previewId, consentScope);
    public void Settle(string previewId, long? tokensIn, long? tokensOut, decimal? actualUsd) =>
        ledger.Settle(previewId, tokensIn, tokensOut, actualUsd);

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
