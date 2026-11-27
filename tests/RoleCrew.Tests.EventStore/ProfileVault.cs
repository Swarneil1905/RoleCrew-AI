using System.Text;
using RoleCrew.EventStore;
using RoleCrew.Runtimes.Model;

internal static partial class Program
{
    private static void ProfileVault()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var profile = new TemporaryFolder();
        using var other = new TemporaryFolder();
        var vault = new ProfileCredentials(profile.Path);
        var key = "sample-" + Guid.NewGuid().ToString("N");
        var nextKey = "rotated-" + Guid.NewGuid().ToString("N");
        const string connection = "fixture";
        try
        {
            Check(vault.Read(connection) is null, "fresh profile has no provider key");
            vault.Write(connection, key);
            Check(new ProfileCredentials(profile.Path).Read(connection) == key, "Windows key survives reopening the profile");
            Check(new ProfileCredentials(other.Path).Read(connection) is null, "keys are isolated by profile");
            var db = new SqliteEventStore(Path.Combine(profile.Path, "vault.db"), redact: vault.Scrub);
            db.Append(Run, 0, Creation());
            vault.Write(connection, nextKey);
            db.Append(Run, 2, Event("vault-message", "message.user_posted", new { to = "all", text = nextKey }));
            Check(vault.Scrub("key=" + nextKey) == "key=[REDACTED]", "current provider keys are removed from prompt text");
            Check(db.Read(Run).Last().Data.Payload.GetProperty("text").GetString() == "[REDACTED]", "event replay exposes only redacted text");
            foreach (var file in Directory.GetFiles(profile.Path))
            {
                var bytes = Encoding.UTF8.GetString(File.ReadAllBytes(file));
                Check(!bytes.Contains(key) && !bytes.Contains(nextKey), "profile files contain neither planted key");
            }
        }
        finally { vault.Delete(connection); }
        vault.Delete(connection);
        Check(vault.Read(connection) is null, "deleting the disposable key is idempotent");
    }
}

