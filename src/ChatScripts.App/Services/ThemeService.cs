using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ChatScripts.App.Native;
using ChatScripts.Core.Models;
using Microsoft.Win32;

namespace ChatScripts.App.Services;

public interface IThemeService : IDisposable
{
    ThemeKind Selected { get; }
    bool IsDark { get; }
    void Apply(ThemeKind theme);
    void Attach(Window window);
}

/// <summary>
/// Переключает словари цветов (Фиолетовая, Светлая, Тёмная, Системная) и красит системный заголовок окон
/// в цвет темы через DWM (Windows 11; на Windows 10 используется только тёмный режим заголовка).
/// </summary>
public sealed class ThemeService : IThemeService
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly List<WeakReference<Window>> _windows = [];
    private ResourceDictionary? _current;

    public ThemeService()
    {
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public ThemeKind Selected { get; private set; } = ThemeKind.Lavender;

    public bool IsDark { get; private set; }

    public void Apply(ThemeKind theme)
    {
        Selected = theme;
        var effective = theme == ThemeKind.System ? (IsSystemLight() ? ThemeKind.Light : ThemeKind.Dark) : theme;
        IsDark = effective == ThemeKind.Dark;

        var dictionary = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/ChatScripts;component/Themes/Colors.{effective}.xaml"),
        };

        var merged = Application.Current.Resources.MergedDictionaries;
        if (_current is not null) merged.Remove(_current);
        merged.Insert(0, dictionary);
        _current = dictionary;

        foreach (var weak in _windows.ToList())
        {
            if (weak.TryGetTarget(out var w)) ApplyCaption(w);
            else _windows.Remove(weak);
        }
    }

    public void Attach(Window window)
    {
        _windows.Add(new WeakReference<Window>(window));
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) ApplyCaption(window);
        else window.SourceInitialized += (_, _) => ApplyCaption(window);
    }

    private void ApplyCaption(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var dark = IsDark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        if (Application.Current.TryFindResource("CaptionColor") is Color caption)
        {
            var colorRef = caption.R | (caption.G << 8) | (caption.B << 16);
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_CAPTION_COLOR, ref colorRef, sizeof(int));
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
        }

        if (Application.Current.TryFindResource("CaptionTextColor") is Color text)
        {
            var colorRef = text.R | (text.G << 8) | (text.B << 16);
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_TEXT_COLOR, ref colorRef, sizeof(int));
        }
    }

    private static bool IsSystemLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch
        {
            return true;
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Selected != ThemeKind.System || e.Category != UserPreferenceCategory.General) return;
        Application.Current?.Dispatcher.BeginInvoke(() => Apply(ThemeKind.System));
    }

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
}
