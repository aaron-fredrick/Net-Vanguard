using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Tests;

internal sealed class FakeFirewall : IFirewallManagerService
{
    public List<FirewallRuleModel> Rules { get; } = [];
    public FirewallDirection? FailWhenAdding { get; set; }
    public FirewallDirection? FailWhenChanging { get; set; }
    public bool IgnoresChanges { get; set; }

    public IEnumerable<FirewallRuleModel> GetAllRules() => Rules;

    public void AddRule(FirewallRuleModel rule)
    {
        if (rule.Direction == FailWhenAdding) throw new UnauthorizedAccessException();
        if (!IgnoresChanges) Rules.Add(rule);
    }

    public void SetRuleEnabled(string ruleName, bool enabled) => Rules.Single(r => r.Name == ruleName).Enabled = enabled;

    public void SetRuleRemoteAddresses(string ruleName, string remoteAddresses)
    {
        var rule = Rules.Single(r => r.Name == ruleName);
        if (rule.Direction == FailWhenChanging) throw new UnauthorizedAccessException();
        rule.RemoteAddresses = remoteAddresses;
    }

    public void DeleteRule(string ruleName)
    {
        if (!IgnoresChanges) Rules.RemoveAll(r => r.Name == ruleName);
    }
}
