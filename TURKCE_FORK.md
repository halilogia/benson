# Benson — Türkçe Fork Değişiklikleri

Bu dosya, `kenveroworks/benson` üzerine yapılan yerel Türkçe geliştirmelerini ve Opus incelemesi sonrası uygulanan düzeltmeleri özetler.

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

### C. %100 Ücretsiz, Sınırsız, Çevrimdışı Türkçe Whisper (Sherpa-ONNX)
- **Dosyalar:**
  - `windows/src/Benson.Windows/Audio/SherpaParakeetStt.cs`
  - `windows/src/Benson.Windows/UI/BensonApplication.cs` (`() => _state.SttLanguage` bağlantısı)
- Mevcut `org.k2fsa.sherpa.onnx` bağımlılığı kullanılarak `OfflineRecognizerConfig.ModelConfig.Whisper` (`Language = "tr"`, `Task = "transcribe"`, `FeatureDim = 80`) desteği eklendi.
- **İzolasyon ve hata toleransı:**
  - Parakeet indirme/kurulu kontrolü (`CheckModelsExistOnDisk`) `whisper-tr` klasöründen tamamen ayrıldı.
  - `whisper-tr` (veya içindeki çıkarılmış tek arşiv alt klasörü) içinden aynı ön ekli `encoder`/`decoder` ve `tokens.txt` çifti eşleştirilir.
  - `SttLanguage` açıkça `"en"` seçilirse Türkçe Whisper yerine Parakeet kullanılır.
  - `"loaded"` kaydı model başarıyla oluşturulduktan sonra yazılır; bozuk/eksik Whisper dosyası yüklenemezse Parakeet kuruluysa otomatik olarak Parakeet'e dönülür.
- **Nasıl etkinleştirilir:**
  1. `k2-fsa/sherpa-onnx` releases sayfasından bir Whisper ONNX arşivi indirin (ör. `sherpa-onnx-whisper-tiny`, `sherpa-onnx-whisper-base` veya `sherpa-onnx-whisper-small`).
  2. Arşivi (veya `*encoder*.onnx`, `*decoder*.onnx`, `*tokens*.txt` dosyalarını) şu klasöre koyun:
     ```
     %LOCALAPPDATA%\Benson\models\whisper-tr
     ```
  3. Benson yeniden başlatıldığında bu klasörü otomatik algılar (`$0`, sınırsız, çevrimdışı).
  4. Klasör yoksa mevcut Parakeet v2/v3 davranışı bozulmadan devam eder.

### D. Birim Testleri
- **Dosya:** `windows/src/Benson.Tests/TurkishSupportTests.cs`
- `FoldTurkish`, geçerli/geçersiz Türkçe açma-kapatma komutları (sekme/pencere/explorer/virgüllü/bilinmeyen hedefler), `NormalizeLanguageTag`, Türkçe Whisper hallucination filtresi ve `auto` dil kodlamasını kapsar.

## 2. Derleme, Test ve Çalıştırma

```powershell
dotnet test "windows/src/Benson.Tests/Benson.Tests.csproj" --filter "FullyQualifiedName~TurkishSupportTests" --nologo
dotnet build "windows/src/Benson.Windows/Benson.Windows.csproj" -c Release --nologo
```

Çıktı dosyası:
```
windows/src/Benson.Windows/bin/Release/net9.0-windows10.0.19041.0/Benson.exe
```

- Eski kurulu Benson açıksa önce kapatın, ardından yeni `Benson.exe`'yi normal kullanıcı olarak (yönetici yetkisi olmadan) çalıştırın.
- İkisi aynı ayar klasörünü paylaşır; OpenRouter anahtarınız korunur.

## 3. Bilinen / Doğrulanmamış Noktalar
- `TurkishSupportTests` birim testleri ve `Release` derlemesi çalıştırılarak doğrulanmıştır.
- Canlı sesli komut (yerel `whisper-tr` ONNX modeli ve Groq/OpenAI STT) ile masaüstü komut testleri kullanıcı tarafından yapılmalıdır.
- `SettingsWindow` içinde `SttLanguage` seçici arayüzü henüz eklenmemiştir (varsayılan `"tr"` olarak çalışır; gerekirse ayar dosyasından `SttLanguage` değiştirilebilir).
