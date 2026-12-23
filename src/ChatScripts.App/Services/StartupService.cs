using System.IO;
using ChatScripts.App.Infrastructure;
using ChatScripts.Core.Logging;
using Microsoft.Win32;

namespace ChatScripts.App.Services;

public enum AutostartState
{
    Disabled,
    Enabled,

    /// <summary>Запись есть, но пользователь отключил её в Диспетчере задач → «Автозагрузка».</summary>
    DisabledInTaskManager,
}

public interface IStartupService
{
    AutostartState GetState();
    bool SetEnabled(bool enabled);

    /// <summary>Если exe переместили (старого файла больше нет), обновляет путь в записи автозапуска, сохраняя аргументы.</summary>
    void RepairPathIfNeeded();
}

/// <summary>Автозапуск через HKCU\...\Run — только для текущего пользователя и только по явному включению.</summary>
public sealed class StartupService : IStartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "ChatScripts";

    private readonly ILogService _log;
    private readonly string _command;
    private readonly bool _customDataDirectory;

    public StartupService(ILogService log, StartupOptions options)
    {
        _log = log;
        _customDataDirectory = !string.IsNullOrWhiteSpace(options.DataDirectory);
        var command = $"\"{AppPaths.ExecutablePath}\" --autostart";
        if (!string.IsNullOrWhiteSpace(options.DataDirectory))
            command += $" --data-dir \"{options.DataDirectory}\"";
        _command = command;
    }

    public AutostartState GetState()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (run?.GetValue(ValueName) is not string) return AutostartState.Disabled;

            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            // Первый байт: 0x02/0x06 — включено, 0x03/0x07 — отключено пользователем.
            if (approved?.GetValue(ValueName) is byte[] { Length: > 0 } data && (data[0] & 0x01) == 0x01)
                return AutostartState.DisabledInTaskManager;

            return AutostartState.Enabled;
        }
        catch (Exception ex)
        {
            _log.Warn("Reading autostart state failed: " + ex.Message);
            return AutostartState.Disabled;
        }
    }

    /// <summary>Удаляет запись автозапуска (при удалении программы): Windows не должна запускать несуществующий exe.</summary>
    public static void RemoveEntry()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            run?.DeleteValue(ValueName, throwOnMissingValue: false);
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception)
        {
            // Удаление программы не должно срываться из-за реестра.
        }
    }

    public bool SetEnabled(bool enabled)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
            {
                run.SetValue(ValueName, _command, RegistryValueKind.String);
                // Снимаем отметку «отключено в Диспетчере задач», раз пользователь явно включил автозапуск здесь.
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
                if (approved?.GetValue(ValueName) is not null) approved.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            else
            {
                run.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            _log.Info(enabled ? "Autostart enabled." : "Autostart disabled.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("Changing autostart failed.", ex);
            return false;
        }
    }

    public void RepairPathIfNeeded()
    {
        // Запуск с отдельной папкой данных (тесты, второй профиль) не должен менять автозапуск основной копии.
        if (_customDataDirectory) return;
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (run?.GetValue(ValueName) is not string current) return;
            if (RepairCommand(current, AppPaths.ExecutablePath, File.Exists) is not { } repaired) return;
            run.SetValue(ValueName, repaired, RegistryValueKind.String);
            _log.Info("Autostart path updated.");
        }
        catch (Exception ex)
        {
            _log.Warn("Autostart path repair failed: " + ex.Message);
        }
    }

    /// <summary>Новая команда или null, если менять нечего: записанный exe на месте (это другая копия) либо формат не наш.</summary>
    internal static string? RepairCommand(string current, string executablePath, Func<string, bool> fileExists)
    {
        if (!current.StartsWith('"')) return null;
        var end = current.IndexOf('"', 1);
        if (end < 0 || fileExists(current[1..end])) return null;
        return $"\"{executablePath}\"{current[(end + 1)..]}";
    }
}
