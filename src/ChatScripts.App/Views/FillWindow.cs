using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Interop;
using ChatScripts.App.Localization;
using ChatScripts.App.Native;

namespace ChatScripts.App.Views;

/// <summary>
/// Окошко для полей {?Назва}: появляется по горячей клавише поверх окна оператора, а после Enter
/// возвращает фокус обратно — шаблон вставляется туда, где стоял курсор.
/// </summary>
internal sealed class FillWindow : Window
{
    private readonly List<(string Label, TextBox Box)> _fields = [];
    private bool _finished;

    public FillWindow(string templateName, IReadOnlyList<string> labels)
    {
        Title = templateName;
        SetResourceReference(StyleProperty, "AppWindowStyle");
        SizeToContent = SizeToContent.Height;
        Width = 440;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AutomationProperties.SetAutomationId(this, "FillWindow");

        var root = new StackPanel { Margin = new Thickness(24, 18, 24, 20) };
        var title = new TextBlock { Text = templateName, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 4) };
        title.SetResourceReference(StyleProperty, "SubtitleText");
        root.Children.Add(title);
        var hint = new TextBlock { Text = Loc.Get("Fill_Hint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        hint.SetResourceReference(StyleProperty, "CaptionText");
        root.Children.Add(hint);

        foreach (var label in labels)
        {
            var caption = new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 4) };
            caption.SetResourceReference(StyleProperty, "FieldLabel");
            var box = new TextBox();
            AutomationProperties.SetName(box, label);
            root.Children.Add(caption);
            root.Children.Add(box);
            _fields.Add((label, box));
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = Loc.Get("Dialog_Cancel"), MinWidth = 100 };
        cancel.Click += (_, _) => Dismiss();
        var insert = new Button { Content = Loc.Get("Fill_Insert"), MinWidth = 120, Margin = new Thickness(8, 0, 0, 0) };
        insert.SetResourceReference(StyleProperty, "AccentButton");
        insert.Click += (_, _) => Finish();
        buttons.Children.Add(cancel);
        buttons.Children.Add(insert);
        root.Children.Add(buttons);
        Content = root;
    }

    /// <summary>Поля заполнены (Enter или кнопка «Вставити»).</summary>
    public event EventHandler<IReadOnlyDictionary<string, string>>? Completed;

    /// <summary>Окно закрыто без вставки (Esc, «Скасувати» или переход в другое окно).</summary>
    public event EventHandler? Dismissed;

    public void ShowNear(IntPtr targetWindow)
    {
        Show();
        var hwnd = new WindowInteropHelper(this).Handle;
        var monitor = NativeMethods.MonitorFromWindow(targetWindow != IntPtr.Zero ? targetWindow : hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            if (NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) != 0) dpiX = 96;
            var scale = dpiX / 96.0;
            var work = info.rcWork;
            var x = work.Left + (work.Width - (int)(ActualWidth * scale)) / 2;
            var y = work.Top + Math.Max(0, (work.Height - (int)(ActualHeight * scale)) / 3);
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, x, y, 0, 0, NativeMethods.SWP_NOSIZE);
        }

        Activate();
        NativeMethods.SetForegroundWindow(hwnd);
        if (_fields.Count > 0)
        {
            _fields[0].Box.Focus();
            Keyboard.Focus(_fields[0].Box);
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismiss();
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            // Enter в поле переходит к следующему, в последнем — вставляет.
            var index = _fields.FindIndex(f => f.Box.IsKeyboardFocusWithin);
            if (index >= 0 && index < _fields.Count - 1) _fields[index + 1].Box.Focus();
            else Finish();
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (!_finished) Dismiss();
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        var values = _fields.ToDictionary(f => f.Label, f => f.Box.Text, StringComparer.CurrentCultureIgnoreCase);
        Close();
        Completed?.Invoke(this, values);
    }

    private void Dismiss()
    {
        if (_finished) return;
        _finished = true;
        Close();
        Dismissed?.Invoke(this, EventArgs.Empty);
    }
}
