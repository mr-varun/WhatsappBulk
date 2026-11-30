using Microsoft.Data.Sqlite;

namespace WhatsappBulk.Core;

public sealed class Contact
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string Custom1 { get; set; } = "";
    public string Custom2 { get; set; } = "";
    public string Custom3 { get; set; } = "";
    public string Notes { get; set; } = "";
    public bool OptedOut { get; set; }
    public bool NotOnWhatsApp { get; set; }
    public string? CheckedAt { get; set; }
    public string Source { get; set; } = "manual";
    public string CreatedAt { get; set; } = "";
    public string GroupNames { get; set; } = "";

    // For lists
    public string DisplayName => Name.Length > 0 ? Name : Phones.Pretty(Phone);
    public string PhonePretty => Phones.Pretty(Phone);
    public string Initials
    {
        get
        {
            var parts = Name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(p => char.IsLetter(p[0])).ToArray();
            return parts.Length switch { 0 => "#", 1 => parts[0][..1].ToUpperInvariant(), _ => (parts[0][..1] + parts[^1][..1]).ToUpperInvariant() };
        }
    }
    public string StatusText => OptedOut ? "Opted out" : NotOnWhatsApp ? "Not on WhatsApp" : CheckedAt != null ? "On WhatsApp" : "";
    public bool CanMessage => !OptedOut && !NotOnWhatsApp;
    public override string ToString() => DisplayName;
}

public sealed record ContactGroup(long Id, string Name, string Color, long Count);

/// <summary>Which contacts a list shows.</summary>
public enum ContactView { All, NoGroup, OptedOut, NotOnWhatsApp, Unchecked, Group }

public sealed record ContactFilter(ContactView View = ContactView.All, long GroupId = 0, string Search = "");

public sealed record ImportRow(string Name, string Phone, string Email = "", string Custom1 = "", string Custom2 = "", string Custom3 = "", string Notes = "");

public sealed record ImportResult(int Added, int Updated, int Unchanged, int Invalid, int Duplicates)
{
    public int Total => Added + Updated + Unchanged + Invalid + Duplicates;
    public override string ToString()
    {
        var parts = new List<string> { $"{Added:N0} added" };
        if (Updated > 0) parts.Add($"{Updated:N0} updated");
        if (Unchanged > 0) parts.Add($"{Unchanged:N0} already saved");
        if (Duplicates > 0) parts.Add($"{Duplicates:N0} repeated in the file");
        if (Invalid > 0) parts.Add($"{Invalid:N0} without a valid number");
        return string.Join(", ", parts);
    }
}

/// <summary>Contacts and contact groups.</summary>
public sealed class ContactStore(Database db)
{
    private const string Select = """
        SELECT c.*, (SELECT group_concat(g.name, ', ') FROM contact_groups cg JOIN groups g ON g.id = cg.group_id WHERE cg.contact_id = c.id) AS group_names
        FROM contacts c
        """;

    // ── Reading ──────────────────────────────────────────────────
    public List<Contact> List(ContactFilter f)
    {
        var (where, args) = Where(f);
        return db.Rows($"{Select} WHERE {where} ORDER BY CASE WHEN c.name IS NULL OR c.name = '' THEN 1 ELSE 0 END, c.name COLLATE NOCASE, c.phone", args.ToArray()).Select(Map).ToList();
    }

    public long Count(ContactFilter f)
    {
        var (where, args) = Where(f);
        return db.Long($"SELECT COUNT(*) FROM contacts c WHERE {where}", args.ToArray());
    }

    public Contact? Get(long id) => db.Rows($"{Select} WHERE c.id = $1", id).Select(Map).FirstOrDefault();
    public Contact? ByPhone(string phone) => db.Rows($"{Select} WHERE c.phone = $1", Phones.Normalize(phone)).Select(Map).FirstOrDefault();
    public List<long> GroupIdsOf(long contactId) => db.Rows("SELECT group_id FROM contact_groups WHERE contact_id = $1", contactId).Select(r => Convert.ToInt64(r["group_id"])).ToList();

    private static (string, List<object?>) Where(ContactFilter f)
    {
        var w = new List<string> { "1=1" };
        var args = new List<object?>();
        switch (f.View)
        {
            case ContactView.NoGroup: w.Add("NOT EXISTS (SELECT 1 FROM contact_groups cg WHERE cg.contact_id = c.id)"); break;
            case ContactView.OptedOut: w.Add("c.opted_out = 1"); break;
            case ContactView.NotOnWhatsApp: w.Add("c.not_on_whatsapp = 1"); break;
            case ContactView.Unchecked: w.Add("c.checked_at IS NULL"); break;
            case ContactView.Group:
                args.Add(f.GroupId);
                w.Add($"EXISTS (SELECT 1 FROM contact_groups cg WHERE cg.contact_id = c.id AND cg.group_id = ${args.Count})");
                break;
        }
        var q = f.Search.Trim();
        if (q.Length > 0)
        {
            args.Add("%" + q.Replace("%", "").Replace("_", "") + "%");
            var n = args.Count;
            var digits = new string(q.Where(char.IsDigit).ToArray());
            var phoneClause = "";
            if (digits.Length >= 3) { args.Add("%" + digits + "%"); phoneClause = $" OR c.phone LIKE ${args.Count}"; }
            w.Add($"(c.name LIKE ${n} OR c.email LIKE ${n} OR c.custom1 LIKE ${n} OR c.custom2 LIKE ${n} OR c.custom3 LIKE ${n} OR c.notes LIKE ${n}{phoneClause})");
        }
        return (string.Join(" AND ", w), args);
    }

    private static Contact Map(Dictionary<string, object?> r) => new()
    {
        Id = Convert.ToInt64(r["id"]),
        Name = r["name"] as string ?? "",
        Phone = r["phone"] as string ?? "",
        Email = r["email"] as string ?? "",
        Custom1 = r["custom1"] as string ?? "",
        Custom2 = r["custom2"] as string ?? "",
        Custom3 = r["custom3"] as string ?? "",
        Notes = r["notes"] as string ?? "",
        OptedOut = Convert.ToInt64(r["opted_out"]) == 1,
        NotOnWhatsApp = Convert.ToInt64(r["not_on_whatsapp"]) == 1,
        CheckedAt = r["checked_at"] as string,
        Source = r["source"] as string ?? "manual",
        CreatedAt = r["created_at"] as string ?? "",
        GroupNames = r.TryGetValue("group_names", out var g) ? g as string ?? "" : "",
    };

    // ── Saving ───────────────────────────────────────────────────
    /// <summary>Adds or updates one contact; returns its id. Throws <see cref="ArgumentException"/> with a message for the user.</summary>
    public long Save(Contact c, IEnumerable<long>? groupIds = null)
    {
        var phone = Phones.Normalize(c.Phone);
        if (phone == "") throw new ArgumentException("Type a valid mobile number (10 digits, or with the country code).");
        var other = db.Scalar("SELECT id FROM contacts WHERE phone = $1 AND id <> $2", phone, c.Id);
        if (other != null) throw new ArgumentException($"{Phones.Pretty(phone)} is already saved as another contact.");

        using var con = db.Open();
        using var tx = con.BeginTransaction();
        if (c.Id == 0)
        {
            Database.Exec(con, "INSERT INTO contacts (name, phone, email, custom1, custom2, custom3, notes, opted_out, source) VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9)",
                Clean(c.Name), phone, Clean(c.Email), Clean(c.Custom1), Clean(c.Custom2), Clean(c.Custom3), Clean(c.Notes), c.OptedOut ? 1 : 0, c.Source);
            c.Id = LastId(con);
        }
        else
        {
            // A changed number has not been checked yet.
            Database.Exec(con, """
                UPDATE contacts SET name=$1, email=$3, custom1=$4, custom2=$5, custom3=$6, notes=$7,
                    opted_out=$8, opted_out_at = CASE WHEN $8 = 1 AND opted_out = 0 THEN datetime('now','localtime') WHEN $8 = 0 THEN NULL ELSE opted_out_at END,
                    checked_at = CASE WHEN phone = $2 THEN checked_at ELSE NULL END, not_on_whatsapp = CASE WHEN phone = $2 THEN not_on_whatsapp ELSE 0 END,
                    phone=$2, updated_at=datetime('now','localtime') WHERE id=$9
                """, Clean(c.Name), phone, Clean(c.Email), Clean(c.Custom1), Clean(c.Custom2), Clean(c.Custom3), Clean(c.Notes), c.OptedOut ? 1 : 0, c.Id);
        }
        if (groupIds != null)
        {
            Database.Exec(con, "DELETE FROM contact_groups WHERE contact_id = $1", c.Id);
            foreach (var g in groupIds.Distinct()) Database.Exec(con, "INSERT OR IGNORE INTO contact_groups (contact_id, group_id) VALUES ($1, $2)", c.Id, g);
        }
        tx.Commit();
        c.Phone = phone;
        return c.Id;
    }

    public int Delete(IEnumerable<long> ids) => InChunks(ids, (con, part) => Database.Exec(con, $"DELETE FROM contacts WHERE id IN ({part})"));

    public int SetOptedOut(IEnumerable<long> ids, bool optedOut) => InChunks(ids, (con, part) => Database.Exec(con,
        optedOut ? $"UPDATE contacts SET opted_out = 1, opted_out_at = COALESCE(opted_out_at, datetime('now','localtime')) WHERE id IN ({part})"
                 : $"UPDATE contacts SET opted_out = 0, opted_out_at = NULL WHERE id IN ({part})"));

    /// <summary>Marks a number as opted out (STOP reply) — adds it as a contact if it is new.</summary>
    public void OptOutPhone(string phone)
    {
        phone = Phones.Normalize(phone);
        if (phone == "") return;
        db.Exec("""
            INSERT INTO contacts (phone, opted_out, opted_out_at, source) VALUES ($1, 1, datetime('now','localtime'), 'stop')
            ON CONFLICT(phone) DO UPDATE SET opted_out = 1, opted_out_at = COALESCE(opted_out_at, datetime('now','localtime'))
            """, phone);
    }

    public int AddToGroup(IEnumerable<long> ids, long groupId) => InChunks(ids, (con, part) =>
        Database.Exec(con, $"INSERT OR IGNORE INTO contact_groups (contact_id, group_id) SELECT id, $1 FROM contacts WHERE id IN ({part})", groupId));

    public int RemoveFromGroup(IEnumerable<long> ids, long groupId) => InChunks(ids, (con, part) =>
        Database.Exec(con, $"DELETE FROM contact_groups WHERE group_id = $1 AND contact_id IN ({part})", groupId));

    /// <summary>Saves the result of a WhatsApp number check.</summary>
    public void MarkChecked(IEnumerable<(string Phone, bool Exists)> results)
    {
        using var con = db.Open();
        using var tx = con.BeginTransaction();
        foreach (var (phone, exists) in results)
            Database.Exec(con, "UPDATE contacts SET not_on_whatsapp = $1, checked_at = datetime('now','localtime') WHERE phone = $2", exists ? 0 : 1, phone);
        tx.Commit();
    }

    /// <summary>Adds many contacts at once (one transaction). Existing numbers are kept, or filled in / updated when <paramref name="updateExisting"/>.</summary>
    public ImportResult Import(IEnumerable<ImportRow> rows, long? groupId, bool updateExisting, string source)
    {
        int added = 0, updated = 0, unchanged = 0, invalid = 0, dupes = 0;
        var seen = new HashSet<string>();
        using var con = db.Open();
        using var tx = con.BeginTransaction();
        foreach (var r in rows)
        {
            var phone = Phones.Normalize(r.Phone);
            if (phone == "") { invalid++; continue; }
            if (!seen.Add(phone)) { dupes++; continue; }
            var existing = ScalarLong(con, "SELECT id FROM contacts WHERE phone = $1", phone);
            long id;
            if (existing == null)
            {
                Database.Exec(con, "INSERT INTO contacts (name, phone, email, custom1, custom2, custom3, notes, source) VALUES ($1,$2,$3,$4,$5,$6,$7,$8)",
                    Clean(r.Name), phone, Clean(r.Email), Clean(r.Custom1), Clean(r.Custom2), Clean(r.Custom3), Clean(r.Notes), source);
                id = LastId(con);
                added++;
            }
            else
            {
                id = existing.Value;
                // Update: new values win. Otherwise only empty fields are filled in.
                var sql = updateExisting
                    ? """
                      UPDATE contacts SET name = COALESCE(NULLIF($1,''), name), email = COALESCE(NULLIF($2,''), email), custom1 = COALESCE(NULLIF($3,''), custom1),
                          custom2 = COALESCE(NULLIF($4,''), custom2), custom3 = COALESCE(NULLIF($5,''), custom3), notes = COALESCE(NULLIF($6,''), notes), updated_at = datetime('now','localtime')
                      WHERE id = $7 AND (COALESCE(name,'') <> COALESCE(NULLIF($1,''), name, '') OR COALESCE(email,'') <> COALESCE(NULLIF($2,''), email, '')
                          OR COALESCE(custom1,'') <> COALESCE(NULLIF($3,''), custom1, '') OR COALESCE(custom2,'') <> COALESCE(NULLIF($4,''), custom2, '')
                          OR COALESCE(custom3,'') <> COALESCE(NULLIF($5,''), custom3, '') OR COALESCE(notes,'') <> COALESCE(NULLIF($6,''), notes, ''))
                      """
                    : """
                      UPDATE contacts SET name = CASE WHEN COALESCE(name,'') = '' THEN NULLIF($1,'') ELSE name END, email = CASE WHEN COALESCE(email,'') = '' THEN NULLIF($2,'') ELSE email END,
                          custom1 = CASE WHEN COALESCE(custom1,'') = '' THEN NULLIF($3,'') ELSE custom1 END, custom2 = CASE WHEN COALESCE(custom2,'') = '' THEN NULLIF($4,'') ELSE custom2 END,
                          custom3 = CASE WHEN COALESCE(custom3,'') = '' THEN NULLIF($5,'') ELSE custom3 END, notes = CASE WHEN COALESCE(notes,'') = '' THEN NULLIF($6,'') ELSE notes END,
                          updated_at = datetime('now','localtime')
                      WHERE id = $7 AND ((COALESCE(name,'') = '' AND $1 <> '') OR (COALESCE(email,'') = '' AND $2 <> '') OR (COALESCE(custom1,'') = '' AND $3 <> '')
                          OR (COALESCE(custom2,'') = '' AND $4 <> '') OR (COALESCE(custom3,'') = '' AND $5 <> '') OR (COALESCE(notes,'') = '' AND $6 <> ''))
                      """;
                var n = Database.Exec(con, sql, r.Name.Trim(), r.Email.Trim(), r.Custom1.Trim(), r.Custom2.Trim(), r.Custom3.Trim(), r.Notes.Trim(), id);
                if (n > 0) updated++; else unchanged++;
            }
            if (groupId is { } g) Database.Exec(con, "INSERT OR IGNORE INTO contact_groups (contact_id, group_id) VALUES ($1, $2)", id, g);
        }
        tx.Commit();
        return new ImportResult(added, updated, unchanged, invalid, dupes);
    }

    // ── Groups ───────────────────────────────────────────────────
    public List<ContactGroup> Groups() => db.Rows("""
        SELECT g.id, g.name, g.color, (SELECT COUNT(*) FROM contact_groups cg WHERE cg.group_id = g.id) AS n FROM groups g ORDER BY g.name COLLATE NOCASE
        """).Select(r => new ContactGroup(Convert.ToInt64(r["id"]), (string)r["name"]!, (string)r["color"]!, Convert.ToInt64(r["n"]))).ToList();

    public long CreateGroup(string name, string? color = null)
    {
        name = CleanName(name);
        if (db.Scalar("SELECT id FROM groups WHERE name = $1", name) is { } id) return Convert.ToInt64(id);
        return db.Insert("INSERT INTO groups (name, color) VALUES ($1, $2)", name, color ?? GroupColors[(int)(db.Long("SELECT COUNT(*) FROM groups") % GroupColors.Length)]);
    }

    public void RenameGroup(long id, string name)
    {
        name = CleanName(name);
        if (db.Scalar("SELECT id FROM groups WHERE name = $1 AND id <> $2", name, id) != null) throw new ArgumentException($"There is already a group called “{name}”.");
        db.Exec("UPDATE groups SET name = $1 WHERE id = $2", name, id);
    }

    public void SetGroupColor(long id, string color) => db.Exec("UPDATE groups SET color = $1 WHERE id = $2", color, id);

    /// <summary>Deletes a group. Its contacts stay unless <paramref name="withContacts"/> (then only the ones in no other group are deleted).</summary>
    public void DeleteGroup(long id, bool withContacts = false)
    {
        using var con = db.Open();
        using var tx = con.BeginTransaction();
        if (withContacts)
            Database.Exec(con, """
                DELETE FROM contacts WHERE id IN (SELECT contact_id FROM contact_groups WHERE group_id = $1)
                  AND id NOT IN (SELECT contact_id FROM contact_groups WHERE group_id <> $1)
                """, id);
        Database.Exec(con, "DELETE FROM groups WHERE id = $1", id);
        tx.Commit();
    }

    public static readonly string[] GroupColors = ["#16a34a", "#2563eb", "#db2777", "#ea580c", "#7c3aed", "#0891b2", "#ca8a04", "#dc2626", "#4b5563"];

    private static string CleanName(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Type a name for the group.");
        return name.Length > 60 ? name[..60] : name;
    }

    // ── Helpers ──────────────────────────────────────────────────
    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    private static long LastId(SqliteConnection con) { using var cmd = con.CreateCommand(); cmd.CommandText = "SELECT last_insert_rowid()"; return Convert.ToInt64(cmd.ExecuteScalar()); }
    private static long? ScalarLong(SqliteConnection con, string sql, params object?[] args)
    {
        using var cmd = con.CreateCommand(); cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + (i + 1), args[i] ?? DBNull.Value);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToInt64(v);
    }

    /// <summary>Runs an "… IN (ids)" statement in parts of 500 ids (ids are numbers, so they go into the SQL safely).</summary>
    private int InChunks(IEnumerable<long> ids, Func<SqliteConnection, string, int> run)
    {
        var all = ids.Distinct().ToList();
        if (all.Count == 0) return 0;
        using var con = db.Open();
        using var tx = con.BeginTransaction();
        var n = 0;
        foreach (var part in all.Chunk(500)) n += run(con, string.Join(",", part));
        tx.Commit();
        return n;
    }
}
