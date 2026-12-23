using System.Windows.Interop;
using ChatScripts.App.Native;

namespace ChatScripts.App.Services;

/// <summary>
/// Невидимое окно только для сообщений (HWND_MESSAGE) в UI-потоке.
/// Получает WM_HOTKEY и служит владельцем буфера обмена. Не появляется на экране и не получает фокус.
/// </summary>
public sealed class MessageWindow : IDisposable
{
    private readonly HwndSource _source;
    private readonly List<Func<int, IntPtr, IntPtr, bool>> _handlers = [];

    public MessageWindow()
    {
        var parameters = new HwndSourceParameters("ChatScripts.MessageWindow")
        {
            ParentWindow = NativeMethods.HWND_MESSAGE,
            Width = 0,
            Height = 0,
            WindowStyle = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public IntPtr Handle => _source.Handle;

    /// <summary>Обработчик возвращает true, если сообщение обработано.</summary>
    public void AddHandler(Func<int, IntPtr, IntPtr, bool> handler) => _handlers.Add(handler);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        foreach (var handler in _handlers)
        {
            if (handler(msg, wParam, lParam))
            {
                handled = true;
                break;
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source.IsDisposed) return;
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
