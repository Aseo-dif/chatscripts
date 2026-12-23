using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ChatScripts.App.Localization;
using ChatScripts.App.Services;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Models;
using ChatScripts.Core.Services;

namespace ChatScripts.App.ViewModels;

public sealed record PaletteItem(Guid Id, string Name, string Preview, string HotkeyText, bool HasHotkey, string CategoryName, bool IsFavorite,
    string Content, string? Markup, string VariantsText)
{
    /// <summary>Цифра для быстрого выбора Ctrl+1…9 (первые девять строк).</summary>
    public string Number { get; init; } = string.Empty;

    public bool HasNumber => Number.Length > 0;

    public string StarGlyph => IsFavorite ? "\uE735" : "\uE734";

    public string FavoriteText => Loc.Get(IsFavorite ? "Menu_Unpin" : "Menu_Pin");
}

/// <summary>
/// Быстрый поиск: окно по горячей клавише, ввод → Enter вставляет шаблон в предыдущее окно.
/// Закреплённые шаблоны — вверху списка, справа — полный текст выбранного.
/// </summary>
public sealed partial class PaletteViewModel : ObservableObject
{
    private const int MaxResults = 200;
    private readonly ITemplateService _templates;
    private readonly ISettingsService _settings;

    public PaletteViewModel(ITemplateService templates, ISettingsService settings)
    {
        _templates = templates;
        _settings = settings;
    }

    public ObservableCollection<PaletteItem> Results { get; } = [];

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private PaletteItem? _selected;
    [ObservableProperty] private bool _hasNoResults;

    public string HintText => Loc.Get("Palette_Hint");

    public const int QuickPickCount = 9;

    partial void OnQueryChanged(string value) => Refresh();

    public void Reset()
    {
        if (Query.Length > 0) Query = string.Empty;
        else Refresh();
    }

    public void Refresh(Guid? keepSelected = null)
    {
        var tokens = TemplateSearch.Tokenize(Query);
        var byPopularity = _settings.Current.SortMode == TemplateSortMode.Popularity;
        var items = _templates.Templates
            .Where(t => t.IsEnabled)
            .Select(t => (Template: t, Category: _templates.FindCategory(t.CategoryId)?.Name))
            .Where(x => TemplateSearch.Matches(x.Template, x.Category, tokens))
            .OrderBy(x => TemplateSearch.Rank(x.Template, tokens))
            .ThenByDescending(x => x.Template.IsFavorite)
            .ThenByDescending(x => byPopularity || tokens.Length > 0 ? x.Template.UsageCount : 0)
            .ThenBy(x => x.Template.SortOrder)
            .Take(MaxResults)
            .Select((x, i) => new PaletteItem(
                x.Template.Id,
                x.Template.Name,
                OneLine(x.Template.Content),
                x.Template.Hotkey?.DisplayText ?? string.Empty,
                x.Template.Hotkey is not null,
                x.Category ?? string.Empty,
                x.Template.IsFavorite,
                x.Template.Content,
                x.Template.Markup,
                VariantsText(x.Template.Content)) { Number = i < QuickPickCount ? (i + 1).ToString() : string.Empty })
            .ToList();

        Results.Clear();
        foreach (var item in items) Results.Add(item);
        Selected = Results.FirstOrDefault(r => r.Id == keepSelected) ?? Results.FirstOrDefault();
        HasNoResults = Results.Count == 0;
    }

    public void MoveSelection(int delta)
    {
        if (Results.Count == 0) return;
        var index = Selected is null ? -1 : Results.IndexOf(Selected);
        index = Math.Clamp(index + delta, 0, Results.Count - 1);
        Selected = Results[index];
    }

    /// <summary>Ctrl+цифра: выбирает строку с этим номером; false — такой строки нет.</summary>
    public bool SelectNumber(int number)
    {
        if (number < 1 || number > Math.Min(QuickPickCount, Results.Count)) return false;
        Selected = Results[number - 1];
        return true;
    }

    public void ToggleFavorite(PaletteItem item)
    {
        if (_templates.SetFavorite(item.Id, !item.IsFavorite)) Refresh(item.Id);
    }

    private static string VariantsText(string content)
    {
        var count = TemplateComposer.CountVariants(content);
        return count > 1 ? Loc.PluralFormat("Item_Variants", count) : string.Empty;
    }

    private static string OneLine(string text)
    {
        var line = string.Join(" ", text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
        return line.Length > 140 ? line[..140] + "…" : line;
    }
}
