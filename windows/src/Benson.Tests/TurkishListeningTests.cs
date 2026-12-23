using Benson.Core.Audio;
using Benson.Core.Models;
using Benson.Core.Security;
using Benson.Core.State;
using NUnit.Framework;

namespace Benson.Tests;

public sealed class TurkishListeningTests
{
    [TestCase("Ben son", "Benson")]
    [TestCase("Ben son hava nasıl", "Benson hava nasıl")]
    [TestCase("Hey ben son sesi kapat", "Hey Benson sesi kapat")]
    [TestCase("Heybanson sesi kapat", "Hey Benson sesi kapat")]
    [TestCase("Ben son kez söylüyorum", "Ben son kez söylüyorum")]
    [TestCase("Ben son maçı izledim", "Ben son maçı izledim")]
    [TestCase("Ben sonra gelirim", "Ben sonra gelirim")]
    [TestCase("Benson sesi kapat", "Benson sesi kapat")]
    public void SplitWakeWord_IsRejoined_ButNotInOrdinarySentences(string heard, string expected) =>
        Assert.That(TurkishSpeech.JoinSplitWakeWord(heard, "Benson"), Is.EqualTo(expected));

    [TestCase("Ben son kez söylüyorum.", true)]
    [TestCase("Ben son hava nasıl?", false)]
    [TestCase("Benson hava nasıl?", false)]
    public void FinishedSentence_CancelsAFalseWake(string text, bool expected) =>
        Assert.That(TurkishSpeech.OnlySoundsLikeWakeWord(text, "benson"), Is.EqualTo(expected));

    [TestCase("benzin aldım")]
    [TestCase("benden bu kadar")]
    [TestCase("bensiz olmaz")]
    public void SimilarTurkishWords_DoNotWake(string text) =>
        Assert.That(VoiceTurnPolicy.ClassifyDormantWake(text, "benson").Kind, Is.EqualTo(DormantWakeKind.None));

    [TestCase("Evet", true)]
    [TestCase("Evet, onaylıyorum.", true)]
    [TestCase("Tamam", false)]
    [TestCase("Evet ama önce bak", false)]
    [TestCase("", false)]
    public void Confirmation_NeedsAClearYesAndNothingElse(string text, bool expected) =>
        Assert.That(TurkishSpeech.IsConfirmation(text, "benson"), Is.EqualTo(expected));

    [Test]
    public void UnfinishedWord_IsHeldBackUntilQuiet()
    {
        Assert.That(TurkishSpeech.SettledText("projeyi dur", 0.1), Is.EqualTo("projeyi"));
        Assert.That(TurkishSpeech.SettledText("projeyi dur", 0.4), Is.EqualTo("projeyi dur"));
    }

    [Test]
    public void TurkishWords_StopAndSleep_AndEnglishContinuationsDoNotDelay()
    {
        var lex = TurkishSpeech.WithTurkishWords(VoiceLexicon.Active);
        Assert.Multiple(() =>
        {
            Assert.That(VoiceTurnPolicy.IsExplicitStopIntent("benson dur", "benson", lex), Is.True);
            Assert.That(VoiceTurnPolicy.IsExplicitStopIntent("durdur", "benson", lex), Is.True);
            Assert.That(VoiceTurnPolicy.IsExplicitStopIntent("müziği durdur", "benson", lex), Is.False);
            Assert.That(VoiceTurnPolicy.IsDirectSleepCommand("benson uyu", "benson", lex), Is.True);
            Assert.That(VoiceEndpointPolicy.HasTrailingContinuationWord("ona mesaj at", lex), Is.False);
            Assert.That(VoiceEndpointPolicy.HasTrailingContinuationWord("spotify'ı aç ve", lex), Is.True);
        });
    }

    [Test]
    public async Task TurkishModel_IsTheLiveListener_AndWakesBenson()
    {
        using var rig = new Rig(installed: true, heard: "Benson");
        bool woke = false;
        rig.Controller.WakeDetected += () => woke = true;
        rig.Controller.Start();
        rig.Speak();
        await Until(() => woke);

        Assert.That(woke, Is.True);
        Assert.That(rig.Engine.Opened, Is.EqualTo(1));
        Assert.That(rig.Log, Does.Contain("English listener off"));
    }

    [Test]
    public void MissingTurkishModel_LeavesVoiceOff_InsteadOfListeningInEnglish()
    {
        using var rig = new Rig(installed: false, heard: "");
        rig.Controller.Start();

        Assert.That(rig.Engine.Opened, Is.Zero);
        Assert.That(rig.Log, Does.Contain("Voice is off until"));
        Assert.That(rig.Log, Does.Not.Contain("Earlybird-29M").And.Not.Contain("Windows Speech"));
    }

    [Test]
    public async Task ListeningStarts_WhenTheDownloadFinishes()
    {
        using var rig = new Rig(installed: false, heard: "");
        rig.Controller.Start();
        rig.Engine.IsInstalled = true;
        rig.State.IsParakeetInstalled = true;
        await Until(() => rig.Engine.Opened == 1);
        Assert.That(rig.Engine.Opened, Is.EqualTo(1));
    }

    [TestCase("Evet", null, true)]
    [TestCase("İptal", null, false)]
    [TestCase("Hayır", null, false)]
    [TestCase("Evet", "Evet ama önce bak", null)]
    public async Task ConfirmationQuestion_IsAnsweredInTurkish(string first, string? then, bool? expected)
    {
        using var rig = new Rig(installed: true, heard: first);
        bool? answer = null;
        rig.Controller.ConfirmationResolved += ok => answer = ok;
        rig.Controller.Start();
        rig.State.Phase = JarvisPhase.Confirming;
        rig.Controller.ResetForConfirmation();
        await Task.Delay(450); // the gate ignores the first moments of a question
        rig.Speak();
        if (then is not null)
        {
            await Task.Delay(150);
            rig.Engine.Heard = then;
            rig.Speak();
        }
        if (expected is null) await Task.Delay(900);
        else await Until(() => answer is not null);
        Assert.That(answer, Is.EqualTo(expected));
    }

    [Test]
    public void Defaults_NeverPutTurkishUsersOnAnEnglishModel()
    {
        Assert.That(AppState.ResolveDefaultParakeetChoice(null, hasV2Cached: true, hasV3Cached: true, "tr-TR"), Is.EqualTo(ParakeetModelChoice.TurkishStreaming));

        using var rig = new Rig(installed: true, heard: "");
        rig.State.ParakeetModelChoice = ParakeetModelChoice.EnglishV2;
        rig.State.SttMode = STTProviderMode.Earlybird;
        Assert.That(rig.State.ShouldListenInTurkish(turkishModelInstalled: true), Is.False);
        rig.State.ParakeetModelChoice = ParakeetModelChoice.TurkishStreaming;
        Assert.That(rig.State.SttMode, Is.EqualTo(STTProviderMode.Parakeet));
        Assert.That(rig.State.VoicePackMode(STTProviderMode.Groq).RequiresParakeet(), Is.True);
    }

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 150 && !done(); i++) await Task.Delay(20);
    }

    private sealed class Rig : IDisposable
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("benson-turkish-live-").FullName;
        private readonly EarlybirdLocalStt _listener = new();

        public AppState State { get; }
        public FakeEngine Engine { get; }
        public VoiceTurnPolicyTests.FakeAudioCaptureService Capture { get; } = new();
        public WakeAndSttController Controller { get; }
        public string Log => string.Join('\n', State.GetRecentLog());

        /// <summary>A loud tone: silence never reaches the live listener.</summary>
        public void Speak()
        {
            for (int frame = 0; frame < 10; frame++)
                Capture.Raise(Enumerable.Range(0, 1_600).Select(i => 0.3f * MathF.Sin(i * 0.2f)).ToArray());
        }

        public Rig(bool installed, string heard)
        {
            Engine = new FakeEngine { IsInstalled = installed, Heard = heard };
            State = new AppState(new InMemorySecretStore(), settingsPath: Path.Combine(_dir, "settings.json"), eventsLogPath: Path.Combine(_dir, "events.log"))
            {
                SttMode = STTProviderMode.Parakeet,
                ParakeetModelChoice = ParakeetModelChoice.TurkishStreaming,
                WakeWord = "benson",
                EnableChimes = false,
                UseSileroVad = false
            };
            _listener.SelectEngine = () => State.ShouldListenInTurkish(Engine.IsInstalled) ? Engine : null;
            Controller = new WakeAndSttController(
                State, new InMemorySecretStore(), Capture, _listener, new VoiceTurnPolicyTests.FakeParakeetStt { Transcript = heard },
                new VoiceTurnPolicyTests.FakeSileroVad(), new VoiceTurnPolicyTests.FakeWindowsSpeechEngine(),
                new VoiceTurnPolicyTests.FakeSoundCuePlayer(), hasRunningTask: () => false);
        }

        public void Dispose()
        {
            Controller.Stop();
            Controller.Dispose();
            _listener.Dispose();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }
    }

    private sealed class FakeEngine : ILiveSpeechEngine
    {
        public string Name => "fake TR";
        public bool IsInstalled { get; set; }
        public string Heard { get; set; } = string.Empty;
        public int Opened;

        public ILiveSpeechStream Open()
        {
            Interlocked.Increment(ref Opened);
            return new Stream(this);
        }

        private sealed class Stream(FakeEngine engine) : ILiveSpeechStream
        {
            public double DurationSeconds => 0;
            public EarlybirdUpdate Feed(ReadOnlySpan<float> samples16k) => new(0, engine.Heard, [], []);
            public EarlybirdUpdate Finish() => new(0, engine.Heard, [], []);
            public void Reset() { }
            public void Dispose() { }
        }
    }
}
