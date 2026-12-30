using CommunityToolkit.Mvvm.ComponentModel;

namespace NetVanguard.Core.Models
{
    /// <summary>Traffic totals since the daemon started, and the speed during the latest update.</summary>
    public abstract class TrafficCounters : ObservableObject
    {
        private long _bytesSent;
        public long BytesSent
        {
            get => _bytesSent;
            set => SetProperty(ref _bytesSent, value);
        }

        private long _bytesReceived;
        public long BytesReceived
        {
            get => _bytesReceived;
            set => SetProperty(ref _bytesReceived, value);
        }

        private long _uploadBytesPerSecond;
        public long UploadBytesPerSecond
        {
            get => _uploadBytesPerSecond;
            set => SetProperty(ref _uploadBytesPerSecond, value);
        }

        private long _downloadBytesPerSecond;
        public long DownloadBytesPerSecond
        {
            get => _downloadBytesPerSecond;
            set => SetProperty(ref _downloadBytesPerSecond, value);
        }

        private DateTime _lastSeen;
        /// <summary>When it last had traffic, in local time.</summary>
        public DateTime LastSeen
        {
            get => _lastSeen;
            set => SetProperty(ref _lastSeen, value);
        }

        public void CopyTrafficFrom(TrafficCounters source)
        {
            BytesSent = source.BytesSent;
            BytesReceived = source.BytesReceived;
            UploadBytesPerSecond = source.UploadBytesPerSecond;
            DownloadBytesPerSecond = source.DownloadBytesPerSecond;
            LastSeen = source.LastSeen;
        }
    }
}
