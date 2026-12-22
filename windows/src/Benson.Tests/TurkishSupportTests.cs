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
}
