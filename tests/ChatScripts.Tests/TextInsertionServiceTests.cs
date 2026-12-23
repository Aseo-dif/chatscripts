using ChatScripts.App.Services;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;

namespace ChatScripts.Tests;

/// <summary>Конвейер вставки на подставных сервисах: порядок операций с буфером и обработка ошибок.</summary>
public class TextInsertionServiceTests
{
    private sealed class FakeClipboard : IClipboardService
    {
        public List<string> Log { get; } = [];
        public string Content { get; set; } = "ORIGINAL";
        public uint Seq { get; set; } = 1;
        public bool Busy { get; set; }
        public uint SequenceNumber => Seq;

        public Task<(SnapshotStatus, ClipboardSnapshot?)> TrySnapshotAsync()
        {
            Log.Add("snapshot");
            if (Busy) return Task.FromResult<(SnapshotStatus, ClipboardSnapshot?)>((SnapshotStatus.Busy, null));
            var snapshot = new ClipboardSnapshot([new ClipboardSnapshot.Entry(13, System.Text.Encoding.Unicode.GetBytes(Content), false)], 0);
            return Task.FromResult<(SnapshotStatus, ClipboardSnapshot?)>((SnapshotStatus.Ok, snapshot));
        }

        public Action<string>? OnSet { get; set; }
        public string? LastHtml { get; private set; }

        public Task<bool> TrySetTextAsync(string text, string? htmlFragment = null)
        {
            OnSet?.Invoke(text);
            LastHtml = htmlFragment;
            Log.Add("set:" + text);
            Content = text;
            Seq++;
            return Task.FromResult(true);
        }

        public Task<bool> TryRestoreAsync(ClipboardSnapshot snapshot)
        {
            var text = System.Text.Encoding.Unicode.GetString(snapshot.Entries[0].Data);
            Log.Add("restore:" + text);
            Content = text;
            Seq++;
            return Task.FromResult(true);
        }

        /// <summary>Пользователь что-то скопировал сам.</summary>
        public void UserCopies(string text)
        {
            Content = text;
            Seq++;
        }
    }

    private sealed class FakeKeyboard : IKeyboardService
    {
        public int Pastes { get; private set; }
        public int Masks { get; private set; }
        public bool KeysStuck { get; set; }
        public int PasteError { get; set; }
        public Action? OnPaste { get; set; }
        public Task<bool> WaitForKeysReleasedAsync(int? mainVirtualKey, int timeoutMs) => Task.FromResult(!KeysStuck);
        public void SendMenuMask() => Masks++;
        public bool AreModifiersDown() => false;

        public int CaretSteps { get; private set; }

        public int SendCaretLeft(int count)
        {
            CaretSteps += count;
            return 0;
        }

        public int SendPaste()
        {
            OnPaste?.Invoke();
            if (PasteError != 0) return PasteError;
            Pastes++;
            return 0;
        }
    }

    private sealed class FakeForeground : IForegroundWindowService
    {
        public IntPtr Window { get; set; } = new(0x1234);
        public bool Own { get; set; }
        public TargetAccess Access { get; set; } = TargetAccess.Allowed;
        public IntPtr GetForeground() => Window;
        public bool IsValid(IntPtr hwnd) => hwnd != IntPtr.Zero;
        public bool BelongsToThisProcess(IntPtr hwnd) => Own;
        public TargetAccess CheckAccess(IntPtr hwnd) => Access;
        public string GetProcessName(IntPtr hwnd) => "test.exe";
        public Task<bool> ActivateAndWaitAsync(IntPtr hwnd, int timeoutMs) => Task.FromResult(true);
    }

    private sealed class Harness
    {
        public FakeClipboard Clipboard { get; } = new();
        public FakeKeyboard Keyboard { get; } = new();
        public FakeForeground Foreground { get; } = new();
        public FakeSettingsService Settings { get; } = new();
        public FakeNotifications Notifications { get; } = new();
        public TemplateService Templates { get; }
        public TextInsertionService Service { get; }
        public List<InsertionOutcome> Outcomes { get; } = [];
        private readonly TempDb _db = new();

        public Harness()
        {
            Settings.Update(s =>
            {
                s.PasteDelayMs = 0;
                s.RestoreDelayMs = 150;
            });
            var hotkeys = new HotkeyManager(new FakeHotkeyService(), NullLogService.Instance);
            Templates = new TemplateService(_db.CreateRepository(), hotkeys, Settings, NullLogService.Instance);
            Templates.Load();
            Service = new TextInsertionService(Templates, Settings, Clipboard, Keyboard, Foreground, Notifications, NullLogService.Instance);
            Service.Completed += (_, o) => Outcomes.Add(o);
        }

        public Template Add(string name, string content, HotkeyGesture? hotkey = null, bool enabled = true, string? markup = null) =>
            Templates.Save(new Template { Name = name, Content = content, Hotkey = hotkey, IsEnabled = enabled, Markup = markup }).Template!;

        public async Task WaitIdleAsync(int expectedOutcomes)
        {
            for (var i = 0; i < 300 && Outcomes.Count < expectedOutcomes; i++) await Task.Delay(10);
            await Task.Delay(Settings.Current.RestoreDelayMs + 150);
        }
    }

    [Fact]
    public void Inserts_and_restores_original_clipboard() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("Привіт", "Добрий день! 👋\r\nРядок 2", G.F(8));
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(1);

        Assert.Equal([InsertionOutcome.PasteSent], h.Outcomes);
        Assert.Equal(["snapshot", "set:Добрий день! 👋\r\nРядок 2", "restore:ORIGINAL"], h.Clipboard.Log);
        Assert.Equal(1, h.Keyboard.Pastes);
        Assert.Equal("ORIGINAL", h.Clipboard.Content);
        Assert.Equal(1, h.Templates.Find(t.Id)!.UsageCount);
    });

    [Fact]
    public void Does_not_overwrite_clipboard_changed_by_user() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("A", "шаблон", G.F(8));
        h.Keyboard.OnPaste = () => h.Clipboard.UserCopies("НОВЕ ВІД КОРИСТУВАЧА");
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(1);

        Assert.DoesNotContain(h.Clipboard.Log, l => l.StartsWith("restore", StringComparison.Ordinal));
        Assert.Equal("НОВЕ ВІД КОРИСТУВАЧА", h.Clipboard.Content);
    });

    [Fact]
    public void Rapid_presses_are_sequential_and_restore_once() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var a = h.Add("A", "перший", G.F(8));
        var b = h.Add("B", "другий", G.F(9));
        var c = h.Add("C", "третій", G.F(10));
        h.Service.Enqueue(new InsertionRequest(a.Id, a.Hotkey));
        h.Service.Enqueue(new InsertionRequest(b.Id, b.Hotkey));
        h.Service.Enqueue(new InsertionRequest(c.Id, c.Hotkey));
        await h.WaitIdleAsync(3);

        Assert.Equal(3, h.Keyboard.Pastes);
        Assert.Equal(["snapshot", "set:перший", "set:другий", "set:третій", "restore:ORIGINAL"], h.Clipboard.Log);
    });

    [Fact]
    public void Formatted_template_puts_plain_text_and_html_and_fills_variables() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("Ф", "x", G.F(8), markup: "<b>Привіт</b>, {?Ім'я}!");
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey, Values: new Dictionary<string, string> { ["Ім'я"] = "Олена" }));
        await h.WaitIdleAsync(1);

        Assert.Contains("set:Привіт, Олена!", h.Clipboard.Log);
        Assert.Equal("<b>Привіт</b>, Олена!", h.Clipboard.LastHtml);
        Assert.Equal(0, h.Keyboard.CaretSteps);
    });

    [Fact]
    public void Plain_template_has_no_html_and_cursor_marker_moves_caret() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("К", "№{курсор} готово", G.F(8));
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(1);

        Assert.Contains("set:№ готово", h.Clipboard.Log);
        Assert.Null(h.Clipboard.LastHtml);
        Assert.Equal(7, h.Keyboard.CaretSteps);
    });

    [Fact]
    public void Next_template_is_not_written_until_previous_paste_had_time_to_read() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        h.Settings.Update(s => s.RestoreDelayMs = 300);
        var a = h.Add("A", "перший", G.F(8));
        var b = h.Add("B", "другий", G.F(9));
        long pastedAt = 0, nextSetAt = 0;
        h.Keyboard.OnPaste = () => { if (pastedAt == 0) pastedAt = System.Diagnostics.Stopwatch.GetTimestamp(); };
        h.Clipboard.OnSet = text => { if (text == "другий") nextSetAt = System.Diagnostics.Stopwatch.GetTimestamp(); };
        h.Service.Enqueue(new InsertionRequest(a.Id, a.Hotkey));
        h.Service.Enqueue(new InsertionRequest(b.Id, b.Hotkey));
        await h.WaitIdleAsync(2);

        Assert.Equal(2, h.Keyboard.Pastes);
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(pastedAt, nextSetAt).TotalMilliseconds >= 280);
    });

    [Fact]
    public void Flush_restores_clipboard_without_waiting_for_delay() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        h.Settings.Update(s => s.RestoreDelayMs = 10000);
        var t = h.Add("A", "текст", G.F(8));
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        for (var i = 0; i < 300 && h.Outcomes.Count == 0; i++) await Task.Delay(10);
        Assert.Equal("текст", h.Clipboard.Content);

        await h.Service.FlushPendingRestoreAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("ORIGINAL", h.Clipboard.Content);
    });

    [Fact]
    public void Skips_restore_when_disabled_in_settings() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        h.Settings.Update(s => s.RestoreClipboard = false);
        var t = h.Add("A", "текст", G.F(8));
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(1);
        Assert.Equal(["set:текст"], h.Clipboard.Log);
    });

    [Fact]
    public void Refuses_elevated_own_window_and_stuck_keys_without_touching_clipboard() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("A", "текст", G.F(8));

        h.Foreground.Access = TargetAccess.Elevated;
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(1);

        h.Foreground.Access = TargetAccess.Allowed;
        h.Foreground.Own = true;
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(2);

        h.Foreground.Own = false;
        h.Keyboard.KeysStuck = true;
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(3);

        h.Keyboard.KeysStuck = false;
        h.Foreground.Window = IntPtr.Zero;
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(4);

        Assert.Equal([InsertionOutcome.ElevatedTarget, InsertionOutcome.OwnWindow, InsertionOutcome.KeysNotReleased, InsertionOutcome.NoForegroundWindow], h.Outcomes);
        Assert.Empty(h.Clipboard.Log);
        Assert.Equal(0, h.Keyboard.Pastes);
    });

    [Fact]
    public void Busy_clipboard_cancels_insertion() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("A", "текст", G.F(8));
        h.Clipboard.Busy = true;
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(1);
        Assert.Equal([InsertionOutcome.ClipboardBusy], h.Outcomes);
        Assert.Equal(["snapshot"], h.Clipboard.Log);
        Assert.Equal(0, h.Keyboard.Pastes);
    });

    [Fact]
    public void SendInput_failure_restores_clipboard_immediately() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("A", "текст", G.F(8));
        h.Keyboard.PasteError = 5;
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(1);
        Assert.Equal([InsertionOutcome.SendInputFailed], h.Outcomes);
        Assert.Equal(["snapshot", "set:текст", "restore:ORIGINAL"], h.Clipboard.Log);
        Assert.Equal(0, h.Templates.Find(t.Id)!.UsageCount);
    });

    [Fact]
    public void Palette_request_is_cancelled_if_focus_moved_elsewhere() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("A", "текст");
        h.Service.Enqueue(new InsertionRequest(t.Id, null, new IntPtr(0x9999)));
        await h.WaitIdleAsync(1);
        Assert.Equal([InsertionOutcome.ForegroundChanged], h.Outcomes);
        Assert.Empty(h.Clipboard.Log);
    });

    [Fact]
    public void Alt_and_win_hotkeys_send_menu_mask() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("A", "текст", new HotkeyGesture(HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x71));
        h.Service.Enqueue(new InsertionRequest(t.Id, t.Hotkey));
        await h.WaitIdleAsync(1);
        Assert.Equal(1, h.Keyboard.Masks);
    });

    [Fact]
    public void Disabled_template_is_not_inserted() => StaRunner.Run(async () =>
    {
        var h = new Harness();
        var t = h.Add("A", "текст", G.F(8), enabled: false);
        h.Service.Enqueue(new InsertionRequest(t.Id, G.F(8)));
        await h.WaitIdleAsync(1);
        Assert.Equal([InsertionOutcome.TemplateDisabled], h.Outcomes);
        Assert.Empty(h.Clipboard.Log);
    });
}
