using System.Reflection;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace NetVanguard.Core.Logging
{
    public static class OtlpFileLoggingExtensions
    {
        public static ILoggingBuilder AddOtlpFile(this ILoggingBuilder builder, OtlpFileLoggerOptions options)
        {
            // Registered through a factory so the container disposes it, which writes out queued lines.
            builder.Services.AddSingleton<ILoggerProvider>(_ => new OtlpFileLoggerProvider(options, TimeProvider.System));
            return builder;
        }
    }

    /// <summary>
    /// Writes logs on a background task, so a slow or full disk never blocks the code that is logging.
    /// </summary>
    public sealed class OtlpFileLoggerProvider : ILoggerProvider
    {
        private const int QueueCapacity = 8192;
        private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3);

        private readonly Channel<string> _lines = Channel.CreateBounded<string>(
            new BoundedChannelOptions(QueueCapacity) { SingleReader = true });
        private readonly OtlpLogFormatter _formatter;
        private readonly RollingLogFile _file;
        private readonly TimeProvider _timeProvider;
        private readonly Task _writer;
        private int _droppedLines;
        private bool _isFailing;

        public OtlpFileLoggerProvider(OtlpFileLoggerOptions options, TimeProvider timeProvider)
        {
            var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
            _formatter = new OtlpLogFormatter(options.ServiceName, version);
            _file = new RollingLogFile(options, timeProvider);
            _timeProvider = timeProvider;
            _writer = Task.Run(WriteQueuedLinesAsync);
        }

        public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

        public void Dispose()
        {
            _lines.Writer.TryComplete();
            _writer.Wait(ShutdownTimeout);
        }

        private void Enqueue(string line)
        {
            if (!_lines.Writer.TryWrite(line)) Interlocked.Increment(ref _droppedLines);
        }

        private async Task WriteQueuedLinesAsync()
        {
            while (await _lines.Reader.WaitToReadAsync())
            {
                while (_lines.Reader.TryRead(out var line)) TryWrite(() => _file.WriteLine(line));

                int dropped = Interlocked.Exchange(ref _droppedLines, 0);
                if (dropped > 0) TryWrite(() => _file.WriteLine(FormatDroppedLines(dropped)));

                TryWrite(_file.Flush);
            }

            _file.Dispose();
        }

        private void TryWrite(Action write)
        {
            try
            {
                write();
                _isFailing = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The log itself is unavailable, so the console is the only place left to say so.
                if (!_isFailing) Console.Error.WriteLine($"Cannot write the log file: {ex.Message}");
                _isFailing = true;
                _file.Dispose();
            }
        }

        private string FormatDroppedLines(int count) => _formatter.Format(
            _timeProvider.GetUtcNow(), LogLevel.Warning, typeof(OtlpFileLoggerProvider).FullName!,
            $"{count} log lines were dropped because the queue was full.", null, null);

        private sealed class FileLogger(OtlpFileLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;

                provider.Enqueue(provider._formatter.Format(
                    provider._timeProvider.GetUtcNow(), logLevel, category, formatter(state, exception),
                    state as IEnumerable<KeyValuePair<string, object?>>, exception));
            }
        }
    }
}
