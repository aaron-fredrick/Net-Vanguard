using NetVanguard.Core.Models;
using NetVanguard.Core.Services;
using NetVanguard.Daemon.Services;

namespace NetVanguard.Daemon;

public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly ITrafficAggregationService _trafficAggregationService;
    private readonly IPipeServerService _pipeServer;
    private readonly ICommandServerService _commandServer;

    public Worker(
        ILogger<Worker> logger, 
        ITrafficAggregationService trafficAggregationService,
        IPipeServerService pipeServer,
        ICommandServerService commandServer)
    {
        _logger = logger;
        _trafficAggregationService = trafficAggregationService;
        _pipeServer = pipeServer;
        _commandServer = commandServer;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Starting Net-Vanguard ETW Network Monitor...");
        
        try
        {
            _trafficAggregationService.OnTrafficUpdated += async (s, message) =>
            {
                await _pipeServer.BroadcastUpdateAsync(message, stoppingToken);
                
                _logger.LogDebug("Broadcast {ApplicationCount} apps, {AdapterCount} adapters and {DomainCount} domains.",
                    message.Applications.Count, message.Adapters.Count, message.Domains.Count);
            };

            _trafficAggregationService.StartAggregating();

            // Start the command listening pipe loop in the background
            _ = Task.Run(() => _commandServer.StartListeningAsync(stoppingToken), stoppingToken);

            await Task.Delay(-1, stoppingToken);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogError(ex, "Failed to start ETW Monitor. Admin privileges required.");
            throw;
        }
        finally
        {
            _trafficAggregationService.StopAggregating();
        }
    }
}
