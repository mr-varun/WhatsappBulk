using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WhatsappBulk.Core;

/// <summary>
/// Reads and writes simple tables: CSV (any of , ; tab, quoted values, UTF-8 or Windows-1252) and
/// Excel .xlsx (first sheet). No extra library — an .xlsx is a ZIP of XML files.
/// </summary>
public static class TableFile
{
    public static readonly string[] Extensions = [".csv", ".xlsx", ".txt"];

    public static List<string[]> Read(string path) =>
        Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase) ? ReadXlsx(path) : ReadCsv(File.ReadAllBytes(path));

    public static void Write(string path, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows)
    {
        if (Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)) WriteXlsx(path, header, rows);
        else WriteCsv(path, header, rows);
    }

    // ── CSV ──────────────────────────────────────────────────────
    public static List<string[]> ReadCsv(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); }
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        return ParseCsv(text);
    }

    public static List<string[]> ParseCsv(string text)
    {
        var sep = DetectSeparator(text);
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(ch);
            }
            else if (ch == '"' && cell.Length == 0) quoted = true;
            else if (ch == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                AddRow(rows, row); row = [];
            }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); AddRow(rows, row); }
        return rows;
    }

    private static void AddRow(List<string[]> rows, List<string> row)
    {
        if (row.Any(c => c.Trim().Length > 0)) rows.Add(row.Select(c => c.Trim()).ToArray());
    }

    private static char DetectSeparator(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        var best = ','; var bestCount = 0;
        foreach (var s in new[] { ',', ';', '\t' })
        {
            var n = firstLine.Count(c => c == s);
            if (n > bestCount) { best = s; bestCount = n; }
        }
        return best;
    }

    public static void WriteCsv(string path, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var sb = new StringBuilder();
        void Line(IEnumerable<string?> cells) => sb.Append(string.Join(",", cells.Select(Quote))).Append("\r\n");
        Line(header);
        foreach (var r in rows) Line(r);
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));   // BOM: Excel opens Kannada / Hindi text correctly
    }

    private static string Quote(string? v)
    {
        v ??= "";
        // A leading = + - @ would run as a formula in Excel; a long digit string loses digits — keep both as text.
        if (v.Length > 0 && "=+-@".Contains(v[0]) && !IsPlainNumber(v)) v = "'" + v;
        return v.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    private static bool IsPlainNumber(string v) => v.Length > 1 && v[1..].All(char.IsDigit) && v[0] is '+' or '-';

    // ── Excel .xlsx ──────────────────────────────────────────────
    public static List<string[]> ReadXlsx(string path)
    {
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var zip = ZipFile.OpenRead(path);
        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
        {
            using var s = ss.Open();
            foreach (var si in XDocument.Load(s).Root!.Elements(m + "si"))
                // Plain <t>, or rich-text runs <r><t>; leave out phonetic hints <rPh>.
                shared.Add(string.Concat(si.Descendants(m + "t").Where(t => t.Parent?.Name != m + "rPh").Select(t => t.Value)));
        }

        var sheet = FirstSheetPath(zip) is { } sp ? zip.GetEntry(sp) : null;
        if (sheet == null) throw new InvalidDataException("This Excel file has no sheet.");
        XDocument doc;
        using (var s = sheet.Open()) doc = XDocument.Load(s);
        var rows = new List<string[]>();
        foreach (var rowEl in doc.Descendants(m + "row"))
        {
            var row = new List<string>();
            foreach (var c in rowEl.Elements(m + "c"))
            {
                var col = ColumnIndex((string?)c.Attribute("r")) ?? row.Count;
                var type = (string?)c.Attribute("t");
                var value = c.Element(m + "v")?.Value;
                var text = type switch
                {
                    "s" => int.TryParse(value, out var i) && i >= 0 && i < shared.Count ? shared[i] : "",
                    "inlineStr" => string.Concat(c.Descendants(m + "t").Select(t => t.Value)),
                    "b" => value == "1" ? "TRUE" : "FALSE",
                    "str" or "e" => value ?? "",
                    _ => NumberText(value),
                };
                while (row.Count < col) row.Add("");
                if (row.Count == col) row.Add(text.Trim()); else row[col] = text.Trim();
            }
            if (row.Any(c => c.Length > 0)) rows.Add(row.ToArray());
        }
        return rows;
    }

    /// <summary>Numbers come back as Excel stores them ("9.19845012345E+11"); phone numbers need all the digits.</summary>
    private static string NumberText(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        if (decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            return d == decimal.Truncate(d) ? d.ToString("0", CultureInfo.InvariantCulture) : d.ToString(CultureInfo.InvariantCulture);
        return v;
    }

    private static int? ColumnIndex(string? cellRef)
    {
        if (string.IsNullOrEmpty(cellRef)) return null;
        var n = 0; var any = false;
        foreach (var ch in cellRef)
        {
            if (ch is >= 'A' and <= 'Z') { n = n * 26 + (ch - 'A' + 1); any = true; }
            else if (ch is >= 'a' and <= 'z') { n = n * 26 + (ch - 'a' + 1); any = true; }
            else break;
        }
        return any ? n - 1 : null;
    }

    private static string? FirstSheetPath(ZipArchive zip)
    {
        // workbook.xml lists sheets in order; its rels file maps each to a path.
        var wb = zip.GetEntry("xl/workbook.xml");
        var rels = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (wb != null && rels != null)
        {
            string? rid = null;
            using (var s = wb.Open()) using (var x = XmlReader.Create(s))
                while (x.Read())
                    if (x.NodeType == XmlNodeType.Element && x.LocalName == "sheet")
                    {
                        rid = x.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
                        break;
                    }
            if (rid != null)
                using (var s = rels.Open()) using (var x = XmlReader.Create(s))
                    while (x.Read())
                        if (x.NodeType == XmlNodeType.Element && x.LocalName == "Relationship" && x.GetAttribute("Id") == rid)
                        {
                            var target = x.GetAttribute("Target") ?? "";
                            return target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
                        }
        }
        return zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.FullName).FirstOrDefault()?.FullName;
    }

    public static void WriteXlsx(string path, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows)
    {
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Put(string name, string xml)
        {
            using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            w.Write(xml);
        }
        Put("[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
        Put("_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Put("xl/workbook.xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Contacts" sheetId="1" r:id="rId1"/></sheets></workbook>""");
        Put("xl/_rels/workbook.xml.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
        Put("xl/styles.xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="2"><xf/><xf fontId="1" applyFont="1"/></cellXfs></styleSheet>""");

        var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><sheetData>""");
        var r = 1;
        void Row(IEnumerable<string?> cells, bool bold)
        {
            sb.Append("<row r=\"").Append(r).Append("\">");
            foreach (var c in cells)
            {
                // Everything as text: phone numbers keep every digit and never turn into 9.18E+11.
                sb.Append("<c t=\"inlineStr\"").Append(bold ? " s=\"1\"" : "").Append("><is><t xml:space=\"preserve\">")
                  .Append(SecurityElement.Escape(CleanXml(c ?? ""))).Append("</t></is></c>");
            }
            sb.Append("</row>");
            r++;
        }
        Row(header, true);
        foreach (var row in rows) Row(row, false);
        sb.Append("</sheetData></worksheet>");
        Put("xl/worksheets/sheet1.xml", sb.ToString());
    }

    private static string CleanXml(string s) => new(s.Where(XmlConvert.IsXmlChar).ToArray());
}
