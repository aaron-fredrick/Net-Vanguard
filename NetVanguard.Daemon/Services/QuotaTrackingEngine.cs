using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NetVanguard.Daemon.Services
{
    public class QuotaTrackingEngine : IHostedService
    {
        private readonly ITrafficAggregationService _trafficService;
        private readonly IFirewallManagerService _firewallManager;
        private readonly IQosThrottlingService _qosThrottlingService;
        private readonly ILogger<QuotaTrackingEngine> _logger;
        private readonly ApplicationBlockService _applicationBlocks;
        // Blocked file to process name, which is what a quota is set for.
        private readonly Dictionary<string, string> _blockedPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _pathsNotUnblocked = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<int> _unenforceableProcessIds = new();
        private readonly HashSet<string> _enforcedThrottles = new();

        public QuotaTrackingEngine(
            ITrafficAggregationService trafficService, 
            IFirewallManagerService firewallManager,
            ApplicationBlockService applicationBlocks,
            IQosThrottlingService qosThrottlingService,
            ILogger<QuotaTrackingEngine> logger)
        {
            _trafficService = trafficService;
            _firewallManager = firewallManager;
            _applicationBlocks = applicationBlocks;
            _qosThrottlingService = qosThrottlingService;
            _logger = logger;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            try
            {
                // Windows keeps the blocks when the daemon stops, so continue from what is really there.
                foreach (var path in _applicationBlocks.GetQuotaBlockedPaths()) _blockedPaths[path] = Path.GetFileNameWithoutExtension(path);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not read existing quota blocks, so they will not be lifted automatically.");
            }

            _trafficService.OnTrafficUpdated += OnTrafficUpdated;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _trafficService.OnTrafficUpdated -= OnTrafficUpdated;
            return Task.CompletedTask;
        }

        /// <summary>Lifts blocks whose quota was deleted, raised or restarted. The app itself may have no traffic to report.</summary>
        private void LiftOutdatedBlocks()
        {
            if (_blockedPaths.Count == 0) return;

            var exceeded = _trafficService.GetLimits()
                .Where(limit => limit.TargetType == LimitTargetType.Process && limit.IsQuotaExceeded)
                .Select(limit => limit.TargetName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var (path, _) in _blockedPaths.Where(blocked => !exceeded.Contains(blocked.Value)).ToList())
            {
                try
                {
                    _applicationBlocks.RemoveQuotaBlock(path);
                    _blockedPaths.Remove(path);
                    _pathsNotUnblocked.Remove(path);
                    _logger.LogInformation("Lifted the quota block for {ApplicationPath}.", path);
                }
                catch (Exception ex)
                {
                    // Tried again every second, so log each app only once.
                    if (_pathsNotUnblocked.Add(path)) _logger.LogError(ex, "Could not lift the quota block for {ApplicationPath}.", path);
                }
            }
        }

        private void OnTrafficUpdated(object? sender, TrafficUpdateMessage e)
        {
            LiftOutdatedBlocks();

            foreach (var app in e.Applications)
            {
                // 1. Check Data Quota Blocks
                if (app.DataQuotaBytes.HasValue)
                {
                    if (app.QuotaUsedBytes >= app.DataQuotaBytes.Value && !_blockedPaths.ContainsKey(app.ExecutablePath))
                    {
                        BlockOutboundTraffic(app);
                    }
                }

                // 2. Check Static QoS Throttling Rules
                if (app.ThrottleLimitBps.HasValue && !_enforcedThrottles.Contains(app.ProcessName))
                {
                    _qosThrottlingService.ApplyThrottleRule(app.ProcessName, app.ThrottleLimitBps.Value);
                    _enforcedThrottles.Add(app.ProcessName);
                }
                else if (!app.ThrottleLimitBps.HasValue && _enforcedThrottles.Contains(app.ProcessName))
                {
                    _qosThrottlingService.RemoveThrottleRule(app.ProcessName);
                    _enforcedThrottles.Remove(app.ProcessName);
                }
            }
        }

        private void BlockOutboundTraffic(NetworkApplication app)
        {
            // Without a full path the rule would match every application on the machine.
            if (!FirewallRuleValidator.IsFullExecutablePath(app.ExecutablePath))
            {
                ReportUnenforceableQuota(app, "the app's location is unknown");
                return;
            }

            try
            {
                _firewallManager.AddRule(new FirewallRuleModel
                {
                    Name = ApplicationBlockService.QuotaRulePrefix + app.ExecutablePath,
                    ApplicationName = app.ExecutablePath,
                    Action = FirewallAction.Block,
                    Direction = FirewallDirection.Outbound,
                    Enabled = true
                });
            }
            catch (Exception ex)
            {
                // Whatever Windows reports, traffic monitoring must carry on without the block.
                ReportUnenforceableQuota(app, "Windows Firewall refused the block", ex);
                return;
            }

            _blockedPaths[app.ExecutablePath] = app.ProcessName;
            _logger.LogInformation("{ProcessName} reached its quota of {QuotaBytes} bytes and was blocked.", app.ProcessName, app.DataQuotaBytes);
        }

        private void ReportUnenforceableQuota(NetworkApplication app, string reason, Exception? exception = null)
        {
            // Usage updates arrive every second, so log each process only once.
            if (_unenforceableProcessIds.Add(app.ProcessId))
                _logger.LogWarning(exception, "Cannot enforce the quota for {ProcessName} (PID {ProcessId}): {Reason}.", app.ProcessName, app.ProcessId, reason);

            // Report every time, because replacing a limit clears its recorded problem.
            _trafficService.ReportEnforcementProblem(LimitTargetType.Process, app.ProcessName, $"Cannot enforce: {reason}.");
        }
    }
}
