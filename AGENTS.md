# Project Rules — Benson (Turkish Fork)

These rules apply to agents and contributors working in this fork (`halilogia/benson`, forked from `kenveroworks/benson`).

## 1. Documentation Always Stays in Sync
- Whenever you add, change, or remove a feature, setting, model download, fast-path command, or build step, update `TURKCE_FORK.md` (and this `AGENTS.md` if workflow rules change) **in the same commit**.
- Never claim live audio/GUI behavior was verified unless it was actually run on a live session. Clearly separate build/unit-test results from manual checks.

## 2. Turkish Localization & Safety Standards
- **Case folding:** Always use `VoiceCommandParsers.FoldTurkish(...)` for Turkish/mixed-case comparisons. Do not rely on `ToLowerInvariant()` (breaks `İ` with a combining dot) or `tr-TR` culture casing (corrupts `GITHUB` → `gıthub`).
- **Word-boundary checks:** Multi-step and action guards must match whole tokens, not substrings (prevents `"ara"` matching `"araba"`/`"araç"` or `"yaz"` matching `"yazıcı"`).
- **Safe close fast-path:**
  - Never close an entire desktop app when the user asks to close a tab or window (e.g., `"chrome sekmesini kapat"` must not fall into `close_app`).
  - Keep close fast-path restricted to explicit allowlisted targets; never bypass `SafetyGate` or protected-app checks (`explorer`, `windows`, `pc`, `sistem`, `bilgisayar`).
- **Cloud STT (`CloudSttClient.cs`):**
  - Normalize language tags with `CloudSttClient.NormalizeLanguageTag(...)` (`"auto"` omits the `language` field).
  - Store `SilenceHallucinations` entries in `FoldTurkish` form (`ı` → `i`, preserving `ş/ç/ğ/ö/ü`).
  - Keep Turkish default `promptHint` when normalized language is `"tr"`.

- **Turkish local phrases (`TurkishCommands.cs`):** match whole phrases only and map media phrases onto the existing English command, so both languages share one execution path. Do not grow a personal alias list; unrecognized input goes to the model.
- **Run history:** every command goes through `AppState.RecordRun`. `runs.csv` must never contain command text.
- **Batches across a page load:** after `open_url`/`open_app` the next step must see the new screen (`ReadOpenedScreenAsync`), so the safety gate judges the new page and old coordinates are refused. `routes.json` holds command text and stays local; learn only through `LearnedRoutes.LearnableAddress`.

## 3. Local Offline Turkish Whisper (`Sherpa-ONNX`)
- `TurkishStreaming` (mihu `turkish-stt-66m-v2`) is the default Turkish model. It is a streaming transducer: decode it through `StreamingSpeechDecoder`, never `OfflineRecognizer`. Its license requires the visible "Powered by mihu" credit; never commit or redistribute the weights.
- Earlybird is English-only and must not run with `TurkishStreaming`: live listening goes through `ILiveSpeechEngine` (`TurkishLiveSpeechEngine`). If the Turkish model is missing, voice stays off instead of falling back to English. With `TurkishWhisper`, live text still must never decide a command (`LiveTextIsTriggerOnly`).
- Turkish control words (confirm, cancel, stop, sleep) live only in `TurkishSpeech.cs`. Keep that set small; commands do not belong there.
- Keep `ParakeetModelChoice.TurkishWhisper` isolated from `EnglishV2`/`MultilingualV3` install checks.
- Pin the exact official SHA-256 checksum for any archive added to `SherpaParakeetStt.cs`.
- Match `encoder`, `decoder`, and `tokens` files by shared prefix (do not blindly pair unrelated files with `FirstOrDefault()`).
- Log `"loaded"` only **after** `new OfflineRecognizer(...)` succeeds, and fall back gracefully to installed Parakeet models if Whisper loading fails.
- Remind users of custom builds to keep `"UpdatesAutomatically": false` in `%LOCALAPPDATA%\Benson\settings.json` so upstream releases do not overwrite this fork.

## 4. Build, Test, and Verification
- Run targeted unit tests before committing:
  ```powershell
  dotnet test "windows/src/Benson.Tests/Benson.Tests.csproj" --filter "FullyQualifiedName~TurkishSupportTests|FullyQualifiedName~SttAccuracyTests" --nologo
  ```
- Build the Windows Release binary:
  ```powershell
  dotnet build "windows/src/Benson.Windows/Benson.Windows.csproj" -c Release --nologo
  ```
- Add or update NUnit tests in `windows/src/Benson.Tests/TurkishSupportTests.cs` for every parser, casing, safety, or STT change.

## 5. Git & Hygiene
- Project memory lives in `.agents/memory/` (read `MEMORY.md` at session start). It is git-ignored because this fork is public; never commit it.
- Keep changes minimal and scoped to the task; preserve upstream English behavior and existing tests.
- Clean up temporary downloaded archives after extraction; never commit model weights, secrets, API keys, or `%LOCALAPPDATA%` user settings.
- Write clear commit messages with no AI signatures.
- Push to `origin` (`halilogia/benson`) only when explicitly requested by the user.
