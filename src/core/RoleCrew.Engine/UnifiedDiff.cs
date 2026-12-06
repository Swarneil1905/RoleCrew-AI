namespace RoleCrew.Engine;

public static class UnifiedDiff
{
    // One hunk: the common leading and trailing lines are trimmed and three lines of context kept.
    // shortcut: no "no newline at end of file" marker, add one when a diff must round-trip through git apply.
    public static (string Patch, int Added, int Removed) Make(string before, string after)
    {
        static string[] Lines(string text) => text.Length == 0 ? [] : text.EndsWith('\n') ? text[..^1].Split('\n') : text.Split('\n');
        string[] a = Lines(before), b = Lines(after);
        int head = 0, tail = 0;
        while (head < a.Length && head < b.Length && a[head] == b[head]) head++;
        while (tail < a.Length - head && tail < b.Length - head && a[a.Length - 1 - tail] == b[b.Length - 1 - tail]) tail++;
        int before3 = Math.Min(3, head), after3 = Math.Min(3, tail);
        int removed = a.Length - head - tail, added = b.Length - head - tail;
        int oldCount = removed + before3 + after3, newCount = added + before3 + after3, start = head - before3;
        var patch = new System.Text.StringBuilder($"@@ -{(oldCount == 0 ? start : start + 1)},{oldCount} +{(newCount == 0 ? start : start + 1)},{newCount} @@");
        foreach (var line in a[start..head]) patch.Append("\n ").Append(line);
        foreach (var line in a[head..(a.Length - tail)]) patch.Append("\n-").Append(line);
        foreach (var line in b[head..(b.Length - tail)]) patch.Append("\n+").Append(line);
        foreach (var line in a[(a.Length - tail)..(a.Length - tail + after3)]) patch.Append("\n ").Append(line);
        return (patch.ToString(), added, removed);
    }
}
