using System.Diagnostics;

namespace NetVanguard.Daemon.Services;

public interface IWindowsPowerShell
{
    /// <summary>
    /// Runs a fixed script and returns its output. Pass anything that varies in <paramref name="values"/>, which the
    /// script reads as <c>$env:Name</c>. Text added to the script itself could run as a command, with administrator rights.
    /// </summary>
    /// <exception cref="InvalidOperationException">The script failed or took too long.</exception>
    string Run(string script, IReadOnlyDictionary<string, string> values);
}

public sealed class WindowsPowerShell(TimeSpan timeout) : IWindowsPowerShell
{
    /// <summary>Short enough that a script which hangs does not keep the service from stopping.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    // Only modules that come with Windows. Any program can put one in the user's own module folder.
    private const string Preparation = "$ErrorActionPreference = 'Stop'; $env:PSModulePath = \"$PSHOME\\Modules\"; ";
    private static readonly string Folder = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0");

    public string Run(string script, IReadOnlyDictionary<string, string> values)
    {
        var startInfo = new ProcessStartInfo(Path.Combine(Folder, "powershell.exe"),
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", Preparation + script])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var (name, value) in values) startInfo.Environment[name] = value;

        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException($"PowerShell did not finish within {timeout.TotalSeconds} seconds.");
        }

        if (process.ExitCode != 0) throw new InvalidOperationException(error.GetAwaiter().GetResult().Trim());
        return output.GetAwaiter().GetResult();
    }
}
