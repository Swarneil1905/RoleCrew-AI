using System.Globalization;

namespace RoleCrew.Host;

/// <summary>Writes unexpected core failures to logs/core-yyyyMMdd.log in the profile folder, scrubbed of saved secrets, and keeps seven days.</summary>
public sealed class CoreLog(string profilePath, Func<string, string> scrub, Func<DateTimeOffset>? clock = null)
{
    private readonly object gate = new();
    private readonly Func<DateTimeOffset> now = clock ?? (() => DateTimeOffset.Now);
    public string Folder { get; } = Path.Combine(profilePath, "logs");

    public void Failure(string action, Exception error)
    {
        try
        {
            var at = now();
            var text = scrub($"{at.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)} {action} failed{Environment.NewLine}{error}{Environment.NewLine}");
            lock (gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(Path.Combine(Folder, $"core-{at:yyyyMMdd}.log"), text);
                foreach (var old in Directory.EnumerateFiles(Folder, "core-*.log"))
                    if (File.GetLastWriteTimeUtc(old) < at.UtcDateTime.AddDays(-7)) File.Delete(old);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* A full or locked disk must not take the core down. */ }
    }
}
