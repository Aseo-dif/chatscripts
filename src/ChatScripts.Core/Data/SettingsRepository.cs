using ChatScripts.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChatScripts.Core.Data;

public interface ISettingsRepository
{
    AppSettings Load();
    void Save(AppSettings settings);
}

public sealed class SettingsRepository : ISettingsRepository
{
    private readonly IDatabase _db;

    public SettingsRepository(IDatabase db) => _db = db;

    public AppSettings Load()
    {
        try
        {
            using var connection = _db.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM settings;";
            using var reader = cmd.ExecuteReader();
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            while (reader.Read())
                values[reader.GetString(0)] = reader.IsDBNull(1) ? null : reader.GetString(1);
            return AppSettings.FromDictionary(values);
        }
        catch (SqliteException ex)
        {
            throw new DataAccessException("Settings read failed: " + ex.Message, ex);
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            using var connection = _db.Open();
            using var tx = connection.BeginTransaction();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
            var key = cmd.Parameters.Add("$key", SqliteType.Text);
            var value = cmd.Parameters.Add("$value", SqliteType.Text);
            foreach (var (k, v) in settings.ToDictionary())
            {
                key.Value = k;
                value.Value = (object?)v ?? DBNull.Value;
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
        catch (SqliteException ex)
        {
            throw new DataAccessException("Settings write failed: " + ex.Message, ex);
        }
    }
}
