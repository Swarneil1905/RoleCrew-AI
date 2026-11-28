using System.Text.Json;
using System.Text.RegularExpressions;
using RoleCrew.Domain;
using RoleCrew.EventStore;

namespace RoleCrew.Engine;

public sealed partial class RunService
{
    private static string? HuddleStrategy(JsonElement created) =>
        created.TryGetProperty("speakerSelection", out var value) ? value.GetString() : null;

    private static JsonElement SpeakerChoice(string agentId, string strategy, string reason) =>
        JsonSerializer.SerializeToElement(new { agentId, strategy, reason });

    private static string HuddlePacket(string speaker, string thread, string strategy, IEnumerable<string> remaining)
    {
        var packet = $"You are {speaker}. Contribute one reply to this shared huddle.\n\n{thread}";
        var candidates = string.Join(", ", remaining);
        if (strategy == "model-selected" && candidates.Length > 0)
            packet += $"\n\nChoose the next speaker from {candidates}. End your reply with a line containing exactly 'Next speaker: <agent id>'.";
        return packet;
    }

    [GeneratedRegex(@"(?<![\w@-])@([a-z0-9][a-z0-9-]*)(?![\w-])", RegexOptions.CultureInvariant)]
    private static partial Regex Mention();

    private static (string AgentId, string Reason) SelectSpeaker(string strategy, string current, string reply, string[] remaining)
    {
        if (strategy == "model-selected")
        {
            const string prefix = "Next speaker: ";
            var trimmed = reply.TrimEnd();
            var lastLine = trimmed[(trimmed.LastIndexOf('\n') + 1)..].Trim();
            if (lastLine.StartsWith(prefix, StringComparison.Ordinal) && remaining.Contains(lastLine[prefix.Length..]))
                return (lastLine[prefix.Length..], $"{current} nominated this member in its reply.");
        }
        if (strategy == "rule-based")
        {
            foreach (Match mention in Mention().Matches(reply))
            {
                var id = mention.Groups[1].Value;
                if (remaining.Contains(id)) return (id, $"{current} mentioned @{id} first among the remaining members.");
            }
        }
        var reason = strategy == "round-robin" ? "Next in crew roster order." :
            "Roster-order fallback: the reply did not choose an eligible member.";
        return (remaining[0], reason);
    }

    // The active lease and its completed predecessors are the only sources of agent text.
    // An interrupted attempt can have complete messages before its turn was interrupted.
    private void AdvanceHuddle(AttemptLease lease, DispatchPreview current, JsonElement created, string strategy)
    {
        var run = lease.RunId;
        var state = store.Snapshot(run);
        var turns = state.Turns.Where(t => t.Status == "completed" || t.LeaseId == lease.LeaseId).ToArray();
        var spoken = turns.Select(t => t.Agent).ToHashSet(StringComparer.Ordinal);
        var workers = created.GetProperty("workers").EnumerateArray().ToArray();
        var remaining = workers.Select(w => w.GetProperty("agentId").GetString()!).Where(id => !spoken.Contains(id)).ToArray();
        if (remaining.Length == 0)
        {
            store.CompleteHuddleTurn(lease, null);
            return;
        }

        var turnIds = turns.Select(t => t.TurnId).ToHashSet(StringComparer.Ordinal);
        var messages = state.Thread.Where(m => m.Complete && (m.TurnId == null || turnIds.Contains(m.TurnId))).ToArray();
        var reply = string.Join("\n", messages.Where(m => m.TurnId == lease.TurnId).Select(m => m.Text));
        var choice = SelectSpeaker(strategy, current.Request.AgentId, reply, remaining);
        var member = workers.Single(w => w.GetProperty("agentId").GetString() == choice.AgentId);
        var thread = string.Join("\n\n", messages.Select(m => $"{m.ActorId}: {m.Text}"));
        var packet = HuddlePacket(choice.AgentId, thread, strategy, remaining.Where(id => id != choice.AgentId));
        if (member.TryGetProperty("instructions", out var instructions))
            packet = CrewLaunchMember.Packet(packet, instructions.GetString());
        // The desktop transport allows 1 MiB per frame. Leave room for the preview and RPC/event envelope,
        // counting JSON escapes (non-ASCII and control characters) before publishing a consent request.
        if (JsonEncodedText.Encode(packet).EncodedUtf8Bytes.Length > 768 * 1024)
        {
            store.CompleteHuddleTurn(lease, null, "This huddle exceeds the dispatch preview size limit. Start a new huddle with a shorter summary.");
            return;
        }
        var preview = policy.Prepare(current.Request with { AgentId = choice.AgentId, Model = member.GetProperty("model").GetString()!, Packet = packet });
        var approval = DispatchApproval(preview, Workspace(run));
        store.CompleteHuddleTurn(lease, (PreviewPayload(preview), approval, SpeakerChoice(choice.AgentId, strategy, choice.Reason)));
        var rule = approval.GetProperty("savableRuleId").GetString()!;
        if (store.HasCrewRule(rule)) Launch(preview, preview.ConsentScope, approval, rule, automatic: true);
    }
}
