using System.Text;
using WhatsappBulk.Core;

namespace WhatsappBulk.Core.Tests;

public sealed class ContactsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wb-contacts-" + Guid.NewGuid().ToString("N"));
    private readonly ContactStore _store;
    private readonly Database _db;

    public ContactsTests() { _db = new Database(new AppPaths(_dir).Database); _store = new ContactStore(_db); }
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void SaveSearchAndGroups()
    {
        var g = _store.CreateGroup("Students");
        Assert.Equal(g, _store.CreateGroup("students"));                          // same name, any case = same group
        var id = _store.Save(new Contact { Name = "Ravi Kumar", Phone = "98450 12345", Custom1 = "DCA" }, [g]);
        _store.Save(new Contact { Name = "Asha", Phone = "+91 98450-54321" });
        Assert.Equal("919845012345", _store.Get(id)!.Phone);
        Assert.Equal("Students", _store.Get(id)!.GroupNames);
        Assert.Equal("RK", _store.Get(id)!.Initials);

        Assert.Throws<ArgumentException>(() => _store.Save(new Contact { Name = "Copy", Phone = "9845012345" }));   // number already saved
        Assert.Throws<ArgumentException>(() => _store.Save(new Contact { Name = "Bad", Phone = "123" }));

        Assert.Single(_store.List(new ContactFilter(Search: "ravi")));
        Assert.Single(_store.List(new ContactFilter(Search: "54321")));
        Assert.Single(_store.List(new ContactFilter(Search: "dca")));
        Assert.Single(_store.List(new ContactFilter(ContactView.Group, g)));
        Assert.Single(_store.List(new ContactFilter(ContactView.NoGroup)));
        Assert.Equal(2, _store.List(new ContactFilter(ContactView.Unchecked)).Count);

        _store.MarkChecked([("919845012345", true), ("919845054321", false)]);
        Assert.Single(_store.List(new ContactFilter(ContactView.NotOnWhatsApp)));
        Assert.Equal("On WhatsApp", _store.Get(id)!.StatusText);

        _store.SetOptedOut([id], true);
        Assert.False(_store.Get(id)!.CanMessage);
        _store.OptOutPhone("9811111111");                                         // STOP from a new number: saved as opted out
        Assert.Equal(2, _store.Count(new ContactFilter(ContactView.OptedOut)));

        _store.DeleteGroup(g, withContacts: true);
        Assert.Null(_store.Get(id));
        Assert.Empty(_store.Groups());
    }

    [Fact]
    public void ImportAddsUpdatesAndSkips()
    {
        var g = _store.CreateGroup("Batch A");
        _store.Save(new Contact { Name = "", Phone = "9845012345" });
        var rows = new List<ImportRow>
        {
            new("Ravi", "9845012345", Email: "ravi@example.com"),   // existing, name was empty → filled in
            new("Asha", "9845054321"),
            new("Asha again", "+91 98450 54321"),                   // same number twice in the file
            new("No number", "12"),
        };
        var r = _store.Import(rows, g, updateExisting: false, "csv");
        Assert.Equal((1, 1, 0, 1, 1), (r.Added, r.Updated, r.Unchanged, r.Invalid, r.Duplicates));
        Assert.Equal("Ravi", _store.ByPhone("9845012345")!.Name);
        Assert.Equal(2L, _store.Groups()[0].Count);

        var again = _store.Import([new ImportRow("Ravi K", "9845012345")], null, updateExisting: false, "csv");
        Assert.Equal(1, again.Unchanged);                                         // name already there, kept
        Assert.Equal("Ravi", _store.ByPhone("9845012345")!.Name);
        var update = _store.Import([new ImportRow("Ravi K", "9845012345")], null, updateExisting: true, "csv");
        Assert.Equal(1, update.Updated);
        Assert.Equal("Ravi K", _store.ByPhone("9845012345")!.Name);
    }

    [Fact]
    public void DetectsColumnsFromHeadingsOrValues()
    {
        var csv = "Sl No,Student Name,Mobile Number,Course\n1,Ravi Kumar,98450 12345,DCA\n2,Asha,9845054321,Tally\n";
        var plan = new ImportPlan(TableFile.ParseCsv(csv));
        Assert.True(plan.HasHeader);
        Assert.Equal(1, plan.Columns[ImportField.Name]);
        Assert.Equal(2, plan.Columns[ImportField.Phone]);
        plan.Columns[ImportField.Custom1] = 3;
        var rows = plan.Rows();
        Assert.Equal(2, rows.Count);
        Assert.Equal(("Ravi Kumar", "98450 12345", "DCA"), (rows[0].Name, rows[0].Phone, rows[0].Custom1));

        var bare = new ImportPlan(TableFile.ParseCsv("9845012345;Ravi\n9845054321;Asha"));   // no headings, semicolons
        Assert.False(bare.HasHeader);
        Assert.Equal(0, bare.Columns[ImportField.Phone]);
        Assert.Equal(1, bare.Columns[ImportField.Name]);

        var split = new ImportPlan(TableFile.ParseCsv("First Name,Last Name,Phone\nRavi,Kumar,9845012345"));
        Assert.Equal("Ravi Kumar", split.Rows()[0].Name);
    }

    [Fact]
    public void ParsesPastedLists()
    {
        // \r line breaks: what a WinUI TextBox gives
        var rows = ImportPlan.ParsePasted("Ravi Kumar 98450 12345\r9845054321, Asha\r\n+91 98111 22222\n\r9845000001 9845000002\rhello");
        Assert.Equal(["Ravi Kumar", "Asha", "", "", "", "hello"], rows.Select(r => r.Name));
        Assert.Equal(["919845012345", "919845054321", "919811122222", "919845000001", "919845000002", ""], rows.Select(r => Phones.Normalize(r.Phone)));
    }

    [Fact]
    public void CsvAndExcelRoundTrip()
    {
        Directory.CreateDirectory(_dir);
        var header = new[] { "Name", "Phone", "Note" };
        var data = new List<string?[]> { new[] { "Ravi, Kumar", "919845012345", "says \"hi\"" }, new[] { "ರವಿ", "919845054321", "=SUM(A1)" } };
        foreach (var ext in new[] { ".csv", ".xlsx" })
        {
            var f = Path.Combine(_dir, "t" + ext);
            TableFile.Write(f, header, data);
            var back = TableFile.Read(f);
            Assert.Equal(3, back.Count);
            Assert.Equal("Ravi, Kumar", back[1][0]);
            Assert.Equal("919845012345", back[1][1]);                             // every digit kept
            Assert.Equal("says \"hi\"", back[1][2]);
            Assert.Equal("ರವಿ", back[2][0]);
            Assert.Equal(ext == ".csv" ? "'=SUM(A1)" : "=SUM(A1)", back[2][2]); // CSV: formulas made harmless
        }
        // Windows-1252 CSV (old Excel "CSV" save) still reads
        var latin = Encoding.Latin1.GetBytes("Name,Phone\nJosé,9845012345\n");
        Assert.Equal("José", TableFile.ReadCsv(latin)[1][0]);
    }
}

public class MessageTextTests
{
    private static readonly Contact Ravi = new() { Name = "Ravi Kumar", Phone = "919845012345", Custom1 = "DCA" };

    [Fact]
    public void FillsFieldsAndFallbacks()
    {
        var now = new DateTime(2026, 11, 30, 15, 5, 0);
        Assert.Equal("Hi Ravi, your DCA course · 30-11-2026", MessageText.Render("Hi {first_name}, your {{custom1}} course · {date}", Ravi, now: now));
        Assert.Equal("Dear friend", MessageText.Render("Dear {name|friend}", new Contact { Phone = "919800000000" }));
        Assert.Equal("Dear Ravi Kumar", MessageText.Render("Dear {name|friend}", Ravi));
        Assert.Equal("Price {x} stays", MessageText.Render("Price {x} stays", Ravi));
        Assert.Equal(["email"], MessageText.MissingFields("Hi {name}, mail {email}", Ravi));
    }

    [Fact]
    public void PicksVariations()
    {
        var seen = new HashSet<string>();
        var rnd = new Random(1);
        for (var i = 0; i < 50; i++) seen.Add(MessageText.Render("{Hi|Hello|Namaste {first_name}}!", Ravi, rnd));
        Assert.Equal(["Hello!", "Hi!", "Namaste Ravi!"], seen.Order(StringComparer.Ordinal));
        Assert.Equal(6, MessageText.Variations("{Hi|Hello} {name}, {see you|bye|thanks}"));
    }

    [Fact]
    public void SplitsWhatsAppFormatting()
    {
        var s = MessageText.Format("Hi *Ravi*, _fees_ ~₹500~ ```CODE``` 2*3*4");
        Assert.Contains(s, x => x is { Text: "Ravi", Bold: true });
        Assert.Contains(s, x => x is { Text: "fees", Italic: true });
        Assert.Contains(s, x => x is { Text: "₹500", Strike: true });
        Assert.Contains(s, x => x is { Text: "CODE", Mono: true });
        Assert.Equal("Hi Ravi, fees ₹500 CODE 2*3*4", string.Concat(s.Select(x => x.Text)));
    }
}

public sealed class TemplateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wb-tpl-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void SaveDuplicateAndMedia()
    {
        var paths = new AppPaths(_dir);
        var db = new Database(paths.Database);
        var media = new MediaStore(db, paths);
        var store = new TemplateStore(db);
        var src = Path.Combine(_dir, "Fees list.pdf");
        File.WriteAllBytes(src, [1, 2, 3]);
        var m = media.Add(src);
        Assert.Equal("application/pdf", m.Mime);
        Assert.True(m.Exists);
        File.Delete(src);                                                         // the copy is kept
        Assert.True(media.Get(m.Id)!.Exists);

        var id = store.Save(new Template { Name = "Fees", Category = "", Body = "Hi {name}", MediaId = m.Id });
        Assert.Equal("General", store.Get(id)!.Category);
        Assert.Equal("Fees list.pdf", store.Get(id)!.MediaName);
        var copy = store.Duplicate(id);
        Assert.Equal("Fees (copy)", store.Get(copy)!.Name);
        Assert.Throws<ArgumentException>(() => store.Save(new Template { Name = "", Body = "x" }));
        Assert.Throws<ArgumentException>(() => store.Save(new Template { Name = "Empty", Body = " " }));

        media.Delete(m.Id);
        Assert.Null(store.Get(id)!.MediaId);                                      // template stays, without the file
        Assert.Equal(2, store.List(search: "fees").Count);
    }
}
