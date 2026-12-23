using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ChatScripts.App.Infrastructure;
using ChatScripts.App.Localization;
using ChatScripts.App.Services;
using ChatScripts.App.ViewModels;
using ChatScripts.App.Views;
using ChatScripts.Core.Data;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.ImportExport;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;
using ChatScripts.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace ChatScripts.App;

/// <summary>
/// Точка входа и жизненный цикл: единственный экземпляр, БД, сервисы, трей, горячие клавиши,
/// сон/пробуждение, завершение сеанса и полное освобождение ресурсов при выходе.
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;
    private SingleInstanceService? _singleInstance;
    private ILogService _log = NullLogService.Instance;
    private MainWindow? _mainWindow;
    private PaletteWindow? _palette;
    private FillWindow? _fill;
    private IntPtr _paletteTarget;
    private DispatcherTimer? _backupTimer;
    private ThemeKind _appliedTheme;
    private bool _exiting;
    private bool _cleanedUp;

    private T Get<T>() where T : notnull => _services!.GetRequiredService<T>();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Loc.SetLanguage("uk-UA");

        var options = StartupOptions.Parse(e.Args);
        AppPaths paths;
        try
        {
            paths = AppPaths.Resolve(options);
            Directory.CreateDirectory(paths.DataDirectory);
        }
        catch (Exception ex)
        {
            ShowFatal(Loc.Format("Fatal_DataDir", ex.Message));
            Shutdown(1);
            return;
        }

        _log = new FileLogService(paths.LogsDirectory);

        _singleInstance = new SingleInstanceService(paths.DataDirectory);
        if (!_singleInstance.TryAcquire())
        {
            // Уже запущено — просим работающий экземпляр показать окно и выходим.
            _singleInstance.SignalExistingInstance();
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown(0);
            return;
        }

        RegisterGlobalExceptionHandlers();
        _log.Info($"ChatScripts {SettingsViewModel.AppVersion} starting. Portable={paths.IsPortable}, Autostart={options.Autostart}.");

        var database = new Database(paths.DataDirectory, _log);
        DatabaseInitResult init;
        try
        {
            init = database.Initialize();
        }
        catch (DatabaseTooNewException ex)
        {
            _log.Error("Database is newer than this version.", ex);
            ShowFatal(Loc.Get("Fatal_DbTooNew"));
            Cleanup();
            Shutdown(2);
            return;
        }
        catch (Exception ex)
        {
            _log.Error("Database initialization failed.", ex);
            ShowFatal(Loc.Format("Fatal_DbFailed", ex.Message));
            Cleanup();
            Shutdown(3);
            return;
        }

        _services = BuildServices(options, paths, database);

        var settings = Get<ISettingsService>();
        Loc.SetLanguage(settings.Current.Language == "uk" ? "uk-UA" : settings.Current.Language);
        _appliedTheme = settings.Current.Theme;
        Get<IThemeService>().Apply(_appliedTheme);

        var tray = Get<ITrayService>();
        tray.Initialize();
        tray.OpenRequested += (_, _) => ShowMainWindow();
        tray.SettingsRequested += (_, _) =>
        {
            ShowMainWindow();
            Get<IDialogService>().ShowSettings();
        };
        tray.HotkeysActiveRequested += (_, active) => settings.Update(s => s.HotkeysEnabled = active);
        tray.ExitRequested += (_, _) => _ = ExitApplicationAsync();

        var hotkeys = Get<IHotkeyManager>();
        hotkeys.Pressed += OnHotkeyPressed;
        hotkeys.SetActive(settings.Current.HotkeysEnabled);
        tray.SetHotkeysActive(settings.Current.HotkeysEnabled);

        var templates = Get<ITemplateService>();
        try
        {
            templates.Load();
        }
        catch (DataAccessException ex)
        {
            _log.Error("Loading templates failed.", ex);
            ShowFatal(Loc.Format("Fatal_DbFailed", ex.Message));
            Cleanup();
            Shutdown(4);
            return;
        }

        settings.Changed += OnSettingsChanged;

        _mainWindow = new MainWindow(Get<MainViewModel>());
        Get<IThemeService>().Attach(_mainWindow);
        _mainWindow.SourceInitialized += (_, _) => WindowPlacementHelper.Apply(_mainWindow, settings.Current.WindowPlacement);
        _mainWindow.Closing += OnMainWindowClosing;
        Get<INotificationService>().IsMainWindowActive = () => _mainWindow is { IsVisible: true, IsActive: true };

        var startHidden = options.Minimized || (options.Autostart && settings.Current.StartMinimizedOnAutostart);
        if (!startHidden) ShowMainWindow();

        _singleInstance.ListenForActivation(() => Dispatcher.BeginInvoke(ShowMainWindow));
        Get<IStartupService>().RepairPathIfNeeded();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        ReportStartupState(init, templates, hotkeys);
        _ = RunAutoBackupAsync(database, settings);

        // Программа может неделями работать в трее, поэтому срок ежедневной копии проверяем и во время работы.
        _backupTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _backupTimer.Tick += (_, _) => _ = RunAutoBackupAsync(database, settings);
        _backupTimer.Start();

        var updates = Get<IUpdateService>();
        updates.StateChanged += (_, _) =>
        {
            if (updates.State == UpdateState.Ready)
                Get<INotificationService>().Notify(NotificationKind.Info, Loc.Format("Update_ReadyToast", updates.ReadyVersion), always: true);
        };
        updates.RestartRequested += (_, _) =>
        {
            // Установщик обновления ждёт выхода программы, ставит новую версию и запускает её снова.
            if (updates.PrepareRestart()) _ = ExitApplicationAsync();
            else Get<INotificationService>().Notify(NotificationKind.Error, Loc.Get("Update_Failed"), always: true);
        };
        updates.Start();

        ShowWhatsNewIfUpdated(settings, freshDatabase: init.CreatedNew);
    }

    /// <summary>Первый запуск после обновления — окно «Що нового» (один раз; при новой установке не показывается).</summary>
    private void ShowWhatsNewIfUpdated(ISettingsService settings, bool freshDatabase)
    {
        var current = SettingsViewModel.AppVersion;
        var lastSeen = settings.Current.LastSeenVersion;
        if (lastSeen == current) return;
        settings.Update(s => s.LastSeenVersion = current);
        if (!WhatsNewPolicy.ShouldShow(lastSeen, current, freshDatabase)) return;

        var notes = Loc.Get(WhatsNewPolicy.NotesKey(current));
        if (notes.StartsWith('[')) return; // для этой версии описания нет (небольшое исправление)
        Dispatcher.BeginInvoke(() => Get<IDialogService>().ShowWhatsNew(current, notes), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private ServiceProvider BuildServices(StartupOptions options, AppPaths paths, Database database)
    {
        var sc = new ServiceCollection();
        sc.AddSingleton(_log);
        sc.AddSingleton(options);
        sc.AddSingleton(paths);
        sc.AddSingleton<IDatabase>(database);
        sc.AddSingleton<ITemplateRepository, TemplateRepository>();
        sc.AddSingleton<ISettingsRepository, SettingsRepository>();
        sc.AddSingleton<ISettingsService, SettingsService>();
        sc.AddSingleton<MessageWindow>();
        sc.AddSingleton<IHotkeyService, HotkeyService>();
        sc.AddSingleton<IHotkeyManager, HotkeyManager>();
        sc.AddSingleton<IClipboardService, ClipboardService>();
        sc.AddSingleton<IKeyboardService, KeyboardService>();
        sc.AddSingleton<IForegroundWindowService, ForegroundWindowService>();
        sc.AddSingleton<ITemplateService, TemplateService>();
        sc.AddSingleton<ITextInsertionService, TextInsertionService>();
        sc.AddSingleton<IThemeService, ThemeService>();
        sc.AddSingleton<ITrayService, TrayService>();
        sc.AddSingleton<INotificationService, NotificationService>();
        sc.AddSingleton<IStartupService, StartupService>();
        sc.AddSingleton<IUpdateService, UpdateService>();
        sc.AddSingleton<ISpellCheckService, SpellCheckService>();
        sc.AddSingleton<IDialogService, DialogService>();
        sc.AddSingleton<ImportExportService>();
        sc.AddSingleton<MainViewModel>();
        sc.AddSingleton<PaletteViewModel>();
        return sc.BuildServiceProvider();
    }

    // ---------- Горячие клавиши ----------

    private void OnHotkeyPressed(object? sender, Guid key)
    {
        if (key == ITemplateService.PaletteKey)
        {
            if (Get<ISettingsService>().Current.PaletteHotkey is { } g && (g.Has(HotkeyModifiers.Alt) || g.Has(HotkeyModifiers.Win)))
                Get<IKeyboardService>().SendMenuMask();
            OpenPalette();
            return;
        }

        var template = Get<ITemplateService>().Find(key);
        if (template is null) return;
        if (PromptFields(template).Count > 0)
        {
            if (template.Hotkey is { } hk && (hk.Has(HotkeyModifiers.Alt) || hk.Has(HotkeyModifiers.Win)))
                Get<IKeyboardService>().SendMenuMask();
            var foreground = Get<IForegroundWindowService>();
            var target = foreground.GetForeground();
            if (!foreground.IsValid(target) || foreground.BelongsToThisProcess(target))
            {
                Get<INotificationService>().Notify(NotificationKind.Info, Loc.Get("Insert_OwnWindow"), always: true);
                return;
            }

            OpenFill(template, target);
            return;
        }

        Get<ITextInsertionService>().Enqueue(new InsertionRequest(key, template.Hotkey));
    }

    /// <summary>Шаблон с полями {?Назва}: сначала окошко для их заполнения, затем вставка в окно <paramref name="target"/>.</summary>
    private void OpenFill(Template template, IntPtr target)
    {
        if (_fill is { IsVisible: true }) return;
        _fill = new FillWindow(template.Name, PromptFields(template));
        Get<IThemeService>().Attach(_fill);
        _fill.Completed += async (_, values) =>
        {
            if (!await Get<IForegroundWindowService>().ActivateAndWaitAsync(target, 600))
            {
                Get<INotificationService>().Notify(NotificationKind.Error, Loc.Get("Palette_FocusFailed"));
                return;
            }

            Get<ITextInsertionService>().Enqueue(new InsertionRequest(template.Id, null, target, values));
        };
        _fill.Dismissed += async (_, _) => await Get<IForegroundWindowService>().ActivateAndWaitAsync(target, 400);
        _fill.ShowNear(target);
    }

    /// <summary>Поля {?…} того варианта (со вставленными шаблонами), который будет вставлен.</summary>
    private IReadOnlyList<string> PromptFields(Template template) =>
        TemplateRenderer.GetPromptFields(Get<ITemplateService>().Compose(template).Content);

    private void OpenPalette()
    {
        if (_palette is { IsVisible: true }) return;
        var foreground = Get<IForegroundWindowService>();
        var target = foreground.GetForeground();
        if (!foreground.IsValid(target) || foreground.BelongsToThisProcess(target))
        {
            Get<INotificationService>().Notify(NotificationKind.Info, Loc.Get("Insert_OwnWindow"), always: true);
            return;
        }

        if (_palette is null)
        {
            _palette = new PaletteWindow(Get<PaletteViewModel>());
            Get<IThemeService>().Attach(_palette);
            _palette.Chosen += async (_, id) => await OnPaletteChosenAsync(id);
            _palette.Dismissed += async (_, _) => await Get<IForegroundWindowService>().ActivateAndWaitAsync(_paletteTarget, 400);
        }

        _paletteTarget = target;
        _palette.ShowNear(target);
    }

    private async Task OnPaletteChosenAsync(Guid id)
    {
        var target = _paletteTarget;
        if (Get<ITemplateService>().Find(id) is { } template && PromptFields(template).Count > 0)
        {
            OpenFill(template, target);
            return;
        }

        // Возвращаем фокус в окно, где пользователь работал; курсор остаётся в его поле ввода.
        if (!await Get<IForegroundWindowService>().ActivateAndWaitAsync(target, 600))
        {
            Get<INotificationService>().Notify(NotificationKind.Error, Loc.Get("Palette_FocusFailed"));
            return;
        }

        Get<ITextInsertionService>().Enqueue(new InsertionRequest(id, null, target));
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        var s = Get<ISettingsService>().Current;
        Get<IHotkeyManager>().SetActive(s.HotkeysEnabled);
        Get<ITrayService>().SetHotkeysActive(s.HotkeysEnabled);
        if (s.Theme != _appliedTheme)
        {
            _appliedTheme = s.Theme;
            Get<IThemeService>().Apply(s.Theme);
        }
    }

    // ---------- Окно ----------

    private void ShowMainWindow()
    {
        if (_mainWindow is null || _exiting) return;
        if (!_mainWindow.IsVisible) _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized) _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
        _mainWindow.Focus();
    }

    private void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        SavePlacement();
        if (_exiting) return;
        e.Cancel = true;

        var settings = Get<ISettingsService>();
        if (!settings.Current.CloseToTray)
        {
            // Закрывать окно изнутри его же Closing нельзя (WPF бросит исключение) — выходим после обработки события.
            Dispatcher.BeginInvoke(() => _ = ExitApplicationAsync());
            return;
        }

        _mainWindow!.Hide();
        if (!settings.Current.TrayHintShown)
        {
            Get<INotificationService>().Notify(NotificationKind.Info, Loc.Get("Tray_StillRunning"), "ChatScripts", always: true);
            settings.Update(s => s.TrayHintShown = true);
        }
    }

    private void SavePlacement()
    {
        if (_mainWindow is null || _services is null) return;
        var placement = WindowPlacementHelper.Capture(_mainWindow);
        if (placement is not null && placement != Get<ISettingsService>().Current.WindowPlacement)
            Get<ISettingsService>().Update(s => s.WindowPlacement = placement);
    }

    // ---------- Сон, сеанс, выход ----------

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(async () =>
        {
            if (_services is null || _exiting) return;
            switch (e.Mode)
            {
                case PowerModes.Suspend:
                    _log.Info("System suspending.");
                    await Get<ITextInsertionService>().FlushPendingRestoreAsync();
                    break;
                case PowerModes.Resume:
                    _log.Info("System resumed.");
                    // После пробуждения даём системе пару секунд и повторяем регистрацию неудавшихся сочетаний.
                    await Task.Delay(2000);
                    if (!_exiting) Get<IHotkeyManager>().RetryFailed();
                    break;
            }
        });
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _log.Info("Windows session ending: " + e.ReasonSessionEnding);
        _exiting = true;
        SavePlacement();
        Cleanup();
        base.OnSessionEnding(e);
    }

    private async Task ExitApplicationAsync()
    {
        if (_exiting) return;
        _exiting = true;
        _log.Info("Exit requested.");
        try
        {
            var flush = Get<ITextInsertionService>().FlushPendingRestoreAsync();
            await Task.WhenAny(flush, Task.Delay(1500));
        }
        catch (Exception ex)
        {
            _log.Warn("Clipboard flush on exit failed: " + ex.Message);
        }
        finally
        {
            // Что бы ни случилось выше, горячие клавиши и значок трея должны быть освобождены.
            SavePlacement();
            CloseQuietly(_palette);
            CloseQuietly(_fill);
            CloseQuietly(_mainWindow);
            Cleanup();
            Shutdown(0);
        }
    }

    private void CloseQuietly(Window? window)
    {
        try
        {
            window?.Close();
        }
        catch (InvalidOperationException ex)
        {
            _log.Warn("Window close during exit: " + ex.Message);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        base.OnExit(e);
    }

    /// <summary>Освобождает горячие клавиши, значок трея, системные подписки и mutex. Повторный вызов безопасен.</summary>
    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _backupTimer?.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        try
        {
            if (_services is not null)
            {
                Get<IHotkeyManager>().Dispose();
                Get<IHotkeyService>().Dispose();
                Get<ITrayService>().Dispose();
                Get<IThemeService>().Dispose();
                Get<MessageWindow>().Dispose();
                _services.Dispose();
            }
        }
        catch (Exception ex)
        {
            _log.Error("Cleanup failed.", ex);
        }

        _singleInstance?.Dispose();
        _singleInstance = null;
        if (_services is not null) _log.Info("ChatScripts stopped.");
    }

    // ---------- Сообщения при запуске ----------

    private void ReportStartupState(DatabaseInitResult init, ITemplateService templates, IHotkeyManager hotkeys)
    {
        var notifications = Get<INotificationService>();
        if (init.Recovered)
        {
            notifications.Notify(NotificationKind.Warning,
                init.RestoredFromBackup is not null ? Loc.Get("Startup_DbRecoveredFromBackup") : Loc.Get("Startup_DbRecreated"), always: true);
        }

        var failed = templates.Templates.Count(t => t.ActiveHotkey is not null && hotkeys.GetStatus(t.Id)?.State == BindingState.Failed);
        if (failed > 0)
            notifications.Notify(NotificationKind.Warning, Loc.PluralFormat("Startup_HotkeysFailed", failed), always: true);

        var s = Get<ISettingsService>().Current;
        if (s.HotkeysEnabled && s.PaletteEnabled && s.PaletteHotkey is { } palette
            && hotkeys.GetStatus(ITemplateService.PaletteKey)?.State == BindingState.Failed)
            notifications.Notify(NotificationKind.Warning, Loc.Format("Startup_PaletteFailed", palette.DisplayText), always: true);

        if (_singleInstance?.OtherCopyRunning == true)
        {
            _log.Warn("Another ChatScripts copy (different data folder) is running.");
            notifications.Notify(NotificationKind.Warning, Loc.Get("Startup_OtherCopy"), always: true);
        }
    }

    private async Task RunAutoBackupAsync(Database database, ISettingsService settings)
    {
        var last = settings.Current.LastAutoBackupUtc;
        if (last is not null && DateTime.UtcNow - last.Value < TimeSpan.FromHours(24)) return;
        try
        {
            await Task.Run(() => database.CreateBackup(BackupKind.Auto));
            if (!_exiting) settings.Update(s => s.LastAutoBackupUtc = DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            _log.Error("Automatic backup failed.", ex);
        }
    }

    // ---------- Ошибки ----------

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            _log.Error("Fatal unhandled exception.", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _log.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log.Error("Unhandled UI exception.", e.Exception);
        e.Handled = true;
        try
        {
            if (_services is not null)
                Get<INotificationService>().Notify(NotificationKind.Error, Loc.Get("Error_Unexpected"), always: true);
        }
        catch
        {
            // Последний рубеж: сообщение не обязательно.
        }
    }

    private static void ShowFatal(string message) =>
        MessageBox.Show(message, "ChatScripts", MessageBoxButton.OK, MessageBoxImage.Error);
}
