using System.Text;

namespace RoleCrew.Workspaces;

public static class LineEndings
{
    // Only CRLF and LF are interchangeable. A lone CR inside a line is part of its content.
    public static string Normalize(string text) => text.Replace("\r\n", "\n");

    // The preview and writer must agree when the model adds or drops a final terminator.
    // Do not trim blank lines or turn a proposal to clear the file into a one-line file.
    public static string EditText(string? original, string proposed)
    {
        var text = Normalize(proposed);
        if (string.IsNullOrEmpty(original) || text.Length == 0) return text;
        if (original.EndsWith('\n')) return text.EndsWith('\n') ? text : text + "\n";
        if (text.Length == 1 || !text.EndsWith('\n') || text[^2] == '\n') return text;
        // Retain a missing terminator on an unchanged final line. When that line is deleted,
        // the preceding line keeps its own terminator even if other lines were edited too.
        var last = original.AsSpan(original.LastIndexOf('\n') + 1);
        var body = text.AsSpan(0, text.Length - 1);
        return body[(body.LastIndexOf('\n') + 1)..].SequenceEqual(last) ? text[..^1] : text;
    }

    internal static string ForWrite(string? original, string proposed, bool newFileCrlf)
    {
        var text = EditText(original, proposed);
        if (original == null) return newFileCrlf ? text.Replace("\n", "\r\n") : text;
        if (!original.Contains("\r\n", StringComparison.Ordinal)) return text;

        var old = original.Split('\n');
        int count = old.Length - 1, crlf = 0;
        for (int i = 0; i < count; i++)
            if (old[i].EndsWith('\r')) crlf++;
        if (crlf == count) return text.Replace("\n", "\r\n");

        // Follow the same prefix-first convention as UnifiedDiff, even with duplicate lines.
        var lines = text.Split('\n');
        var preferred = crlf * 2 > count || crlf * 2 == count && old[0].EndsWith('\r') ? "\r\n" : "\n";
        var bodies = Normalize(original).Split('\n');
        var endings = new string?[lines.Length - 1];
        void Keep(int i, int j) => endings[j] = old[i].EndsWith('\r') ? "\r\n" : "\n";

        // Hirschberg's algorithm aligns unchanged lines in order, even when an
        // insertion duplicates part of a later block. No quadratic table is needed.
        void Align(int start, int end, int first, int last)
        {
            while (start < end && first < last && bodies[start] == lines[first]) Keep(start++, first++);
            while (end > start && last > first && bodies[end - 1] == lines[last - 1]) Keep(--end, --last);
            if (start == end || first == last) return;
            if (end == start + 1)
            {
                int j = Array.IndexOf(lines, bodies[start], first, last - first);
                if (j >= 0) Keep(start, j);
                return;
            }

            int mid = start + (end - start) / 2;
            var left = Scores(bodies.AsSpan(start, mid - start), lines.AsSpan(first, last - first), false);
            var right = Scores(bodies.AsSpan(mid, end - mid), lines.AsSpan(first, last - first), true);
            int best = 0, split = first;
            for (int j = first; j <= last; j++)
            {
                int score = left[j - first] + right[last - j];
                if (score > best) { best = score; split = j; }
            }
            if (best == 0) return;
            Align(start, mid, first, split);
            Align(mid, end, split, last);
        }

        Align(0, count, 0, endings.Length);
        var result = new StringBuilder(text.Length);
        for (int i = 0; i < endings.Length; i++)
            result.Append(lines[i]).Append(endings[i] ?? preferred);
        return result.Append(lines[^1]).ToString();
    }

    // Longest common subsequence lengths for every prefix (or suffix) of the new
    // lines. Each bit marks a column where the length increases. Process 64 columns
    // at a time so thousands of identical lines don't require a match per pair.
    private static int[] Scores(ReadOnlySpan<string> before, ReadOnlySpan<string> after, bool reverse)
    {
        var positions = new Dictionary<string, List<(int Word, ulong Mask)>>();
        for (int j = 0; j < after.Length; j++)
        {
            var line = after[reverse ? after.Length - 1 - j : j];
            if (!positions.TryGetValue(line, out var columns)) positions[line] = columns = new();
            int word = j / 64;
            ulong bit = 1UL << (j % 64);
            if (columns.Count > 0 && columns[^1].Word == word)
                columns[^1] = (word, columns[^1].Mask | bit);
            else columns.Add((word, bit));
        }
        var bits = new ulong[(after.Length + 63) / 64];
        for (int i = 0; i < before.Length; i++)
        {
            if (!positions.TryGetValue(before[reverse ? before.Length - 1 - i : i], out var columns)) continue;
            // Bit-parallel LCS recurrence. Subtraction selects the first available
            // match in each interval between increases in the previous row.
            ulong carry = 1, borrow = 0;
            int k = 0;
            for (int w = 0; w < bits.Length; w++)
            {
                ulong x = bits[w], y = (x << 1) | carry;
                carry = x >> 63;
                if (k < columns.Count && columns[k].Word == w) x |= columns[k++].Mask;
                bits[w] = x & ~unchecked(x - y - borrow);
                borrow = x < y || (x == y && borrow != 0) ? 1UL : 0;
            }
        }
        var scores = new int[after.Length + 1];
        for (int j = 0; j < after.Length; j++)
            scores[j + 1] = scores[j] + (int)((bits[j / 64] >> (j % 64)) & 1);
        return scores;
    }
}
