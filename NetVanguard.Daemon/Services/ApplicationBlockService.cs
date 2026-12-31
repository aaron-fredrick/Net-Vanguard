using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Daemon.Services;

/// <summary>
/// Blocks and unblocks one app, by its full path, using Windows Firewall rules. The rules themselves are the
/// only record of what is blocked, so the answer stays right after a restart or a change made elsewhere.
/// </summary>
public sealed class ApplicationBlockService(IFirewallManagerService firewall)
{
    public const string QuotaRulePrefix = FirewallRuleValidator.OwnRulePrefix + "QuotaBlock_";
    private const string UserRulePrefix = FirewallRuleValidator.OwnRulePrefix + "Block ";

    // Commands and traffic updates arrive on different threads.
    private readonly object _lock = new();

    public bool IsBlocked(string executablePath)
    {
        RequireFullPath(executablePath);
        return FindBlockRules(executablePath).Any(IsBlocking);
    }

    /// <summary>Blocks the given paths whose app is already blocked under another version, and returns them.</summary>
    public IReadOnlyList<string> BlockUpdatedVersions(IEnumerable<string> executablePaths)
    {
        lock (_lock)
        {
            var userRules = GetOwnRules(UserRulePrefix).ToList();
            var updated = new List<string>();
            foreach (var path in executablePaths)
            {
                var sameApp = userRules.Where(rule => VersionedPath.IsSameApp(rule.ApplicationName!, path)).ToList();
                if (!sameApp.Any(IsBlocking) || sameApp.Any(rule => IsFor(rule, path))) continue;

                Block(path);
                updated.Add(path);

                foreach (var rule in sameApp.Where(rule => !File.Exists(rule.ApplicationName))) firewall.DeleteRule(rule.Name);
            }
            return updated;
        }
    }

    /// <summary>The files currently blocked because a quota was reached.</summary>
    public IReadOnlyList<string> GetQuotaBlockedPaths() =>
        GetOwnRules(QuotaRulePrefix).Select(rule => rule.ApplicationName!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public void RemoveQuotaBlock(string executablePath)
    {
        lock (_lock)
        {
            foreach (var rule in GetOwnRules(QuotaRulePrefix).Where(rule => IsFor(rule, executablePath)).ToList()) firewall.DeleteRule(rule.Name);
        }
    }

    /// <summary>Removes every block of an app, also those a quota added. Throws unless Windows confirms that none is left.</summary>
    public void RemoveAllBlocks()
    {
        lock (_lock)
        {
            foreach (var rule in GetOwnRules(UserRulePrefix, QuotaRulePrefix).ToList()) firewall.DeleteRule(rule.Name);

            if (GetOwnRules(UserRulePrefix, QuotaRulePrefix).Any())
                throw new InvalidOperationException("Windows Firewall did not remove every blocked app.");
        }
    }

    /// <summary>Throws unless Windows confirms the requested state.</summary>
    public void SetBlocked(string executablePath, bool blocked)
    {
        RequireFullPath(executablePath);

        lock (_lock)
        {
            if (blocked) Block(executablePath);
            else Unblock(executablePath);

            if (IsBlocked(executablePath) != blocked)
                throw new InvalidOperationException("Windows Firewall did not apply the change.");
        }
    }

    private void Block(string executablePath)
    {
        var existing = FindBlockRules(executablePath).ToList();
        var undo = new List<Action>();
        try
        {
            foreach (var direction in new[] { FirewallDirection.Outbound, FirewallDirection.Inbound })
            {
                string name = $"{UserRulePrefix}{executablePath} ({direction})";
                var rule = existing.Find(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
                if (rule != null)
                {
                    if (rule.Enabled) continue;
                    firewall.SetRuleEnabled(rule.Name, true);
                    undo.Add(() => firewall.SetRuleEnabled(rule.Name, false));
                    continue;
                }

                firewall.AddRule(new FirewallRuleModel
                {
                    Name = name,
                    Description = "Added when you blocked this app in Net-Vanguard.",
                    ApplicationName = executablePath,
                    Action = FirewallAction.Block,
                    Direction = direction,
                    Enabled = true
                });
                undo.Add(() => firewall.DeleteRule(name));
            }
        }
        catch
        {
            // Do not leave an app half blocked after reporting a failure.
            foreach (var action in undo) action();
            throw;
        }
    }

    // Includes a block added by a quota: otherwise the app would stay offline after being "unblocked".
    // Includes other versions of the app: otherwise their rules would block its next update.
    private void Unblock(string executablePath)
    {
        foreach (var rule in GetOwnRules(UserRulePrefix, QuotaRulePrefix).Where(rule => VersionedPath.IsSameApp(rule.ApplicationName!, executablePath)).ToList())
            firewall.DeleteRule(rule.Name);
    }

    private IEnumerable<FirewallRuleModel> FindBlockRules(string executablePath) =>
        GetOwnRules(UserRulePrefix, QuotaRulePrefix).Where(rule => IsFor(rule, executablePath));

    // Only block rules made by this app. Rules the user wrote are never changed here.
    private IEnumerable<FirewallRuleModel> GetOwnRules(params string[] prefixes) =>
        firewall.GetAllRules().Where(rule =>
            rule.Action == FirewallAction.Block
            && !string.IsNullOrEmpty(rule.ApplicationName)
            && prefixes.Any(prefix => rule.Name.StartsWith(prefix, StringComparison.Ordinal)));

    private static bool IsBlocking(FirewallRuleModel rule) => rule.Enabled && rule.Direction == FirewallDirection.Outbound;

    private static bool IsFor(FirewallRuleModel rule, string executablePath) =>
        string.Equals(rule.ApplicationName, executablePath, StringComparison.OrdinalIgnoreCase);

    private static void RequireFullPath(string executablePath)
    {
        if (!FirewallRuleValidator.IsFullExecutablePath(executablePath))
            throw new ArgumentException("The app's location is unknown, so it cannot be blocked.", nameof(executablePath));
    }
}
