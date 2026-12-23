namespace ChatScripts.Core.Data;

public class DataAccessException : Exception
{
    public DataAccessException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Попытка сохранить второе активное шаблон с тем же сочетанием клавиш.</summary>
public sealed class HotkeyConflictException : DataAccessException
{
    public HotkeyConflictException(Exception? inner = null) : base("Hotkey is already used by another active template.", inner) { }
}

/// <summary>База данных создана более новой версией приложения.</summary>
public sealed class DatabaseTooNewException : DataAccessException
{
    public DatabaseTooNewException(int fileVersion, int supportedVersion)
        : base($"Database schema version {fileVersion} is newer than supported {supportedVersion}.")
    {
        FileVersion = fileVersion;
        SupportedVersion = supportedVersion;
    }

    public int FileVersion { get; }
    public int SupportedVersion { get; }
}

public sealed class InvalidBackupException : DataAccessException
{
    public InvalidBackupException(string message, Exception? inner = null) : base(message, inner) { }
}
