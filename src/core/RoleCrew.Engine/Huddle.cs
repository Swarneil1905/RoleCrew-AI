using System.Text.Json;
using System.Text.RegularExpressions;
using RoleCrew.Domain;
using RoleCrew.EventStore;

namespace RoleCrew.Engine;

// Only a standalone final line controls the huddle. Keep the recorded reply intact.
// The renderer uses the same cases in tests/shared/huddle-markers.json.
public readonly partial record struct HuddleReply(string Body, bool Complete, string? Nominee)
{
    public static HuddleReply Parse(string reply, string strategy)
    {
        const string formatting = " \t*_`#>";
        var text = reply.TrimEnd();
        int start = text.LastIndexOf('\n') + 1;
        var line = text.AsSpan(start).Trim(formatting);
        if (line.Length > 0 && line[^1] is '.' or '!') line = line[..^1].TrimEnd(formatting);
        if (line.Equals("Huddle complete", StringComparison.OrdinalIgnoreCase))
            return new(text[..start].TrimEnd(), true, null);
        if (strategy == "model-selected" && Nomination().Match(line.ToString()) is { Success: true } match)
            return new(text[..start].TrimEnd(), false, match.Groups[1].Value.ToLowerInvariant());
        return new(reply, false, null);
    }

    [GeneratedRegex(@"^Next speaker: ([a-z0-9][a-z0-9-]{0,63})\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Nomination();
}

public sealed partial class RunService
{
    private static string? HuddleStrategy(JsonElement created) =>
        created.TryGetProperty("speakerSelection", out var value) ? value.GetString() : null;

    private static JsonElement SpeakerChoice(string agentId, string strategy, string reason) =>
        JsonSerializer.SerializeToElement(new { agentId, strategy, reason });

    private static string HuddlePacket(string speaker, string thread, string strategy, IEnumerable<string> remaining, string? completionAgent)
    {
        var closing = completionAgent == null || completionAgent == speaker
            ? "If the goal is met, end your reply with a line containing exactly 'Huddle complete'."
            : $"Give your contribution and leave the final reply to {completionAgent}.";
        var packet = $"You are {speaker}. Contribute one reply to this shared huddle. {closing}\n\n{thread}";
        var candidates = string.Join(", ", remaining);
        if (strategy == "model-selected" && candidates.Length > 0)
            packet += $"\n\nChoose the next speaker from {candidates}. If continuing, end your reply with a line containing exactly 'Next speaker: <agent id>'.";
        return packet;
    }

    [GeneratedRegex(@"(?<![\w@-])@([a-z0-9][a-z0-9-]*)(?![\w-])", RegexOptions.CultureInvariant)]
    private static partial Regex Mention();

    private static (string AgentId, string Reason) SelectSpeaker(string strategy, string current, string reply, string? nominee, string[] remaining)
    {
        if (nominee != null && remaining.Contains(nominee))
            return (nominee, $"{current} nominated this member in its reply.");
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
    // QA-13: a member that keeps calling tools gets at most this many follow-ups in one speaking turn, then the huddle moves on.
    private const int MaxHuddleContinuations = 8;

    // Turns that only handed tool results back to the same member. They are part of that member's speaking turn, not turns of their own.
    private HashSet<string> ContinuedTurns(string run) => store.Read(run).Where(e => e.Data.Type == "rolecrew.huddle.continued")
        .Select(e => e.Data.Payload.GetProperty("turnId").GetString()!).ToHashSet(StringComparer.Ordinal);

    // Follow-ups since the current speaker was chosen. A continuation never selects a speaker, so they all belong to that speaker.
    private int ContinuationsThisTurn(string run) => store.Read(run).Select(e => e.Data.Type)
        .Reverse().TakeWhile(type => type != "rolecrew.huddle.speaker_selected").Count(type => type == "rolecrew.huddle.continued");

    private void ContinueHuddleTurn(AttemptLease lease, DispatchPreview current, string toolResults)
    {
        var run = lease.RunId;
        toolResults = WithApprovedDiffs(run, toolResults, current.PreviewId);
        if (HuddlePacketTooLarge(toolResults))
        {
            store.CompleteHuddleTurn(lease, null, "This huddle exceeds the dispatch preview size limit. Start a new huddle with a shorter summary.", failed: true);
            return;
        }
        var next = policy.Prepare(current.Request with { Packet = toolResults });
        if (store.HuddleBudgetStop(next) is { } stop)
        {
            store.CompleteHuddleTurn(lease, null, stop, end: "budget");
            return;
        }
        var approval = DispatchApproval(next, Workspace(run));
        store.ContinueHuddleTurn(lease, PreviewPayload(next), approval,
            JsonSerializer.SerializeToElement(new { turnId = lease.TurnId, agentId = current.Request.AgentId }));
        ApplyModelPolicy(next, approval, allowSaved: true);
    }

    private void AdvanceHuddle(AttemptLease lease, DispatchPreview current, JsonElement created, string strategy)
    {
        var run = lease.RunId;
        var state = store.Snapshot(run);
        var finished = state.Turns.Where(t => t.Status == "completed" || t.LeaseId == lease.LeaseId).ToArray();
        // Messages from every finished turn join the shared thread; only speaking turns count toward rounds and speakers (QA-13).
        var continued = ContinuedTurns(run);
        var turns = finished.Where(t => !continued.Contains(t.TurnId)).ToArray();
        var roster = created.GetProperty("workers").EnumerateArray().Prepend(created.GetProperty("lead")).ToArray();
        var turnIds = finished.Select(t => t.TurnId).ToHashSet(StringComparer.Ordinal);
        var messages = state.Thread.Where(m => m.Complete && (m.TurnId == null || turnIds.Contains(m.TurnId))).ToArray();
        var replies = messages.Where(m => m.TurnId != null).ToLookup(m => m.TurnId);
        var reply = string.Join("\n", replies[lease.TurnId].Select(m => m.Text));
        var (body, complete, nominee) = HuddleReply.Parse(reply, strategy);
        var completionAgent = created.TryGetProperty("completionAgent", out var saved) ? saved.GetString() : null;
        if (complete && (completionAgent == null || completionAgent == current.Request.AgentId))
        {
            store.CompleteHuddleTurn(lease, null, $"{current.Request.AgentId} marked the huddle complete.");
            return;
        }
        var rounds = turns.Length / roster.Length;
        var limit = created.TryGetProperty("maxRounds", out var configured) && configured.ValueKind == JsonValueKind.Number ? configured.GetInt32() : 1;
        if (rounds >= limit)
        {
            store.CompleteHuddleTurn(lease, null, $"The huddle reached its limit of {limit} {(limit == 1 ? "round" : "rounds")}.", end: "round_limit");
            return;
        }
        var counts = turns.Select(t => t.Agent).CountBy(id => id).ToDictionary();
        var remaining = roster.Select(w => w.GetProperty("agentId").GetString()!).Where(id => counts.GetValueOrDefault(id) == rounds).ToArray();
        var choice = SelectSpeaker(strategy, current.Request.AgentId, reply, nominee, remaining);
        var member = roster.Single(w => w.GetProperty("agentId").GetString() == choice.AgentId);
        var thread = string.Join("\n\n", messages.Select(m => $"{m.ActorId}: {m.Text}"));
        var candidates = remaining.Length == 1 && rounds + 1 < limit
            ? roster.Select(w => w.GetProperty("agentId").GetString()!)
            : remaining.Where(id => id != choice.AgentId);
        var packet = HuddlePacket(choice.AgentId, thread, strategy, candidates, completionAgent);
        packet = WithApprovedDiffs(run, packet);
        if (member.TryGetProperty("instructions", out var instructions))
            packet = CrewLaunchMember.Packet(packet, instructions.GetString());
        // The desktop transport allows 1 MiB per frame. Leave room for the preview and RPC/event envelope,
        // counting JSON escapes (non-ASCII and control characters) before publishing a consent request.
        if (HuddlePacketTooLarge(packet))
        {
            store.CompleteHuddleTurn(lease, null, "This huddle exceeds the dispatch preview size limit. Start a new huddle with a shorter summary.", failed: true);
            return;
        }
        var memberTarget = Target(member.TryGetProperty("connection", out var memberConnection) ? memberConnection.GetString() : null);
        var preview = policy.Prepare(current.Request with { AgentId = choice.AgentId, Provider = memberTarget.Provider, Endpoint = memberTarget.Endpoint,
            Model = member.GetProperty("model").GetString()!, Packet = packet });
        if (store.HuddleBudgetStop(preview) is { } stop)
        {
            store.CompleteHuddleTurn(lease, null, stop, end: "budget");
            return;
        }
        var point = HuddlePoint(body);
        if (point.Length > 0 && replies.Any(group => group.Key != lease.TurnId &&
            string.Equals(point, HuddlePoint(HuddleReply.Parse(string.Join("\n", group.Select(m => m.Text)), strategy).Body), StringComparison.OrdinalIgnoreCase)))
        {
            var request = JsonSerializer.SerializeToElement(new { approvalId = nextId(), turnId = (string?)null,
                agentId = current.Request.AgentId, previewId = preview.PreviewId, kind = "ask_human", files = Array.Empty<string>(), estUsd = (string?)null,
                detail = $"{current.Request.AgentId} repeated an earlier point. What should {choice.AgentId} explore next? Decline to stop the huddle.",
                rule = "A repeated contribution needs your direction before the next speaker can start." });
            store.CompleteHuddleTurn(lease, null, question: request);
            return;
        }
        var approval = DispatchApproval(preview, Workspace(run));
        store.CompleteHuddleTurn(lease, (PreviewPayload(preview), approval, SpeakerChoice(choice.AgentId, strategy, choice.Reason)));
        ApplyModelPolicy(preview, approval, allowSaved: true);
    }

    private static bool HuddlePacketTooLarge(string packet) => JsonEncodedText.Encode(packet).EncodedUtf8Bytes.Length > 768 * 1024;

    [GeneratedRegex(@"[^\p{L}\p{M}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex PointSeparator();

    private static string HuddlePoint(string body) => PointSeparator().Replace(body, " ").Trim();

    private void AnswerHuddleQuestion(string run, JsonElement question, string? note, string strategy)
    {
        var id = question.GetProperty("approvalId").GetString()!;
        var next = policy.GetPreview(question.GetProperty("previewId").GetString()!);
        if (!string.IsNullOrWhiteSpace(note))
        {
            var packet = next.Request.Packet + "\n\nOwner's direction: " + note;
            if (HuddlePacketTooLarge(packet)) throw new ArgumentException("Shorten your answer to fit the next dispatch.");
            next = policy.Prepare(next.Request with { Packet = packet });
        }
        var stop = store.HuddleBudgetStop(next);
        var approval = DispatchApproval(next, Workspace(run));
        store.AnswerOwnerQuestion(run, id, true, note, PreviewPayload(next), approval,
            SpeakerChoice(next.Request.AgentId, strategy, "The owner continued the huddle after a repeated point."), stop);
        if (stop == null) ApplyModelPolicy(next, approval);
    }
}
