using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NetVanguard.Core.Models;

namespace NetVanguard.App.Services
{
    public interface ICommandClientService
    {
        Task<IEnumerable<FirewallRuleModel>> GetAllRulesAsync(CancellationToken token = default);
        Task<bool> AddRuleAsync(FirewallRuleModel rule, CancellationToken token = default);
        Task<bool> SetRuleEnabledAsync(string ruleName, bool enabled, CancellationToken token = default);
        Task<bool> DeleteRuleAsync(string ruleName, CancellationToken token = default);
        /// <summary>Whether Net-Vanguard blocks the app, or null and the reason when that is not known.</summary>
        Task<(bool? IsBlocked, string? Problem)> IsApplicationBlockedAsync(string executablePath);

        /// <summary>Returns why the change failed, or null once Windows has applied it.</summary>
        Task<string?> SetApplicationBlockedAsync(string executablePath, bool blocked);

        /// <summary>The domains and addresses blocked for every app, or null and the reason when they are not known.</summary>
        Task<(IReadOnlyList<string>? Sites, string? Problem)> GetBlockedSitesAsync();

        /// <summary>Returns why the change failed, or null once Windows has applied it.</summary>
        Task<string?> SetSiteBlockedAsync(string site, bool blocked);

        /// <summary>The saved limits, or null and the reason when they are not known.</summary>
        Task<(IReadOnlyList<TrafficLimitConfiguration>? Limits, string? Problem)> GetLimitsAsync();

        /// <summary>Returns why the limit was not deleted, or null once it is.</summary>
        Task<string?> DeleteLimitAsync(LimitTargetType type, string targetName);

        /// <summary>Returns why the limit was not saved, or null when it was. A null limit means none.</summary>
        Task<string?> SetProcessLimitAsync(string processName, long? quotaBytes, long? bytesPerSecond);

        Task<bool> RequestShutdownAsync(CancellationToken token = default);
    }
}
