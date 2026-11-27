using System.Globalization;

namespace ChromeUrlRouter.Core.Routing;

/// <param name="IsSafeLinks">Microsoft Safe Links wrapper (always asks, never unwrapped).</param>
/// <param name="IsInternational">The host has at least one IDN (punycode) label.</param>
/// <param name="IsLookalike">A label mixes alphabets, or consists only of non-Latin letters that look like Latin ones.</param>
/// <param name="AsciiHost">Host as Chrome will connect to it (punycode), shown to the user.</param>
/// <param name="UnicodeHost">Human-readable form of the host.</param>
public sealed record HostSafetyInfo(bool IsSafeLinks, bool IsInternational, bool IsLookalike, string AsciiHost, string UnicodeHost);

/// <summary>
/// FR-17: an additional, best-effort phishing hint for the chooser. Not a guarantee. Routing uses it only to make a
/// suspicious address wrapped by Safe Links ask instead of following a rule.
/// Cyrillic or Greek domains are fine on their own (for example пример.рф); only labels that mix alphabets
/// or are built entirely from Latin look-alike letters (for example "аррӏе") are flagged.
/// </summary>
public static class HostSafety
{
    private enum Script { None, Latin, Cyrillic, Greek, Other }

    // Lowercase Cyrillic and Greek letters commonly used to imitate Latin letters.
    private const string Confusables = "аеорсухіјѕӏһԁԛԝԍүκοαρτυινԛ";

    private static readonly IdnMapping Idn = new();

    public static HostSafetyInfo Analyze(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        string ascii = HostNormalizer.Normalize(url.IdnHost);
        bool safeLinks = SafeLinks.IsWrapper(url);
        bool international = ascii.Split('.').Any(label => label.StartsWith("xn--", StringComparison.Ordinal));

        string unicode = ascii;
        if (international && url.HostNameType == UriHostNameType.Dns)
        {
            try
            {
                unicode = Idn.GetUnicode(ascii);
            }
            catch (ArgumentException)
            {
                unicode = ascii;
            }
        }

        bool lookalike = international && unicode.Split('.').Any(IsSuspiciousLabel);
        return new HostSafetyInfo(safeLinks, international, lookalike, ascii, unicode);
    }

    private static bool IsSuspiciousLabel(string label)
    {
        var scripts = new HashSet<Script>();
        bool allConfusable = true;
        bool anyNonLatinLetter = false;
        foreach (char ch in label.ToLowerInvariant())
        {
            var script = ScriptOf(ch);
            if (script == Script.None)
            {
                continue;
            }

            scripts.Add(script);
            if (script is Script.Cyrillic or Script.Greek)
            {
                anyNonLatinLetter = true;
                allConfusable &= Confusables.Contains(ch, StringComparison.Ordinal);
            }
        }

        bool mixed = scripts.Count(s => s is Script.Latin or Script.Cyrillic or Script.Greek) > 1;
        return mixed || (anyNonLatinLetter && allConfusable);
    }

    private static Script ScriptOf(char ch) => ch switch
    {
        >= 'a' and <= 'z' => Script.Latin,
        >= 'Ѐ' and <= 'ԯ' => Script.Cyrillic,
        >= 'Ͱ' and <= 'Ͽ' => Script.Greek,
        >= '0' and <= '9' or '-' => Script.None,
        _ when char.IsLetter(ch) => Script.Other,
        _ => Script.None,
    };
}
