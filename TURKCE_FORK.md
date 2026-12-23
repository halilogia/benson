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
  - `windows/src/Benson.Core/State/AppState.cs` (`tr-*` sistem dilinde otomatik `TurkishWhisper` varsayılanı)
  - `windows/src/Benson.Windows/Audio/SherpaParakeetStt.cs` (resmî SHA-256 sabitli `sherpa-onnx-whisper-base.tar.bz2` indirme, `ModelConfig.Whisper`, `Language = "tr"`, `FeatureDim = 80`, aynı ön ekli dosya eşleştirme ve Parakeet fallback)
  - `windows/src/Benson.Windows/UI/BensonApplication.cs` (`() => _state.SttLanguage` bağlantısı)
- **Kurulum Sihirbazı (Setup) ve Ayarlar:**
  - `English (v2)` ve `Multilingual (v3)` yanında **`Türkçe (Whisper)` (~198 MB)** tek tıkla indirilebilir 3. seçenek olarak görünür.
  - Türkçe Windows kullananlarda (`tr-*`) varsayılan olarak seçili gelir ve resmî `k2-fsa/sherpa-onnx` arşivini SHA-256 doğrulamasıyla (`911b2083efd7c0dca2ac3b358b75222660dc09fb716d64fbfc417ba6c99ff3de`) `%LOCALAPPDATA%\Benson\Models\whisper-tr` klasörüne kurar.
  - `base-encoder.int8.onnx`, `base-decoder.int8.onnx`, `base-tokens.txt` dosyaları kullanılır.
- **`Türkçe (small)` seçeneği (~610 MB indirme, diskte ~375 MB):** resmî `sherpa-onnx-whisper-small` arşivi `whisper-tr-small` klasörüne kurulur (SHA-256 `486a46afbb7ba798507190ffe02fea2dd726049af212e774537efac6afb210a6`). `Türkçe (Whisper)` adı `Türkçe (base)` oldu.
  - **Ölçüm (2026-12-23, 15 cümle, Windows "Tolga" sentetik sesi, 4 iş parçacığı):** temiz seste kelime hatası base %53, small %47; medyan süre 0,5 sn ve 1,2 sn. 5 dB gürültüde ikisi de 15 cümlenin hiçbirini tam doğru çözemedi. Gerçek insan sesiyle ölçülmedi. Fark küçük olduğu için varsayılan `base` kaldı.
- **Ses modeli karşılaştırma aracı:** `python windows/scripts/stt_compare.py` 15 komutu kendi sesinle kaydeder; whisper base/small ile `seda-v0.2` ve `seda-v0.2-tiny` modellerini aynı kayıtlarda ölçer. Kayıt, model ve rapor `.local/stt-bench/` içinde kalır (git dışı).
  - Sentetik sesle ilk sonuç (2026-12-23): kelime hatası base %57, small %43, seda-tiny %22, seda-v0.2 %12. seda henüz Benson'a **bağlı değil**.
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
- `Logs\runs.csv`: aynı ölçümlerin kalıcı kaydı. **Komut metni yazılmaz.**

### F. Birim Testleri ve Proje Kuralları
- **Testler:** `windows/src/Benson.Tests/TurkishSupportTests.cs` ve `windows/src/Benson.Tests/SttAccuracyTests.cs` (`tr-TR` varsayılanı ve `TurkishWhisper` metadata kontrolleri dahil).
- **Proje kural dosyası:** `AGENTS.md` (İngilizce).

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
- Çevrimdışı Türkçe Whisper için: `"SttMode": "Parakeet"`, `"ParakeetModelChoice": "TurkishWhisper"`, `"SttLanguage": "tr"`.
- Eski kurulu Benson açıksa önce kapatın, ardından yeni `Benson.exe`'yi normal kullanıcı olarak (yönetici yetkisi olmadan) çalıştırın.

## 3. Bilinen / Doğrulanmamış Noktalar
- `TurkishSupportTests` + `SttAccuracyTests` (**80/80 test**) ve `Release` derlemesi (**0 hata**) doğrulanmıştır.
- Canlı sesli komut (yerel `whisper-tr` ONNX modeli ve Groq/OpenAI STT) ile masaüstü komut testleri kullanıcı tarafından yapılmalıdır.
- `SettingsWindow` içinde `SttLanguage` seçici arayüzü henüz eklenmemiştir (varsayılan `"tr"` olarak çalışır; gerekirse `settings.json` içinden değiştirilebilir).
