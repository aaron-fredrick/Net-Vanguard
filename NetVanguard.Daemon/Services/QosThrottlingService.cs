using System.Globalization;
using Microsoft.Extensions.Logging;

namespace NetVanguard.Daemon.Services
{
    public interface IQosThrottlingService
    {
        void ApplyThrottleRule(string processName, long bitsPerSecond);
        void RemoveThrottleRule(string processName);
    }

    public class QosThrottlingService : IQosThrottlingService
    {
        private const string PolicyPrefix = "NV_Throttle_";

        // Compared with -eq, because -Name would treat characters such as [ ] in an app's name as wildcards.
        private const string RemoveScript =
            "Get-NetQosPolicy | Where-Object Name -eq $env:NV_POLICY | Remove-NetQosPolicy -Confirm:$false";

        // Removes the existing policy first, because Windows refuses a second one with the same name.
        private const string ApplyScript = RemoveScript +
            "; New-NetQosPolicy -Name $env:NV_POLICY -AppPathNameMatchCondition $env:NV_APP -ThrottleRateActionBitsPerSecond $env:NV_RATE -NetworkProfile All | Out-Null";

        private readonly IWindowsPowerShell _powerShell;
        private readonly ILogger<QosThrottlingService> _logger;

        public QosThrottlingService(IWindowsPowerShell powerShell, ILogger<QosThrottlingService> logger)
        {
            _powerShell = powerShell;
            _logger = logger;
        }

        public void ApplyThrottleRule(string processName, long bitsPerSecond)
        {
            try
            {
                _powerShell.Run(ApplyScript, new Dictionary<string, string>
                {
                    ["NV_POLICY"] = PolicyName(processName),
                    ["NV_APP"] = processName,
                    ["NV_RATE"] = bitsPerSecond.ToString(CultureInfo.InvariantCulture)
                });
                _logger.LogInformation("Applied a throttle of {BitsPerSecond} bits/s to {ProcessName}.", bitsPerSecond, processName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not apply the throttle for {ProcessName}.", processName);
            }
        }

        public void RemoveThrottleRule(string processName)
        {
            try
            {
                _powerShell.Run(RemoveScript, new Dictionary<string, string> { ["NV_POLICY"] = PolicyName(processName) });
                _logger.LogInformation("Removed the throttle for {ProcessName}.", processName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not remove the throttle for {ProcessName}.", processName);
            }
        }

        private static string PolicyName(string processName) => PolicyPrefix + processName.Replace(".exe", "");
    }
}
