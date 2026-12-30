namespace NetVanguard.Core.Models
{
    public enum CommandType
    {
        GetAllRules,
        AddRule,
        SetRuleEnabled,
        DeleteRule,
        SetLimit,
        GetLimits,
        DeleteLimit,
        Shutdown,
        SetApplicationBlocked,
        IsApplicationBlocked,
        SetEndpointBlocked,
        GetBlockedEndpoints
    }

    /// <summary>For SetApplicationBlocked. IsApplicationBlocked takes the path alone and returns a JSON boolean.</summary>
    public record ApplicationBlockRequest(string ExecutablePath, bool Blocked);

    /// <summary>For SetEndpointBlocked. The target is a domain, address or range. GetBlockedEndpoints returns them as a JSON array.</summary>
    public record EndpointBlockRequest(string Target, bool Blocked);

    public class CommandMessage
    {
        public CommandType Command { get; set; }
        
        /// <summary>
        /// JSON serialized payload (e.g., FirewallRuleModel) if required.
        /// </summary>
        public string? Payload { get; set; }
    }

    public class CommandResponse
    {
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        
        /// <summary>
        /// JSON serialized response data if applicable.
        /// </summary>
        public string? Payload { get; set; }
    }
}
