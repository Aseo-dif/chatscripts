using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChatScripts.App.Localization;
using ChatScripts.App.Services;
using ChatScripts.Core.Formatting;
using ChatScripts.Core.Models;

namespace ChatScripts.App.ViewModels;

public enum ItemStatus
{
    NoHotkey,
    Registered,
    Failed,
    Paused,
    Disabled,
}

public sealed record MoveTarget(string Name, bool IsCurrent, IRelayCommand Command);

/// <summary>Карточка шаблона в списке главного окна.</summary>
public sealed partial class TemplateItemViewModel : ObservableObject
{
    private const int PreviewLines = 2;
    private const int PreviewChars = 220;

    private readonly MainViewModel _owner;
    private bool _suppressToggle;

    public TemplateItemViewModel(MainViewModel owner, Template template)
    {
        _owner = owner;
        Model = template;
        EditCommand = new RelayCommand(() => _owner.EditTemplate(this));
        DeleteCommand = new RelayCommand(() => _owner.DeleteTemplate(this));
        DuplicateCommand = new RelayCommand(() => _owner.DuplicateTemplate(this));
        CopyCommand = new RelayCommand(() => _owner.CopyText(this));
        MoveUpCommand = new RelayCommand(() => _owner.MoveTemplate(this, -1));
        MoveDownCommand = new RelayCommand(() => _owner.MoveTemplate(this, 1));
        RetryCommand = new RelayCommand(() => _owner.RetryRegistration());
        ToggleEnabledCommand = new RelayCommand(() => _owner.SetEnabled(this, !IsEnabled));
        ToggleFavoriteCommand = new RelayCommand(() => _owner.SetFavorite(this, !IsFavorite));
        Refresh(template);
    }

    public Template Model { get; private set; }

    public Guid Id => Model.Id;

    public IRelayCommand EditCommand { get; }
    public IRelayCommand DeleteCommand { get; }
    public IRelayCommand DuplicateCommand { get; }
    public IRelayCommand CopyCommand { get; }
    public IRelayCommand MoveUpCommand { get; }
    public IRelayCommand MoveDownCommand { get; }
    public IRelayCommand RetryCommand { get; }
    public IRelayCommand ToggleEnabledCommand { get; }
    public IRelayCommand ToggleFavoriteCommand { get; }

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _preview = string.Empty;
    [ObservableProperty] private string _hotkeyText = string.Empty;
    [ObservableProperty] private bool _hasHotkey;
    [ObservableProperty] private string _categoryName = string.Empty;
    [ObservableProperty] private string _usageText = string.Empty;
    [ObservableProperty] private ItemStatus _status;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _statusTooltip = string.Empty;
    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private string _variantsText = string.Empty;

    public string StarGlyph => IsFavorite ? "\uE735" : "\uE734";

    public string FavoriteText => Loc.Get(IsFavorite ? "Menu_Unpin" : "Menu_Pin");

    partial void OnIsFavoriteChanged(bool value)
    {
        OnPropertyChanged(nameof(StarGlyph));
        OnPropertyChanged(nameof(FavoriteText));
    }

    public int SortOrder => Model.SortOrder;

    public long UsageCount => Model.UsageCount;

    public string EnableMenuText => Loc.Get(IsEnabled ? "Menu_Disable" : "Menu_Enable");

    /// <summary>Цели для подменю «Перемістити до категорії».</summary>
    public IReadOnlyList<MoveTarget> MoveTargets => _owner.BuildMoveTargets(this);

    partial void OnIsEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(EnableMenuText));
        if (_suppressToggle) return;
        _owner.SetEnabled(this, value);
    }

    public void Refresh(Template template)
    {
        Model = template;
        Name = template.Name;
        Preview = BuildPreview(template.Content);
        HasHotkey = template.Hotkey is not null;
        HotkeyText = template.Hotkey?.DisplayText ?? Loc.Get("Item_NoHotkey");
        CategoryName = _owner.GetCategoryName(template.CategoryId);
        UsageText = template.UsageCount > 0 ? Loc.PluralFormat("Item_Usage", template.UsageCount) : string.Empty;
        IsFavorite = template.IsFavorite;
        var variants = TemplateComposer.CountVariants(template.Content);
        VariantsText = variants > 1 ? Loc.PluralFormat("Item_Variants", variants) : string.Empty;
        _suppressToggle = true;
        IsEnabled = template.IsEnabled;
        _suppressToggle = false;
        OnPropertyChanged(nameof(SortOrder));
        OnPropertyChanged(nameof(UsageCount));
        RefreshStatus();
    }

    public void RefreshStatus()
    {
        var status = _owner.GetBindingStatus(Model);
        Status = status.Status;
        StatusText = status.Status switch
        {
            ItemStatus.Registered => Loc.Get("Status_Registered"),
            ItemStatus.Failed => Loc.Get("Status_Failed"),
            ItemStatus.Paused => Loc.Get("Status_Paused"),
            ItemStatus.Disabled => Loc.Get("Status_Disabled"),
            _ => Loc.Get("Status_NoHotkey"),
        };
        StatusTooltip = status.Status switch
        {
            ItemStatus.Registered => Loc.Get("Status_RegisteredHint"),
            ItemStatus.Failed => Texts.RegistrationError(status.ErrorCode) + " " + Loc.Get("Status_FailedHint"),
            ItemStatus.Paused => Loc.Get("Status_PausedHint"),
            ItemStatus.Disabled => Loc.Get("Status_DisabledHint"),
            _ => Loc.Get("Status_NoHotkeyHint"),
        };
    }

    private static string BuildPreview(string content)
    {
        var lines = content.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Replace('\t', ' ').Trim())
            .Where(l => l.Length > 0)
            .Take(PreviewLines);
        var text = string.Join("\n", lines);
        return text.Length > PreviewChars ? text[..PreviewChars].TrimEnd() + "…" : text;
    }
}

/// <summary>Элемент панели категорий: «Всі», «Без категорії» или пользовательская категория.</summary>
public sealed partial class CategoryItemViewModel : ObservableObject
{
    public enum CategoryKind
    {
        All,
        Uncategorized,
        User,
    }

    public CategoryItemViewModel(MainViewModel owner, CategoryKind kind, Category? category)
    {
        Kind = kind;
        Category = category;
        RenameCommand = new RelayCommand(() => owner.RenameCategory(this), () => IsUser);
        DeleteCommand = new RelayCommand(() => owner.DeleteCategory(this), () => IsUser);
        MoveUpCommand = new RelayCommand(() => owner.MoveCategory(this, -1), () => IsUser && owner.CanMoveCategory(this, -1));
        MoveDownCommand = new RelayCommand(() => owner.MoveCategory(this, 1), () => IsUser && owner.CanMoveCategory(this, 1));
        _name = kind switch
        {
            CategoryKind.All => Loc.Get("Category_All"),
            CategoryKind.Uncategorized => Loc.Get("Category_None"),
            _ => category!.Name,
        };
    }

    public CategoryKind Kind { get; }
    public Category? Category { get; }
    public Guid? Id => Category?.Id;
    public bool IsUser => Kind == CategoryKind.User;

    public string Glyph => Kind switch
    {
        CategoryKind.All => "",
        CategoryKind.Uncategorized => "",
        _ => "",
    };

    public IRelayCommand RenameCommand { get; }
    public IRelayCommand DeleteCommand { get; }
    public IRelayCommand MoveUpCommand { get; }
    public IRelayCommand MoveDownCommand { get; }

    [ObservableProperty] private string _name;
    [ObservableProperty] private int _count;
}
