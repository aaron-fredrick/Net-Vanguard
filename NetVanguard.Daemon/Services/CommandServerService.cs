using System;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetVanguard.Core.Infrastructure;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Daemon.Services
{
    public class CommandServerService : ICommandServerService
    {
        private readonly IFirewallManagerService _firewallService;
        private readonly ApplicationBlockService _applicationBlockService;
        private readonly EndpointBlockService _endpointBlockService;
        private readonly ITrafficAggregationService _trafficAggregationService;
        private readonly IHostApplicationLifetime _applicationLifetime;
        private readonly ILogger<CommandServerService> _logger;

        public CommandServerService(
            IFirewallManagerService firewallService,
            ApplicationBlockService applicationBlockService,
            EndpointBlockService endpointBlockService,
            ITrafficAggregationService trafficAggregationService,
            IHostApplicationLifetime applicationLifetime,
            ILogger<CommandServerService> logger)
        {
            _applicationLifetime = applicationLifetime;
            _firewallService = firewallService;
            _applicationBlockService = applicationBlockService;
            _endpointBlockService = endpointBlockService;
            _trafficAggregationService = trafficAggregationService;
            _logger = logger;
        }

        public async Task StartListeningAsync(CancellationToken token)
        {
            _logger.LogInformation("Command Server listening on {PipeName}", PipeConstants.CommandPipeName);

            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        PipeConstants.CommandPipeName,
                        PipeDirection.InOut,
                        maxNumberOfServerInstances: NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);

                    // Read request
                    using var reader = new StreamReader(server, leaveOpen: true);
                    using var writer = new StreamWriter(server, leaveOpen: true) { AutoFlush = true };

                    var jsonRequest = await reader.ReadLineAsync(token);
                    if (!string.IsNullOrWhiteSpace(jsonRequest))
                    {
                        var request = JsonSerializer.Deserialize<CommandMessage>(jsonRequest);
                        if (request != null)
                        {
                            var response = ProcessCommand(request);
                            var jsonResponse = JsonSerializer.Serialize(response);
                            await writer.WriteLineAsync(jsonResponse);

                            // Only after replying, so the client knows the request arrived.
                            if (request.Command == CommandType.Shutdown) _applicationLifetime.StopApplication();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing command pipe connection.");
                }
            }
        }

        private CommandResponse ProcessCommand(CommandMessage request)
        {
            var response = new CommandResponse { Success = true };

            try
            {
                switch (request.Command)
                {
                    case CommandType.GetAllRules:
                        var rules = _firewallService.GetAllRules();
                        response.Payload = JsonSerializer.Serialize(rules);
                        break;

                    case CommandType.AddRule:
                        if (string.IsNullOrWhiteSpace(request.Payload)) throw new ArgumentException("Payload is empty.");
                        var ruleToAdd = JsonSerializer.Deserialize<FirewallRuleModel>(request.Payload);
                        if (ruleToAdd != null)
                        {
                            if (FirewallRuleValidator.FindProblemWithUserRule(ruleToAdd) is { } problem) throw new ArgumentException(problem);
                            _firewallService.AddRule(ruleToAdd);
                            _logger.LogInformation("Added firewall rule {RuleName}: {RuleAction} {RuleDirection} for {ApplicationPath}.",
                                ruleToAdd.Name, ruleToAdd.Action, ruleToAdd.Direction, ruleToAdd.ApplicationName ?? "all apps");
                        }
                        break;

                    case CommandType.SetRuleEnabled:
                        if (string.IsNullOrWhiteSpace(request.Payload)) throw new ArgumentException("Payload is empty.");
                        var enableCmd = JsonSerializer.Deserialize<SetRuleEnabledPayload>(request.Payload);
                        if (enableCmd != null)
                        {
                            _firewallService.SetRuleEnabled(enableCmd.Name, enableCmd.Enabled);
                            _logger.LogInformation("Set firewall rule {RuleName} enabled to {RuleEnabled}.", enableCmd.Name, enableCmd.Enabled);
                        }
                        break;

                    case CommandType.DeleteRule:
                        if (string.IsNullOrWhiteSpace(request.Payload)) throw new ArgumentException("Payload is empty.");
                        _firewallService.DeleteRule(request.Payload); // payload is directly the string name
                        _logger.LogInformation("Deleted firewall rule {RuleName}.", request.Payload);
                        break;
                        
                    case CommandType.SetLimit:
                        if (string.IsNullOrWhiteSpace(request.Payload)) throw new ArgumentException("Payload is empty.");
                        var limitCmd = JsonSerializer.Deserialize<SetLimitPayload>(request.Payload);
                        if (limitCmd != null) 
                        {
                            if (limitCmd.TargetType != LimitTargetType.Process) throw new ArgumentException("Only apps can have limits.");
                            _trafficAggregationService.SetLimit(new TrafficLimitConfiguration 
                            { 
                                TargetType = limitCmd.TargetType, 
                                TargetName = limitCmd.TargetName, 
                                DataQuotaBytes = limitCmd.DataQuotaBytes, 
                                UploadLimitBytesPerSecond = limitCmd.UploadLimitBytesPerSecond 
                            });
                            _logger.LogInformation("Set {TargetType} limit for {TargetName}: quota {QuotaBytes} bytes, upload {UploadBytesPerSecond} bytes/s.",
                                limitCmd.TargetType, limitCmd.TargetName, limitCmd.DataQuotaBytes, limitCmd.UploadLimitBytesPerSecond);
                        }
                        break;
                        
                    case CommandType.GetLimits:
                        var limits = _trafficAggregationService.GetLimits();
                        response.Payload = JsonSerializer.Serialize(limits);
                        break;
                        
                    case CommandType.DeleteLimit:
                        if (string.IsNullOrWhiteSpace(request.Payload)) throw new ArgumentException("Payload is empty.");
                        var delCmd = JsonSerializer.Deserialize<DeleteLimitPayload>(request.Payload);
                        if (delCmd != null)
                        {
                            _trafficAggregationService.DeleteLimit(delCmd.TargetType, delCmd.TargetName);
                            _logger.LogInformation("Deleted {TargetType} limit for {TargetName}.", delCmd.TargetType, delCmd.TargetName);
                        }
                        break;

                    case CommandType.SetApplicationBlocked:
                        if (string.IsNullOrWhiteSpace(request.Payload)) throw new ArgumentException("Payload is empty.");
                        if (JsonSerializer.Deserialize<ApplicationBlockRequest>(request.Payload) is { } block)
                        {
                            // First, or the quota would block the app again straight away.
                            if (!block.Blocked) _trafficAggregationService.RestartExceededQuota(Path.GetFileNameWithoutExtension(block.ExecutablePath));
                            _applicationBlockService.SetBlocked(block.ExecutablePath, block.Blocked);
                            _logger.LogInformation("Set blocked to {Blocked} for {ApplicationPath}.", block.Blocked, block.ExecutablePath);
                        }
                        break;

                    case CommandType.IsApplicationBlocked:
                        if (string.IsNullOrWhiteSpace(request.Payload)) throw new ArgumentException("Payload is empty.");
                        response.Payload = JsonSerializer.Serialize(_applicationBlockService.IsBlocked(request.Payload));
                        break;

                    case CommandType.SetEndpointBlocked:
                        if (string.IsNullOrWhiteSpace(request.Payload)) throw new ArgumentException("Payload is empty.");
                        if (JsonSerializer.Deserialize<EndpointBlockRequest>(request.Payload) is { } endpoint)
                        {
                            var target = EndpointTarget.Parse(endpoint.Target);
                            _endpointBlockService.SetBlocked(target, endpoint.Blocked);
                            _logger.LogInformation("Set blocked to {Blocked} for {Endpoint}.", endpoint.Blocked, target.Name);
                        }
                        break;

                    case CommandType.GetBlockedEndpoints:
                        response.Payload = JsonSerializer.Serialize(_endpointBlockService.GetBlockedTargets());
                        break;

                    case CommandType.Shutdown:
                        _logger.LogInformation("A client asked the daemon to stop.");
                        break;

                    default:
                        response.Success = false;
                        response.ErrorMessage = "Unknown command type.";
                        break;
                }
            }
            catch (Exception ex)
            {
                response.Success = false;
                response.ErrorMessage = ex.Message;
                _logger.LogError(ex, "Failed to process command {Command}.", request.Command);
            }

            return response;
        }

        public class SetRuleEnabledPayload
        {
            public string Name { get; set; } = string.Empty;
            public bool Enabled { get; set; }
        }

        public class SetLimitPayload
        {
            public NetVanguard.Core.Models.LimitTargetType TargetType { get; set; }
            public string TargetName { get; set; } = string.Empty;
            public long? DataQuotaBytes { get; set; }
            public long? UploadLimitBytesPerSecond { get; set; }
        }
        
        public class DeleteLimitPayload
        {
            public NetVanguard.Core.Models.LimitTargetType TargetType { get; set; }
            public string TargetName { get; set; } = string.Empty;
        }
    }
}
