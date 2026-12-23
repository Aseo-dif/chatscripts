using ChatScripts.App.Localization;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Logging;

namespace ChatScripts.App.Services;

/// <param name="ExpectedTarget">Для палитры — окно, в которое возвращён фокус; вставка отменяется, если активным стало другое окно.</param>
/// <param name="Values">Значения полей для ввода {?Назва}, которые оператор заполнил перед вставкой.</param>
public sealed record InsertionRequest(Guid TemplateId, HotkeyGesture? Trigger, IntPtr ExpectedTarget = default, IReadOnlyDictionary<string, string>? Values = null)
{
    /// <summary>Момент нажатия — для технического замера задержки (в лог пишутся только миллисекунды).</summary>
    public long CreatedTimestamp { get; } = System.Diagnostics.Stopwatch.GetTimestamp();
}

public enum InsertionOutcome
{
    PasteSent,
    TemplateMissing,
    TemplateDisabled,
    EmptyText,
    KeysNotReleased,
    NoForegroundWindow,
    OwnWindow,
    ElevatedTarget,
    ForegroundChanged,
    ClipboardBusy,
    SnapshotFailed,
    ClipboardSetFailed,
    SendInputFailed,
    QueueFull,
}

public interface ITextInsertionService
{
    event EventHandler<InsertionOutcome>? Completed;
    void Enqueue(InsertionRequest request);

    /// <summary>Немедленно восстанавливает буфер обмена (перед сном или завершением сеанса).</summary>
    Task FlushPendingRestoreAsync();
}

/// <summary>
/// Последовательная вставка: снимок буфера → текст шаблона в буфер → проверка окна → Ctrl+V через SendInput →
/// пауза → восстановление буфера, если его никто не изменил. Все шаги выполняются в UI-потоке (STA)
/// через async/await, поэтому интерфейс не блокируется, а операции с буфером не пересекаются.
/// </summary>
public sealed class TextInsertionService : ITextInsertionService
{
    private const int MaxQueue = 8;
    private const int KeyReleaseTimeoutMs = 2000;
    private const int ClipboardTimeoutMs = 2500;
    private const int CaretDelayMs = 80;

    private readonly ITemplateService _templates;
    private readonly ISettingsService _settings;
    private readonly IClipboardService _clipboard;
    private readonly IKeyboardService _keyboard;
    private readonly IForegroundWindowService _foreground;
    private readonly INotificationService _notifications;
    private readonly ILogService _log;
    private readonly Queue<InsertionRequest> _queue = new();
    private TaskCompletionSource _newRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _running;
    private bool _flushRequested;
    private Task _runTask = Task.CompletedTask;

    // Снимок исходного буфера, ожидающий восстановления, и номер буфера после нашей записи.
    private ClipboardSnapshot? _pendingSnapshot;
    private uint _ourSequence;
    private bool _hasPendingRestore;
    private long _lastPasteTimestamp;

    public TextInsertionService(
        ITemplateService templates,
        ISettingsService settings,
        IClipboardService clipboard,
        IKeyboardService keyboard,
        IForegroundWindowService foreground,
        INotificationService notifications,
        ILogService log)
    {
        _templates = templates;
        _settings = settings;
        _clipboard = clipboard;
        _keyboard = keyboard;
        _foreground = foreground;
        _notifications = notifications;
        _log = log;
    }

    public event EventHandler<InsertionOutcome>? Completed;

    public void Enqueue(InsertionRequest request)
    {
        // Маскирующая клавиша должна уйти, пока пользователь ещё держит Alt/Win, иначе их отпускание откроет меню окна или «Пуск».
        if (request.Trigger is { } trigger && (trigger.Has(HotkeyModifiers.Alt) || trigger.Has(HotkeyModifiers.Win)))
            _keyboard.SendMenuMask();

        if (_queue.Count >= MaxQueue)
        {
            Report(InsertionOutcome.QueueFull, null);
            return;
        }

        _queue.Enqueue(request);
        _newRequest.TrySetResult();
        if (!_running) _runTask = RunAsync();
    }

    public async Task FlushPendingRestoreAsync()
    {
        if (_running)
        {
            // Восстановление выполняет текущий цикл: прерываем его паузу и дожидаемся завершения.
            _flushRequested = true;
            _newRequest.TrySetResult();
            await _runTask;
            return;
        }

        await RestoreIfPendingAsync();
    }

    private async Task RunAsync()
    {
        _running = true;
        try
        {
            while (true)
            {
                while (_queue.TryDequeue(out var request))
                {
                    InsertionOutcome outcome;
                    string? name = null;
                    try
                    {
                        (outcome, name) = await ProcessAsync(request);
                    }
                    catch (Exception ex)
                    {
                        _log.Error("Insertion failed unexpectedly.", ex);
                        outcome = InsertionOutcome.SendInputFailed;
                        await RestoreIfPendingAsync();
                    }

                    Report(outcome, name);
                }

                if (!_hasPendingRestore) break;

                // Ждём, пока целевое приложение заберёт данные из буфера. Новое нажатие прерывает ожидание —
                // тогда восстановление выполнится после последней вставки, а снимок исходного буфера сохраняется.
                _newRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                if (_queue.Count > 0) continue;
                var elapsed = _flushRequested;
                if (!elapsed)
                {
                    var delay = Task.Delay(_settings.Current.RestoreDelayMs);
                    elapsed = await Task.WhenAny(delay, _newRequest.Task) == delay || _flushRequested;
                }

                if (elapsed && _queue.Count == 0)
                {
                    await RestoreIfPendingAsync();
                    if (_queue.Count == 0) break;
                }
            }
        }
        finally
        {
            _running = false;
            _flushRequested = false;
        }
    }

    private async Task<(InsertionOutcome, string?)> ProcessAsync(InsertionRequest request)
    {
        var template = _templates.Find(request.TemplateId);
        if (template is null) return (InsertionOutcome.TemplateMissing, null);
        var name = template.Name;
        if (!template.IsEnabled) return (InsertionOutcome.TemplateDisabled, name);
        if (string.IsNullOrEmpty(template.Content)) return (InsertionOutcome.EmptyText, name);

        // Вариант выбирается по числу вставок — тот же, для которого окошко спрашивало поля {?…}.
        var (content, markup) = _templates.Compose(template);

        var mainKey = request.Trigger?.VirtualKey ?? (request.ExpectedTarget != IntPtr.Zero ? Core.Hotkeys.KeyNames.VK_RETURN : null);
        if (!await _keyboard.WaitForKeysReleasedAsync(mainKey, KeyReleaseTimeoutMs))
            return (InsertionOutcome.KeysNotReleased, name);
        var releasedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        // Целевое приложение читает буфер не в момент Ctrl+V, а чуть позже. Если сразу записать текст следующего шаблона серии,
        // предыдущая вставка получит чужой текст или ничего (найдено сквозным тестом). Поэтому после Ctrl+V буфер не трогаем
        // столько же, сколько ждём перед восстановлением.
        if (_lastPasteTimestamp != 0)
        {
            var wait = _settings.Current.RestoreDelayMs - System.Diagnostics.Stopwatch.GetElapsedTime(_lastPasteTimestamp).TotalMilliseconds;
            if (wait > 0) await Task.Delay(TimeSpan.FromMilliseconds(wait));
        }

        var target = _foreground.GetForeground();
        if (!_foreground.IsValid(target)) return (InsertionOutcome.NoForegroundWindow, name);
        if (request.ExpectedTarget != IntPtr.Zero && target != request.ExpectedTarget) return (InsertionOutcome.ForegroundChanged, name);
        if (_foreground.BelongsToThisProcess(target)) return (InsertionOutcome.OwnWindow, name);
        if (_foreground.CheckAccess(target) == TargetAccess.Elevated)
        {
            _log.Warn("Target window is elevated: " + _foreground.GetProcessName(target));
            return (InsertionOutcome.ElevatedTarget, name);
        }

        var settings = _settings.Current;

        // Переменные подставляются в момент вставки: {час} — это время нажатия, а не сохранения шаблона.
        var rendered = TemplateRenderer.Render(content, markup, new RenderContext(DateTime.Now, settings.Greetings, request.Values));
        if (rendered.Plain.Length == 0) return (InsertionOutcome.EmptyText, name);

        if (settings.RestoreClipboard)
        {
            // Снимок уже есть от предыдущей вставки серии и буфер с тех пор не меняли — переиспользуем его.
            var reuse = _hasPendingRestore && _clipboard.SequenceNumber == _ourSequence;
            if (!reuse)
            {
                var snapshotTask = _clipboard.TrySnapshotAsync();
                if (!await CompletesInTime(snapshotTask))
                {
                    // Владелец буфера не отдаёт данные (завис или долго отрисовывает формат) — не рискуем его содержимым.
                    _log.Warn("Clipboard snapshot timed out.");
                    return (InsertionOutcome.ClipboardBusy, name);
                }

                var (status, snapshot) = await snapshotTask;
                switch (status)
                {
                    case SnapshotStatus.Busy:
                        return (InsertionOutcome.ClipboardBusy, name);
                    case SnapshotStatus.Failed:
                        return (InsertionOutcome.SnapshotFailed, name);
                    case SnapshotStatus.TooLarge:
                        _notifications.Notify(NotificationKind.Warning, Loc.Get("Insert_ClipboardTooLarge"));
                        _pendingSnapshot = null;
                        _hasPendingRestore = false;
                        break;
                    default:
                        _pendingSnapshot = snapshot;
                        _hasPendingRestore = snapshot is not null;
                        if (snapshot is { SkippedFormats: > 0 })
                            _log.Info($"Clipboard snapshot skipped {snapshot.SkippedFormats} non-copyable format(s).");
                        break;
                }
            }
        }
        else
        {
            _pendingSnapshot = null;
            _hasPendingRestore = false;
        }

        var setTask = _clipboard.TrySetTextAsync(rendered.Plain, rendered.Html);
        if (!await CompletesInTime(setTask) || !await setTask)
        {
            await RestoreIfPendingAsync(force: true);
            return (InsertionOutcome.ClipboardSetFailed, name);
        }

        _ourSequence = _clipboard.SequenceNumber;

        if (settings.PasteDelayMs > 0)
            await Task.Delay(settings.PasteDelayMs);

        // Пользователь мог уже зажать модификатор следующего сочетания: наш синтетический Ctrl↑ «отпустил» бы и его Ctrl,
        // и вместо горячей клавиши напечатался бы символ. Поэтому Ctrl+V отправляем только при отпущенных модификаторах.
        if (_keyboard.AreModifiersDown() && !await _keyboard.WaitForKeysReleasedAsync(null, KeyReleaseTimeoutMs))
        {
            await RestoreIfPendingAsync();
            return (InsertionOutcome.KeysNotReleased, name);
        }

        if (_foreground.GetForeground() != target)
        {
            await RestoreIfPendingAsync();
            return (InsertionOutcome.ForegroundChanged, name);
        }

        var error = _keyboard.SendPaste();
        if (error != 0)
        {
            _log.Warn($"SendInput failed with error {error} for {_foreground.GetProcessName(target)}.");
            await RestoreIfPendingAsync();
            return (InsertionOutcome.SendInputFailed, name);
        }

        _lastPasteTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        _log.Info($"Paste sent: {System.Diagnostics.Stopwatch.GetElapsedTime(releasedAt).TotalMilliseconds:F0} ms after key release, " +
                  $"{System.Diagnostics.Stopwatch.GetElapsedTime(request.CreatedTimestamp).TotalMilliseconds:F0} ms after hotkey (paste delay {settings.PasteDelayMs} ms).");

        if (rendered.CaretStepsFromEnd > 0)
        {
            // Нажатия «←» приложение обработает после Ctrl+V, но саму вставку из буфера некоторые выполняют не мгновенно.
            await Task.Delay(CaretDelayMs);
            if (_foreground.GetForeground() == target
                && (!_keyboard.AreModifiersDown() || await _keyboard.WaitForKeysReleasedAsync(null, KeyReleaseTimeoutMs)))
            {
                var caretError = _keyboard.SendCaretLeft(rendered.CaretStepsFromEnd);
                if (caretError != 0) _log.Warn($"Moving caret failed with error {caretError}.");
            }
        }

        _templates.RecordUsage(template.Id);
        return (InsertionOutcome.PasteSent, name);
    }

    /// <summary>
    /// Возвращает исходный буфер, только если после нашей записи его никто не менял.
    /// <paramref name="force"/> — наша запись не удалась и буфер мог остаться пустым: восстанавливаем без проверки номера.
    /// </summary>
    private async Task RestoreIfPendingAsync(bool force = false)
    {
        if (!_hasPendingRestore || _pendingSnapshot is null)
        {
            _hasPendingRestore = false;
            return;
        }

        var snapshot = _pendingSnapshot;
        _pendingSnapshot = null;
        _hasPendingRestore = false;

        if (!force && _clipboard.SequenceNumber != _ourSequence)
        {
            _log.Info("Clipboard changed during insertion — original content is not restored to keep the newer data.");
            return;
        }

        if (!await _clipboard.TryRestoreAsync(snapshot))
            _notifications.Notify(NotificationKind.Warning, Loc.Get("Insert_RestoreFailed"));
    }

    private static async Task<bool> CompletesInTime(Task task) =>
        await Task.WhenAny(task, Task.Delay(ClipboardTimeoutMs)) == task;

    private void Report(InsertionOutcome outcome, string? templateName)
    {
        Completed?.Invoke(this, outcome);
        if (outcome == InsertionOutcome.PasteSent)
        {
            _notifications.Notify(NotificationKind.Success, Loc.Format("Insert_Sent", templateName));
            return;
        }

        if (outcome == InsertionOutcome.TemplateMissing) return;
        _log.Info("Insertion not performed: " + outcome);
        var message = outcome switch
        {
            InsertionOutcome.TemplateDisabled => Loc.Format("Insert_TemplateDisabled", templateName),
            InsertionOutcome.EmptyText => Loc.Format("Insert_EmptyText", templateName),
            InsertionOutcome.KeysNotReleased => Loc.Get("Insert_KeysNotReleased"),
            InsertionOutcome.NoForegroundWindow => Loc.Get("Insert_NoWindow"),
            InsertionOutcome.OwnWindow => Loc.Get("Insert_OwnWindow"),
            InsertionOutcome.ElevatedTarget => Loc.Get("Insert_Elevated"),
            InsertionOutcome.ForegroundChanged => Loc.Get("Insert_ForegroundChanged"),
            InsertionOutcome.ClipboardBusy => Loc.Get("Insert_ClipboardBusy"),
            InsertionOutcome.SnapshotFailed => Loc.Get("Insert_SnapshotFailed"),
            InsertionOutcome.ClipboardSetFailed => Loc.Get("Insert_ClipboardSetFailed"),
            InsertionOutcome.SendInputFailed => Loc.Get("Insert_SendInputFailed"),
            InsertionOutcome.QueueFull => Loc.Get("Insert_QueueFull"),
            _ => Loc.Get("Insert_UnknownError"),
        };
        var kind = outcome is InsertionOutcome.OwnWindow ? NotificationKind.Info : NotificationKind.Error;
        _notifications.Notify(kind, message, always: outcome == InsertionOutcome.OwnWindow);
    }
}
