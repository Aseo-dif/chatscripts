using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.ImportExport;
using ChatScripts.Core.Models;
using ChatScripts.Core.Services;

namespace ChatScripts.Tests;

public class ImportExportTests
{
    private readonly ImportExportService _svc = new();

    private static (List<Template>, List<Category>) Sample()
    {
        var cat = new Category { Name = "Продажі", SortOrder = 0 };
        var templates = new List<Template>
        {
            new() { Name = "Привітання", Content = "Добрий день! 👋\r\nЧим можу допомогти?", Hotkey = G.CtrlShift('1'), CategoryId = cat.Id, SortOrder = 0 },
            new() { Name = "Прощання", Content = "Гарного дня!\tДо побачення", Hotkey = G.F(8), SortOrder = 1 },
            new() { Name = "Без клавіші", Content = "https://example.com", SortOrder = 2, IsEnabled = false },
        };
        return (templates, [cat]);
    }

    [Fact]
    public void Export_then_parse_roundtrip()
    {
        var (templates, cats) = Sample();
        var json = _svc.Export(templates, cats, "1.0.0");
        Assert.Contains("\"format\": \"ChatScripts.Templates\"", json);
        Assert.Contains("Привітання", json); // UTF-8 без \u-экранирования

        var parsed = _svc.Parse(json);
        Assert.Equal(3, parsed.ValidItems.Count());
        Assert.Empty(parsed.InvalidItems);
        var first = parsed.Items[0].Template;
        Assert.Equal(templates[0].Id, first.Id);
        Assert.Equal(templates[0].Content, first.Content);
        Assert.Equal(G.CtrlShift('1'), first.Hotkey);
        Assert.Equal(cats[0].Id, first.CategoryId);
        Assert.False(parsed.Items[2].Template.IsEnabled);
    }

    [Theory]
    [InlineData("", ImportFormatError.FileEmpty)]
    [InlineData("{ not json", ImportFormatError.NotJson)]
    [InlineData("{\"format\":\"Other\",\"formatVersion\":1,\"templates\":[]}", ImportFormatError.NotChatScriptsFile)]
    [InlineData("{\"format\":\"ChatScripts.Templates\",\"formatVersion\":99,\"templates\":[]}", ImportFormatError.UnsupportedVersion)]
    [InlineData("{\"format\":\"ChatScripts.Templates\",\"formatVersion\":1}", ImportFormatError.MissingTemplates)]
    [InlineData("[1,2,3]", ImportFormatError.NotChatScriptsFile)]
    public void Rejects_broken_files(string json, ImportFormatError expected)
    {
        var ex = Assert.Throws<ImportFormatException>(() => _svc.Parse(json));
        Assert.Equal(expected, ex.Error);
    }

    [Fact]
    public void Validates_items_individually()
    {
        var id = Guid.NewGuid();
        var json = $$$"""
            {"format":"ChatScripts.Templates","formatVersion":1,"templates":[
              {"id":"{{{id}}}","name":"Ок","content":"текст","hotkey":{"modifiers":2,"virtualKey":86}},
              {"id":"{{{id}}}","name":"Дубль","content":"x"},
              {"name":"","content":"x"},
              {"name":"Без тексту"},
              {"name":"Порожній","content":""},
              42,
              {"name":"Без id","content":"y","hotkey":{"modifiers":6,"virtualKey":49}}
            ]}
            """;
        var parsed = _svc.Parse(json);
        Assert.Equal(2, parsed.ValidItems.Count());
        var reasons = parsed.InvalidItems.Select(i => i.Invalid).ToList();
        Assert.Contains(ImportInvalidReason.DuplicateId, reasons);
        Assert.Contains(ImportInvalidReason.EmptyName, reasons);
        Assert.Contains(ImportInvalidReason.MissingContent, reasons);
        Assert.Contains(ImportInvalidReason.EmptyContent, reasons);
        Assert.Contains(ImportInvalidReason.NotAnObject, reasons);

        // Ctrl+V недопустимо — шаблон импортируется без сочетания.
        var ok = parsed.Items[0];
        Assert.Null(ok.Template.Hotkey);
        Assert.Contains(ImportItemNote.HotkeyInvalidDropped, ok.Notes);
        Assert.Contains(ImportItemNote.IdGenerated, parsed.Items[6].Notes);
    }

    [Fact]
    public void Detects_hotkey_conflicts_and_applies_resolutions()
    {
        var existing = new Template { Name = "Наявний", Content = "a", Hotkey = G.F(8) };
        var other = new Template { Name = "Інший", Content = "b", Hotkey = G.F(9) };
        var incoming = new List<Template>
        {
            new() { Name = "Новий-1", Content = "1", Hotkey = G.F(8) },
            new() { Name = "Новий-2", Content = "2", Hotkey = G.F(9) },
            new() { Name = "Новий-3", Content = "3", Hotkey = G.F(10) },
            new() { Name = "Новий-4", Content = "4", Hotkey = new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x20) },
        };
        var parsed = _svc.Parse(_svc.Export(incoming, [], "1"));
        var plan = _svc.BuildPlan(parsed, [existing, other], [], false, IdConflictPolicy.Replace, AppSettings.DefaultPaletteHotkey);

        var conflicts = plan.Conflicts.ToList();
        Assert.Equal(3, conflicts.Count);
        Assert.Equal(HotkeyOwnerKind.Palette, conflicts.Single(c => c.Template.Name == "Новий-4").HotkeyOwnerKind);

        var c1 = conflicts.Single(c => c.Template.Name == "Новий-1");
        c1.Resolution = HotkeyConflictResolution.ReplaceExisting;
        var c2 = conflicts.Single(c => c.Template.Name == "Новий-2");
        c2.Resolution = HotkeyConflictResolution.AssignOther;
        c2.AssignedHotkey = G.F(10); // уже занято Новий-3 → ошибка
        var c4 = conflicts.Single(c => c.Template.Name == "Новий-4");
        c4.Resolution = HotkeyConflictResolution.Skip;

        var (commit, _, errors) = _svc.Prepare(plan);
        Assert.Null(commit);
        Assert.Equal(CommitIssue.AssignedHotkeyTaken, Assert.Single(errors).Issue);

        c2.AssignedHotkey = G.F(11);
        (commit, var summary, errors) = _svc.Prepare(plan);
        Assert.Empty(errors);
        Assert.NotNull(commit);
        Assert.Equal([existing.Id], commit!.DeleteTemplateIds);
        Assert.Equal(3, commit.InsertTemplates.Count);
        Assert.Equal(G.F(11), commit.InsertTemplates.Single(t => t.Name == "Новий-2").Hotkey);
        Assert.Equal(1, summary!.Skipped);
    }

    [Fact]
    public void Default_resolution_imports_without_hotkey()
    {
        var existing = new Template { Name = "Наявний", Content = "a", Hotkey = G.F(8) };
        var parsed = _svc.Parse(_svc.Export([new Template { Name = "Новий", Content = "1", Hotkey = G.F(8) }], [], "1"));
        var plan = _svc.BuildPlan(parsed, [existing], [], false, IdConflictPolicy.Replace, null);
        var (commit, summary, _) = _svc.Prepare(plan);
        Assert.Null(Assert.Single(commit!.InsertTemplates).Hotkey);
        Assert.Equal(1, summary!.WithoutHotkey);
        Assert.Empty(commit.DeleteTemplateIds);
    }

    [Fact]
    public void Id_policy_replace_skip_copy()
    {
        var existing = new Template { Name = "Старий", Content = "old", Hotkey = G.F(8), UsageCount = 7, SortOrder = 3 };
        var updated = existing.Clone();
        updated.Name = "Оновлений";
        updated.Content = "new";
        var parsed = _svc.Parse(_svc.Export([updated], [], "1"));

        var replace = _svc.Prepare(_svc.BuildPlan(parsed, [existing], [], false, IdConflictPolicy.Replace, null)).Commit!;
        var u = Assert.Single(replace.UpdateTemplates);
        Assert.Equal("Оновлений", u.Name);
        Assert.Equal(G.F(8), u.Hotkey); // собственное сочетание не считается конфликтом
        Assert.Equal(7, u.UsageCount);

        var skip = _svc.Prepare(_svc.BuildPlan(parsed, [existing], [], false, IdConflictPolicy.Skip, null));
        Assert.Empty(skip.Commit!.InsertTemplates);
        Assert.Empty(skip.Commit.UpdateTemplates);
        Assert.Equal(1, skip.Summary!.Skipped);

        var copyPlan = _svc.BuildPlan(parsed, [existing], [], false, IdConflictPolicy.ImportAsCopy, null);
        var copy = _svc.Prepare(copyPlan).Commit!;
        var inserted = Assert.Single(copy.InsertTemplates);
        Assert.NotEqual(existing.Id, inserted.Id);
        Assert.Null(inserted.Hotkey); // сочетание занято оригиналом
    }

    [Fact]
    public void Replace_all_ignores_existing_and_maps_categories_by_name()
    {
        var (templates, cats) = Sample();
        var parsed = _svc.Parse(_svc.Export(templates, cats, "1"));
        var existingCat = new Category { Name = "продажі" };
        var merge = _svc.BuildPlan(parsed, [], [existingCat], false, IdConflictPolicy.Replace, null);
        Assert.Empty(merge.NewCategories);
        Assert.Equal(existingCat.Id, merge.Items.Single(i => i.Template.Name == "Привітання").Template.CategoryId);

        var all = _svc.BuildPlan(parsed, [new Template { Name = "x", Content = "y", Hotkey = G.CtrlShift('1') }], [existingCat], true, IdConflictPolicy.Replace, null);
        Assert.Empty(all.Conflicts);
        var commit = _svc.Prepare(all).Commit!;
        Assert.True(commit.ReplaceAll);
        Assert.Single(commit.InsertCategories);
        Assert.Equal(3, commit.InsertTemplates.Count);
    }

    [Fact]
    public void Applying_commit_to_database_is_transactional()
    {
        using var tmp = new TempDb();
        var repo = tmp.CreateRepository();
        var existing = new Template { Name = "Наявний", Content = "a", Hotkey = G.F(8) };
        repo.InsertTemplate(existing);

        var parsed = _svc.Parse(_svc.Export([new Template { Name = "Новий", Content = "1", Hotkey = G.F(8) }], [], "1"));
        var plan = _svc.BuildPlan(parsed, repo.GetTemplates(), repo.GetCategories(), false, IdConflictPolicy.Replace, null);
        plan.Conflicts.Single().Resolution = HotkeyConflictResolution.ReplaceExisting;
        repo.ApplyImport(_svc.Prepare(plan).Commit!);

        var t = Assert.Single(repo.GetTemplates());
        Assert.Equal("Новий", t.Name);
        Assert.Equal(G.F(8), t.Hotkey);
    }

    [Fact]
    public void Skipped_replacement_keeps_its_hotkey_and_import_still_applies()
    {
        using var tmp = new TempDb();
        var repo = tmp.CreateRepository();
        var a = new Template { Name = "A", Content = "a", Hotkey = G.F(8) };
        var b = new Template { Name = "B", Content = "b", Hotkey = G.F(9) };
        repo.InsertTemplate(a);
        repo.InsertTemplate(b);

        var changedA = a.Clone();
        changedA.Hotkey = G.F(9); // конфликт с B
        var incoming = new Template { Name = "C", Content = "c", Hotkey = G.F(8), SortOrder = 1 }; // прежнее сочетание A
        var parsed = _svc.Parse(_svc.Export([changedA, incoming], [], "1"));
        var plan = _svc.BuildPlan(parsed, repo.GetTemplates(), [], false, IdConflictPolicy.Replace, null);
        plan.Conflicts.Single().Resolution = HotkeyConflictResolution.Skip;

        var (commit, summary, errors) = _svc.Prepare(plan);
        Assert.Empty(errors);
        repo.ApplyImport(commit!);

        var saved = repo.GetTemplates();
        Assert.Equal(G.F(8), saved.Single(t => t.Id == a.Id).Hotkey);
        Assert.Null(saved.Single(t => t.Name == "C").Hotkey);
        Assert.Equal(1, summary!.Skipped);
        Assert.Equal(1, summary.WithoutHotkey);
    }

    [Fact]
    public void Search_matches_name_text_hotkey_and_ignores_case_and_yo()
    {
        var t = new Template { Name = "Привітання клієнта", Content = "Ещё раз здравствуйте", Hotkey = G.CtrlShift('1') };
        Assert.True(TemplateSearch.Matches(t, null, TemplateSearch.Tokenize("ПРИВІТ")));
        Assert.True(TemplateSearch.Matches(t, null, TemplateSearch.Tokenize("еще")));
        Assert.True(TemplateSearch.Matches(t, null, TemplateSearch.Tokenize("ctrl+shift+1")));
        Assert.True(TemplateSearch.Matches(t, "Продажі", TemplateSearch.Tokenize("продажі клієнта")));
        Assert.False(TemplateSearch.Matches(t, null, TemplateSearch.Tokenize("прощання")));
    }
}
