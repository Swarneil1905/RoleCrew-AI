using RoleCrew.Vault;

namespace RoleCrew.Runtimes.Model;

// Host composes provider connections through the model adapter; Vault stays below that boundary.
public sealed class ProfileCredentials(string profilePath)
{
    private readonly WindowsCredentialVault vault = new(profilePath);
    public string? Read(string connectionId) => vault.Read(connectionId);
    public void Write(string connectionId, string key) => vault.Write(connectionId, key);
    public void Delete(string connectionId) => vault.Delete(connectionId);
    public string Scrub(string text) => vault.Scrub(text);
    internal IReadOnlyList<string> SnapshotSecrets() => vault.SnapshotSecrets();
}

