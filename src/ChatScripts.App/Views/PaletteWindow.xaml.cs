using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using ChatScripts.App.Controls;
using ChatScripts.App.Native;
using ChatScripts.App.ViewModels;
using ChatScripts.Core.Formatting;

namespace ChatScripts.App.Views;

/// <summary>
/// Окно быстрого поиска. Появляется по горячей клавише поверх окна, в котором работает пользователь,
/// и после выбора возвращает фокус обратно — вставка идёт в то же поле, где стоял курсор.
/// </summary>
public partial class PaletteWindow : Window
{
    private readonly PaletteViewModel _vm;
    private bool _closingByChoice;

    public PaletteWindow(PaletteViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        PreviewBox.Document.PagePadding = new Thickness(0);
        vm.PropertyChanged += OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PaletteViewModel.Selected)) return;
        var item = _vm.Selected;
        PreviewPane.Visibility = item is null ? Visibility.Hidden : Visibility.Visible;
        RichTextConverter.Fill(PreviewBox.Document, item is null ? [] : TemplateMarkup.GetRuns(item.Content, item.Markup));
        PreviewBox.ScrollToHome();
    }

    /// <summary>Выбран шаблон (Enter или щелчок).</summary>
    public event EventHandler<Guid>? Chosen;

    /// <summary>Окно закрыто без выбора (Esc или потеря фокуса).</summary>
    public event EventHandler? Dismissed;

    public void ShowNear(IntPtr targetWindow)
    {
        _vm.Reset();
        _closingByChoice = false;
        Show();
        PositionOnMonitorOf(targetWindow);
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.SetForegroundWindow(hwnd);
        QueryBox.Focus();
        Keyboard.Focus(QueryBox);
    }

    private void PositionOnMonitorOf(IntPtr targetWindow)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var monitor = NativeMethods.MonitorFromWindow(targetWindow != IntPtr.Zero ? targetWindow : hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info)) return;
        if (NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) != 0) dpiX = 96;
        var scale = dpiX / 96.0;
        var width = (int)(Width * scale);
        var height = (int)(Height * scale);
        var work = info.rcWork;
        var x = work.Left + (work.Width - width) / 2;
        var y = work.Top + Math.Max(0, (work.Height - height) / 4);
        // Размер не трогаем: при переходе на монитор с другим DPI WPF сам пересчитает его.
        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, x, y, 0, 0, NativeMethods.SWP_NOSIZE);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Ctrl+1…9 — сразу вставить строку с этим номером.
        if (Keyboard.Modifiers == ModifierKeys.Control && QuickNumber(e.Key) is { } number)
        {
            e.Handled = true;
            if (_vm.SelectNumber(number)) Choose();
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Dismiss();
                return;
            case Key.Enter:
                e.Handled = true;
                Choose();
                return;
            case Key.Down:
                e.Handled = true;
                _vm.MoveSelection(1);
                ResultList.ScrollIntoView(_vm.Selected);
                return;
            case Key.Up:
                e.Handled = true;
                _vm.MoveSelection(-1);
                ResultList.ScrollIntoView(_vm.Selected);
                return;
            case Key.PageDown:
                e.Handled = true;
                _vm.MoveSelection(8);
                ResultList.ScrollIntoView(_vm.Selected);
                return;
            case Key.PageUp:
                e.Handled = true;
                _vm.MoveSelection(-8);
                ResultList.ScrollIntoView(_vm.Selected);
                return;
        }

        base.OnPreviewKeyDown(e);
    }

    private static int? QuickNumber(Key key) => key switch
    {
        >= Key.D1 and <= Key.D9 => key - Key.D0,
        >= Key.NumPad1 and <= Key.NumPad9 => key - Key.NumPad0,
        _ => null,
    };

    private void Star_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is PaletteItem item) _vm.ToggleFavorite(item);
        e.Handled = true;
        QueryBox.Focus();
    }

    private void ResultList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        // Щелчок по звёздочке закрепляет шаблон, а не вставляет его.
        if (e.OriginalSource is DependencyObject source && FindAncestor<Button>(source) is not null) return;
        if (e.ChangedButton == MouseButton.Left && _vm.Selected is not null) Choose();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (IsVisible && !_closingByChoice) Dismiss();
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null and not T) node = node is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as T;
    }

    private void Choose()
    {
        if (_vm.Selected is not { } item) return;
        _closingByChoice = true;
        Hide();
        Chosen?.Invoke(this, item.Id);
    }

    private void Dismiss()
    {
        if (!IsVisible) return;
        _closingByChoice = true;
        Hide();
        Dismissed?.Invoke(this, EventArgs.Empty);
    }
}
