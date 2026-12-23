using System.Globalization;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChatScripts.Core.Data;

public interface ITemplateRepository
{
    IReadOnlyList<Template> GetTemplates();
    IReadOnlyList<Category> GetCategories();
    void InsertTemplate(Template template);
    void UpdateTemplate(Template template);
    void DeleteTemplate(Guid id);
    void SetTemplateEnabled(Guid id, bool enabled, DateTime updatedAt);
    void SetTemplateFavorite(Guid id, bool favorite);
    void SetTemplateCategory(Guid id, Guid? categoryId, DateTime updatedAt);
    void SetTemplateSortOrders(IReadOnlyDictionary<Guid, int> sortOrders);
    void IncrementUsage(Guid id, DateTime usedAt);
    void InsertCategory(Category category);
    void UpdateCategory(Category category);
    void SetCategorySortOrders(IReadOnlyDictionary<Guid, int> sortOrders);

    /// <summary>Удаляет категорию; её шаблоны переносятся в <paramref name="moveTemplatesTo"/> или остаются без категории.</summary>
    void DeleteCategory(Guid id, Guid? moveTemplatesTo);

    /// <summary>Применяет импорт одной транзакцией: всё или ничего.</summary>
    void ApplyImport(ImportCommit commit);
}

/// <summary>Набор изменений, подготовленный ImportService.</summary>
public sealed class ImportCommit
{
    public bool ReplaceAll { get; init; }
    public IReadOnlyList<Guid> DeleteTemplateIds { get; init; } = [];
    public IReadOnlyList<Category> InsertCategories { get; init; } = [];
    public IReadOnlyList<Template> InsertTemplates { get; init; } = [];
    public IReadOnlyList<Template> UpdateTemplates { get; init; } = [];
}

public sealed class TemplateRepository : ITemplateRepository
{
    private const string TemplateColumns =
        "id, name, content, hotkey_modifiers, hotkey_vk, category_id, is_enabled, sort_order, usage_count, last_used_at, created_at, updated_at, markup, is_favorite";

    private readonly IDatabase _db;

    public TemplateRepository(IDatabase db) => _db = db;

    public IReadOnlyList<Template> GetTemplates() => Run(connection =>
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT {TemplateColumns} FROM templates ORDER BY sort_order, created_at;";
        using var reader = cmd.ExecuteReader();
        var list = new List<Template>();
        while (reader.Read())
            list.Add(ReadTemplate(reader));
        return list;
    });

    public IReadOnlyList<Category> GetCategories() => Run(connection =>
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT id, name, sort_order, created_at, updated_at FROM categories ORDER BY sort_order, name;";
        using var reader = cmd.ExecuteReader();
        var list = new List<Category>();
        while (reader.Read())
        {
            list.Add(new Category
            {
                Id = Guid.Parse(reader.GetString(0)),
                Name = reader.GetString(1),
                SortOrder = reader.GetInt32(2),
                CreatedAt = ParseDate(reader.GetString(3)),
                UpdatedAt = ParseDate(reader.GetString(4)),
            });
        }

        return list;
    });

    public void InsertTemplate(Template template) => RunTx((connection, tx) => InsertTemplate(connection, tx, template));

    public void UpdateTemplate(Template template) => RunTx((connection, tx) =>
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE templates SET name=$name, content=$content, hotkey_modifiers=$mods, hotkey_vk=$vk, category_id=$cat,
                is_enabled=$enabled, sort_order=$sort, usage_count=$usage, last_used_at=$lastUsed, updated_at=$updated, markup=$markup,
                is_favorite=$favorite
            WHERE id=$id;
            """;
        BindTemplate(cmd, template);
        if (cmd.ExecuteNonQuery() == 0)
            throw new DataAccessException("Template not found.");
    });

    public void DeleteTemplate(Guid id) => RunTx((connection, tx) => DeleteTemplate(connection, tx, id));

    public void SetTemplateEnabled(Guid id, bool enabled, DateTime updatedAt) => RunTx((connection, tx) =>
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE templates SET is_enabled=$enabled, updated_at=$updated WHERE id=$id;";
        cmd.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$updated", FormatDate(updatedAt));
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    });

    public void SetTemplateFavorite(Guid id, bool favorite) => RunTx((connection, tx) =>
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE templates SET is_favorite=$favorite WHERE id=$id;";
        cmd.Parameters.AddWithValue("$favorite", favorite ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    });

    public void SetTemplateCategory(Guid id, Guid? categoryId, DateTime updatedAt) => RunTx((connection, tx) =>
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE templates SET category_id=$cat, updated_at=$updated WHERE id=$id;";
        cmd.Parameters.AddWithValue("$cat", (object?)categoryId?.ToString() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$updated", FormatDate(updatedAt));
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    });

    public void SetTemplateSortOrders(IReadOnlyDictionary<Guid, int> sortOrders) => RunTx((connection, tx) =>
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE templates SET sort_order=$sort WHERE id=$id;";
        var sort = cmd.Parameters.Add("$sort", SqliteType.Integer);
        var idParam = cmd.Parameters.Add("$id", SqliteType.Text);
        foreach (var (id, order) in sortOrders)
        {
            sort.Value = order;
            idParam.Value = id.ToString();
            cmd.ExecuteNonQuery();
        }
    });

    public void IncrementUsage(Guid id, DateTime usedAt) => RunTx((connection, tx) =>
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE templates SET usage_count = usage_count + 1, last_used_at=$used WHERE id=$id;";
        cmd.Parameters.AddWithValue("$used", FormatDate(usedAt));
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    });

    public void InsertCategory(Category category) => RunTx((connection, tx) => InsertCategory(connection, tx, category));

    public void UpdateCategory(Category category) => RunTx((connection, tx) =>
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE categories SET name=$name, sort_order=$sort, updated_at=$updated WHERE id=$id;";
        cmd.Parameters.AddWithValue("$name", category.Name);
        cmd.Parameters.AddWithValue("$sort", category.SortOrder);
        cmd.Parameters.AddWithValue("$updated", FormatDate(category.UpdatedAt));
        cmd.Parameters.AddWithValue("$id", category.Id.ToString());
        if (cmd.ExecuteNonQuery() == 0)
            throw new DataAccessException("Category not found.");
    });

    public void SetCategorySortOrders(IReadOnlyDictionary<Guid, int> sortOrders) => RunTx((connection, tx) =>
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE categories SET sort_order=$sort WHERE id=$id;";
        var sort = cmd.Parameters.Add("$sort", SqliteType.Integer);
        var idParam = cmd.Parameters.Add("$id", SqliteType.Text);
        foreach (var (id, order) in sortOrders)
        {
            sort.Value = order;
            idParam.Value = id.ToString();
            cmd.ExecuteNonQuery();
        }
    });

    public void DeleteCategory(Guid id, Guid? moveTemplatesTo) => RunTx((connection, tx) =>
    {
        using (var move = connection.CreateCommand())
        {
            move.Transaction = tx;
            move.CommandText = "UPDATE templates SET category_id=$target, updated_at=$updated WHERE category_id=$id;";
            move.Parameters.AddWithValue("$target", (object?)moveTemplatesTo?.ToString() ?? DBNull.Value);
            move.Parameters.AddWithValue("$updated", FormatDate(DateTime.UtcNow));
            move.Parameters.AddWithValue("$id", id.ToString());
            move.ExecuteNonQuery();
        }

        using var delete = connection.CreateCommand();
        delete.Transaction = tx;
        delete.CommandText = "DELETE FROM categories WHERE id=$id;";
        delete.Parameters.AddWithValue("$id", id.ToString());
        delete.ExecuteNonQuery();
    });

    public void ApplyImport(ImportCommit commit) => RunTx((connection, tx) =>
    {
        if (commit.ReplaceAll)
        {
            using var wipe = connection.CreateCommand();
            wipe.Transaction = tx;
            wipe.CommandText = "DELETE FROM templates; DELETE FROM categories;";
            wipe.ExecuteNonQuery();
        }

        foreach (var id in commit.DeleteTemplateIds)
            DeleteTemplate(connection, tx, id);

        foreach (var category in commit.InsertCategories)
            InsertCategory(connection, tx, category);

        // Сначала освобождаем сочетания у обновляемых шаблонов, чтобы не задеть уникальный индекс при перестановках.
        foreach (var template in commit.UpdateTemplates)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE templates SET hotkey_vk=NULL WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", template.Id.ToString());
            cmd.ExecuteNonQuery();
        }

        foreach (var template in commit.UpdateTemplates)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE templates SET name=$name, content=$content, hotkey_modifiers=$mods, hotkey_vk=$vk, category_id=$cat,
                    is_enabled=$enabled, sort_order=$sort, usage_count=$usage, last_used_at=$lastUsed, updated_at=$updated, markup=$markup,
                    is_favorite=$favorite
                WHERE id=$id;
                """;
            BindTemplate(cmd, template);
            cmd.ExecuteNonQuery();
        }

        foreach (var template in commit.InsertTemplates)
            InsertTemplate(connection, tx, template);
    });

    private static void InsertTemplate(SqliteConnection connection, SqliteTransaction tx, Template template)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            INSERT INTO templates ({TemplateColumns})
            VALUES ($id, $name, $content, $mods, $vk, $cat, $enabled, $sort, $usage, $lastUsed, $created, $updated, $markup, $favorite);
            """;
        BindTemplate(cmd, template);
        cmd.Parameters.AddWithValue("$created", FormatDate(template.CreatedAt));
        cmd.ExecuteNonQuery();
    }

    private static void DeleteTemplate(SqliteConnection connection, SqliteTransaction tx, Guid id)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM templates WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.ExecuteNonQuery();
    }

    private static void InsertCategory(SqliteConnection connection, SqliteTransaction tx, Category category)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO categories (id, name, sort_order, created_at, updated_at) VALUES ($id, $name, $sort, $created, $updated);";
        cmd.Parameters.AddWithValue("$id", category.Id.ToString());
        cmd.Parameters.AddWithValue("$name", category.Name);
        cmd.Parameters.AddWithValue("$sort", category.SortOrder);
        cmd.Parameters.AddWithValue("$created", FormatDate(category.CreatedAt));
        cmd.Parameters.AddWithValue("$updated", FormatDate(category.UpdatedAt));
        cmd.ExecuteNonQuery();
    }

    private static void BindTemplate(SqliteCommand cmd, Template t)
    {
        cmd.Parameters.AddWithValue("$id", t.Id.ToString());
        cmd.Parameters.AddWithValue("$name", t.Name);
        cmd.Parameters.AddWithValue("$content", t.Content);
        cmd.Parameters.AddWithValue("$mods", t.Hotkey is { } g ? (int)g.Modifiers : 0);
        cmd.Parameters.AddWithValue("$vk", t.Hotkey is { } h ? h.VirtualKey : DBNull.Value);
        cmd.Parameters.AddWithValue("$cat", (object?)t.CategoryId?.ToString() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$enabled", t.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$sort", t.SortOrder);
        cmd.Parameters.AddWithValue("$usage", t.UsageCount);
        cmd.Parameters.AddWithValue("$lastUsed", t.LastUsedAt is { } lu ? FormatDate(lu) : DBNull.Value);
        cmd.Parameters.AddWithValue("$updated", FormatDate(t.UpdatedAt));
        cmd.Parameters.AddWithValue("$markup", (object?)t.Markup ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$favorite", t.IsFavorite ? 1 : 0);
    }

    private static Template ReadTemplate(SqliteDataReader r) => new()
    {
        Id = Guid.Parse(r.GetString(0)),
        Name = r.GetString(1),
        Content = r.GetString(2),
        Hotkey = HotkeyGesture.FromStorage(r.GetInt64(3), r.IsDBNull(4) ? null : r.GetInt64(4)),
        CategoryId = r.IsDBNull(5) ? null : Guid.Parse(r.GetString(5)),
        IsEnabled = r.GetInt64(6) != 0,
        SortOrder = r.GetInt32(7),
        UsageCount = r.GetInt64(8),
        LastUsedAt = r.IsDBNull(9) ? null : ParseDate(r.GetString(9)),
        CreatedAt = ParseDate(r.GetString(10)),
        UpdatedAt = ParseDate(r.GetString(11)),
        Markup = r.IsDBNull(12) ? null : r.GetString(12),
        IsFavorite = r.GetInt64(13) != 0,
    };

    internal static string FormatDate(DateTime value) =>
        (value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc)).ToString("O", CultureInfo.InvariantCulture);

    internal static DateTime ParseDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt)
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            : DateTime.UtcNow;

    private T Run<T>(Func<SqliteConnection, T> action)
    {
        try
        {
            using var connection = _db.Open();
            return action(connection);
        }
        catch (SqliteException ex)
        {
            throw new DataAccessException("Database read failed: " + ex.Message, ex);
        }
    }

    private void RunTx(Action<SqliteConnection, SqliteTransaction> action)
    {
        try
        {
            using var connection = _db.Open();
            using var tx = connection.BeginTransaction();
            action(connection, tx);
            tx.Commit();
        }
        // «UNIQUE constraint failed: templates.hotkey_modifiers, templates.hotkey_vk» — сработал индекс ux_templates_active_hotkey.
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19 && ex.Message.Contains("hotkey_vk", StringComparison.Ordinal))
        {
            throw new HotkeyConflictException(ex);
        }
        catch (SqliteException ex)
        {
            throw new DataAccessException("Database write failed: " + ex.Message, ex);
        }
    }
}
