namespace RoleCrew.Engine;

public sealed partial class RunService
{
    private readonly string exportDirectory;

    public string SaveLocalExport(string format, Action<Stream> write)
    {
        if (format is not ("otlp" or "transcript" or "replay")) throw new ArgumentException("Unknown local export format.");
        Directory.CreateDirectory(exportDirectory);
        var path = Path.Combine(exportDirectory, $"{Guid.NewGuid():N}.{format}.json");
        var temporary = path + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) write(file);
            File.Move(temporary, path);
            return path;
        }
        finally { File.Delete(temporary); }
    }
}
