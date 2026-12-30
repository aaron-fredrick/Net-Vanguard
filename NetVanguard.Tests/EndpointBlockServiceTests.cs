using System.Net;
using NetVanguard.Core.Models;
using NetVanguard.Daemon.Services;

namespace NetVanguard.Tests;

public class EndpointBlockServiceTests
{
    private static readonly EndpointTarget Site = EndpointTarget.Parse("example.com");

    private readonly FakeFirewall _firewall = new();
    private readonly FakeDns _dns = new() { ["example.com"] = ["203.0.113.1"], ["www.example.com"] = ["203.0.113.2"] };
    private readonly ManualClock _clock = new();
    private readonly EndpointBlockService _blocks;

    public EndpointBlockServiceTests() => _blocks = CreateService();

    [Theory]
    [InlineData("Example.COM.", "example.com")]
    [InlineData(" https://www.example.com/page?q=1 ", "example.com")]
    [InlineData("example.com/page", "example.com")]
    [InlineData("www.com", "www.com")]
    [InlineData("münchen.de", "xn--mnchen-3ya.de")]
    [InlineData("203.0.113.5", "203.0.113.5")]
    [InlineData("http://203.0.113.5:8080/", "203.0.113.5")]
    [InlineData("203.0.113.0/24", "203.0.113.0/24")]
    [InlineData("2001:DB8:0::1", "2001:db8::1")]
    [InlineData("::ffff:203.0.113.5", "203.0.113.5")]
    public void The_same_target_always_gets_the_same_name(string text, string name) => Assert.Equal(name, EndpointTarget.Parse(text).Name);

    [Theory]
    [InlineData("")]
    [InlineData("1234")]
    [InlineData("localhost")]
    [InlineData("two words.com")]
    [InlineData("example.com,0.0.0.0/0")]
    [InlineData("0.0.0.0")]
    [InlineData("0.0.0.0/0")]
    [InlineData("128.0.0.0/1")]
    [InlineData("::/0")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void Invalid_or_dangerous_targets_are_refused(string text) => Assert.Throws<ArgumentException>(() => EndpointTarget.Parse(text));

    [Fact]
    public void Block_covers_both_directions_and_only_those_addresses()
    {
        _blocks.SetBlocked(Site, true);
        _blocks.SetBlocked(EndpointTarget.Parse("198.51.100.0/24"), true);

        Assert.Equal(["example.com", "198.51.100.0/24"], _blocks.GetBlockedTargets());
        Assert.Equal([FirewallDirection.Outbound, FirewallDirection.Inbound, FirewallDirection.Outbound, FirewallDirection.Inbound], _firewall.Rules.Select(rule => rule.Direction));
        Assert.Equal(["203.0.113.1,203.0.113.2", "203.0.113.1,203.0.113.2", "198.51.100.0/24", "198.51.100.0/24"], _firewall.Rules.Select(rule => rule.RemoteAddresses));
        Assert.All(_firewall.Rules, rule => Assert.True(rule is { Action: FirewallAction.Block, Enabled: true, IsNetVanguardRule: true }));
    }

    [Fact]
    public void Unblock_removes_only_that_sites_rules()
    {
        _blocks.SetBlocked(Site, true);
        _blocks.SetBlocked(EndpointTarget.Parse("198.51.100.1"), true);

        _blocks.SetBlocked(Site, false);

        Assert.Equal(["198.51.100.1"], _blocks.GetBlockedTargets());
        Assert.Equal(2, _firewall.Rules.Count);
    }

    [Fact]
    public void A_domain_without_addresses_is_never_turned_into_a_rule()
    {
        Assert.Throws<InvalidOperationException>(() => _blocks.SetBlocked(EndpointTarget.Parse("missing.example"), true));
        Assert.Empty(_firewall.Rules);
    }

    [Fact]
    public void A_site_is_not_left_half_blocked()
    {
        _firewall.FailWhenAdding = FirewallDirection.Inbound;
        Assert.Throws<UnauthorizedAccessException>(() => _blocks.SetBlocked(Site, true));
        Assert.Empty(_firewall.Rules);
    }

    [Fact]
    public void A_refused_change_leaves_both_directions_as_they_were()
    {
        _blocks.SetBlocked(Site, true);
        foreach (var rule in _firewall.Rules) rule.Enabled = false; // As if the user had switched them off
        _dns["example.com"] = ["203.0.113.7"];
        _firewall.FailWhenChanging = FirewallDirection.Inbound;

        Assert.Throws<UnauthorizedAccessException>(() => _blocks.SetBlocked(Site, true));

        Assert.All(_firewall.Rules, rule => Assert.Equal(("203.0.113.1,203.0.113.2", false), (rule.RemoteAddresses, rule.Enabled)));
    }

    [Fact]
    public void Daily_restarts_do_not_keep_an_old_address_blocked()
    {
        _blocks.SetBlocked(Site, true);
        _dns["example.com"] = ["203.0.113.7"];

        var restarted = CreateService();
        restarted.RefreshDomain(Site);
        Assert.Equal("203.0.113.1,203.0.113.2,203.0.113.7", _firewall.Rules[0].RemoteAddresses);

        _clock.Advance(TimeSpan.FromMinutes(65));
        restarted.RefreshDomain(Site);
        Assert.All(_firewall.Rules, rule => Assert.Equal("203.0.113.2,203.0.113.7", rule.RemoteAddresses));
    }

    [Fact]
    public void Refreshing_adds_new_addresses_and_drops_them_a_day_after_they_were_last_seen()
    {
        _blocks.SetBlocked(Site, true);
        _dns["example.com"] = ["203.0.113.7"];
        _clock.Advance(TimeSpan.FromHours(23));
        _blocks.RefreshDomain(Site);
        Assert.All(_firewall.Rules, rule => Assert.Equal("203.0.113.1,203.0.113.2,203.0.113.7", rule.RemoteAddresses));

        _clock.Advance(TimeSpan.FromHours(2));
        _blocks.RefreshDomain(Site);
        Assert.All(_firewall.Rules, rule => Assert.Equal("203.0.113.2,203.0.113.7", rule.RemoteAddresses));
    }

    [Fact]
    public void Known_addresses_survive_a_restart_and_a_dns_failure()
    {
        _blocks.SetBlocked(Site, true);
        foreach (var rule in _firewall.Rules) rule.RemoteAddresses = "203.0.113.1/255.255.255.255,2001:db8::1/128"; // As Windows returns them

        var restarted = CreateService();
        restarted.RefreshDomain(Site);
        Assert.Equal("2001:db8::1,203.0.113.1,203.0.113.2", _firewall.Rules[0].RemoteAddresses);

        _dns.Clear();
        Assert.Throws<InvalidOperationException>(() => restarted.RefreshDomain(Site));
        Assert.Equal("2001:db8::1,203.0.113.1,203.0.113.2", _firewall.Rules[0].RemoteAddresses);
    }

    [Fact]
    public void Refreshing_does_not_block_a_site_again_after_it_was_unblocked()
    {
        _blocks.SetBlocked(Site, true);
        _blocks.SetBlocked(Site, false);
        _blocks.RefreshDomain(Site);
        Assert.Empty(_firewall.Rules);
    }

    private EndpointBlockService CreateService() => new(_firewall, _dns, _clock);

    private sealed class FakeDns : Dictionary<string, string[]>, IAddressResolver
    {
        public IReadOnlyList<IPAddress> Resolve(string domain) => this.GetValueOrDefault(domain, []).Select(IPAddress.Parse).ToList();
    }
}
