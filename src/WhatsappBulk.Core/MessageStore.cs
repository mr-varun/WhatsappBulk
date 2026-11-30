namespace WhatsappBulk.Core;

/// <summary>Saves what the engine reports (incoming messages, ticks) into chats / messages.</summary>
public sealed class MessageStore(Database db)
{
    private static readonly string[] Ignored = ["status@broadcast"];

    public static string TypeLabel(string t) => t switch
    {
        "image" => "📷 Photo", "document" => "📄 Document", "video" => "🎬 Video", "audio" => "🎤 Voice message",
        "sticker" => "Sticker", "location" => "📍 Location", "contact" => "👤 Contact", _ => "Message",
    };

    /// <summary>Returns the new message id, or 0 when it was a duplicate / ignored.</summary>
    public long RecordIncoming(IncomingMessage m)
    {
        if (Ignored.Contains(m.Jid) || m.Jid.EndsWith("@newsletter")) return 0;
        if (db.Long("SELECT COUNT(*) FROM messages WHERE wa_id = $1", m.WaId) > 0) return 0;
        var isGroup = m.Jid.EndsWith("@g.us");
        var phone = isGroup ? null : Phones.Normalize(m.Jid);
        var at = DateTimeOffset.FromUnixTimeSeconds(m.Ts).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        var known = phone is null ? null : db.Scalar("SELECT name FROM contacts WHERE phone = $1", phone) as string;
        db.Exec("""
            INSERT INTO chats (jid, phone, name, is_group) VALUES ($1, $2, $3, $4)
            ON CONFLICT(jid) DO UPDATE SET name = COALESCE(chats.name, excluded.name)
            """, m.Jid, phone, known ?? (string.IsNullOrWhiteSpace(m.Name) ? null : m.Name), isGroup ? 1 : 0);
        var id = db.Insert("""
            INSERT INTO messages (chat_jid, direction, wa_id, type, body, media_path, media_mime, media_name, status, sent_by, sent_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
            """, m.Jid, m.FromMe ? "out" : "in", m.WaId, m.Type, string.IsNullOrEmpty(m.Text) ? null : m.Text, m.MediaPath, m.Mime, m.FileName,
            m.FromMe ? "sent" : "received", m.FromMe ? "phone" : null, at);
        var preview = string.IsNullOrEmpty(m.Text) ? TypeLabel(m.Type) : m.Text;
        db.Exec("UPDATE chats SET last_at = $1, last_preview = $2, unread = unread + $3 WHERE jid = $4",
            at, preview.Length > 200 ? preview[..200] : preview, m.FromMe ? 0 : 1, m.Jid);
        return id;
    }

    public void RecordAck(string waId, string status)
    {
        var st = status switch { "delivered" => "delivered", "read" or "played" => "read", _ => null };
        if (st is null) return;
        db.Exec("UPDATE messages SET status = $1 WHERE wa_id = $2 AND direction = 'out' AND status <> 'read'", st, waId);
    }
}
