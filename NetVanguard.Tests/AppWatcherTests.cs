using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NetVanguard.Daemon.Services;

namespace NetVanguard.Tests;

public class AppWatcherTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task The_service_stops_when_the_app_is_ended()
    {
        using var app = StartWaitingProcess();
        var lifetime = new FakeLifetime();
        using var watcher = CreateWatcher(app.Id, lifetime);
        await watcher.StartAsync(CancellationToken.None);
        Assert.False(lifetime.StopRequested.IsCompleted);

        app.Kill();

        await lifetime.StopRequested.WaitAsync(Limit);
    }

    [Fact]
    public async Task The_service_stops_when_the_app_has_already_ended()
    {
        using var app = StartWaitingProcess();
        int processId = app.Id;
        app.Kill();
        await app.WaitForExitAsync();
        app.Dispose();
        var lifetime = new FakeLifetime();
        using var watcher = CreateWatcher(processId, lifetime);

        await watcher.StartAsync(CancellationToken.None);

        await lifetime.StopRequested.WaitAsync(Limit);
    }

    [Fact]
    public async Task A_service_started_without_an_app_keeps_running()
    {
        var lifetime = new FakeLifetime();
        using var watcher = CreateWatcher(null, lifetime);

        await watcher.StartAsync(CancellationToken.None);
        await watcher.ExecuteTask!.WaitAsync(Limit);

        Assert.False(lifetime.StopRequested.IsCompleted);
    }

    private static AppWatcher CreateWatcher(int? processId, IHostApplicationLifetime lifetime)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [AppWatcher.ProcessIdSetting] = processId?.ToString() })
            .Build();
        return new AppWatcher(configuration, lifetime, NullLogger<AppWatcher>.Instance);
    }

    // Waits for input that never comes, so it runs until the test ends it.
    private static Process StartWaitingProcess() => Process.Start(new ProcessStartInfo("cmd.exe", "/k")
    {
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        CreateNoWindow = true
    })!;

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        private readonly TaskCompletionSource _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task StopRequested => _stop.Task;
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => _stop.TrySetResult();
    }
}
