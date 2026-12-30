using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.Daemon.Services
{
    public class WindowsFirewallService : IFirewallManagerService
    {
        private const string PROG_ID_FWPOLICY2 = "HNetCfg.FwPolicy2";
        private const string PROG_ID_FWRULE = "HNetCfg.FWRule";

        private readonly ILogger<WindowsFirewallService> _logger;

        public WindowsFirewallService(ILogger<WindowsFirewallService> logger)
        {
            _logger = logger;
        }

        public IEnumerable<FirewallRuleModel> GetAllRules()
        {
            var results = new List<FirewallRuleModel>();
            try
            {
                Type typeFwPolicy2 = Type.GetTypeFromProgID(PROG_ID_FWPOLICY2);
                if (typeFwPolicy2 == null) throw new InvalidOperationException("Windows Firewall is not available on this PC.");

                dynamic fwPolicy2 = Activator.CreateInstance(typeFwPolicy2);
                dynamic rules = fwPolicy2.Rules;

                foreach (dynamic rule in (IEnumerable)rules)
                {
                    try
                    {
                        var model = new FirewallRuleModel
                        {
                            Name = rule.Name ?? string.Empty,
                            ApplicationName = rule.ApplicationName,
                            Description = rule.Description,
                            Action = (int)rule.Action == 1 ? FirewallAction.Allow : FirewallAction.Block,
                            Direction = (int)rule.Direction == 1 ? FirewallDirection.Inbound : FirewallDirection.Outbound,
                            Enabled = rule.Enabled,
                            Protocol = rule.Protocol == 256 ? null : (int)rule.Protocol,
                            LocalPorts = rule.LocalPorts == "*" ? null : rule.LocalPorts,
                            RemotePorts = rule.RemotePorts == "*" ? null : rule.RemotePorts,
                            RemoteAddresses = rule.RemoteAddresses == "*" ? null : rule.RemoteAddresses
                        };
                        results.Add(model);
                    }
                    catch
                    {
                        // Some rules might throw exception on certain properties if invalid. Ignore them.
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not read the firewall rules.");
                throw; // An empty list would look like nothing is blocked.
            }
            return results;
        }

        public void AddRule(FirewallRuleModel rule)
        {
            if (FirewallRuleValidator.FindProblem(rule) is { } problem)
                throw new ArgumentException(problem, nameof(rule));

            try
            {
                Type typeFwPolicy2 = Type.GetTypeFromProgID(PROG_ID_FWPOLICY2);
                Type typeFwRule = Type.GetTypeFromProgID(PROG_ID_FWRULE);

                if (typeFwPolicy2 == null || typeFwRule == null)
                    throw new InvalidOperationException("Windows Firewall is not available on this PC.");

                dynamic fwPolicy2 = Activator.CreateInstance(typeFwPolicy2);
                dynamic fwRule = Activator.CreateInstance(typeFwRule);

                fwRule.Name = rule.Name;
                if (!string.IsNullOrEmpty(rule.Description)) fwRule.Description = rule.Description;
                if (!string.IsNullOrEmpty(rule.ApplicationName)) fwRule.ApplicationName = rule.ApplicationName;
                fwRule.Action = rule.Action == FirewallAction.Allow ? 1 : 0;
                fwRule.Direction = rule.Direction == FirewallDirection.Inbound ? 1 : 2;
                fwRule.Enabled = rule.Enabled;

                if (rule.Protocol.HasValue) fwRule.Protocol = rule.Protocol.Value;
                if (!string.IsNullOrEmpty(rule.LocalPorts)) fwRule.LocalPorts = rule.LocalPorts;
                if (!string.IsNullOrEmpty(rule.RemotePorts)) fwRule.RemotePorts = rule.RemotePorts;
                if (!string.IsNullOrEmpty(rule.RemoteAddresses)) fwRule.RemoteAddresses = rule.RemoteAddresses;

                fwPolicy2.Rules.Add(fwRule);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not add firewall rule {RuleName}.", rule.Name);
                throw;
            }
        }

        public void SetRuleEnabled(string ruleName, bool enabled)
        {
            try
            {
                Type typeFwPolicy2 = Type.GetTypeFromProgID(PROG_ID_FWPOLICY2);
                if (typeFwPolicy2 == null) return;

                dynamic fwPolicy2 = Activator.CreateInstance(typeFwPolicy2);
                dynamic rule = fwPolicy2.Rules.Item(ruleName);
                if (rule != null)
                {
                    rule.Enabled = enabled;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not change firewall rule {RuleName}.", ruleName);
                throw;
            }
        }

        public void SetRuleRemoteAddresses(string ruleName, string remoteAddresses)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(remoteAddresses);

            try
            {
                Type typeFwPolicy2 = Type.GetTypeFromProgID(PROG_ID_FWPOLICY2);
                if (typeFwPolicy2 == null) throw new InvalidOperationException("Windows Firewall is not available on this PC.");

                dynamic fwPolicy2 = Activator.CreateInstance(typeFwPolicy2);
                fwPolicy2.Rules.Item(ruleName).RemoteAddresses = remoteAddresses;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not change the addresses of firewall rule {RuleName}.", ruleName);
                throw;
            }
        }

        public void DeleteRule(string ruleName)
        {
            try
            {
                Type typeFwPolicy2 = Type.GetTypeFromProgID(PROG_ID_FWPOLICY2);
                if (typeFwPolicy2 == null) return;

                dynamic fwPolicy2 = Activator.CreateInstance(typeFwPolicy2);
                fwPolicy2.Rules.Remove(ruleName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not delete firewall rule {RuleName}.", ruleName);
                throw;
            }
        }
    }
}
