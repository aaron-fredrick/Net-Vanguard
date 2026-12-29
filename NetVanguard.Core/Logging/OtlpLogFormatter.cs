using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace NetVanguard.Core.Logging
{
    /// <summary>
    /// Formats log records as OTLP JSON, one export request per line, as described by the OpenTelemetry
    /// Protocol File Exporter specification. An OpenTelemetry Collector can read the files directly.
    /// </summary>
    public sealed class OtlpLogFormatter
    {
        private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private readonly string _serviceName;
        private readonly string _serviceVersion;
        private readonly string _instanceId = Guid.NewGuid().ToString();

        public OtlpLogFormatter(string serviceName, string serviceVersion)
        {
            _serviceName = serviceName;
            _serviceVersion = serviceVersion;
        }

        public string Format(DateTimeOffset timestamp, LogLevel level, string category, string message,
            IEnumerable<KeyValuePair<string, object?>>? properties, Exception? exception)
        {
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer, WriterOptions))
            {
                json.WriteStartObject();
                json.WriteStartArray("resourceLogs");
                json.WriteStartObject();

                json.WriteStartObject("resource");
                json.WriteStartArray("attributes");
                WriteAttribute(json, "service.name", _serviceName);
                WriteAttribute(json, "service.version", _serviceVersion);
                WriteAttribute(json, "service.instance.id", _instanceId);
                WriteAttribute(json, "process.pid", Environment.ProcessId);
                WriteAttribute(json, "os.type", "windows");
                json.WriteEndArray();
                json.WriteEndObject();

                json.WriteStartArray("scopeLogs");
                json.WriteStartObject();
                json.WriteStartObject("scope");
                json.WriteString("name", category);
                json.WriteEndObject();

                json.WriteStartArray("logRecords");
                WriteRecord(json, timestamp, level, message, properties, exception);
                json.WriteEndArray();

                json.WriteEndObject();
                json.WriteEndArray();

                json.WriteEndObject();
                json.WriteEndArray();
                json.WriteEndObject();
            }

            return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }

        private static void WriteRecord(Utf8JsonWriter json, DateTimeOffset timestamp, LogLevel level, string message,
            IEnumerable<KeyValuePair<string, object?>>? properties, Exception? exception)
        {
            // OTLP JSON writes 64-bit integers as strings.
            var unixNanoseconds = ((timestamp.UtcTicks - DateTime.UnixEpoch.Ticks) * 100).ToString(CultureInfo.InvariantCulture);

            json.WriteStartObject();
            json.WriteString("timeUnixNano", unixNanoseconds);
            json.WriteString("observedTimeUnixNano", unixNanoseconds);
            json.WriteNumber("severityNumber", GetSeverityNumber(level));
            json.WriteString("severityText", level.ToString());
            json.WriteStartObject("body");
            json.WriteString("stringValue", message);
            json.WriteEndObject();

            json.WriteStartArray("attributes");

            // OTLP forbids repeated keys, which a message template that uses a name twice would produce.
            var writtenNames = new HashSet<string> { "{OriginalFormat}" };
            foreach (var (name, value) in properties ?? [])
            {
                if (writtenNames.Add(name)) WriteAttribute(json, name, value);
            }
            if (exception != null)
            {
                WriteAttribute(json, "exception.type", exception.GetType().FullName);
                WriteAttribute(json, "exception.message", exception.Message);
                WriteAttribute(json, "exception.stacktrace", exception.ToString());
            }
            json.WriteEndArray();

            if (Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity)
            {
                json.WriteString("traceId", activity.TraceId.ToHexString());
                json.WriteString("spanId", activity.SpanId.ToHexString());
                json.WriteNumber("flags", (int)activity.ActivityTraceFlags);
            }
            json.WriteEndObject();
        }

        private static void WriteAttribute(Utf8JsonWriter json, string name, object? value)
        {
            json.WriteStartObject();
            json.WriteString("key", name);
            json.WriteStartObject("value");
            switch (value)
            {
                case null:
                    break;
                case bool boolean:
                    json.WriteBoolean("boolValue", boolean);
                    break;
                case byte or short or ushort or int or uint or long:
                    json.WriteString("intValue", Convert.ToString(value, CultureInfo.InvariantCulture));
                    break;
                case float or double when double.IsFinite(Convert.ToDouble(value, CultureInfo.InvariantCulture)):
                    json.WriteNumber("doubleValue", Convert.ToDouble(value, CultureInfo.InvariantCulture));
                    break;
                default:
                    json.WriteString("stringValue", Convert.ToString(value, CultureInfo.InvariantCulture));
                    break;
            }
            json.WriteEndObject();
            json.WriteEndObject();
        }

        private static int GetSeverityNumber(LogLevel level) => level switch
        {
            LogLevel.Trace => 1,
            LogLevel.Debug => 5,
            LogLevel.Information => 9,
            LogLevel.Warning => 13,
            LogLevel.Error => 17,
            LogLevel.Critical => 21,
            _ => 0
        };
    }
}
