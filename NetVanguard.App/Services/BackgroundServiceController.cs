using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using NetVanguard.Core.Storage;

namespace NetVanguard.App.Services;

public enum BackgroundServiceState
{
    Stopped,
    Starting,
    Running,
    Stopping
}

/// <summary>
/// Starts, stops and watches the daemon process. Use from the UI thread only.
/// </summary>
public sealed class BackgroundServiceController
{
    private const string ProcessName = "NetVanguard.Daemon";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StartupCheck = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(8);

    private readonly ICommandClientService _commandClient;
    private readonly ILogger<BackgroundServiceController> _logger;
    private readonly DispatcherQueueTimer _checkTimer;

    public BackgroundServiceController(ICommandClientService commandClient, ILogger<BackgroundServiceController> logger, DispatcherQueue dispatcher)
    {
        _commandClient = commandClient;
        _logger = logger;
        _checkTimer = dispatcher.CreateTimer();
        _checkTimer.Interval = CheckInterval;
        _checkTimer.Tick += (_, _) => CheckProcess();
    }

    public BackgroundServiceState State { get; private set; } = BackgroundServiceState.Stopped;

    /// <summary>Why the last start failed, or null.</summary>
    public string? StartProblem { get; private set; }

    public event EventHandler? StateChanged;

    /// <summary>Raised when the service ends without this app having asked it to.</summary>
    public event EventHandler? StoppedUnexpectedly;

    public async Task StartAsync()
    {
        if (State is BackgroundServiceState.Starting or BackgroundServiceState.Stopping) return;

        StartProblem = null;
        SetState(BackgroundServiceState.Starting);

        bool isRunning = IsProcessRunning() || await LaunchAsync();
        if (!isRunning) StartProblem ??= "The background service closed right after starting. The logs may say why.";

        SetState(isRunning ? BackgroundServiceState.Running : BackgroundServiceState.Stopped);
        _checkTimer.Start();
    }

    public async Task StopAsync()
    {
        if (State == BackgroundServiceState.Stopping) return;

        _checkTimer.Stop();
        SetState(BackgroundServiceState.Stopping);

        if (IsProcessRunning())
        {
            bool accepted = await _commandClient.RequestShutdownAsync();
            if (!accepted || !await WaitForExitAsync()) await KillAsync();
        }

        SetState(IsProcessRunning() ? BackgroundServiceState.Running : BackgroundServiceState.Stopped);
    }

    public async Task RestartAsync()
    {
        await StopAsync();
        await StartAsync();
    }

    private void SetState(BackgroundServiceState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CheckProcess()
    {
        if (State is BackgroundServiceState.Starting or BackgroundServiceState.Stopping) return;

        bool isRunning = IsProcessRunning();
        bool wasRunning = State == BackgroundServiceState.Running;
        if (isRunning == wasRunning) return;

        SetState(isRunning ? BackgroundServiceState.Running : BackgroundServiceState.Stopped);
        if (!isRunning)
        {
            _logger.LogError("The background service stopped unexpectedly.");
            StoppedUnexpectedly?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task<bool> LaunchAsync()
    {
        if (!DataFolder.Current.IsAvailable)
        {
            StartProblem = $"The data folder {DataFolder.Current.Root} cannot be opened. Connect its drive, or choose another folder in Settings.";
            return false;
        }

        var path = FindExecutable();
        if (path == null)
        {
            StartProblem = "The background service is missing from this installation.";
            _logger.LogError("{ServiceExecutable}.exe was not found near {AppFolder}.", ProcessName, AppContext.BaseDirectory);
            return false;
        }

        try
        {
            // The app is already elevated, and the service inherits that.
            using var service = Process.Start(new ProcessStartInfo
            {
                FileName = path,
                Arguments = $"--AppProcessId {Environment.ProcessId}", // The service stops when this process ends.
                WorkingDirectory = Path.GetDirectoryName(path),
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (service == null) return false;

            // A service that cannot start exits almost immediately.
            await Task.Delay(StartupCheck);
            if (service.HasExited)
            {
                _logger.LogError("The background service exited with code {ExitCode} while starting.", service.ExitCode);
                return false;
            }

            _logger.LogInformation("Started the background service (PID {ServicePid}).", service.Id);
            return true;
        }
        catch (Win32Exception ex)
        {
            StartProblem = $"Windows could not start the background service: {ex.Message}";
            _logger.LogError(ex, "Could not start the background service at {ServicePath}.", path);
            return false;
        }
    }

    private static async Task<bool> WaitForExitAsync()
    {
        var waited = Stopwatch.StartNew();
        while (IsProcessRunning())
        {
            if (waited.Elapsed > ShutdownTimeout) return false;
            await Task.Delay(100);
        }
        return true;
    }

    private async Task KillAsync()
    {
        _logger.LogWarning("The background service did not stop when asked, so it is being ended.");
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                try
                {
                    process.Kill();
                    await process.WaitForExitAsync();
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    _logger.LogError(ex, "Could not end the background service (PID {ServicePid}).", process.Id);
                }
            }
        }
    }

    private static bool IsProcessRunning()
    {
        var processes = Process.GetProcessesByName(ProcessName);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private static string? FindExecutable()
    {
        var appFolder = AppContext.BaseDirectory;
        List<string> folders = [Path.Combine(appFolder, "..", "daemon"), appFolder];
#if DEBUG
        // Only in development: outside the installation, any program could put its own file there to run as administrator.
        // The app's output is one folder deeper when it is built for a named platform.
        var repository = Path.Combine(appFolder, "..", "..", "..", "..", "..");
        var daemonOutput = Path.Combine(ProcessName, "bin", "Debug", "net10.0");
        folders.Add(Path.Combine(repository, daemonOutput));
        folders.Add(Path.Combine(repository, "..", daemonOutput));
#endif

        return folders.Select(folder => Path.GetFullPath(Path.Combine(folder, $"{ProcessName}.exe"))).FirstOrDefault(File.Exists);
    }
}
