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
internal sealed class StreamingSpeechDecoder(OnlineRecognizerConfig config) : LocalSpeechDecoder
{
    // The encoder looks ahead, so without this silence the last word is dropped.
    private const int FlushSilenceSamples = 16_000;

    private readonly OnlineRecognizer _recognizer = new(config);

    public static StreamingSpeechDecoder ForTurkish(string modelDir)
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
        return new StreamingSpeechDecoder(cfg);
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
