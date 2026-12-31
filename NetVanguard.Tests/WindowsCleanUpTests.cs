using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NetVanguard.Core.Models;
using NetVanguard.Daemon.Services;

namespace NetVanguard.Tests;

public class WindowsCleanUpTests
{
    private readonly FakeFirewall _firewall = new();
    private readonly Mock<IQosThrottlingService> _throttling = new();
    private readonly ApplicationBlockService _applications;
    private readonly EndpointBlockService _endpoints;
    private readonly WindowsCleanUp _cleanUp;

    public WindowsCleanUpTests()
    {
        _applications = new ApplicationBlockService(_firewall);
        _endpoints = new EndpointBlockService(_firewall, Mock.Of<IAddressResolver>(), TimeProvider.System);
        _cleanUp = new WindowsCleanUp(_applications, _endpoints, _throttling.Object, NullLogger<WindowsCleanUp>.Instance);
    }

    [Fact]
    public void Every_block_and_upload_limit_is_removed()
    {
        BlockAppAndAddress();
        _firewall.Rules.Add(CreateRule(ApplicationBlockService.QuotaRulePrefix + "app"));
        foreach (var rule in _firewall.Rules.Where(rule => rule.Direction == FirewallDirection.Outbound)) rule.Enabled = false;

        Assert.True(_cleanUp.TryRun());

        Assert.Empty(_firewall.Rules);
        _throttling.Verify(t => t.RemoveAllUploadLimits(), Times.Once);
    }

    [Theory]
    [InlineData("Another program's block")]
    [InlineData("Net-Vanguard: a rule the user named")]
    public void Rules_it_did_not_create_stay(string name)
    {
        BlockAppAndAddress();
        _firewall.Rules.Add(CreateRule(name));

        Assert.True(_cleanUp.TryRun());

        Assert.Equal(name, Assert.Single(_firewall.Rules).Name);
    }

    [Fact]
    public void A_failure_is_reported_and_the_rest_is_still_removed()
    {
        BlockAppAndAddress();
        _throttling.Setup(t => t.RemoveAllUploadLimits()).Throws<InvalidOperationException>();

        Assert.False(_cleanUp.TryRun());

        Assert.Empty(_firewall.Rules);
    }

    [Fact]
    public void Rules_that_Windows_keeps_are_reported()
    {
        BlockAppAndAddress();
        _firewall.IgnoresChanges = true;

        Assert.False(_cleanUp.TryRun());
    }

    private void BlockAppAndAddress()
    {
        _applications.SetBlocked(@"C:\Apps\app.exe", true);
        _endpoints.SetBlocked(EndpointTarget.Parse("203.0.113.5"), true);
    }

    private static FirewallRuleModel CreateRule(string name) => new()
    {
        Name = name,
        ApplicationName = @"C:\Apps\other.exe",
        Action = FirewallAction.Block,
        Direction = FirewallDirection.Outbound,
        Enabled = true
    };
}
