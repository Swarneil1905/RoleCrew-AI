namespace RoleCrew.Domain;

public sealed record DispatchBudget(decimal MaxUsd, long MaxTokens);
public sealed record DispatchRequest(string RunId, string CrewId, string AgentId, string Provider, string Model,
    string Endpoint, string Packet, int MaxOutputTokens, decimal? InputUsdPerMillion, decimal? OutputUsdPerMillion,
    DispatchBudget RunBudget, DispatchBudget CrewBudget)
{
    public int ToolSchemaBytes { get; init; }
    public long? RaisedFromCrewLimit { get; init; }
}
public sealed record DispatchPreview(string PreviewId, DispatchRequest Request, string PacketHash,
    long EstTokensIn, long EstTokensOut, decimal? EstUsd, string ConsentScope, string PriceStatus);

public interface IDispatchLedger
{
    void SavePreview(DispatchPreview preview);
    DispatchPreview GetPreview(string previewId);
    DispatchPreview Reserve(string previewId, string consentScope);
    void Settle(string previewId, long? tokensIn, long? tokensOut, decimal? actualUsd);
    IReadOnlyList<(string Id, string Text)> OwnerNotes(string runId, string agentId) => [];
}
