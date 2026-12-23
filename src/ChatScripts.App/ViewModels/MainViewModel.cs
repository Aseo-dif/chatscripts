using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChatScripts.App.Localization;
using ChatScripts.App.Services;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;
using ChatScripts.Core.Services;

namespace ChatScripts.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ITemplateService _templates;
    private readonly IHotkeyManager _hotkeys;
    private readonly ISettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly INotificationService _notifications;
    private readonly IUpdateService _updates;
    private readonly ISpellCheckService _spelling;
    private readonly ILogService _log;
    private readonly DispatcherTimer _snackbarTimer;
    private readonly ListCollectionView _view;
    private string[] _tokens = [];
    private bool _syncingSettings;

    public MainViewModel(
        ITemplateService templates,
        IHotkeyManager hotkeys,
        ISettingsService settings,
        IDialogService dialogs,
        INotificationService notifications,
        IUpdateService updates,
        ISpellCheckService spelling,
        ILogService log)
    {
        _updates = updates;
        _spelling = spelling;
        updates.StateChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsUpdateReady));
            OnPropertyChanged(nameof(UpdateButtonText));
        };
        _templates = templates;
        _hotkeys = hotkeys;
        _settings = settings;
        _dialogs = dialogs;
        _notifications = notifications;
        _log = log;

        _view = new ListCollectionView(Templates) { Filter = FilterItem };
        _view.IsLiveSorting = true;
        _view.LiveSortingProperties.Add(nameof(TemplateItemViewModel.SortOrder));
        _view.LiveSortingProperties.Add(nameof(TemplateItemViewModel.UsageCount));

        _snackbarTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _snackbarTimer.Tick += (_, _) =>
        {
            _snackbarTimer.Stop();
            IsSnackbarVisible = false;
        };

        SortOptions =
        [
            new SortOption(TemplateSortMode.Manual, Loc.Get("Sort_Manual")),
            new SortOption(TemplateSortMode.Popularity, Loc.Get("Sort_Popularity")),
        ];

        _templates.Reloaded += (_, _) => RebuildAll();
        _templates.TemplateSaved += (_, t) => Upsert(t);
        _templates.TemplateDeleted += (_, id) => Remove(id);
        _templates.CategoriesChanged += (_, _) => RebuildCategories();
        _templates.OrderChanged += (_, _) => _view.Refresh();
        _hotkeys.StatusChanged += (_, _) => RefreshStatuses();
        _settings.Changed += (_, _) => SyncFromSettings();
        _notifications.InAppRequested += (_, n) => ShowSnackbar(n);

        SyncFromSettings();
        RebuildAll();
    }

    public ObservableCollection<TemplateItemViewModel> Templates { get; } = [];

    public ObservableCollection<CategoryItemViewModel> Categories { get; } = [];

    public ICollectionView TemplatesView => _view;

    public IReadOnlyList<SortOption> SortOptions { get; }

    [ObservableProperty] private CategoryItemViewModel? _selectedCategory;
    [ObservableProperty] private TemplateItemViewModel? _selectedTemplate;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _hotkeysEnabled;
    [ObservableProperty] private string _hotkeysStatusText = string.Empty;
    [ObservableProperty] private bool _hasFailedHotkeys;
    [ObservableProperty] private SortOption? _selectedSort;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _hasNoResults;
    [ObservableProperty] private string _listTitle = string.Empty;
    [ObservableProperty] private string _listSubtitle = string.Empty;
    [ObservableProperty] private string _snackbarMessage = string.Empty;
    [ObservableProperty] private NotificationKind _snackbarKind;
    [ObservableProperty] private bool _isSnackbarVisible;

    public bool CanReorder => SelectedSort?.Mode == TemplateSortMode.Manual && _tokens.Length == 0;

    partial void OnSelectedCategoryChanged(CategoryItemViewModel? value) => ApplyFilter();

    partial void OnSearchTextChanged(string value)
    {
        _tokens = TemplateSearch.Tokenize(value);
        OnPropertyChanged(nameof(CanReorder));
        ApplyFilter();
    }

    partial void OnHotkeysEnabledChanged(bool value)
    {
        if (_syncingSettings) return;
        if (!_settings.Update(s => s.HotkeysEnabled = value))
            _notifications.Notify(NotificationKind.Error, Loc.Get("Save_Database"), always: true);
    }

    partial void OnSelectedSortChanged(SortOption? value)
    {
        if (value is null) return;
        ApplySort(value.Mode);
        OnPropertyChanged(nameof(CanReorder));
        if (!_syncingSettings && _settings.Current.SortMode != value.Mode)
            _settings.Update(s => s.SortMode = value.Mode);
    }

    // ---------- Команды ----------

    [RelayCommand]
    private void NewTemplate()
    {
        var categoryId = SelectedCategory is { IsUser: true } c ? c.Id : null;
        var draft = new Template { CategoryId = categoryId, IsEnabled = true };
        var editor = CreateEditor(draft, isNew: true);
        if (_dialogs.ShowTemplateEditor(editor) && editor.SavedTemplate is { } saved)
            SelectedTemplate = Templates.FirstOrDefault(t => t.Id == saved.Id);
    }

    [RelayCommand]
    private void OpenSettings() => _dialogs.ShowSettings();

    [RelayCommand]
    private void OpenGuide() => _dialogs.ShowGuide();

    public bool IsUpdateReady => _updates.State == UpdateState.Ready;

    public string UpdateButtonText => Loc.Format("Update_Button", _updates.ReadyVersion);

    [RelayCommand]
    private void RestartForUpdate() => _updates.RequestRestart();

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private void AddCategory()
    {
        var name = _dialogs.Prompt(Loc.Get("Category_AddTitle"), Loc.Get("Category_NameLabel"), string.Empty,
            text => _templates.AddCategory(text) is var (error, _) && error != CategoryError.None ? Texts.CategoryError(error) : null);
        if (name is null) return;
        SelectedCategory = Categories.FirstOrDefault(c => c.IsUser && string.Equals(c.Name, name.Trim(), StringComparison.CurrentCulture));
    }

    [RelayCommand]
    private void EditSelected()
    {
        if (SelectedTemplate is { } item) EditTemplate(item);
    }

    [RelayCommand]
    private void DeleteSelected()
    {
        if (SelectedTemplate is { } item) DeleteTemplate(item);
    }

    [RelayCommand]
    private void DuplicateSelected()
    {
        if (SelectedTemplate is { } item) DuplicateTemplate(item);
    }

    [RelayCommand]
    private void CopySelected()
    {
        if (SelectedTemplate is { } item) CopyText(item);
    }

    [RelayCommand]
    private void MoveSelectedUp()
    {
        if (SelectedTemplate is { } item) MoveTemplate(item, -1);
    }

    [RelayCommand]
    private void MoveSelectedDown()
    {
        if (SelectedTemplate is { } item) MoveTemplate(item, 1);
    }

    // ---------- Действия с шаблонами ----------

    public void EditTemplate(TemplateItemViewModel item)
    {
        var current = _templates.Find(item.Id);
        if (current is null) return;
        _dialogs.ShowTemplateEditor(CreateEditor(current.Clone(), isNew: false));
    }

    public void DeleteTemplate(TemplateItemViewModel item)
    {
        if (!_dialogs.Confirm(Loc.Get("Delete_Title"), Loc.Format("Delete_Message", item.Name), Loc.Get("Delete_Confirm"), danger: true))
            return;
        if (!_templates.Delete(item.Id))
            _notifications.Notify(NotificationKind.Error, Loc.Get("Save_Database"), always: true);
    }

    public void DuplicateTemplate(TemplateItemViewModel item)
    {
        var result = _templates.Duplicate(item.Id);
        if (!result.Success)
        {
            _notifications.Notify(NotificationKind.Error, Texts.SaveError(result), always: true);
            return;
        }

        SelectedTemplate = Templates.FirstOrDefault(t => t.Id == result.Template!.Id);
        _notifications.Notify(NotificationKind.Info, item.HasHotkey ? Loc.Get("Duplicate_DoneNoHotkey") : Loc.Get("Duplicate_Done"), always: true);
    }

    public void CopyText(TemplateItemViewModel item)
    {
        var content = _templates.Find(item.Id)?.Content;
        if (string.IsNullOrEmpty(content)) return;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(content, copy: true);
                _notifications.Notify(NotificationKind.Info, Loc.Get("Copy_Done"), always: true);
                return;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                Thread.Sleep(30);
            }
        }

        _notifications.Notify(NotificationKind.Error, Loc.Get("Insert_ClipboardBusy"), always: true);
    }

    public void SetEnabled(TemplateItemViewModel item, bool enabled)
    {
        var result = _templates.SetEnabled(item.Id, enabled);
        if (result.Success) return;

        _notifications.Notify(NotificationKind.Error, Texts.SaveError(result), always: true);
        // Возвращаем переключатель после завершения текущего обновления привязки.
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (_templates.Find(item.Id) is { } actual) item.Refresh(actual);
        });
    }

    public void SetFavorite(TemplateItemViewModel item, bool favorite)
    {
        if (!_templates.SetFavorite(item.Id, favorite))
            _notifications.Notify(NotificationKind.Error, Loc.Get("Save_Database"), always: true);
    }

    public void MoveTemplate(TemplateItemViewModel item, int delta)
    {
        if (!CanReorder)
        {
            _notifications.Notify(NotificationKind.Info, Loc.Get("Reorder_NotAvailable"), always: true);
            return;
        }

        var visible = _view.Cast<TemplateItemViewModel>().ToList();
        var index = visible.IndexOf(item);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= visible.Count) return;
        (visible[index], visible[target]) = (visible[target], visible[index]);
        if (!_templates.Reorder(visible.Select(v => v.Id).ToList()))
            _notifications.Notify(NotificationKind.Error, Loc.Get("Save_Database"), always: true);
        SelectedTemplate = item;
    }

    /// <summary>Перетаскивание: ставит <paramref name="dragged"/> перед или после <paramref name="target"/>.</summary>
    public void MoveTemplateTo(TemplateItemViewModel dragged, TemplateItemViewModel target, bool after)
    {
        if (dragged == target || !CanReorder) return;
        var visible = _view.Cast<TemplateItemViewModel>().ToList();
        visible.Remove(dragged);
        var index = visible.IndexOf(target);
        if (index < 0) return;
        visible.Insert(after ? index + 1 : index, dragged);
        if (!_templates.Reorder(visible.Select(v => v.Id).ToList()))
            _notifications.Notify(NotificationKind.Error, Loc.Get("Save_Database"), always: true);
        SelectedTemplate = dragged;
    }

    public void MoveToCategory(TemplateItemViewModel item, Guid? categoryId)
    {
        if (!_templates.MoveToCategory(item.Id, categoryId))
            _notifications.Notify(NotificationKind.Error, Loc.Get("Save_Database"), always: true);
    }

    public IReadOnlyList<MoveTarget> BuildMoveTargets(TemplateItemViewModel item)
    {
        var list = new List<MoveTarget>
        {
            new(Loc.Get("Category_None"), item.Model.CategoryId is null, new RelayCommand(() => MoveToCategory(item, null))),
        };
        foreach (var c in _templates.Categories)
        {
            var id = c.Id;
            list.Add(new MoveTarget(c.Name, item.Model.CategoryId == id, new RelayCommand(() => MoveToCategory(item, id))));
        }

        return list;
    }

    public void RetryRegistration()
    {
        if (!_hotkeys.IsActive)
        {
            _notifications.Notify(NotificationKind.Info, Loc.Get("Retry_Paused"), always: true);
            return;
        }

        var recovered = _hotkeys.RetryFailed();
        _notifications.Notify(NotificationKind.Info,
            recovered > 0 ? Loc.Format("Retry_Recovered", recovered) : Loc.Get("Retry_NothingRecovered"), always: true);
    }

    // ---------- Категории ----------

    public void RenameCategory(CategoryItemViewModel item)
    {
        if (item.Id is not { } id) return;
        _dialogs.Prompt(Loc.Get("Category_RenameTitle"), Loc.Get("Category_NameLabel"), item.Name,
            text => _templates.RenameCategory(id, text) is var error && error != CategoryError.None ? Texts.CategoryError(error) : null);
    }

    public void DeleteCategory(CategoryItemViewModel item)
    {
        if (item.Id is not { } id) return;
        var count = _templates.Templates.Count(t => t.CategoryId == id);
        Guid? moveTo = null;
        if (count == 0)
        {
            if (!_dialogs.Confirm(Loc.Get("CategoryDelete_Title"), Loc.Format("CategoryDelete_EmptyMessage", item.Name), Loc.Get("Delete_Confirm"), danger: true))
                return;
        }
        else
        {
            var targets = _templates.Categories.Where(c => c.Id != id).ToList();
            var (confirmed, target) = _dialogs.ConfirmDeleteCategory(item.Name, count, targets);
            if (!confirmed) return;
            moveTo = target;
        }

        var wasSelected = SelectedCategory == item;
        if (!_templates.DeleteCategory(id, moveTo))
        {
            _notifications.Notify(NotificationKind.Error, Loc.Get("Save_Database"), always: true);
            return;
        }

        if (wasSelected) SelectedCategory = Categories.FirstOrDefault();
    }

    public void MoveCategory(CategoryItemViewModel item, int delta)
    {
        if (item.Id is { } id) _templates.MoveCategory(id, delta);
    }

    /// <summary>«Вгору» у первой и «Вниз» у последней категории недоступны.</summary>
    public bool CanMoveCategory(CategoryItemViewModel item, int delta)
    {
        var users = Categories.Where(c => c.IsUser).ToList();
        var index = users.IndexOf(item);
        return index >= 0 && index + delta >= 0 && index + delta < users.Count;
    }

    public void MoveCategoryTo(CategoryItemViewModel dragged, CategoryItemViewModel target, bool after)
    {
        if (dragged.Id is { } id && target.Id is { } targetId) _templates.MoveCategoryTo(id, targetId, after);
    }

    // ---------- Состояние ----------

    public string GetCategoryName(Guid? id) => _templates.FindCategory(id)?.Name ?? string.Empty;

    public (ItemStatus Status, int ErrorCode) GetBindingStatus(Template template)
    {
        if (template.Hotkey is null) return (ItemStatus.NoHotkey, 0);
        if (!template.IsEnabled) return (ItemStatus.Disabled, 0);
        var status = _hotkeys.GetStatus(template.Id);
        if (status is null) return (ItemStatus.Failed, 0);
        return status.State switch
        {
            BindingState.Registered => (ItemStatus.Registered, 0),
            BindingState.Paused => (ItemStatus.Paused, 0),
            _ => (ItemStatus.Failed, status.ErrorCode),
        };
    }

    private TemplateEditorViewModel CreateEditor(Template template, bool isNew) =>
        new(template, isNew, _templates, _hotkeys, _settings, _dialogs, _spelling, _log);

    private void RebuildAll()
    {
        var selectedId = SelectedTemplate?.Id;
        Templates.Clear();
        foreach (var t in _templates.Templates)
            Templates.Add(new TemplateItemViewModel(this, t));
        RebuildCategories();
        SelectedTemplate = Templates.FirstOrDefault(t => t.Id == selectedId);
        RefreshHeader();
    }

    private void RebuildCategories()
    {
        var selected = SelectedCategory;
        Categories.Clear();
        Categories.Add(new CategoryItemViewModel(this, CategoryItemViewModel.CategoryKind.All, null));
        Categories.Add(new CategoryItemViewModel(this, CategoryItemViewModel.CategoryKind.Uncategorized, null));
        foreach (var c in _templates.Categories)
            Categories.Add(new CategoryItemViewModel(this, CategoryItemViewModel.CategoryKind.User, c));

        SelectedCategory = selected is null
            ? Categories[0]
            : Categories.FirstOrDefault(c => c.Kind == selected.Kind && c.Id == selected.Id) ?? Categories[0];

        foreach (var item in Templates)
            item.CategoryName = GetCategoryName(item.Model.CategoryId);
        UpdateCounts();
        ApplyFilter();
    }

    private void Upsert(Template template)
    {
        var existing = Templates.FirstOrDefault(t => t.Id == template.Id);
        if (existing is null) Templates.Add(new TemplateItemViewModel(this, template));
        else existing.Refresh(template);
        UpdateCounts();
        ApplyFilter();
        RefreshHeader();
    }

    private void Remove(Guid id)
    {
        var existing = Templates.FirstOrDefault(t => t.Id == id);
        if (existing is not null) Templates.Remove(existing);
        UpdateCounts();
        ApplyFilter();
        RefreshHeader();
    }

    private void RefreshStatuses()
    {
        foreach (var item in Templates) item.RefreshStatus();
        RefreshHeader();
    }

    private void RefreshHeader()
    {
        var failed = Templates.Count(t => t.Status == ItemStatus.Failed);
        HasFailedHotkeys = failed > 0;
        if (!_hotkeys.IsActive)
            HotkeysStatusText = Loc.Get("Header_Paused");
        else if (failed > 0)
            HotkeysStatusText = Loc.PluralFormat("Header_Failed", failed);
        else
            HotkeysStatusText = Loc.Get("Header_Active");
    }

    private void SyncFromSettings()
    {
        _syncingSettings = true;
        try
        {
            var s = _settings.Current;
            HotkeysEnabled = s.HotkeysEnabled;
            SelectedSort = SortOptions.First(o => o.Mode == s.SortMode);
        }
        finally
        {
            _syncingSettings = false;
        }

        RefreshHeader();
    }

    private void ApplySort(TemplateSortMode mode)
    {
        using (_view.DeferRefresh())
        {
            _view.SortDescriptions.Clear();
            if (mode == TemplateSortMode.Popularity)
                _view.SortDescriptions.Add(new SortDescription(nameof(TemplateItemViewModel.UsageCount), ListSortDirection.Descending));
            _view.SortDescriptions.Add(new SortDescription(nameof(TemplateItemViewModel.SortOrder), ListSortDirection.Ascending));
        }
    }

    private void UpdateCounts()
    {
        foreach (var c in Categories)
        {
            c.Count = c.Kind switch
            {
                CategoryItemViewModel.CategoryKind.All => Templates.Count,
                CategoryItemViewModel.CategoryKind.Uncategorized => Templates.Count(t => t.Model.CategoryId is null),
                _ => Templates.Count(t => t.Model.CategoryId == c.Id),
            };
        }
    }

    private void ApplyFilter()
    {
        _view.Refresh();
        IsEmpty = Templates.Count == 0;
        HasNoResults = !IsEmpty && _view.IsEmpty;
        ListTitle = SelectedCategory?.Name ?? Loc.Get("Category_All");
        var visible = _view.Cast<object>().Count();
        ListSubtitle = Loc.PluralFormat("List_Count", visible);
    }

    private bool FilterItem(object obj)
    {
        if (obj is not TemplateItemViewModel item) return false;
        var category = SelectedCategory;
        if (category is not null)
        {
            if (category.Kind == CategoryItemViewModel.CategoryKind.Uncategorized && item.Model.CategoryId is not null) return false;
            if (category.Kind == CategoryItemViewModel.CategoryKind.User && item.Model.CategoryId != category.Id) return false;
        }

        return TemplateSearch.Matches(item.Model, item.CategoryName, _tokens);
    }

    private void ShowSnackbar(AppNotification notification)
    {
        SnackbarKind = notification.Kind;
        SnackbarMessage = notification.Message;
        IsSnackbarVisible = true;
        _snackbarTimer.Stop();
        _snackbarTimer.Start();
    }

    [RelayCommand]
    private void HideSnackbar()
    {
        _snackbarTimer.Stop();
        IsSnackbarVisible = false;
    }
}

public sealed record SortOption(TemplateSortMode Mode, string Title)
{
    public override string ToString() => Title;
}
