using System.Text.Json;
using System.Text.Json.Nodes;

namespace RoleCrew.Engine;

internal sealed class ReplyFailure(string message) : Exception(message)
{
    public static string? Issue(string agent, string? code) => code switch
    {
        "provider.empty_length" => $"{agent} sent no reply. The model reached its length limit before answering.",
        "provider.empty_reply" => $"{agent} sent no reply. The model returned no text or tool call.",
        "provider.cut_off" => $"{agent}’s reply was cut off at its length limit.",
        _ => null
    };

    public static JsonElement RetryApproval(JsonElement approval, string issue)
    {
        var next = approval.Deserialize<JsonObject>()!;
        next["replyIssue"] = issue;
        next["savableRuleId"] = null;
        next["detail"] = $"Retry the request to {next["agentId"]}";
        next["rule"] = issue;
        return JsonSerializer.SerializeToElement(next);
    }
}
