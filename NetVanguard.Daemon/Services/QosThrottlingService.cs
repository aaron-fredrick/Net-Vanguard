using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace NetVanguard.Daemon.Services;

/// <summary>Limits how fast an app can upload. Every method throws when Windows refuses the change.</summary>
public interface IQosThrottlingService
{
    void ApplyUploadLimit(string processName, long bytesPerSecond);
    void RemoveUploadLimit(string processName);
    void RemoveAllUploadLimits();
}

/// <summary>Uses Windows QoS policies, which only act on outgoing traffic. They cannot slow downloads.</summary>
public sealed class QosThrottlingService(IWindowsPowerShell powerShell) : IQosThrottlingService
{
    private const int BitsPerByte = 8;
    private const string PolicyPrefix = "NV_Throttle_";

    private const string RemoveScript =
        "Get-NetQosPolicy -PolicyStore ActiveStore | Where-Object Name -eq $env:NV_POLICY | Remove-NetQosPolicy -Confirm:$false";

    // Removes the existing policy first, because Windows refuses a second one with the same name.
    // The active store is cleared when Windows restarts, so a limit cannot outlive the service for long.
    private const string ApplyScript = RemoveScript +
        "; New-NetQosPolicy -PolicyStore ActiveStore -Name $env:NV_POLICY -AppPathNameMatchCondition $env:NV_APP" +
        " -ThrottleRateActionBitsPerSecond $env:NV_RATE -NetworkProfile All | Out-Null";

    // Earlier versions used the default store, which is permanent.
    private const string RemoveAllScript =
        "@(Get-NetQosPolicy -PolicyStore ActiveStore) + @(Get-NetQosPolicy) | Where-Object Name -like \"$env:NV_PREFIX*\" | Remove-NetQosPolicy -Confirm:$false";

    public void ApplyUploadLimit(string processName, long bytesPerSecond) => powerShell.Run(ApplyScript, new Dictionary<string, string>
    {
        ["NV_POLICY"] = PolicyName(processName),
        ["NV_APP"] = $"{processName}.exe",
        ["NV_RATE"] = (bytesPerSecond * BitsPerByte).ToString(CultureInfo.InvariantCulture)
    });

    public void RemoveUploadLimit(string processName) =>
        powerShell.Run(RemoveScript, new Dictionary<string, string> { ["NV_POLICY"] = PolicyName(processName) });

    public void RemoveAllUploadLimits() =>
        powerShell.Run(RemoveAllScript, new Dictionary<string, string> { ["NV_PREFIX"] = PolicyPrefix });

    // Windows refuses characters such as ( and [ in a policy name, and an app's name can contain them.
    private static string PolicyName(string processName) =>
        PolicyPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(processName.ToLowerInvariant())))[..16];
}
