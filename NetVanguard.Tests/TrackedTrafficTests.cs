using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Tests;

/// <summary>What the service remembers while it runs for days: the right app for each process, and no more than it needs.</summary>
public sealed class TrackedTrafficTests : IDisposable
{
    private readonly Mock<IEtwMonitorService> _capture = new();
    private readonly FakeProcesses _processes = new();
    private readonly ManualClock _clock = new();
    private readonly TrafficAggregationService _service;
    private TrafficUpdateMessage _lastUpdate = new();

    public TrackedTrafficTests()
    {
        _service = new TrafficAggregationService(_capture.Object, _processes, Mock.Of<IStatisticsService>(),
            Mock.Of<ILimitStore>(store => store.Load() == Array.Empty<TrafficLimitConfiguration>()),
            NullLogger<TrafficAggregationService>.Instance, _clock);
        _service.OnTrafficUpdated += (_, update) => _lastUpdate = update;
    }

    [Fact]
    public void A_reused_process_number_is_not_counted_towards_the_closed_apps_quota()
    {
        _service.SetLimit(new TrafficLimitConfiguration { TargetName = "game", DataQuotaBytes = 1000 });
        _processes.Start(7, "game");
        Capture(7, 600);

        _processes.Start(7, "browser");
        Capture(7, 5000);

        Assert.Equal(600, Assert.Single(_service.GetLimits()).QuotaUsedBytes);
        var app = Assert.Single(_lastUpdate.Applications);
        Assert.Equal(("browser", 5000L, null), (app.ProcessName, app.BytesReceived, app.DataQuotaBytes));
    }

    [Fact]
    public void A_protected_process_does_not_inherit_the_closed_app_that_had_its_number()
    {
        _processes.Start(7, "game");
        Capture(7, 600);
        _processes.StartProtected(7);
        Capture(7, 5000);
        Capture(7, 50);

        var app = Assert.Single(_lastUpdate.Applications);
        Assert.Equal(("Unknown", 5050L), (app.ProcessName, app.BytesReceived));
    }

    [Fact]
    public void A_process_whose_start_time_windows_hides_is_not_an_earlier_app()
    {
        const int windowsKernel = 4; // Its start time is hidden, at least without administrator rights.
        var mapper = new ProcessMapperService();

        Assert.True(mapper.HasEnded(new NetworkApplication { ProcessId = windowsKernel, ProcessStartTime = DateTime.UnixEpoch }));
        Assert.False(mapper.HasEnded(mapper.ResolveApplication(windowsKernel)));
    }

    [Fact]
    public void The_last_traffic_of_a_closed_process_still_counts_as_its_own()
    {
        _processes.Start(7, "game");
        Capture(7, 600);
        _processes.Stop(7);
        Capture(7, 50);

        var app = Assert.Single(_lastUpdate.Applications);
        Assert.Equal(("game", 650L), (app.ProcessName, app.BytesReceived));
    }

    [Fact]
    public void Closed_processes_and_addresses_are_forgotten_after_an_hour_without_traffic()
    {
        _processes.Start(1, "closed");
        _processes.Start(2, "idle");
        _processes.Start(3, "busy");
        Capture(1, 10, "203.0.113.1");
        Capture(2, 10, "203.0.113.2");
        Capture(3, 10, "203.0.113.1");
        _processes.Stop(1);

        _clock.Advance(TimeSpan.FromMinutes(59));
        Capture(3, 10, "203.0.113.3");
        Assert.Equal(3, _lastUpdate.Applications.Count);

        _clock.Advance(TimeSpan.FromMinutes(2));
        Capture(3, 10, "203.0.113.3");

        Assert.Equal(["busy", "idle"], _lastUpdate.Applications.Select(app => app.ProcessName).Order());
        Assert.Equal("203.0.113.3", Assert.Single(_lastUpdate.Domains).RemoteIp);
        Assert.DoesNotContain("203.0.113.1", _lastUpdate.Applications.Single(app => app.ProcessName == "busy").ConnectedDomains);
    }

    [Fact]
    public void Only_the_most_recent_addresses_are_kept()
    {
        _processes.Start(1, "torrent");
        for (int i = 0; i < 1000; i++) Raise(1, 10, $"198.18.{i / 250}.{i % 250}");
        Drain();
        _clock.Advance(TimeSpan.FromSeconds(1));
        Capture(1, 10, "203.0.113.9");

        Assert.Equal(1000, _lastUpdate.Domains.Count);
        Assert.Contains(_lastUpdate.Domains, domain => domain.RemoteIp == "203.0.113.9");
    }

    [Fact]
    public void A_real_process_is_recognised_until_it_ends()
    {
        var mapper = new ProcessMapperService();
        using var process = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true })!;
        try
        {
            var app = mapper.ResolveApplication(process.Id);
            Assert.Equal(("PING", process.StartTime), (app.ProcessName.ToUpperInvariant(), app.ProcessStartTime));
            Assert.False(mapper.HasEnded(app));

            app.ProcessStartTime = process.StartTime.AddSeconds(-5); // An earlier process that had this number
            Assert.True(mapper.HasEnded(app));
        }
        finally
        {
            process.Kill();
            process.WaitForExit();
        }
    }

    [Fact]
    public void Statistics_write_only_what_changed_and_retry_after_a_failure()
    {
        string folder = Directory.CreateTempSubdirectory("netvanguard-tests-").FullName;
        string database = Path.Combine(folder, "stats.db");
        try
        {
            using (var statistics = new SqliteStatisticsService(database))
            {
                statistics.UpdateProcessStats("chrome", 1, 2, 3, 4, 0);
                statistics.UpdateDomainStats("203.0.113.1", 5, 6, 7, 8, 0);
                statistics.Save();

                Execute(database, "DELETE FROM DomainStats; ALTER TABLE ProcessStats RENAME TO Hidden");
                statistics.UpdateProcessStats("chrome", 10, 20, 1, 50, 0);
                Assert.Throws<SqliteException>(statistics.Save);
                Execute(database, "ALTER TABLE Hidden RENAME TO ProcessStats");
                statistics.Save();
            }

            using var reopened = new SqliteStatisticsService(database);
            Assert.Equal((11, 22, 3, 50, 0), reopened.GetProcessLifetimeStats("chrome"));
            Assert.Equal(default, reopened.GetDomainLifetimeStats("203.0.113.1")); // Unchanged, so not written again
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }

    public void Dispose() => _service.Dispose();

    private void Capture(int processId, int bytes, string remoteAddress = "203.0.113.1")
    {
        Raise(processId, bytes, remoteAddress);
        Drain();
    }

    private void Raise(int processId, int bytes, string remoteAddress) => _capture.Raise(c => c.OnTrafficCaptured += null,
        new NetworkTrafficEventArgs { ProcessId = processId, Size = bytes, IsReceive = true, SourceIp = remoteAddress, DestinationIp = "127.0.0.1" });

    private void Drain() => typeof(TrafficAggregationService)
        .GetMethod("DrainBufferAndPublish", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(_service, null);

    private static void Execute(string database, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={database}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private sealed class FakeProcesses : IProcessMapperService
    {
        private readonly Dictionary<int, (string Name, DateTime? StartTime)> _running = new();
        private int _started;

        public void Start(int processId, string name) => _running[processId] = (name, DateTime.UnixEpoch.AddSeconds(++_started));

        /// <summary>Starts a process that Windows hides the details of.</summary>
        public void StartProtected(int processId) => _running[processId] = ("Unknown", null);

        public void Stop(int processId) => _running.Remove(processId);

        public NetworkApplication ResolveApplication(int processId) => _running.TryGetValue(processId, out var process)
            ? new NetworkApplication { ProcessId = processId, ProcessName = process.Name, ProcessStartTime = process.StartTime }
            : new NetworkApplication { ProcessId = processId, ProcessName = "Unknown" };

        public bool HasEnded(NetworkApplication application) =>
            !_running.TryGetValue(application.ProcessId, out var process) || process.StartTime != application.ProcessStartTime;
    }
}
