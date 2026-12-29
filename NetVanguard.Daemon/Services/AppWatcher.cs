using System.Diagnostics;

namespace NetVanguard.Daemon.Services;

/// <summary>
/// Stops the service when the app that started it ends for any reason. Otherwise a crash of the app would leave
/// the service running as administrator with no tray icon to show or control it.
/// </summary>
public sealed class AppWatcher(IConfiguration configuration, IHostApplicationLifetime lifetime, ILogger<AppWatcher> logger) : BackgroundService
{
    /// <summary>The setting that holds the app's process ID. Without it, the service runs on its own.</summary>
    public const string ProcessIdSetting = "AppProcessId";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (configuration.GetValue<int?>(ProcessIdSetting) is not int processId) return;

        try
        {
            using var app = Process.GetProcessById(processId);
            await app.WaitForExitAsync(stoppingToken);
        }
        catch (ArgumentException)
        {
            // The app ended before the service finished starting.
        }

        logger.LogWarning("The app (PID {AppPid}) is no longer running, so the service is stopping too.", processId);
        lifetime.StopApplication();
    }
}
