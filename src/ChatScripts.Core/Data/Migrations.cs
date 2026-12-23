namespace ChatScripts.Core.Data;

/// <summary>
/// Версионирование схемы через PRAGMA user_version. Каждая миграция выполняется в отдельной транзакции.
/// Новые изменения схемы добавляются только новыми шагами в конец списка.
/// </summary>
internal static class Migrations
{
    public const int CurrentVersion = 4;

    public static readonly IReadOnlyList<(int Version, string Sql)> Steps =
    [
        (1, """
            CREATE TABLE categories (
                id          TEXT PRIMARY KEY NOT NULL,
                name        TEXT NOT NULL,
                sort_order  INTEGER NOT NULL DEFAULT 0,
                created_at  TEXT NOT NULL,
                updated_at  TEXT NOT NULL
            );

            CREATE TABLE templates (
                id                TEXT PRIMARY KEY NOT NULL,
                name              TEXT NOT NULL,
                content           TEXT NOT NULL,
                hotkey_modifiers  INTEGER NOT NULL DEFAULT 0,
                hotkey_vk         INTEGER NULL,
                category_id       TEXT NULL REFERENCES categories(id) ON DELETE SET NULL,
                is_enabled        INTEGER NOT NULL DEFAULT 1,
                sort_order        INTEGER NOT NULL DEFAULT 0,
                created_at        TEXT NOT NULL,
                updated_at        TEXT NOT NULL
            );

            -- Одно сочетание — не более одного активного шаблона.
            CREATE UNIQUE INDEX ux_templates_active_hotkey
                ON templates (hotkey_modifiers, hotkey_vk)
                WHERE hotkey_vk IS NOT NULL AND is_enabled = 1;

            CREATE INDEX ix_templates_category ON templates (category_id);

            CREATE TABLE settings (
                key    TEXT PRIMARY KEY NOT NULL,
                value  TEXT NULL
            );
            """),
        (2, """
            ALTER TABLE templates ADD COLUMN usage_count INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE templates ADD COLUMN last_used_at TEXT NULL;
            """),
        (3, """
            ALTER TABLE templates ADD COLUMN markup TEXT NULL;
            """),
        (4, """
            ALTER TABLE templates ADD COLUMN is_favorite INTEGER NOT NULL DEFAULT 0;
            """),
    ];
}
