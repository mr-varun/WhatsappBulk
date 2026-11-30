using WhatsappBulk.Core;

namespace WhatsappBulk.Core.Tests;

public class PhonesTests
{
    [Theory]
    [InlineData("98450 12345", "919845012345")]
    [InlineData("+91 98450-12345", "919845012345")]
    [InlineData("09845012345", "919845012345")]
    [InlineData("919845012345", "919845012345")]
    [InlineData("0044 7700 900123", "447700900123")]
    [InlineData("919845012345@s.whatsapp.net", "919845012345")]
    [InlineData("919845012345:12@s.whatsapp.net", "919845012345")]
    [InlineData("12345", "")]
    [InlineData("", "")]
    public void Normalize(string raw, string expected) => Assert.Equal(expected, Phones.Normalize(raw));

    [Fact]
    public void Pretty() => Assert.Equal("+91 98450 12345", Phones.Pretty("9845012345"));
}

public sealed class DatabaseTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wb-test-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void CreatesSchemaAndKeepsSettings()
    {
        var paths = new AppPaths(_dir);
        var db = new Database(paths.Database);
        db.SetSetting("theme", "dark");
        Assert.Equal("dark", new Database(paths.Database).Setting("theme"));        // reopen: schema not recreated, data kept
        Assert.Equal(1L, db.Long("PRAGMA user_version"));
        foreach (var t in new[] { "contacts", "groups", "contact_groups", "templates", "media", "campaigns", "chats", "messages", "autoreplies" })
            Assert.Equal(1L, db.Long("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $1", t));
    }

    [Fact]
    public void RecordsIncomingMessagesOnceAndTicks()
    {
        var db = new Database(new AppPaths(_dir).Database);
        var store = new MessageStore(db);
        var m = new IncomingMessage("919800000001@s.whatsapp.net", "ABC1", false, "Ravi", null, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), "text", "Hello", null, null, null);
        Assert.True(store.RecordIncoming(m) > 0);
        Assert.Equal(0, store.RecordIncoming(m));                                  // duplicate ignored
        Assert.Equal(1L, db.Long("SELECT unread FROM chats WHERE jid = $1", m.Jid));
        Assert.Equal("Ravi", db.Scalar("SELECT name FROM chats WHERE jid = $1", m.Jid));
        db.Exec("INSERT INTO messages (chat_jid, direction, wa_id, status) VALUES ($1, 'out', 'OUT1', 'sent')", m.Jid);
        store.RecordAck("OUT1", "delivered"); store.RecordAck("OUT1", "read"); store.RecordAck("OUT1", "delivered");
        Assert.Equal("read", db.Scalar("SELECT status FROM messages WHERE wa_id = 'OUT1'"));
    }
}

/// <summary>Real engine (node + Baileys) — needs node and internet; set WB_SKIP_ENGINE=1 to skip.</summary>
public sealed class EngineTests : IAsyncDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wb-engine-" + Guid.NewGuid().ToString("N"));
    private EngineClient? _engine;

    public async ValueTask DisposeAsync()
    {
        if (_engine is not null) await _engine.DisposeAsync();
        await Task.Delay(300);
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public async Task EngineStartsAndShowsAQrCode()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("WB_SKIP_ENGINE") == "1", "engine test skipped");
        Assert.SkipWhen(EngineClient.Locate() is null, "engine folder not found");
        _engine = new EngineClient(new AppPaths(_dir));
        var qr = new TaskCompletionSource<EngineState>();
        _engine.StateChanged += s => { if (s.Status == "qr" && s.Qr is not null) qr.TrySetResult(s); };
        await _engine.StartAsync();
        Assert.Equal("4.0.0", _engine.EngineVersion);
        var done = await Task.WhenAny(qr.Task, Task.Delay(TimeSpan.FromSeconds(60)));
        Assert.True(done == qr.Task, "no QR code from WhatsApp within 60 s");
        Assert.StartsWith("2@", (await qr.Task).Qr);
        var err = await Assert.ThrowsAsync<EngineException>(() => _engine.CallAsync("send", new { phone = "919800000001", text = "x" }));
        Assert.Contains("not connected", err.Message);                            // nothing can be sent before linking
    }
}
