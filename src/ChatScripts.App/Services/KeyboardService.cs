using System.Diagnostics;
using System.Runtime.InteropServices;
using ChatScripts.App.Native;
using ChatScripts.Core.Hotkeys;

namespace ChatScripts.App.Services;

public interface IKeyboardService
{
    /// <summary>Ждёт отпускания модификаторов и основной клавиши сочетания. Опрос идёт только во время операции вставки.</summary>
    Task<bool> WaitForKeysReleasedAsync(int? mainVirtualKey, int timeoutMs);

    /// <summary>Нажимает неназначенную клавишу, чтобы отпускание Alt/Win не открыло меню окна или «Пуск».</summary>
    void SendMenuMask();

    /// <summary>Отправляет Ctrl+V. Возвращает 0 при успехе или код ошибки Win32.</summary>
    int SendPaste();

    /// <summary>Нажимает «←» <paramref name="count"/> раз — переносит курсор на место {курсор}. Возвращает 0 при успехе или код ошибки Win32.</summary>
    int SendCaretLeft(int count);

    bool AreModifiersDown();
}

public sealed class KeyboardService : IKeyboardService
{
    /// <summary>Метка в dwExtraInfo для синтетических событий приложения.</summary>
    private static readonly IntPtr Signature = new(0x43534350);

    private static readonly int[] Modifiers =
    [
        KeyNames.VK_SHIFT, KeyNames.VK_CONTROL, KeyNames.VK_MENU, KeyNames.VK_LWIN, KeyNames.VK_RWIN,
    ];

    public async Task<bool> WaitForKeysReleasedAsync(int? mainVirtualKey, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            var anyDown = AreModifiersDown() || (mainVirtualKey is { } vk && IsDown(vk));
            if (!anyDown) return true;
            if (sw.ElapsedMilliseconds >= timeoutMs) return false;
            await Task.Delay(10);
        }
    }

    public bool AreModifiersDown() => Modifiers.Any(IsDown);

    public void SendMenuMask()
    {
        var inputs = new[]
        {
            Key(KeyNames.VK_MENU_MASK, false),
            Key(KeyNames.VK_MENU_MASK, true),
        };
        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    public int SendPaste()
    {
        var inputs = new[]
        {
            Key(KeyNames.VK_CONTROL, false),
            Key('V', false),
            Key('V', true),
            Key(KeyNames.VK_CONTROL, true),
        };
        var sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
        if (sent == inputs.Length) return 0;

        var error = Marshal.GetLastPInvokeError();
        if (sent > 0)
        {
            // Часть событий ушла: не оставляем Ctrl «залипшим».
            var release = new[] { Key('V', true), Key(KeyNames.VK_CONTROL, true) };
            NativeMethods.SendInput((uint)release.Length, release, Marshal.SizeOf<NativeMethods.INPUT>());
        }

        return error == 0 ? -1 : error;
    }

    public int SendCaretLeft(int count)
    {
        if (count <= 0) return 0;
        var inputs = new NativeMethods.INPUT[count * 2];
        for (var i = 0; i < count; i++)
        {
            // Стрелки — «расширенные» клавиши: без флага при включённом NumLock их можно принять за цифровой блок.
            inputs[i * 2] = Key(KeyNames.VK_LEFT, false, extended: true);
            inputs[i * 2 + 1] = Key(KeyNames.VK_LEFT, true, extended: true);
        }

        var sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
        if (sent == inputs.Length) return 0;
        var error = Marshal.GetLastPInvokeError();
        return error == 0 ? -1 : error;
    }

    private static bool IsDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static NativeMethods.INPUT Key(int vk, bool up, bool extended = false) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        U = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KEYBDINPUT
            {
                wVk = (ushort)vk,
                wScan = (ushort)NativeMethods.MapVirtualKey((uint)vk, NativeMethods.MAPVK_VK_TO_VSC),
                dwFlags = (up ? NativeMethods.KEYEVENTF_KEYUP : 0) | (extended ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0),
                time = 0,
                dwExtraInfo = Signature,
            },
        },
    };
}
