namespace Benson.Core.Audio;

/// <summary>
/// Rules for live Turkish speech: which part of a partial text can be trusted yet, how the wake word is spelled,
/// and the few fixed words that steer Benson itself (confirm, cancel, stop, sleep). Commands are not listed here.
/// </summary>
public static class TurkishSpeech
{
    /// <summary>The model writes word pieces ("dur" + "umu"), so the last word counts only after this much quiet.</summary>
    public const double WordSettledSeconds = 0.3;

    /// <summary>"Ben son" may still become "ben son kez", so it is read as the wake word only after this much quiet.</summary>
    public const double WakeSettledSeconds = 0.6;

    /// <summary>The model hears about 0.6 s ahead before it writes, so shorter pauses say nothing about the text.</summary>
    public const int MinEndpointSilenceMs = 700;

    /// <summary>
    /// Sent beside the first command of a Turkish run. The model that reads the command corrects it, so no word list
    /// and no extra request is needed.
    /// </summary>
    public const string MishearingNote =
        "SPEECH NOTE: The command may come from Turkish speech recognition, which can add or drop a letter, split or join words, " +
        "and spell foreign app and site names as they sound. Read it as the closest sensible request and use app names, visible text and " +
        "earlier commands as clues. If the user says they meant something else, treat it as a correction of the previous command. " +
        "Before sending, deleting or buying, if a name, number or message text looks misheard, ask one short question instead of guessing. " +
        "Write `say` in Turkish.";

    private static readonly HashSet<string> ConfirmWords = new(StringComparer.Ordinal) { "evet", "onayla", "onayliyorum" };
    private static readonly HashSet<string> ConfirmCompanions = new(StringComparer.Ordinal) { "tamam", "olur", "tabii", "yap", "lutfen", "lütfen" };

    /// <summary>
    /// The active word lists with Turkish control words added. English continuation words are replaced, not extended:
    /// "at", "on" and "in" are complete Turkish words and would make "mesaj at" wait for more.
    /// </summary>
    public static VoiceLexicon.Resolved WithTurkishWords(VoiceLexicon.Resolved active)
    {
        ArgumentNullException.ThrowIfNull(active);
        var english = active.Lexicon.English;
        return new VoiceLexicon.Resolved(active.Lexicon with
        {
            English = english with
            {
                Stop = [.. english.Stop, "dur", "yeter"],
                Deny = [.. english.Deny, "hayır", "iptal", "vazgeç", "vazgeçtim", "dur", "durdur", "yapma", "onaylama", "istemiyorum"],
                SleepPhrases = [.. english.SleepPhrases, "dinlemeyi bırak", "dinlemeyi durdur", "uyku moduna geç"],
                SleepExact = [.. english.SleepExact, "uyu", "sus", "beni dinleme", "uyku modu"],
                Continuation = ["ve", "veya", "ile", "için", "ama", "bir", "bu", "şu", "sonra", "en", "daha"]
            }
        }, active.ActiveLanguages);
    }

    /// <summary>
    /// True only when nothing but a confirmation was said. "Evet" inside a longer sentence must not approve an action.
    /// </summary>
    public static bool IsConfirmation(string? text, string wakeWord)
    {
        bool confirmed = false;
        foreach (var word in Words(text))
        {
            if (ConfirmWords.Contains(word)) confirmed = true;
            else if (!ConfirmCompanions.Contains(word) && word != VoiceCommandParsers.FoldTurkish(wakeWord)) return false;
        }
        return confirmed;
    }

    /// <summary>The part of a partial text that will no longer change into a different word.</summary>
    public static string SettledText(string raw, double quietSeconds)
    {
        raw = raw.Trim();
        if (raw.Length == 0 || quietSeconds >= WordSettledSeconds || raw[^1] is '.' or '!' or '?') return raw;
        int lastSpace = raw.LastIndexOf(' ');
        return lastSpace < 0 ? string.Empty : raw[..lastSpace];
    }

    /// <summary>
    /// Rejoins a wake word the model split into Turkish words ("Ben son hava nasıl" → "Benson hava nasıl").
    /// First-person sentences ("ben son maçı izledim") are left alone.
    /// </summary>
    public static string JoinSplitWakeWord(string text, string wakeWord)
    {
        var target = string.Concat(Words(wakeWord));
        if (target.Length < 4 || string.IsNullOrWhiteSpace(text)) return text;

        var tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // "Heybanson": the greeting and a slightly misheard name written as one word.
        if (tokens[0].Length > 6 && tokens[0].StartsWith("hey", StringComparison.OrdinalIgnoreCase) &&
            WakeWordMatcher.MatchesWakeToken(tokens[0][3..], wakeWord))
        {
            return string.Join(' ', ["Hey", wakeWord.Trim(), .. tokens[1..]]);
        }

        var joined = string.Empty;
        for (int used = 1; used <= Math.Min(4, tokens.Length); used++)
        {
            joined += string.Concat(Words(tokens[used - 1]));
            bool hey = joined == "hey" + target;
            if (!hey && joined != target) continue;
            if (used == 1) return text;

            var rest = tokens[used..];
            if (rest.Length > 0)
            {
                var first = string.Concat(Words(rest[0]));
                var last = string.Concat(Words(rest[^1]));
                if (first is "kez" or "defa" || last.EndsWith('m')) return text;
            }
            return string.Join(' ', [.. hey ? new[] { "Hey" } : [], wakeWord.Trim(), .. rest]);
        }
        return text;
    }

    /// <summary>
    /// True for "ben son kez söylüyorum": the live text may briefly read it as the wake word, but the finished
    /// sentence shows nobody called Benson.
    /// </summary>
    public static bool OnlySoundsLikeWakeWord(string text, string wakeWord)
    {
        var words = Words(text).ToArray();
        return words.Length > 2 && words[0] + words[1] == string.Concat(Words(wakeWord)) && JoinSplitWakeWord(text, wakeWord) == text;
    }

    private static IEnumerable<string> Words(string? text)
    {
        var folded = VoiceCommandParsers.FoldTurkish(text);
        int start = -1;
        for (int i = 0; i <= folded.Length; i++)
        {
            bool letter = i < folded.Length && char.IsLetter(folded[i]);
            if (letter && start < 0) start = i;
            if (letter || start < 0) continue;
            yield return folded[start..i];
            start = -1;
        }
    }
}
