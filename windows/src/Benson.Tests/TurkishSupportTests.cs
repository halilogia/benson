using System.Text;
using Benson.Core.Audio;
using Benson.Core.Networking;
using NUnit.Framework;

namespace Benson.Tests;

[TestFixture]
public sealed class TurkishSupportTests
{
    [TestCase("İSTANBUL", "istanbul")]
    [TestCase("HESAP MAKİNESİ AÇ", "hesap makinesi aç")]
    [TestCase("GITHUB'I AÇ", "github'i aç")]
    [TestCase("IĞDIR", "iğdir")]
    public void FoldTurkish_NormalizesTurkishAndEnglishLettersSafely(string input, string expected)
    {
        Assert.That(VoiceCommandParsers.FoldTurkish(input), Is.EqualTo(expected));
    }

    [TestCase("youtube aç", false, "youtube")]
    [TestCase("youtubu aç", false, "youtube")]
    [TestCase("youtubeyi aç", false, "youtube")]
    [TestCase("youtube'u aç", false, "youtube")]
    [TestCase("youtube sitesine git", false, "youtube")]
    [TestCase("youtube aç lütfen", false, "youtube")]
    [TestCase("youtube açabilir misin?", false, "youtube")]
    [TestCase("YOUTUBE AÇ", false, "youtube")]
    [TestCase("HESAP MAKİNESİ AÇ", false, "calculator")]
    [TestCase("not defteri aç", false, "notepad")]
    [TestCase("chrome aç", false, "chrome")]
    [TestCase("tarayıcıyı aç", false, "chrome")]
    [TestCase("dosya gezgini aç", false, "explorer")]
    [TestCase("komut satırını aç", false, "terminal")]
    [TestCase("görev yöneticisini aç", false, "task manager")]
    [TestCase("spotify açsana", false, "spotify")]
    [TestCase("GITHUB'I AÇ", false, "github")]
    [TestCase("whatsapp başlat", false, "whatsapp")]
    [TestCase("youtube kapat", true, "youtube")]
    [TestCase("youtube sekmesini kapat", true, "youtube")]
    [TestCase("chrome'u kapat", true, "chrome")]
    [TestCase("not defterini kapat", true, "notepad")]
    [TestCase("spotify kapatır mısın", true, "spotify")]
    [TestCase("Krom'u kapat!", true, "chrome")]
    [TestCase("YouTube'u aç.", false, "youtube")]
    public void TryExtractTurkishOpenCloseTarget_MatchesValidCommands(string input, bool expectedClose, string expectedTarget)
    {
        bool ok = VoiceCommandParsers.TryExtractTurkishOpenCloseTarget(input, out bool isClose, out string target);
        Assert.That(ok, Is.True, $"Expected match for '{input}'");
        Assert.That(isClose, Is.EqualTo(expectedClose));
        Assert.That(target, Is.EqualTo(expectedTarget));
    }

    [TestCase("chrome sekmesini kapat")]
    [TestCase("chrome penceresini kapat")]
    [TestCase("not defteri penceresini kapat")]
    [TestCase("dosya gezgini kapat")]
    [TestCase("explorer kapat")]
    [TestCase("bilgisayarı kapat")]
    [TestCase("bilgisayarımı kapat")]
    [TestCase("sistemi kapat")]
    [TestCase("pc kapat")]
    [TestCase("windows kapat")]
    [TestCase("sesi kapat")]
    [TestCase("bunu kapat")]
    [TestCase("geri git")]
    [TestCase("chrome'u yeniden başlat")]
    [TestCase("youtube aç ve müzik ara")]
    [TestCase("youtube aç, spotify aç")]
    [TestCase("chrome aç sonra github aç")]
    [TestCase("youtube'da kedi ara")]
    [TestCase("not defterine merhaba yaz")]
    public void TryExtractTurkishOpenCloseTarget_RejectsUnsafeOrMultiStepCommands(string input)
    {
        bool ok = VoiceCommandParsers.TryExtractTurkishOpenCloseTarget(input, out _, out string target);
        Assert.That(ok, Is.False, $"Expected rejection for '{input}', got target '{target}'");
    }

    [TestCase("tr-TR", "tr")]
    [TestCase("tr_TR", "tr")]
    [TestCase("Turkish", "tr")]
    [TestCase("Türkçe", "tr")]
    [TestCase("en-US", "en")]
    [TestCase("English", "en")]
    [TestCase("auto", "")]
    [TestCase("", "")]
    [TestCase(null, "")]
    public void CloudSttClient_NormalizeLanguageTag(string? input, string expected)
    {
        Assert.That(CloudSttClient.NormalizeLanguageTag(input), Is.EqualTo(expected));
    }

    [TestCase("{\"text\":\"İzlediğiniz için teşekkürler.\"}")]
    [TestCase("{\"text\":\"Teşekkürler!\"}")]
    [TestCase("{\"text\":\"Abone olmayı unutmayın.\"}")]
    [TestCase("{\"text\":\"Altyazı M.K.\"}")]
    [TestCase("{\"text\":\"Hoşça kalın\"}")]
    public void CloudSttClient_FiltersTurkishSilenceHallucinations(string json)
    {
        Assert.That(CloudSttClient.ParseTranscriptionResponse(json), Is.Null);
    }

    [Test]
    public void CloudSttClient_KeepsRealTurkishCommandAndRespectsAutoLanguage()
    {
        Assert.That(CloudSttClient.ParseTranscriptionResponse("{\"text\":\"YouTube aç\"}"), Is.EqualTo("YouTube aç"));

        byte[] wav = CloudSttClient.WrapPcm16kMonoInWav(new short[320]);
        byte[] trBody = CloudSttClient.BuildMultipartBody(wav, "whisper-large-v3-turbo", "tr-TR", "Benson Windows asistanı", "B");
        string trText = Encoding.UTF8.GetString(trBody);
        Assert.That(trText, Does.Contain("name=\"language\"\r\n\r\ntr\r\n"));

        byte[] autoBody = CloudSttClient.BuildMultipartBody(wav, "whisper-large-v3-turbo", "auto", "Benson", "B");
        string autoText = Encoding.UTF8.GetString(autoBody);
        Assert.That(autoText, Does.Not.Contain("name=\"language\""));

        var misses = CloudSttClient.PhoneticWakeNearMisses("benson");
        Assert.That(misses, Does.Contain("bensın"));
        Assert.That(misses, Does.Contain("ben son"));
    }

    [TestCase("sesi kıs", "volume down")]
    [TestCase("Sesi Aç.", "volume up")]
    [TestCase("SESİ KIS lütfen", "volume down")]
    [TestCase("sesi kapat", "mute")]
    [TestCase("sesi geri aç", "volume up")]
    [TestCase("duraklat", "play pause")]
    [TestCase("videoyu durdur", "play pause")]
    [TestCase("sıradaki şarkı", "next track")]
    [TestCase("önceki şarkı", "previous track")]
    [TestCase("durdur", null)]
    [TestCase("devam et", null)]
    [TestCase("sesi kıs ve youtube aç", null)]
    [TestCase("ses ayarlarını aç", null)]
    [TestCase("", null)]
    public void ToCanonicalLocalCommand_MatchesWholePhrasesOnly(string input, string? expected)
    {
        Assert.That(TurkishCommands.ToCanonicalLocalCommand(input), Is.EqualTo(expected));
    }

    [TestCase("Şunu hatırla: X hesabım halilogia.", "X hesabım halilogia")]
    [TestCase("ŞUNU HATIRLA, İş mailim Gmail", "İş mailim Gmail")]
    [TestCase("hatırla ki kahveyi şekersiz içerim", "kahveyi şekersiz içerim")]
    [TestCase("X hesabım halilogia, bunu unutma", "X hesabım halilogia")]
    [TestCase("remember that my X handle is halilogia", "my X handle is halilogia")]
    public void MemoryCommand_RemembersFactWithOriginalCasing(string input, string expected)
    {
        var fromStore = Benson.Core.Brain.JarvisMemoryStore.ParseVoiceCommand(input);
        Assert.That(fromStore?.Kind, Is.EqualTo(Benson.Core.Models.MemoryCommandKind.Remember));
        Assert.That(fromStore!.Fact, Is.EqualTo(expected));
        Assert.That(VoiceCommandParsers.ParseMemoryCommand(input), Is.EqualTo(fromStore));
    }

    [TestCase("bana yarın toplantıyı hatırlat")]
    [TestCase("beni unutma")]
    [TestCase("şunu hatırla")]
    [TestCase("hatırla geçen hafta ne demiştim?")]
    [TestCase("hafızadaki dosyaları sil")]
    public void MemoryCommand_IgnoresOtherSentences(string input)
    {
        Assert.That(TurkishCommands.ParseMemoryCommand(input), Is.Null);
    }

    [Test]
    public void MemoryCommand_ClearsOnlyOnExactPhrase()
    {
        Assert.That(TurkishCommands.ParseMemoryCommand("Hafızanı sil.")?.Kind, Is.EqualTo(Benson.Core.Models.MemoryCommandKind.ForgetAll));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TestLog_IsWrittenOnlyWhenOn_AndHidesTypedText(bool on)
    {
        var dir = Directory.CreateTempSubdirectory("benson-testlog-").FullName;
        try
        {
            var settings = Path.Combine(dir, "settings.json");
            File.WriteAllText(settings, on ? """{"TestLogging": true}""" : "{}");
            var state = new Benson.Core.State.AppState(new Benson.Core.Security.InMemorySecretStore(), settingsPath: settings, eventsLogPath: Path.Combine(dir, "events.log"));
            var plan = new Benson.Core.Models.ModelPlanResponse
            {
                Actions = [new() { Op = "press", Target = "Profil" }, new() { Op = "type", Text = "gizli yazı" }]
            };
            state.AppendTestLog(Benson.Core.State.RunHistory.TurnLine(
                2, new(plan, 840, "model-x", new(1200, 900, 0, 60, 0.0001)), Benson.Core.Models.ReasoningEffortLevel.Lowest, null));

            var log = Path.Combine(dir, "test.log");
            Assert.That(File.Exists(log), Is.EqualTo(on));
            if (on)
                Assert.That(File.ReadAllText(log), Does.Contain("Turn 2 [model-x").And.Contain("press Profil; type 10 chars").And.Not.Contain("gizli"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void RunHistory_WritesHeaderOnce_AndNeverTheCommandText()
    {
        var path = Path.Combine(Path.GetTempPath(), $"benson-runs-{Guid.NewGuid():N}.csv");
        try
        {
            var run = new Benson.Core.Brain.TaskRunSummary(Guid.NewGuid(), "gizli komut", Benson.Core.Brain.TaskRunOutcome.Completed, 3, 2, 0, false, null);
            var at = new DateTimeOffset(2026, 12, 23, 2, 35, 44, TimeSpan.FromHours(3));
            Benson.Core.State.RunHistory.Append(path, at, run, TimeSpan.FromSeconds(20.7), 0.0021, "meta/muse-ember-1.1");
            Benson.Core.State.RunHistory.Append(path, at, run with { HandledLocally = true }, TimeSpan.FromMilliseconds(20), 0);

            Assert.That(File.ReadAllLines(path), Is.EqualTo(new[]
            {
                "time,path,outcome,seconds,turns,actions,usd,model",
                "2026-12-23T02:35:44+03:00,model,Completed,20.70,3,2,0.002100,meta/muse-ember-1.1",
                "2026-12-23T02:35:44+03:00,local,Completed,0.02,3,2,0.000000,"
            }));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void TurkishStreaming_HasItsOwnFolderAndFiles()
    {
        var choice = Benson.Core.Models.ParakeetModelChoice.TurkishStreaming;
        Assert.That(Benson.Core.Models.BensonPaths.ParakeetModelDirectoryFor(choice), Does.EndWith("turkish-stt-66m-v2"));
        Assert.That(Benson.Core.Models.BensonPaths.RequiredFilesFor(choice), Does.Contain("joiner.int8.onnx"));
    }
}
