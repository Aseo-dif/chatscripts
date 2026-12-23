using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using ChatScripts.App.Native;

namespace ChatScripts.App.Services;

/// <summary>
/// Один экземпляр на пользователя и каталог данных: системный mutex + именованное событие для IPC.
/// Повторный запуск сигналит событию — работающий экземпляр показывает своё окно.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showEvent;
    private RegisteredWaitHandle? _waitRegistration;
    private bool _ownsMutex;

    public SingleInstanceService(string dataDirectory)
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid + "|" + dataDirectory.ToUpperInvariant())))[..16];
        _mutex = new Mutex(false, $@"Local\ChatScripts.Instance.{hash}");
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\ChatScripts.Show.{hash}");

        // Общая для всех копий метка (без папки данных): видно, что уже работает копия из другой папки —
        // тогда горячие клавиши, скорее всего, заняла она, а не эта.
        var userHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid)))[..16];
        _presence = new Mutex(false, $@"Local\ChatScripts.Any.{userHash}", out var createdNew);
        OtherCopyRunning = !createdNew;
    }

    private readonly Mutex _presence;

    /// <summary>При запуске уже работала другая копия ChatScripts (с другой папкой данных).</summary>
    public bool OtherCopyRunning { get; }

    /// <summary>Пытается стать единственным экземпляром.</summary>
    public bool TryAcquire()
    {
        try
        {
            _ownsMutex = _mutex.WaitOne(TimeSpan.Zero, false);
        }
        catch (AbandonedMutexException)
        {
            // Предыдущий экземпляр завершился аварийно — mutex теперь наш.
            _ownsMutex = true;
        }

        return _ownsMutex;
    }

    /// <summary>Просит работающий экземпляр показать окно и разрешает ему вывести окно на передний план.</summary>
    public void SignalExistingInstance()
    {
        NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
        _showEvent.Set();
    }

    public void ListenForActivation(Action onActivate)
    {
        _waitRegistration = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => onActivate(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _waitRegistration?.Unregister(null);
        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Mutex уже освобождён.
            }
        }

        _mutex.Dispose();
        _showEvent.Dispose();
        _presence.Dispose();
    }
}
