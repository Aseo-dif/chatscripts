using System.Windows;
using System.Windows.Input;
using ChatScripts.App.Controls;
using ChatScripts.App.ViewModels;

namespace ChatScripts.App.Views;

public partial class ImportWindow : Window
{
    private readonly ImportViewModel _vm;
    private HotkeyRecorder? _activeRecorder;

    public ImportWindow(ImportViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        vm.CloseRequested += (_, applied) =>
        {
            if (applied) DialogResult = true;
            else Close();
        };
    }

    private void Recorder_RecordingStarted(object sender, RoutedEventArgs e)
    {
        if (sender is HotkeyRecorder { DataContext: ImportConflictRow row } recorder)
        {
            _activeRecorder = recorder;
            _vm.BeginRecording(row);
        }
    }

    private void Recorder_RecordingCompleted(object sender, HotkeyRecordedEventArgs e)
    {
        _activeRecorder = null;
        _vm.EndRecording(e.Gesture);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _activeRecorder is null)
        {
            e.Handled = true;
            Close();
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.OnClosed();
        base.OnClosed(e);
    }
}
