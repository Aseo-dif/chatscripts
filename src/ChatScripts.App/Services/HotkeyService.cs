using System.Runtime.InteropServices;
using ChatScripts.App.Native;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Logging;

namespace ChatScripts.App.Services;

public sealed class HotkeyPressedEventArgs(int id, HotkeyGesture gesture) : EventArgs
{
    public int Id { get; } = id;
    public HotkeyGesture Gesture { get; } = gesture;
}

/// <summary>Результат RegisterHotKey: 0 — успех, иначе код ошибки Win32.</summary>
public readonly record struct NativeRegistration(int Id, int ErrorCode)
{
    public bool Success => ErrorCode == 0;
}

public interface IHotkeyService : IDisposable
{
    event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;
    NativeRegistration Register(HotkeyGesture gesture);
    void Unregister(int id);
}

/// <summary>
/// Низкоуровневая регистрация глобальных сочетаний через RegisterHotKey + WM_HOTKEY.
/// Это не перехват клавиатуры: Windows сообщает только о нажатии зарегистрированных сочетаний.
/// Все вызовы — из UI-потока, которому принадлежит окно сообщений.
/// </summary>
public sealed class HotkeyService : IHotkeyService
{
    private const int MinId = 1;
    private const int MaxId = 0xBFFF; // диапазон идентификаторов для приложений

    private readonly MessageWindow _window;
    private readonly ILogService _log;
    private readonly Dictionary<int, HotkeyGesture> _registered = [];
    private int _nextId = MinId;
    private bool _disposed;

    public HotkeyService(MessageWindow window, ILogService log)
    {
        _window = window;
        _log = log;
        _window.AddHandler(OnMessage);
    }

    public event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

    public NativeRegistration Register(HotkeyGesture gesture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!gesture.IsWellFormed) return new NativeRegistration(0, 87); // ERROR_INVALID_PARAMETER

        var id = AllocateId();
        var ok = NativeMethods.RegisterHotKey(_window.Handle, id, (uint)gesture.Modifiers | NativeMethods.MOD_NOREPEAT, (uint)gesture.VirtualKey);
        if (!ok)
        {
            var error = Marshal.GetLastPInvokeError();
            return new NativeRegistration(0, error == 0 ? NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED : error);
        }

        _registered[id] = gesture;
        return new NativeRegistration(id, 0);
    }

    public void Unregister(int id)
    {
        if (!_registered.Remove(id)) return;
        if (!NativeMethods.UnregisterHotKey(_window.Handle, id))
            _log.Warn($"UnregisterHotKey failed for id {id}: {Marshal.GetLastPInvokeError()}");
    }

    private int AllocateId()
    {
        for (var i = 0; i <= MaxId - MinId; i++)
        {
            var candidate = _nextId;
            _nextId = _nextId >= MaxId ? MinId : _nextId + 1;
            if (!_registered.ContainsKey(candidate)) return candidate;
        }

        throw new InvalidOperationException("No free hotkey identifiers.");
    }

    private bool OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != NativeMethods.WM_HOTKEY) return false;
        var id = wParam.ToInt32();
        if (_registered.TryGetValue(id, out var gesture))
            HotkeyPressed?.Invoke(this, new HotkeyPressedEventArgs(id, gesture));
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var id in _registered.Keys.ToList())
            Unregister(id);
        _disposed = true;
    }
}
