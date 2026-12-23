using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChatScripts.Core.Data;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Models;

namespace ChatScripts.Core.ImportExport;

public enum ImportFormatError
{
    FileEmpty,
    TooLarge,
    NotJson,
    NotChatScriptsFile,
    UnsupportedVersion,
    MissingTemplates,
}

public sealed class ImportFormatException : Exception
{
    public ImportFormatException(ImportFormatError error, string? detail = null, Exception? inner = null)
        : base($"{error}: {detail}", inner)
    {
        Error = error;
        Detail = detail;
    }

    public ImportFormatError Error { get; }
    public string? Detail { get; }
}

/// <summary>Что делать с шаблонами, чей идентификатор уже есть в базе.</summary>
public enum IdConflictPolicy
{
    Replace,
    Skip,
    ImportAsCopy,
}

/// <summary>Решение по шаблону, чья горячая клавиша уже занята.</summary>
public enum HotkeyConflictResolution
{
    ImportWithoutHotkey,
    Skip,
    ReplaceExisting,
    AssignOther,
}

public enum ImportItemNote
{
    IdGenerated,
    HotkeyInvalidDropped,
    CategoryMissing,
    FormattingDropped,
}

public enum ImportInvalidReason
{
    NotAnObject,
    EmptyName,
    NameTooLong,
    MissingContent,
    EmptyContent,
    ContentTooLong,
    DuplicateId,
}

public sealed class ParsedImportItem
{
    public required Template Template { get; init; }
    public ImportInvalidReason? Invalid { get; init; }
    public List<ImportItemNote> Notes { get; } = [];
    public int Index { get; init; }
}

public sealed class ParsedImport
{
    public int FormatVersion { get; init; }
    public List<Category> Categories { get; } = [];
    public List<ParsedImportItem> Items { get; } = [];
    public IEnumerable<ParsedImportItem> ValidItems => Items.Where(i => i.Invalid is null);
    public IEnumerable<ParsedImportItem> InvalidItems => Items.Where(i => i.Invalid is not null);
}

public enum HotkeyOwnerKind
{
    ExistingTemplate,
    ImportedTemplate,
    Palette,
}

public sealed class ImportPlanItem
{
    public required ParsedImportItem Source { get; init; }

    /// <summary>Шаблон в том виде, в котором он попадёт в базу (id и категория уже сопоставлены).</summary>
    public required Template Template { get; init; }

    public Template? ExistingWithSameId { get; init; }
    public bool SkippedAsDuplicateId { get; init; }
    public bool IsCopy { get; init; }

    public bool HasHotkeyConflict => HotkeyOwnerKind is not null;
    public HotkeyOwnerKind? HotkeyOwnerKind { get; init; }
    public Template? HotkeyOwner { get; init; }

    public HotkeyConflictResolution Resolution { get; set; } = HotkeyConflictResolution.ImportWithoutHotkey;
    public HotkeyGesture? AssignedHotkey { get; set; }

    public bool CanReplaceExisting => HotkeyOwnerKind == ImportExport.HotkeyOwnerKind.ExistingTemplate;
}

public sealed class ImportPlan
{
    public required ParsedImport Parsed { get; init; }
    public required bool ReplaceAll { get; init; }
    public required IdConflictPolicy IdPolicy { get; init; }
    public required IReadOnlyList<ImportPlanItem> Items { get; init; }
    public required IReadOnlyList<Category> NewCategories { get; init; }
    public required IReadOnlyList<Template> ExistingTemplates { get; init; }
    public HotkeyGesture? ReservedPaletteHotkey { get; init; }

    public IEnumerable<ImportPlanItem> Conflicts => Items.Where(i => i.HasHotkeyConflict && !i.SkippedAsDuplicateId);
    public int DuplicateIdCount => Items.Count(i => i.ExistingWithSameId is not null);
}

public enum CommitIssue
{
    AssignedHotkeyMissing,
    AssignedHotkeyInvalid,
    AssignedHotkeyTaken,
}

public sealed record ImportCommitError(ImportPlanItem Item, CommitIssue Issue);

public sealed class ImportSummary
{
    public int Added { get; init; }
    public int Replaced { get; init; }
    public int Skipped { get; init; }
    public int Invalid { get; init; }
    public int WithoutHotkey { get; init; }
    public int DeletedExisting { get; init; }
    public int CategoriesAdded { get; init; }
}

/// <summary>Экспорт в JSON (UTF-8) и импорт с проверкой структуры, версии, полей и конфликтов.</summary>
public sealed class ImportExportService
{
    public const string FormatName = "ChatScripts.Templates";
    public const int FormatVersion = 1;
    public const long MaxFileBytes = 64L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // ---------- Экспорт ----------

    public string Export(IReadOnlyList<Template> templates, IReadOnlyList<Category> categories, string appVersion)
    {
        var doc = new ExportDocument
        {
            Format = FormatName,
            FormatVersion = FormatVersion,
            AppVersion = appVersion,
            ExportedAt = DateTime.UtcNow,
            Categories = categories.OrderBy(c => c.SortOrder).Select(c => new ExportCategory { Id = c.Id, Name = c.Name, SortOrder = c.SortOrder }).ToList(),
            Templates = templates.OrderBy(t => t.SortOrder).Select(t => new ExportTemplate
            {
                Id = t.Id,
                Name = t.Name,
                Content = t.Content,
                Markup = t.Markup,
                Hotkey = t.Hotkey is { } g ? new ExportHotkey { Modifiers = (int)g.Modifiers, VirtualKey = g.VirtualKey, Display = g.DisplayText } : null,
                CategoryId = t.CategoryId,
                IsEnabled = t.IsEnabled,
                IsFavorite = t.IsFavorite,
                SortOrder = t.SortOrder,
                UsageCount = t.UsageCount,
                CreatedAt = t.CreatedAt,
                UpdatedAt = t.UpdatedAt,
            }).ToList(),
        };
        return JsonSerializer.Serialize(doc, JsonOptions);
    }

    public void ExportToFile(string path, IReadOnlyList<Template> templates, IReadOnlyList<Category> categories, string appVersion)
    {
        var json = Export(templates, categories, appVersion);
        var temp = path + ".tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, path, overwrite: true);
    }

    // ---------- Импорт: разбор ----------

    public ParsedImport ParseFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length == 0) throw new ImportFormatException(ImportFormatError.FileEmpty);
        if (info.Length > MaxFileBytes) throw new ImportFormatException(ImportFormatError.TooLarge);
        return Parse(File.ReadAllText(path, Encoding.UTF8));
    }

    public ParsedImport Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new ImportFormatException(ImportFormatError.FileEmpty);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 32 });
        }
        catch (JsonException ex)
        {
            throw new ImportFormatException(ImportFormatError.NotJson, ex.Message, ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format)
                || format.ValueKind != JsonValueKind.String
                || format.GetString() != FormatName)
                throw new ImportFormatException(ImportFormatError.NotChatScriptsFile);

            if (!root.TryGetProperty("formatVersion", out var versionEl) || !versionEl.TryGetInt32(out var version) || version < 1)
                throw new ImportFormatException(ImportFormatError.NotChatScriptsFile, "formatVersion");
            if (version > FormatVersion)
                throw new ImportFormatException(ImportFormatError.UnsupportedVersion, version.ToString(CultureInfo.InvariantCulture));

            if (!root.TryGetProperty("templates", out var templatesEl) || templatesEl.ValueKind != JsonValueKind.Array)
                throw new ImportFormatException(ImportFormatError.MissingTemplates);

            var result = new ParsedImport { FormatVersion = version };

            if (root.TryGetProperty("categories", out var categoriesEl) && categoriesEl.ValueKind == JsonValueKind.Array)
            {
                var seen = new HashSet<Guid>();
                var order = 0;
                foreach (var el in categoriesEl.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object) continue;
                    var name = GetString(el, "name")?.Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    if (name.Length > TemplateLimits.MaxCategoryNameLength) name = name[..TemplateLimits.MaxCategoryNameLength];
                    var id = GetGuid(el, "id") ?? Guid.NewGuid();
                    if (!seen.Add(id)) continue;
                    result.Categories.Add(new Category { Id = id, Name = name, SortOrder = GetInt(el, "sortOrder") ?? order });
                    order++;
                }
            }

            var seenIds = new HashSet<Guid>();
            var index = 0;
            foreach (var el in templatesEl.EnumerateArray())
                result.Items.Add(ParseTemplate(el, index++, seenIds));

            return result;
        }
    }

    private static ParsedImportItem ParseTemplate(JsonElement el, int index, HashSet<Guid> seenIds)
    {
        if (el.ValueKind != JsonValueKind.Object)
            return new ParsedImportItem { Template = new Template(), Index = index, Invalid = ImportInvalidReason.NotAnObject };

        var notes = new List<ImportItemNote>();
        var id = GetGuid(el, "id");
        if (id is null)
        {
            id = Guid.NewGuid();
            notes.Add(ImportItemNote.IdGenerated);
        }

        var name = GetString(el, "name")?.Trim() ?? string.Empty;
        var hasContent = el.TryGetProperty("content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String;
        var content = hasContent ? contentEl.GetString() ?? string.Empty : string.Empty;

        // Оформление необязательно: файлы без него (и от старых версий) импортируются обычным текстом.
        string? markup = null;
        if (GetString(el, "markup") is { } rawMarkup)
        {
            if (TemplateMarkup.TryParse(rawMarkup, out var runs) && TemplateMarkup.Serialize(runs) is { } normalized)
            {
                markup = normalized;
                content = TemplateMarkup.ToPlain(runs);
                hasContent = true;
            }
            else if (!TemplateMarkup.TryParse(rawMarkup, out _))
            {
                notes.Add(ImportItemNote.FormattingDropped);
            }
        }

        HotkeyGesture? hotkey = null;
        if (el.TryGetProperty("hotkey", out var hk) && hk.ValueKind == JsonValueKind.Object)
        {
            var mods = GetInt(hk, "modifiers");
            var vk = GetInt(hk, "virtualKey");
            var gesture = mods is not null && vk is not null ? HotkeyGesture.FromStorage(mods.Value, vk.Value) : null;
            if (gesture is { } g && HotkeyValidator.Validate(g).IsValid)
                hotkey = g;
            else
                notes.Add(ImportItemNote.HotkeyInvalidDropped);
        }
        else if (el.TryGetProperty("hotkey", out var hkOther) && hkOther.ValueKind is not JsonValueKind.Null)
        {
            notes.Add(ImportItemNote.HotkeyInvalidDropped);
        }

        // Существование категории проверяет план импорта: она может быть в файле или уже в базе.
        var categoryId = GetGuid(el, "categoryId");

        var now = DateTime.UtcNow;
        var template = new Template
        {
            Id = id.Value,
            Name = name,
            Content = content,
            Markup = markup,
            Hotkey = hotkey,
            CategoryId = categoryId,
            IsEnabled = GetBool(el, "isEnabled") ?? true,
            IsFavorite = GetBool(el, "isFavorite") ?? false,
            SortOrder = GetInt(el, "sortOrder") ?? index,
            UsageCount = Math.Max(0, GetLong(el, "usageCount") ?? 0),
            CreatedAt = GetDate(el, "createdAt") ?? now,
            UpdatedAt = GetDate(el, "updatedAt") ?? now,
        };

        ImportInvalidReason? invalid = null;
        if (name.Length == 0) invalid = ImportInvalidReason.EmptyName;
        else if (name.Length > TemplateLimits.MaxNameLength) invalid = ImportInvalidReason.NameTooLong;
        else if (!hasContent) invalid = ImportInvalidReason.MissingContent;
        else if (content.Length == 0) invalid = ImportInvalidReason.EmptyContent;
        else if (content.Length > TemplateLimits.MaxContentLength) invalid = ImportInvalidReason.ContentTooLong;
        else if (!seenIds.Add(id.Value)) invalid = ImportInvalidReason.DuplicateId;

        var item = new ParsedImportItem { Template = template, Index = index, Invalid = invalid };
        item.Notes.AddRange(notes);
        return item;
    }

    // ---------- Импорт: план ----------

    public ImportPlan BuildPlan(
        ParsedImport parsed,
        IReadOnlyList<Template> existingTemplates,
        IReadOnlyList<Category> existingCategories,
        bool replaceAll,
        IdConflictPolicy idPolicy,
        HotkeyGesture? reservedPaletteHotkey)
    {
        var existing = replaceAll ? [] : existingTemplates;
        var existingById = existing.ToDictionary(t => t.Id);
        var cats = replaceAll ? [] : existingCategories;

        // Сопоставление категорий: по id, затем по имени, иначе новая категория.
        var categoryMap = new Dictionary<Guid, Guid>();
        var newCategories = new List<Category>();
        var nextCategoryOrder = cats.Count == 0 ? 0 : cats.Max(c => c.SortOrder) + 1;
        foreach (var c in parsed.Categories)
        {
            var byId = cats.FirstOrDefault(x => x.Id == c.Id);
            var byName = cats.FirstOrDefault(x => string.Equals(x.Name, c.Name, StringComparison.CurrentCultureIgnoreCase))
                         ?? newCategories.FirstOrDefault(x => string.Equals(x.Name, c.Name, StringComparison.CurrentCultureIgnoreCase));
            if (byId is not null) categoryMap[c.Id] = byId.Id;
            else if (byName is not null) categoryMap[c.Id] = byName.Id;
            else
            {
                var now = DateTime.UtcNow;
                var created = new Category { Id = c.Id, Name = c.Name, SortOrder = replaceAll ? c.SortOrder : nextCategoryOrder++, CreatedAt = now, UpdatedAt = now };
                newCategories.Add(created);
                categoryMap[c.Id] = created.Id;
            }
        }

        var existingCategoryIds = cats.Select(c => c.Id).ToHashSet();

        // Шаблоны, которые будут заменены импортом (тот же id), перестают занимать свои сочетания.
        var replacedIds = idPolicy == IdConflictPolicy.Replace
            ? parsed.ValidItems.Where(i => existingById.ContainsKey(i.Template.Id)).Select(i => i.Template.Id).ToHashSet()
            : [];

        var occupied = new Dictionary<HotkeyGesture, (HotkeyOwnerKind Kind, Template? Owner)>();
        foreach (var t in existing)
        {
            if (replacedIds.Contains(t.Id)) continue;
            if (t.ActiveHotkey is { } g) occupied.TryAdd(g, (HotkeyOwnerKind.ExistingTemplate, t));
        }

        if (reservedPaletteHotkey is { } palette)
            occupied.TryAdd(palette, (HotkeyOwnerKind.Palette, null));

        var nextSort = replaceAll || existing.Count == 0 ? 0 : existing.Max(t => t.SortOrder) + 1;
        var items = new List<ImportPlanItem>();
        foreach (var source in parsed.ValidItems.OrderBy(i => replaceAll ? i.Template.SortOrder : i.Index))
        {
            existingById.TryGetValue(source.Template.Id, out var sameId);
            var template = source.Template.Clone();
            var isCopy = false;

            if (sameId is not null && idPolicy == IdConflictPolicy.Skip)
            {
                items.Add(new ImportPlanItem { Source = source, Template = template, ExistingWithSameId = sameId, SkippedAsDuplicateId = true });
                continue;
            }

            if (sameId is not null && idPolicy == IdConflictPolicy.ImportAsCopy)
            {
                template.Id = Guid.NewGuid();
                isCopy = true;
            }

            if (template.CategoryId is { } cid)
            {
                if (categoryMap.TryGetValue(cid, out var mapped)) template.CategoryId = mapped;
                else if (!existingCategoryIds.Contains(cid))
                {
                    template.CategoryId = null;
                    if (!source.Notes.Contains(ImportItemNote.CategoryMissing)) source.Notes.Add(ImportItemNote.CategoryMissing);
                }
            }

            if (sameId is not null && !isCopy)
            {
                // Замена сохраняет позицию и статистику существующего шаблона.
                template.SortOrder = sameId.SortOrder;
                template.UsageCount = Math.Max(template.UsageCount, sameId.UsageCount);
                template.CreatedAt = sameId.CreatedAt;
            }
            else
            {
                template.SortOrder = nextSort++;
            }

            template.UpdatedAt = DateTime.UtcNow;

            HotkeyOwnerKind? ownerKind = null;
            Template? owner = null;
            if (template.ActiveHotkey is { } hk)
            {
                if (occupied.TryGetValue(hk, out var occ))
                {
                    ownerKind = occ.Kind;
                    owner = occ.Owner;
                }
                else
                {
                    occupied[hk] = (HotkeyOwnerKind.ImportedTemplate, template);
                }
            }

            items.Add(new ImportPlanItem
            {
                Source = source,
                Template = template,
                ExistingWithSameId = sameId,
                IsCopy = isCopy,
                HotkeyOwnerKind = ownerKind,
                HotkeyOwner = owner,
            });
        }

        return new ImportPlan
        {
            Parsed = parsed,
            ReplaceAll = replaceAll,
            IdPolicy = idPolicy,
            Items = items,
            NewCategories = newCategories,
            ExistingTemplates = existing,
            ReservedPaletteHotkey = reservedPaletteHotkey,
        };
    }

    // ---------- Импорт: применение ----------

    /// <summary>Проверяет решения пользователя и формирует набор изменений. При ошибках возвращает их список и null.</summary>
    public (ImportCommit? Commit, ImportSummary? Summary, IReadOnlyList<ImportCommitError> Errors) Prepare(ImportPlan plan)
    {
        var errors = new List<ImportCommitError>();
        var deleteIds = new HashSet<Guid>();
        var inserts = new List<Template>();
        var updates = new List<Template>();
        int skipped = 0, withoutHotkey = 0;

        foreach (var item in plan.Conflicts)
        {
            if (item.Resolution == HotkeyConflictResolution.ReplaceExisting && item.CanReplaceExisting && item.HotkeyOwner is { } owner)
                deleteIds.Add(owner.Id);
        }

        // Итоговая карта занятых сочетаний: оставшиеся существующие + палитра + принятые импортируемые.
        var updatedIds = plan.Items.Where(i => !i.SkippedAsDuplicateId && i.ExistingWithSameId is not null && !i.IsCopy).Select(i => i.Template.Id).ToHashSet();
        var taken = new HashSet<HotkeyGesture>();
        foreach (var t in plan.ExistingTemplates)
        {
            if (deleteIds.Contains(t.Id) || updatedIds.Contains(t.Id)) continue;
            if (t.ActiveHotkey is { } g) taken.Add(g);
        }

        if (plan.ReservedPaletteHotkey is { } palette) taken.Add(palette);

        // Сочетания импортируемых шаблонов без конфликта уже закреплены за ними планом:
        // «назначить другое» не может их молча отобрать.
        foreach (var item in plan.Items)
        {
            if (!item.SkippedAsDuplicateId && !item.HasHotkeyConflict && item.Template.ActiveHotkey is { } reserved)
                taken.Add(reserved);
        }

        // «Пропустить» для шаблона с уже существующим id оставляет в базе прежнюю версию вместе с её сочетанием.
        var keptIds = plan.Conflicts
            .Where(i => i.Resolution == HotkeyConflictResolution.Skip && i.ExistingWithSameId is not null && !i.IsCopy)
            .Select(i => i.Template.Id).ToHashSet();
        var keptHotkeys = plan.ExistingTemplates.Where(t => keptIds.Contains(t.Id)).Select(t => t.ActiveHotkey).OfType<HotkeyGesture>().ToHashSet();
        taken.UnionWith(keptHotkeys);

        foreach (var item in plan.Items)
        {
            if (item.SkippedAsDuplicateId)
            {
                skipped++;
                continue;
            }

            if (item.ExistingWithSameId is not null && !item.IsCopy && deleteIds.Contains(item.Template.Id))
            {
                // Шаблон одновременно заменяется по id и удаляется как владелец сочетания — оставляем замену.
                deleteIds.Remove(item.Template.Id);
            }

            var template = item.Template.Clone();
            if (item.HasHotkeyConflict)
            {
                switch (item.Resolution)
                {
                    case HotkeyConflictResolution.Skip:
                        skipped++;
                        continue;
                    case HotkeyConflictResolution.ImportWithoutHotkey:
                        template.Hotkey = null;
                        withoutHotkey++;
                        break;
                    case HotkeyConflictResolution.ReplaceExisting when !item.CanReplaceExisting:
                        template.Hotkey = null;
                        withoutHotkey++;
                        break;
                    case HotkeyConflictResolution.AssignOther:
                        if (item.AssignedHotkey is not { } assigned)
                        {
                            errors.Add(new ImportCommitError(item, CommitIssue.AssignedHotkeyMissing));
                            continue;
                        }

                        if (!HotkeyValidator.Validate(assigned).IsValid)
                        {
                            errors.Add(new ImportCommitError(item, CommitIssue.AssignedHotkeyInvalid));
                            continue;
                        }

                        template.Hotkey = assigned;
                        break;
                }
            }

            if (!item.HasHotkeyConflict && template.ActiveHotkey is { } planned && keptHotkeys.Contains(planned))
            {
                // План считал сочетание свободным, но его прежний владелец остаётся — импортируем без клавиши.
                template.Hotkey = null;
                withoutHotkey++;
            }

            if (item.HasHotkeyConflict && template.ActiveHotkey is { } hk && !taken.Add(hk))
            {
                if (item.Resolution == HotkeyConflictResolution.AssignOther)
                {
                    errors.Add(new ImportCommitError(item, CommitIssue.AssignedHotkeyTaken));
                    continue;
                }

                // Сочетание успело занять другое решение пользователя — импортируем без него.
                template.Hotkey = null;
                withoutHotkey++;
            }

            if (item.ExistingWithSameId is not null && !item.IsCopy) updates.Add(template);
            else inserts.Add(template);
        }

        if (errors.Count > 0) return (null, null, errors);

        var commit = new ImportCommit
        {
            ReplaceAll = plan.ReplaceAll,
            DeleteTemplateIds = deleteIds.ToList(),
            InsertCategories = plan.NewCategories,
            InsertTemplates = inserts,
            UpdateTemplates = updates,
        };

        var summary = new ImportSummary
        {
            Added = inserts.Count,
            Replaced = updates.Count,
            Skipped = skipped,
            Invalid = plan.Parsed.InvalidItems.Count(),
            WithoutHotkey = withoutHotkey,
            DeletedExisting = deleteIds.Count,
            CategoriesAdded = plan.NewCategories.Count,
        };

        return (commit, summary, errors);
    }

    // ---------- JSON-помощники ----------

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static Guid? GetGuid(JsonElement el, string name) =>
        GetString(el, name) is { } s && Guid.TryParse(s, out var g) && g != Guid.Empty ? g : null;

    private static int? GetInt(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static long? GetLong(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var i) ? i : null;

    private static bool? GetBool(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    private static DateTime? GetDate(JsonElement el, string name) =>
        GetString(el, name) is { } s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? DateTime.SpecifyKind(d, DateTimeKind.Utc)
            : null;

    private sealed class ExportDocument
    {
        public string Format { get; set; } = FormatName;
        public int FormatVersion { get; set; }
        public string? AppVersion { get; set; }
        public DateTime ExportedAt { get; set; }
        public string Notice { get; set; } = "Файл містить тексти шаблонів у відкритому вигляді.";
        public List<ExportCategory> Categories { get; set; } = [];
        public List<ExportTemplate> Templates { get; set; } = [];
    }

    private sealed class ExportCategory
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int SortOrder { get; set; }
    }

    private sealed class ExportTemplate
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string? Markup { get; set; }
        public ExportHotkey? Hotkey { get; set; }
        public Guid? CategoryId { get; set; }
        public bool IsEnabled { get; set; }
        public bool IsFavorite { get; set; }
        public int SortOrder { get; set; }
        public long UsageCount { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    private sealed class ExportHotkey
    {
        public int Modifiers { get; set; }
        public int VirtualKey { get; set; }
        public string? Display { get; set; }
    }
}
