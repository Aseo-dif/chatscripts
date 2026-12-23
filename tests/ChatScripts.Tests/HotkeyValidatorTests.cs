using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Models;

namespace ChatScripts.Tests;

public class HotkeyValidatorTests
{
    private static readonly HotkeyModifiers Ctrl = HotkeyModifiers.Control;
    private static readonly HotkeyModifiers Alt = HotkeyModifiers.Alt;
    private static readonly HotkeyModifiers Shift = HotkeyModifiers.Shift;
    private static readonly HotkeyModifiers Win = HotkeyModifiers.Win;

    [Theory]
    [InlineData(0x06, 0x31, "Ctrl + Shift + 1")]
    [InlineData(0x03, 0x41, "Ctrl + Alt + A")]
    [InlineData(0x05, 0x71, "Alt + Shift + F2")]
    [InlineData(0x02, 0x65, "Ctrl + NumPad 5")]
    [InlineData(0x00, 0x77, "F8")]
    [InlineData(0x00, 0x87, "F24")]
    [InlineData(0x0A, 0xBC, "Ctrl + Win + ,")]
    public void Formats_display_text(int mods, int vk, string expected)
    {
        Assert.Equal(expected, new HotkeyGesture((HotkeyModifiers)mods, vk).DisplayText);
    }

    [Fact]
    public void Examples_from_spec_are_valid()
    {
        foreach (var g in new[]
                 {
                     new HotkeyGesture(Ctrl | Shift, '1'), new HotkeyGesture(Ctrl | Alt, 'A'), new HotkeyGesture(Alt | Shift, 0x71),
                     new HotkeyGesture(Ctrl, 0x65), G.F(8), G.F(9),
                 })
        {
            var result = HotkeyValidator.Validate(g);
            Assert.True(result.IsValid, g.DisplayText);
            Assert.False(result.RequiresConfirmation, g.DisplayText);
        }
    }

    [Fact]
    public void Single_letter_requires_confirmation()
    {
        var result = HotkeyValidator.Validate(new HotkeyGesture(HotkeyModifiers.None, 'A'));
        Assert.True(result.IsValid);
        Assert.True(result.RequiresConfirmation);
        Assert.Contains(result.Issues, i => i.Code == HotkeyIssueCode.TypingKeyWithoutModifier);
    }

    [Fact]
    public void Shift_letter_requires_confirmation()
    {
        var result = HotkeyValidator.Validate(new HotkeyGesture(Shift, 'A'));
        Assert.True(result.IsValid);
        Assert.True(result.RequiresConfirmation);
        Assert.Contains(result.Issues, i => i.Code == HotkeyIssueCode.ShiftOnlyTypingKey);
    }

    [Theory]
    [InlineData(0x02, 'V', HotkeyIssueCode.PasteShortcut)]
    [InlineData(0x01, 0x09, HotkeyIssueCode.ReservedBySystem)] // Alt+Tab
    [InlineData(0x08, 'L', HotkeyIssueCode.ReservedBySystem)] // Win+L
    [InlineData(0x03, 0x2E, HotkeyIssueCode.ReservedBySystem)] // Ctrl+Alt+Del
    [InlineData(0x01, 0x73, HotkeyIssueCode.ReservedBySystem)] // Alt+F4
    [InlineData(0x00, 0x7B, HotkeyIssueCode.ReservedForDebugger)] // F12
    [InlineData(0x00, 0x20, HotkeyIssueCode.EssentialKeyWithoutModifier)] // Space
    [InlineData(0x04, 0x0D, HotkeyIssueCode.EssentialKeyWithoutModifier)] // Shift+Enter
    [InlineData(0x02, 0x11, HotkeyIssueCode.UnsupportedKey)] // Ctrl как основная клавиша
    [InlineData(0x02, 0x14, HotkeyIssueCode.UnsupportedKey)] // CapsLock
    [InlineData(0x02, 0x01, HotkeyIssueCode.UnsupportedKey)] // кнопка мыши
    public void Rejects_reserved_and_unsupported(int mods, int vk, HotkeyIssueCode expected)
    {
        var result = HotkeyValidator.Validate(new HotkeyGesture((HotkeyModifiers)mods, vk));
        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, i => i.Code == expected && i.IsError);
    }

    [Fact]
    public void Ctrl_F12_is_allowed()
    {
        Assert.True(HotkeyValidator.Validate(new HotkeyGesture(Ctrl, 0x7B)).IsValid);
    }

    [Fact]
    public void Warns_about_browser_shortcuts()
    {
        var result = HotkeyValidator.Validate(G.Ctrl('C'));
        Assert.True(result.IsValid);
        Assert.Contains(result.Issues, i => i.Code == HotkeyIssueCode.KnownShortcut && i.Detail == "Copy");

        var tab = HotkeyValidator.Validate(G.Ctrl('1'));
        Assert.Contains(tab.Issues, i => i.Code == HotkeyIssueCode.KnownShortcut && i.Detail == "SwitchTab");
    }

    [Fact]
    public void Warns_about_altgr_and_shift_numpad_and_win()
    {
        Assert.Contains(HotkeyValidator.Validate(G.CtrlAlt('L')).Issues, i => i.Code == HotkeyIssueCode.AltGrConflict);
        Assert.Contains(HotkeyValidator.Validate(new HotkeyGesture(Shift | Ctrl, 0x65)).Issues, i => i.Code == HotkeyIssueCode.ShiftNumPad);
        Assert.Contains(HotkeyValidator.Validate(new HotkeyGesture(Win | Shift, 'K')).Issues, i => i.Code == HotkeyIssueCode.WinKeyOftenReserved);
    }

    [Fact]
    public void Gesture_storage_roundtrip_rejects_garbage()
    {
        Assert.Equal(new HotkeyGesture(Ctrl | Shift, '1'), HotkeyGesture.FromStorage(6, 0x31));
        Assert.Null(HotkeyGesture.FromStorage(6, null));
        Assert.Null(HotkeyGesture.FromStorage(99, 0x31));
        Assert.Null(HotkeyGesture.FromStorage(2, 0x11));
        Assert.Null(HotkeyGesture.FromStorage(2, 500));
    }

    [Fact]
    public void Settings_roundtrip_keeps_values()
    {
        var s = new AppSettings
        {
            HotkeysEnabled = false,
            RestoreClipboard = false,
            PasteDelayMs = 120,
            RestoreDelayMs = 1500,
            Theme = ThemeKind.Dark,
            PaletteHotkey = new HotkeyGesture(Ctrl | Alt, 0x20),
            SortMode = TemplateSortMode.Popularity,
            NotifySuccess = true,
        };
        var back = AppSettings.FromDictionary(s.ToDictionary());
        Assert.False(back.HotkeysEnabled);
        Assert.False(back.RestoreClipboard);
        Assert.Equal(120, back.PasteDelayMs);
        Assert.Equal(1500, back.RestoreDelayMs);
        Assert.Equal(ThemeKind.Dark, back.Theme);
        Assert.Equal(s.PaletteHotkey, back.PaletteHotkey);
        Assert.Equal(TemplateSortMode.Popularity, back.SortMode);
        Assert.True(back.NotifySuccess);
        Assert.False(new AppSettings().NotifySuccess); // по ТЗ уведомления об успехе выключены по умолчанию
        Assert.Equal(ThemeKind.Lavender, new AppSettings().Theme);
    }

    [Fact]
    public void Settings_clamp_out_of_range_values()
    {
        var back = AppSettings.FromDictionary(new Dictionary<string, string?> { ["PasteDelayMs"] = "-5", ["RestoreDelayMs"] = "999999", ["Theme"] = "Neon" });
        Assert.Equal(AppSettings.MinPasteDelayMs, back.PasteDelayMs);
        Assert.Equal(AppSettings.MaxRestoreDelayMs, back.RestoreDelayMs);
        Assert.Equal(ThemeKind.Lavender, back.Theme);
    }
}
