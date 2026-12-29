using NetVanguard.Core.Models;

namespace NetVanguard.Core.Services;

/// <summary>Keeps limits, and how much of each quota is used, across restarts.</summary>
public interface ILimitStore
{
    IReadOnlyList<TrafficLimitConfiguration> Load();
    void Save(TrafficLimitConfiguration limit);
    void Delete(LimitTargetType type, string targetName);
}
