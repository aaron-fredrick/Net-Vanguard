using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace NetVanguard.App.Services;

/// <summary>
/// Opens the app in the tray when the user signs in. A scheduled task, because Windows does not start apps
/// that need administrator rights from the normal startup list.
/// </summary>
public static class StartupTask
{
    public const string BackgroundArgument = "--background";
    private const string TaskName = "Net-Vanguard";
    private static readonly XNamespace TaskSchema = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>
    /// False when programs without administrator rights may be able to replace the app, which would then start with those rights.
    /// </summary>
    public static bool IsInProtectedFolder => new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
        .Any(folder => AppPath.StartsWith(Environment.GetFolderPath(folder) + @"\", StringComparison.OrdinalIgnoreCase));

    private static string AppPath => Environment.ProcessPath!;

    /// <summary>False as well when the task starts a copy of the app in another folder.</summary>
    public static async Task<bool> IsEnabledAsync()
    {
        var (exitCode, output) = await RunSchtasksAsync("/Query", "/TN", TaskName, "/XML");
        if (exitCode != 0) return false;

        int start = output.IndexOf("<Task", StringComparison.Ordinal);
        if (start < 0) return false;
        var command = XElement.Parse(output[start..]).Descendants(TaskSchema + "Command").FirstOrDefault()?.Value;
        return string.Equals(command?.Trim('"'), AppPath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns why the change failed, or null when it worked.</summary>
    public static async Task<string?> SetEnabledAsync(bool enabled)
    {
        var (exitCode, output) = enabled ? await CreateAsync() : await RunSchtasksAsync("/Delete", "/TN", TaskName, "/F");
        return exitCode == 0 ? null : output.Trim();
    }

    private static async Task<(int ExitCode, string Output)> CreateAsync()
    {
        string definitionPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xml");
        string definition = CreateDefinition(AppPath, WindowsIdentity.GetCurrent().User!.Value);
        try
        {
            await File.WriteAllTextAsync(definitionPath, definition, Encoding.Unicode);

            // Held open so that no other program can change it before Windows reads it.
            await using var locked = new FileStream(definitionPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new StreamReader(locked, Encoding.Unicode);
            if (await reader.ReadToEndAsync() != definition) return (-1, "The startup task file was changed by another program.");

            return await RunSchtasksAsync("/Create", "/TN", TaskName, "/XML", definitionPath, "/F");
        }
        finally
        {
            File.Delete(definitionPath);
        }
    }

    // By default Windows would end the task after three days and skip it on battery power.
    private static string CreateDefinition(string appPath, string userId) => "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
        new XElement(TaskSchema + "Task", new XAttribute("version", "1.2"),
            new XElement(TaskSchema + "RegistrationInfo", new XElement(TaskSchema + "Description", "Starts Net-Vanguard when you sign in.")),
            new XElement(TaskSchema + "Triggers", new XElement(TaskSchema + "LogonTrigger", new XElement(TaskSchema + "UserId", userId))),
            new XElement(TaskSchema + "Principals", new XElement(TaskSchema + "Principal", new XAttribute("id", "Author"),
                new XElement(TaskSchema + "UserId", userId),
                new XElement(TaskSchema + "LogonType", "InteractiveToken"),
                new XElement(TaskSchema + "RunLevel", "HighestAvailable"))),
            new XElement(TaskSchema + "Settings",
                new XElement(TaskSchema + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(TaskSchema + "DisallowStartIfOnBatteries", false),
                new XElement(TaskSchema + "StopIfGoingOnBatteries", false),
                new XElement(TaskSchema + "ExecutionTimeLimit", "PT0S"),
                new XElement(TaskSchema + "Priority", 5)),
            new XElement(TaskSchema + "Actions", new XAttribute("Context", "Author"), new XElement(TaskSchema + "Exec",
                new XElement(TaskSchema + "Command", appPath),
                new XElement(TaskSchema + "Arguments", BackgroundArgument),
                new XElement(TaskSchema + "WorkingDirectory", Path.GetDirectoryName(appPath)))));

    private static async Task<(int ExitCode, string Output)> RunSchtasksAsync(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, process.ExitCode == 0 ? await output : await error);
    }
}
