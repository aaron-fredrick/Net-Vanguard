using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;
using Microsoft.Extensions.Logging;
using NetVanguard.Core.Models;

namespace NetVanguard.Core.Services
{
    public class EtwMonitorService : IEtwMonitorService
    {
        private const string EtwSessionName = "NetVanguard_NetworkMonitorSession";
        private readonly ILogger<EtwMonitorService> _logger;
        private TraceEventSession? _session;

        public EtwMonitorService(ILogger<EtwMonitorService> logger)
        {
            _logger = logger;
        }

        public event EventHandler<NetworkTrafficEventArgs> OnTrafficCaptured = delegate { };

        public void StartMonitoring()
        {
            Task.Run(() =>
            {
                try
                {
                    runEtwSession();
                    _logger.LogInformation("Network capture ended.");
                }
                catch (Exception ex)
                {
                    _logger.LogCritical(ex, "Network capture stopped, so no traffic is being recorded.");
                }
            });
        }

        public void StopMonitoring()
        {
            _session?.Dispose();
        }

        public void Dispose()
        {
            StopMonitoring();
            GC.SuppressFinalize(this);
        }

        private void runEtwSession()
        {
            if (!(TraceEventSession.IsElevated() ?? false))
                throw new UnauthorizedAccessException("ETW Monitoring requires Administrator privileges.");

            using (_session = new TraceEventSession(EtwSessionName))
            {
                _session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);

                var kernel = _session.Source.Kernel;
                kernel.TcpIpRecv += data => raiseTrafficEvent("TCP", isReceive: true, data.ProcessID, data.size, data.saddr, data.daddr, data.sport, data.dport);
                kernel.TcpIpSend += data => raiseTrafficEvent("TCP", isReceive: false, data.ProcessID, data.size, data.saddr, data.daddr, data.sport, data.dport);
                kernel.UdpIpRecv += data => raiseTrafficEvent("UDP", isReceive: true, data.ProcessID, data.size, data.saddr, data.daddr, data.sport, data.dport);
                kernel.UdpIpSend += data => raiseTrafficEvent("UDP", isReceive: false, data.ProcessID, data.size, data.saddr, data.daddr, data.sport, data.dport);
                kernel.TcpIpRecvIPV6 += data => raiseTrafficEvent("TCP", isReceive: true, data.ProcessID, data.size, data.saddr, data.daddr, data.sport, data.dport);
                kernel.TcpIpSendIPV6 += data => raiseTrafficEvent("TCP", isReceive: false, data.ProcessID, data.size, data.saddr, data.daddr, data.sport, data.dport);
                kernel.UdpIpRecvIPV6 += data => raiseTrafficEvent("UDP", isReceive: true, data.ProcessID, data.size, data.saddr, data.daddr, data.sport, data.dport);
                kernel.UdpIpSendIPV6 += data => raiseTrafficEvent("UDP", isReceive: false, data.ProcessID, data.size, data.saddr, data.daddr, data.sport, data.dport);

                _session.Source.Process();
            }
        }

        private void raiseTrafficEvent(string protocol, bool isReceive, int processId, int size, System.Net.IPAddress source, System.Net.IPAddress destination, int srcPort, int destPort)
        {
            OnTrafficCaptured.Invoke(this, new NetworkTrafficEventArgs
            {
                Protocol = protocol,
                IsReceive = isReceive,
                ProcessId = processId,
                Size = size,
                SourceIp = source.ToString(),
                DestinationIp = destination.ToString(),
                SourcePort = srcPort,
                DestinationPort = destPort
            });
        }
    }
}
