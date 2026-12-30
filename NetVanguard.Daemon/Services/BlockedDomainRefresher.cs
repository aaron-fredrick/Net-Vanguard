using NetVanguard.Core.Models;

namespace NetVanguard.Daemon.Services;

/// <summary>Keeps blocked domains blocked while their addresses change.</summary>
public sealed class BlockedDomainRefresher(EndpointBlockService blocks, ILogger<BlockedDomainRefresher> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private readonly HashSet<string> _failingDomains = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // The first refresh must not delay the start of the service.
        using var timer = new PeriodicTimer(Interval);
        try
        {
            do RefreshAll();
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The service is stopping.
        }
    }

    private void RefreshAll()
    {
        try
        {
            foreach (var domain in blocks.GetBlockedTargets().Select(EndpointTarget.Parse).Where(target => target.IsDomain)) Refresh(domain);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not read which sites are blocked. Trying again in {Minutes} minutes.", Interval.TotalMinutes);
        }
    }

    private void Refresh(EndpointTarget domain)
    {
        try
        {
            blocks.RefreshDomain(domain);
            _failingDomains.Remove(domain.Name);
        }
        catch (Exception ex)
        {
            // Repeated every few minutes, so log each domain only once.
            if (_failingDomains.Add(domain.Name)) logger.LogWarning(ex, "Could not refresh the addresses of {Domain}. Its last known addresses stay blocked.", domain.Name);
        }
    }
}
