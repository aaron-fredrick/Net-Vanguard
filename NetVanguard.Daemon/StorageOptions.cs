using NetVanguard.Core.Logging;

namespace NetVanguard.Daemon;

/// <summary>Where statistics and limits are kept: outside the program's folder, so replacing the program never touches them.</summary>
public sealed class StorageOptions
{
    private const string FileName = "netvanguard_stats.db";

    public string Directory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetVanguard", "data");

    /// <summary>Creates the folder, and brings across a database that an earlier version kept beside the program.</summary>
    public string PrepareDatabase()
    {
        SecureDirectory.EnsureExists(Directory);

        string path = Path.Combine(Directory, FileName);
        string earlierPath = Path.Combine(AppContext.BaseDirectory, FileName);
        if (!File.Exists(path) && File.Exists(earlierPath)) File.Copy(earlierPath, path);
        return path;
    }
}
