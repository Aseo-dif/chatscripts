using System.Globalization;
using ChatScripts.Core.Logging;
using Microsoft.Data.Sqlite;

namespace ChatScripts.Core.Data;

public enum BackupKind
{
    Auto,
    Manual,
    PreMigration,
    PreImport,
    PreRestore,
}

public sealed record BackupInfo(string Path, BackupKind Kind, DateTime CreatedLocal, long SizeBytes);

public sealed class DatabaseInitResult
{
    public bool CreatedNew { get; init; }
    public bool Recovered { get; init; }
    public string? RestoredFromBackup { get; init; }
    public string? CorruptCopyPath { get; init; }
    public int FromVersion { get; init; }
    public int ToVersion { get; init; }
}

public interface IDatabase
{
    string FilePath { get; }
    string BackupDirectory { get; }
    SqliteConnection Open();
    DatabaseInitResult Initialize();
    string CreateBackup(BackupKind kind, string? destinationPath = null);
    IReadOnlyList<BackupInfo> ListBackups();
    void RestoreFromBackup(string backupPath);
    string? TryCreateServiceBackup(BackupKind kind);
}

/// <summary>
/// Файл SQLite в каталоге данных. Отвечает за создание, миграции, проверку целостности,
/// восстановление после повреждения и резервные копии.
/// </summary>
public sealed class Database : IDatabase
{
    private const int KeepAutoBackups = 14;
    private const int KeepServiceBackups = 10;

    private readonly ILogService _log;
    private readonly string _connectionString;

    public Database(string dataDirectory, ILogService log)
    {
        _log = log;
        Directory.CreateDirectory(dataDirectory);
        FilePath = Path.Combine(dataDirectory, "chatscripts.db");
        BackupDirectory = Path.Combine(dataDirectory, "backups");
        _connectionString = BuildConnectionString(FilePath, SqliteOpenMode.ReadWriteCreate);
    }

    public string FilePath { get; }

    public string BackupDirectory { get; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    public DatabaseInitResult Initialize()
    {
        var existed = File.Exists(FilePath) && new FileInfo(FilePath).Length > 0;
        string? corruptCopy = null;
        string? restoredFrom = null;

        if (existed && !IsHealthy(FilePath, out var reason))
        {
            _log.Error("Database integrity check failed: " + reason);
            corruptCopy = QuarantineCorruptFile();
            restoredFrom = TryRestoreLatestValidBackup();
            existed = restoredFrom is not null;
        }

        int fromVersion;
        using (var connection = Open())
        {
            Execute(connection, "PRAGMA journal_mode=WAL;");
            fromVersion = GetUserVersion(connection);
        }

        if (fromVersion > Migrations.CurrentVersion)
            throw new DatabaseTooNewException(fromVersion, Migrations.CurrentVersion);

        if (fromVersion > 0 && fromVersion < Migrations.CurrentVersion)
        {
            TryCreateServiceBackup(BackupKind.PreMigration);
        }

        Migrate();

        return new DatabaseInitResult
        {
            CreatedNew = !existed,
            Recovered = corruptCopy is not null,
            RestoredFromBackup = restoredFrom,
            CorruptCopyPath = corruptCopy,
            FromVersion = fromVersion,
            ToVersion = Migrations.CurrentVersion,
        };
    }

    public string CreateBackup(BackupKind kind, string? destinationPath = null)
    {
        Directory.CreateDirectory(BackupDirectory);
        var path = destinationPath ?? Path.Combine(BackupDirectory, $"chatscripts-{KindToken(kind)}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var temp = path + ".tmp";
        if (File.Exists(temp)) File.Delete(temp);

        using (var source = Open())
        using (var destination = new SqliteConnection(BuildConnectionString(temp, SqliteOpenMode.ReadWriteCreate, pooling: false)))
        {
            destination.Open();
            source.BackupDatabase(destination);
            Execute(destination, "PRAGMA journal_mode=DELETE;");
        }

        File.Move(temp, path, overwrite: true);
        _log.Info($"Backup created ({kind}).");
        PruneBackups();
        return path;
    }

    public IReadOnlyList<BackupInfo> ListBackups()
    {
        if (!Directory.Exists(BackupDirectory)) return [];
        var list = new List<BackupInfo>();
        foreach (var file in Directory.EnumerateFiles(BackupDirectory, "chatscripts-*.db"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var parts = name.Split('-');
            if (parts.Length < 4) continue;
            var kind = TokenToKind(parts[1]);
            if (kind is null) continue;
            var info = new FileInfo(file);
            DateTime created = DateTime.TryParseExact(parts[2] + parts[3], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt)
                ? dt
                : info.LastWriteTime;
            list.Add(new BackupInfo(file, kind.Value, created, info.Length));
        }

        return list.OrderByDescending(b => b.CreatedLocal).ThenByDescending(b => b.Path, StringComparer.Ordinal).ToList();
    }

    public void RestoreFromBackup(string backupPath)
    {
        ValidateBackupFile(backupPath);
        TryCreateServiceBackup(BackupKind.PreRestore);

        using (var source = new SqliteConnection(BuildConnectionString(backupPath, SqliteOpenMode.ReadOnly, pooling: false)))
        using (var destination = Open())
        {
            source.Open();
            source.BackupDatabase(destination);
        }

        SqliteConnection.ClearAllPools();
        using (var connection = Open())
            Execute(connection, "PRAGMA journal_mode=WAL;");
        Migrate();
        _log.Info("Database restored from backup.");
    }

    /// <summary>Проверяет, что файл — корректная база ChatScripts поддерживаемой версии.</summary>
    public static void ValidateBackupFile(string path)
    {
        if (!File.Exists(path)) throw new InvalidBackupException("File not found.");
        try
        {
            using var connection = new SqliteConnection(BuildConnectionString(path, SqliteOpenMode.ReadOnly, pooling: false));
            connection.Open();

            var check = Scalar(connection, "PRAGMA quick_check;")?.ToString();
            if (!string.Equals(check, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidBackupException("Integrity check failed: " + check);

            var version = GetUserVersion(connection);
            if (version > Migrations.CurrentVersion)
                throw new DatabaseTooNewException(version, Migrations.CurrentVersion);

            var tables = Convert.ToInt64(Scalar(connection, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('templates','categories','settings');"), CultureInfo.InvariantCulture);
            if (version < 1 || tables < 3)
                throw new InvalidBackupException("Not a ChatScripts database.");
        }
        catch (SqliteException ex)
        {
            throw new InvalidBackupException("Cannot open database file: " + ex.Message, ex);
        }
    }

    /// <summary>Создаёт служебную копию, если в базе есть данные. Ошибки не прерывают основную операцию.</summary>
    public string? TryCreateServiceBackup(BackupKind kind)
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            return CreateBackup(kind);
        }
        catch (Exception ex)
        {
            _log.Error($"Service backup ({kind}) failed.", ex);
            return null;
        }
    }

    private void Migrate()
    {
        using var connection = Open();
        var version = GetUserVersion(connection);
        foreach (var (stepVersion, sql) in Migrations.Steps)
        {
            if (stepVersion <= version) continue;
            using var tx = connection.BeginTransaction();
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = sql + $"\nPRAGMA user_version = {stepVersion.ToString(CultureInfo.InvariantCulture)};";
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
            _log.Info($"Database migrated to schema v{stepVersion}.");
            version = stepVersion;
        }
    }

    private static bool IsHealthy(string path, out string reason)
    {
        try
        {
            using var connection = new SqliteConnection(BuildConnectionString(path, SqliteOpenMode.ReadWrite, pooling: false));
            connection.Open();
            var result = Scalar(connection, "PRAGMA quick_check;")?.ToString();
            reason = result ?? "null";
            return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
        }
        catch (SqliteException ex)
        {
            reason = $"SQLite error {ex.SqliteErrorCode}: {ex.Message}";
            return false;
        }
    }

    private string QuarantineCorruptFile()
    {
        SqliteConnection.ClearAllPools();
        var dir = Path.Combine(Path.GetDirectoryName(FilePath)!, "corrupt");
        Directory.CreateDirectory(dir);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = Path.Combine(dir, $"chatscripts-{stamp}.db");
        File.Move(FilePath, target, overwrite: true);
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            var side = FilePath + suffix;
            if (File.Exists(side)) File.Move(side, target + suffix, overwrite: true);
        }

        _log.Warn("Corrupt database moved to quarantine folder.");
        return target;
    }

    private string? TryRestoreLatestValidBackup()
    {
        foreach (var backup in ListBackups())
        {
            try
            {
                ValidateBackupFile(backup.Path);
                using (var source = new SqliteConnection(BuildConnectionString(backup.Path, SqliteOpenMode.ReadOnly, pooling: false)))
                using (var destination = Open())
                {
                    source.Open();
                    source.BackupDatabase(destination);
                }

                _log.Info("Database recovered from backup " + Path.GetFileName(backup.Path));
                return backup.Path;
            }
            catch (Exception ex)
            {
                _log.Warn($"Backup {Path.GetFileName(backup.Path)} is not usable: {ex.Message}");
                SqliteConnection.ClearAllPools();
                if (File.Exists(FilePath)) File.Delete(FilePath);
            }
        }

        return null;
    }

    private void PruneBackups()
    {
        try
        {
            foreach (var group in ListBackups().Where(b => b.Kind != BackupKind.Manual).GroupBy(b => b.Kind))
            {
                var keep = group.Key == BackupKind.Auto ? KeepAutoBackups : KeepServiceBackups;
                foreach (var old in group.OrderByDescending(b => b.CreatedLocal).Skip(keep))
                    File.Delete(old.Path);
            }
        }
        catch (Exception ex)
        {
            _log.Warn("Backup pruning failed: " + ex.Message);
        }
    }

    private static string KindToken(BackupKind kind) => kind switch
    {
        BackupKind.Auto => "auto",
        BackupKind.Manual => "manual",
        BackupKind.PreMigration => "premigration",
        BackupKind.PreImport => "preimport",
        BackupKind.PreRestore => "prerestore",
        _ => "other",
    };

    private static BackupKind? TokenToKind(string token) => token switch
    {
        "auto" => BackupKind.Auto,
        "manual" => BackupKind.Manual,
        "premigration" => BackupKind.PreMigration,
        "preimport" => BackupKind.PreImport,
        "prerestore" => BackupKind.PreRestore,
        _ => null,
    };

    private static string BuildConnectionString(string path, SqliteOpenMode mode, bool pooling = true) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Cache = SqliteCacheMode.Private,
            ForeignKeys = true,
            DefaultTimeout = 5,
            Pooling = pooling,
        }.ToString();

    private static int GetUserVersion(SqliteConnection connection) =>
        Convert.ToInt32(Scalar(connection, "PRAGMA user_version;"), CultureInfo.InvariantCulture);

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
