using Benson.Core.Brain;
using Benson.Core.Models;

namespace Benson.Core.Audio;

/// <summary>
/// Turkish phrases for commands Benson already runs locally ($0). Media phrases map onto the existing English
/// command so both languages share one execution path; memory phrases yield the same <see cref="MemoryVoiceCommand"/>.
/// Matching is whole-phrase only: anything unrecognized falls through to the model.
/// </summary>
public static class TurkishCommands
{
    private static readonly char[] EdgeChars = [' ', '\t', '\r', '\n', '.', '!', '?', ',', ';', ':', '"', '\'', '’'];

    // Keys are in FoldTurkish form (ı → i). Bare "devam et" and "durdur" are left out on purpose: they may refer to
    // Benson's own task. "sesi geri aç" raises the volume because the mute key is a toggle and could mute instead.
    private static readonly Dictionary<string, string> MediaPhrases = BuildMediaPhrases();

    private static Dictionary<string, string> BuildMediaPhrases()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string canonical, params string[] phrases)
        {
            foreach (var p in phrases) map[VoiceCommandParsers.FoldTurkish(p)] = canonical;
        }
        Add("volume up", "sesi aç", "sesi yükselt", "sesi artır", "sesi arttır", "ses aç", "sesi geri aç");
        Add("volume down", "sesi kıs", "sesi azalt", "sesi düşür", "ses kıs");
        Add("mute", "sesi kapat", "sessize al", "sesi sustur");
        Add("play pause", "duraklat", "müziği duraklat", "müziği durdur", "müziği başlat", "müziği devam ettir", "müziğe devam et",
            "şarkıyı duraklat", "şarkıyı durdur", "şarkıyı devam ettir",
            "videoyu duraklat", "videoyu durdur", "videoyu başlat", "videoyu devam ettir", "videoya devam et");
        Add("next track", "sonraki şarkı", "sonraki şarkıya geç", "sıradaki şarkı", "sıradaki şarkıya geç", "şarkıyı geç", "şarkıyı değiştir");
        Add("previous track", "önceki şarkı", "önceki şarkıya dön", "önceki şarkıya geç");
        return map;
    }

    private static readonly string[] PoliteEndings = [" lütfen", " lutfen"];

    /// <summary>Returns the equivalent English local command (e.g. "sesi kıs" → "volume down"), or null.</summary>
    public static string? ToCanonicalLocalCommand(string? raw)
    {
        var text = VoiceCommandParsers.FoldTurkish(raw).Trim(EdgeChars);
        foreach (var ending in PoliteEndings)
        {
            if (text.EndsWith(ending, StringComparison.Ordinal))
                text = text[..^ending.Length].Trim(EdgeChars);
        }
        return MediaPhrases.GetValueOrDefault(text);
    }

    // Longest first, FoldTurkish form.
    private static readonly string[] RememberPrefixes =
        ["şunu aklinda tut", "bunu aklinda tut", "şunu hatirla", "bunu hatirla", "şunu unutma", "hafizana kaydet", "aklinda tut", "hatirla ki", "unutma ki", "hatirla"];

    private static readonly string[] RememberSuffixes =
        ["bunu aklinda tut", "bunu hafizana kaydet", "bunu hatirla", "bunu unutma", "hafizana kaydet", "aklinda tut"];

    private static readonly HashSet<string> ForgetPhrases = new(StringComparer.Ordinal)
        { "hafizani sil", "hafizani temizle" };

    /// <summary>Parses "şunu hatırla: …" / "…, bunu unutma" / "hafızanı sil"; null when it is not a memory command.</summary>
    public static MemoryVoiceCommand? ParseMemoryCommand(string? raw)
    {
        // Dropping the stray combining dot first keeps folded and original text the same length, so slices line up.
        var text = (raw ?? string.Empty).Normalize().Replace("\u0307", string.Empty, StringComparison.Ordinal);
        bool isQuestion = text.TrimEnd().EndsWith('?');
        text = text.Trim(EdgeChars);
        var folded = VoiceCommandParsers.FoldTurkish(text);

        if (ForgetPhrases.Contains(folded)) return new MemoryVoiceCommand(MemoryCommandKind.ForgetAll);
        if (isQuestion) return null;

        foreach (var prefix in RememberPrefixes)
        {
            if (folded.Length > prefix.Length && folded.StartsWith(prefix, StringComparison.Ordinal) && IsBoundary(folded[prefix.Length]))
                return Remember(text[prefix.Length..]);
        }
        foreach (var suffix in RememberSuffixes)
        {
            int at = folded.Length - suffix.Length;
            if (at > 0 && folded.EndsWith(suffix, StringComparison.Ordinal) && IsBoundary(folded[at - 1]))
                return Remember(text[..at]);
        }
        return null;
    }

    private static bool IsBoundary(char c) => c is ' ' or ',' or ':' or ';' or '.';

    private static MemoryVoiceCommand? Remember(string rest)
    {
        var fact = rest.Trim(EdgeChars);
        return fact.Length >= 3 ? new MemoryVoiceCommand(MemoryCommandKind.Remember, fact) : null;
    }
}
