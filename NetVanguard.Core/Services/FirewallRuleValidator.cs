using NetVanguard.Core.Models;

namespace NetVanguard.Core.Services
{
    /// <summary>
    /// Windows applies a rule that names no application to every application. These checks make sure
    /// that only happens when it was asked for explicitly.
    /// </summary>
    public static class FirewallRuleValidator
    {
        /// <summary>Starts the name of every rule that Net-Vanguard adds and removes by itself.</summary>
        public const string OwnRulePrefix = "Net-Vanguard: ";

        /// <summary>
        /// Returns why the user cannot add the rule, or null when it is valid. A rule named like Net-Vanguard's own
        /// would be shown as a block, and uninstalling would remove it.
        /// </summary>
        public static string? FindProblemWithUserRule(FirewallRuleModel rule) =>
            rule.Name?.TrimStart().StartsWith(OwnRulePrefix.TrimEnd(), StringComparison.OrdinalIgnoreCase) == true
                ? $"Choose another name. Names that start with \"{OwnRulePrefix.TrimEnd()}\" are kept for blocks made by Net-Vanguard."
                : FindProblem(rule);

        /// <summary>
        /// Returns why the rule cannot be created, or null when it is valid.
        /// </summary>
        public static string? FindProblem(FirewallRuleModel rule)
        {
            if (string.IsNullOrWhiteSpace(rule.Name))
                return "Enter a rule name.";

            bool hasApplication = !string.IsNullOrWhiteSpace(rule.ApplicationName);

            if (rule.AppliesToAllApplications)
                return hasApplication ? "Choose either one app or all apps, not both." : null;

            if (!hasApplication)
                return "Enter an app path, or choose to apply the rule to all apps.";

            return IsFullExecutablePath(rule.ApplicationName)
                ? null
                : @"Enter the full path to the app, such as C:\Path\To\App.exe.";
        }

        public static bool IsFullExecutablePath(string? path) =>
            !string.IsNullOrWhiteSpace(path)
            && Path.IsPathFullyQualified(path)
            && !string.IsNullOrEmpty(Path.GetFileName(path));
    }
}
