using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Daemon.Services;

/// <summary>
/// Windows blocks one exact file, so an app that installs each update in a new folder would come back online.
/// This blocks the new version when it is first seen using the network.
/// </summary>
public sealed class UpdatedAppBlocker(ITrafficAggregationService traffic, ApplicationBlockService blocks, ILogger<UpdatedAppBlocker> logger) : IHostedService
{
    private readonly HashSet<string> _checkedPaths = new(StringComparer.OrdinalIgnoreCase);
    private bool _isFailing;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        traffic.OnTrafficUpdated += OnTrafficUpdated;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        traffic.OnTrafficUpdated -= OnTrafficUpdated;
        return Task.CompletedTask;
    }

    private void OnTrafficUpdated(object? sender, TrafficUpdateMessage message)
    {
        // Reading the firewall is slow, so do it only for paths that can change and have not been checked.
        var newPaths = message.Applications
            .Select(app => app.ExecutablePath)
            .Where(path => !_checkedPaths.Contains(path) && FirewallRuleValidator.IsFullExecutablePath(path) && VersionedPath.HasVersion(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (newPaths.Count == 0) return;

        try
        {
            foreach (var path in blocks.BlockUpdatedVersions(newPaths))
                logger.LogInformation("Blocked {ApplicationPath}, because an earlier version of the app is blocked.", path);

            _checkedPaths.UnionWith(newPaths);
            _isFailing = false;
        }
        catch (Exception ex)
        {
            // Tried again with the next update, every second, so log only the first failure.
            if (!_isFailing) logger.LogError(ex, "Could not check whether updated apps should stay blocked.");
            _isFailing = true;
        }
    }
}
