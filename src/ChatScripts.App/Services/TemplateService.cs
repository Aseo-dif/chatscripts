using ChatScripts.Core.Formatting;
using ChatScripts.Core.Data;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;

namespace ChatScripts.App.Services;

public enum SaveError
{
    None,
    EmptyName,
    NameTooLong,
    EmptyContent,
    ContentTooLong,
    InvalidHotkey,
    DuplicateHotkey,
    PaletteConflict,
    RegistrationFailed,
    NotFound,
    Database,
}

public sealed record SaveResult(SaveError Error, Template? Template = null, Template? ConflictingTemplate = null, int Win32Error = 0)
{
    public bool Success => Error == SaveError.None;
}

public enum CategoryError
{
    None,
    EmptyName,
    NameTooLong,
    DuplicateName,
    Database,
}

public interface ITemplateService
{
    /// <summary>Ключ привязки горячей клавиши быстрого поиска (палитры).</summary>
    static readonly Guid PaletteKey = new("7c0e4b1e-5a1d-4c3e-9f00-000000000001");

    IReadOnlyList<Template> Templates { get; }
    IReadOnlyList<Category> Categories { get; }

    event EventHandler? Reloaded;
    event EventHandler<Template>? TemplateSaved;
    event EventHandler<Guid>? TemplateDeleted;
    event EventHandler? CategoriesChanged;
    event EventHandler? OrderChanged;

    void Load();
    Template? Find(Guid id);

    /// <summary>Шаблон по названию (без учёта регистра) — для {шаблон:Назва}.</summary>
    Template? FindByName(string name);

    /// <summary>Текст для вставки: выбранный по очереди вариант со вставленными шаблонами {шаблон:…}; переменные ещё не подставлены.</summary>
    (string Content, string? Markup) Compose(Template template);
    Category? FindCategory(Guid? id);
    Template? FindHotkeyOwner(HotkeyGesture gesture, Guid? excludeId);
    SaveResult Save(Template template);
    SaveResult SetEnabled(Guid id, bool enabled);
    bool SetFavorite(Guid id, bool favorite);
    bool Delete(Guid id);
    SaveResult Duplicate(Guid id);
    bool MoveToCategory(Guid id, Guid? categoryId);
    bool Reorder(IReadOnlyList<Guid> orderedIds);
    void RecordUsage(Guid id);
    (CategoryError Error, Category? Category) AddCategory(string name);
    CategoryError RenameCategory(Guid id, string name);
    bool DeleteCategory(Guid id, Guid? moveTemplatesTo);
    bool MoveCategory(Guid id, int delta);

    /// <summary>Ставит категорию перед или после <paramref name="targetId"/> (перетаскивание мышью).</summary>
    bool MoveCategoryTo(Guid id, Guid targetId, bool after);
    void SyncHotkeys();
    RebindResult RebindPalette(bool enabled, HotkeyGesture? gesture);
}

/// <summary>
/// Состояние шаблонов в памяти + согласованное сохранение в БД и регистрация горячих клавиш.
/// Порядок при изменении сочетания: проверка → регистрация нового (старое ещё работает) → запись в БД → освобождение старого.
/// Если запись в БД не удалась, возвращается прежняя регистрация.
/// </summary>
public sealed class TemplateService : ITemplateService
{
    private readonly ITemplateRepository _repository;
    private readonly IHotkeyManager _hotkeys;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private List<Template> _templates = [];
    private List<Category> _categories = [];

    public TemplateService(ITemplateRepository repository, IHotkeyManager hotkeys, ISettingsService settings, ILogService log)
    {
        _repository = repository;
        _hotkeys = hotkeys;
        _settings = settings;
        _log = log;
    }

    public IReadOnlyList<Template> Templates => _templates;

    public IReadOnlyList<Category> Categories => _categories;

    public event EventHandler? Reloaded;
    public event EventHandler<Template>? TemplateSaved;
    public event EventHandler<Guid>? TemplateDeleted;
    public event EventHandler? CategoriesChanged;
    public event EventHandler? OrderChanged;

    public void Load()
    {
        _templates = _repository.GetTemplates().ToList();
        _categories = _repository.GetCategories().OrderBy(c => c.SortOrder).ToList();
        SyncHotkeys();
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    public Template? Find(Guid id) => _templates.FirstOrDefault(t => t.Id == id);

    public Template? FindByName(string name)
    {
        var key = name.Trim();
        return _templates.FirstOrDefault(t => string.Equals(t.Name.Trim(), key, StringComparison.CurrentCultureIgnoreCase));
    }

    public (string Content, string? Markup) Compose(Template template) => TemplateComposer.Compose(template, template.UsageCount, FindByName);

    public Category? FindCategory(Guid? id) => id is null ? null : _categories.FirstOrDefault(c => c.Id == id);

    public Template? FindHotkeyOwner(HotkeyGesture gesture, Guid? excludeId) =>
        _templates.FirstOrDefault(t => t.Id != excludeId && t.ActiveHotkey == gesture);

    public void SyncHotkeys()
    {
        var desired = new Dictionary<Guid, HotkeyGesture>();
        foreach (var t in _templates)
        {
            if (t.ActiveHotkey is { } g && !desired.ContainsValue(g)) desired[t.Id] = g;
        }

        var s = _settings.Current;
        if (s.PaletteEnabled && s.PaletteHotkey is { } palette && !desired.ContainsValue(palette))
            desired[ITemplateService.PaletteKey] = palette;

        _hotkeys.SyncAll(desired);
    }

    public RebindResult RebindPalette(bool enabled, HotkeyGesture? gesture)
    {
        var desired = enabled ? gesture : null;
        if (desired is { } g && FindHotkeyOwner(g, null) is not null)
            return RebindResult.Fail(Native.NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED);
        return _hotkeys.Rebind(ITemplateService.PaletteKey, desired);
    }

    public SaveResult Save(Template template)
    {
        var t = template.Clone();
        t.Name = t.Name.Trim();

        // Обычный текст всегда соответствует оформленному; повреждённое или пустое оформление не храним.
        if (t.Markup is not null)
        {
            if (TemplateMarkup.TryParse(t.Markup, out var runs) && TemplateMarkup.Serialize(runs) is { } markup)
            {
                t.Markup = markup;
                t.Content = TemplateMarkup.ToPlain(runs);
            }
            else
            {
                t.Markup = null;
            }
        }

        var validation = Validate(t);
        if (validation is not null) return validation;

        var existing = Find(t.Id);
        var desired = t.ActiveHotkey;
        var conflict = CheckHotkeyConflicts(desired, t.Id);
        if (conflict is not null) return conflict;

        var previous = existing?.ActiveHotkey;
        var rebind = _hotkeys.Rebind(t.Id, desired);
        if (!rebind.Success)
            return new SaveResult(SaveError.RegistrationFailed, Win32Error: rebind.ErrorCode);

        var now = DateTime.UtcNow;
        t.UpdatedAt = now;
        try
        {
            if (existing is null)
            {
                t.CreatedAt = now;
                t.SortOrder = _templates.Count == 0 ? 0 : _templates.Max(x => x.SortOrder) + 1;
                _repository.InsertTemplate(t);
                _templates.Add(t);
            }
            else
            {
                t.UsageCount = existing.UsageCount;
                t.LastUsedAt = existing.LastUsedAt;
                t.CreatedAt = existing.CreatedAt;
                _repository.UpdateTemplate(t);
                _templates[_templates.IndexOf(existing)] = t;
            }
        }
        catch (DataAccessException ex)
        {
            _log.Error("Saving template failed.", ex);
            RestoreBinding(t.Id, previous);
            return new SaveResult(ex is HotkeyConflictException ? SaveError.DuplicateHotkey : SaveError.Database);
        }

        TemplateSaved?.Invoke(this, t);
        return new SaveResult(SaveError.None, t);
    }

    public SaveResult SetEnabled(Guid id, bool enabled)
    {
        var existing = Find(id);
        if (existing is null) return new SaveResult(SaveError.NotFound);
        if (existing.IsEnabled == enabled) return new SaveResult(SaveError.None, existing);

        var updated = existing.Clone();
        updated.IsEnabled = enabled;
        var desired = updated.ActiveHotkey;
        var conflict = CheckHotkeyConflicts(desired, id);
        if (conflict is not null) return conflict;

        var rebind = _hotkeys.Rebind(id, desired);
        if (!rebind.Success) return new SaveResult(SaveError.RegistrationFailed, Win32Error: rebind.ErrorCode);

        updated.UpdatedAt = DateTime.UtcNow;
        try
        {
            _repository.SetTemplateEnabled(id, enabled, updated.UpdatedAt);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Changing template state failed.", ex);
            RestoreBinding(id, existing.ActiveHotkey);
            return new SaveResult(SaveError.Database);
        }

        _templates[_templates.IndexOf(existing)] = updated;
        TemplateSaved?.Invoke(this, updated);
        return new SaveResult(SaveError.None, updated);
    }

    public bool Delete(Guid id)
    {
        var existing = Find(id);
        if (existing is null) return false;
        _hotkeys.Rebind(id, null);
        try
        {
            _repository.DeleteTemplate(id);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Deleting template failed.", ex);
            RestoreBinding(id, existing.ActiveHotkey);
            return false;
        }

        _templates.Remove(existing);
        TemplateDeleted?.Invoke(this, id);
        return true;
    }

    public SaveResult Duplicate(Guid id)
    {
        var source = Find(id);
        if (source is null) return new SaveResult(SaveError.NotFound);

        var now = DateTime.UtcNow;
        var copy = source.Clone();
        copy.Id = Guid.NewGuid();
        var suffix = Localization.Loc.Get("Template_CopySuffix");
        copy.Name = source.Name.Length + suffix.Length <= TemplateLimits.MaxNameLength ? source.Name + suffix : source.Name;
        copy.Hotkey = null; // одно сочетание не может принадлежать двум активным шаблонам
        copy.UsageCount = 0;
        copy.LastUsedAt = null;
        copy.IsFavorite = false;
        copy.CreatedAt = now;
        copy.UpdatedAt = now;

        // Копия встаёт сразу после оригинала.
        var ordered = _templates.OrderBy(t => t.SortOrder).ToList();
        ordered.Insert(ordered.IndexOf(source) + 1, copy);
        var orders = new Dictionary<Guid, int>();
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].SortOrder != i || ordered[i] == copy) orders[ordered[i].Id] = i;
        }

        try
        {
            copy.SortOrder = orders[copy.Id];
            _repository.InsertTemplate(copy);
            orders.Remove(copy.Id);
            if (orders.Count > 0) _repository.SetTemplateSortOrders(orders);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Duplicating template failed.", ex);
            return new SaveResult(SaveError.Database);
        }

        foreach (var t in _templates)
        {
            if (orders.TryGetValue(t.Id, out var o)) t.SortOrder = o;
        }

        _templates.Add(copy);
        TemplateSaved?.Invoke(this, copy);
        OrderChanged?.Invoke(this, EventArgs.Empty);
        return new SaveResult(SaveError.None, copy);
    }

    public bool SetFavorite(Guid id, bool favorite)
    {
        var existing = Find(id);
        if (existing is null || existing.IsFavorite == favorite) return existing is not null;
        try
        {
            _repository.SetTemplateFavorite(id, favorite);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Changing favorite failed.", ex);
            return false;
        }

        var updated = existing.Clone();
        updated.IsFavorite = favorite;
        _templates[_templates.IndexOf(existing)] = updated;
        TemplateSaved?.Invoke(this, updated);
        return true;
    }

    public bool MoveToCategory(Guid id, Guid? categoryId)
    {
        var existing = Find(id);
        if (existing is null || existing.CategoryId == categoryId) return existing is not null;
        var updated = existing.Clone();
        updated.CategoryId = categoryId;
        updated.UpdatedAt = DateTime.UtcNow;
        try
        {
            _repository.SetTemplateCategory(id, categoryId, updated.UpdatedAt);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Moving template failed.", ex);
            return false;
        }

        _templates[_templates.IndexOf(existing)] = updated;
        TemplateSaved?.Invoke(this, updated);
        return true;
    }

    /// <summary>Переставляет указанные шаблоны в заданном порядке, занимая их прежние позиции (остальные не сдвигаются).</summary>
    public bool Reorder(IReadOnlyList<Guid> orderedIds)
    {
        var items = orderedIds.Select(Find).OfType<Template>().ToList();
        if (items.Count < 2) return true;
        var slots = items.Select(t => t.SortOrder).OrderBy(x => x).ToList();

        // Повторяющиеся позиции (после импорта) разводим, чтобы порядок был однозначным.
        for (var i = 1; i < slots.Count; i++)
        {
            if (slots[i] <= slots[i - 1]) slots[i] = slots[i - 1] + 1;
        }

        var changes = new Dictionary<Guid, int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].SortOrder != slots[i]) changes[items[i].Id] = slots[i];
        }

        // Если разведённые позиции налезли на чужие, перенумеровываем весь список.
        var others = _templates.Where(t => !orderedIds.Contains(t.Id)).Select(t => t.SortOrder).ToHashSet();
        if (slots.Any(others.Contains))
            return RenumberAll(orderedIds);

        if (changes.Count == 0) return true;
        try
        {
            _repository.SetTemplateSortOrders(changes);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Reordering failed.", ex);
            return false;
        }

        foreach (var t in _templates)
        {
            if (changes.TryGetValue(t.Id, out var o)) t.SortOrder = o;
        }

        OrderChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool RenumberAll(IReadOnlyList<Guid> orderedIds)
    {
        var all = _templates.OrderBy(t => t.SortOrder).ThenBy(t => t.CreatedAt).ToList();
        var moving = orderedIds.ToHashSet();
        var queue = new Queue<Guid>(orderedIds);
        var result = all.Select(t => moving.Contains(t.Id) ? queue.Dequeue() : t.Id).ToList();
        var changes = new Dictionary<Guid, int>();
        for (var i = 0; i < result.Count; i++) changes[result[i]] = i;
        try
        {
            _repository.SetTemplateSortOrders(changes);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Reordering failed.", ex);
            return false;
        }

        foreach (var t in _templates) t.SortOrder = changes[t.Id];
        OrderChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void RecordUsage(Guid id)
    {
        var existing = Find(id);
        if (existing is null) return;
        var now = DateTime.UtcNow;
        try
        {
            _repository.IncrementUsage(id, now);
        }
        catch (DataAccessException ex)
        {
            _log.Warn("Usage counter update failed: " + ex.Message);
            return;
        }

        var updated = existing.Clone();
        updated.UsageCount++;
        updated.LastUsedAt = now;
        _templates[_templates.IndexOf(existing)] = updated;
        TemplateSaved?.Invoke(this, updated);
    }

    public (CategoryError Error, Category? Category) AddCategory(string name)
    {
        var error = ValidateCategoryName(name, null);
        if (error != CategoryError.None) return (error, null);
        var now = DateTime.UtcNow;
        var category = new Category
        {
            Name = name.Trim(),
            SortOrder = _categories.Count == 0 ? 0 : _categories.Max(c => c.SortOrder) + 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
        try
        {
            _repository.InsertCategory(category);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Adding category failed.", ex);
            return (CategoryError.Database, null);
        }

        _categories.Add(category);
        CategoriesChanged?.Invoke(this, EventArgs.Empty);
        return (CategoryError.None, category);
    }

    public CategoryError RenameCategory(Guid id, string name)
    {
        var existing = FindCategory(id);
        if (existing is null) return CategoryError.Database;
        var error = ValidateCategoryName(name, id);
        if (error != CategoryError.None) return error;
        var updated = existing.Clone();
        updated.Name = name.Trim();
        updated.UpdatedAt = DateTime.UtcNow;
        try
        {
            _repository.UpdateCategory(updated);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Renaming category failed.", ex);
            return CategoryError.Database;
        }

        _categories[_categories.IndexOf(existing)] = updated;
        CategoriesChanged?.Invoke(this, EventArgs.Empty);
        return CategoryError.None;
    }

    public bool DeleteCategory(Guid id, Guid? moveTemplatesTo)
    {
        var existing = FindCategory(id);
        if (existing is null) return false;
        if (moveTemplatesTo == id) moveTemplatesTo = null;
        try
        {
            _repository.DeleteCategory(id, moveTemplatesTo);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Deleting category failed.", ex);
            return false;
        }

        _categories.Remove(existing);
        var now = DateTime.UtcNow;
        for (var i = 0; i < _templates.Count; i++)
        {
            if (_templates[i].CategoryId != id) continue;
            var moved = _templates[i].Clone();
            moved.CategoryId = moveTemplatesTo;
            moved.UpdatedAt = now;
            _templates[i] = moved;
        }

        CategoriesChanged?.Invoke(this, EventArgs.Empty);
        Reloaded?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool MoveCategory(Guid id, int delta)
    {
        var ordered = _categories.OrderBy(c => c.SortOrder).ToList();
        var index = ordered.FindIndex(c => c.Id == id);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= ordered.Count) return false;
        (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
        return SaveCategoryOrder(ordered);
    }

    public bool MoveCategoryTo(Guid id, Guid targetId, bool after)
    {
        if (id == targetId) return false;
        var ordered = _categories.OrderBy(c => c.SortOrder).ToList();
        var moved = ordered.Find(c => c.Id == id);
        if (moved is null || !ordered.Exists(c => c.Id == targetId)) return false;
        ordered.Remove(moved);
        var target = ordered.FindIndex(c => c.Id == targetId);
        ordered.Insert(after ? target + 1 : target, moved);
        return SaveCategoryOrder(ordered);
    }

    private bool SaveCategoryOrder(List<Category> ordered)
    {
        var orders = new Dictionary<Guid, int>();
        for (var i = 0; i < ordered.Count; i++) orders[ordered[i].Id] = i;
        try
        {
            _repository.SetCategorySortOrders(orders);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Reordering categories failed.", ex);
            return false;
        }

        foreach (var c in _categories) c.SortOrder = orders[c.Id];
        _categories = _categories.OrderBy(c => c.SortOrder).ToList();
        CategoriesChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private static SaveResult? Validate(Template t)
    {
        if (t.Name.Length == 0) return new SaveResult(SaveError.EmptyName);
        if (t.Name.Length > TemplateLimits.MaxNameLength) return new SaveResult(SaveError.NameTooLong);
        if (t.Content.Length == 0) return new SaveResult(SaveError.EmptyContent);
        if (t.Content.Length > TemplateLimits.MaxContentLength) return new SaveResult(SaveError.ContentTooLong);
        if (t.Hotkey is { } g && !HotkeyValidator.Validate(g).IsValid) return new SaveResult(SaveError.InvalidHotkey);
        return null;
    }

    private SaveResult? CheckHotkeyConflicts(HotkeyGesture? desired, Guid id)
    {
        if (desired is not { } g) return null;
        if (FindHotkeyOwner(g, id) is { } owner) return new SaveResult(SaveError.DuplicateHotkey, ConflictingTemplate: owner);
        var s = _settings.Current;
        if (s.PaletteEnabled && s.PaletteHotkey == g) return new SaveResult(SaveError.PaletteConflict);
        return null;
    }

    private void RestoreBinding(Guid id, HotkeyGesture? previous)
    {
        var restored = _hotkeys.Rebind(id, previous);
        if (!restored.Success)
            _log.Error($"Previous hotkey could not be restored (error {restored.ErrorCode}).");
    }

    private CategoryError ValidateCategoryName(string name, Guid? selfId)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return CategoryError.EmptyName;
        if (trimmed.Length > TemplateLimits.MaxCategoryNameLength) return CategoryError.NameTooLong;
        if (_categories.Any(c => c.Id != selfId && string.Equals(c.Name, trimmed, StringComparison.CurrentCultureIgnoreCase)))
            return CategoryError.DuplicateName;
        return CategoryError.None;
    }
}
