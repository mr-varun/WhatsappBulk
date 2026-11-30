using System.Text.RegularExpressions;

namespace WhatsappBulk.Core;

/// <summary>The contact fields a column can fill.</summary>
public enum ImportField { Name, FirstName, LastName, Phone, Email, Custom1, Custom2, Custom3, Notes }

/// <summary>
/// Turns a table (from CSV / Excel) into contacts: which column is the name, which the number…
/// <see cref="Detect"/> guesses from the headings (or from the values when there are none).
/// </summary>
public sealed partial class ImportPlan
{
    public List<string[]> Table { get; }
    public bool HasHeader { get; set; }
    /// <summary>Column index for each field (-1 = not used).</summary>
    public Dictionary<ImportField, int> Columns { get; } = Enum.GetValues<ImportField>().ToDictionary(f => f, _ => -1);

    public ImportPlan(List<string[]> table)
    {
        Table = table;
        Detect();
    }

    public int ColumnCount => Table.Count == 0 ? 0 : Table.Max(r => r.Length);
    public IEnumerable<string[]> DataRows => HasHeader ? Table.Skip(1) : Table;

    /// <summary>Column names for pickers: the heading, or "Column B" when there is none.</summary>
    public List<string> ColumnNames()
    {
        var names = new List<string>();
        for (var i = 0; i < ColumnCount; i++)
        {
            var h = HasHeader && Table.Count > 0 && i < Table[0].Length ? Table[0][i] : "";
            var sample = DataRows.Select(r => i < r.Length ? r[i] : "").FirstOrDefault(v => v.Length > 0) ?? "";
            var label = h.Length > 0 ? h : "Column " + Letter(i);
            names.Add(sample.Length > 0 ? $"{label}  (e.g. {Shorten(sample)})" : label);
        }
        return names;
    }

    private static string Shorten(string s) => s.Length > 24 ? s[..24] + "…" : s;
    private static string Letter(int i) { var s = ""; i++; while (i > 0) { var m = (i - 1) % 26; s = (char)('A' + m) + s; i = (i - 1) / 26; } return s; }

    public void Detect()
    {
        foreach (var f in Columns.Keys.ToList()) Columns[f] = -1;
        if (Table.Count == 0) return;
        var first = Table[0];
        // A heading row has no phone number in it but at least one word we know.
        var headerScore = first.Count(h => FieldFor(h) != null);
        HasHeader = headerScore > 0 && first.All(c => Phones.Normalize(c) == "" || c.Any(char.IsLetter));

        if (HasHeader)
            for (var i = 0; i < first.Length; i++)
                if (FieldFor(first[i]) is { } f && Columns[f] < 0) Columns[f] = i;

        // No phone heading: use the column where most values are valid numbers.
        if (Columns[ImportField.Phone] < 0)
        {
            var best = -1; var bestHits = 0;
            for (var i = 0; i < ColumnCount; i++)
            {
                var hits = DataRows.Take(200).Count(r => i < r.Length && Phones.Normalize(r[i]) != "" && !r[i].Any(char.IsLetter));
                if (hits > bestHits) { best = i; bestHits = hits; }
            }
            Columns[ImportField.Phone] = best;
        }
        // No name heading: the first column with mostly letters.
        if (Columns[ImportField.Name] < 0 && Columns[ImportField.FirstName] < 0)
        {
            for (var i = 0; i < ColumnCount; i++)
            {
                if (Columns.Values.Contains(i)) continue;
                var vals = DataRows.Take(200).Select(r => i < r.Length ? r[i] : "").Where(v => v.Length > 0).ToList();
                if (vals.Count > 0 && vals.Count(v => v.Any(char.IsLetter) && !v.Contains('@')) * 2 > vals.Count) { Columns[ImportField.Name] = i; break; }
            }
        }
    }

    private static ImportField? FieldFor(string heading)
    {
        var h = NonWord().Replace(heading.ToLowerInvariant(), "");
        if (h.Length == 0) return null;
        if (h is "firstname" or "givenname" or "fname") return ImportField.FirstName;
        if (h is "lastname" or "surname" or "familyname" or "lname") return ImportField.LastName;
        if (h.Contains("email") || h == "mail") return ImportField.Email;
        if (h.Contains("phone") || h.Contains("mobile") || h.Contains("whatsapp") || h.Contains("number") || h is "mob" or "mobno" or "cell" or "contact" or "contactno" or "ph" or "phno" or "no")
            return ImportField.Phone;
        if (h is "name" or "fullname" or "contactname" or "customer" or "customername" or "studentname" or "displayname" || h.EndsWith("name")) return ImportField.Name;
        if (h is "custom1" or "field1") return ImportField.Custom1;
        if (h is "custom2" or "field2") return ImportField.Custom2;
        if (h is "custom3" or "field3") return ImportField.Custom3;
        if (h is "notes" or "note" or "remarks" or "remark" or "comment" or "comments") return ImportField.Notes;
        return null;
    }

    public List<ImportRow> Rows()
    {
        string Get(string[] r, ImportField f) { var i = Columns[f]; return i >= 0 && i < r.Length ? r[i].Trim() : ""; }
        var list = new List<ImportRow>();
        foreach (var r in DataRows)
        {
            var name = Get(r, ImportField.Name);
            if (name.Length == 0) name = $"{Get(r, ImportField.FirstName)} {Get(r, ImportField.LastName)}".Trim();
            list.Add(new ImportRow(name, Get(r, ImportField.Phone), Get(r, ImportField.Email), Get(r, ImportField.Custom1), Get(r, ImportField.Custom2), Get(r, ImportField.Custom3), Get(r, ImportField.Notes)));
        }
        return list;
    }

    /// <summary>
    /// Pasted text, one contact per line: "98450 12345", "Ravi Kumar 98450 12345", "98450 12345, Ravi" or a CSV row.
    /// Lines with several numbers and nothing else (e.g. copied from a chat) give one contact per number.
    /// </summary>
    public static List<ImportRow> ParsePasted(string text)
    {
        var rows = new List<ImportRow>();
        foreach (var raw in MessageText.Lines(text).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var numbers = PhoneLike().Matches(line).SelectMany(m => SplitRun(m.Value)).ToList();
            if (numbers.Count == 0) { rows.Add(new ImportRow(line, "")); continue; }   // counted as "no valid number"
            var rest = line;
            foreach (var n in numbers) rest = rest.Replace(n, " ");
            var name = Trimmer().Replace(rest, " ").Trim(' ', ',', ';', '-', ':', '\t', '|');
            if (numbers.Count > 1 && name.Length == 0) rows.AddRange(numbers.Select(n => new ImportRow("", n)));
            else rows.Add(new ImportRow(name, numbers[0]));
        }
        return rows;
    }

    /// <summary>"98450 12345 98450 54321" is two numbers; "+91 98450 12345" is one.</summary>
    private static IEnumerable<string> SplitRun(string run)
    {
        if (Phones.Normalize(run) != "" && run.Count(char.IsDigit) <= 13) { yield return run; yield break; }
        var tokens = run.Split([' ', '-', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        var buf = "";
        for (var i = 0; i < tokens.Length; i++)
        {
            buf += tokens[i];
            var digits = buf.TrimStart('+');
            if (digits.Length < 10 || Phones.Normalize(buf) == "") continue;
            // 91 / 0 in front: the next part may still belong to this number.
            if (i + 1 < tokens.Length && (digits.StartsWith("91") || digits.StartsWith('0')) && (digits + tokens[i + 1]).Length <= 12
                && Phones.Normalize(buf + tokens[i + 1]) != "") continue;
            yield return buf;
            buf = "";
        }
    }

    [GeneratedRegex(@"[^a-z0-9]")] private static partial Regex NonWord();
    // Runs of digits with spaces / dashes / brackets: +91 98450 12345 · 098450-12345 · 9845012345
    [GeneratedRegex(@"\+?\d[\d \-().]*\d")] private static partial Regex PhoneLike();
    [GeneratedRegex(@"\s{2,}")] private static partial Regex Trimmer();
}
