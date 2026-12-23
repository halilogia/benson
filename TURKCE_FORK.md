# Benson — Türkçe Fork Değişiklikleri

Bu dosya, `kenveroworks/benson` üzerine yapılan (`halilogia/benson`) Türkçe geliştirmelerini, güvenlik düzeltmelerini ve kurulum adımlarını özetler.

## 1. Eklenen Özellikler ve Güvenlik Düzeltmeleri

### A. Türkçe Yerel Hızlı Komutlar (`$0.000`, API çağırmaz)
- **Dosyalar:**
  - `windows/src/Benson.Core/Audio/VoiceCommandParsers.cs` (`FoldTurkish`, `TryExtractTurkishOpenCloseTarget`)
  - `windows/src/Benson.Core/Brain/JarvisOrchestrator.cs` (ortak `ExecuteFastOpenCloseAsync` yürütücüsü)
- **Türkçe karakter normalizasyonu:** `FoldTurkish` (`İ/I/ı → i`, combining dot temizliği) sayesinde `HESAP MAKİNESİ AÇ`, `GITHUB'I AÇ` gibi büyük harfli ve Türkçe karakterli komutlar güvenle eşleşir.
- **Desteklenen örnek komutlar:**
  - Açma: `youtube aç`, `youtubu aç`, `youtubeyi aç`, `youtube'u aç`, `youtube sitesine git`, `youtube aç lütfen`, `youtube açabilir misin`, `chrome aç`, `tarayıcıyı aç`, `not defteri aç`, `hesap makinesi aç`, `dosya gezgini aç`, `komut satırını aç`, `görev yöneticisini aç`, `spotify açsana`, `discord aç`, `whatsapp başlat`, `github aç`, `gmail aç`, `google aç`, `chatgpt aç`.
  - Kapatma (yalnız izinli hedef tablosu): `youtube kapat`, `youtube sekmesini kapat`, `chrome'u kapat`, `not defterini kapat`, `spotify kapatır mısın`.
- **Güvenlik ve kapsam korumaları:**
  - `"chrome sekmesini kapat"` veya `"not defteri penceresini kapat"` gibi uygulama düzeyinde **sekme/pencere** kapatma istekleri hızlı yoldan çıkarılır (tüm uygulamayı yanlışlıkla kapatmaz).
  - `dosya gezgini kapat`, `explorer kapat`, `bilgisayarı kapat`, `bilgisayarımı kapat`, `sistemi kapat`, `pc kapat`, `windows kapat` komutları yerel hızlı yoldan çıkarılır (doğrudan kapatılmaz, sonraki güvenlikli akışa bırakılır).
  - `"sesi kapat"`, `"bunu kapat"`, `"geri git"` gibi bilinmeyen hedefler bulanık eşleşmeye gitmez.
  - Çoklu/virgüllü komutlar (`youtube aç, spotify aç`, `youtube aç ve müzik ara`) **kelime bazlı** token kontrolüyle ayırt edilir (`araba`/`araç` veya `yazıcı` gibi kelimelerde alt dize çakışması yaşanmaz).
  - `SafetyGate` risk ve gizlilik kontrolleri aynen korunur.

### B. Türkçe Bulut Ses (STT) Desteği
- **Dosyalar:**
  - `windows/src/Benson.Core/Models/AppSettings.cs` (`SttLanguage` varsayılan `"tr"`)
  - `windows/src/Benson.Core/State/AppState.cs` (`SttLanguage` özelliği)
  - `windows/src/Benson.Core/Networking/CloudSttClient.cs` (`NormalizeLanguageTag`, Türkçe varsayılan `promptHint`, Türkçe `SilenceHallucinations` filtresi, `"bensın"`/`"ben son"` wake-word varyantları, `FoldTurkish` tabanlı doğrulama)
  - `windows/src/Benson.Core/Audio/WakeAndSttController.cs` (3 çağrı noktasından `_appState.SttLanguage` aktarımı)
- Groq (`whisper-large-v3-turbo`) veya OpenAI (`gpt-4o-mini-transcribe`) anahtarı bağlandığında Türkçe konuşma tanınır (`tr-TR`/`Turkish`/`Türkçe` → `tr`; `auto` → dil alanı gönderilmez).

### C. %100 Ücretsiz, Sınırsız, Çevrimdışı Türkçe Whisper (`Sherpa-ONNX`) — Kurulum Sihirbazı ve Ayarlar Dahil
- **Dosyalar:**
  - `windows/src/Benson.Core/Models/CoreEnums.cs` (`ParakeetModelChoice.TurkishWhisper`, `"Türkçe (Whisper)"`, `"Whisper TR"`, `"whisper-tr"`, `"~198 MB"`)
  - `windows/src/Benson.Core/Models/AppSettings.cs` (`TurkishWhisperRequiredFiles`, `RequiredFilesFor`)
  - `windows/src/Benson.Core/State/AppState.cs` (`tr-*` sistem dilinde otomatik `TurkishStreaming` varsayılanı)
  - `windows/src/Benson.Windows/Audio/SherpaParakeetStt.cs` (resmî SHA-256 sabitli `sherpa-onnx-whisper-base.tar.bz2` indirme, `ModelConfig.Whisper`, `Language = "tr"`, `FeatureDim = 80`, aynı ön ekli dosya eşleştirme ve Parakeet fallback)
  - `windows/src/Benson.Windows/UI/BensonApplication.cs` (`() => _state.SttLanguage` bağlantısı)
- **Kurulum Sihirbazı (Setup) ve Ayarlar:**
  - `English (v2)` ve `Multilingual (v3)` yanında **`Türkçe (Whisper)` (~198 MB)** tek tıkla indirilebilir 3. seçenek olarak görünür.
  - Seçilince resmî `k2-fsa/sherpa-onnx` arşivini SHA-256 doğrulamasıyla (`911b2083efd7c0dca2ac3b358b75222660dc09fb716d64fbfc417ba6c99ff3de`) `%LOCALAPPDATA%\Benson\Models\whisper-tr` klasörüne kurar.
  - `base-encoder.int8.onnx`, `base-decoder.int8.onnx`, `base-tokens.txt` dosyaları kullanılır.
- **`Türkçe (mihu)` seçeneği (~68 MB, önerilen):** [`mihuai/turkish-stt-66m-v2`](https://huggingface.co/mihuai/turkish-stt-66m-v2) modeli, dosya başına SHA-256 doğrulamasıyla `turkish-stt-66m-v2` klasörüne kurulur. Türkçe Windows'ta (`tr-*`) yeni varsayılan budur. **Powered by mihu.**
  - Akışlı transducer olduğu için `OnlineRecognizer` kullanır (`windows/src/Benson.Windows/Audio/LocalSpeechDecoder.cs`).
  - Lisans: mihu Community License. Yıllık geliri 500.000 doların altında olanlara ücretsiz, "Powered by mihu" ibaresi zorunlu, ticari kullanımda kayıt istenebilir. Model depoya konmaz, kullanıcı resmî kaynaktan indirir.
- **Karşılaştırma (2026-12-23, 15 komut, gerçek kullanıcı sesi, kelime hatası):** whisper-base %67, whisper-small %41, `seda-v0.2-tiny` %27, `seda-v0.2` %20, **mihu %14**. whisper-small daha büyük, yavaş ve hatalı olduğu için eklenmedi.
- **Türkçede İngilizce dinleyici hiç çalışmaz (`TurkishLiveSpeechEngine.cs`, `TurkishSpeech.cs`):** `Türkçe (mihu)` seçiliyken canlı dinlemeyi de mihu yapar. Uyandırma, canlı yazı, "dur/uyu" ve onay soruları Türkçe metinle çalışır; Earlybird belleğe yüklenmez.
  - `EarlybirdLocalStt.SelectEngine` canlı motoru seçer. Çekirdek yalnız `ILiveSpeechEngine` arayüzünü bilir, sherpa kodu platform projesindedir ve Linux aynı dosyayı kullanır.
  - Model indirilmemişse sesli komut kapalı kalır ve Ayarlar bunu Türkçe söyler; İngilizce dinleyiciye dönülmez. İndirme bitince dinleme kendiliğinden başlar.
  - **Uyandırma sözcüğü** modele öğretilir (hotword, puan 4; 6 ve üstü gerçek komutları bozuyor). "Ben son" diye ayrılırsa birleştirilir, "ben son kez söylüyorum" gibi cümleler komut sayılmaz.
  - **Onay:** yalnız "evet / onayla / onaylıyorum" kabul edilir, tek başına "tamam" edilmez. Cümle "evet ama..." diye sürerse onaylanmaz. Ret: "hayır / iptal / vazgeç / dur".
  - Komut metnini konuşma bitince aynı model tüm sesi bir daha çözerek yazar. Bir şey duymazsa komut çalışmaz.
  - **Yanlış duyulanı düzeltme:** ayrı bir düzeltici yoktur. Türkçe dinlerken ilk adımda komutun yanına kısa bir not gider (`TurkishSpeech.MishearingNote`); komutu okuyan model en yakın anlamlı isteği seçer, gönderme/silme/satın almada emin değilse sorar. Yerel hızlı komutlar bu adımdan geçmez.
  - **Kurulum sihirbazı:** Türkçe Windows'ta ses adımı Türkçedir, mihu'yu indirir ve son sayfada mikrofonun duyduğunu canlı gösterir.
  - Bilinen eksik: `Türkçe (Whisper)` ya da bulut motoru seçiliyse ve mihu kurulu değilse konuşmanın başını hâlâ Earlybird bulur.
- **İzolasyon ve hata toleransı:**
  - Parakeet indirme/kurulu kontrolü `whisper-tr` klasöründen ayrıdır.
  - `SttLanguage` açıkça `"en"` seçilirse Türkçe Whisper yerine Parakeet kullanılır.
  - `"loaded"` kaydı `new OfflineRecognizer` başarılı olduktan sonra yazılır; bozuk/eksik Whisper dosyası yüklenemezse Parakeet kuruluysa otomatik fallback yapılır.

### D. Türkçe Ses/Medya ve "Hatırla" Komutları (`$0`, API çağırmaz)
- **Dosya:** `windows/src/Benson.Core/Audio/TurkishCommands.cs`. Yalnız tam ifade eşleşir, tanınmayan cümle modele gider.
- **Ses:** `sesi aç / yükselt / artır`, `sesi kıs / azalt / düşür`, `sesi kapat`, `sessize al`. `sesi geri aç` sesi yükseltir, çünkü sessize alma tuşu aç/kapa çalışır.
- **Medya:** `duraklat`, `müziği duraklat / durdur / devam ettir`, `videoyu duraklat / durdur / devam ettir`, `sonraki şarkı`, `sıradaki şarkıya geç`, `önceki şarkı`. Oynat ve duraklat aynı medya tuşudur.
- Yalın `durdur` ve `devam et` bilerek dışarıda: Benson'ın kendi görevini kastediyor olabilir. Tek kelimelik `duraklat` açık oturumda uyandırma sözcüğü ister (İngilizcedeki kuralla aynı).
- **Hafıza:** `şunu hatırla: …`, `hatırla ki …`, `…, bunu unutma`, `… aklında tut` cümleyi `%LOCALAPPDATA%\Benson\memory.md` dosyasına yazar. `hafızanı sil` hafızayı temizler.

### E. Komut Kayıtları
- `Logs\events.log`: her komut için yol (`local`/`model`), sonuç, süre, tur, eylem ve yaklaşık maliyet satırı; yerelde çalışan komutun ne yaptığı.
- `Logs\runs.csv`: aynı ölçümlerin kalıcı kaydı ve kullanılan model. **Komut metni yazılmaz.**
- `Logs\test.log`: yalnız `settings.json` içinde `"TestLogging": true` ise yazılır (varsayılan kapalı). Bütün kayıt satırlarını ve her model adımının süre, token, maliyet ve eylemlerini tutar. Komut metnini içerir, klavyeyle yazılan metnin yalnız uzunluğunu yazar.

### F. Daha Az Model Turu (deneysel)
> Yalnız sahte site ve sahte modelle doğrulandı. İlk gerçek denemelerde hızlanma görülmedi: biri 5 tur sürdü, biri uydurma adres açtı. Sonraki düzeltmeler gerçek modelle henüz ölçülmedi. Öğrenilen adresler gerçek kullanımda işe yaramazsa kaldırılacak.

- **Toplu adım:** model öngördüğü bütün adımları tek yanıtta yollar. Sayfa veya uygulama açan adımdan sonra Benson yeni ekranı kendisi bekler ve okur; güvenlik ve onay kontrolü yeni sayfaya göre yapılır. Eski ekran görüntüsünden seçilmiş koordinata tıklanmaz. Küçük modeller genel kurala uymadığı için kısa bir örnek (`PlanAheadNote`) her turda komutun yanına eklenir. Yeni açılan sayfada aranan yazı yoksa bekleme en fazla 5 sn sürer, ekran durulduysa daha erken biter.
- **Son kontrol:** model `done` ile birlikte görünmesi gereken yazıyı (`expect`) verir, Benson ekranda arar. Yazı görünürse ek tur yoktur; görünmezse iş bir kez modele döner. Önceden ekranda olan yazı kanıt sayılmaz.
- **Uydurma adres açılmaz:** model bir sitenin alt sayfasını yalnız adres gerçekten görüldüyse (komutta, ekranda, araç sonucunda, hafızada) açabilir. Değilse sitenin ana sayfası açılır ve model bağlantıya basar (`GuessedAddressPolicy`). Örnek: `x.com/profile` senin profilin değil, "profile" adlı kullanıcınındır.
- **Öğrenilen adresler:** yalnız gezinmeden oluşan ve başarıyla biten komutun son adresi `%LOCALAPPDATA%\Benson\routes.json` dosyasına komut metniyle birlikte yazılır, yalnız bu bilgisayarda durur ve benzer komutta modele ipucu olarak gider. Gizli pencereler, sorgu içeren adresler ve uzun numaralı (tek gönderi, sipariş) sayfalar kaydedilmez. `hafızanı sil` bunları da siler; `settings.json` içinde `"LearnRoutes": false` kapatır.
- **Süre dökümü:** `test.log` her turda ekran okuma, adım ve bekleme sürelerini ayrı yazar.

### G. Birim Testleri ve Proje Kuralları
- **Testler:** `windows/src/Benson.Tests/TurkishSupportTests.cs` ve `windows/src/Benson.Tests/SttAccuracyTests.cs` (`tr-TR` varsayılanı ve `TurkishWhisper` metadata kontrolleri dahil).
- **Proje kural dosyası:** `AGENTS.md` (İngilizce).

### H. OpenRouter Modellerinde Düşük Düşünme Ayarı
- **Dosya:** `windows/src/Benson.Core/Networking/CustomOpenAIClient.cs`.
- En düşük düşünme ayarında Claude dışındaki OpenRouter modellerine hiçbir ayar gitmiyordu; bazı modellerin varsayılanı `max` olduğu için "en hızlı" ayar en yavaş hâle geliyordu. Artık `none` gönderilir; model reddederse `minimal`, zorunlu araç seçimini reddederse `auto` denenir ve sonuç uygulama açık kaldıkça hatırlanır.
- Sahte sunucuyla test edildi; Muse Ember gerçek kullanımda en düşük ayarla çalıştı.

## 2. Derleme, Test ve Çalıştırma

```powershell
dotnet test "windows/src/Benson.Tests/Benson.Tests.csproj" --filter "FullyQualifiedName~TurkishSupportTests|FullyQualifiedName~SttAccuracyTests" --nologo
dotnet build "windows/src/Benson.Windows/Benson.Windows.csproj" -c Release --nologo
```

Çıktı dosyası:
```
windows/src/Benson.Windows/bin/Release/net9.0-windows10.0.19041.0/Benson.exe
```

### Önemli Ayar Notu (`%LOCALAPPDATA%\Benson\settings.json`)
- Özel fork derlemenizin orijinal `kenveroworks/benson` sürümüyle üzerine yazılmaması için **`"UpdatesAutomatically": false`** tutun.
- Çevrimdışı Türkçe için: `"SttMode": "Parakeet"`, `"ParakeetModelChoice": "TurkishStreaming"`, `"SttLanguage": "tr"`.
- Eski kurulu Benson açıksa önce kapatın, ardından yeni `Benson.exe`'yi normal kullanıcı olarak (yönetici yetkisi olmadan) çalıştırın.

## 3. Bilinen / Doğrulanmamış Noktalar
- 2026-12-23: test takımının tamamı (**482/482**) ve Windows `Release` ile Linux derlemeleri (**0 hata**) doğrulandı. Linux sürümü çalıştırılarak denenmedi.
- `Türkçe (mihu)` ile canlı sesli komut gerçek kullanımda denendi. `Türkçe (Whisper)` ve Groq/OpenAI ile canlı kullanım denenmedi.
- `SettingsWindow` içinde `SttLanguage` seçici arayüzü henüz eklenmemiştir (varsayılan `"tr"` olarak çalışır; gerekirse `settings.json` içinden değiştirilebilir).
