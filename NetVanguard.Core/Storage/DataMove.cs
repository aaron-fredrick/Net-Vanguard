namespace NetVanguard.Core.Storage;

/// <summary>Moves the data to another folder. Only while neither the app nor the service has a file open in it.</summary>
public static class DataMove
{
    /// <summary>Returns why the data cannot be moved there, or null when it can.</summary>
    public static string? FindProblem(DataFolder from, DataFolder to)
    {
        if (string.Equals(from.Root, to.Root, StringComparison.OrdinalIgnoreCase)) return "The data is already in this folder.";

        // The service runs as administrator, which does not see the user's network drives. Other drives can be unplugged.
        bool isLocal = !to.Root.StartsWith(@"\\") && new DriveInfo(Path.GetPathRoot(to.Root)!).DriveType == DriveType.Fixed;
        if (!isLocal) return "Choose a folder on a drive inside this PC.";
        if (!SecureDirectory.SupportsPermissions(to.Root)) return "Choose a drive formatted as NTFS, so that your history can be protected.";
        if (Directory.Exists(to.Root) && Directory.EnumerateFileSystemEntries(to.Root).Any()) return $"{to.Root} already contains files.";
        return null;
    }

    /// <summary>Returns false when it worked but the old copy could not be deleted. When it throws, the old folder is still complete and in use.</summary>
    public static bool Run(DataFolder from, DataFolder to, Action saveChoice)
    {
        if (FindProblem(from, to) is { } problem) throw new IOException(problem);

        try
        {
            SecureDirectory.EnsureExists(to.Root);
            CopyFiles(from.Database, to.Database);
            CopyFiles(from.Logs, to.Logs);
            saveChoice();
        }
        catch
        {
            TryDelete(to);
            throw;
        }

        return TryDelete(from);
    }

    private static void CopyFiles(string from, string to)
    {
        if (!Directory.Exists(from)) return;

        SecureDirectory.EnsureExists(to);
        foreach (var file in Directory.EnumerateFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }

    private static bool TryDelete(DataFolder folder)
    {
        try
        {
            foreach (var part in new[] { folder.Database, folder.Logs })
                if (Directory.Exists(part)) Directory.Delete(part, recursive: true);

            if (Directory.Exists(folder.Root) && !Directory.EnumerateFileSystemEntries(folder.Root).Any()) Directory.Delete(folder.Root);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
