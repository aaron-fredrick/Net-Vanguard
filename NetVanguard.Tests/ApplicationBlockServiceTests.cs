using NetVanguard.Core.Models;
using NetVanguard.Core.Services;
using NetVanguard.Daemon.Services;

namespace NetVanguard.Tests;

public class ApplicationBlockServiceTests
{
    private const string App = @"C:\Apps\chat.exe";
    private const string SameNameElsewhere = @"D:\Other\chat.exe";

    private readonly FakeFirewall _firewall = new();
    private readonly ApplicationBlockService _blocks;

    public ApplicationBlockServiceTests() => _blocks = new ApplicationBlockService(_firewall);

    [Fact]
    public void Block_covers_both_directions_for_that_app_only()
    {
        _blocks.SetBlocked(App, true);

        Assert.True(_blocks.IsBlocked(App));
        Assert.False(_blocks.IsBlocked(SameNameElsewhere));
        Assert.Equal([FirewallDirection.Outbound, FirewallDirection.Inbound], _firewall.Rules.Select(r => r.Direction));
        Assert.All(_firewall.Rules, r => Assert.True(r is { ApplicationName: App, Action: FirewallAction.Block, Enabled: true, IsNetVanguardRule: true }));
    }

    [Fact]
    public void Blocking_twice_adds_no_duplicates()
    {
        _blocks.SetBlocked(App, true);
        _blocks.SetBlocked(App.ToUpperInvariant(), true);

        Assert.Equal(2, _firewall.Rules.Count);
    }

    [Fact]
    public void Blocking_turns_a_disabled_block_back_on()
    {
        _blocks.SetBlocked(App, true);
        _firewall.Rules.ForEach(r => r.Enabled = false);
        Assert.False(_blocks.IsBlocked(App));

        _blocks.SetBlocked(App, true);

        Assert.True(_blocks.IsBlocked(App));
        Assert.Equal(2, _firewall.Rules.Count);
    }

    [Fact]
    public void Unblock_removes_quota_blocks_but_keeps_other_rules()
    {
        var ownRule = new FirewallRuleModel { Name = "My rule", ApplicationName = App, Action = FirewallAction.Block, Direction = FirewallDirection.Outbound, Enabled = true };
        _firewall.Rules.Add(ownRule);
        _firewall.Rules.Add(new FirewallRuleModel { Name = ApplicationBlockService.QuotaRulePrefix + "chat", ApplicationName = App, Action = FirewallAction.Block, Direction = FirewallDirection.Outbound, Enabled = true });
        _blocks.SetBlocked(App, true);
        _blocks.SetBlocked(SameNameElsewhere, true);

        _blocks.SetBlocked(App, false);

        Assert.False(_blocks.IsBlocked(App));
        Assert.True(_blocks.IsBlocked(SameNameElsewhere));
        Assert.Contains(ownRule, _firewall.Rules);
        Assert.Equal(3, _firewall.Rules.Count);
    }

    private const string OldVersion = @"C:\NVTest\Discord\app-1.0.9001\Discord.exe";
    private const string NewVersion = @"C:\NVTest\Discord\app-1.0.9002\Discord.exe";

    [Fact]
    public void A_block_follows_the_app_to_its_updated_folder()
    {
        _blocks.SetBlocked(OldVersion, true);

        Assert.Equal([NewVersion], _blocks.BlockUpdatedVersions([NewVersion, @"C:\NVTest\Other\app-1.0.9002\Discord.exe", @"C:\NVTest\Discord\app-1.0.9002\Update.exe"]));

        Assert.True(_blocks.IsBlocked(NewVersion));
        Assert.All(_firewall.Rules, r => Assert.Equal(NewVersion, r.ApplicationName)); // The old file is gone.
        Assert.Empty(_blocks.BlockUpdatedVersions([NewVersion]));
    }

    [Fact]
    public void An_unblocked_app_stays_unblocked_after_it_updates()
    {
        _blocks.SetBlocked(OldVersion, true);
        _firewall.Rules.ForEach(r => r.Enabled = false);
        Assert.Empty(_blocks.BlockUpdatedVersions([NewVersion]));

        _blocks.SetBlocked(OldVersion, true);
        _blocks.SetBlocked(NewVersion, false);

        Assert.Empty(_firewall.Rules);
        Assert.Empty(_blocks.BlockUpdatedVersions([NewVersion]));
    }

    [Theory]
    [InlineData(@"C:\WindowsApps\Chat_1.2.3.0_x64__abc\chat.exe", @"C:\WindowsApps\Chat_1.3.0.0_x64__abc\chat.exe", true)]
    [InlineData(@"C:\Edge\128.0.2739.79\webview2.exe", @"c:\edge\129.0.1\WebView2.exe", true)]
    [InlineData(@"C:\Python311\python.exe", @"C:\Python312\python.exe", false)]
    [InlineData(@"C:\App\tool-1.0.exe", @"C:\App\tool-2.0.exe", false)]
    public void Only_version_numbers_in_folder_names_are_ignored(string path, string other, bool isSameApp) =>
        Assert.Equal(isSameApp, VersionedPath.IsSameApp(path, other));

    [Fact]
    public void A_failed_block_leaves_nothing_behind()
    {
        _firewall.FailWhenAdding = FirewallDirection.Inbound;

        Assert.Throws<UnauthorizedAccessException>(() => _blocks.SetBlocked(App, true));

        Assert.Empty(_firewall.Rules);
    }

    [Fact]
    public void A_failed_block_turns_a_disabled_rule_off_again()
    {
        _blocks.SetBlocked(App, true);
        _firewall.Rules.RemoveAll(r => r.Direction == FirewallDirection.Inbound);
        var outbound = Assert.Single(_firewall.Rules);
        outbound.Enabled = false;
        _firewall.FailWhenAdding = FirewallDirection.Inbound;

        Assert.Throws<UnauthorizedAccessException>(() => _blocks.SetBlocked(App, true));

        Assert.Same(outbound, Assert.Single(_firewall.Rules));
        Assert.False(outbound.Enabled);
    }

    [Fact]
    public void A_change_that_Windows_ignores_is_reported_as_a_failure()
    {
        _firewall.IgnoresChanges = true;

        Assert.Throws<InvalidOperationException>(() => _blocks.SetBlocked(App, true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("System")]
    [InlineData("chat.exe")]
    public void An_app_without_a_full_path_is_refused(string path)
    {
        Assert.Throws<ArgumentException>(() => _blocks.SetBlocked(path, true));
        Assert.Throws<ArgumentException>(() => _blocks.IsBlocked(path));
        Assert.Empty(_firewall.Rules);
    }

    private sealed class FakeFirewall : IFirewallManagerService
    {
        public List<FirewallRuleModel> Rules { get; } = [];
        public FirewallDirection? FailWhenAdding { get; set; }
        public bool IgnoresChanges { get; set; }

        public IEnumerable<FirewallRuleModel> GetAllRules() => Rules;

        public void AddRule(FirewallRuleModel rule)
        {
            if (rule.Direction == FailWhenAdding) throw new UnauthorizedAccessException();
            if (!IgnoresChanges) Rules.Add(rule);
        }

        public void SetRuleEnabled(string ruleName, bool enabled) => Rules.Single(r => r.Name == ruleName).Enabled = enabled;

        public void DeleteRule(string ruleName) => Rules.RemoveAll(r => r.Name == ruleName);
    }
}
