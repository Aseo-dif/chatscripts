using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ChatScripts.App.Localization;
using ChatScripts.Core.Hotkeys;

namespace ChatScripts.App.Controls;

public sealed class HotkeyRecordedEventArgs(HotkeyGesture? gesture) : RoutedEventArgs(HotkeyRecorder.RecordingCompletedEvent)
{
    /// <summary>null — запись отменена (Esc, потеря фокуса).</summary>
    public HotkeyGesture? Gesture { get; } = gesture;
}

/// <summary>
/// Поле назначения горячей клавиши: щелчок (или Enter/Пробел) включает запись, затем пользователь физически нажимает сочетание.
/// Клавиши читаются только из событий клавиатуры этого окна, пока поле в режиме записи.
/// </summary>
public sealed class HotkeyRecorder : Button
{
    public static readonly DependencyProperty GestureTextProperty =
        DependencyProperty.Register(nameof(GestureText), typeof(string), typeof(HotkeyRecorder), new PropertyMetadata(string.Empty, (d, _) => ((HotkeyRecorder)d).UpdateContent()));

    public static readonly DependencyProperty IsRecordingProperty =
        DependencyProperty.Register(nameof(IsRecording), typeof(bool), typeof(HotkeyRecorder), new PropertyMetadata(false, (d, _) => ((HotkeyRecorder)d).UpdateContent()));

    public static readonly RoutedEvent RecordingStartedEvent =
        EventManager.RegisterRoutedEvent(nameof(RecordingStarted), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(HotkeyRecorder));

    public static readonly RoutedEvent RecordingCompletedEvent =
        EventManager.RegisterRoutedEvent(nameof(RecordingCompleted), RoutingStrategy.Bubble, typeof(EventHandler<HotkeyRecordedEventArgs>), typeof(HotkeyRecorder));

    private string _livePreview = string.Empty;

    public HotkeyRecorder()
    {
        Focusable = true;
        UpdateContent();
    }

    public string GestureText
    {
        get => (string)GetValue(GestureTextProperty);
        set => SetValue(GestureTextProperty, value);
    }

    public bool IsRecording
    {
        get => (bool)GetValue(IsRecordingProperty);
        private set => SetValue(IsRecordingProperty, value);
    }

    public event RoutedEventHandler RecordingStarted
    {
        add => AddHandler(RecordingStartedEvent, value);
        remove => RemoveHandler(RecordingStartedEvent, value);
    }

    public event EventHandler<HotkeyRecordedEventArgs> RecordingCompleted
    {
        add => AddHandler(RecordingCompletedEvent, value);
        remove => RemoveHandler(RecordingCompletedEvent, value);
    }

    public void StartRecording()
    {
        if (IsRecording) return;
        Focus();
        Keyboard.Focus(this);
        _livePreview = string.Empty;
        IsRecording = true;
        RaiseEvent(new RoutedEventArgs(RecordingStartedEvent));
    }

    public void CancelRecording() => Finish(null);

    protected override void OnClick()
    {
        if (!IsRecording) StartRecording();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!IsRecording)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        e.Handled = true;
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };

        var modifiers = CurrentModifiers();
        if (IsModifierKey(key))
        {
            _livePreview = KeyNames.FormatModifiers(modifiers) + " + …";
            UpdateContent();
            return;
        }

        if (key == Key.Escape && modifiers == HotkeyModifiers.None)
        {
            Finish(null);
            return;
        }

        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return;
        Finish(new HotkeyGesture(modifiers, vk));
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (!IsRecording)
        {
            base.OnPreviewKeyUp(e);
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // PrintScreen приходит в приложения только как отпускание клавиши.
        if (key == Key.Snapshot)
        {
            Finish(new HotkeyGesture(CurrentModifiers(), KeyNames.VK_SNAPSHOT));
            return;
        }

        if (IsModifierKey(key))
        {
            var modifiers = CurrentModifiers();
            _livePreview = modifiers == HotkeyModifiers.None ? string.Empty : KeyNames.FormatModifiers(modifiers) + " + …";
            UpdateContent();
        }
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (IsRecording) Finish(null);
    }

    private void Finish(HotkeyGesture? gesture)
    {
        if (!IsRecording) return;
        IsRecording = false;
        _livePreview = string.Empty;
        RaiseEvent(new HotkeyRecordedEventArgs(gesture));
    }

    private void UpdateContent()
    {
        Content = IsRecording
            ? (_livePreview.Length > 0 ? _livePreview : Loc.Get("Recorder_Prompt"))
            : (string.IsNullOrEmpty(GestureText) ? Loc.Get("Recorder_Empty") : GestureText);
    }

    private static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    private static HotkeyModifiers CurrentModifiers()
    {
        var m = Keyboard.Modifiers;
        var result = HotkeyModifiers.None;
        if ((m & ModifierKeys.Control) != 0) result |= HotkeyModifiers.Control;
        if ((m & ModifierKeys.Alt) != 0) result |= HotkeyModifiers.Alt;
        if ((m & ModifierKeys.Shift) != 0) result |= HotkeyModifiers.Shift;
        if ((m & ModifierKeys.Windows) != 0) result |= HotkeyModifiers.Win;
        return result;
    }
}
