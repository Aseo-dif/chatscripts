using ChatScripts.App.Services;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;

namespace ChatScripts.Tests;

public class HotkeyManagerTests
{
    private readonly FakeHotkeyService _native = new();
    private readonly HotkeyManager _manager;

    public HotkeyManagerTests()
    {
        _manager = new HotkeyManager(_native, NullLogService.Instance);
        _manager.SetActive(true);
    }

    [Fact]
    public void Failed_rebind_keeps_previous_working_hotkey()
    {
        var key = Guid.NewGuid();
        Assert.True(_manager.Rebind(key, G.F(8)).Success);
        _native.TakenByOthers.Add(G.F(9));

        var result = _manager.Rebind(key, G.F(9));
        Assert.False(result.Success);
        Assert.Contains(G.F(8), _native.Registered.Values);
        Assert.Equal(BindingState.Registered, _manager.GetStatus(key)!.State);
        Assert.Equal(G.F(8), _manager.GetStatus(key)!.Gesture);
    }

    [Fact]
    public void Successful_rebind_releases_old_hotkey()
    {
        var key = Guid.NewGuid();
        _manager.Rebind(key, G.F(8));
        Assert.True(_manager.Rebind(key, G.F(9)).Success);
        Assert.Equal([G.F(9)], _native.Registered.Values);
        _manager.Rebind(key, null);
        Assert.Empty(_native.Registered);
    }

    [Fact]
    public void Pause_and_resume_unregister_and_restore_everything()
    {
        _manager.SyncAll(new Dictionary<Guid, Core.Hotkeys.HotkeyGesture> { [Guid.NewGuid()] = G.F(8), [Guid.NewGuid()] = G.F(9) });
        Assert.Equal(2, _native.Registered.Count);

        _manager.SetActive(false);
        Assert.Empty(_native.Registered);

        _manager.SetActive(true);
        Assert.Equal(2, _native.Registered.Count);

        using (_manager.Suspend())
            Assert.Empty(_native.Registered);
        Assert.Equal(2, _native.Registered.Count);
    }

    [Fact]
    public void Pressed_is_raised_only_while_active()
    {
        var key = Guid.NewGuid();
        var pressed = new List<Guid>();
        _manager.Pressed += (_, k) => pressed.Add(k);
        _manager.Rebind(key, G.F(8));
        _native.Press(G.F(8));
        Assert.Equal([key], pressed);
    }

    [Fact]
    public void Startup_conflict_is_reported_and_retry_recovers()
    {
        var key = Guid.NewGuid();
        _native.TakenByOthers.Add(G.F(8));
        _manager.SyncAll(new Dictionary<Guid, Core.Hotkeys.HotkeyGesture> { [key] = G.F(8) });
        Assert.Equal(BindingState.Failed, _manager.GetStatus(key)!.State);

        _native.TakenByOthers.Clear();
        Assert.Equal(1, _manager.RetryFailed());
        Assert.Equal(BindingState.Registered, _manager.GetStatus(key)!.State);
    }

    [Fact]
    public void Probe_does_not_leave_registrations_behind()
    {
        Assert.Equal(ProbeResult.Available, _manager.Probe(G.F(8)).Result);
        Assert.Empty(_native.Registered);
        _native.TakenByOthers.Add(G.F(9));
        Assert.Equal(ProbeResult.TakenByOtherApp, _manager.Probe(G.F(9)).Result);
    }

    [Fact]
    public void Dispose_releases_all()
    {
        _manager.SyncAll(new Dictionary<Guid, Core.Hotkeys.HotkeyGesture> { [Guid.NewGuid()] = G.F(8) });
        _manager.Dispose();
        Assert.Empty(_native.Registered);
    }
}

public class TemplateServiceTests : IDisposable
{
    private readonly TempDb _db = new();
    private readonly FakeHotkeyService _native = new();
    private readonly HotkeyManager _hotkeys;
    private readonly FakeSettingsService _settings = new();
    private readonly TemplateService _service;

    public TemplateServiceTests()
    {
        _hotkeys = new HotkeyManager(_native, NullLogService.Instance);
        _hotkeys.SetActive(true);
        _service = new TemplateService(_db.CreateRepository(), _hotkeys, _settings, NullLogService.Instance);
        _service.Load();
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Save_registers_hotkey_and_persists()
    {
        var result = _service.Save(new Template { Name = "Привіт", Content = "Добрий день!", Hotkey = G.CtrlShift('1') });
        Assert.True(result.Success);
        Assert.Contains(G.CtrlShift('1'), _native.Registered.Values);
        Assert.Equal(BindingState.Registered, _hotkeys.GetStatus(result.Template!.Id)!.State);

        // После «перезапуска» шаблон и регистрация восстанавливаются.
        var native2 = new FakeHotkeyService();
        var hotkeys2 = new HotkeyManager(native2, NullLogService.Instance);
        hotkeys2.SetActive(true);
        var service2 = new TemplateService(new Core.Data.TemplateRepository(_db.Database), hotkeys2, _settings, NullLogService.Instance);
        service2.Load();
        Assert.Single(service2.Templates);
        Assert.Contains(G.CtrlShift('1'), native2.Registered.Values);
    }

    [Fact]
    public void Validation_errors()
    {
        Assert.Equal(SaveError.EmptyName, _service.Save(new Template { Name = "  ", Content = "x" }).Error);
        Assert.Equal(SaveError.EmptyContent, _service.Save(new Template { Name = "A", Content = "" }).Error);
        Assert.Equal(SaveError.InvalidHotkey, _service.Save(new Template { Name = "A", Content = "x", Hotkey = G.Ctrl('V') }).Error);
        Assert.Empty(_service.Templates);
    }

    [Fact]
    public void Duplicate_and_palette_conflicts_are_rejected()
    {
        _service.Save(new Template { Name = "A", Content = "a", Hotkey = G.F(8) });
        var dup = _service.Save(new Template { Name = "B", Content = "b", Hotkey = G.F(8) });
        Assert.Equal(SaveError.DuplicateHotkey, dup.Error);
        Assert.Equal("A", dup.ConflictingTemplate!.Name);

        var palette = _service.Save(new Template { Name = "C", Content = "c", Hotkey = AppSettings.DefaultPaletteHotkey });
        Assert.Equal(SaveError.PaletteConflict, palette.Error);
    }

    [Fact]
    public void Editing_to_taken_hotkey_keeps_old_one_and_does_not_save()
    {
        var saved = _service.Save(new Template { Name = "A", Content = "a", Hotkey = G.F(8) }).Template!;
        _native.TakenByOthers.Add(G.F(9));
        var edit = saved.Clone();
        edit.Hotkey = G.F(9);
        edit.Content = "змінено";

        var result = _service.Save(edit);
        Assert.Equal(SaveError.RegistrationFailed, result.Error);
        Assert.Equal(G.F(8), _service.Find(saved.Id)!.Hotkey);
        Assert.Equal("a", _service.Find(saved.Id)!.Content);
        Assert.Contains(G.F(8), _native.Registered.Values);
    }

    [Fact]
    public void Disable_and_delete_release_hotkey()
    {
        var t = _service.Save(new Template { Name = "A", Content = "a", Hotkey = G.F(8) }).Template!;
        // Помимо шаблона зарегистрирована клавиша быстрого поиска — проверяем именно F8.
        Assert.True(_service.SetEnabled(t.Id, false).Success);
        Assert.DoesNotContain(G.F(8), _native.Registered.Values);
        Assert.True(_service.SetEnabled(t.Id, true).Success);
        Assert.Contains(G.F(8), _native.Registered.Values);
        Assert.True(_service.Delete(t.Id));
        Assert.DoesNotContain(G.F(8), _native.Registered.Values);
        Assert.Contains(AppSettings.DefaultPaletteHotkey, _native.Registered.Values);
        Assert.Empty(_service.Templates);
    }

    [Fact]
    public void Enabling_with_conflicting_hotkey_is_refused()
    {
        var a = _service.Save(new Template { Name = "A", Content = "a", Hotkey = G.F(8), IsEnabled = false }).Template!;
        _service.Save(new Template { Name = "B", Content = "b", Hotkey = G.F(8) });
        Assert.Equal(SaveError.DuplicateHotkey, _service.SetEnabled(a.Id, true).Error);
        Assert.False(_service.Find(a.Id)!.IsEnabled);
    }

    [Fact]
    public void Duplicate_creates_copy_without_hotkey_right_after_original()
    {
        var a = _service.Save(new Template { Name = "A", Content = "a", Hotkey = G.F(8) }).Template!;
        var b = _service.Save(new Template { Name = "B", Content = "b" }).Template!;
        var copy = _service.Duplicate(a.Id).Template!;
        Assert.Null(copy.Hotkey);
        Assert.Equal("a", copy.Content);
        var order = _service.Templates.OrderBy(t => t.SortOrder).Select(t => t.Id).ToList();
        Assert.Equal([a.Id, copy.Id, b.Id], order);
    }

    [Fact]
    public void Reorder_moves_items_and_persists()
    {
        var ids = Enumerable.Range(1, 4).Select(i => _service.Save(new Template { Name = $"T{i}", Content = "x" }).Template!.Id).ToList();
        Assert.True(_service.Reorder([ids[3], ids[0], ids[1], ids[2]]));
        var repo = new Core.Data.TemplateRepository(_db.Database);
        Assert.Equal([ids[3], ids[0], ids[1], ids[2]], repo.GetTemplates().Select(t => t.Id).ToList());
    }

    [Fact]
    public void Categories_crud_and_validation()
    {
        var (error, cat) = _service.AddCategory("Продажі");
        Assert.Equal(CategoryError.None, error);
        Assert.Equal(CategoryError.DuplicateName, _service.AddCategory("продажі").Error);
        Assert.Equal(CategoryError.EmptyName, _service.AddCategory("   ").Error);
        Assert.Equal(CategoryError.None, _service.RenameCategory(cat!.Id, "Продажі 2"));
        var t = _service.Save(new Template { Name = "A", Content = "a", CategoryId = cat.Id }).Template!;
        Assert.True(_service.DeleteCategory(cat.Id, null));
        Assert.Null(_service.Find(t.Id)!.CategoryId);
    }
}
