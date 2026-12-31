using NetVanguard.Core.Storage;

namespace NetVanguard.Core.Logging
{
    public class OtlpFileLoggerOptions
    {
        /// <summary>Base name of the log files, such as "daemon" for daemon.jsonl.</summary>
        public string FileName { get; set; } = "net-vanguard";

        /// <summary>The OpenTelemetry service.name recorded on every line.</summary>
        public string ServiceName { get; set; } = "net-vanguard";

        public string Directory { get; set; } = DataFolder.Current.Logs;

        /// <summary>The active file is rotated before it grows past this size, and at the start of each day.</summary>
        public long MaxFileBytes { get; set; } = 10 * 1024 * 1024;

        /// <summary>How many rotated files to keep, not counting the active one.</summary>
        public int RetainedFiles { get; set; } = 10;

        public int RetentionDays { get; set; } = 14;
    }
}
