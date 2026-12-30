using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NetVanguard.Core.Infrastructure;
using NetVanguard.Core.Models;

namespace NetVanguard.App.Services
{
    public class CommandClientService : ICommandClientService
    {
        private async Task<CommandResponse?> SendCommandAsync(CommandMessage request, CancellationToken token)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeConstants.CommandPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await client.ConnectAsync(1000, token); // Wait max 1 second for daemon
                
                using var reader = new StreamReader(client, leaveOpen: true);
                using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };

                var jsonRequest = JsonSerializer.Serialize(request);
                await writer.WriteLineAsync(jsonRequest);

                var jsonResponse = await reader.ReadLineAsync(token);
                if (!string.IsNullOrWhiteSpace(jsonResponse))
                {
                    return JsonSerializer.Deserialize<CommandResponse>(jsonResponse);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Command Pipe Error] {ex.Message}");
            }
            return null;
        }

        public async Task<IEnumerable<FirewallRuleModel>> GetAllRulesAsync(CancellationToken token = default)
        {
            var response = await SendCommandAsync(new CommandMessage { Command = CommandType.GetAllRules }, token);
            if (response?.Success == true && !string.IsNullOrWhiteSpace(response.Payload))
            {
                var rules = JsonSerializer.Deserialize<List<FirewallRuleModel>>(response.Payload);
                if (rules != null) return rules;
            }
            return new List<FirewallRuleModel>();
        }

        public async Task<bool> AddRuleAsync(FirewallRuleModel rule, CancellationToken token = default)
        {
            var payload = JsonSerializer.Serialize(rule);
            var response = await SendCommandAsync(new CommandMessage { Command = CommandType.AddRule, Payload = payload }, token);
            return response?.Success ?? false;
        }

        public async Task<bool> SetRuleEnabledAsync(string ruleName, bool enabled, CancellationToken token = default)
        {
            var payload = JsonSerializer.Serialize(new { Name = ruleName, Enabled = enabled });
            var response = await SendCommandAsync(new CommandMessage { Command = CommandType.SetRuleEnabled, Payload = payload }, token);
            return response?.Success ?? false;
        }

        public async Task<bool> DeleteRuleAsync(string ruleName, CancellationToken token = default)
        {
            var response = await SendCommandAsync(new CommandMessage { Command = CommandType.DeleteRule, Payload = ruleName }, token);
            return response?.Success ?? false;
        }

        public async Task<(bool? IsBlocked, string? Problem)> IsApplicationBlockedAsync(string executablePath)
        {
            var response = await SendWithTimeoutAsync(CommandType.IsApplicationBlocked, executablePath);
            return response is { Success: true, Payload: { } payload }
                ? (JsonSerializer.Deserialize<bool>(payload), null)
                : (null, DescribeProblem(response));
        }

        public async Task<string?> SetApplicationBlockedAsync(string executablePath, bool blocked) =>
            DescribeProblem(await SendWithTimeoutAsync(CommandType.SetApplicationBlocked, JsonSerializer.Serialize(new ApplicationBlockRequest(executablePath, blocked))));

        public async Task<(IReadOnlyList<string>? Sites, string? Problem)> GetBlockedSitesAsync()
        {
            var response = await SendWithTimeoutAsync(CommandType.GetBlockedEndpoints, string.Empty);
            return response is { Success: true, Payload: { } payload }
                ? (JsonSerializer.Deserialize<List<string>>(payload), null)
                : (null, DescribeProblem(response));
        }

        public async Task<string?> SetSiteBlockedAsync(string site, bool blocked) =>
            DescribeProblem(await SendWithTimeoutAsync(CommandType.SetEndpointBlocked, JsonSerializer.Serialize(new EndpointBlockRequest(site, blocked))));

        public async Task<(IReadOnlyList<TrafficLimitConfiguration>? Limits, string? Problem)> GetLimitsAsync()
        {
            var response = await SendWithTimeoutAsync(CommandType.GetLimits, string.Empty);
            return response is { Success: true, Payload: { } payload }
                ? (JsonSerializer.Deserialize<List<TrafficLimitConfiguration>>(payload), null)
                : (null, DescribeProblem(response));
        }

        public async Task<string?> DeleteLimitAsync(LimitTargetType type, string targetName) =>
            DescribeProblem(await SendWithTimeoutAsync(CommandType.DeleteLimit, JsonSerializer.Serialize(new { TargetType = type, TargetName = targetName })));

        public async Task<string?> SetProcessLimitAsync(string processName, long? quotaBytes, long? bytesPerSecond) =>
            DescribeProblem(await SendWithTimeoutAsync(CommandType.SetLimit, JsonSerializer.Serialize(new TrafficLimitConfiguration
            {
                TargetType = LimitTargetType.Process,
                TargetName = processName,
                DataQuotaBytes = quotaBytes,
                UploadLimitBytesPerSecond = bytesPerSecond
            })));

        private async Task<CommandResponse?> SendWithTimeoutAsync(CommandType command, string payload)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            return await SendCommandAsync(new CommandMessage { Command = command, Payload = payload }, timeout.Token);
        }

        private static string? DescribeProblem(CommandResponse? response) => response switch
        {
            { Success: true } => null,
            null => "The background service didn't respond.",
            _ => response.ErrorMessage ?? "The background service reported an unknown problem."
        };

        public async Task<bool> RequestShutdownAsync(CancellationToken token = default)
        {
            // Limited, so a daemon that is stuck cannot keep the app from closing.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));

            var response = await SendCommandAsync(new CommandMessage { Command = CommandType.Shutdown }, timeout.Token);
            return response?.Success ?? false;
        }
    }
}
