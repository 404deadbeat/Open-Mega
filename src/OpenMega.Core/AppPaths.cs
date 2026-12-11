namespace OpenMega.Core;

/// <summary>
/// Where OpenMega keeps its data. Order of preference:
/// 1. OPENMEGA_HOME environment variable
/// 2. F:\OpenMega\Data (the project home, when that drive/folder exists)
/// 3. %LOCALAPPDATA%\OpenMega
/// Nothing is ever written into the Polymega folders.
/// </summary>
public sealed class AppPaths
{
    public string DataRoot { get; }
    public string DatabaseFile => Path.Combine(DataRoot, "openmega.db");
    public string ProfilesRoot => Path.Combine(DataRoot, "Profiles");
    public string ArtworkRoot => Path.Combine(DataRoot, "Artwork");
    public string LogsRoot => Path.Combine(DataRoot, "Logs");

    public AppPaths(string? dataRoot = null)
    {
        DataRoot = dataRoot ?? ResolveDefault();
        foreach (var dir in new[] { DataRoot, ProfilesRoot, ArtworkRoot, LogsRoot })
            Directory.CreateDirectory(dir);
    }

    public string ProfileFolder(long profileId)
    {
        var dir = Path.Combine(ProfilesRoot, profileId.ToString());
        Directory.CreateDirectory(Path.Combine(dir, "Saves"));
        Directory.CreateDirectory(Path.Combine(dir, "Screenshots"));
        return dir;
    }

    private static string ResolveDefault()
    {
        var env = Environment.GetEnvironmentVariable("OPENMEGA_HOME");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        if (Directory.Exists(@"F:\OpenMega")) return @"F:\OpenMega\Data";
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenMega");
    }
}
