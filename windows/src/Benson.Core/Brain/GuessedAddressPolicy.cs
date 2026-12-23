using Benson.Core.Browser;
using Benson.Core.Models;

namespace Benson.Core.Brain;

/// <summary>
/// Models invent plausible page addresses ("x.com/profile" for "my profile"), which can be somebody else's page.
/// A page below a site's home is opened only when its address was really seen somewhere: said by the user, shown on
/// screen, returned by a tool, or learned earlier.
/// </summary>
public static class GuessedAddressPolicy
{
    public const string StayNote =
        "that page address was a guess, so it was not opened. You are already on this site: use what is visible, for example `press` the link by its name.";

    public const string HomeNote =
        "that page address was a guess and may belong to someone else, so the site's home page was opened instead. Look at it and `press` the right link by its name.";

    /// <summary>Home pages and search links carry no guess about a particular page.</summary>
    public static bool IsGuess(Uri url, IEnumerable<string?> seenTexts)
    {
        if (url.IsLoopback || url.HostNameType != UriHostNameType.Dns || url.Query.Length > 1) return false;
        var path = url.AbsolutePath.TrimEnd('/');
        if (path.Length == 0) return false;

        var host = url.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? url.Host[4..] : url.Host;
        return !seenTexts.Any(t => Mentions(t, host + path) || Mentions(t, host + Uri.UnescapeDataString(path)));
    }

    public static bool IsOnSite(AccessibilitySnapshot? page, Uri url) =>
        page is not null && page.Nodes.Any(n => IsAddressField(n) && BrowserUrlHelpers.TabUrlMatchesHost(WithScheme(n.Value!), url.AbsoluteUri));

    /// <summary>Text on the page. The address bar is left out: it may still show an earlier wrong guess.</summary>
    public static IEnumerable<string?> PageTexts(AccessibilitySnapshot? page) =>
        page?.Nodes.Where(n => !IsAddressField(n)).SelectMany(n => new[] { n.Title, n.Value }) ?? [];

    private static bool IsAddressField(AXNodeSnapshot node) =>
        node.Value is { Length: > 3 } v && !v.Any(char.IsWhiteSpace) && v.Contains('.') &&
        Uri.TryCreate(WithScheme(v), UriKind.Absolute, out _);

    // Browsers hide "https://" in the address bar.
    private static string WithScheme(string shown) => shown.Contains("://", StringComparison.Ordinal) ? shown : $"https://{shown}";

    private static bool Mentions(string? text, string address)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int at = 0; (at = text.IndexOf(address, at, StringComparison.OrdinalIgnoreCase)) >= 0; at++)
        {
            int end = at + address.Length;
            if (end == text.Length || !(char.IsLetterOrDigit(text[end]) || text[end] is '_' or '-')) return true;
        }
        return false;
    }
}
