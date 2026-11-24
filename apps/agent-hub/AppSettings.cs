using System.Text.Json;

namespace LocalMind.AgentHub;

/// <summary>Preferences that belong to the app profile, not to a workspace: they apply before any workspace is open. Panel sizes stay in the per-workspace layout.</summary>
public sealed record AppSettings(string Theme = "System", double TextSize = 1.0)
{
    public static readonly AppSettings Default = new();

    /// <summary>Anything the profile file holds that this build does not offer falls back to the default, so a hand-edited or newer file cannot break the window.</summary>
    public AppSettings Valid() => new(Appearance.ThemeNames.Contains(Theme) ? Theme : Default.Theme, Appearance.Scales.Contains(TextSize) ? TextSize : Default.TextSize);
}

/// <summary>One <c>settings.json</c> in the active profile folder (<c>--profile</c> picks another). A missing or unreadable file means the defaults.</summary>
public static class AppSettingsStore
{
    public static string FilePath => Path.Combine(LaunchOptions.DataRoot, "settings.json");

    public static AppSettings Load()
    {
        try { return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? AppSettings.Default).Valid(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return AppSettings.Default; }
    }

    /// <summary>Best effort, like the layout: a preference that cannot be saved is still applied for this run. Returns false so the page can say so.</summary>
    public static bool Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(LaunchOptions.DataRoot);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings.Valid()));
            File.Move(temp, FilePath, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
