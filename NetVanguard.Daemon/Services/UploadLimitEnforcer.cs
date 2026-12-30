using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Daemon.Services;

/// <summary>Keeps the upload limits in Windows the same as the saved ones while the service runs.</summary>
public sealed class UploadLimitEnforcer(
    ITrafficAggregationService traffic, IQosThrottlingService throttling, ILogger<UploadLimitEnforcer> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    // Process name to bytes per second.
    private readonly Dictionary<string, long> _applied = new(StringComparer.OrdinalIgnoreCase);
    // A refused limit is only tried again after the user sets it again, which creates a new configuration.
    private readonly HashSet<TrafficLimitConfiguration> _refused = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _notRemoved = new(StringComparer.OrdinalIgnoreCase);

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_applied.Count > 0) RemoveAll();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // Windows can take seconds to answer, which must not delay the start of the service.
        RemoveAll(); // Left behind when the service did not stop normally.

        using var timer = new PeriodicTimer(Interval);
        try
        {
            do EnforceLimits();
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The service is stopping.
        }
    }

    public void EnforceLimits()
    {
        var limits = traffic.GetLimits()
            .Where(limit => limit is { TargetType: LimitTargetType.Process, UploadLimitBytesPerSecond: > 0 })
            .ToDictionary(limit => limit.TargetName, StringComparer.OrdinalIgnoreCase);

        _refused.IntersectWith(limits.Values);
        foreach (var name in _applied.Keys.Where(name => !limits.ContainsKey(name)).ToList()) Remove(name);
        foreach (var limit in limits.Values) Apply(limit);
    }

    private void Apply(TrafficLimitConfiguration limit)
    {
        string name = limit.TargetName;
        long bytesPerSecond = limit.UploadLimitBytesPerSecond!.Value;
        if (_refused.Contains(limit) || (_applied.TryGetValue(name, out long applied) && applied == bytesPerSecond)) return;

        try
        {
            throttling.ApplyUploadLimit(name, bytesPerSecond);
            _applied[name] = bytesPerSecond;
            logger.LogInformation("Limited uploads by {ProcessName} to {BytesPerSecond} bytes/s.", name, bytesPerSecond);
        }
        catch (Exception ex)
        {
            _refused.Add(limit);
            logger.LogError(ex, "Could not limit uploads by {ProcessName}.", name);
            traffic.ReportEnforcementProblem(LimitTargetType.Process, name, "Cannot limit uploads: Windows refused the limit.");
        }
    }

    private void Remove(string name)
    {
        try
        {
            throttling.RemoveUploadLimit(name);
            _applied.Remove(name);
            _notRemoved.Remove(name);
            logger.LogInformation("Removed the upload limit of {ProcessName}.", name);
        }
        catch (Exception ex)
        {
            // Tried again every few seconds, so log each app only once.
            if (_notRemoved.Add(name)) logger.LogError(ex, "Could not remove the upload limit of {ProcessName}.", name);
        }
    }

    private void RemoveAll()
    {
        try
        {
            throttling.RemoveAllUploadLimits();
            _applied.Clear();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not remove earlier upload limits.");
        }
    }
}
