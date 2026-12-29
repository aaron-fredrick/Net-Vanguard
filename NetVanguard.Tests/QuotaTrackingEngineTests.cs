using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;
using NetVanguard.Daemon.Services;

namespace NetVanguard.Tests
{
    public class QuotaTrackingEngineTests
    {
        private const long QuotaBytes = 1000;

        private readonly Mock<ITrafficAggregationService> _traffic = new();
        private readonly Mock<IFirewallManagerService> _firewall = new();
        private readonly List<TrafficLimitConfiguration> _limits = [];

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("System")]
        [InlineData("chrome.exe")]
        [InlineData(@"bin\chrome.exe")]
        public async Task Exceeded_quota_without_a_full_path_never_creates_a_rule(string executablePath)
        {
            await StartEngineAsync();

            PublishUsage(executablePath, bytesReceived: QuotaBytes);

            _firewall.Verify(f => f.AddRule(It.IsAny<FirewallRuleModel>()), Times.Never);
        }

        [Fact]
        public async Task Unenforceable_quota_is_still_reported_after_the_limit_is_replaced()
        {
            await StartEngineAsync();

            PublishUsage(string.Empty, bytesReceived: QuotaBytes);
            PublishUsage(string.Empty, bytesReceived: QuotaBytes + 1);

            _traffic.Verify(t => t.ReportEnforcementProblem(LimitTargetType.Process, "chrome", It.IsAny<string>()), Times.Exactly(2));
        }

        [Fact]
        public async Task Exceeded_quota_blocks_only_the_matching_executable()
        {
            await StartEngineAsync();

            PublishUsage(@"C:\Apps\chrome.exe", bytesReceived: QuotaBytes);

            _firewall.Verify(f => f.AddRule(It.Is<FirewallRuleModel>(r =>
                r.ApplicationName == @"C:\Apps\chrome.exe" && r.Action == FirewallAction.Block)), Times.Once);
        }

        [Fact]
        public async Task A_refused_block_is_reported_without_stopping_updates()
        {
            _firewall.Setup(f => f.AddRule(It.IsAny<FirewallRuleModel>())).Throws(new UnauthorizedAccessException());
            await StartEngineAsync();

            PublishUsage(@"C:\Apps\chrome.exe", bytesReceived: QuotaBytes);

            _traffic.Verify(t => t.ReportEnforcementProblem(LimitTargetType.Process, "chrome", It.IsAny<string>()), Times.Once);
        }

        [Fact]
        public async Task Usage_below_the_quota_is_not_blocked()
        {
            await StartEngineAsync();

            PublishUsage(@"C:\Apps\chrome.exe", bytesReceived: QuotaBytes - 1);

            _firewall.Verify(f => f.AddRule(It.IsAny<FirewallRuleModel>()), Times.Never);
        }

        [Fact]
        public async Task A_quota_blocks_an_app_with_several_processes_once()
        {
            _limits.Add(new TrafficLimitConfiguration { TargetName = "chrome", DataQuotaBytes = QuotaBytes, QuotaUsedBytes = QuotaBytes });
            await StartEngineAsync();

            for (int update = 0; update < 3; update++)
            {
                PublishUsage(@"C:\Apps\chrome.exe", bytesReceived: QuotaBytes);
                PublishUsage(@"C:\Apps\chrome.exe", bytesReceived: QuotaBytes, processId: 5678);
            }

            _firewall.Verify(f => f.AddRule(It.IsAny<FirewallRuleModel>()), Times.Once);
        }

        [Fact]
        public async Task A_block_from_before_a_restart_is_kept_until_its_quota_changes()
        {
            var rule = new FirewallRuleModel { Name = ApplicationBlockService.QuotaRulePrefix + @"C:\Apps\chrome.exe", ApplicationName = @"C:\Apps\chrome.exe", Action = FirewallAction.Block, Direction = FirewallDirection.Outbound, Enabled = true };
            _firewall.Setup(f => f.GetAllRules()).Returns([rule]);
            var limit = new TrafficLimitConfiguration { TargetName = "Chrome", DataQuotaBytes = QuotaBytes, QuotaUsedBytes = QuotaBytes };
            _limits.Add(limit);
            await StartEngineAsync();

            PublishUsage(rule.ApplicationName, bytesReceived: QuotaBytes);
            _firewall.Verify(f => f.AddRule(It.IsAny<FirewallRuleModel>()), Times.Never);
            _firewall.Verify(f => f.DeleteRule(It.IsAny<string>()), Times.Never);

            limit.DataQuotaBytes = QuotaBytes * 2;
            PublishNoTraffic();
            PublishNoTraffic();
            _firewall.Verify(f => f.DeleteRule(rule.Name), Times.Once);
        }

        [Fact]
        public async Task Deleting_a_quota_lifts_its_block()
        {
            await StartEngineAsync();
            _limits.Add(new TrafficLimitConfiguration { TargetName = "chrome", DataQuotaBytes = QuotaBytes, QuotaUsedBytes = QuotaBytes });
            FirewallRuleModel? added = null;
            _firewall.Setup(f => f.AddRule(It.IsAny<FirewallRuleModel>())).Callback((FirewallRuleModel r) => added = r);
            PublishUsage(@"C:\Apps\chrome.exe", bytesReceived: QuotaBytes);
            _firewall.Setup(f => f.GetAllRules()).Returns([added!]);

            _limits.Clear();
            PublishNoTraffic();

            _firewall.Verify(f => f.DeleteRule(added!.Name), Times.Once);
        }

        private async Task StartEngineAsync()
        {
            _traffic.Setup(t => t.GetLimits()).Returns(() => _limits.ToList());
            var engine = new QuotaTrackingEngine(_traffic.Object, _firewall.Object, new ApplicationBlockService(_firewall.Object), Mock.Of<IQosThrottlingService>(), NullLogger<QuotaTrackingEngine>.Instance);
            await engine.StartAsync(CancellationToken.None);
        }

        private void PublishNoTraffic() => _traffic.Raise(t => t.OnTrafficUpdated += null, _traffic.Object, new TrafficUpdateMessage());

        private void PublishUsage(string executablePath, long bytesReceived, int processId = 1234)
        {
            var app = new NetworkApplication
            {
                ProcessId = processId,
                ProcessName = "chrome",
                ExecutablePath = executablePath,
                QuotaUsedBytes = bytesReceived,
                DataQuotaBytes = QuotaBytes
            };
            _traffic.Raise(t => t.OnTrafficUpdated += null, _traffic.Object, new TrafficUpdateMessage { Applications = { app } });
        }
    }
}
