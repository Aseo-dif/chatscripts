using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using ChatScripts.App.Localization;
using ChatScripts.App.Native;
using Forms = System.Windows.Forms;

namespace ChatScripts.App.Services;

public interface ITrayService : IDisposable
{
    event EventHandler? OpenRequested;
    event EventHandler? SettingsRequested;
    event EventHandler? ExitRequested;
    event EventHandler<bool>? HotkeysActiveRequested;

    void Initialize();
    void SetHotkeysActive(bool active);
    void ShowBalloon(AppNotification notification);
}

/// <summary>
/// Значок в области уведомлений. Сам значок и всплывающие сообщения — WinForms NotifyIcon
/// (он же восстанавливает значок после перезапуска Проводника); меню — WPF ContextMenu в стиле приложения.
/// </summary>
public sealed class TrayService : ITrayService
{
    private Forms.NotifyIcon? _icon;
    private System.Drawing.Icon? _activeIcon;
    private System.Drawing.Icon? _pausedIcon;
    private ContextMenu? _menu;
    private MenuItem? _resumeItem;
    private MenuItem? _pauseItem;
    private bool _active = true;

    public event EventHandler? OpenRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ExitRequested;
    public event EventHandler<bool>? HotkeysActiveRequested;

    public void Initialize()
    {
        _activeIcon = LoadIcon("tray-active.ico");
        _pausedIcon = LoadIcon("tray-paused.ico");
        _icon = new Forms.NotifyIcon
        {
            Icon = _activeIcon,
            Text = Loc.Get("Tray_TooltipActive"),
            Visible = true,
        };
        _icon.MouseUp += OnMouseUp;
        _icon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        BuildMenu();
        SetHotkeysActive(_active);
    }

    public void SetHotkeysActive(bool active)
    {
        _active = active;
        if (_icon is null) return;
        _icon.Icon = active ? _activeIcon : _pausedIcon;
        _icon.Text = Truncate(Loc.Get(active ? "Tray_TooltipActive" : "Tray_TooltipPaused"), 127);
        if (_resumeItem is not null) _resumeItem.IsEnabled = !active;
        if (_pauseItem is not null) _pauseItem.IsEnabled = active;
    }

    public void ShowBalloon(AppNotification notification)
    {
        if (_icon is null) return;
        var icon = notification.Kind switch
        {
            NotificationKind.Error => Forms.ToolTipIcon.Error,
            NotificationKind.Warning => Forms.ToolTipIcon.Warning,
            _ => Forms.ToolTipIcon.Info,
        };
        _icon.ShowBalloonTip(4000, notification.Title ?? "ChatScripts", Truncate(notification.Message, 250), icon);
    }

    private void BuildMenu()
    {
        _menu = new ContextMenu();
        var open = new MenuItem { Header = Loc.Get("Tray_Open"), FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        _resumeItem = new MenuItem { Header = Loc.Get("Tray_Resume") };
        _resumeItem.Click += (_, _) => HotkeysActiveRequested?.Invoke(this, true);
        _pauseItem = new MenuItem { Header = Loc.Get("Tray_Pause") };
        _pauseItem.Click += (_, _) => HotkeysActiveRequested?.Invoke(this, false);
        var settings = new MenuItem { Header = Loc.Get("Tray_Settings") };
        settings.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
        var exit = new MenuItem { Header = Loc.Get("Tray_Exit") };
        exit.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu.Items.Add(open);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_resumeItem);
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(settings);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(exit);
    }

    private void OnMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            OpenRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (e.Button != Forms.MouseButtons.Right || _menu is null) return;
        _menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        _menu.IsOpen = true;

        // Без активации окна меню не закроется по щелчку мимо него (известная особенность меню значков трея).
        if (PresentationSource.FromVisual(_menu) is HwndSource source)
            NativeMethods.SetForegroundWindow(source.Handle);
        _menu.Focus();
    }

    private static System.Drawing.Icon LoadIcon(string name)
    {
        var info = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/{name}"));
        using var stream = info!.Stream;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        copy.Position = 0;
        var size = Forms.SystemInformation.SmallIconSize;
        return new System.Drawing.Icon(copy, size);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    public void Dispose()
    {
        if (_icon is not null)
        {
            _icon.Visible = false;
            _icon.Dispose();
            _icon = null;
        }

        _activeIcon?.Dispose();
        _pausedIcon?.Dispose();
        if (_menu is not null) _menu.IsOpen = false;
    }
}
