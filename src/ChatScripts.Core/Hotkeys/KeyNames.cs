namespace ChatScripts.Core.Hotkeys;

public enum KeyKind
{
    Unsupported,
    Letter,
    Digit,
    Function,
    NumPadDigit,
    NumPadOperator,
    Navigation,
    Editing,
    Punctuation,
    Media,
    System,
    Other,
}

/// <summary>Классификация и отображаемые имена виртуальных клавиш Windows.</summary>
public static class KeyNames
{
    public const int VK_BACK = 0x08;
    public const int VK_TAB = 0x09;
    public const int VK_CLEAR = 0x0C;
    public const int VK_RETURN = 0x0D;
    public const int VK_SHIFT = 0x10;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12;
    public const int VK_PAUSE = 0x13;
    public const int VK_ESCAPE = 0x1B;
    public const int VK_SPACE = 0x20;
    public const int VK_PRIOR = 0x21;
    public const int VK_NEXT = 0x22;
    public const int VK_END = 0x23;
    public const int VK_HOME = 0x24;
    public const int VK_LEFT = 0x25;
    public const int VK_UP = 0x26;
    public const int VK_RIGHT = 0x27;
    public const int VK_DOWN = 0x28;
    public const int VK_SNAPSHOT = 0x2C;
    public const int VK_INSERT = 0x2D;
    public const int VK_DELETE = 0x2E;
    public const int VK_LWIN = 0x5B;
    public const int VK_RWIN = 0x5C;
    public const int VK_NUMPAD0 = 0x60;
    public const int VK_DECIMAL = 0x6E;
    public const int VK_F1 = 0x70;
    public const int VK_F4 = 0x73;
    public const int VK_F12 = 0x7B;
    public const int VK_F24 = 0x87;
    public const int VK_OEM_PLUS = 0xBB;
    public const int VK_OEM_MINUS = 0xBD;

    /// <summary>Неназначенная клавиша, которую приложение отправляет как «маску» для Alt/Win (см. KeyboardService).</summary>
    public const int VK_MENU_MASK = 0xE8;

    public static int Letter(char c) => char.ToUpperInvariant(c);

    public static KeyKind GetKind(int vk) => vk switch
    {
        >= 0x41 and <= 0x5A => KeyKind.Letter,
        >= 0x30 and <= 0x39 => KeyKind.Digit,
        >= 0x70 and <= 0x87 => KeyKind.Function,
        >= 0x60 and <= 0x69 => KeyKind.NumPadDigit,
        >= 0x6A and <= 0x6F => KeyKind.NumPadOperator,
        VK_CLEAR or VK_PRIOR or VK_NEXT or VK_END or VK_HOME or VK_LEFT or VK_UP or VK_RIGHT or VK_DOWN or VK_INSERT or VK_DELETE => KeyKind.Navigation,
        VK_BACK or VK_TAB or VK_RETURN or VK_ESCAPE or VK_SPACE => KeyKind.Editing,
        (>= 0xBA and <= 0xC0) or (>= 0xDB and <= 0xDF) or 0xE2 => KeyKind.Punctuation,
        >= 0xA6 and <= 0xB7 => KeyKind.Media,
        VK_PAUSE or VK_SNAPSHOT or 0x2F or 0x5D or 0x29 or 0x2A or 0x2B => KeyKind.System,
        // Мышь, модификаторы, Lock-клавиши, IME, Win, зарезервированные и неназначенные коды.
        <= 0x07 or 0x0A or 0x0B or 0x0E or 0x0F or (>= 0x10 and <= 0x12) or 0x14 or (>= 0x15 and <= 0x1A)
            or (>= 0x1C and <= 0x1F) or (>= 0x3A and <= 0x40) or VK_LWIN or VK_RWIN or 0x5E or 0x5F
            or (>= 0x88 and <= 0x8F) or 0x90 or 0x91 or (>= 0x97 and <= 0x9F) or (>= 0xA0 and <= 0xA5)
            or 0xB8 or 0xB9 or (>= 0xC1 and <= 0xDA) or 0xE0 or 0xE5 or 0xE7 or VK_MENU_MASK or >= 0xFF => KeyKind.Unsupported,
        _ => KeyKind.Other,
    };

    /// <summary>Клавиши, которые при нажатии без Ctrl/Alt/Win печатают символ или двигают курсор.</summary>
    public static bool IsTypingKey(int vk) => GetKind(vk) is KeyKind.Letter or KeyKind.Digit or KeyKind.Punctuation
        or KeyKind.NumPadDigit or KeyKind.NumPadOperator or KeyKind.Navigation or KeyKind.Editing;

    public static bool IsModifierKey(int vk) => vk is VK_SHIFT or VK_CONTROL or VK_MENU or VK_LWIN or VK_RWIN or (>= 0xA0 and <= 0xA5);

    public static string GetName(int vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        >= 0x60 and <= 0x69 => "NumPad " + (vk - 0x60),
        0x6A => "NumPad *",
        0x6B => "NumPad +",
        0x6C => "NumPad Sep",
        0x6D => "NumPad -",
        0x6E => "NumPad .",
        0x6F => "NumPad /",
        VK_BACK => "Backspace",
        VK_TAB => "Tab",
        VK_CLEAR => "Clear",
        VK_RETURN => "Enter",
        VK_PAUSE => "Pause",
        VK_ESCAPE => "Esc",
        VK_SPACE => "Space",
        VK_PRIOR => "PgUp",
        VK_NEXT => "PgDn",
        VK_END => "End",
        VK_HOME => "Home",
        VK_LEFT => "←",
        VK_UP => "↑",
        VK_RIGHT => "→",
        VK_DOWN => "↓",
        0x29 => "Select",
        0x2A => "Print",
        0x2B => "Execute",
        VK_SNAPSHOT => "PrtSc",
        VK_INSERT => "Ins",
        VK_DELETE => "Del",
        0x2F => "Help",
        0x5D => "Menu",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        0xDF => "OEM 8",
        0xE2 => "\\ (ISO)",
        0xA6 => "Browser Back",
        0xA7 => "Browser Forward",
        0xA8 => "Browser Refresh",
        0xA9 => "Browser Stop",
        0xAA => "Browser Search",
        0xAB => "Browser Favorites",
        0xAC => "Browser Home",
        0xAD => "Volume Mute",
        0xAE => "Volume Down",
        0xAF => "Volume Up",
        0xB0 => "Next Track",
        0xB1 => "Previous Track",
        0xB2 => "Stop Media",
        0xB3 => "Play/Pause",
        0xB4 => "Mail",
        0xB5 => "Select Media",
        0xB6 => "Launch App 1",
        0xB7 => "Launch App 2",
        _ => $"VK {vk:X2}",
    };

    public static string FormatModifiers(HotkeyModifiers modifiers)
    {
        var parts = new List<string>(4);
        if ((modifiers & HotkeyModifiers.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & HotkeyModifiers.Alt) != 0) parts.Add("Alt");
        if ((modifiers & HotkeyModifiers.Shift) != 0) parts.Add("Shift");
        if ((modifiers & HotkeyModifiers.Win) != 0) parts.Add("Win");
        return string.Join(" + ", parts);
    }

    public static string Format(HotkeyGesture gesture)
    {
        var mods = FormatModifiers(gesture.Modifiers);
        var key = GetName(gesture.VirtualKey);
        return mods.Length == 0 ? key : mods + " + " + key;
    }
}
