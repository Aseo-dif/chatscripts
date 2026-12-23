using System.IO;

namespace ChatScripts.App.Infrastructure;

/// <summary>Аргументы командной строки.</summary>
public sealed class StartupOptions
{
    /// <summary>Запуск из автозагрузки Windows.</summary>
    public bool Autostart { get; private init; }

    /// <summary>Запустить сразу в трей.</summary>
    public bool Minimized { get; private init; }

    /// <summary>Отдельный каталог данных (для тестов и нескольких профилей).</summary>
    public string? DataDirectory { get; private init; }

    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        bool autostart = false, minimized = false;
        string? dataDir = null;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--autostart":
                    autostart = true;
                    break;
                case "--minimized":
                    minimized = true;
                    break;
                case "--data-dir" when i + 1 < args.Count:
                    dataDir = args[++i];
                    break;
            }
        }

        return new StartupOptions { Autostart = autostart, Minimized = minimized, DataDirectory = dataDir };
    }
}

/// <summary>
/// Пути приложения. По умолчанию данные лежат в %LOCALAPPDATA%\ChatScripts.
/// Портативный режим: рядом с exe лежит файл «ChatScripts.portable» (или это портативная версия Velopack) — тогда данные хранятся в папке Data.
/// </summary>
public sealed class AppPaths
{
    public const string PortableMarkerFile = "ChatScripts.portable";

    private AppPaths(string dataDirectory, bool isPortable)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
        IsPortable = isPortable;
    }

    public string DataDirectory { get; }
    public bool IsPortable { get; }
    public string LogsDirectory => Path.Combine(DataDirectory, "logs");
    public string BackupsDirectory => Path.Combine(DataDirectory, "backups");

    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ChatScripts.exe");

    /// <summary>
    /// Программа запущена прямо из zip-архива: Проводник распаковывает его в %TEMP%\Temp1_&lt;архив&gt;.zip,
    /// WinRAR — в %TEMP%\Rar$EX…, 7-Zip — в %TEMP%\7z….
    /// </summary>
    public static bool IsRunningFromArchive() => IsRunningFromArchive(AppContext.BaseDirectory, Path.GetTempPath());

    internal static bool IsRunningFromArchive(string appDirectory, string tempDirectory)
    {
        var dir = Path.GetFullPath(appDirectory);
        var temp = Path.GetFullPath(tempDirectory);
        if (!dir.StartsWith(temp, StringComparison.OrdinalIgnoreCase)) return false;
        var first = dir[temp.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return System.Text.RegularExpressions.Regex.IsMatch(first, @"^Temp\d+_", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
               || first.StartsWith("Rar$", StringComparison.OrdinalIgnoreCase)
               || first.StartsWith("7z", StringComparison.OrdinalIgnoreCase)
               || first.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
    }

    public static AppPaths Resolve(StartupOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.DataDirectory))
            return new AppPaths(options.DataDirectory!, false);

        var env = Environment.GetEnvironmentVariable("CHATSCRIPTS_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env))
            return new AppPaths(env, false);

        var exeDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(exeDir, PortableMarkerFile)))
            return new AppPaths(Path.Combine(exeDir, "Data"), true);

        // Портативная версия с автообновлением (Velopack): программа лежит в подпапке current, которую обновление
        // заменяет целиком, поэтому данные — в папке Data уровнем выше, рядом с запускающим ChatScripts.exe.
        if (Directory.GetParent(Path.TrimEndingDirectorySeparator(exeDir))?.FullName is { } root
            && File.Exists(Path.Combine(root, ".portable")) && File.Exists(Path.Combine(root, "Update.exe")))
            return new AppPaths(Path.Combine(root, "Data"), true);

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(local, "ChatScripts"), false);
    }
}
