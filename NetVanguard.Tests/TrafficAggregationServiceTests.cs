using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Tests
{
    public class TrafficAggregationServiceTests
    {
        [Fact]
        public void Service_Aggregates_Traffic_Correctly()
        {
            // Arrange
            var mockEtwMonitor = new Mock<IEtwMonitorService>();
            var mockProcessMapper = new Mock<IProcessMapperService>();
            var mockStatsService = new Mock<IStatisticsService>();

            mockProcessMapper.Setup(m => m.GetOrResolveApplication(1234))
                .Returns(new NetworkApplication { ProcessId = 1234, ProcessName = "chrome" });

            var service = new TrafficAggregationService(mockEtwMonitor.Object, mockProcessMapper.Object, mockStatsService.Object, Mock.Of<ILimitStore>(l => l.Load() == Array.Empty<TrafficLimitConfiguration>()), NullLogger<TrafficAggregationService>.Instance, TimeProvider.System);

            TrafficUpdateMessage capturedMessage = null;
            service.OnTrafficUpdated += (s, msg) => capturedMessage = msg;

            // Start so we can capture things
            var cts = new CancellationTokenSource();
            service.StartAggregating();

            // Act
            mockEtwMonitor.Raise(m => m.OnTrafficCaptured += null, new NetworkTrafficEventArgs
            {
                ProcessId = 1234,
                Size = 1000,
                IsReceive = true,
                SourceIp = "1.1.1.1",
                DestinationIp = "192.168.1.10"
            });

            mockEtwMonitor.Raise(m => m.OnTrafficCaptured += null, new NetworkTrafficEventArgs
            {
                ProcessId = 1234,
                Size = 500,
                IsReceive = false,
                SourceIp = "192.168.1.10",
                DestinationIp = "1.1.1.1"
            });

            // Need to force drain buffer since it's a background loop
            var drainMethod = typeof(TrafficAggregationService).GetMethod("DrainBufferAndPublish", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            drainMethod.Invoke(service, null);

            // Assert
            Assert.NotNull(capturedMessage);
            Assert.Single(capturedMessage.Applications);
            var app = capturedMessage.Applications[0];
            Assert.Equal(1234, app.ProcessId);
            Assert.Equal(1000, app.BytesReceived);
            Assert.Equal(500, app.BytesSent);

            service.Dispose();
        }

        [Fact]
        public void Speed_is_measured_over_the_time_that_passed_and_drops_to_zero_when_idle()
        {
            var etwMonitor = new Mock<IEtwMonitorService>();
            var processMapper = new Mock<IProcessMapperService>();
            var time = new ManualTimeProvider();
            processMapper.Setup(m => m.GetOrResolveApplication(It.IsAny<int>())).Returns((int pid) => new NetworkApplication { ProcessId = pid, ProcessName = $"app{pid}" });
            using var service = new TrafficAggregationService(etwMonitor.Object, processMapper.Object, Mock.Of<IStatisticsService>(), Mock.Of<ILimitStore>(l => l.Load() == Array.Empty<TrafficLimitConfiguration>()), NullLogger<TrafficAggregationService>.Instance, time);
            var messages = new List<TrafficUpdateMessage>();
            var appSpeeds = new List<string>();
            service.OnTrafficUpdated += (_, message) =>
            {
                messages.Add(message);
                appSpeeds.Add(string.Join(", ", message.Applications.OrderBy(a => a.ProcessId).Select(a => $"{a.ProcessName}: {a.DownloadBytesPerSecond} down {a.UploadBytesPerSecond} up")));
            };
            var drain = typeof(TrafficAggregationService).GetMethod("DrainBufferAndPublish", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

            etwMonitor.Raise(m => m.OnTrafficCaptured += null, new NetworkTrafficEventArgs { ProcessId = 1, Size = 3000, IsReceive = true });
            etwMonitor.Raise(m => m.OnTrafficCaptured += null, new NetworkTrafficEventArgs { ProcessId = 2, Size = 1000, IsReceive = true });
            etwMonitor.Raise(m => m.OnTrafficCaptured += null, new NetworkTrafficEventArgs { ProcessId = 1, Size = 500, IsReceive = false });
            time.Timestamp += TimeSpan.FromSeconds(2).Ticks;
            drain.Invoke(service, null);

            time.Timestamp += TimeSpan.FromSeconds(1).Ticks;
            drain.Invoke(service, null);

            Assert.Equal([2000, 0], messages.Select(m => m.DownloadBytesPerSecond));
            Assert.Equal([250, 0], messages.Select(m => m.UploadBytesPerSecond));
            Assert.Equal(["app1: 1500 down 250 up, app2: 500 down 0 up", "app1: 0 down 0 up, app2: 0 down 0 up"], appSpeeds);
            Assert.Equal(3000, messages[1].Applications.Single(a => a.ProcessId == 1).BytesReceived);
        }

        private sealed class ManualTimeProvider : TimeProvider
        {
            public long Timestamp { get; set; }
            public override long TimestampFrequency => TimeSpan.TicksPerSecond;
            public override long GetTimestamp() => Timestamp;
        }

        [Fact]
        public async Task Updates_continue_after_saving_statistics_fails()
        {
            var etwMonitor = new Mock<IEtwMonitorService>();
            var processMapper = new Mock<IProcessMapperService>();
            var statistics = new Mock<IStatisticsService>();
            processMapper.Setup(m => m.GetOrResolveApplication(It.IsAny<int>())).Returns(new NetworkApplication { ProcessName = "chrome" });
            statistics.Setup(s => s.Save()).Throws(new IOException("disk full"));

            using var service = new TrafficAggregationService(etwMonitor.Object, processMapper.Object, statistics.Object, Mock.Of<ILimitStore>(l => l.Load() == Array.Empty<TrafficLimitConfiguration>()), NullLogger<TrafficAggregationService>.Instance, TimeProvider.System);
            using var updates = new SemaphoreSlim(0);
            service.OnTrafficUpdated += (_, _) => updates.Release();
            service.StartAggregating();

            for (int update = 1; update <= 2; update++)
            {
                etwMonitor.Raise(m => m.OnTrafficCaptured += null, new NetworkTrafficEventArgs { ProcessId = 1, Size = 10 });
                Assert.True(await updates.WaitAsync(TimeSpan.FromSeconds(10)), $"Update {update} was not published.");
            }
        }
    }
}
