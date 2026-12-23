using Benson.Core.Audio;
using Benson.Core.Models;
using SherpaOnnx;

namespace Benson.Windows.Audio;

/// <summary>Live listening with the Turkish streaming model (Powered by mihu), used instead of the English Earlybird.</summary>
public sealed class TurkishLiveSpeechEngine(Func<string> wakeWord, Action<string>? log = null) : ILiveSpeechEngine
{
    public string Name => "mihu TR";

    public bool IsInstalled => BensonPaths.IsParakeetModelInstalled(ParakeetModelChoice.TurkishStreaming);

    public ILiveSpeechStream Open()
    {
        var stream = new LiveStream(
            StreamingSpeechDecoder.CreateTurkishRecognizer(BensonPaths.ParakeetModelDirectoryFor(ParakeetModelChoice.TurkishStreaming), wakeWord()),
            wakeWord());
        log?.Invoke("Turkish live listening ready (mihu)");
        return stream;
    }

    private sealed class LiveStream(OnlineRecognizer recognizer, string wakeWord) : ILiveSpeechStream
    {
        private const int SampleRate = 16_000;
        private const float TargetPeak = 0.5f;
        private const float MaxGain = 8f;

        private OnlineStream _stream = recognizer.CreateStream();
        private string _raw = string.Empty;
        private long _samples;
        private long _lastChangeAt;
        private float _chunkPeak;
        private long _lastLoudAt;
        private float _peak = 0.15f; // kept across resets, so the level settles on this microphone

        public double DurationSeconds => (double)_samples / SampleRate;

        public EarlybirdUpdate Feed(ReadOnlySpan<float> samples16k)
        {
            _stream.AcceptWaveform(SampleRate, Amplify(samples16k));
            _samples += samples16k.Length;
            if (_chunkPeak > _peak * 0.2f) _lastLoudAt = _samples;
            Decode();
            return Current((double)(_samples - _lastChangeAt) / SampleRate);
        }

        public EarlybirdUpdate Finish()
        {
            _stream.AcceptWaveform(SampleRate, new float[SampleRate]);
            _stream.InputFinished();
            Decode();
            var result = Current(double.MaxValue);
            Reset();
            return result;
        }

        public void Reset()
        {
            _stream.Dispose();
            _stream = recognizer.CreateStream();
            _raw = string.Empty;
            _samples = _lastChangeAt = _lastLoudAt = 0;
        }

        public void Dispose()
        {
            _stream.Dispose();
            recognizer.Dispose();
        }

        private void Decode()
        {
            while (recognizer.IsReady(_stream)) recognizer.Decode(_stream);
            var text = recognizer.GetResult(_stream).Text ?? string.Empty;
            if (text == _raw) return;
            _raw = text;
            _lastChangeAt = _samples;
        }

        private EarlybirdUpdate Current(double quietSeconds)
        {
            var text = TurkishSpeech.SettledText(_raw, quietSeconds);
            // Text lags behind speech, so the microphone must be quiet too before "ben son" counts as the wake word.
            double silentSeconds = Math.Min(quietSeconds, (double)(_samples - _lastLoudAt) / SampleRate);
            if (silentSeconds >= TurkishSpeech.WakeSettledSeconds) text = TurkishSpeech.JoinSplitWakeWord(text, wakeWord);
            // No word confidences: the model gives none, and an empty list never passes a confidence check.
            return new EarlybirdUpdate(DurationSeconds, text, [], []);
        }

        /// <summary>Quiet microphones lose words, so speech is raised toward one level using the recent peak.</summary>
        private float[] Amplify(ReadOnlySpan<float> samples)
        {
            float peak = 0f;
            foreach (float s in samples) peak = Math.Max(peak, Math.Abs(s));
            _chunkPeak = peak;
            _peak = Math.Max(Math.Max(peak, _peak * MathF.Pow(0.97f, (float)samples.Length / SampleRate)), 0.02f);
            float gain = Math.Min(MaxGain, TargetPeak / _peak);
            var output = new float[samples.Length];
            for (int i = 0; i < output.Length; i++) output[i] = samples[i] * gain;
            return output;
        }
    }
}
