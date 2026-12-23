using ChatScripts.Core.Hotkeys;

namespace ChatScripts.Core.Models;

public sealed class Template
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;

    /// <summary>Оформление (жирный, курсив…) в формате TemplateMarkup или null; Content — тот же текст без оформления.</summary>
    public string? Markup { get; set; }
    public HotkeyGesture? Hotkey { get; set; }
    public Guid? CategoryId { get; set; }
    public bool IsEnabled { get; set; } = true;

    /// <summary>Закреплён: в быстром поиске всегда вверху списка.</summary>
    public bool IsFavorite { get; set; }
    public int SortOrder { get; set; }
    public long UsageCount { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Сочетание, которое должно быть зарегистрировано в ОС для этого шаблона.</summary>
    public HotkeyGesture? ActiveHotkey => IsEnabled ? Hotkey : null;

    public Template Clone() => (Template)MemberwiseClone();
}

public sealed class Category
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Category Clone() => (Category)MemberwiseClone();
}

public static class TemplateLimits
{
    public const int MaxNameLength = 200;
    public const int MaxCategoryNameLength = 100;

    /// <summary>Техническая защита от случайной вставки гигантского текста (10 млн символов); на практике не ограничивает.</summary>
    public const int MaxContentLength = 10_000_000;
}
