using System.Text;

namespace RoleCrew.McpFraming;

// Shared by the stdio shim and named-pipe server. A read may include several lines.
internal sealed class BoundedMcpReader(TextReader reader)
{
    internal const int RequestLimit = 1024 * 1024;
    private readonly char[] buffer = new char[4096];
    private int offset;
    private int count;

    public async Task<string?> ReadAsync(int limit, CancellationToken ct, bool allowFinalLine = true)
    {
        var line = new StringBuilder();
        while (true)
        {
            if (offset == count)
            {
                count = await reader.ReadAsync(buffer.AsMemory(), ct);
                offset = 0;
                if (count == 0)
                    return allowFinalLine && line.Length is > 0 && line.Length <= limit ? line.ToString() : null;
            }
            var end = Array.IndexOf(buffer, '\n', offset, count - offset);
            var length = (end < 0 ? count : end) - offset;
            // Permit one trailing CR in addition to the payload. It may arrive before the LF.
            if (line.Length + length > limit + 1) throw new IOException("MCP frame exceeds its limit.");
            line.Append(buffer, offset, length);
            offset += length;
            if (line.Length > limit && line[^1] != '\r') throw new IOException("MCP frame exceeds its limit.");
            if (end < 0) continue;
            offset++;
            if (line.Length > 0 && line[^1] == '\r') line.Length--;
            return line.ToString();
        }
    }
}
