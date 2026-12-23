using System.Windows.Threading;
using ChatScripts.Core.Logging;
using Velopack;
using Velopack.Sources;

namespace ChatScripts.App.Services;

public enum UpdateState
{
    /// <summary>Программа не установлена через установщик (портативная копия, запуск из папки сборки) — обновления недоступны.</summary>
    NotSupported,
    Idle,
    Checking,
    UpToDate,
    Downloading,
    /// <summary>Новая версия скачана: применится по кнопке «Перезапустити» или при следующем запуске.</summary>
    Ready,
    Failed,
}

public interface IUpdateService
{
    UpdateState State { get; }

    /// <summary>Версия, скачанная и готовая к установке (для State = Ready).</summary>
    string? ReadyVersion { get; }

    event EventHandler? StateChanged;

    /// <summary>Пользователь нажал «Перезапустити» — приложение должно корректно завершиться.</summary>
    event EventHandler? RestartRequested;

    void Start();

    void RequestRestart();

    Task CheckNowAsync();

    /// <summary>Запускает установщик обновления, который дождётся выхода программы и перезапустит её.</summary>
    bool PrepareRestart();
}

/// <summary>
/// Автообновление через Velopack и GitHub Releases: проверка через 30 с после запуска и затем каждые 4 часа,
/// скачивание в фоне (обычно только разница с текущей версией). Данные пользователя лежат отдельно
/// (%LOCALAPPDATA%\ChatScripts) и обновлением не затрагиваются.
/// </summary>
public sealed class UpdateService : IUpdateService
{
    /// <summary>Публичный репозиторий, в релизы которого выкладываются версии (тот же адрес использует build\build.ps1).</summary>
    public const string RepoUrl = "https://github.com/JustMag1c/chatscripts";

    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);

    private readonly ILogService _log;
    private readonly UpdateManager? _manager;
    private readonly DispatcherTimer _timer = new();
    private VelopackAsset? _ready;
    private bool _busy;

    public UpdateService(ILogService log)
    {
        _log = log;
        try
        {
            var manager = new UpdateManager(new GithubSource(RepoUrl, null, false));
            if (manager.IsInstalled) _manager = manager;
        }
        catch (Exception ex)
        {
            _log.Warn("Update manager unavailable: " + ex.Message);
        }

        State = _manager is null ? UpdateState.NotSupported : UpdateState.Idle;
        if (_manager?.UpdatePendingRestart is { } pending)
        {
            _ready = pending;
            State = UpdateState.Ready;
        }
    }

    public UpdateState State { get; private set; }

    public string? ReadyVersion => _ready?.Version.ToString();

    public event EventHandler? StateChanged;

    public event EventHandler? RestartRequested;

    public void RequestRestart()
    {
        if (State == UpdateState.Ready) RestartRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Start()
    {
        if (_manager is null) return;
        _timer.Interval = FirstCheckDelay;
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = CheckInterval;
            await CheckNowAsync();
        };
        _timer.Start();
    }

    public async Task CheckNowAsync()
    {
        if (_manager is null || _busy || State == UpdateState.Ready) return;
        _busy = true;
        try
        {
            SetState(UpdateState.Checking);
            var update = await _manager.CheckForUpdatesAsync();
            if (update is null)
            {
                SetState(UpdateState.UpToDate);
                return;
            }

            SetState(UpdateState.Downloading);
            await _manager.DownloadUpdatesAsync(update);
            _ready = update.TargetFullRelease;
            _log.Info($"Update {_ready.Version} downloaded.");
            SetState(UpdateState.Ready);
        }
        catch (Exception ex)
        {
            // Нет интернета, GitHub недоступен и т. п. — не мешаем работе, попробуем при следующей проверке.
            _log.Warn("Update check failed: " + ex.Message);
            SetState(UpdateState.Failed);
        }
        finally
        {
            _busy = false;
        }
    }

    public bool PrepareRestart()
    {
        if (_manager is null || _ready is null) return false;
        try
        {
            _manager.WaitExitThenApplyUpdates(_ready, silent: true, restart: true);
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("Starting update failed.", ex);
            return false;
        }
    }

    private void SetState(UpdateState state)
    {
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
