using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChatScripts.App.Infrastructure;
using ChatScripts.App.Localization;
using ChatScripts.App.Services;
using ChatScripts.Core.Data;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.ImportExport;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;

namespace ChatScripts.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly IStartupService _startup;
    private readonly IUpdateService _updates;
    private readonly ITemplateService _templates;
    private readonly ITemplateRepository _repository;
    private readonly IHotkeyManager _hotkeys;
    private readonly IDatabase _database;
    private readonly IDialogService _dialogs;
    private readonly INotificationService _notifications;
    private readonly ImportExportService _importExport;
    private readonly ISpellCheckService _spelling;
    private readonly AppPaths _paths;
    private readonly ILogService _log;
    private IDisposable? _recordingSuspend;
    private bool _loading;

    public SettingsViewModel(
        ISettingsService settings,
        IStartupService startup,
        ITemplateService templates,
        ITemplateRepository repository,
        IHotkeyManager hotkeys,
        IDatabase database,
        IDialogService dialogs,
        INotificationService notifications,
        IUpdateService updates,
        ImportExportService importExport,
        ISpellCheckService spelling,
        AppPaths paths,
        ILogService log)
    {
        _settings = settings;
        _startup = startup;
        _updates = updates;
        updates.StateChanged += OnUpdateStateChanged;
        _templates = templates;
        _repository = repository;
        _hotkeys = hotkeys;
        _database = database;
        _dialogs = dialogs;
        _notifications = notifications;
        _importExport = importExport;
        _spelling = spelling;
        _paths = paths;
        _log = log;
        Load();
    }

    public static string AppVersion =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "1.0.0";

    public string VersionText => Loc.Format("Settings_Version", AppVersion);

    // ---------- Обновления ----------

    public bool CanUpdate => _updates.State is not (UpdateState.NotSupported or UpdateState.Checking or UpdateState.Downloading);

    public string UpdateStatusText => _updates.State switch
    {
        UpdateState.NotSupported => Loc.Get("Update_NotSupported"),
        UpdateState.Checking => Loc.Get("Update_Checking"),
        UpdateState.Downloading => Loc.Get("Update_Downloading"),
        UpdateState.UpToDate => Loc.Get("Update_UpToDate"),
        UpdateState.Ready => Loc.Format("Update_Ready", _updates.ReadyVersion),
        UpdateState.Failed => Loc.Get("Update_CheckFailed"),
        _ => Loc.Get("Update_Auto"),
    };

    public string UpdateActionText => Loc.Get(_updates.State == UpdateState.Ready ? "Update_RestartNow" : "Update_CheckNow");

    [RelayCommand]
    private async Task UpdateAction()
    {
        if (_updates.State == UpdateState.Ready) _updates.RequestRestart();
        else await _updates.CheckNowAsync();
    }

    private void OnUpdateStateChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(UpdateStatusText));
        OnPropertyChanged(nameof(UpdateActionText));
    }

    /// <summary>Окно настроек закрыто — отписываемся от долгоживущего сервиса.</summary>
    public void Detach() => _updates.StateChanged -= OnUpdateStateChanged;

    public string DataPathText => _paths.DataDirectory + (_paths.IsPortable ? "  " + Loc.Get("Settings_PortableMark") : string.Empty);

    [ObservableProperty] private bool _autostart;
    [ObservableProperty] private string _autostartHint = string.Empty;
    [ObservableProperty] private bool _startMinimized;
    [ObservableProperty] private bool _closeToTray;
    [ObservableProperty] private bool _hotkeysEnabled;
    [ObservableProperty] private bool _restoreClipboard;
    [ObservableProperty] private string _pasteDelay = string.Empty;
    [ObservableProperty] private string _restoreDelay = string.Empty;
    [ObservableProperty] private string _greetingMorning = string.Empty;
    [ObservableProperty] private string _greetingDay = string.Empty;
    [ObservableProperty] private string _greetingEvening = string.Empty;
    [ObservableProperty] private bool _notifyErrors;
    [ObservableProperty] private bool _notifySuccess;
    [ObservableProperty] private ThemeKind _theme;
    [ObservableProperty] private bool _paletteEnabled;
    [ObservableProperty] private HotkeyGesture? _paletteHotkey;
    [ObservableProperty] private string _paletteMessage = string.Empty;
    [ObservableProperty] private bool _paletteMessageIsError;
    [ObservableProperty] private bool _isRecordingPalette;

    public string PaletteHotkeyText => PaletteHotkey?.DisplayText ?? Loc.Get("Editor_HotkeyNone");

    private void Load()
    {
        _loading = true;
        var s = _settings.Current;
        var autostart = _startup.GetState();
        Autostart = autostart != AutostartState.Disabled;
        AutostartHint = autostart == AutostartState.DisabledInTaskManager ? Loc.Get("Settings_AutostartBlocked") : string.Empty;
        StartMinimized = s.StartMinimizedOnAutostart;
        CloseToTray = s.CloseToTray;
        HotkeysEnabled = s.HotkeysEnabled;
        RestoreClipboard = s.RestoreClipboard;
        PasteDelay = s.PasteDelayMs.ToString();
        RestoreDelay = s.RestoreDelayMs.ToString();
        GreetingMorning = s.GreetingMorning;
        GreetingDay = s.GreetingDay;
        GreetingEvening = s.GreetingEvening;
        NotifyErrors = s.NotifyErrors;
        NotifySuccess = s.NotifySuccess;
        Theme = s.Theme;
        PaletteEnabled = s.PaletteEnabled;
        PaletteHotkey = s.PaletteHotkey;
        SpellCheckEnabled = s.SpellCheckEnabled;
        SpellLanguages.Clear();
        foreach (var language in _spelling.Languages)
            SpellLanguages.Add(new SpellLanguageOption(language, s.SpellCheckLanguageTags.Contains(language.Tag, StringComparer.OrdinalIgnoreCase), SaveSpellLanguages));
        SpellMissingHint = SpellLanguages.Any(l => !l.IsInstalled) ? Loc.Get("Settings_SpellMissingHint") : string.Empty;
        _loading = false;
    }

    // ---------- Орфография ----------

    [ObservableProperty] private bool _spellCheckEnabled;
    [ObservableProperty] private string _spellMissingHint = string.Empty;

    public ObservableCollection<SpellLanguageOption> SpellLanguages { get; } = [];

    partial void OnSpellCheckEnabledChanged(bool value) => Persist(s => s.SpellCheckEnabled = value);

    private void SaveSpellLanguages()
    {
        if (_loading) return;
        Persist(s => s.SpellCheckLanguages = string.Join(' ', SpellLanguages.Where(l => l.IsChecked).Select(l => l.Tag)));
    }

    partial void OnAutostartChanged(bool value)
    {
        if (_loading) return;
        if (!_startup.SetEnabled(value))
        {
            _notifications.Notify(NotificationKind.Error, Loc.Get("Settings_AutostartFailed"), always: true);
            return;
        }

        AutostartHint = string.Empty;
    }

    partial void OnStartMinimizedChanged(bool value) => Persist(s => s.StartMinimizedOnAutostart = value);
    partial void OnCloseToTrayChanged(bool value) => Persist(s => s.CloseToTray = value);
    partial void OnHotkeysEnabledChanged(bool value) => Persist(s => s.HotkeysEnabled = value);
    partial void OnRestoreClipboardChanged(bool value) => Persist(s => s.RestoreClipboard = value);
    partial void OnNotifyErrorsChanged(bool value) => Persist(s => s.NotifyErrors = value);
    partial void OnNotifySuccessChanged(bool value) => Persist(s => s.NotifySuccess = value);
    partial void OnThemeChanged(ThemeKind value) => Persist(s => s.Theme = value);

    // Пустое поле не сохраняем: {привітання} не должно превращаться в пустоту из-за случайно стёртого текста.
    partial void OnGreetingMorningChanged(string value) { if (!string.IsNullOrWhiteSpace(value)) Persist(s => s.GreetingMorning = value.Trim()); }
    partial void OnGreetingDayChanged(string value) { if (!string.IsNullOrWhiteSpace(value)) Persist(s => s.GreetingDay = value.Trim()); }
    partial void OnGreetingEveningChanged(string value) { if (!string.IsNullOrWhiteSpace(value)) Persist(s => s.GreetingEvening = value.Trim()); }

    partial void OnPasteDelayChanged(string value)
    {
        if (int.TryParse(value, out var ms))
            Persist(s => s.PasteDelayMs = Math.Clamp(ms, AppSettings.MinPasteDelayMs, AppSettings.MaxPasteDelayMs));
    }

    partial void OnRestoreDelayChanged(string value)
    {
        if (int.TryParse(value, out var ms))
            Persist(s => s.RestoreDelayMs = Math.Clamp(ms, AppSettings.MinRestoreDelayMs, AppSettings.MaxRestoreDelayMs));
    }

    /// <summary>Поле задержки потеряло фокус — показываем фактически сохранённое (с учётом границ) значение.</summary>
    public void NormalizeDelays()
    {
        _loading = true;
        PasteDelay = _settings.Current.PasteDelayMs.ToString();
        RestoreDelay = _settings.Current.RestoreDelayMs.ToString();
        _loading = false;
    }

    partial void OnPaletteEnabledChanged(bool value)
    {
        if (_loading) return;
        ApplyPalette(value, PaletteHotkey);
    }

    partial void OnPaletteHotkeyChanged(HotkeyGesture? value) => OnPropertyChanged(nameof(PaletteHotkeyText));

    public void BeginPaletteRecording()
    {
        if (IsRecordingPalette) return;
        _recordingSuspend = _hotkeys.Suspend();
        IsRecordingPalette = true;
    }

    public void EndPaletteRecording(HotkeyGesture? recorded)
    {
        if (!IsRecordingPalette) return;
        IsRecordingPalette = false;
        _recordingSuspend?.Dispose();
        _recordingSuspend = null;
        if (recorded is not { } g) return;

        var validation = HotkeyValidator.Validate(g);
        if (!validation.IsValid)
        {
            ShowPaletteMessage(string.Join(" ", validation.Errors.Select(Texts.Issue)), true);
            return;
        }

        if (validation.RequiresConfirmation)
        {
            ShowPaletteMessage(Loc.Get("Settings_PaletteNeedsModifier"), true);
            return;
        }

        ApplyPalette(PaletteEnabled, g);
    }

    [RelayCommand]
    private void ResetPaletteHotkey() => ApplyPalette(PaletteEnabled, AppSettings.DefaultPaletteHotkey);

    private void ApplyPalette(bool enabled, HotkeyGesture? gesture)
    {
        if (gesture is { } g && _templates.FindHotkeyOwner(g, null) is { } owner)
        {
            ShowPaletteMessage(Loc.Format("Save_DuplicateHotkey", owner.Name), true);
            RevertPalette();
            return;
        }

        var result = _templates.RebindPalette(enabled, gesture);
        if (!result.Success)
        {
            ShowPaletteMessage(Loc.Format("Save_RegistrationFailed", Texts.RegistrationError(result.ErrorCode)), true);
            RevertPalette();
            return;
        }

        Persist(s =>
        {
            s.PaletteEnabled = enabled;
            s.PaletteHotkey = gesture;
        });
        _loading = true;
        PaletteHotkey = gesture;
        _loading = false;
        ShowPaletteMessage(enabled
            ? result.NewState == BindingState.Paused ? Loc.Get("Settings_PalettePaused") : Loc.Get("Settings_PaletteOk")
            : string.Empty, false);
    }

    private void RevertPalette()
    {
        _loading = true;
        PaletteEnabled = _settings.Current.PaletteEnabled;
        PaletteHotkey = _settings.Current.PaletteHotkey;
        _loading = false;
    }

    private void ShowPaletteMessage(string text, bool isError)
    {
        PaletteMessage = text;
        PaletteMessageIsError = isError;
    }

    private void Persist(Action<AppSettings> change)
    {
        if (_loading) return;
        if (!_settings.Update(change))
            _notifications.Notify(NotificationKind.Error, Loc.Get("Save_Database"), always: true);
    }

    public void OnClosed()
    {
        _recordingSuspend?.Dispose();
        _recordingSuspend = null;
    }

    // ---------- Данные ----------

    [RelayCommand]
    private void Export()
    {
        if (!_dialogs.Confirm(Loc.Get("Export_Title"), Loc.Get("Export_Warning"), Loc.Get("Export_Continue")))
            return;
        var path = _dialogs.PickSaveFile(Loc.Get("Export_Filter"), $"chatscripts-{DateTime.Now:yyyy-MM-dd}.json", null);
        if (path is null) return;
        try
        {
            _importExport.ExportToFile(path, _templates.Templates, _templates.Categories, AppVersion);
            _notifications.Notify(NotificationKind.Info, Loc.PluralFormat("Export_Done", _templates.Templates.Count), always: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("Export failed.", ex);
            _dialogs.ShowMessage(Loc.Get("Export_Title"), Loc.Get("Export_Failed") + "\n" + ex.Message, MessageLevel.Error);
        }
    }

    [RelayCommand]
    private void Import()
    {
        var path = _dialogs.PickOpenFile(Loc.Get("Export_Filter"), null);
        if (path is null) return;

        ParsedImport parsed;
        try
        {
            parsed = _importExport.ParseFile(path);
        }
        catch (ImportFormatException ex)
        {
            _dialogs.ShowMessage(Loc.Get("Import_Title"), Texts.ImportFormat(ex), MessageLevel.Error);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowMessage(Loc.Get("Import_Title"), Loc.Get("Import_ReadFailed") + "\n" + ex.Message, MessageLevel.Error);
            return;
        }

        if (!parsed.ValidItems.Any())
        {
            _dialogs.ShowMessage(Loc.Get("Import_Title"), Loc.Get("Import_NothingValid"), MessageLevel.Warning);
            return;
        }

        var vm = new ImportViewModel(parsed, Path.GetFileName(path), _importExport, _templates, _repository, _hotkeys, _database, _settings, _dialogs, _log);
        if (_dialogs.ShowImport(vm) && vm.Summary is { } summary)
        {
            _dialogs.ShowMessage(Loc.Get("Import_Title"), ImportViewModel.DescribeSummary(summary), MessageLevel.Success);
        }
    }

    [RelayCommand]
    private void CreateBackup()
    {
        var path = _dialogs.PickSaveFile(Loc.Get("Backup_Filter"), $"chatscripts-manual-{DateTime.Now:yyyyMMdd-HHmmss}.db", _database.BackupDirectory);
        if (path is null) return;
        try
        {
            _database.CreateBackup(BackupKind.Manual, path);
            _notifications.Notify(NotificationKind.Info, Loc.Get("Backup_Done"), always: true);
        }
        catch (Exception ex)
        {
            _log.Error("Manual backup failed.", ex);
            _dialogs.ShowMessage(Loc.Get("Backup_Title"), Loc.Get("Backup_Failed") + "\n" + ex.Message, MessageLevel.Error);
        }
    }

    [RelayCommand]
    private void RestoreBackup()
    {
        var path = _dialogs.PickOpenFile(Loc.Get("Backup_Filter"), _database.BackupDirectory);
        if (path is null) return;
        try
        {
            Database.ValidateBackupFile(path);
        }
        catch (DataAccessException ex)
        {
            _log.Warn("Backup validation failed: " + ex.Message);
            _dialogs.ShowMessage(Loc.Get("Backup_Title"), ex is DatabaseTooNewException ? Loc.Get("Backup_TooNew") : Loc.Get("Backup_Invalid"), MessageLevel.Error);
            return;
        }

        if (!_dialogs.Confirm(Loc.Get("Backup_RestoreTitle"), Loc.Get("Backup_RestoreMessage"), Loc.Get("Backup_RestoreOk"), danger: true))
            return;

        try
        {
            _database.RestoreFromBackup(path);
            _settings.Reload();
            _templates.Load();
            Load();
            _dialogs.ShowMessage(Loc.Get("Backup_Title"), Loc.Get("Backup_Restored"), MessageLevel.Success);
        }
        catch (Exception ex)
        {
            _log.Error("Restore failed.", ex);
            _dialogs.ShowMessage(Loc.Get("Backup_Title"), Loc.Get("Backup_RestoreFailed") + "\n" + ex.Message, MessageLevel.Error);
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => OpenFolder(_paths.DataDirectory);

    [RelayCommand]
    private void OpenLogsFolder() => OpenFolder(_paths.LogsDirectory);

    private void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warn("Opening folder failed: " + ex.Message);
        }
    }
}

/// <summary>Язык проверки орфографии в настройках: без словаря Windows галочка недоступна.</summary>
public sealed partial class SpellLanguageOption(SpellLanguage language, bool isChecked, Action changed) : ObservableObject
{
    public string Tag => language.Tag;

    public bool IsInstalled => language.IsInstalled;

    public string Title => language.IsInstalled ? language.Name : language.Name + " — " + Loc.Get("Settings_SpellNotInstalled");

    [ObservableProperty] private bool _isChecked = isChecked && language.IsInstalled;

    partial void OnIsCheckedChanged(bool value) => changed();
}
