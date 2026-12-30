using System;
using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NetVanguard.Core.Models
{
    public enum ShowcaseType
    {
        Process,
        Apps, // Excludes services, DLLs, etc.
        Adapter,
        Domain
    }

    public partial class NetworkProfile : ObservableObject
    {
        private string _id = string.Empty;
        public string Id
        {
            get => _id;
            set => SetProperty(ref _id, value);
        }

        private string _name = string.Empty;
        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        public NetworkInterfaceType InterfaceType { get; set; }
        public long TotalBytesSent { get; set; }
        public long TotalBytesReceived { get; set; }
        
        public long? QuotaLimitBytes { get; set; }
        public bool IsQuotaExceeded => 
            QuotaLimitBytes.HasValue && (TotalBytesSent + TotalBytesReceived) >= QuotaLimitBytes.Value;
    }

    public partial class NetworkApplication : TrafficCounters
    {
        public int ProcessId { get; set; }

        /// <summary>Null when unknown. Needed with the number, because Windows reuses the numbers of closed processes.</summary>
        public DateTime? ProcessStartTime { get; set; }

        public bool IsSameProcess(NetworkApplication other) =>
            ProcessId == other.ProcessId && ProcessStartTime == other.ProcessStartTime;

        private string _processName = string.Empty;
        public string ProcessName
        {
            get => _processName;
            set => SetProperty(ref _processName, value);
        }

        private string _executablePath = string.Empty;
        public string ExecutablePath
        {
            get => _executablePath;
            set => SetProperty(ref _executablePath, value);
        }

        public System.Collections.Generic.List<string> ConnectedDomains { get; set; } = new();

        private bool _isWindowsService;
        public bool IsWindowsService
        {
            get => _isWindowsService;
            set => SetProperty(ref _isWindowsService, value);
        }

        private long? _dataQuotaBytes;
        public long? DataQuotaBytes
        {
            get => _dataQuotaBytes;
            set => SetProperty(ref _dataQuotaBytes, value);
        }

        private long _quotaUsedBytes;
        /// <summary>Counted across every process of the app since the quota was set. Zero without a quota.</summary>
        public long QuotaUsedBytes
        {
            get => _quotaUsedBytes;
            set => SetProperty(ref _quotaUsedBytes, value);
        }

        private long? _uploadLimitBytesPerSecond;
        public long? UploadLimitBytesPerSecond
        {
            get => _uploadLimitBytesPerSecond;
            set => SetProperty(ref _uploadLimitBytesPerSecond, value);
        }

        private bool _isBlocked;
        public bool IsBlocked
        {
            get => _isBlocked;
            set => SetProperty(ref _isBlocked, value);
        }

        public long? BandwidthLimitKbps { get; set; }

        private long _lifetimeTotalBytesSent;
        public long LifetimeTotalBytesSent
        {
            get => _lifetimeTotalBytesSent;
            set => SetProperty(ref _lifetimeTotalBytesSent, value);
        }

        private long _lifetimeTotalBytesReceived;
        public long LifetimeTotalBytesReceived
        {
            get => _lifetimeTotalBytesReceived;
            set => SetProperty(ref _lifetimeTotalBytesReceived, value);
        }

        private long _lifetimeMaxBytesSent;
        public long LifetimeMaxBytesSent
        {
            get => _lifetimeMaxBytesSent;
            set => SetProperty(ref _lifetimeMaxBytesSent, value);
        }

        private long _lifetimeMaxBytesReceived;
        public long LifetimeMaxBytesReceived
        {
            get => _lifetimeMaxBytesReceived;
            set => SetProperty(ref _lifetimeMaxBytesReceived, value);
        }

        private long _lifetimeTotalBytesBlocked;
        public long LifetimeTotalBytesBlocked
        {
            get => _lifetimeTotalBytesBlocked;
            set => SetProperty(ref _lifetimeTotalBytesBlocked, value);
        }
    }

    public partial class AdapterTraffic : TrafficCounters
    {
        private string _name = string.Empty;
        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        private string _interfaceId = string.Empty;
        public string InterfaceId
        {
            get => _interfaceId;
            set => SetProperty(ref _interfaceId, value);
        }
    }

    public partial class DomainTraffic : TrafficCounters
    {
        private string _domainName = "Resolving...";
        public string DomainName
        {
            get => _domainName;
            set => SetProperty(ref _domainName, value);
        }

        private string _remoteIp = string.Empty;
        public string RemoteIp
        {
            get => _remoteIp;
            set => SetProperty(ref _remoteIp, value);
        }

        public System.Collections.Generic.List<string> EngagingProcesses { get; set; } = new();
        public System.Collections.Generic.List<string> DnsRecords { get; set; } = new();

        private long _lifetimeTotalBytesSent;
        public long LifetimeTotalBytesSent
        {
            get => _lifetimeTotalBytesSent;
            set => SetProperty(ref _lifetimeTotalBytesSent, value);
        }

        private long _lifetimeTotalBytesReceived;
        public long LifetimeTotalBytesReceived
        {
            get => _lifetimeTotalBytesReceived;
            set => SetProperty(ref _lifetimeTotalBytesReceived, value);
        }

        private long _lifetimeMaxBytesSent;
        public long LifetimeMaxBytesSent
        {
            get => _lifetimeMaxBytesSent;
            set => SetProperty(ref _lifetimeMaxBytesSent, value);
        }

        private long _lifetimeMaxBytesReceived;
        public long LifetimeMaxBytesReceived
        {
            get => _lifetimeMaxBytesReceived;
            set => SetProperty(ref _lifetimeMaxBytesReceived, value);
        }

        private long _lifetimeTotalBytesBlocked;
        public long LifetimeTotalBytesBlocked
        {
            get => _lifetimeTotalBytesBlocked;
            set => SetProperty(ref _lifetimeTotalBytesBlocked, value);
        }
    }

    public class NetworkConnection
    {
        public string RemoteAddress { get; set; } = string.Empty;
        public int RemotePort { get; set; }
        public string LocalAddress { get; set; } = string.Empty;
        public int LocalPort { get; set; }
        public ProtocolType Protocol { get; set; }
        public int OwningProcessId { get; set; }
        public long CurrentDownloadSpeedBps { get; set; }
        public long CurrentUploadSpeedBps { get; set; }
    }

    public enum LimitTargetType
    {
        Process,
        Domain,
        Adapter
    }

    public partial class TrafficLimitConfiguration : ObservableObject
    {
        public LimitTargetType TargetType { get; set; }
        public string TargetName { get; set; } = string.Empty;
        public long? DataQuotaBytes { get; set; }
        public long QuotaUsedBytes { get; set; }
        public long? UploadLimitBytesPerSecond { get; set; }

        public bool IsQuotaExceeded => DataQuotaBytes is { } quota && QuotaUsedBytes >= quota;

        /// <summary>Why the limit is not being enforced, or null when there is no known problem.</summary>
        public string? EnforcementProblem { get; set; }

        private long _totalBytesBlocked;
        public long TotalBytesBlocked
        {
            get => _totalBytesBlocked;
            set => SetProperty(ref _totalBytesBlocked, value);
        }
    }
}
