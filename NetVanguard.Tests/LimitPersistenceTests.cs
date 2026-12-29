using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Tests;

/// <summary>Uses the real database, and a new service for each "restart".</summary>
public sealed class LimitPersistenceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("netvanguard-tests-").FullName;
    private readonly Mock<IEtwMonitorService> _capture = new();
    private TrafficUpdateMessage _lastUpdate = new();

    [Fact]
    public void Quota_usage_covers_every_process_and_survives_a_restart()
    {
        using (var service = Start())
        {
            service.SetLimit(Quota("Chrome.exe", 1000));
            Capture(service, processId: 1, 300);
            Capture(service, processId: 2, 300);
            Assert.All(_lastUpdate.Applications, app => Assert.Equal(600, app.QuotaUsedBytes));
        }

        using var restarted = Start();
        var limit = Assert.Single(restarted.GetLimits());
        Assert.Equal(("Chrome", 1000L, 600L, false), (limit.TargetName, limit.DataQuotaBytes, limit.QuotaUsedBytes, limit.IsQuotaExceeded));

        Capture(restarted, processId: 9, 400);
        Assert.True(Assert.Single(restarted.GetLimits()).IsQuotaExceeded);
        Assert.Equal((1000L, 1000L), (_lastUpdate.Applications[0].QuotaUsedBytes, _lastUpdate.Applications[0].DataQuotaBytes));
    }

    [Fact]
    public void Raising_a_quota_keeps_the_usage_but_a_new_quota_starts_at_zero()
    {
        using var service = Start();
        service.SetLimit(Quota("chrome", 1000));
        Capture(service, 1, 700);

        service.SetLimit(Quota("chrome", 2000));
        Assert.Equal(700, Assert.Single(service.GetLimits()).QuotaUsedBytes);

        service.DeleteLimit(LimitTargetType.Process, "CHROME.exe");
        service.SetLimit(Quota("chrome", 2000));
        Assert.Equal(0, Assert.Single(service.GetLimits()).QuotaUsedBytes);
    }

    [Fact]
    public void A_deleted_limit_stays_deleted_after_a_restart()
    {
        using (var service = Start())
        {
            service.SetLimit(Quota("chrome", 1000));
            Capture(service, 1, 10);
            service.DeleteLimit(LimitTargetType.Process, "chrome");
            Capture(service, 1, 10);
            Assert.Null(_lastUpdate.Applications[0].DataQuotaBytes);
        }

        using var restarted = Start();
        Assert.Empty(restarted.GetLimits());
    }

    [Fact]
    public void Only_an_exceeded_quota_is_restarted()
    {
        using var service = Start();
        service.SetLimit(Quota("chrome", 1000));
        Capture(service, 1, 999);
        service.RestartExceededQuota("chrome");
        Assert.Equal(999, Assert.Single(service.GetLimits()).QuotaUsedBytes);

        Capture(service, 1, 1);
        service.RestartExceededQuota("chrome");
        Assert.Equal(0, Assert.Single(service.GetLimits()).QuotaUsedBytes);
    }

    [Theory]
    [InlineData("127.0.0.1", "203.0.113.5")]
    [InlineData("203.0.113.5", "127.0.0.1")]
    [InlineData("::1", "2001:db8::5")]
    [InlineData("2001:db8::5", "::1")]
    public void The_remote_side_is_found_whichever_address_comes_first(string source, string destination)
    {
        using var service = Start();
        foreach (bool isReceive in new[] { true, false })
            _capture.Raise(c => c.OnTrafficCaptured += null, new NetworkTrafficEventArgs { ProcessId = 1, Size = 50, IsReceive = isReceive, SourceIp = source, DestinationIp = destination });
        Drain(service);

        var remote = Assert.Single(_lastUpdate.Domains);
        Assert.Equal((source.Contains('5') ? source : destination, 50L, 50L), (remote.RemoteIp, remote.BytesReceived, remote.BytesSent));
        Assert.Equal(50, Assert.Single(_lastUpdate.Adapters).BytesReceived);
    }

    private TrafficAggregationService Start()
    {
        var mapper = new Mock<IProcessMapperService>();
        mapper.Setup(m => m.GetOrResolveApplication(It.IsAny<int>())).Returns((int pid) => new NetworkApplication { ProcessId = pid, ProcessName = "chrome" });
        var service = new TrafficAggregationService(_capture.Object, mapper.Object, Mock.Of<IStatisticsService>(),
            new SqliteLimitStore(Path.Combine(_folder, "limits.db")), NullLogger<TrafficAggregationService>.Instance, TimeProvider.System);
        service.OnTrafficUpdated += (_, update) => _lastUpdate = update;
        return service;
    }

    private void Capture(TrafficAggregationService service, int processId, int bytes)
    {
        _capture.Raise(c => c.OnTrafficCaptured += null, new NetworkTrafficEventArgs { ProcessId = processId, Size = bytes, IsReceive = true });
        Drain(service);
    }

    private static void Drain(TrafficAggregationService service) =>
        typeof(TrafficAggregationService).GetMethod("DrainBufferAndPublish", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(service, null);

    private static TrafficLimitConfiguration Quota(string name, long bytes) => new() { TargetName = name, DataQuotaBytes = bytes };

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }
}
