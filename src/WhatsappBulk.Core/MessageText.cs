using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WhatsappBulk.Core;

/// <summary>A piece of WhatsApp-formatted text (*bold* _italic_ ~strike~ ```mono```).</summary>
public sealed record TextSpan(string Text, bool Bold = false, bool Italic = false, bool Strike = false, bool Mono = false);

/// <summary>
/// Message text with fields and variations:
/// <list type="bullet">
/// <item><c>{name}</c>, <c>{first_name}</c>, <c>{phone}</c>, <c>{email}</c>, <c>{custom1..3}</c>, <c>{date}</c>, <c>{time}</c>, <c>{day}</c> — also written <c>{{name}}</c>.</item>
/// <item><c>{name|friend}</c> — "friend" when the contact has no name.</item>
/// <item><c>{Hi|Hello|Namaste}</c> — one picked at random for each person, so messages are not all the same.</item>
/// </list>
/// </summary>
public static partial class MessageText
{
    public const int MaxLength = 4096;

    public static readonly (string Token, string Label)[] Fields =
    [
        ("{name}", "Name"), ("{first_name}", "First name"), ("{phone}", "Phone"), ("{email}", "Email"),
        ("{custom1}", "Custom 1"), ("{custom2}", "Custom 2"), ("{custom3}", "Custom 3"),
        ("{date}", "Today's date"), ("{time}", "Time now"), ("{day}", "Weekday"),
    ];

    private static readonly HashSet<string> Known = Fields.Select(f => f.Token.Trim('{', '}')).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Line breaks as WhatsApp wants them (\n). A WinUI TextBox gives \r.</summary>
    public static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>The text one contact receives.</summary>
    public static string Render(string body, Contact? c, Random? rnd = null, DateTime? now = null)
    {
        rnd ??= Random.Shared;
        var t = now ?? DateTime.Now;
        var s = DoubleBrace().Replace(Lines(body), "{$1}");
        // Innermost {...} first, so variations can hold fields: {Hi {name}|Hello}
        for (var guard = 0; guard < 20; guard++)
        {
            var changed = false;
            s = Braces().Replace(s, m =>
            {
                var inner = m.Groups[1].Value;
                var parts = inner.Split('|');
                var key = parts[0].Trim();
                if (Known.Contains(key))
                {
                    changed = true;
                    var v = Field(key, c, t);
                    return v.Length > 0 ? v : (parts.Length > 1 ? string.Join("|", parts[1..]) : "");
                }
                if (parts.Length > 1) { changed = true; return parts[rnd.Next(parts.Length)]; }
                return m.Value;   // {something} we do not know: leave it as typed
            });
            if (!changed) break;
        }
        return s;
    }

    private static string Field(string key, Contact? c, DateTime t) => key.ToLowerInvariant() switch
    {
        "name" => c?.Name.Trim() ?? "",
        "first_name" => (c?.Name.Trim() ?? "").Split(' ', 2)[0],
        "phone" => c == null ? "" : Phones.Pretty(c.Phone),
        "email" => c?.Email ?? "",
        "custom1" => c?.Custom1 ?? "",
        "custom2" => c?.Custom2 ?? "",
        "custom3" => c?.Custom3 ?? "",
        "date" => t.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
        "time" => t.ToString("hh:mm tt", CultureInfo.InvariantCulture),
        "day" => t.ToString("dddd", CultureInfo.InvariantCulture),
        _ => "",
    };

    /// <summary>Fields used in the text that this contact has no value for (to warn before sending).</summary>
    public static List<string> MissingFields(string body, Contact c)
    {
        var s = DoubleBrace().Replace(body, "{$1}");
        return Braces().Matches(s).Select(m => m.Groups[1].Value.Split('|'))
            .Where(p => p.Length == 1 && Known.Contains(p[0].Trim()) && Field(p[0].Trim(), c, DateTime.Now).Length == 0)
            .Select(p => p[0].Trim().ToLowerInvariant()).Distinct().ToList();
    }

    /// <summary>How many different messages the variations can make (1 = no variations).</summary>
    public static long Variations(string body)
    {
        long n = 1;
        foreach (Match m in Braces().Matches(DoubleBrace().Replace(body, "{$1}")))
        {
            var parts = m.Groups[1].Value.Split('|');
            if (parts.Length > 1 && !Known.Contains(parts[0].Trim())) n = Math.Min(n * parts.Length, 1_000_000);
        }
        return n;
    }

    /// <summary>One line of plain text for lists.</summary>
    public static string PlainPreview(string body, int max)
    {
        var s = WhiteSpace().Replace(body.Replace("*", "").Replace("~", "").Replace("```", ""), " ").Trim();
        return s.Length > max ? s[..max].TrimEnd() + "…" : s;
    }

    /// <summary>Splits text into styled pieces the way WhatsApp shows it.</summary>
    public static List<TextSpan> Format(string text)
    {
        var spans = new List<TextSpan>();
        var plain = new StringBuilder();
        void Flush() { if (plain.Length > 0) { spans.Add(new TextSpan(plain.ToString())); plain.Clear(); } }

        var i = 0;
        while (i < text.Length)
        {
            if (text.AsSpan(i).StartsWith("```"))
            {
                var end = text.IndexOf("```", i + 3, StringComparison.Ordinal);
                if (end > i + 3) { Flush(); spans.Add(new TextSpan(text[(i + 3)..end], Mono: true)); i = end + 3; continue; }
            }
            var ch = text[i];
            if (ch is '*' or '_' or '~' && (i == 0 || !char.IsLetterOrDigit(text[i - 1])) && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))
            {
                var end = text.IndexOf(ch, i + 1);
                var nl = text.IndexOf('\n', i + 1);
                if (end > i + 1 && (nl < 0 || end < nl) && !char.IsWhiteSpace(text[end - 1]) && (end + 1 >= text.Length || !char.IsLetterOrDigit(text[end + 1])))
                {
                    Flush();
                    foreach (var inner in Format(text[(i + 1)..end]))
                        spans.Add(inner with { Bold = inner.Bold || ch == '*', Italic = inner.Italic || ch == '_', Strike = inner.Strike || ch == '~' });
                    i = end + 1;
                    continue;
                }
            }
            plain.Append(ch);
            i++;
        }
        Flush();
        return spans;
    }

    [GeneratedRegex(@"\{\{\s*([a-zA-Z0-9_]+(?:\|[^{}]*)?)\s*\}\}")] private static partial Regex DoubleBrace();
    [GeneratedRegex(@"\{([^{}]*\|[^{}]*|[a-zA-Z0-9_]+)\}")] private static partial Regex Braces();
    [GeneratedRegex(@"\s+")] private static partial Regex WhiteSpace();
}
