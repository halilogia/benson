using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Benson.Core.Abstractions;
using Benson.Core.Audio;
using Benson.Core.Models;
using Benson.Core.Networking;
using SherpaOnnx;

namespace Benson.Windows.Audio;

/// <summary>
/// Offline Sherpa-ONNX Parakeet TDT 0.6B v3 (int8) speech-to-text engine:
/// - Deduplicated lazy load so concurrent warm-loads and transcriptions share one model allocation.
/// - Deferred unload while <c>_activeTranscriptions &gt; 0</c> so inference never tears down mid-decode.
/// - 99.5th-percentile AGC + soft clipping, minimum padding (18,400 samples), 1,600 trailing silence, and 240,000-sample cap.
/// - Explicit download via <see cref="DownloadModelAsync"/> (never downloads silently).
/// </summary>
public sealed class SherpaParakeetStt : IParakeetStt
{
    // Pinned lowercase hex SHA-256 of k2-fsa/sherpa-onnx asr-models int8 archives (v2 English-only and v3 multilingual).
    private const bool RequireVerifiedSha256 = true;
    public const string ExpectedV2ArchiveSha256 = "6fc4426b54aa549a0019b8a75b8dea59164e71790a37ac56a045ad57f915f714";
    public const string ExpectedArchiveSha256 = "a2bc508667e1016024d4a335627c1f3d866a0b9e70a2279fed299b18e756e3d1";
    public const string ExpectedTurkishWhisperArchiveSha256 = "911b2083efd7c0dca2ac3b358b75222660dc09fb716d64fbfc417ba6c99ff3de";


    // mihu turkish-stt-66m-v2 ships as separate files at a pinned revision, each with its own SHA-256.
    private const string TurkishStreamingBaseUrl = "https://huggingface.co/mihuai/turkish-stt-66m-v2/resolve/e93f4b6269d2b13329e0c031c9fdb6d1f2b29e7a/";
    private static readonly (string File, string Sha256)[] TurkishStreamingFiles =
    [
        ("encoder.int8.onnx", "bb045300f990cd17216f21213069e40e494d9f997b39276efdc74df5a0c25ea5"),
        ("decoder.int8.onnx", "9aabfabc289ce9ae738c1a0d77b7105d26678e75651bf9b696f52d6eb2e33a51"),
        ("joiner.int8.onnx", "ce373faa5d418a66f853406282a247c352e03f00c4d24a8a60bc73e310066757"),
        ("tokens.txt", "fc8914b269d37890a06052c7e63cb096e80edf66e63eb73d3409b05e13267f75"),
        ("LICENSE", "551e083575847adf8be6217ead3f305b7433f0f4c0360c972d66294312659a0e")
    ];

    private const string V2ArchiveUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8.tar.bz2";
    private const string V2ExpectedArchiveDir = "sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8";
    private const string ArchiveUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2";
    private const string ExpectedArchiveDir = "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8";
    private const string TurkishWhisperArchiveUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-whisper-base.tar.bz2";
    private const string TurkishWhisperExpectedArchiveDir = "sherpa-onnx-whisper-base";

    private readonly record struct ModelSpec(
        ParakeetModelChoice Choice,
        string Url,
        string ExpectedDir,
        string ExpectedSha256,
        int FeatureDim,
        string ShortName,
        string SizeLabel);

    private static ModelSpec GetSpec(ParakeetModelChoice choice) => choice switch
    {
        ParakeetModelChoice.EnglishV2 => new(
            ParakeetModelChoice.EnglishV2, V2ArchiveUrl, V2ExpectedArchiveDir, ExpectedV2ArchiveSha256, 128, "Parakeet v2", "~460 MB"),
        ParakeetModelChoice.TurkishWhisper => new(
            ParakeetModelChoice.TurkishWhisper, TurkishWhisperArchiveUrl, TurkishWhisperExpectedArchiveDir, ExpectedTurkishWhisperArchiveSha256, 80, "Whisper TR", "~198 MB"),
        ParakeetModelChoice.TurkishStreaming => new(
            ParakeetModelChoice.TurkishStreaming, TurkishStreamingBaseUrl, string.Empty, string.Empty, 80, "mihu TR", "~68 MB"),
        _ => new(
            ParakeetModelChoice.MultilingualV3, ArchiveUrl, ExpectedArchiveDir, ExpectedArchiveSha256, 128, "Parakeet v3", "~640 MB")
    };
    private const long MaxArchiveBytes = 1_610_612_736L; // 1.5 GiB
    private const int MaxRedirects = 5;
    private const int MaxTarOutputBytes = 2 * 1024 * 1024; // 2 MiB
    private const int MinInputSamples = 3_200;
    private const int MinPaddedSamples = 18_400;
    private const int TrailingSilenceSamples = 1_600;
    private const int MaxSamples = 240_000;

    private static readonly TimeSpan TarListTimeout = TimeSpan.FromMinutes(10); // bzip2 must be fully decoded just to list; Parakeet v3 is ~640 MB
    private static readonly TimeSpan TarExtractTimeout = TimeSpan.FromMinutes(10);

    private static readonly HashSet<string> AllowedDownloadHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "huggingface.co"
    };

    private static string[] RequiredFilesFor(ParakeetModelChoice choice) => BensonPaths.RequiredFilesFor(choice);

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _downloadGate = new(1, 1);
    private readonly Action<string>? _log;
    private readonly Func<string>? _preferredLanguage;
    private readonly Func<string>? _wakeWord;

    private ParakeetModelChoice _activeChoice = ParakeetModelChoice.EnglishV2;
    private ParakeetModelChoice? _loadedChoice;
    private ParakeetModelChoice? _activeLoadChoice;
    private LocalSpeechDecoder? _recognizer;
    private Task<LocalSpeechDecoder?>? _activeLoadTask;
    private ulong _loadGeneration;
    private int _activeTranscriptions;
    private bool _pendingUnload;
    private readonly Dictionary<ParakeetModelChoice, bool> _downloadedCache = [];
    private string? _lastLoggedError;
    private bool _disposed;

    public SherpaParakeetStt(Action<string>? log = null, Func<string>? preferredLanguage = null, Func<string>? wakeWord = null)
    {
        _log = log;
        _preferredLanguage = preferredLanguage;
        _wakeWord = wakeWord;
    }

    public ParakeetModelChoice ActiveModelChoice
    {
        get { lock (_stateLock) return _activeChoice; }
    }

    public void SetActiveModelChoice(ParakeetModelChoice choice)
    {
        LocalSpeechDecoder? toDispose = null;
        lock (_stateLock)
        {
            if (_disposed || _activeChoice == choice) return;
            _activeChoice = choice;
            _downloadedCache.Remove(choice);
            if (_activeLoadChoice != choice)
            {
                _loadGeneration++;
                _activeLoadTask = null;
                _activeLoadChoice = null;
            }
            if (_recognizer is not null && _loadedChoice != choice)
            {
                if (_activeTranscriptions > 0)
                {
                    _pendingUnload = true;
                }
                else
                {
                    _pendingUnload = false;
                    toDispose = _recognizer;
                    _recognizer = null;
                    _loadedChoice = null;
                }
            }
        }
        if (toDispose is not null)
        {
            try { toDispose.Dispose(); } catch { }
        }
    }

    public bool IsModelChoiceDownloaded(ParakeetModelChoice choice)
    {
        lock (_stateLock)
        {
            if (_downloadedCache.TryGetValue(choice, out bool cached)) return cached;
        }
        bool exists = CheckModelsExistOnDisk(choice);
        lock (_stateLock)
        {
            _downloadedCache[choice] = exists;
        }
        return exists;
    }

    public bool IsModelDownloaded =>
        IsLocalTurkishWhisperEnabledAndInstalled() || IsModelChoiceDownloaded(ActiveModelChoice);

    public bool IsLoadedInRam
    {
        get
        {
            lock (_stateLock) return _recognizer is not null && _loadedChoice == _activeChoice && !_pendingUnload && !_disposed;
        }
    }

    public async Task<bool> WarmLoadIfInstalledAsync(CancellationToken ct = default)
    {
        if (!IsModelDownloaded) return false;
        var rec = await EnsureLoadedAsync(ct).ConfigureAwait(false);
        return rec is not null;
    }

    public async Task<bool> DownloadModelAsync(IProgress<string>? status = null, CancellationToken ct = default)
    {
        try
        {
            await _downloadGate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            status?.Report("Parakeet download cancelled.");
            return false;
        }

        ModelSpec spec = GetSpec(ActiveModelChoice);
        string expectedDirSlash = spec.ExpectedDir + "/";
        string modelsDir = BensonPaths.ModelsDirectory;
        string tempArchive = Path.Combine(modelsDir, $"parakeet-tdt-{Guid.NewGuid():N}.tar.bz2.tmp");
        string stagingDir = Path.Combine(modelsDir, $".staging-{Guid.NewGuid():N}");
        try
        {
            if (_disposed) return false;
            if (CheckModelsExistOnDisk(spec.Choice))
            {
                lock (_stateLock) _downloadedCache[spec.Choice] = true;
                status?.Report($"{spec.ShortName} already installed.");
                return true;
            }

            if (spec.Choice == ParakeetModelChoice.TurkishStreaming)
                return await DownloadTurkishStreamingAsync(spec, stagingDir, status, ct).ConfigureAwait(false);

            string tarExe = ResolveSystemTar();
            if (string.IsNullOrEmpty(tarExe) || !File.Exists(tarExe))
            {
                status?.Report(OperatingSystem.IsWindows()
                    ? "Windows tar.exe was not found in the system directory."
                    : "tar was not found in /usr/bin or /bin.");
                return false;
            }

            Directory.CreateDirectory(modelsDir);
            status?.Report($"Downloading {spec.ShortName} int8 ({spec.SizeLabel})...");

            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(20) };
            using var resp = await GetWithAllowlistedRedirectsAsync(http, spec.Url, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            long? totalBytes = resp.Content.Headers.ContentLength;
            if (totalBytes is > MaxArchiveBytes)
            {
                status?.Report("Parakeet archive exceeds the 1.5 GB size limit.");
                return false;
            }

            long downloaded = 0;
            long lastReportTick = Environment.TickCount64;
            byte[] buffer = new byte[131_072];
            string computedSha256;

            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var dst = new FileStream(tempArchive, FileMode.Create, FileAccess.Write, FileShare.None, 131_072, useAsync: true))
                {
                    int read;
                    while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        downloaded += read;
                        if (downloaded > MaxArchiveBytes)
                        {
                            status?.Report("Parakeet download exceeded the 1.5 GB size limit.");
                            return false;
                        }
                        hasher.AppendData(buffer, 0, read);
                        await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);

                        long now = Environment.TickCount64;
                        if (now - lastReportTick >= 350)
                        {
                            lastReportTick = now;
                            double mb = downloaded / (1024.0 * 1024.0);
                            if (totalBytes is > 0)
                            {
                                double totalMb = totalBytes.Value / (1024.0 * 1024.0);
                                int pct = (int)Math.Clamp((downloaded * 100.0) / totalBytes.Value, 0, 100);
                                status?.Report(string.Format(CultureInfo.InvariantCulture, "Downloading Parakeet... {0}% ({1:F0}/{2:F0} MB)", pct, mb, totalMb));
                            }
                            else
                            {
                                status?.Report(string.Format(CultureInfo.InvariantCulture, "Downloading Parakeet... {0:F0} MB", mb));
                            }
                        }
                    }
                }
                computedSha256 = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            }

            if (downloaded == 0)
            {
                status?.Report("Parakeet download was empty.");
                return false;
            }

            string expectedSha256 = spec.ExpectedSha256.Trim();
            if (expectedSha256.Length > 0)
            {
                if (!string.Equals(computedSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    status?.Report($"Parakeet archive SHA-256 mismatch (got {computedSha256}).");
                    return false;
                }
            }
#pragma warning disable CS0162
            else if (RequireVerifiedSha256)
            {
                status?.Report($"Parakeet archive SHA-256 is not pinned (got {computedSha256}); refusing unverified download.");
                return false;
            }
            else
            {
                Trace.TraceWarning($"SherpaParakeetStt: ExpectedArchiveSha256 is empty; skipping SHA-256 verification for downloaded archive (SHA-256: {computedSha256}).");
                status?.Report($"Warning: Parakeet SHA-256 verification skipped (unpinned; got {computedSha256}).");
            }
#pragma warning restore CS0162

            status?.Report("Verifying Parakeet archive contents...");
            var listResult = await RunProcessCappedAsync(
                tarExe,
                ["-tvjf", tempArchive],
                TarListTimeout,
                MaxTarOutputBytes,
                ct).ConfigureAwait(false);

            if (!listResult.Started)
            {
                status?.Report("Failed to launch tar.exe to inspect Parakeet archive.");
                return false;
            }
            if (listResult.TimedOut)
            {
                status?.Report("Timed out inspecting Parakeet archive.");
                return false;
            }
            if (listResult.OutputTruncated)
            {
                status?.Report("Parakeet archive listing exceeded the 2 MB safety limit.");
                return false;
            }
            if (listResult.ExitCode != 0)
            {
                status?.Report($"Parakeet archive inspection failed (exit {listResult.ExitCode}): {listResult.Stderr.Trim()}");
                return false;
            }
            string[] requiredFiles = RequiredFilesFor(spec.Choice);
            if (!ValidateTarListing(listResult.Stdout, spec.ExpectedDir, requiredFiles, out string validationError))
            {
                status?.Report($"Parakeet archive rejected: {validationError}");
                return false;
            }

            status?.Report($"Extracting {spec.ShortName} model files...");
            Directory.CreateDirectory(stagingDir);
            var extractArgs = new List<string> { "--no-same-owner", "--no-same-permissions", "-xjf", tempArchive, "-C", stagingDir };
            foreach (string req in requiredFiles)
            {
                extractArgs.Add(expectedDirSlash + req);
            }
            var extractResult = await RunProcessCappedAsync(
                tarExe,
                extractArgs,
                TarExtractTimeout,
                MaxTarOutputBytes,
                ct).ConfigureAwait(false);

            if (!extractResult.Started)
            {
                status?.Report("Failed to launch tar.exe to extract Parakeet archive.");
                return false;
            }
            if (extractResult.TimedOut)
            {
                status?.Report("Timed out extracting Parakeet archive.");
                return false;
            }
            if (extractResult.OutputTruncated)
            {
                status?.Report("Parakeet extraction output exceeded the 2 MB safety limit.");
                return false;
            }
            if (extractResult.ExitCode != 0)
            {
                status?.Report($"Parakeet extraction failed (exit {extractResult.ExitCode}): {extractResult.Stderr.Trim()}");
                return false;
            }

            string stagedModelDir = Path.Combine(stagingDir, spec.ExpectedDir);
            if (!Directory.Exists(stagedModelDir) ||
                (File.GetAttributes(stagedModelDir) & FileAttributes.ReparsePoint) != 0)
            {
                status?.Report("Parakeet archive did not extract the expected model directory.");
                return false;
            }

            foreach (string file in requiredFiles)
            {
                var fi = new FileInfo(Path.Combine(stagedModelDir, file));
                if (!fi.Exists || fi.Length == 0 || (fi.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    status?.Report($"Parakeet extracted file missing or invalid: {file}");
                    return false;
                }
            }

            string targetDir = BensonPaths.ParakeetModelDirectoryFor(spec.Choice);
            string? backupDir = null;
            if (Directory.Exists(targetDir))
            {
                backupDir = Path.Combine(modelsDir, $".backup-{Guid.NewGuid():N}");
                Directory.Move(targetDir, backupDir);
            }
            try
            {
                Directory.Move(stagedModelDir, targetDir);
            }
            catch
            {
                if (backupDir is not null && Directory.Exists(backupDir) && !Directory.Exists(targetDir))
                {
                    try { Directory.Move(backupDir, targetDir); } catch { }
                }
                throw;
            }
            finally
            {
                if (backupDir is not null && Directory.Exists(backupDir))
                {
                    try { Directory.Delete(backupDir, recursive: true); } catch { }
                }
            }

            bool ok = CheckModelsExistOnDisk(spec.Choice);
            lock (_stateLock) _downloadedCache[spec.Choice] = ok;
            status?.Report(ok
                ? $"{spec.ShortName} ready (SHA-256: {computedSha256})."
                : $"{spec.ShortName} extracted files failed verification.");
            return ok;
        }
        catch (OperationCanceledException)
        {
            status?.Report($"{spec.ShortName} download cancelled.");
            return false;
        }
        catch (Exception ex)
        {
            bool exists = CheckModelsExistOnDisk(spec.Choice);
            lock (_stateLock) _downloadedCache[spec.Choice] = exists;
            status?.Report($"{spec.ShortName} download failed: {ex.Message}");
            return false;
        }
        finally
        {
            try { if (File.Exists(tempArchive)) File.Delete(tempArchive); } catch { }
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { }
            try { _downloadGate.Release(); } catch (ObjectDisposedException) { }
        }
    }

    /// <summary>Fetches every file into staging, checks each hash, then moves the folder into place in one step.</summary>
    private async Task<bool> DownloadTurkishStreamingAsync(ModelSpec spec, string stagingDir, IProgress<string>? status, CancellationToken ct)
    {
        Directory.CreateDirectory(stagingDir);
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(20) };
        byte[] buffer = new byte[131_072];
        long total = 0;
        long lastReportTick = 0;
        foreach (var (file, sha256) in TurkishStreamingFiles)
        {
            using var resp = await GetWithAllowlistedRedirectsAsync(http, spec.Url + file, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(Path.Combine(stagingDir, file), FileMode.CreateNew, FileAccess.Write, FileShare.None, 131_072, useAsync: true))
            {
                int read;
                while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxArchiveBytes)
                    {
                        status?.Report($"{spec.ShortName} download exceeded the 1.5 GB size limit.");
                        return false;
                    }
                    hasher.AppendData(buffer, 0, read);
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    if (Environment.TickCount64 - lastReportTick >= 350)
                    {
                        lastReportTick = Environment.TickCount64;
                        status?.Report(string.Format(CultureInfo.InvariantCulture, "Downloading {0}... {1:F0} MB ({2})", spec.ShortName, total / 1048576.0, spec.SizeLabel));
                    }
                }
            }
            string actual = Convert.ToHexString(hasher.GetHashAndReset());
            if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
            {
                status?.Report($"{spec.ShortName} SHA-256 mismatch: {file}");
                return false;
            }
        }

        string targetDir = BensonPaths.ParakeetModelDirectoryFor(spec.Choice);
        // Only reached when the installed copy is missing or incomplete.
        if (Directory.Exists(targetDir)) Directory.Delete(targetDir, recursive: true);
        Directory.Move(stagingDir, targetDir);
        bool ok = CheckModelsExistOnDisk(spec.Choice);
        lock (_stateLock) _downloadedCache[spec.Choice] = ok;
        status?.Report(ok ? $"{spec.ShortName} ready." : $"{spec.ShortName} files failed verification.");
        return ok;
    }

    private readonly record struct ProcessRunResult(
        bool Started,
        int ExitCode,
        string Stdout,
        string Stderr,
        bool TimedOut,
        bool OutputTruncated);

    private static bool IsAllowedDownloadUri(Uri uri) =>
        uri.IsAbsoluteUri &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        uri.IsDefaultPort &&
        // Hugging Face serves large files from regional hosts such as us.aws.cdn.hf.co.
        (AllowedDownloadHosts.Contains(uri.Host) || uri.Host.EndsWith(".cdn.hf.co", StringComparison.OrdinalIgnoreCase));

    private static async Task<HttpResponseMessage> GetWithAllowlistedRedirectsAsync(
        HttpClient http,
        string initialUrl,
        CancellationToken ct)
    {
        if (!Uri.TryCreate(initialUrl, UriKind.Absolute, out var currentUri) || !IsAllowedDownloadUri(currentUri))
        {
            throw new InvalidOperationException("Download URL is not permitted.");
        }

        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, currentUri);
            var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308)
            {
                var location = resp.Headers.Location;
                resp.Dispose();
                if (location is null)
                {
                    throw new InvalidOperationException("Redirect response missing Location header.");
                }
                if (hop == MaxRedirects)
                {
                    throw new InvalidOperationException("Too many HTTP redirects while downloading model.");
                }
                var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                if (!IsAllowedDownloadUri(nextUri))
                {
                    throw new InvalidOperationException($"Blocked redirect to disallowed host: {nextUri.Host}");
                }
                currentUri = nextUri;
                continue;
            }
            return resp;
        }

        throw new InvalidOperationException("Too many HTTP redirects while downloading model.");
    }

    // Only the OS copy of tar is used, never one found on PATH. The Linux app shares this file.
    private static string ResolveSystemTar()
    {
        if (OperatingSystem.IsWindows())
        {
            string systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            return string.IsNullOrEmpty(systemDir) ? string.Empty : Path.Combine(systemDir, "tar.exe");
        }
        foreach (string candidate in new[] { "/usr/bin/tar", "/bin/tar" })
        {
            if (File.Exists(candidate)) return candidate;
        }
        return string.Empty;
    }

    private static async Task<ProcessRunResult> RunProcessCappedAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        int maxOutputBytes,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            return new ProcessRunResult(false, -1, string.Empty, string.Empty, false, false);
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(timeout);

        Task<(string Text, bool Truncated)> stdoutTask = ReadStreamCappedAsync(proc.StandardOutput.BaseStream, maxOutputBytes, proc, linkedCts.Token);
        Task<(string Text, bool Truncated)> stderrTask = ReadStreamCappedAsync(proc.StandardError.BaseStream, maxOutputBytes, proc, linkedCts.Token);

        bool timedOut = false;
        try
        {
            await proc.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw;
            timedOut = true;
        }

        string stdout = string.Empty;
        string stderr = string.Empty;
        bool outTrunc = false;
        bool errTrunc = false;
        try
        {
            await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            (stdout, outTrunc) = stdoutTask.Result;
            (stderr, errTrunc) = stderrTask.Result;
        }
        catch
        {
            if (stdoutTask.IsCompletedSuccessfully) (stdout, outTrunc) = stdoutTask.Result;
            if (stderrTask.IsCompletedSuccessfully) (stderr, errTrunc) = stderrTask.Result;
        }

        int exitCode = -1;
        try { if (proc.HasExited) exitCode = proc.ExitCode; } catch { }
        return new ProcessRunResult(true, exitCode, stdout, stderr, timedOut, outTrunc || errTrunc);
    }

    private static async Task<(string Text, bool Truncated)> ReadStreamCappedAsync(
        Stream stream,
        int maxBytes,
        Process proc,
        CancellationToken ct)
    {
        using var ms = new MemoryStream();
        byte[] buf = new byte[16_384];
        bool truncated = false;
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + read > maxBytes)
                {
                    int remaining = maxBytes - (int)ms.Length;
                    if (remaining > 0) ms.Write(buf, 0, remaining);
                    truncated = true;
                    try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                    break;
                }
                ms.Write(buf, 0, read);
            }
        }
        catch
        {
        }
        return (Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length), truncated);
    }

    private static bool ValidateTarListing(string listing, string expectedArchiveDir, string[] requiredFiles, out string error)
    {
        string expectedArchiveDirSlash = expectedArchiveDir + "/";
        var seenFiles = new HashSet<string>(StringComparer.Ordinal);
        bool sawAnyEntry = false;

        using var reader = new StringReader(listing);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) continue;
            sawAnyEntry = true;

            char modeChar = rawLine[0];
            if (modeChar is 'l' or 'h')
            {
                error = $"disallowed link entry ({modeChar})";
                return false;
            }
            if (modeChar is not ('-' or 'd'))
            {
                error = $"disallowed entry type '{modeChar}'";
                return false;
            }

            if (!TryExtractTarEntryPath(rawLine, out string entryPath))
            {
                error = "unrecognized tar listing entry";
                return false;
            }

            if (entryPath.StartsWith("./", StringComparison.Ordinal))
                entryPath = entryPath[2..];

            if (entryPath.Length == 0 ||
                entryPath.StartsWith('/') ||
                entryPath.StartsWith('\\') ||
                entryPath.Contains("..", StringComparison.Ordinal) ||
                entryPath.Contains(':') ||
                entryPath.Contains('\\') ||
                entryPath.Contains('\0'))
            {
                error = $"unsafe entry path '{entryPath}'";
                return false;
            }

            if (modeChar == 'd')
            {
                if (!string.Equals(entryPath, expectedArchiveDirSlash, StringComparison.Ordinal) &&
                    !string.Equals(entryPath, expectedArchiveDir, StringComparison.Ordinal) &&
                    !entryPath.StartsWith(expectedArchiveDirSlash, StringComparison.Ordinal))
                {
                    error = $"unexpected directory '{entryPath}'";
                    return false;
                }
                continue;
            }

            if (!entryPath.StartsWith(expectedArchiveDirSlash, StringComparison.Ordinal))
            {
                error = $"unexpected file path '{entryPath}'";
                return false;
            }

            string fileName = entryPath[expectedArchiveDirSlash.Length..];
            if (requiredFiles.Contains(fileName, StringComparer.Ordinal))
            {
                seenFiles.Add(fileName);
            }
        }

        if (!sawAnyEntry || seenFiles.Count != requiredFiles.Length)
        {
            error = "missing one or more required model files";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryExtractTarEntryPath(string line, out string entryPath)
    {
        entryPath = string.Empty;
        var spans = new List<(int Start, int Length)>(10);
        int i = 0;
        int len = line.Length;
        while (i < len && spans.Count < 10)
        {
            while (i < len && (line[i] == ' ' || line[i] == '\t')) i++;
            if (i >= len) break;
            int start = i;
            while (i < len && line[i] != ' ' && line[i] != '\t') i++;
            spans.Add((start, i - start));
        }

        if (spans.Count >= 6)
        {
            string tok1 = line.Substring(spans[1].Start, spans[1].Length);
            string tok2 = line.Substring(spans[2].Start, spans[2].Length);
            if (tok1.Contains('/') && long.TryParse(tok2, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                entryPath = line[spans[5].Start..];
                return entryPath.Length > 0;
            }
        }

        if (spans.Count >= 9)
        {
            string tok1 = line.Substring(spans[1].Start, spans[1].Length);
            string tok4 = line.Substring(spans[4].Start, spans[4].Length);
            if (long.TryParse(tok1, NumberStyles.None, CultureInfo.InvariantCulture, out _) &&
                long.TryParse(tok4, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                entryPath = line[spans[8].Start..];
                return entryPath.Length > 0;
            }
        }

        return false;
    }

    public Task UnloadFromMemoryAsync()
    {
        LocalSpeechDecoder? toDispose = null;
        lock (_stateLock)
        {
            _loadGeneration++;
            _activeLoadTask = null;
            _activeLoadChoice = null;
            if (_activeTranscriptions > 0)
            {
                _pendingUnload = true;
                return Task.CompletedTask;
            }
            _pendingUnload = false;
            toDispose = _recognizer;
            _recognizer = null;
            _loadedChoice = null;
        }

        if (toDispose is not null)
        {
            try { toDispose.Dispose(); } catch { }
        }
        return Task.CompletedTask;
    }

    public void RemoveDownloadedModel()
    {
        ParakeetModelChoice choice = ActiveModelChoice;
        _ = UnloadFromMemoryAsync();
        try
        {
            string dir = BensonPaths.ParakeetModelDirectoryFor(choice);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
        }
        lock (_stateLock)
        {
            _downloadedCache[choice] = CheckModelsExistOnDisk(choice);
        }
    }

    public async Task<string> TranscribePcm16Async(short[] pcm16k, string wakeWord = "benson", CancellationToken ct = default)
    {
        if (pcm16k is null || pcm16k.Length < MinInputSamples || !IsModelDownloaded)
        {
            return string.Empty;
        }

        var recognizer = await AcquireForTranscriptionAsync(ct).ConfigureAwait(false);
        if (recognizer is null)
        {
            return string.Empty;
        }

        try
        {
            float[] prepared = PrepareAudioForParakeet(pcm16k);
            if (prepared.Length == 0) return string.Empty;

            string raw = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                return recognizer.Decode(prepared);
            }, ct).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(raw))
            {
                lock (_stateLock) _lastLoggedError = null;
            }
            return CloudSttClient.CleanCloudTranscript(raw, wakeWord);
        }
        catch (OperationCanceledException)
        {
            return string.Empty;
        }
        catch (Exception ex)
        {
            LogErrorOnce("Parakeet decode failed (falling back)", ex);
            return string.Empty;
        }
        finally
        {
            ReleaseAfterTranscription();
        }
    }

    private async Task<LocalSpeechDecoder?> AcquireForTranscriptionAsync(CancellationToken ct)
    {
        while (true)
        {
            lock (_stateLock)
            {
                if (_disposed) return null;
                if (_recognizer is not null && _loadedChoice == _activeChoice)
                {
                    _pendingUnload = false;
                    _activeTranscriptions++;
                    return _recognizer;
                }
            }

            var loaded = await EnsureLoadedAsync(ct).ConfigureAwait(false);
            if (loaded is null) return null;
        }
    }

    private void ReleaseAfterTranscription()
    {
        LocalSpeechDecoder? toDispose = null;
        lock (_stateLock)
        {
            _activeTranscriptions = Math.Max(0, _activeTranscriptions - 1);
            if ((_pendingUnload || _disposed) && _activeTranscriptions == 0)
            {
                _pendingUnload = false;
                toDispose = _recognizer;
                _recognizer = null;
                _loadedChoice = null;
            }
        }
        if (toDispose is not null)
        {
            try { toDispose.Dispose(); } catch { }
        }
    }

    private async Task<LocalSpeechDecoder?> EnsureLoadedAsync(CancellationToken ct)
    {
        LocalSpeechDecoder? toDispose = null;
        Task<LocalSpeechDecoder?>? loadTask = null;
        while (loadTask is null)
        {
            lock (_stateLock)
            {
                if (_disposed) return null;
                ModelSpec spec = GetSpec(_activeChoice);
                _pendingUnload = false;
                if (_recognizer is not null && _loadedChoice == spec.Choice) return _recognizer;
                if (_recognizer is not null && _loadedChoice != spec.Choice)
                {
                    if (_activeTranscriptions > 0)
                    {
                        _pendingUnload = true;
                    }
                    else
                    {
                        toDispose = _recognizer;
                        _recognizer = null;
                        _loadedChoice = null;
                    }
                }
                if (_recognizer is null)
                {
                    if (_activeLoadTask is not null && _activeLoadChoice == spec.Choice)
                    {
                        loadTask = _activeLoadTask;
                    }
                    else
                    {
                        _loadGeneration++;
                        ulong gen = _loadGeneration;
                        _activeLoadChoice = spec.Choice;
                        loadTask = Task.Run(() => CreateRecognizer(gen, spec));
                        _activeLoadTask = loadTask;
                    }
                }
            }
            if (loadTask is null)
                await Task.Delay(25, ct).ConfigureAwait(false);
        }
        if (toDispose is not null)
        {
            try { toDispose.Dispose(); } catch { }
        }

        try
        {
            return await loadTask.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private LocalSpeechDecoder? CreateRecognizer(ulong expectedGeneration, ModelSpec spec)
    {
        LocalSpeechDecoder? created = null;
        try
        {
            bool whisperEnabledAndInstalled = IsLocalTurkishWhisperEnabledAndInstalled();
            string dir = BensonPaths.ParakeetModelDirectoryFor(spec.Choice);
            // A Whisper folder holds no transducer files, so it can never serve as the Parakeet fallback.
            bool parakeetInstalled = spec.Choice != ParakeetModelChoice.TurkishWhisper && CheckModelsExistOnDisk(spec.Choice);
            if (!whisperEnabledAndInstalled && !parakeetInstalled)
            {
                lock (_stateLock)
                {
                    _downloadedCache[spec.Choice] = false;
                    if (_loadGeneration == expectedGeneration)
                    {
                        _activeLoadTask = null;
                        _activeLoadChoice = null;
                    }
                }
                return null;
            }

            if (whisperEnabledAndInstalled && TryResolveLocalTurkishWhisper(out var wEncoder, out var wDecoder, out var wTokens))
            {
                try
                {
                    var wCfg = new OfflineRecognizerConfig();
                    wCfg.FeatConfig.SampleRate = 16000;
                    wCfg.FeatConfig.FeatureDim = 80;
                    wCfg.ModelConfig.Whisper.Encoder = wEncoder;
                    wCfg.ModelConfig.Whisper.Decoder = wDecoder;
                    wCfg.ModelConfig.Whisper.Language = "tr";
                    wCfg.ModelConfig.Whisper.Task = "transcribe";
                    wCfg.ModelConfig.Tokens = wTokens;
                    wCfg.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
                    wCfg.ModelConfig.Provider = "cpu";
                    wCfg.ModelConfig.Debug = 0;
                    wCfg.DecodingMethod = "greedy_search";
                    created = new OfflineSpeechDecoder(wCfg);
                    _log?.Invoke($"Local Turkish Whisper loaded from {Path.GetDirectoryName(wEncoder)}");
                }
                catch (Exception ex)
                {
                    LogErrorOnce("Local Turkish Whisper load failed (falling back to Parakeet if installed)", ex);
                    try { created?.Dispose(); } catch { }
                    created = null;
                    if (!parakeetInstalled)
                    {
                        lock (_stateLock)
                        {
                            if (_loadGeneration == expectedGeneration)
                            {
                                _activeLoadTask = null;
                                _activeLoadChoice = null;
                            }
                        }
                        return null;
                    }
                }
            }

            if (created is null && spec.Choice == ParakeetModelChoice.TurkishStreaming)
            {
                created = StreamingSpeechDecoder.ForTurkish(dir, _wakeWord?.Invoke() ?? string.Empty);
                _log?.Invoke($"Local Turkish speech model loaded from {dir}");
            }

            if (created is null)
            {
                var cfg = new OfflineRecognizerConfig();
                cfg.FeatConfig.SampleRate = 16000;
                // Both parakeet-tdt-0.6b-v2 and v3 FastConformer expect 128 log-mel filterbank bins.
                cfg.FeatConfig.FeatureDim = spec.FeatureDim;
                cfg.ModelConfig.Transducer.Encoder = Path.Combine(dir, "encoder.int8.onnx");
                cfg.ModelConfig.Transducer.Decoder = Path.Combine(dir, "decoder.int8.onnx");
                cfg.ModelConfig.Transducer.Joiner = Path.Combine(dir, "joiner.int8.onnx");
                cfg.ModelConfig.Tokens = Path.Combine(dir, "tokens.txt");
                cfg.ModelConfig.ModelType = "nemo_transducer";
                cfg.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
                cfg.ModelConfig.Provider = "cpu";
                cfg.ModelConfig.Debug = 0;
                cfg.DecodingMethod = "greedy_search";
                created = new OfflineSpeechDecoder(cfg);
            }
            bool keep;
            LocalSpeechDecoder? displaced = null;
            lock (_stateLock)
            {
                keep = !_disposed && _loadGeneration == expectedGeneration && _activeChoice == spec.Choice;
                if (keep)
                {
                    if (_recognizer is not null && _activeTranscriptions == 0)
                        displaced = _recognizer;
                    _recognizer = created;
                    _loadedChoice = spec.Choice;
                    _activeLoadTask = null;
                    _activeLoadChoice = null;
                    _lastLoggedError = null;
                }
            }
            if (displaced is not null)
            {
                try { displaced.Dispose(); } catch { }
            }

            if (!keep)
            {
                created.Dispose();
                return null;
            }
            return created;
        }
        catch (Exception ex)
        {
            LogErrorOnce($"{spec.ShortName} load failed (falling back)", ex);
            try { created?.Dispose(); } catch { }
            lock (_stateLock)
            {
                if (_loadGeneration == expectedGeneration)
                {
                    _activeLoadTask = null;
                    _activeLoadChoice = null;
                }
            }
            return null;
        }
    }

    private void LogErrorOnce(string prefix, Exception ex)
    {
        if (_log is null) return;
        string msg = $"{prefix}: {ex.Message}";
        bool shouldEmit;
        lock (_stateLock)
        {
            shouldEmit = !string.Equals(_lastLoggedError, msg, StringComparison.Ordinal);
            if (shouldEmit) _lastLoggedError = msg;
        }
        if (shouldEmit)
        {
            try { _log(msg); } catch { }
        }
    }

    private static float[] PrepareAudioForParakeet(short[] pcm16k) =>
        SttAudioHelpers.PrepareParakeetAudio(pcm16k, MinPaddedSamples, TrailingSilenceSamples, MaxSamples);

    private static string LocalTurkishWhisperDirectory =>
        BensonPaths.ParakeetModelDirectoryFor(ParakeetModelChoice.TurkishWhisper);

    private bool IsLocalTurkishWhisperEnabledAndInstalled()
    {
        var choice = ActiveModelChoice;
        if (choice == ParakeetModelChoice.TurkishStreaming)
            return false;
        if (choice == ParakeetModelChoice.TurkishWhisper)
            return TryResolveLocalTurkishWhisper(out _, out _, out _);
        string lang = CloudSttClient.NormalizeLanguageTag(_preferredLanguage?.Invoke());
        if (string.Equals(lang, "en", StringComparison.Ordinal))
            return false;
        return TryResolveLocalTurkishWhisper(out _, out _, out _);
    }

    private static bool TryResolveLocalTurkishWhisper(out string encoder, out string decoder, out string tokens)
    {
        encoder = string.Empty;
        decoder = string.Empty;
        tokens = string.Empty;
        try
        {
            string root = LocalTurkishWhisperDirectory;
            if (!Directory.Exists(root)) return false;

            // Check root directly, or a single extracted archive subdirectory inside whisper-tr/.
            var candidateDirs = new List<string> { root };
            foreach (var sub in Directory.EnumerateDirectories(root).OrderBy(static d => d, StringComparer.OrdinalIgnoreCase))
                candidateDirs.Add(sub);

            foreach (var dir in candidateDirs)
            {
                var encoders = Directory.EnumerateFiles(dir, "*encoder*.onnx")
                    .OrderBy(static f => f.EndsWith(".int8.onnx", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ThenBy(static f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var decoders = Directory.EnumerateFiles(dir, "*decoder*.onnx").ToList();
                var tokenFiles = Directory.EnumerateFiles(dir, "*tokens*.txt").ToList();
                if (encoders.Count == 0 || decoders.Count == 0 || tokenFiles.Count == 0)
                    continue;

                foreach (var enc in encoders)
                {
                    string encName = Path.GetFileName(enc);
                    int idx = encName.IndexOf("encoder", StringComparison.OrdinalIgnoreCase);
                    if (idx < 0) continue;
                    string prefix = encName[..idx];
                    bool isInt8 = encName.EndsWith(".int8.onnx", StringComparison.OrdinalIgnoreCase);
                    string? dec = decoders
                        .Where(d =>
                        {
                            string dn = Path.GetFileName(d);
                            return dn.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                                   dn.Contains("decoder", StringComparison.OrdinalIgnoreCase);
                        })
                        .OrderBy(d => d.EndsWith(".int8.onnx", StringComparison.OrdinalIgnoreCase) == isInt8 ? 0 : 1)
                        .ThenBy(static d => d, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault();
                    string? tok = tokenFiles
                        .FirstOrDefault(t => Path.GetFileName(t).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        ?? (tokenFiles.Count == 1 ? tokenFiles[0] : null);
                    if (dec is not null && tok is not null)
                    {
                        encoder = enc;
                        decoder = dec;
                        tokens = tok;
                        return true;
                    }
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool CheckModelsExistOnDisk(ParakeetModelChoice choice) =>
        BensonPaths.IsParakeetModelInstalled(choice);

    public void Dispose()
    {
        LocalSpeechDecoder? toDispose = null;
        lock (_stateLock)
        {
            if (_disposed) return;
            _disposed = true;
            _loadGeneration++;
            _activeLoadTask = null;
            _activeLoadChoice = null;
            if (_activeTranscriptions == 0)
            {
                toDispose = _recognizer;
                _recognizer = null;
                _loadedChoice = null;
            }
            else
            {
                _pendingUnload = true;
            }
        }
        try { toDispose?.Dispose(); } catch { }
        _downloadGate.Dispose();
    }
}
