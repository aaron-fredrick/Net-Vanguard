using Microsoft.Extensions.Logging.Abstractions;
using NetVanguard.Core.Models;
using NetVanguard.Daemon.Services;

namespace NetVanguard.Tests
{
    public class WindowsFirewallServiceTests
    {
        // An invalid name as well as a missing app: if the check were removed, Windows would reject
        // this rule too, so the test can never add a real block-everything rule.
        [Fact]
        public void AddRule_rejects_an_invalid_rule_before_contacting_Windows()
        {
            var rule = new FirewallRuleModel { Name = string.Empty, Action = FirewallAction.Allow, Enabled = false };

            Assert.Throws<ArgumentException>(() => new WindowsFirewallService(NullLogger<WindowsFirewallService>.Instance).AddRule(rule));
        }
    }
}
