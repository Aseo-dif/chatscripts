using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChatScripts.App.Localization;
using ChatScripts.App.Services;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;

namespace ChatScripts.App.ViewModels;

public sealed record CategoryOption(Guid? Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record HotkeyMessage(string Text, MessageLevel Level);

public enum MessageLevel
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>Редактор шаблона: поля, запись сочетания, проверка и сохранение.</summary>
public sealed partial class TemplateEditorViewModel : ObservableObject
{
    private readonly Template _original;
    private readonly ITemplateService _templates;
    private readonly IHotkeyManager _hotkeys;
    private readonly ISettingsService _settings;
    private readonly IDialogService _dialogs;
    private const int MaxRecentEmoji = 24;
    private IDisposable? _recordingSuspend;

    public TemplateEditorViewModel(Template template, bool isNew, ITemplateService templates, IHotkeyManager hotkeys, ISettingsService settings, IDialogService dialogs, ISpellCheckService spelling, ILogService log)
    {
        _original = template.Clone();
        IsNew = isNew;
        _templates = templates;
        _hotkeys = hotkeys;
        _settings = settings;
        _dialogs = dialogs;
        Spelling = spelling;
        Log = log;

        CategoryOptions = [new CategoryOption(null, Loc.Get("Category_None")), .. templates.Categories.Select(c => new CategoryOption(c.Id, c.Name))];
        _name = template.Name;
        _content = template.Content;
        Markup = template.Markup;
        _isEnabled = template.IsEnabled;
        _hotkey = template.Hotkey;
        _selectedCategory = CategoryOptions.FirstOrDefault(c => c.Id == template.CategoryId) ?? CategoryOptions[0];
        UpdateCounter();
        UpdateHotkeyMessages(probe: false);
    }

    public bool IsNew { get; }

    public ILogService Log { get; }

    public ISpellCheckService Spelling { get; }

    /// <summary>Основной язык проверки — для прежнего редактора (у WPF один язык на поле).</summary>
    public string SpellLanguage => _settings.Current.SpellCheckLanguageTags.FirstOrDefault() ?? "uk-UA";

    /// <summary>Названия других шаблонов — для {шаблон:Назва}.</summary>
    public IReadOnlyList<string> OtherTemplateNames =>
        _templates.Templates
            .Where(t => t.Id != _original.Id && t.Name.Trim().Length is > 0 and <= 200 && t.Name.IndexOfAny(['{', '}', '\r', '\n']) < 0)
            .OrderBy(t => t.Name, StringComparer.CurrentCulture)
            .Select(t => t.Name.Trim())
            .ToList();

    public string WindowTitle => Loc.Get(IsNew ? "Editor_NewTitle" : "Editor_EditTitle");

    public IReadOnlyList<CategoryOption> CategoryOptions { get; }

    public ObservableCollection<HotkeyMessage> HotkeyMessages { get; } = [];

    public Template? SavedTemplate { get; private set; }

    /// <summary>Закрыть окно с результатом (true — сохранено).</summary>
    public event EventHandler<bool>? CloseRequested;

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _content;
    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private CategoryOption _selectedCategory;
    [ObservableProperty] private HotkeyGesture? _hotkey;
    [ObservableProperty] private string _counterText = string.Empty;
    [ObservableProperty] private string _errorText = string.Empty;
    [ObservableProperty] private bool _isRecording;

    public string HotkeyText => Hotkey?.DisplayText ?? Loc.Get("Editor_HotkeyNone");

    public bool HasHotkey => Hotkey is not null;

    /// <summary>Оформление текста (TemplateMarkup) или null, если его нет.</summary>
    public string? Markup { get; private set; }

    /// <summary>Недавно выбранные эмодзи — первыми в окне выбора.</summary>
    public IReadOnlyList<string> RecentEmoji =>
        _settings.Current.RecentEmoji.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public bool IsDirty =>
        Name != _original.Name
        || Content != _original.Content
        || Markup != _original.Markup
        || IsEnabled != _original.IsEnabled
        || Hotkey != _original.Hotkey
        || SelectedCategory.Id != _original.CategoryId;

    partial void OnContentChanged(string value) => UpdateCounter();

    /// <summary>Текст из редактора: обычный и (если есть) с оформлением.</summary>
    public void SetText(string plain, string? markup)
    {
        Markup = markup;
        Content = plain;
    }

    public void RememberEmoji(string emoji)
    {
        var recent = RecentEmoji.Where(e => e != emoji).Prepend(emoji).Take(MaxRecentEmoji);
        _settings.Update(s => s.RecentEmoji = string.Join(' ', recent));
    }

    /// <summary>Спрашивает название поля для {?Назва}; null — отменено.</summary>
    public string? AskPromptLabel()
    {
        var label = _dialogs.Prompt(Loc.Get("Var_PromptTitle"), Loc.Get("Var_PromptLabel"), Loc.Get("Var_PromptDefault"), text =>
        {
            var t = text.Trim();
            if (t.Length == 0) return Loc.Get("Var_PromptEmpty");
            if (t.Length > TemplateRenderer.MaxPromptLabelLength || t.IndexOfAny(['{', '}', '\r', '\n']) >= 0) return Loc.Get("Var_PromptInvalid");
            return null;
        });
        return label?.Trim();
    }

    partial void OnHotkeyChanged(HotkeyGesture? value)
    {
        OnPropertyChanged(nameof(HotkeyText));
        OnPropertyChanged(nameof(HasHotkey));
        UpdateHotkeyMessages(probe: true);
    }

    partial void OnIsEnabledChanged(bool value) => UpdateHotkeyMessages(probe: false);

    /// <summary>Во время записи все горячие клавиши приложения сняты с регистрации, чтобы нажатие не вызвало вставку.</summary>
    public void BeginRecording()
    {
        if (IsRecording) return;
        _recordingSuspend = _hotkeys.Suspend();
        IsRecording = true;
    }

    public void EndRecording(HotkeyGesture? recorded)
    {
        if (!IsRecording) return;
        IsRecording = false;
        _recordingSuspend?.Dispose();
        _recordingSuspend = null;
        if (recorded is { } g) Hotkey = g;
    }

    [RelayCommand]
    private void ClearHotkey() => Hotkey = null;

    [RelayCommand]
    private void Save()
    {
        ErrorText = string.Empty;
        if (Hotkey is { } g)
        {
            var validation = HotkeyValidator.Validate(g);
            if (validation.RequiresConfirmation && Hotkey != _original.Hotkey
                && !_dialogs.Confirm(Loc.Get("Editor_ConfirmKeyTitle"), Loc.Format("Editor_ConfirmKeyMessage", g.DisplayText), Loc.Get("Editor_ConfirmKeyOk"), danger: true))
                return;
        }

        var template = _original.Clone();
        template.Name = Name;
        template.Content = Content;
        template.Markup = Markup;
        template.IsEnabled = IsEnabled;
        template.Hotkey = Hotkey;
        template.CategoryId = SelectedCategory.Id;

        var result = _templates.Save(template);
        if (!result.Success)
        {
            ErrorText = Texts.SaveError(result);
            if (result.Error == SaveError.RegistrationFailed && _original.ActiveHotkey is { } old && old != template.ActiveHotkey)
                ErrorText += " " + Loc.Format("Editor_OldHotkeyKept", old.DisplayText);
            return;
        }

        SavedTemplate = result.Template;
        CloseRequested?.Invoke(this, true);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, false);

    /// <summary>Вызывается окном при закрытии: true — можно закрывать.</summary>
    public bool ConfirmDiscard()
    {
        if (SavedTemplate is not null || !IsDirty) return true;
        return _dialogs.Confirm(Loc.Get("Editor_DiscardTitle"), Loc.Get("Editor_DiscardMessage"), Loc.Get("Editor_DiscardOk"), danger: true);
    }

    public void OnClosed()
    {
        _recordingSuspend?.Dispose();
        _recordingSuspend = null;
    }

    private void UpdateCounter()
    {
        var text = Content ?? string.Empty;
        var chars = new StringInfo(text).LengthInTextElements;
        var lines = text.Length == 0 ? 0 : text.Split('\n').Length;
        CounterText = Loc.PluralFormat("Editor_Chars", chars) + " · " + Loc.PluralFormat("Editor_Lines", lines);
    }

    private void UpdateHotkeyMessages(bool probe)
    {
        HotkeyMessages.Clear();
        if (Hotkey is not { } g)
        {
            HotkeyMessages.Add(new HotkeyMessage(Loc.Get("Editor_NoHotkeyHint"), MessageLevel.Info));
            return;
        }

        var validation = HotkeyValidator.Validate(g);
        foreach (var issue in validation.Issues)
            HotkeyMessages.Add(new HotkeyMessage(Texts.Issue(issue), issue.IsError ? MessageLevel.Error : MessageLevel.Warning));
        if (!validation.IsValid) return;

        if (_templates.FindHotkeyOwner(g, _original.Id) is { } owner)
        {
            HotkeyMessages.Add(new HotkeyMessage(Loc.Format(IsEnabled ? "Save_DuplicateHotkey" : "Editor_DuplicateWhenEnabled", owner.Name),
                IsEnabled ? MessageLevel.Error : MessageLevel.Warning));
            return;
        }

        var s = _settings.Current;
        if (s.PaletteEnabled && s.PaletteHotkey == g)
        {
            HotkeyMessages.Add(new HotkeyMessage(Loc.Get("Save_PaletteConflict"), MessageLevel.Error));
            return;
        }

        if (!probe && Hotkey == _original.Hotkey) return;

        // Реальная пробная регистрация в Windows — единственный честный способ узнать, свободно ли сочетание.
        var (result, _, error) = _hotkeys.Probe(g, _original.Id);
        HotkeyMessages.Add(result switch
        {
            ProbeResult.Available => new HotkeyMessage(Loc.Get("Editor_HotkeyAvailable"), MessageLevel.Success),
            ProbeResult.TakenByThisApp => new HotkeyMessage(Loc.Get("Save_DuplicateHotkeyUnknown"), MessageLevel.Error),
            _ => new HotkeyMessage(Texts.RegistrationError(error), MessageLevel.Error),
        });
    }
}
