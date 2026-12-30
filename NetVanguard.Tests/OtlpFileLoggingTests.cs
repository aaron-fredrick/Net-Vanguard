using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NetVanguard.Core.Logging;

namespace NetVanguard.Tests
{
    // Runs alone: the log is written by a worker thread, and tests that wait for PowerShell can keep every one of them busy.
    [CollectionDefinition(nameof(OtlpFileLoggingTests), DisableParallelization = true)]
    [Collection(nameof(OtlpFileLoggingTests))]
    public sealed class OtlpFileLoggingTests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "nv-log-tests-" + Guid.NewGuid());
        private readonly ManualTimeProvider _time = new();

        [Fact]
        public void Each_line_is_an_otlp_log_record()
        {
            using (var provider = new OtlpFileLoggerProvider(CreateOptions(), _time))
            {
                provider.CreateLogger("Firewall").LogError(
                    new InvalidOperationException("no access"), "Rule {RuleName} failed after {Attempts} tries", "bad \"name\"\nline", 3);
            }

            var line = Assert.Single(File.ReadAllLines(ActivePath));
            var resourceLogs = JsonDocument.Parse(line).RootElement.GetProperty("resourceLogs")[0];
            var scopeLogs = resourceLogs.GetProperty("scopeLogs")[0];
            var record = scopeLogs.GetProperty("logRecords")[0];

            Assert.Equal("test-service", FindAttribute(resourceLogs.GetProperty("resource"), "service.name").GetProperty("stringValue").GetString());
            Assert.Equal("Firewall", scopeLogs.GetProperty("scope").GetProperty("name").GetString());
            Assert.Equal("1767225600000000000", record.GetProperty("timeUnixNano").GetString());
            Assert.Equal(17, record.GetProperty("severityNumber").GetInt32());
            Assert.Equal("Error", record.GetProperty("severityText").GetString());
            Assert.Equal("Rule bad \"name\"\nline failed after 3 tries", record.GetProperty("body").GetProperty("stringValue").GetString());
            Assert.Equal("3", FindAttribute(record, "Attempts").GetProperty("intValue").GetString());
            Assert.Equal("System.InvalidOperationException", FindAttribute(record, "exception.type").GetProperty("stringValue").GetString());
        }

        [Fact]
        public void Repeated_names_in_a_message_are_written_once()
        {
            var record = LogAndRead(logger => logger.LogInformation("Moved {Path} to {Path}", "a", "b"));

            Assert.Equal("Moved a to b", record.GetProperty("body").GetProperty("stringValue").GetString());
            Assert.Equal("a", FindAttribute(record, "Path").GetProperty("stringValue").GetString());
        }

        [Fact]
        public void Values_keep_their_otlp_types()
        {
            var record = LogAndRead(logger => logger.LogInformation(
                "{Whole} {Fraction} {Flag} {Invalid} {Missing}", long.MaxValue, 1.5f, true, double.NaN, null));

            Assert.Equal("9223372036854775807", FindAttribute(record, "Whole").GetProperty("intValue").GetString());
            Assert.Equal(1.5, FindAttribute(record, "Fraction").GetProperty("doubleValue").GetDouble());
            Assert.True(FindAttribute(record, "Flag").GetProperty("boolValue").GetBoolean());
            Assert.Equal("NaN", FindAttribute(record, "Invalid").GetProperty("stringValue").GetString());
        }

        [Fact]
        public void The_current_trace_is_recorded()
        {
            using var activity = new Activity("test").SetIdFormat(ActivityIdFormat.W3C).Start();
            activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;

            var record = LogAndRead(logger => logger.LogInformation("traced"));

            Assert.Equal(activity.TraceId.ToHexString(), record.GetProperty("traceId").GetString());
            Assert.Equal(activity.SpanId.ToHexString(), record.GetProperty("spanId").GetString());
            Assert.Equal(1, record.GetProperty("flags").GetInt32());
        }

        [Fact]
        public void A_full_file_is_rotated_and_only_the_newest_archives_are_kept()
        {
            using (var file = new RollingLogFile(CreateOptions(maxFileBytes: 20, retainedFiles: 2), _time))
            {
                for (int i = 0; i < 6; i++) file.WriteLine($"line-{i}-0123456789");
            }

            Assert.Equal("line-5-0123456789", File.ReadAllText(ActivePath).Trim());
            Assert.Equal(["line-3-0123456789", "line-4-0123456789"], Archives().Select(path => File.ReadAllText(path).Trim()));
        }

        [Fact]
        public void A_new_day_starts_a_new_file()
        {
            using (var file = new RollingLogFile(CreateOptions(), _time))
            {
                file.WriteLine("monday");
                _time.Now += TimeSpan.FromDays(1);
                file.WriteLine("tuesday");
            }

            Assert.Equal("tuesday", File.ReadAllText(ActivePath).Trim());
            Assert.Equal("monday", File.ReadAllText(Assert.Single(Archives())).Trim());
        }

        [Fact]
        public void Restarting_appends_to_the_current_file()
        {
            // The real clock, because the file's own date is compared with it.
            using (var file = new RollingLogFile(CreateOptions(), TimeProvider.System)) file.WriteLine("first");
            using (var file = new RollingLogFile(CreateOptions(), TimeProvider.System)) file.WriteLine("second");

            Assert.Equal(["first", "second"], File.ReadAllLines(ActivePath));
        }

        [Fact]
        public void Logging_does_not_throw_when_the_folder_cannot_be_created()
        {
            Directory.CreateDirectory(_directory);
            var blockingFile = Path.Combine(_directory, "not-a-folder");
            File.WriteAllText(blockingFile, string.Empty);
            var options = CreateOptions();
            options.Directory = blockingFile;

            using var provider = new OtlpFileLoggerProvider(options, _time);
            provider.CreateLogger("Test").LogInformation("still running");
        }

        public void Dispose() => Directory.Delete(_directory, recursive: true);

        private string ActivePath => Path.Combine(_directory, "test.jsonl");

        private IEnumerable<string> Archives() => Directory.GetFiles(_directory, "test-*.jsonl").Order();

        private OtlpFileLoggerOptions CreateOptions(long maxFileBytes = 1024 * 1024, int retainedFiles = 10) => new()
        {
            FileName = "test",
            ServiceName = "test-service",
            Directory = _directory,
            MaxFileBytes = maxFileBytes,
            RetainedFiles = retainedFiles,
            RetentionDays = 36500
        };

        private JsonElement LogAndRead(Action<ILogger> log)
        {
            using (var provider = new OtlpFileLoggerProvider(CreateOptions(), _time)) log(provider.CreateLogger("Test"));

            return JsonDocument.Parse(Assert.Single(File.ReadAllLines(ActivePath))).RootElement
                .GetProperty("resourceLogs")[0].GetProperty("scopeLogs")[0].GetProperty("logRecords")[0];
        }

        private static JsonElement FindAttribute(JsonElement owner, string key) =>
            owner.GetProperty("attributes").EnumerateArray().Single(a => a.GetProperty("key").GetString() == key).GetProperty("value");

        private sealed class ManualTimeProvider : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
            public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        }
    }
}
