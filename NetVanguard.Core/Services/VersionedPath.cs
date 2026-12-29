using System.Text.RegularExpressions;

namespace NetVanguard.Core.Services;

/// <summary>
/// Recognizes an app that moves to a new folder with every update, such as Discord\app-1.0.9001\Discord.exe.
/// </summary>
public static partial class VersionedPath
{
    /// <summary>True when the paths differ only by the version numbers in their folder names.</summary>
    public static bool IsSameApp(string path, string otherPath) =>
        string.Equals(RemoveVersions(path), RemoveVersions(otherPath), StringComparison.OrdinalIgnoreCase);

    public static bool HasVersion(string path) => RemoveVersions(path) != path;

    private static string RemoveVersions(string path)
    {
        int fileName = path.LastIndexOf('\\') + 1;
        return Version().Replace(path[..fileName], "*") + path[fileName..];
    }

    // At least one dot, so that folders such as "Python311" or "Program Files (x86)" keep their own identity.
    [GeneratedRegex(@"\d+(\.\d+)+")]
    private static partial Regex Version();
}
