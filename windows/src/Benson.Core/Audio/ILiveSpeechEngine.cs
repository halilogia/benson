namespace Benson.Core.Audio;

/// <summary>
/// A live speech model that replaces the bundled English Earlybird inside <see cref="EarlybirdLocalStt"/>.
/// The platform project implements it, because the core has no speech runtime of its own.
/// </summary>
public interface ILiveSpeechEngine
{
    string Name { get; }

    /// <summary>False until the model is downloaded. English is not used in its place.</summary>
    bool IsInstalled { get; }

    /// <summary>Loads the model. Can take seconds, so it is called on the listening loop, never on the UI thread.</summary>
    ILiveSpeechStream Open();
}

/// <summary>One open listening session. Used by a single thread.</summary>
public interface ILiveSpeechStream : IDisposable
{
    double DurationSeconds { get; }

    /// <summary>Adds 16 kHz mono audio and returns the text heard so far.</summary>
    EarlybirdUpdate Feed(ReadOnlySpan<float> samples16k);

    EarlybirdUpdate Finish();

    void Reset();
}
