using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChatScripts.App.Localization;
using ChatScripts.App.Services;
using ChatScripts.Core.Data;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.ImportExport;
using ChatScripts.Core.Logging;

namespace ChatScripts.App.ViewModels;

public sealed record ResolutionOption(HotkeyConflictResolution Value, string Title)
{
    public override string ToString() => Title;
}

/// <summary>Строка конфликта горячих клавиш в окне импорта.</summary>
public sealed partial class ImportConflictRow : ObservableObject
{
    public ImportConflictRow(ImportPlanItem item)
    {
        Item = item;
        var owner = item.HotkeyOwnerKind switch
        {
            HotkeyOwnerKind.Palette => Loc.Get("Import_OwnerPalette"),
            HotkeyOwnerKind.ImportedTemplate => Loc.Format("Import_OwnerImported", item.HotkeyOwner?.Name),
            _ => Loc.Format("Import_OwnerExisting", item.HotkeyOwner?.Name),
        };
        Description = Loc.Format("Import_ConflictDescription", item.Template.Hotkey?.DisplayText, owner);

        var options = new List<ResolutionOption>
        {
            new(HotkeyConflictResolution.ImportWithoutHotkey, Loc.Get("Import_ResolveWithout")),
            new(HotkeyConflictResolution.AssignOther, Loc.Get("Import_ResolveAssign")),
        };
        if (item.CanReplaceExisting)
            options.Add(new(HotkeyConflictResolution.ReplaceExisting, Loc.Format("Import_ResolveReplace", item.HotkeyOwner?.Name)));
        options.Add(new(HotkeyConflictResolution.Skip, Loc.Get("Import_ResolveSkip")));
        Options = options;
        _selected = options.First(o => o.Value == item.Resolution);
    }

    public ImportPlanItem Item { get; }
    public string Name => Item.Template.Name;
    public string Description { get; }
    public IReadOnlyList<ResolutionOption> Options { get; }

    [ObservableProperty] private ResolutionOption _selected;
    [ObservableProperty] private string _error = string.Empty;

    public bool IsAssign => Selected.Value == HotkeyConflictResolution.AssignOther;

    public string AssignedText => Item.AssignedHotkey?.DisplayText ?? Loc.Get("Import_AssignPrompt");

    partial void OnSelectedChanged(ResolutionOption value)
    {
        Item.Resolution = value.Value;
        Error = string.Empty;
        OnPropertyChanged(nameof(IsAssign));
    }

    public void SetAssigned(HotkeyGesture gesture)
    {
        Item.AssignedHotkey = gesture;
        var validation = HotkeyValidator.Validate(gesture);
        Error = validation.IsValid ? string.Empty : string.Join(" ", validation.Errors.Select(Texts.Issue));
        OnPropertyChanged(nameof(AssignedText));
    }
}

public sealed partial class ImportViewModel : ObservableObject
{
    private readonly ParsedImport _parsed;
    private readonly ImportExportService _service;
    private readonly ITemplateService _templates;
    private readonly ITemplateRepository _repository;
    private readonly IHotkeyManager _hotkeys;
    private readonly IDatabase _database;
    private readonly ISettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly ILogService _log;
    private ImportPlan _plan = null!;
    private IDisposable? _recordingSuspend;

    public ImportViewModel(ParsedImport parsed, string fileName, ImportExportService service, ITemplateService templates,
        ITemplateRepository repository, IHotkeyManager hotkeys, IDatabase database, ISettingsService settings, IDialogService dialogs, ILogService log)
    {
        _parsed = parsed;
        _service = service;
        _templates = templates;
        _repository = repository;
        _hotkeys = hotkeys;
        _database = database;
        _settings = settings;
        _dialogs = dialogs;
        _log = log;
        FileName = fileName;
        InvalidItems = parsed.InvalidItems
            .Select(i => Loc.Format("Import_InvalidRow", i.Index + 1, string.IsNullOrWhiteSpace(i.Template.Name) ? "—" : i.Template.Name, Texts.InvalidReason(i.Invalid!.Value)))
            .ToList();
        RebuildPlan();
    }

    public string FileName { get; }

    public string FileSummary => Loc.PluralFormat("Import_FileSummary", _parsed.ValidItems.Count())
        + (_parsed.Categories.Count > 0 ? " · " + Loc.PluralFormat("Import_FileCategories", _parsed.Categories.Count) : string.Empty);

    public IReadOnlyList<string> InvalidItems { get; }

    public bool HasInvalid => InvalidItems.Count > 0;

    public ObservableCollection<ImportConflictRow> Conflicts { get; } = [];

    public ImportSummary? Summary { get; private set; }

    public event EventHandler<bool>? CloseRequested;

    [ObservableProperty] private bool _replaceAll;
    [ObservableProperty] private IdConflictPolicy _idPolicy = IdConflictPolicy.Replace;
    [ObservableProperty] private int _duplicateIdCount;
    [ObservableProperty] private bool _hasConflicts;
    [ObservableProperty] private string _errorText = string.Empty;
    [ObservableProperty] private ImportConflictRow? _recordingRow;

    public bool HasDuplicateIds => DuplicateIdCount > 0 && !ReplaceAll;

    partial void OnReplaceAllChanged(bool value) => RebuildPlan();
    partial void OnIdPolicyChanged(IdConflictPolicy value) => RebuildPlan();
    partial void OnDuplicateIdCountChanged(int value) => OnPropertyChanged(nameof(HasDuplicateIds));

    private void RebuildPlan()
    {
        var s = _settings.Current;
        _plan = _service.BuildPlan(_parsed, _templates.Templates, _templates.Categories, ReplaceAll, IdPolicy,
            s.PaletteEnabled ? s.PaletteHotkey : null);
        DuplicateIdCount = _plan.DuplicateIdCount;
        OnPropertyChanged(nameof(HasDuplicateIds));
        Conflicts.Clear();
        foreach (var item in _plan.Conflicts)
            Conflicts.Add(new ImportConflictRow(item));
        HasConflicts = Conflicts.Count > 0;
        ErrorText = string.Empty;
    }

    public void BeginRecording(ImportConflictRow row)
    {
        if (RecordingRow is not null) return;
        _recordingSuspend = _hotkeys.Suspend();
        RecordingRow = row;
    }

    public void EndRecording(HotkeyGesture? gesture)
    {
        var row = RecordingRow;
        RecordingRow = null;
        _recordingSuspend?.Dispose();
        _recordingSuspend = null;
        if (row is not null && gesture is { } g) row.SetAssigned(g);
    }

    [RelayCommand]
    private void Apply()
    {
        ErrorText = string.Empty;
        foreach (var row in Conflicts) row.Error = string.Empty;

        var (commit, summary, errors) = _service.Prepare(_plan);
        if (errors.Count > 0 || commit is null)
        {
            foreach (var error in errors)
            {
                var row = Conflicts.FirstOrDefault(r => r.Item == error.Item);
                if (row is null) continue;
                row.Error = error.Issue switch
                {
                    CommitIssue.AssignedHotkeyMissing => Loc.Get("Import_AssignMissing"),
                    CommitIssue.AssignedHotkeyInvalid => Loc.Get("Save_InvalidHotkey"),
                    _ => Loc.Get("Import_AssignTaken"),
                };
            }

            ErrorText = Loc.Get("Import_FixErrors");
            return;
        }

        if (ReplaceAll && !_dialogs.Confirm(Loc.Get("Import_ReplaceAllTitle"),
                Loc.PluralFormat("Import_ReplaceAllMessage", _templates.Templates.Count), Loc.Get("Import_ReplaceAllOk"), danger: true))
            return;

        if (commit.DeleteTemplateIds.Count > 0 && !_dialogs.Confirm(Loc.Get("Import_Title"),
                Loc.PluralFormat("Import_DeleteMessage", commit.DeleteTemplateIds.Count), Loc.Get("Delete_Confirm"), danger: true))
            return;

        // Защита от потери данных: снимок базы перед изменениями.
        _database.TryCreateServiceBackup(BackupKind.PreImport);

        try
        {
            _repository.ApplyImport(commit);
        }
        catch (DataAccessException ex)
        {
            _log.Error("Import failed.", ex);
            ErrorText = Loc.Get("Import_DatabaseFailed");
            return;
        }

        _templates.Load();
        Summary = summary;
        CloseRequested?.Invoke(this, true);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, false);

    public void OnClosed()
    {
        _recordingSuspend?.Dispose();
        _recordingSuspend = null;
    }

    public static string DescribeSummary(ImportSummary s)
    {
        var parts = new List<string> { Loc.PluralFormat("ImportSummary_Added", s.Added) };
        if (s.Replaced > 0) parts.Add(Loc.PluralFormat("ImportSummary_Replaced", s.Replaced));
        if (s.Skipped > 0) parts.Add(Loc.PluralFormat("ImportSummary_Skipped", s.Skipped));
        if (s.Invalid > 0) parts.Add(Loc.PluralFormat("ImportSummary_Invalid", s.Invalid));
        if (s.WithoutHotkey > 0) parts.Add(Loc.PluralFormat("ImportSummary_WithoutHotkey", s.WithoutHotkey));
        if (s.DeletedExisting > 0) parts.Add(Loc.PluralFormat("ImportSummary_Deleted", s.DeletedExisting));
        if (s.CategoriesAdded > 0) parts.Add(Loc.PluralFormat("ImportSummary_Categories", s.CategoriesAdded));
        return string.Join("\n", parts);
    }
}
