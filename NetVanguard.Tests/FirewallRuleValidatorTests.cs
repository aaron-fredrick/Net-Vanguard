using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Tests
{
    public class FirewallRuleValidatorTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("app.exe")]
        [InlineData(@"bin\app.exe")]
        [InlineData(@"C:app.exe")]
        [InlineData(@"C:\Apps\")]
        [InlineData("\"C:\\Apps\\app.exe\"")]
        public void Rule_without_a_full_app_path_is_rejected(string? applicationName)
        {
            Assert.NotNull(FirewallRuleValidator.FindProblem(CreateRule(applicationName)));
        }

        [Fact]
        public void Rule_for_one_app_is_accepted()
        {
            Assert.Null(FirewallRuleValidator.FindProblem(CreateRule(@"C:\Apps\app.exe")));
        }

        [Fact]
        public void Rule_for_all_apps_is_accepted_when_explicit()
        {
            Assert.Null(FirewallRuleValidator.FindProblem(CreateRule(null, appliesToAllApplications: true)));
        }

        [Fact]
        public void Rule_for_both_one_app_and_all_apps_is_rejected()
        {
            Assert.NotNull(FirewallRuleValidator.FindProblem(CreateRule(@"C:\Apps\app.exe", appliesToAllApplications: true)));
        }

        [Fact]
        public void Rule_without_a_name_is_rejected()
        {
            var rule = CreateRule(@"C:\Apps\app.exe");
            rule.Name = " ";

            Assert.NotNull(FirewallRuleValidator.FindProblem(rule));
        }

        private static FirewallRuleModel CreateRule(string? applicationName, bool appliesToAllApplications = false) => new()
        {
            Name = "Test rule",
            ApplicationName = applicationName,
            AppliesToAllApplications = appliesToAllApplications
        };
    }
}
