using System.Text.RegularExpressions;

namespace WhatsappBulk.Core;

/// <summary>Phone numbers as WhatsApp wants them: digits with country code, e.g. 919845012345.</summary>
public static partial class Phones
{
    public static string DefaultCountryCode { get; set; } = "91";

    /// <summary>Clean a typed / imported number. Returns "" when it cannot be a valid WhatsApp number.</summary>
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim();
        var plus = s.StartsWith('+') || s.StartsWith("00");
        var d = NonDigits().Replace(s.Split('@')[0].Split(':')[0], "");
        if (s.StartsWith("00")) d = d[2..];
        if (!plus)
        {
            if (d.Length == 11 && d[0] == '0') d = d[1..];                      // 0 + 10-digit mobile
            if (d.Length == 10) d = DefaultCountryCode + d;                     // local mobile → add country code
        }
        return d.Length is >= 11 and <= 15 ? d : "";
    }

    public static string Jid(string phone) => Normalize(phone) + "@s.whatsapp.net";

    /// <summary>"919845012345" → "+91 98450 12345" (Indian style), others "+&lt;digits&gt;".</summary>
    public static string Pretty(string? phone)
    {
        var p = Normalize(phone);
        if (p == "") return phone ?? "";
        return p.Length == 12 && p.StartsWith("91") ? $"+91 {p[2..7]} {p[7..]}" : "+" + p;
    }

    [GeneratedRegex(@"\D")]
    private static partial Regex NonDigits();
}
