namespace RoleCrew.Domain;

// Snapshotted by the owner at launch. Missing fields in older runs keep the previous consent flow.
public static class ModelConsent
{
    public static string? Read(System.Text.Json.JsonElement created) =>
        created.TryGetProperty("modelApproval", out var value) ? value.GetString() : null;

    public static bool Allows(string? mode, string provider, string endpoint, string model) =>
        mode == "never" || (mode == "cloudOnly" && IsLocal(provider, endpoint, model));

    public static bool IsLocal(string provider, string endpoint, string model) =>
        provider == "ollama" &&
            !model.Contains("cloud", StringComparison.OrdinalIgnoreCase) &&
            Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" &&
            uri.IsLoopback && string.IsNullOrEmpty(uri.UserInfo);
}
