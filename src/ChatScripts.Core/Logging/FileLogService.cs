using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ChatScripts.Core.Logging;

/// <summary>
/// Техническое логирование. В лог никогда не пишутся тексты шаблонов, содержимое буфера обмена,
/// заголовки окон или нажатия клавиш — только события и коды ошибок.
/// </summary>
public interface ILogService
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}

public sealed class FileLogService : ILogService
{
    private const int RetentionDays = 14;
    private const long MaxFileBytes = 5 * 1024 * 1024;

    private readonly string _directory;
    private readonly object _sync = new();
    private bool _disabled;

    public FileLogService(string directory)
    {
        _directory = directory;
        try
        {
            Directory.CreateDirectory(directory);
            CleanupOldFiles();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Logging disabled: " + ex.Message);
            _disabled = true;
        }
    }

    public void Info(string message) => Write("INFO", message, null);

    public void Warn(string message) => Write("WARN", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        var line = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(" [").Append(level).Append("] [T").Append(Environment.CurrentManagedThreadId).Append("] ")
            .Append(message);

        if (exception is not null)
            line.AppendLine().Append(exception.GetType().FullName).Append(": ").Append(exception.Message)
                .AppendLine().Append(exception.StackTrace);

        var text = line.ToString();
        Debug.WriteLine(text);
        if (_disabled) return;

        lock (_sync)
        {
            try
            {
                var path = Path.Combine(_directory, $"chatscripts-{DateTime.Now:yyyyMMdd}.log");
                if (File.Exists(path) && new FileInfo(path).Length > MaxFileBytes)
                    return; // защита от разрастания лога при повторяющейся ошибке
                File.AppendAllText(path, text + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Логирование не должно ронять приложение.
            }
        }
    }

    private void CleanupOldFiles()
    {
        var threshold = DateTime.Now.AddDays(-RetentionDays);
        foreach (var file in Directory.EnumerateFiles(_directory, "chatscripts-*.log"))
        {
            try
            {
                if (File.GetLastWriteTime(file) < threshold) File.Delete(file);
            }
            catch
            {
                // Не критично.
            }
        }
    }
}

public sealed class NullLogService : ILogService
{
    public static readonly NullLogService Instance = new();
    public void Info(string message) { }
    public void Warn(string message) { }
    public void Error(string message, Exception? exception = null) { }
}
