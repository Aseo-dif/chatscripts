using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ChatScripts.App.Native;

namespace ChatScripts.App.Infrastructure;

/// <summary>Сохраняет и восстанавливает размер и положение окна (GetWindowPlacement/SetWindowPlacement учитывают мониторы и DPI).</summary>
public static class WindowPlacementHelper
{
    public static string? Capture(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return null;
        var placement = new NativeMethods.WINDOWPLACEMENT { length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>() };
        if (!NativeMethods.GetWindowPlacement(hwnd, ref placement)) return null;
        var r = placement.rcNormalPosition;
        var maximized = placement.showCmd == NativeMethods.SW_SHOWMAXIMIZED || window.WindowState == WindowState.Maximized;
        return string.Join(",", new[] { r.Left, r.Top, r.Right, r.Bottom, maximized ? 1 : 0 }.Select(v => v.ToString(CultureInfo.InvariantCulture)));
    }

    public static void Apply(Window window, string? saved)
    {
        if (string.IsNullOrWhiteSpace(saved)) return;
        var parts = saved.Split(',');
        if (parts.Length != 5) return;
        var values = new int[5];
        for (var i = 0; i < 5; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i])) return;
        }

        var rect = new NativeMethods.RECT { Left = values[0], Top = values[1], Right = values[2], Bottom = values[3] };
        if (rect.Width < 200 || rect.Height < 150) return;
        if (!IsVisibleOnAnyMonitor(rect)) return;

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var placement = new NativeMethods.WINDOWPLACEMENT
        {
            length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>(),
            showCmd = values[4] == 1 ? NativeMethods.SW_SHOWMAXIMIZED : NativeMethods.SW_SHOWNORMAL,
            rcNormalPosition = rect,
        };
        NativeMethods.SetWindowPlacement(hwnd, ref placement);
    }

    private static bool IsVisibleOnAnyMonitor(NativeMethods.RECT rect)
    {
        // Окно должно хотя бы частично попадать на один из мониторов (монитор могли отключить).
        var left = (int)SystemParameters.VirtualScreenLeft;
        var top = (int)SystemParameters.VirtualScreenTop;
        var right = left + (int)SystemParameters.VirtualScreenWidth;
        var bottom = top + (int)SystemParameters.VirtualScreenHeight;
        var scale = GetPrimaryScale();
        left = (int)(left * scale);
        top = (int)(top * scale);
        right = (int)(right * scale);
        bottom = (int)(bottom * scale);
        return rect.Left < right - 50 && rect.Right > left + 50 && rect.Top < bottom - 50 && rect.Top >= top - 20;
    }

    private static double GetPrimaryScale()
    {
        var monitor = NativeMethods.MonitorFromWindow(IntPtr.Zero, 1 /* MONITOR_DEFAULTTOPRIMARY */);
        return NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 ? dpi / 96.0 : 1.0;
    }
}
