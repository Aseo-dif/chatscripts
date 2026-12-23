using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using ChatScripts.App.Native;
using ChatScripts.App.Services;
using ChatScripts.Core.Data;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChatScripts.Tests;

/// <summary>Временный каталог с базой; удаляется после теста.</summary>
public sealed class TempDb : IDisposable
{
    public TempDb()
    {
        Directory = Path.Combine(Path.GetTempPath(), "chatscripts-tests", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        Database = new Database(Directory, NullLogService.Instance);
    }

    public string Directory { get; }
    public Database Database { get; }

    public TemplateRepository CreateRepository()
    {
        Database.Initialize();
        return new TemplateRepository(Database);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            System.IO.Directory.Delete(Directory, true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Выполняет асинхронный тест в STA-потоке с диспетчером WPF (как UI-поток приложения).</summary>
public static class StaRunner
{
    public static void Run(Func<Task> body, int timeoutMs = 30000)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await body();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                finally
                {
                    dispatcher.InvokeShutdown();
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(timeoutMs)) throw new TimeoutException("STA test timed out.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}

public sealed class FakeHotkeyService : IHotkeyService
{
    private int _next = 1;
    public HashSet<HotkeyGesture> TakenByOthers { get; } = [];
    public Dictionary<int, HotkeyGesture> Registered { get; } = [];
    public event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

    public NativeRegistration Register(HotkeyGesture gesture)
    {
        if (TakenByOthers.Contains(gesture) || Registered.ContainsValue(gesture))
            return new NativeRegistration(0, NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED);
        var id = _next++;
        Registered[id] = gesture;
        return new NativeRegistration(id, 0);
    }

    public void Unregister(int id) => Registered.Remove(id);

    public void Press(HotkeyGesture gesture)
    {
        var entry = Registered.FirstOrDefault(kv => kv.Value == gesture);
        if (entry.Key != 0) HotkeyPressed?.Invoke(this, new HotkeyPressedEventArgs(entry.Key, gesture));
    }

    public void Dispose() => Registered.Clear();
}

public sealed class FakeSettingsService : ISettingsService
{
    public AppSettings Current { get; private set; } = new();
    public event EventHandler? Changed;

    public bool Update(Action<AppSettings> change)
    {
        var copy = Current.Clone();
        change(copy);
        Current = copy;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Reload() { }
}

public sealed class FakeNotifications : INotificationService
{
    public List<AppNotification> Shown { get; } = [];
    public event EventHandler<AppNotification>? InAppRequested { add { } remove { } }
    public Func<bool>? IsMainWindowActive { get; set; }
    public void Notify(NotificationKind kind, string message, string? title = null, bool always = false) => Shown.Add(new AppNotification(kind, message, title));
}

public static class G
{
    public static HotkeyGesture Ctrl(char c) => new(HotkeyModifiers.Control, c);
    public static HotkeyGesture CtrlShift(char c) => new(HotkeyModifiers.Control | HotkeyModifiers.Shift, c);
    public static HotkeyGesture CtrlAlt(char c) => new(HotkeyModifiers.Control | HotkeyModifiers.Alt, c);
    public static HotkeyGesture F(int n) => new(HotkeyModifiers.None, 0x6F + n);
}
