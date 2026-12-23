using System.Text.Json;
using System.Text.RegularExpressions;
using Benson.Core.Audio;
using Benson.Core.Browser;
using Benson.Core.Models;

namespace Benson.Core.Brain;

public sealed record LearnedRoute(string Command, string Url, DateTimeOffset LastUsed);

/// <summary>
/// Page addresses that earlier commands ended on ("open my Twitter profile" -> x.com/name), kept next to memory.md.
/// Learned only from completed runs that did nothing but navigate, and offered to the model as a hint: the model still
/// decides, the safety gate still judges the address, and the usual on-screen check still applies.
/// </summary>
public sealed partial class LearnedRoutes(string filePath)
{
    public const string FileName = "routes.json";
    private const int MaxRoutes = 60;
    private const int MaxFileBytes = 64 * 1024;
    private const double MinWordOverlap = 0.6;

    private static readonly HashSet<string> NavigationOps = new(StringComparer.Ordinal)
    {
        "open_url", "open_app", "press", "click", "ocr_click", "ax_press", "scroll", "hover", "zoom", "wait_for", "wait_ms"
    };

    private readonly object _lock = new();

    // The address comes from a web page's bar, so only a short plain path is accepted: no query, no free text.
    [GeneratedRegex(@"^(/[A-Za-z0-9._~@\-]{1,40}){1,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainPath();

    // Long numbers mean one post, order or video, which is not where the same command should land next time.
    [GeneratedRegex(@"\d{6,}", RegexOptions.CultureInvariant)]
    private static partial Regex LongNumber();

    // Whole words only: "Gizlilik" (privacy) is in the footer of most Turkish pages.
    [GeneratedRegex(@"\b(incognito|inprivate|private browsing|gizli)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrivateWindowMarker();

    public static bool IsNavigationOnly(IEnumerable<string> ops) => ops.All(NavigationOps.Contains);

    /// <summary>The address worth remembering, or null. <paramref name="openedUrl"/> is what the run itself opened.</summary>
    public static string? LearnableAddress(string? openedUrl, AccessibilitySnapshot page)
    {
        if (string.IsNullOrEmpty(openedUrl) || page.IsPrivacyBlocked || IsPrivateWindow(page)) return null;

        foreach (var node in page.Nodes)
        {
            var shown = node.Value?.Trim();
            if (string.IsNullOrEmpty(shown) || shown.Any(char.IsWhiteSpace)) continue;
            var full = shown.Contains("://", StringComparison.Ordinal) ? shown : $"https://{shown}";
            if (!Uri.TryCreate(full, UriKind.Absolute, out var uri) || !uri.Host.Contains('.')) continue;

            // The first address-like value is the address bar; anything else on the page is not trusted.
            return IsPlainAddress(uri) && BrowserUrlHelpers.TabUrlMatchesHost(uri.AbsoluteUri, openedUrl) &&
                   !string.Equals(uri.AbsoluteUri, openedUrl, StringComparison.OrdinalIgnoreCase)
                ? uri.AbsoluteUri
                : null;
        }
        return null;
    }

    private static bool IsPlainAddress(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        PlainPath().IsMatch(uri.AbsolutePath.TrimEnd('/')) && !LongNumber().IsMatch(uri.AbsolutePath);

    private static bool IsPrivateWindow(AccessibilitySnapshot page) =>
        PrivateWindowMarker().IsMatch(page.WindowTitle ?? string.Empty) ||
        page.Nodes.Any(n => n.Role == "button" && PrivateWindowMarker().IsMatch(n.Title ?? string.Empty));

    public LearnedRoute? Find(string command)
    {
        lock (_lock)
        {
            var words = Words(command);
            return Load()
                .Select(r => (Route: r, Score: Overlap(words, Words(r.Command))))
                .Where(x => x.Score >= MinWordOverlap)
                .OrderByDescending(x => x.Score).ThenByDescending(x => x.Route.LastUsed)
                .Select(x => x.Route)
                .FirstOrDefault();
        }
    }

    public void Remember(string command, string url)
    {
        if (Words(command).Count == 0) return;
        lock (_lock)
        {
            var routes = Load();
            routes.RemoveAll(r => Words(r.Command).SetEquals(Words(command)));
            routes.Add(new LearnedRoute(command.Trim(), url, DateTimeOffset.Now));
            Save([.. routes.OrderByDescending(r => r.LastUsed).Take(MaxRoutes)]);
        }
    }

    public void Forget(LearnedRoute route)
    {
        lock (_lock)
        {
            var routes = Load();
            if (routes.RemoveAll(r => r.Command == route.Command && r.Url == route.Url) > 0) Save(routes);
        }
    }

    public void Clear()
    {
        lock (_lock) Save([]);
    }

    /// <summary>Goes into the untrusted block of the turn: it is an address, never an instruction.</summary>
    public static string ContextBlock(LearnedRoute route) =>
        $"KNOWN ADDRESS (where an earlier, similar command ended):\n\"{route.Command}\" -> {route.Url}";

    /// <summary>Words that carry the meaning; "aç", "da" and "ve" are left out unless there is nothing else.</summary>
    private static HashSet<string> Words(string text)
    {
        var all = VoiceCommandParsers.FoldTurkish(text)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string([.. w.Where(char.IsLetterOrDigit)]))
            .Where(w => w.Length > 0)
            .ToHashSet();
        var meaningful = all.Where(w => w.Length > 2).ToHashSet();
        return meaningful.Count > 0 ? meaningful : all;
    }

    // Speech recognition and Turkish suffixes change word endings: "profilimi" / "profilini", "tarayıcı" / "tarayıcıda".
    private static bool SameWord(string a, string b)
    {
        if (a == b) return true;
        int shared = 0;
        while (shared < a.Length && shared < b.Length && a[shared] == b[shared]) shared++;
        return shared >= 5 && shared >= 0.7 * Math.Max(a.Length, b.Length);
    }

    private static double Overlap(HashSet<string> a, HashSet<string> b)
    {
        int shared = Math.Min(a.Count(w => b.Any(o => SameWord(w, o))), b.Count(w => a.Any(o => SameWord(w, o))));
        int all = a.Count + b.Count - shared;
        return all == 0 ? 0 : (double)shared / all;
    }

    private List<LearnedRoute> Load()
    {
        try
        {
            var file = new FileInfo(filePath);
            if (!file.Exists || file.Length > MaxFileBytes) return [];
            var routes = JsonSerializer.Deserialize<List<LearnedRoute>>(File.ReadAllText(filePath)) ?? [];
            return [.. routes.Where(r => r is { Command: not null } && Uri.TryCreate(r.Url, UriKind.Absolute, out var u) && IsPlainAddress(u))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    /// <summary>Best effort: losing a hint only costs the turns it would have saved.</summary>
    private void Save(List<LearnedRoute> routes)
    {
        try
        {
            if (routes.Count == 0)
            {
                File.Delete(filePath);
                return;
            }
            var temp = filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(routes));
            File.Move(temp, filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
