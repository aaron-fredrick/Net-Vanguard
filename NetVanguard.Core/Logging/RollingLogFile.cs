using NetVanguard.Core.Storage;
using System.Globalization;
using System.Text;

namespace NetVanguard.Core.Logging
{
    /// <summary>
    /// Appends lines to one active file, and moves it aside when it is full or a new day starts.
    /// Not thread-safe.
    /// </summary>
    public sealed class RollingLogFile : IDisposable
    {
        private readonly OtlpFileLoggerOptions _options;
        private readonly TimeProvider _timeProvider;
        private readonly string _activePath;
        private FileStream? _stream;
        private DateTime _activeDay;
        private int _archiveSequence;

        public RollingLogFile(OtlpFileLoggerOptions options, TimeProvider timeProvider)
        {
            _options = options;
            _timeProvider = timeProvider;
            _activePath = Path.Combine(options.Directory, $"{options.FileName}.jsonl");
        }

        private DateTime Now => _timeProvider.GetLocalNow().DateTime;

        public void WriteLine(string line)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");

            var stream = _stream ?? Open();
            bool isFull = stream.Length + bytes.Length > _options.MaxFileBytes;
            if (stream.Length > 0 && (isFull || Now.Date != _activeDay))
                stream = Rotate();

            stream.Write(bytes);
        }

        public void Flush() => _stream?.Flush();

        public void Dispose()
        {
            _stream?.Dispose();
            _stream = null;
        }

        private FileStream Open()
        {
            SecureDirectory.EnsureExists(_options.Directory);
            _activeDay = File.Exists(_activePath) ? File.GetLastWriteTime(_activePath).Date : Now.Date;
            _stream = new FileStream(_activePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return _stream;
        }

        private FileStream Rotate()
        {
            Dispose();
            File.Move(_activePath, NextArchivePath());
            DeleteExpiredArchives();

            var stream = Open();
            _activeDay = Now.Date;
            return stream;
        }

        private string NextArchivePath()
        {
            var timestamp = Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            while (true)
            {
                // The sequence keeps names unique and in order when files fill within one millisecond.
                var path = Path.Combine(_options.Directory, $"{_options.FileName}-{timestamp}-{_archiveSequence++:D6}.jsonl");
                if (!File.Exists(path)) return path;
            }
        }

        private void DeleteExpiredArchives()
        {
            var oldestAllowed = Now.AddDays(-_options.RetentionDays);
            var newestFirst = Directory.GetFiles(_options.Directory, $"{_options.FileName}-*.jsonl")
                .OrderByDescending(path => path, StringComparer.Ordinal)
                .ToList();

            for (int i = 0; i < newestFirst.Count; i++)
            {
                if (i < _options.RetainedFiles && File.GetLastWriteTime(newestFirst[i]) >= oldestAllowed) continue;

                try { File.Delete(newestFirst[i]); }
                catch (IOException) { /* Open in another program; the next rotation tries again. */ }
            }
        }
    }
}
