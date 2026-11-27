using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RoleCrew.Host;

public static class PipeFraming
{
    public const int MaxBytes = 1024 * 1024;
    public static async Task<JsonElement?> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new List<byte>();
        var next = new byte[1];
        while (true)
        {
            if (await stream.ReadAsync(next, ct) == 0)
            {
                if (header.Count == 0) return null;
                throw new IOException("Truncated frame header.");
            }
            header.Add(next[0]);
            if (header.Count > 128) throw new IOException("Frame header too long.");
            if (header.Count >= 4 && header.TakeLast(4).SequenceEqual(new byte[] {13,10,13,10})) break;
        }
        var text = Encoding.ASCII.GetString(header.ToArray());
        const string prefix = "Content-Length: ";
        if (!text.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(text[prefix.Length..^4], NumberStyles.None, CultureInfo.InvariantCulture, out var length) ||
            length < 1 || length > MaxBytes) throw new IOException("Invalid frame length.");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, ct);
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }
    public static async Task WriteAsync(Stream stream, object value, SemaphoreSlim gate, CancellationToken ct, CancellationToken? waitToken = null)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(value, RoleCrew.Protocol.ProtocolWire.Options);
        if (body.Length > MaxBytes) throw new IOException("Frame too large.");
        var header = Encoding.ASCII.GetBytes("Content-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n");
        await gate.WaitAsync(waitToken ?? ct);
        try { await stream.WriteAsync(header, ct); await stream.WriteAsync(body, ct); await stream.FlushAsync(ct); }
        finally { gate.Release(); }
    }
}
