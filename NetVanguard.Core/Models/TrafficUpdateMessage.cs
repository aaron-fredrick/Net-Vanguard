using System.Collections.Generic;

namespace NetVanguard.Core.Models
{
    public class TrafficUpdateMessage
    {
        public List<NetworkApplication> Applications { get; set; } = new();
        public List<AdapterTraffic> Adapters { get; set; } = new();
        public List<DomainTraffic> Domains { get; set; } = new();

        /// <summary>Average speed of all apps together since the previous update.</summary>
        public long DownloadBytesPerSecond { get; set; }
        public long UploadBytesPerSecond { get; set; }

        public long Timestamp { get; set; } = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}
