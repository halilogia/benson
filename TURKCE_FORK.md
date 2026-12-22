# Benson — Türkçe Fork Değişiklikleri

Bu dosya, `kenveroworks/benson` üzerine yapılan yerel Türkçe geliştirmelerini özetler.

## 1. Eklenen Özellikler

### A. Türkçe Yerel Hızlı Komutlar (`$0.000`, API çağırmaz)
- **Dosya:** `windows/src/Benson.Core/Brain/JarvisOrchestrator.cs`
- `TryExtractTurkishOpenCloseTarget` metodu eklendi.
- **Desteklenen örnek komutlar (açma):**
  - `youtube aç`, `youtubu aç`, `youtube'u aç`, `yutubu aç`
  - `chrome aç`, `tarayıcı aç`
  - `not defteri aç`, `hesap makinesi aç`, `dosya gezgini aç`, `ayarlar aç`, `görev yöneticisi aç`, `terminal aç`
  - `spotify aç`, `discord aç`, `whatsapp aç`, `github aç`, `gmail aç`, `google aç`, `chatgpt aç`
  - `"açar mısın"`, `"açsana"`, `"başlat"`, `"git"` son ekleri desteklenir.
- **Desteklenen örnek komutlar (kapatma):**
  - Yukarıdaki hedef isimlerle `kapat`, `kapa`, `çık` (ör. `youtube kapat`, `chrome'u kapat`).
- **Güvenlik ve sınırlar:**
  - `SafetyGate` risk ve gizlilik kontrolleri aynen korunur.
  - `ve`, `sonra`, `ara`, `yaz`, `gönder` içeren çok adımlı komutlar (`youtube aç ve müzik ara`) hızlı yola takılmadan LLM'e gider.
  - `bilgisayar`, `pc`, `sistem`, `windows` kapatma komutları engellenir.

### B. Türkçe Bulut Ses (STT) Desteği
- **Dosyalar:**
  - `windows/src/Benson.Core/Models/AppSettings.cs` (`SttLanguage` varsayılan `"tr"`)
  - `windows/src/Benson.Core/State/AppState.cs` (`SttLanguage` özelliği)
  - `windows/src/Benson.Core/Networking/CloudSttClient.cs` (sabit `"en"` yerine dinamik `language`; `"auto"` verilirse dil alanı gönderilmez)
  - `windows/src/Benson.Core/Audio/WakeAndSttController.cs` (3 çağrı noktasından `_appState.SttLanguage` aktarımı)
- Groq (`whisper-large-v3-turbo`) veya OpenAI (`gpt-4o-mini-transcribe`) anahtarı bağlandığında Türkçe konuşma tanınır.

### C. %100 Ücretsiz, Sınırsız, Çevrimdışı Türkçe Whisper (Sherpa-ONNX)
- **Dosya:** `windows/src/Benson.Windows/Audio/SherpaParakeetStt.cs`
- Mevcut `org.k2fsa.sherpa.onnx` bağımlılığı yeniden kullanılarak `OfflineRecognizerConfig.ModelConfig.Whisper` (`Language = "tr"`, `Task = "transcribe"`, `FeatureDim = 80`) desteği eklendi.
- **Nasıl etkinleştirilir:**
  1. `k2-fsa/sherpa-onnx` releases sayfasından bir Whisper ONNX arşivi indirin (ör. `sherpa-onnx-whisper-tiny`, `sherpa-onnx-whisper-base` veya `sherpa-onnx-whisper-small`).
  2. İçindeki `*encoder*.int8.onnx` (veya `*encoder*.onnx`), `*decoder*.int8.onnx` (veya `*decoder*.onnx`) ve `*tokens*.txt` dosyalarını şu klasöre koyun:
     ```
     %LOCALAPPDATA%\Benson\models\whisper-tr
     ```
  3. Benson yeniden başlatıldığında bu klasörü otomatik algılar ve İngilizce Parakeet yerine yerel Türkçe Whisper kullanır (bulut/API gerektirmez, `$0`, sınırsız).
  4. Klasör yoksa mevcut Parakeet v2/v3 davranışı bozulmadan devam eder.

## 2. Derleme ve Çalıştırma

```powershell
dotnet build "windows/src/Benson.Windows/Benson.Windows.csproj" -c Release --nologo
```

Çıktı dosyası:
```
windows/src/Benson.Windows/bin/Release/net9.0-windows10.0.19041.0/Benson.exe
```

- Eski kurulu Benson açıksa önce kapatın, ardından yeni `Benson.exe`'yi normal kullanıcı olarak (yönetici yetkisi olmadan) çalıştırın.
- İkisi aynı ayar klasörünü paylaşır; OpenRouter anahtarınız korunur.

## 3. Bilinen / Doğrulanmamış Noktalar
- Değişiklikler `Release` modunda **0 hata** ile derlenmiştir.
- Canlı sesli komut (yerel `whisper-tr` ONNX modeli ve Groq/OpenAI STT) ile masaüstü komut testleri kullanıcı tarafından yapılmalıdır.
- `SettingsWindow` içinde `SttLanguage` seçici arayüzü henüz eklenmemiştir (varsayılan `"tr"` olarak çalışır; gerekirse ayar dosyasından `SttLanguage` değiştirilebilir).
