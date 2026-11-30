using Microsoft.Data.Sqlite;

namespace WhatsappBulk.Core;

/// <summary>
/// Local SQLite database (one file). The schema is versioned with PRAGMA user_version;
/// every change is a new step in <see cref="Migrations"/> (additive only — never lose data).
/// </summary>
public sealed class Database
{
    private readonly string _cs;
    public string FilePath { get; }

    public Database(string file)
    {
        FilePath = file;
        _cs = new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Shared, ForeignKeys = true }.ToString();
        using var c = Open();
        Exec(c, "PRAGMA journal_mode = WAL;");
        Migrate(c);
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        Exec(c, "PRAGMA busy_timeout = 5000;");
        return c;
    }

    // ── Small helpers ────────────────────────────────────────────
    private static SqliteCommand Cmd(SqliteConnection c, string sql, object?[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + (i + 1), args[i] ?? DBNull.Value);
        return cmd;
    }
    public static int Exec(SqliteConnection c, string sql, params object?[] args) { using var cmd = Cmd(c, sql, args); return cmd.ExecuteNonQuery(); }
    public int Exec(string sql, params object?[] args) { using var c = Open(); return Exec(c, sql, args); }

    public object? Scalar(string sql, params object?[] args)
    {
        using var c = Open(); using var cmd = Cmd(c, sql, args);
        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }
    public long Long(string sql, params object?[] args) => Convert.ToInt64(Scalar(sql, args) ?? 0L);

    /// <summary>Rows as dictionaries (column → value, DBNull → null).</summary>
    public List<Dictionary<string, object?>> Rows(string sql, params object?[] args)
    {
        using var c = Open(); using var cmd = Cmd(c, sql, args); using var r = cmd.ExecuteReader();
        var list = new List<Dictionary<string, object?>>();
        while (r.Read())
        {
            var row = new Dictionary<string, object?>(r.FieldCount, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            list.Add(row);
        }
        return list;
    }

    public long Insert(string sql, params object?[] args)
    {
        using var c = Open(); using var cmd = Cmd(c, sql + "; SELECT last_insert_rowid();", args);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    // ── Settings (key / value) ───────────────────────────────────
    public string Setting(string key, string fallback = "") => Scalar("SELECT value FROM settings WHERE key = $1", key) as string ?? fallback;
    public void SetSetting(string key, string? value) => Exec("INSERT INTO settings (key, value) VALUES ($1, $2) ON CONFLICT(key) DO UPDATE SET value = excluded.value", key, value);

    // ── Schema ───────────────────────────────────────────────────
    private static readonly string[] Migrations =
    [
        // 1 — everything the app needs
        """
        CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT);
        CREATE TABLE contacts (
            id INTEGER PRIMARY KEY, name TEXT, phone TEXT NOT NULL UNIQUE, email TEXT,
            custom1 TEXT, custom2 TEXT, custom3 TEXT, notes TEXT,
            opted_out INTEGER NOT NULL DEFAULT 0, opted_out_at TEXT, not_on_whatsapp INTEGER NOT NULL DEFAULT 0, checked_at TEXT,
            source TEXT NOT NULL DEFAULT 'manual', created_at TEXT NOT NULL DEFAULT (datetime('now','localtime')), updated_at TEXT);
        CREATE TABLE groups (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, color TEXT NOT NULL DEFAULT '#16a34a');
        CREATE TABLE contact_groups (contact_id INTEGER NOT NULL REFERENCES contacts(id) ON DELETE CASCADE, group_id INTEGER NOT NULL REFERENCES groups(id) ON DELETE CASCADE, PRIMARY KEY (contact_id, group_id));
        CREATE TABLE media (id INTEGER PRIMARY KEY, name TEXT NOT NULL, path TEXT NOT NULL, mime TEXT NOT NULL, size INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL DEFAULT (datetime('now','localtime')));
        CREATE TABLE templates (id INTEGER PRIMARY KEY, name TEXT NOT NULL, category TEXT NOT NULL DEFAULT 'General', body TEXT NOT NULL,
            media_id INTEGER REFERENCES media(id) ON DELETE SET NULL, uses INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL DEFAULT (datetime('now','localtime')), updated_at TEXT);
        CREATE TABLE campaigns (id INTEGER PRIMARY KEY, name TEXT NOT NULL, body TEXT NOT NULL, media_id INTEGER REFERENCES media(id) ON DELETE SET NULL,
            template_id INTEGER, audience TEXT, status TEXT NOT NULL DEFAULT 'running', scheduled_at TEXT, delay_min INTEGER NOT NULL DEFAULT 8, delay_max INTEGER NOT NULL DEFAULT 20,
            total INTEGER NOT NULL DEFAULT 0, skipped INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL DEFAULT (datetime('now','localtime')), started_at TEXT, finished_at TEXT);
        CREATE TABLE chats (jid TEXT PRIMARY KEY, phone TEXT, name TEXT, is_group INTEGER NOT NULL DEFAULT 0, unread INTEGER NOT NULL DEFAULT 0, last_preview TEXT, last_at TEXT);
        CREATE TABLE messages (
            id INTEGER PRIMARY KEY, chat_jid TEXT NOT NULL, direction TEXT NOT NULL CHECK (direction IN ('in','out')), wa_id TEXT,
            type TEXT NOT NULL DEFAULT 'text', body TEXT, media_path TEXT, media_mime TEXT, media_name TEXT,
            status TEXT NOT NULL DEFAULT 'queued', error TEXT, sent_by TEXT, campaign_id INTEGER REFERENCES campaigns(id) ON DELETE SET NULL, contact_id INTEGER,
            send_after TEXT, created_at TEXT NOT NULL DEFAULT (datetime('now','localtime')), sent_at TEXT);
        CREATE INDEX ix_messages_chat ON messages(chat_jid, id);
        CREATE INDEX ix_messages_queue ON messages(status, send_after);
        CREATE INDEX ix_messages_campaign ON messages(campaign_id, status);
        CREATE UNIQUE INDEX ux_messages_wa ON messages(wa_id) WHERE wa_id IS NOT NULL;
        CREATE TABLE autoreplies (id INTEGER PRIMARY KEY, keywords TEXT NOT NULL, match_type TEXT NOT NULL DEFAULT 'contains', reply TEXT NOT NULL,
            media_id INTEGER REFERENCES media(id) ON DELETE SET NULL, active INTEGER NOT NULL DEFAULT 1, hits INTEGER NOT NULL DEFAULT 0, last_hit_at TEXT, sort INTEGER NOT NULL DEFAULT 0);
        """,
    ];

    private static void Migrate(SqliteConnection c)
    {
        using var v = c.CreateCommand(); v.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(v.ExecuteScalar());
        for (var i = version; i < Migrations.Length; i++)
        {
            using var tx = c.BeginTransaction();
            Exec(c, Migrations[i]);
            Exec(c, $"PRAGMA user_version = {i + 1};");
            tx.Commit();
        }
    }
}
