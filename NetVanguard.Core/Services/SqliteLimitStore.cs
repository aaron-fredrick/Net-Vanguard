using Microsoft.Data.Sqlite;
using NetVanguard.Core.Models;

namespace NetVanguard.Core.Services;

public sealed class SqliteLimitStore : ILimitStore
{
    private readonly string _connectionString;

    public SqliteLimitStore(string databasePath)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        Execute("""
            CREATE TABLE IF NOT EXISTS Limits (
                TargetType INTEGER NOT NULL,
                TargetName TEXT NOT NULL COLLATE NOCASE,
                QuotaBytes INTEGER,
                QuotaUsedBytes INTEGER NOT NULL,
                ThrottleBytesPerSecond INTEGER,
                PRIMARY KEY (TargetType, TargetName)
            )
            """);
    }

    public IReadOnlyList<TrafficLimitConfiguration> Load()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT TargetType, TargetName, QuotaBytes, QuotaUsedBytes, ThrottleBytesPerSecond FROM Limits";
        using var reader = command.ExecuteReader();

        var limits = new List<TrafficLimitConfiguration>();
        while (reader.Read())
        {
            limits.Add(new TrafficLimitConfiguration
            {
                TargetType = (LimitTargetType)reader.GetInt32(0),
                TargetName = reader.GetString(1),
                DataQuotaBytes = reader.IsDBNull(2) ? null : reader.GetInt64(2),
                QuotaUsedBytes = reader.GetInt64(3),
                UploadLimitBytesPerSecond = reader.IsDBNull(4) ? null : reader.GetInt64(4)
            });
        }
        return limits;
    }

    public void Save(TrafficLimitConfiguration limit) => Execute(
        "INSERT OR REPLACE INTO Limits (TargetType, TargetName, QuotaBytes, QuotaUsedBytes, ThrottleBytesPerSecond) VALUES ($type, $name, $quota, $used, $throttle)",
        ("$type", (int)limit.TargetType),
        ("$name", limit.TargetName),
        ("$quota", limit.DataQuotaBytes),
        ("$used", limit.QuotaUsedBytes),
        ("$throttle", limit.UploadLimitBytesPerSecond));

    public void Delete(LimitTargetType type, string targetName) => Execute(
        "DELETE FROM Limits WHERE TargetType = $type AND TargetName = $name",
        ("$type", (int)type),
        ("$name", targetName));

    private void Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
