namespace WhatsappBulk.Core;

public sealed class Template
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "General";
    public string Body { get; set; } = "";
    public long? MediaId { get; set; }
    public string? MediaName { get; set; }
    public long Uses { get; set; }
    public string? UpdatedAt { get; set; }

    public string Preview => MessageText.PlainPreview(Body, 110);
    public bool HasMedia => MediaId != null;
    public override string ToString() => Name;
}

public sealed record MediaItem(long Id, string Name, string Path, string Mime, long Size, string CreatedAt)
{
    public bool Exists => File.Exists(Path);
    public bool IsImage => Mime.StartsWith("image/");
    public string SizeText => Size switch { < 1024 => $"{Size} B", < 1024 * 1024 => $"{Size / 1024.0:0} KB", _ => $"{Size / 1048576.0:0.0} MB" };
}

public sealed class TemplateStore(Database db)
{
    private const string Select = "SELECT t.*, m.name AS media_name FROM templates t LEFT JOIN media m ON m.id = t.media_id";

    public List<Template> List(string search = "", string? category = null)
    {
        var q = "%" + search.Trim().Replace("%", "") + "%";
        return db.Rows($"{Select} WHERE (t.name LIKE $1 OR t.body LIKE $1) AND ($2 IS NULL OR t.category = $2) ORDER BY t.category COLLATE NOCASE, t.name COLLATE NOCASE", q, category)
            .Select(Map).ToList();
    }

    public Template? Get(long id) => db.Rows($"{Select} WHERE t.id = $1", id).Select(Map).FirstOrDefault();

    public List<string> Categories() => db.Rows("SELECT DISTINCT category FROM templates ORDER BY category COLLATE NOCASE").Select(r => (string)r["category"]!).ToList();

    public long Save(Template t)
    {
        t.Body = MessageText.Lines(t.Body);
        var name = t.Name.Trim();
        if (name.Length == 0) throw new ArgumentException("Give the template a name.");
        if (t.Body.Trim().Length == 0 && t.MediaId == null) throw new ArgumentException("Type the message (or attach a file).");
        if (t.Body.Length > MessageText.MaxLength) throw new ArgumentException($"WhatsApp allows up to {MessageText.MaxLength:N0} characters in one message.");
        var cat = string.IsNullOrWhiteSpace(t.Category) ? "General" : t.Category.Trim();
        if (t.Id == 0)
            t.Id = db.Insert("INSERT INTO templates (name, category, body, media_id) VALUES ($1, $2, $3, $4)", name, cat, t.Body, t.MediaId);
        else
            db.Exec("UPDATE templates SET name = $1, category = $2, body = $3, media_id = $4, updated_at = datetime('now','localtime') WHERE id = $5", name, cat, t.Body, t.MediaId, t.Id);
        return t.Id;
    }

    public long Duplicate(long id)
    {
        var t = Get(id) ?? throw new ArgumentException("That template is gone.");
        t.Id = 0;
        t.Name = t.Name + " (copy)";
        return Save(t);
    }

    public void Delete(long id) => db.Exec("DELETE FROM templates WHERE id = $1", id);
    public void CountUse(long id) => db.Exec("UPDATE templates SET uses = uses + 1 WHERE id = $1", id);

    private static Template Map(Dictionary<string, object?> r) => new()
    {
        Id = Convert.ToInt64(r["id"]),
        Name = (string)r["name"]!,
        Category = (string)r["category"]!,
        Body = (string)r["body"]!,
        MediaId = r["media_id"] is { } m ? Convert.ToInt64(m) : null,
        MediaName = r["media_name"] as string,
        Uses = Convert.ToInt64(r["uses"]),
        UpdatedAt = r["updated_at"] as string ?? r["created_at"] as string,
    };
}

/// <summary>Files kept for sending (photos, PDFs…). Each is copied into the data folder, so it still works if the original moves.</summary>
public sealed class MediaStore(Database db, AppPaths paths)
{
    /// <summary>WhatsApp's limit for a sent file (documents); photos are compressed by WhatsApp anyway.</summary>
    public const long MaxBytes = 100L * 1024 * 1024;

    public MediaItem Add(string sourceFile)
    {
        var info = new FileInfo(sourceFile);
        if (!info.Exists) throw new ArgumentException("That file is not there any more.");
        if (info.Length > MaxBytes) throw new ArgumentException("WhatsApp sends files up to 100 MB.");
        var dir = Path.Combine(paths.Media, "library");
        Directory.CreateDirectory(dir);
        var safe = string.Concat(Path.GetFileNameWithoutExtension(info.Name).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (safe.Length > 60) safe = safe[..60];
        var dest = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}-{safe}{info.Extension.ToLowerInvariant()}");
        File.Copy(info.FullName, dest);
        var mime = Mime(info.Extension);
        var id = db.Insert("INSERT INTO media (name, path, mime, size) VALUES ($1, $2, $3, $4)", info.Name, dest, mime, info.Length);
        return Get(id)!;
    }

    public MediaItem? Get(long id) => db.Rows("SELECT * FROM media WHERE id = $1", id).Select(Map).FirstOrDefault();
    public List<MediaItem> List() => db.Rows("SELECT * FROM media ORDER BY id DESC").Select(Map).ToList();

    public void Delete(long id)
    {
        if (Get(id) is { } m) { db.Exec("DELETE FROM media WHERE id = $1", id); try { File.Delete(m.Path); } catch { } }
    }

    public void Rename(long id, string name) { if (name.Trim().Length > 0) db.Exec("UPDATE media SET name = $1 WHERE id = $2", name.Trim(), id); }

    private static MediaItem Map(Dictionary<string, object?> r) =>
        new(Convert.ToInt64(r["id"]), (string)r["name"]!, (string)r["path"]!, (string)r["mime"]!, Convert.ToInt64(r["size"]), (string)r["created_at"]!);

    public static string Mime(string ext) => ext.ToLowerInvariant().TrimStart('.') switch
    {
        "jpg" or "jpeg" => "image/jpeg",
        "png" => "image/png",
        "webp" => "image/webp",
        "gif" => "image/gif",
        "mp4" => "video/mp4",
        "3gp" => "video/3gpp",
        "mp3" => "audio/mpeg",
        "ogg" or "opus" => "audio/ogg",
        "m4a" => "audio/mp4",
        "pdf" => "application/pdf",
        "doc" => "application/msword",
        "docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "xls" => "application/vnd.ms-excel",
        "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "ppt" => "application/vnd.ms-powerpoint",
        "pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        "txt" => "text/plain",
        "csv" => "text/csv",
        "zip" => "application/zip",
        "apk" => "application/vnd.android.package-archive",
        _ => "application/octet-stream",
    };
}
