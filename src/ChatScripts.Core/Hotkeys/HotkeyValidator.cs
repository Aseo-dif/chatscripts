namespace ChatScripts.Core.Hotkeys;

public enum HotkeyIssueCode
{
    // Ошибки: сочетание назначить нельзя.
    Malformed,
    UnsupportedKey,
    ReservedBySystem,
    ReservedForDebugger,
    EssentialKeyWithoutModifier,
    PasteShortcut,

    // Предупреждения: назначить можно, но пользователь должен знать о последствиях.
    TypingKeyWithoutModifier,
    ShiftOnlyTypingKey,
    AltGrConflict,
    ShiftNumPad,
    KnownShortcut,
    WinKeyOftenReserved,
}

/// <param name="Detail">Для <see cref="HotkeyIssueCode.KnownShortcut"/> — ключ описания действия (например, «Copy»).</param>
public sealed record HotkeyIssue(HotkeyIssueCode Code, bool IsError, string? Detail = null);

public sealed class HotkeyValidationResult
{
    public HotkeyValidationResult(IReadOnlyList<HotkeyIssue> issues) => Issues = issues;

    public IReadOnlyList<HotkeyIssue> Issues { get; }

    public bool IsValid => Issues.All(i => !i.IsError);

    /// <summary>Сочетание ломает обычный набор текста — сохранять только после явного подтверждения.</summary>
    public bool RequiresConfirmation => Issues.Any(i => i.Code is HotkeyIssueCode.TypingKeyWithoutModifier or HotkeyIssueCode.ShiftOnlyTypingKey);

    public IEnumerable<HotkeyIssue> Errors => Issues.Where(i => i.IsError);

    public IEnumerable<HotkeyIssue> Warnings => Issues.Where(i => !i.IsError);
}

/// <summary>
/// Политика допустимости сочетаний. Проверяет форму, зарезервированные Windows сочетания и типичные конфликты.
/// Фактическую занятость проверяет только сама регистрация в ОС.
/// </summary>
public static class HotkeyValidator
{
    private const HotkeyModifiers Ctrl = HotkeyModifiers.Control;
    private const HotkeyModifiers Alt = HotkeyModifiers.Alt;
    private const HotkeyModifiers Shift = HotkeyModifiers.Shift;
    private const HotkeyModifiers Win = HotkeyModifiers.Win;

    private static readonly HashSet<HotkeyGesture> Reserved =
    [
        new(Ctrl | Alt, KeyNames.VK_DELETE),
        new(Ctrl | Shift, KeyNames.VK_ESCAPE),
        new(Ctrl, KeyNames.VK_ESCAPE),
        new(Alt, KeyNames.VK_TAB),
        new(Alt | Shift, KeyNames.VK_TAB),
        new(Ctrl | Alt, KeyNames.VK_TAB),
        new(Alt, KeyNames.VK_ESCAPE),
        new(Alt | Shift, KeyNames.VK_ESCAPE),
        new(Alt, KeyNames.VK_F4),
        new(Win, 'L'),
    ];

    private static readonly Dictionary<HotkeyGesture, string> KnownShortcuts = BuildKnownShortcuts();

    public static HotkeyValidationResult Validate(HotkeyGesture gesture)
    {
        var issues = new List<HotkeyIssue>();
        var vk = gesture.VirtualKey;
        var mods = gesture.Modifiers;

        if (vk is <= 0 or >= 0xFF || (mods & ~HotkeyGesture.AllModifiers) != 0)
        {
            issues.Add(new HotkeyIssue(HotkeyIssueCode.Malformed, true));
            return new HotkeyValidationResult(issues);
        }

        var kind = KeyNames.GetKind(vk);
        if (kind == KeyKind.Unsupported)
        {
            issues.Add(new HotkeyIssue(HotkeyIssueCode.UnsupportedKey, true));
            return new HotkeyValidationResult(issues);
        }

        if (Reserved.Contains(gesture))
            issues.Add(new HotkeyIssue(HotkeyIssueCode.ReservedBySystem, true));

        // RegisterHotKey: «The F12 key is reserved for use by the debugger at all times».
        if (vk == KeyNames.VK_F12 && mods == HotkeyModifiers.None)
            issues.Add(new HotkeyIssue(HotkeyIssueCode.ReservedForDebugger, true));

        // Ctrl+V приложение отправляет само — такая горячая клавиша зациклила бы вставку.
        if (mods == Ctrl && vk == 'V')
            issues.Add(new HotkeyIssue(HotkeyIssueCode.PasteShortcut, true));

        var hasProtectingModifier = (mods & (Ctrl | Alt | Win)) != 0;

        if (!hasProtectingModifier && vk is KeyNames.VK_RETURN or KeyNames.VK_TAB or KeyNames.VK_BACK or KeyNames.VK_ESCAPE or KeyNames.VK_SPACE)
            issues.Add(new HotkeyIssue(HotkeyIssueCode.EssentialKeyWithoutModifier, true));

        if (issues.Any(i => i.IsError))
            return new HotkeyValidationResult(issues);

        if (KeyNames.IsTypingKey(vk))
        {
            if (mods == HotkeyModifiers.None)
                issues.Add(new HotkeyIssue(HotkeyIssueCode.TypingKeyWithoutModifier, false));
            else if (mods == Shift)
                issues.Add(new HotkeyIssue(HotkeyIssueCode.ShiftOnlyTypingKey, false));
        }

        if ((mods & (Ctrl | Alt)) == (Ctrl | Alt) && (mods & Win) == 0
            && kind is KeyKind.Letter or KeyKind.Digit or KeyKind.Punctuation)
            issues.Add(new HotkeyIssue(HotkeyIssueCode.AltGrConflict, false));

        if ((mods & Shift) != 0 && (kind == KeyKind.NumPadDigit || vk == KeyNames.VK_DECIMAL))
            issues.Add(new HotkeyIssue(HotkeyIssueCode.ShiftNumPad, false));

        if (KnownShortcuts.TryGetValue(gesture, out var action))
            issues.Add(new HotkeyIssue(HotkeyIssueCode.KnownShortcut, false, action));

        if ((mods & Win) != 0)
            issues.Add(new HotkeyIssue(HotkeyIssueCode.WinKeyOftenReserved, false));

        return new HotkeyValidationResult(issues);
    }

    private static Dictionary<HotkeyGesture, string> BuildKnownShortcuts()
    {
        var map = new Dictionary<HotkeyGesture, string>();
        void Add(HotkeyModifiers m, int vk, string action) => map.TryAdd(new HotkeyGesture(m, vk), action);

        Add(Ctrl, 'A', "SelectAll");
        Add(Ctrl, 'C', "Copy");
        Add(Ctrl, 'X', "Cut");
        Add(Ctrl, 'Z', "Undo");
        Add(Ctrl, 'Y', "Redo");
        Add(Ctrl | Shift, 'Z', "Redo");
        Add(Ctrl, 'S', "Save");
        Add(Ctrl, 'F', "Find");
        Add(Ctrl, 'P', "Print");
        Add(Ctrl, 'T', "NewTab");
        Add(Ctrl, 'W', "CloseTab");
        Add(Ctrl, KeyNames.VK_F4, "CloseTab");
        Add(Ctrl, 'N', "NewWindow");
        Add(Ctrl, 'R', "Reload");
        Add(HotkeyModifiers.None, 0x74, "Reload"); // F5
        Add(Ctrl, 0x74, "Reload");
        Add(Ctrl, 'L', "AddressBar");
        Add(Alt, 'D', "AddressBar");
        Add(HotkeyModifiers.None, 0x75, "AddressBar"); // F6
        Add(Ctrl, 'D', "Bookmark");
        Add(Ctrl, 'H', "History");
        Add(Ctrl, 'J', "Downloads");
        Add(Ctrl, 'K', "SearchOrLink");
        Add(Ctrl, 'E', "SearchOrLink");
        Add(Ctrl, 'B', "Bold");
        Add(Ctrl, 'I', "Italic");
        Add(Ctrl, 'U', "Underline");
        Add(Ctrl, KeyNames.VK_TAB, "SwitchTab");
        Add(Ctrl | Shift, KeyNames.VK_TAB, "SwitchTab");
        Add(Ctrl, KeyNames.VK_PRIOR, "SwitchTab");
        Add(Ctrl, KeyNames.VK_NEXT, "SwitchTab");
        Add(Ctrl | Shift, 'T', "ReopenTab");
        Add(Ctrl | Shift, 'N', "Incognito");
        Add(Ctrl | Shift, 'V', "PastePlain");
        Add(Shift, KeyNames.VK_INSERT, "Paste");
        Add(Ctrl, KeyNames.VK_INSERT, "Copy");
        Add(Ctrl, KeyNames.VK_RETURN, "SendMessage");
        Add(Alt, KeyNames.VK_RETURN, "SendMessage");
        Add(Ctrl | Shift, 'I', "DevTools");
        Add(Ctrl | Shift, 'J', "DevTools");
        Add(Ctrl | Shift, 'C', "DevTools");
        Add(Ctrl | Shift, KeyNames.VK_DELETE, "ClearBrowsingData");
        Add(Ctrl | Shift, 'B', "BookmarksBar");
        Add(Ctrl | Shift, 'O', "BookmarksBar");
        Add(Ctrl, KeyNames.VK_SPACE, "InputLanguage");
        Add(Ctrl | Shift, KeyNames.VK_SPACE, "InputLanguage");
        Add(Alt, KeyNames.VK_SPACE, "WindowMenu");
        Add(Ctrl, KeyNames.VK_OEM_PLUS, "Zoom");
        Add(Ctrl, KeyNames.VK_OEM_MINUS, "Zoom");
        Add(Ctrl, 0x6B, "Zoom");
        Add(Ctrl, 0x6D, "Zoom");
        Add(Ctrl, '0', "Zoom");
        Add(Ctrl, 0x60, "Zoom");
        Add(HotkeyModifiers.None, KeyNames.VK_F1, "Help");
        Add(HotkeyModifiers.None, 0x72, "Find"); // F3
        Add(HotkeyModifiers.None, 0x76, "CaretBrowsing"); // F7
        Add(HotkeyModifiers.None, 0x7A, "FullScreen"); // F11
        Add(Alt, KeyNames.VK_LEFT, "Navigation");
        Add(Alt, KeyNames.VK_RIGHT, "Navigation");
        Add(Alt, KeyNames.VK_HOME, "Navigation");
        Add(Win, 'V', "ClipboardHistory");
        Add(Win, 0xBE, "EmojiPanel");
        Add(Win, 0xBA, "EmojiPanel");
        Add(Win | Shift, 'S', "Screenshot");
        Add(HotkeyModifiers.None, KeyNames.VK_SNAPSHOT, "Screenshot");

        for (var d = '1'; d <= '9'; d++)
        {
            Add(Ctrl, d, "SwitchTab");
            Add(Ctrl, KeyNames.VK_NUMPAD0 + (d - '0'), "SwitchTab");
        }

        foreach (var vk in new[] { KeyNames.VK_LEFT, KeyNames.VK_RIGHT, KeyNames.VK_UP, KeyNames.VK_DOWN, KeyNames.VK_HOME, KeyNames.VK_END, KeyNames.VK_BACK, KeyNames.VK_DELETE })
        {
            Add(Ctrl, vk, "TextNavigation");
            Add(Ctrl | Shift, vk, "TextNavigation");
        }

        return map;
    }
}
