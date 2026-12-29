using NetVanguard.Core.Models;

namespace NetVanguard.Core.Services
{
    public interface ITrafficAggregationService
    {
        event EventHandler<TrafficUpdateMessage> OnTrafficUpdated;
        void StartAggregating();
        void StopAggregating();
        void SetLimit(TrafficLimitConfiguration config);
        IEnumerable<TrafficLimitConfiguration> GetLimits();
        void DeleteLimit(LimitTargetType type, string targetName);

        /// <summary>Starts an exceeded quota again from zero. Does nothing when the app has no exceeded quota.</summary>
        void RestartExceededQuota(string processName);

        /// <summary>
        /// Records why a limit is not being enforced, so clients can show it. Setting the limit again clears it.
        /// </summary>
        void ReportEnforcementProblem(LimitTargetType type, string targetName, string problem);
    }
}
