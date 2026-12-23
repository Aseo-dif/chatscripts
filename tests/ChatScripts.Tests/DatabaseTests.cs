using System.IO;
using ChatScripts.Core.Data;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Logging;
using ChatScripts.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChatScripts.Tests;

public class DatabaseTests
{
    private const string Unicode = "Привіт, Ґанно! Zażółć gęślą jaźń 👋🏽\r\n\tРядок з табуляцією\r\n\r\nhttps://example.com/?q=1&x=Ё  ";

    [Fact]
    public void Creates_database_on_first_run()
    {
        using var tmp = new TempDb();
        var init = tmp.Database.Initialize();
        Assert.True(init.CreatedNew);
        Assert.Equal(Migrations.CurrentVersion, init.ToVersion);
        Assert.True(File.Exists(tmp.Database.FilePath));
    }

    [Fact]
    public void Content_is_stored_exactly()
    {
        using var tmp = new TempDb();
        var repo = tmp.CreateRepository();
        var t = new Template { Name = "  Тест ", Content = Unicode, Hotkey = G.CtrlShift('1') };
        repo.InsertTemplate(t);
        var loaded = Assert.Single(repo.GetTemplates());
        Assert.Equal(Unicode, loaded.Content);
        Assert.Equal("  Тест ", loaded.Name);
        Assert.Equal(G.CtrlShift('1'), loaded.Hotkey);
        Assert.Equal(t.Id, loaded.Id);
    }

    [Fact]
    public void Unique_index_blocks_two_active_templates_with_same_hotkey()
    {
        using var tmp = new TempDb();
        var repo = tmp.CreateRepository();
        repo.InsertTemplate(new Template { Name = "A", Content = "a", Hotkey = G.F(8) });
        Assert.Throws<HotkeyConflictException>(() => repo.InsertTemplate(new Template { Name = "B", Content = "b", Hotkey = G.F(8) }));

        // Отключённый шаблон может хранить то же сочетание.
        repo.InsertTemplate(new Template { Name = "C", Content = "c", Hotkey = G.F(8), IsEnabled = false });
        Assert.Equal(2, repo.GetTemplates().Count);
    }

    [Fact]
    public void Deleting_category_moves_or_keeps_templates()
    {
        using var tmp = new TempDb();
        var repo = tmp.CreateRepository();
        var a = new Category { Name = "Продажі" };
        var b = new Category { Name = "Підтримка" };
        repo.InsertCategory(a);
        repo.InsertCategory(b);
        repo.InsertTemplate(new Template { Name = "1", Content = "x", CategoryId = a.Id });
        repo.InsertTemplate(new Template { Name = "2", Content = "y", CategoryId = b.Id });

        repo.DeleteCategory(a.Id, b.Id);
        Assert.All(repo.GetTemplates(), t => Assert.Equal(b.Id, t.CategoryId));

        repo.DeleteCategory(b.Id, null);
        Assert.All(repo.GetTemplates(), t => Assert.Null(t.CategoryId));
        Assert.Empty(repo.GetCategories());
    }

    [Fact]
    public void Usage_and_sort_orders_persist()
    {
        using var tmp = new TempDb();
        var repo = tmp.CreateRepository();
        var t1 = new Template { Name = "1", Content = "x", SortOrder = 0 };
        var t2 = new Template { Name = "2", Content = "y", SortOrder = 1 };
        repo.InsertTemplate(t1);
        repo.InsertTemplate(t2);
        repo.SetTemplateSortOrders(new Dictionary<Guid, int> { [t1.Id] = 1, [t2.Id] = 0 });
        repo.IncrementUsage(t1.Id, DateTime.UtcNow);
        repo.IncrementUsage(t1.Id, DateTime.UtcNow);
        var list = repo.GetTemplates();
        Assert.Equal(t2.Id, list[0].Id);
        Assert.Equal(2, list.Single(t => t.Id == t1.Id).UsageCount);
    }

    [Fact]
    public void Migrates_v1_database_and_keeps_data()
    {
        using var tmp = new TempDb();
        var id = Guid.NewGuid();
        using (var c = new SqliteConnection($"Data Source={tmp.Database.FilePath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = Migrations.Steps[0].Sql + $"""
                PRAGMA user_version = 1;
                INSERT INTO templates (id, name, content, hotkey_modifiers, hotkey_vk, is_enabled, sort_order, created_at, updated_at)
                VALUES ('{id}', 'Старий', 'текст', 6, 49, 1, 0, '2026-01-01T00:00:00.0000000Z', '2026-01-01T00:00:00.0000000Z');
                """;
            cmd.ExecuteNonQuery();
        }

        var init = tmp.Database.Initialize();
        Assert.Equal(1, init.FromVersion);
        Assert.Equal(Migrations.CurrentVersion, init.ToVersion);
        var t = Assert.Single(new TemplateRepository(tmp.Database).GetTemplates());
        Assert.Equal("Старий", t.Name);
        Assert.Equal(0, t.UsageCount);
        Assert.Equal(new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Shift, '1'), t.Hotkey);
        Assert.Contains(tmp.Database.ListBackups(), b => b.Kind == BackupKind.PreMigration);
    }

    [Fact]
    public void Too_new_database_is_rejected()
    {
        using var tmp = new TempDb();
        tmp.Database.Initialize();
        using (var c = tmp.Database.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version = 99;";
            cmd.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        Assert.Throws<DatabaseTooNewException>(() => new Database(tmp.Directory, NullLogService.Instance).Initialize());
    }

    [Fact]
    public void Corrupt_database_is_recovered_from_latest_backup()
    {
        using var tmp = new TempDb();
        var repo = tmp.CreateRepository();
        repo.InsertTemplate(new Template { Name = "Збережений", Content = "дані" });
        tmp.Database.CreateBackup(BackupKind.Auto);
        SqliteConnection.ClearAllPools();
        File.Delete(tmp.Database.FilePath + "-wal");
        File.Delete(tmp.Database.FilePath + "-shm");
        File.WriteAllBytes(tmp.Database.FilePath, Enumerable.Repeat((byte)0x5A, 8192).ToArray());

        var db = new Database(tmp.Directory, NullLogService.Instance);
        var init = db.Initialize();
        Assert.True(init.Recovered);
        Assert.NotNull(init.RestoredFromBackup);
        Assert.True(File.Exists(init.CorruptCopyPath));
        Assert.Equal("Збережений", Assert.Single(new TemplateRepository(db).GetTemplates()).Name);
    }

    [Fact]
    public void Corrupt_database_without_backup_is_recreated()
    {
        using var tmp = new TempDb();
        File.WriteAllText(tmp.Database.FilePath, "це не база даних, а просто текст, який має бути розпізнаний як пошкоджений файл");
        var init = tmp.Database.Initialize();
        Assert.True(init.Recovered);
        Assert.Null(init.RestoredFromBackup);
        Assert.Empty(new TemplateRepository(tmp.Database).GetTemplates());
    }

    [Fact]
    public void Backup_and_restore_roundtrip()
    {
        using var tmp = new TempDb();
        var repo = tmp.CreateRepository();
        repo.InsertTemplate(new Template { Name = "До копії", Content = "1" });
        var backup = Path.Combine(tmp.Directory, "my-backup.db");
        tmp.Database.CreateBackup(BackupKind.Manual, backup);
        repo.InsertTemplate(new Template { Name = "Після копії", Content = "2" });

        tmp.Database.RestoreFromBackup(backup);
        var names = repo.GetTemplates().Select(t => t.Name).ToList();
        Assert.Equal(["До копії"], names);
        Assert.Contains(tmp.Database.ListBackups(), b => b.Kind == BackupKind.PreRestore);
    }

    [Fact]
    public void Invalid_backup_file_is_rejected()
    {
        using var tmp = new TempDb();
        var junk = Path.Combine(tmp.Directory, "junk.db");
        File.WriteAllText(junk, "not a database");
        Assert.Throws<InvalidBackupException>(() => Database.ValidateBackupFile(junk));

        var emptySqlite = Path.Combine(tmp.Directory, "empty.db");
        using (var c = new SqliteConnection($"Data Source={emptySqlite};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE x (a INT);";
            cmd.ExecuteNonQuery();
        }

        Assert.Throws<InvalidBackupException>(() => Database.ValidateBackupFile(emptySqlite));
    }

    [Fact]
    public void Settings_are_persisted()
    {
        using var tmp = new TempDb();
        tmp.Database.Initialize();
        var settings = new SettingsRepository(tmp.Database);
        var s = settings.Load();
        Assert.True(s.HotkeysEnabled);
        s.HotkeysEnabled = false;
        s.Theme = ThemeKind.Light;
        settings.Save(s);
        var loaded = new SettingsRepository(tmp.Database).Load();
        Assert.False(loaded.HotkeysEnabled);
        Assert.Equal(ThemeKind.Light, loaded.Theme);
    }
}
