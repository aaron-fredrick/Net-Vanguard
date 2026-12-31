using System.Net;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Daemon.Services;

/// <summary>
/// Blocks domains and addresses for every app, in both directions. Windows Firewall only knows addresses, so a
/// domain is blocked by the addresses it has. As with blocked apps, the rules are the only record.
/// </summary>
public sealed class EndpointBlockService(IFirewallManagerService firewall, IAddressResolver resolver, TimeProvider time)
{
    // Large sites give different addresses from one minute to the next, and programs keep using earlier ones.
    private static readonly TimeSpan AddressLifetime = TimeSpan.FromDays(1);
    // After a restart it is unknown when an address was last seen. Short, so that frequent restarts cannot keep it forever.
    private static readonly TimeSpan LifetimeAfterRestart = TimeSpan.FromHours(1);
    private const string RulePrefix = FirewallRuleValidator.OwnRulePrefix + "Site block ";
    private static readonly FirewallDirection[] Directions = [FirewallDirection.Outbound, FirewallDirection.Inbound];

    // Commands and refreshes arrive on different threads.
    private readonly object _lock = new();
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _domainAddresses = new();

    public IReadOnlyList<string> GetBlockedTargets()
    {
        string suffix = NameSuffix(FirewallDirection.Outbound);
        return firewall.GetAllRules()
            .Where(rule => rule is { Enabled: true, Action: FirewallAction.Block } && rule.Name.StartsWith(RulePrefix) && rule.Name.EndsWith(suffix))
            .Select(rule => rule.Name[RulePrefix.Length..^suffix.Length])
            .ToList();
    }

    /// <summary>Throws unless Windows confirms the requested state.</summary>
    public void SetBlocked(EndpointTarget target, bool blocked)
    {
        lock (_lock)
        {
            if (blocked) Block(target);
            else Unblock(target);

            if (GetBlockedTargets().Contains(target.Name) != blocked)
                throw new InvalidOperationException("Windows Firewall did not apply the change.");
        }
    }

    /// <summary>Removes the block of every site and address. Throws unless Windows confirms that none is left.</summary>
    public void RemoveAllBlocks()
    {
        lock (_lock)
        {
            foreach (var rule in GetOwnRules().ToList()) firewall.DeleteRule(rule.Name);
            _domainAddresses.Clear();

            if (GetOwnRules().Any()) throw new InvalidOperationException("Windows Firewall did not remove every blocked site.");
        }
    }

    /// <summary>Adds the domain's new addresses to its block, and drops those it has not had for a day.</summary>
    /// <exception cref="InvalidOperationException">No address was found. The block stays as it was.</exception>
    public void RefreshDomain(EndpointTarget domain)
    {
        lock (_lock)
        {
            if (!GetBlockedTargets().Contains(domain.Name)) return; // Unblocked meanwhile.
            Block(domain);
        }
    }

    private void Block(EndpointTarget target)
    {
        var rules = GetOwnRules().ToDictionary(rule => rule.Name);
        string remoteAddresses = target.IsDomain
            ? string.Join(',', FindDomainAddresses(target.Name, rules.GetValueOrDefault(RuleName(target, FirewallDirection.Outbound))))
            : target.Name;

        var undo = new Stack<Action>();
        try
        {
            foreach (var direction in Directions)
            {
                string name = RuleName(target, direction);
                if (rules.TryGetValue(name, out var existing))
                {
                    string? previousAddresses = existing.RemoteAddresses;
                    firewall.SetRuleRemoteAddresses(name, remoteAddresses);
                    // A rule without addresses blocks everything, so that is never restored.
                    if (!string.IsNullOrEmpty(previousAddresses)) undo.Push(() => firewall.SetRuleRemoteAddresses(name, previousAddresses));

                    if (existing.Enabled) continue;
                    firewall.SetRuleEnabled(name, true);
                    undo.Push(() => firewall.SetRuleEnabled(name, false));
                    continue;
                }

                firewall.AddRule(new FirewallRuleModel
                {
                    Name = name,
                    Description = "Added when you blocked this site or address in Net-Vanguard.",
                    AppliesToAllApplications = true,
                    RemoteAddresses = remoteAddresses,
                    Action = FirewallAction.Block,
                    Direction = direction,
                    Enabled = true
                });
                undo.Push(() => firewall.DeleteRule(name));
            }
        }
        catch
        {
            // Do not leave a site half blocked after reporting a failure.
            while (undo.TryPop(out var undoChange)) undoChange();
            throw;
        }
    }

    private void Unblock(EndpointTarget target)
    {
        var names = Directions.Select(direction => RuleName(target, direction)).ToHashSet();
        foreach (var rule in firewall.GetAllRules().Where(rule => names.Contains(rule.Name)).ToList()) firewall.DeleteRule(rule.Name);
        _domainAddresses.Remove(target.Name);
    }

    private IEnumerable<FirewallRuleModel> GetOwnRules() => firewall.GetAllRules().Where(rule => rule.Name.StartsWith(RulePrefix));

    /// <summary>Never empty, because a rule without addresses would block the whole internet.</summary>
    private IEnumerable<string> FindDomainAddresses(string domain, FirewallRuleModel? existingRule)
    {
        var found = resolver.Resolve(domain).Concat(resolver.Resolve($"www.{domain}")).ToList();
        if (found.Count == 0) throw new InvalidOperationException($"No address was found for {domain}. Check the spelling and your connection.");

        var now = time.GetUtcNow();
        if (!_domainAddresses.TryGetValue(domain, out var lastSeen))
            _domainAddresses[domain] = lastSeen = ReadAddresses(existingRule).ToDictionary(address => address, _ => now - AddressLifetime + LifetimeAfterRestart);

        foreach (var address in found) lastSeen[address.ToString()] = now;
        foreach (var (address, seen) in lastSeen) if (now - seen > AddressLifetime) lastSeen.Remove(address);
        return lastSeen.Keys.Order();
    }

    // Windows returns each address with a mask, such as 203.0.113.5/255.255.255.255.
    private static IEnumerable<string> ReadAddresses(FirewallRuleModel? rule) =>
        (rule?.RemoteAddresses ?? string.Empty).Split(',')
            .Select(entry => IPAddress.TryParse(entry.Split('/')[0], out var address) ? address.ToString() : string.Empty)
            .Where(address => address.Length > 0)
            .Distinct();

    private static string RuleName(EndpointTarget target, FirewallDirection direction) => RulePrefix + target.Name + NameSuffix(direction);

    private static string NameSuffix(FirewallDirection direction) => $" ({direction})";
}
