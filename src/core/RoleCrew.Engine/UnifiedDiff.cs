using RoleCrew.Workspaces;

namespace RoleCrew.Engine;

public static class UnifiedDiff
{
    // One hunk: the common leading and trailing lines are trimmed and three lines of context kept.
    public static (string Patch, int Added, int Removed) Make(string before, string after)
    {
        static string[] Lines(string text) => text.Length == 0 ? [] : text.EndsWith('\n') ? text[..^1].Split('\n') : text.Split('\n');
        after = LineEndings.EditText(before, after);
        before = LineEndings.Normalize(before);
        string[] a = Lines(before), b = Lines(after);
        // When appending to an unterminated file, Git counts the old last line as replaced.
        bool LeftOpen(int i) => i == a.Length - 1 && !before.EndsWith('\n');
        bool RightOpen(int i) => i == b.Length - 1 && !after.EndsWith('\n');
        bool Same(int i, int j) => a[i] == b[j] && LeftOpen(i) == RightOpen(j);
        int head = 0, tail = 0;
        while (head < a.Length && head < b.Length && Same(head, head)) head++;
        while (tail < a.Length - head && tail < b.Length - head && Same(a.Length - 1 - tail, b.Length - 1 - tail)) tail++;
        int before3 = Math.Min(3, head), after3 = Math.Min(3, tail);
        int removed = a.Length - head - tail, added = b.Length - head - tail;
        int oldCount = removed + before3 + after3, newCount = added + before3 + after3, start = head - before3;
        var patch = new System.Text.StringBuilder($"@@ -{(oldCount == 0 ? start : start + 1)},{oldCount} +{(newCount == 0 ? start : start + 1)},{newCount} @@");
        void Add(char sign, string line, bool open)
        {
            patch.Append('\n').Append(sign).Append(line);
            if (open) patch.Append("\n\\ No newline at end of file");
        }
        for (int i = start; i < head; i++) Add(' ', a[i], LeftOpen(i));
        for (int i = head; i < a.Length - tail; i++) Add('-', a[i], LeftOpen(i));
        for (int i = head; i < b.Length - tail; i++) Add('+', b[i], RightOpen(i));
        for (int i = a.Length - tail; i < a.Length - tail + after3; i++) Add(' ', a[i], LeftOpen(i));
        return (patch.ToString(), added, removed);
    }
}
