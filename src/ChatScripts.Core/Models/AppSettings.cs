using System.Globalization;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Hotkeys;

namespace ChatScripts.Core.Models;

public enum ThemeKind
{
    Lavender,
    Light,
    Dark,
    System,
}

public enum TemplateSortMode
{
    Manual,
    Popularity,
}

/// <summary>Настройки приложения. Хранятся в таблице settings как пары ключ–значение.</summary>
public sealed class AppSettings
{
    public const int MinPasteDelayMs = 0;
    public const int MaxPasteDelayMs = 2000;
    public const int MinRestoreDelayMs = 100;
    public const int MaxRestoreDelayMs = 10000;

    public static readonly HotkeyGesture DefaultPaletteHotkey = new(HotkeyModifiers.Control | HotkeyModifiers.Shift, KeyNames.VK_SPACE);

    public bool HotkeysEnabled { get; set; } = true;
    public bool RestoreClipboard { get; set; } = true;
    public int PasteDelayMs { get; set; } = 30;
    public int RestoreDelayMs { get; set; } = 600;
    public bool NotifyErrors { get; set; } = true;
    public bool NotifySuccess { get; set; }
    public ThemeKind Theme { get; set; } = ThemeKind.Lavender;
    public bool CloseToTray { get; set; } = true;
    public bool StartMinimizedOnAutostart { get; set; } = true;
    public bool TrayHintShown { get; set; }
    public bool PaletteEnabled { get; set; } = true;
    public HotkeyGesture? PaletteHotkey { get; set; } = DefaultPaletteHotkey;
    public TemplateSortMode SortMode { get; set; } = TemplateSortMode.Manual;
    public string? WindowPlacement { get; set; }
    public string Language { get; set; } = "uk";
    public DateTime? LastAutoBackupUtc { get; set; }

    /// <summary>Тексты для переменной {привітання}: ранок (5–12), день (12–18), вечір.</summary>
    public string GreetingMorning { get; set; } = GreetingTexts.Default.Morning;
    public string GreetingDay { get; set; } = GreetingTexts.Default.Day;
    public string GreetingEvening { get; set; } = GreetingTexts.Default.Evening;

    public GreetingTexts Greetings => new(GreetingMorning, GreetingDay, GreetingEvening);

    /// <summary>Недавно выбранные в редакторе эмодзи через пробел.</summary>
    public string RecentEmoji { get; set; } = string.Empty;

    /// <summary>Подчёркивать ошибки в редакторе шаблона (словари Windows).</summary>
    public bool SpellCheckEnabled { get; set; } = true;

    /// <summary>Языки проверки через пробел — теги Windows, например «uk-UA en-US».</summary>
    public string SpellCheckLanguages { get; set; } = "uk-UA en-US";

    /// <summary>Версия при прошлом запуске — чтобы после обновления один раз показать «Що нового».</summary>
    public string? LastSeenVersion { get; set; }

    public string[] SpellCheckLanguageTags => SpellCheckLanguages.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    public static AppSettings FromDictionary(IReadOnlyDictionary<string, string?> values)
    {
        var s = new AppSettings();
        s.HotkeysEnabled = GetBool(values, nameof(HotkeysEnabled), s.HotkeysEnabled);
        s.RestoreClipboard = GetBool(values, nameof(RestoreClipboard), s.RestoreClipboard);
        s.PasteDelayMs = Math.Clamp(GetInt(values, nameof(PasteDelayMs), s.PasteDelayMs), MinPasteDelayMs, MaxPasteDelayMs);
        s.RestoreDelayMs = Math.Clamp(GetInt(values, nameof(RestoreDelayMs), s.RestoreDelayMs), MinRestoreDelayMs, MaxRestoreDelayMs);
        s.NotifyErrors = GetBool(values, nameof(NotifyErrors), s.NotifyErrors);
        s.NotifySuccess = GetBool(values, nameof(NotifySuccess), s.NotifySuccess);
        s.Theme = GetEnum(values, nameof(Theme), s.Theme);
        s.CloseToTray = GetBool(values, nameof(CloseToTray), s.CloseToTray);
        s.StartMinimizedOnAutostart = GetBool(values, nameof(StartMinimizedOnAutostart), s.StartMinimizedOnAutostart);
        s.TrayHintShown = GetBool(values, nameof(TrayHintShown), s.TrayHintShown);
        s.PaletteEnabled = GetBool(values, nameof(PaletteEnabled), s.PaletteEnabled);
        s.SortMode = GetEnum(values, nameof(SortMode), s.SortMode);
        s.WindowPlacement = values.TryGetValue(nameof(WindowPlacement), out var wp) ? wp : null;
        s.Language = values.TryGetValue(nameof(Language), out var lang) && !string.IsNullOrWhiteSpace(lang) ? lang! : s.Language;
        s.LastAutoBackupUtc = values.TryGetValue(nameof(LastAutoBackupUtc), out var lb)
            && DateTime.TryParse(lb, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var lbd) ? lbd : null;

        s.GreetingMorning = GetText(values, nameof(GreetingMorning), s.GreetingMorning);
        s.GreetingDay = GetText(values, nameof(GreetingDay), s.GreetingDay);
        s.GreetingEvening = GetText(values, nameof(GreetingEvening), s.GreetingEvening);
        s.RecentEmoji = values.TryGetValue(nameof(RecentEmoji), out var re) && re is not null ? re : string.Empty;
        s.LastSeenVersion = values.TryGetValue(nameof(LastSeenVersion), out var lsv) && !string.IsNullOrWhiteSpace(lsv) ? lsv : null;
        s.SpellCheckEnabled = GetBool(values, nameof(SpellCheckEnabled), s.SpellCheckEnabled);
        s.SpellCheckLanguages = values.TryGetValue(nameof(SpellCheckLanguages), out var sl) && sl is not null ? sl : s.SpellCheckLanguages;

        if (values.TryGetValue(nameof(PaletteHotkey), out var ph))
            s.PaletteHotkey = ParseGesture(ph);

        return s;
    }

    public Dictionary<string, string?> ToDictionary() => new()
    {
        [nameof(HotkeysEnabled)] = Bool(HotkeysEnabled),
        [nameof(RestoreClipboard)] = Bool(RestoreClipboard),
        [nameof(PasteDelayMs)] = PasteDelayMs.ToString(CultureInfo.InvariantCulture),
        [nameof(RestoreDelayMs)] = RestoreDelayMs.ToString(CultureInfo.InvariantCulture),
        [nameof(NotifyErrors)] = Bool(NotifyErrors),
        [nameof(NotifySuccess)] = Bool(NotifySuccess),
        [nameof(Theme)] = Theme.ToString(),
        [nameof(CloseToTray)] = Bool(CloseToTray),
        [nameof(StartMinimizedOnAutostart)] = Bool(StartMinimizedOnAutostart),
        [nameof(TrayHintShown)] = Bool(TrayHintShown),
        [nameof(PaletteEnabled)] = Bool(PaletteEnabled),
        [nameof(PaletteHotkey)] = PaletteHotkey is { } g ? FormatGesture(g) : string.Empty,
        [nameof(SortMode)] = SortMode.ToString(),
        [nameof(WindowPlacement)] = WindowPlacement,
        [nameof(Language)] = Language,
        [nameof(LastAutoBackupUtc)] = LastAutoBackupUtc?.ToString("O", CultureInfo.InvariantCulture),
        [nameof(GreetingMorning)] = GreetingMorning,
        [nameof(GreetingDay)] = GreetingDay,
        [nameof(GreetingEvening)] = GreetingEvening,
        [nameof(RecentEmoji)] = RecentEmoji,
        [nameof(LastSeenVersion)] = LastSeenVersion,
        [nameof(SpellCheckEnabled)] = Bool(SpellCheckEnabled),
        [nameof(SpellCheckLanguages)] = SpellCheckLanguages,
    };

    private static string GetText(IReadOnlyDictionary<string, string?> values, string key, string fallback) =>
        values.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v! : fallback;

    /// <summary>Машинный формат «модификаторы:виртуальный_код», например «6:32».</summary>
    public static string FormatGesture(HotkeyGesture g) =>
        ((int)g.Modifiers).ToString(CultureInfo.InvariantCulture) + ":" + g.VirtualKey.ToString(CultureInfo.InvariantCulture);

    public static HotkeyGesture? ParseGesture(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(':');
        if (parts.Length != 2
            || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)
            || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var vk))
            return null;
        return HotkeyGesture.FromStorage(m, vk);
    }

    private static string Bool(bool b) => b ? "1" : "0";

    private static bool GetBool(IReadOnlyDictionary<string, string?> v, string key, bool def) =>
        v.TryGetValue(key, out var s) && s is not null ? s is "1" or "true" or "True" : def;

    private static int GetInt(IReadOnlyDictionary<string, string?> v, string key, int def) =>
        v.TryGetValue(key, out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : def;

    private static T GetEnum<T>(IReadOnlyDictionary<string, string?> v, string key, T def) where T : struct, Enum =>
        v.TryGetValue(key, out var s) && Enum.TryParse<T>(s, true, out var e) && Enum.IsDefined(e) ? e : def;
}
