using Microsoft.Win32;

namespace NetVanguard.Core.Storage;

/// <summary>Where traffic history, limits and logs are kept. The app and the service both find it here.</summary>
/// <param name="IsPortable">The data stays with the program, in the folder it was unpacked to.</param>
public sealed record DataFolder(string Root, bool IsPortable)
{
    /// <summary>Added to a folder the user chooses, so that nothing else in it is touched.</summary>
    private const string Name = "NetVanguard";
    /// <summary>Part of the portable download. It sits beside the folders of the app and the service.</summary>
    private const string PortableMarker = "portable.txt";
    // The installer writes this too. Only administrators can change it.
    private const string RegistryKey = @"Software\Net-Vanguard";
    private const string RegistryValue = "DataFolder";

    public static string DefaultRoot { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Name);

    public static DataFolder Current { get; } = Find(AppContext.BaseDirectory, ReadChosenRoot());

    public string Database => Path.Combine(Root, "data");
    public string Logs => Path.Combine(Root, "logs");

    /// <summary>False when its drive is missing, for example because it was unplugged.</summary>
    public bool IsAvailable => Directory.Exists(Path.GetPathRoot(Root));

    public static DataFolder Find(string programFolder, string? chosenRoot)
    {
        string unpackedFolder = Path.GetFullPath(Path.Combine(programFolder, ".."));
        return File.Exists(Path.Combine(unpackedFolder, PortableMarker))
            ? new DataFolder(unpackedFolder, IsPortable: true)
            : new DataFolder(chosenRoot ?? DefaultRoot, IsPortable: false);
    }

    public static DataFolder Inside(string chosenFolder)
    {
        string folder = Path.TrimEndingDirectorySeparator(chosenFolder);
        bool isNamed = string.Equals(Path.GetFileName(folder), Name, StringComparison.OrdinalIgnoreCase);
        return new DataFolder(isNamed ? folder : Path.Combine(folder, Name), IsPortable: false);
    }

    /// <summary>Makes this the folder to use from the next start. Needs administrator rights.</summary>
    public void SaveAsChosen()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();

        using var key = Registry.LocalMachine.CreateSubKey(RegistryKey);
        if (string.Equals(Root, DefaultRoot, StringComparison.OrdinalIgnoreCase)) key.DeleteValue(RegistryValue, throwOnMissingValue: false);
        else key.SetValue(RegistryValue, Root);
    }

    private static string? ReadChosenRoot()
    {
        if (!OperatingSystem.IsWindows()) return null;

        using var key = Registry.LocalMachine.OpenSubKey(RegistryKey);
        return key?.GetValue(RegistryValue) as string;
    }
}
