using System.IO;
using SherpaOnnx;

namespace Benson.Windows.Audio;

/// <summary>Turns one finished utterance (16 kHz mono) into text, whatever kind of Sherpa-ONNX model is behind it.</summary>
internal abstract class LocalSpeechDecoder : IDisposable
{
    public abstract string Decode(float[] samples16k);
    public abstract void Dispose();
}

/// <summary>Whole-utterance models: Parakeet and Whisper.</summary>
internal sealed class OfflineSpeechDecoder(OfflineRecognizerConfig config) : LocalSpeechDecoder
{
    private readonly OfflineRecognizer _recognizer = new(config);

    public override string Decode(float[] samples16k)
    {
        using var stream = _recognizer.CreateStream();
        stream.AcceptWaveform(16000, samples16k);
        _recognizer.Decode(stream);
        return stream.Result.Text ?? string.Empty;
    }

    public override void Dispose() => _recognizer.Dispose();
}

/// <summary>Streaming transducers, fed the whole utterance at once.</summary>
internal sealed class StreamingSpeechDecoder(OnlineRecognizer recognizer) : LocalSpeechDecoder
{
    // The encoder looks ahead, so without this silence the last word is dropped.
    private const int FlushSilenceSamples = 16_000;

    // Raises the wake word over similar Turkish words ("benzin", "ben son"). Measured: 6 already damages other commands.
    private const float WakeWordBoost = 4f;
    private static readonly object WakeFilesLock = new();

    private readonly OnlineRecognizer _recognizer = recognizer;

    public static StreamingSpeechDecoder ForTurkish(string modelDir, string wakeWord) =>
        new(CreateTurkishRecognizer(modelDir, wakeWord));

    public static OnlineRecognizer CreateTurkishRecognizer(string modelDir, string wakeWord)
    {
        var cfg = new OnlineRecognizerConfig();
        cfg.FeatConfig.SampleRate = 16000;
        cfg.FeatConfig.FeatureDim = 80;
        cfg.ModelConfig.Transducer.Encoder = Path.Combine(modelDir, "encoder.int8.onnx");
        cfg.ModelConfig.Transducer.Decoder = Path.Combine(modelDir, "decoder.int8.onnx");
        cfg.ModelConfig.Transducer.Joiner = Path.Combine(modelDir, "joiner.int8.onnx");
        cfg.ModelConfig.Tokens = Path.Combine(modelDir, "tokens.txt");
        cfg.ModelConfig.NumThreads = 1; // more threads do not speed up a single stream
        cfg.ModelConfig.Provider = "cpu";
        cfg.ModelConfig.Debug = 0;
        cfg.DecodingMethod = "modified_beam_search";
        cfg.MaxActivePaths = 4;
        cfg.EnableEndpoint = 0;
        if (WriteWakeWordFiles(modelDir, wakeWord) is { } files)
        {
            cfg.ModelConfig.ModelingUnit = "bpe";
            cfg.ModelConfig.BpeVocab = files.Vocab;
            cfg.HotwordsFile = files.Hotwords;
            cfg.HotwordsScore = WakeWordBoost;
        }
        return new OnlineRecognizer(cfg);
    }

    /// <summary>Sherpa reads the boosted words and the word-piece list from files; both are derived, so they sit beside the model.</summary>
    private static (string Vocab, string Hotwords)? WriteWakeWordFiles(string modelDir, string wakeWord)
    {
        var word = new string((wakeWord ?? string.Empty).Where(c => char.IsLetter(c) || c == ' ').ToArray()).Trim();
        if (word.Length < 3) return null;
        try
        {
            var pieces = File.ReadAllLines(Path.Combine(modelDir, "tokens.txt"))
                .Select(line => line.Split(' '))
                .Where(parts => parts.Length == 2 && int.TryParse(parts[1], out _))
                .Select(parts => (Text: parts[0], Id: int.Parse(parts[1])))
                .ToList();
            var known = pieces.Where(p => p.Id > 2).SelectMany(p => p.Text).ToHashSet();
            if (word.Any(c => c != ' ' && (!known.Contains(c) || !known.Contains(char.ToUpperInvariant(c))))) return null;

            var vocab = Path.Combine(modelDir, "wake-vocab.txt");
            var hotwords = Path.Combine(modelDir, "wake-word.txt");
            lock (WakeFilesLock) // the live and the final recognizer can load at the same time
            {
                WriteIfChanged(vocab, string.Concat(pieces.Select(p => $"{p.Text}\t{-Math.Max(0, p.Id - 3)}\n")));
                WriteIfChanged(hotwords, $"{char.ToUpperInvariant(word[0])}{word[1..]}\n{word.ToLowerInvariant()}\n");
            }
            return (vocab, hotwords);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // listening still works, only without the boost
        }
    }

    private static void WriteIfChanged(string path, string content)
    {
        if (!File.Exists(path) || File.ReadAllText(path) != content) File.WriteAllText(path, content);
    }

    public override string Decode(float[] samples16k)
    {
        using var stream = _recognizer.CreateStream();
        stream.AcceptWaveform(16000, samples16k);
        stream.AcceptWaveform(16000, new float[FlushSilenceSamples]);
        stream.InputFinished();
        while (_recognizer.IsReady(stream))
            _recognizer.Decode(stream);
        return _recognizer.GetResult(stream).Text ?? string.Empty;
    }

    public override void Dispose() => _recognizer.Dispose();
}
