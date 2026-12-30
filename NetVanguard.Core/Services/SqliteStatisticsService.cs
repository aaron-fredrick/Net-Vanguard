using Microsoft.Data.Sqlite;

namespace NetVanguard.Core.Services
{
    public class SqliteStatisticsService : IStatisticsService, IDisposable
    {
        private readonly string _connectionString;
        private readonly object _lock = new();
        private readonly StatisticsTable _processes = new("ProcessStats", "ProcessName");
        private readonly StatisticsTable _domains = new("DomainStats", "RemoteAddress");

        public SqliteStatisticsService(string dbPath)
        {
            _connectionString = $"Data Source={dbPath}";
            using var connection = Open();
            _processes.Load(connection);
            _domains.Load(connection);
        }

        public void UpdateProcessStats(string processName, long bytesSent, long bytesReceived, long maxBpsSent, long maxBpsReceived, long blockedBytes)
        {
            lock (_lock) _processes.Add(processName, (bytesSent, bytesReceived, maxBpsSent, maxBpsReceived, blockedBytes));
        }

        public void UpdateDomainStats(string remoteAddress, long bytesSent, long bytesReceived, long maxBpsSent, long maxBpsReceived, long blockedBytes)
        {
            lock (_lock) _domains.Add(remoteAddress, (bytesSent, bytesReceived, maxBpsSent, maxBpsReceived, blockedBytes));
        }

        public (long TotalSent, long TotalReceived, long MaxSent, long MaxReceived, long TotalBlocked) GetProcessLifetimeStats(string processName)
        {
            lock (_lock) return _processes.Get(processName);
        }

        public (long TotalSent, long TotalReceived, long MaxSent, long MaxReceived, long TotalBlocked) GetDomainLifetimeStats(string remoteAddress)
        {
            lock (_lock) return _domains.Get(remoteAddress);
        }

        public void Save()
        {
            lock (_lock)
            {
                if (!_processes.HasChanges && !_domains.HasChanges) return;

                using var connection = Open();
                using var transaction = connection.BeginTransaction(); // Undone when disposed without a commit.
                _processes.WriteChanges(transaction);
                _domains.WriteChanges(transaction);
                transaction.Commit();

                _processes.MarkSaved();
                _domains.MarkSaved();
            }
        }

        public void Dispose()
        {
            Save();
        }

        private SqliteConnection Open()
        {
            var connection = new SqliteConnection(_connectionString);
            connection.Open();
            return connection;
        }

        /// <summary>One table of totals, kept in memory. Only the rows that changed are written back.</summary>
        private sealed class StatisticsTable(string tableName, string keyColumn)
        {
            private readonly Dictionary<string, (long TotalSent, long TotalReceived, long MaxSent, long MaxReceived, long TotalBlocked)> _rows = new();
            private readonly HashSet<string> _changedKeys = new();

            public bool HasChanges => _changedKeys.Count > 0;

            public void Load(SqliteConnection connection)
            {
                using var command = connection.CreateCommand();
                command.CommandText = $"""
                    CREATE TABLE IF NOT EXISTS {tableName} (
                        {keyColumn} TEXT PRIMARY KEY,
                        TotalSent INTEGER,
                        TotalReceived INTEGER,
                        MaxSent INTEGER,
                        MaxReceived INTEGER,
                        TotalBlocked INTEGER DEFAULT 0
                    );
                    SELECT {keyColumn}, TotalSent, TotalReceived, MaxSent, MaxReceived, TotalBlocked FROM {tableName};
                    """;
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    _rows[reader.GetString(0)] = (reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5));
            }

            public (long TotalSent, long TotalReceived, long MaxSent, long MaxReceived, long TotalBlocked) Get(string key) =>
                _rows.GetValueOrDefault(key);

            public void Add(string key, (long Sent, long Received, long PeakSent, long PeakReceived, long Blocked) usage)
            {
                var row = Get(key);
                _rows[key] = (row.TotalSent + usage.Sent, row.TotalReceived + usage.Received,
                    Math.Max(row.MaxSent, usage.PeakSent), Math.Max(row.MaxReceived, usage.PeakReceived), row.TotalBlocked + usage.Blocked);
                _changedKeys.Add(key);
            }

            public void WriteChanges(SqliteTransaction transaction)
            {
                using var command = transaction.Connection!.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"""
                    INSERT OR REPLACE INTO {tableName} ({keyColumn}, TotalSent, TotalReceived, MaxSent, MaxReceived, TotalBlocked)
                    VALUES ($key, $sent, $received, $maxSent, $maxReceived, $blocked);
                    """;
                foreach (var key in _changedKeys)
                {
                    var row = _rows[key];
                    command.Parameters.Clear();
                    command.Parameters.AddWithValue("$key", key);
                    command.Parameters.AddWithValue("$sent", row.TotalSent);
                    command.Parameters.AddWithValue("$received", row.TotalReceived);
                    command.Parameters.AddWithValue("$maxSent", row.MaxSent);
                    command.Parameters.AddWithValue("$maxReceived", row.MaxReceived);
                    command.Parameters.AddWithValue("$blocked", row.TotalBlocked);
                    command.ExecuteNonQuery();
                }
            }

            public void MarkSaved() => _changedKeys.Clear();
        }
    }
}
