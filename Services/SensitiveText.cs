using System.Text.RegularExpressions;

namespace GlurSolutions.Web.Services;

/// <summary>Spots text that probably should not be on a public page. It warns rather than blocks: it can be
/// wrong either way, so the admin has the final say.</summary>
public static partial class SensitiveText
{
    /// <summary>What was found, e.g. "an email address". Never repeats the text itself.</summary>
    public static List<string> Find(IEnumerable<string?> texts)
    {
        var text = string.Join("\n", texts.Where(t => !string.IsNullOrWhiteSpace(t)));
        var found = new List<string>();
        if (text.Length == 0) return found;
        if (Email().IsMatch(text)) found.Add("an email address");
        if (Phone().IsMatch(text)) found.Add("a phone number");
        if (Street().IsMatch(text)) found.Add("a street address");
        if (IpAddress().IsMatch(text)) found.Add("an IP address");
        if (Secret().IsMatch(text)) found.Add("something that looks like a password or key");
        return found;
    }

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    // +64 21 123 4567, 021 123 4567, 09-123 4567, (555) 123-4567. Not "320 768 1024", which is a list of screen widths.
    [GeneratedRegex(@"\+\d[\d\s().-]{7,16}\d|(?<![\w./-])\(?0\d{1,3}\)?[\s-]?\d{3}[\s-]?\d{3,4}(?![\w/-])|(?<![\w./-])(\(\d{3}\)\s?|\d{3}[.-])\d{3}[.-]\d{4}(?![\w/-])", RegexOptions.CultureInvariant)]
    private static partial Regex Phone();

    [GeneratedRegex(@"\b\d{1,5}[A-Za-z]?\s+([A-Z][\w'’-]*\s+){1,3}(Street|St|Road|Rd|Avenue|Ave|(?<!Google\s)Drive|Dr|Lane|Ln|Place|Pl|Crescent|Cres|Terrace|Tce|Highway|Hwy|Boulevard|Blvd|Court|Ct)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Street();

    [GeneratedRegex(@"(?<![\d.])((25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.]*\d)", RegexOptions.CultureInvariant)]
    private static partial Regex IpAddress();

    // Known key formats, "password: something", a private key, a signed address, or one long random-looking word.
    // A commit link is fine: its 40 hex characters follow "/commit/".
    [GeneratedRegex(@"AKIA[0-9A-Z]{16}|gh[pousr]_\w{20,}|github_pat_\w{20,}|\bsk-[\w-]{16,}|-----BEGIN|\beyJ[\w-]{10,}\.|AccountKey=|[?&]sig=|(?i:\b(password|passwd|pwd|secret|token|api[ _-]?key)\s*[:=]\s*\S{4,})|(?<![\w/+-])(?=[A-Za-z+/_-]*\d)(?=[\d+/_-]*[A-Za-z])[A-Za-z0-9+_]{32,}={0,2}(?![\w/-])", RegexOptions.CultureInvariant)]
    private static partial Regex Secret();
}
