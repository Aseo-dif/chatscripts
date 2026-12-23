using System.Windows;
using System.Windows.Input;
using ChatScripts.App.Controls;
using ChatScripts.App.ViewModels;

namespace ChatScripts.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;

    public SettingsWindow(SettingsViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
    }

    private void PaletteRecorder_RecordingStarted(object sender, RoutedEventArgs e) => _vm.BeginPaletteRecording();

    private void PaletteRecorder_RecordingCompleted(object sender, HotkeyRecordedEventArgs e) => _vm.EndPaletteRecording(e.Gesture);

    private void Delay_LostFocus(object sender, RoutedEventArgs e) => _vm.NormalizeDelays();

    private void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Во время записи сочетания Esc отменяет запись, а не закрывает окно.
        if (e.Key == Key.Escape && PaletteRecorder.IsRecording)
        {
            PaletteRecorder.CancelRecording();
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.NormalizeDelays();
        _vm.OnClosed();
        base.OnClosed(e);
    }
}
