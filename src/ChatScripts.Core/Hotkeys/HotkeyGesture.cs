namespace ChatScripts.Core.Hotkeys;

/// <summary>Модификаторы в том же битовом формате, что и MOD_* у RegisterHotKey.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>
/// Сочетание клавиш в нормализованном машинном виде: модификаторы + виртуальный код клавиши.
/// Виртуальный код не зависит от раскладки, поэтому Ctrl+Shift+A срабатывает и на русской, и на украинской раскладке.
/// </summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
{
    public const HotkeyModifiers AllModifiers = HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Win;

    /// <summary>Корректна ли форма сочетания (без учёта политик и занятости).</summary>
    public bool IsWellFormed =>
        VirtualKey is > 0 and < 0xFF
        && (Modifiers & ~AllModifiers) == 0
        && KeyNames.GetKind(VirtualKey) != KeyKind.Unsupported;

    public bool Has(HotkeyModifiers modifier) => (Modifiers & modifier) == modifier;

    /// <summary>Отображаемая строка, например «Ctrl + Shift + 1».</summary>
    public string DisplayText => KeyNames.Format(this);

    /// <summary>Строка для поиска: «ctrl+shift+1».</summary>
    public string SearchText => DisplayText.Replace(" ", string.Empty).ToLowerInvariant();

    public override string ToString() => DisplayText;

    public static HotkeyGesture? FromStorage(long modifiers, long? virtualKey)
    {
        if (virtualKey is null or <= 0 or >= 0xFF) return null;
        if (modifiers < 0 || modifiers > (long)AllModifiers) return null;
        var gesture = new HotkeyGesture((HotkeyModifiers)modifiers, (int)virtualKey.Value);
        return gesture.IsWellFormed ? gesture : null;
    }
}
