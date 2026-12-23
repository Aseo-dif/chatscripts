using ChatScripts.Core.Data;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;

namespace ChatScripts.App.Services;

public interface ISettingsService
{
    AppSettings Current { get; }
    event EventHandler? Changed;

    /// <summary>Изменяет копию настроек и сохраняет её. При ошибке записи текущие настройки не меняются.</summary>
    bool Update(Action<AppSettings> change);

    void Reload();
}

public sealed class SettingsService : ISettingsService
{
    private readonly ISettingsRepository _repository;
    private readonly ILogService _log;

    public SettingsService(ISettingsRepository repository, ILogService log)
    {
        _repository = repository;
        _log = log;
        Current = Load();
    }

    public AppSettings Current { get; private set; }

    public event EventHandler? Changed;

    public bool Update(Action<AppSettings> change)
    {
        var copy = Current.Clone();
        change(copy);
        try
        {
            _repository.Save(copy);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Saving settings failed.", ex);
            return false;
        }

        Current = copy;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Reload()
    {
        Current = Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private AppSettings Load()
    {
        try
        {
            return _repository.Load();
        }
        catch (DataAccessException ex)
        {
            _log.Error("Loading settings failed, defaults are used.", ex);
            return new AppSettings();
        }
    }
}
