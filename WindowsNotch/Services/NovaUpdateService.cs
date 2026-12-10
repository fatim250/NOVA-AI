using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotch.Services;

public enum NovaUpdateState
{
    Checking,
    UpToDate,
    UpdateAvailable,
    Downloading,
    Verifying,
    AwaitingInstallation,
    Installing,
    RestartRequired,
    Completed,
    Failed,
    RollingBack,
}

public enum NovaAuthenticodeStatus
{
    SignedTrusted,
    UnsignedAllowedByPolicy,
    UnsignedBlocked,
    InvalidSignature,
}

public sealed class NovaReleaseArtifact
{
    public string Product { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Channel { get; set; } = "stable";
    public string Architecture { get; set; } = "win-x64";
    public string AssetName { get; set; } = string.Empty;
    public string ExecutableName { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string? MinSupportedVersion { get; set; }
    public bool AuthenticodeSigned { get; set; }
    public string? PublisherSubject { get; set; }
}

public sealed class NovaReleaseManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string Repository { get; set; } = "fatim250/NOVA-AI";
    public string TagName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Channel { get; set; } = "stable";
    public string PublishedAt { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public Dictionary<string, NovaReleaseArtifact> Products { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class NovaUpdateSnapshot
{
    public string Product { get; set; } = "WindowsNotch";
    public NovaUpdateState State { get; set; } = NovaUpdateState.UpToDate;
    public string InstalledVersion { get; set; } = "4.1.0";
    public string? AvailableVersion { get; set; }
    public string AvailableChannel { get; set; } = "stable";
    public string ReleaseNotes { get; set; } = string.Empty;
    public int DownloadProgress { get; set; }
    public int VerificationProgress { get; set; }
    public int InstallProgress { get; set; }
    public long BytesDownloaded { get; set; }
    public long TotalBytes { get; set; }
    public bool Sha256Verified { get; set; }
    public NovaAuthenticodeStatus? AuthenticodeStatus { get; set; }
    public DateTimeOffset? LastCheckedUtc { get; set; }
    public string StatusMessage { get; set; } = "Ready to check for updates.";
    public string? ErrorMessage { get; set; }
    public bool CachedResult { get; set; }
    public NovaReleaseArtifact? Artifact { get; set; }
    public string? StagedDir { get; set; }
    public string? StagedExeSha256 { get; set; }
}

/// <summary>
/// Built-in intelligent updater service for WindowsNotch (WindowsNotch.exe).
/// Uses official GitHub Releases API, separate release-manifest.json verification,
/// streaming SHA-256 checks, WinVerifyTrust Authenticode validation, Zip-Slip protection,
/// and the standalone NovaUpdater.exe bootstrapper with backup & automatic rollback.
/// </summary>
public sealed class NovaUpdateService
{
    public const string ProductId = "WindowsNotch";
    public const string ExpectedExecutableName = "WindowsNotch.exe";
    public const string RepoOwner = "fatim250";
    public const string RepoName = "NOVA-AI";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/fatim250/NOVA-AI/releases/latest";
    public const string AllReleasesApiUrl = "https://api.github.com/repos/fatim250/NOVA-AI/releases?per_page=10";

    private static readonly HashSet<string> TrustedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "api.github.com",
    };

    private static readonly Regex Sha256HexRegex = new("^[a-f0-9]{64}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SemVerRegex = new(@"^v?(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.\-]+))?(?:\+.*)?$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly HttpClient Http = CreateHttpClient();

    private readonly SettingsStore _settings;
    private readonly AuditAndUndoService _audit;
    private readonly string _updatesRoot;
    private readonly string _statusFilePath;
    private readonly string _sentinelFilePath;

    private NovaReleaseManifest? _cachedManifest;
    private string _cachedChannel = string.Empty;
    private DateTimeOffset _cachedAtUtc = DateTimeOffset.MinValue;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    public NovaUpdateSnapshot Current { get; private set; }
    public event Action<NovaUpdateSnapshot>? StateChanged;

    public NovaUpdateService(SettingsStore settings, AuditAndUndoService audit)
    {
        _settings = settings;
        _audit = audit;
        _updatesRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NOVA-AI",
            "Updates",
            ProductId);
        Directory.CreateDirectory(_updatesRoot);
        _statusFilePath = Path.Combine(_updatesRoot, "update-status.json");
        _sentinelFilePath = Path.Combine(_updatesRoot, "startup-verified.txt");

        var installed = DetectInstalledVersion();
        DateTimeOffset? lastCheck = DateTimeOffset.TryParse(_settings.Current.LastUpdateCheckUtc, out var parsed)
            ? parsed
            : null;

        Current = new NovaUpdateSnapshot
        {
            Product = ProductId,
            InstalledVersion = installed,
            AvailableChannel = NormalizeChannel(_settings.Current.UpdateChannel),
            LastCheckedUtc = lastCheck,
            State = NovaUpdateState.UpToDate,
            StatusMessage = $"Installed {ProductId} v{installed}.",
        };
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(5),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NOVA-AI-Updater/4.1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static string DetectInstalledVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        if (v is null) return "4.1.0";
        return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }

    public static string NormalizeChannel(string? channel) =>
        string.Equals(channel?.Trim(), "prerelease", StringComparison.OrdinalIgnoreCase) ? "prerelease" : "stable";

    /// <summary>
    /// Confirms post-update startup verification when launched by NovaUpdater.exe
    /// and reports either Completed or RolledBack status back to the user.
    /// </summary>
    public string? ConfirmStartupVerificationIfPending(string[]? startupArgs)
    {
        var args = startupArgs ?? Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--post-update-verify", StringComparison.OrdinalIgnoreCase))
            {
                var expectedVer = i + 1 < args.Length ? args[i + 1] : Current.InstalledVersion;
                try
                {
                    File.WriteAllText(_sentinelFilePath, $"{ProductId}:{Current.InstalledVersion}:{DateTimeOffset.UtcNow:O}", Encoding.UTF8);
                }
                catch { }

                Current.State = NovaUpdateState.Completed;
                Current.AvailableVersion = Current.InstalledVersion;
                Current.InstallProgress = 100;
                Current.StatusMessage = $"Updated {ProductId} to v{Current.InstalledVersion}. Settings, credentials, memory, and history preserved.";
                _audit.Record("update_verified", $"Verified startup of {ProductId} v{Current.InstalledVersion} (expected v{expectedVer}).");
                EmitState();
                return Current.StatusMessage;
            }

            if (string.Equals(args[i], "--post-update-rollback", StringComparison.OrdinalIgnoreCase))
            {
                var restoredVer = i + 1 < args.Length ? args[i + 1] : Current.InstalledVersion;
                string detail = ReadLastUpdaterError() ?? "Startup verification failed.";
                Current.State = NovaUpdateState.Failed;
                Current.ErrorMessage = $"Update rolled back safely to v{restoredVer}: {detail}";
                Current.StatusMessage = $"Restored previous working version v{restoredVer}.";
                _audit.Record("update_rollback", Current.ErrorMessage);
                EmitState();
                return Current.ErrorMessage;
            }
        }
        return null;
    }

    private string? ReadLastUpdaterError()
    {
        try
        {
            if (!File.Exists(_statusFilePath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(_statusFilePath, Encoding.UTF8));
            if (doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
            {
                return err.GetString();
            }
        }
        catch { }
        return null;
    }

    public async Task<NovaUpdateSnapshot> CheckForUpdatesAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        var channel = NormalizeChannel(_settings.Current.UpdateChannel);
        Current.State = NovaUpdateState.Checking;
        Current.ErrorMessage = null;
        Current.AvailableChannel = channel;
        Current.StatusMessage = $"Checking GitHub Releases ({channel} channel)...";
        EmitState();

        try
        {
            NovaReleaseManifest? manifest = null;
            bool usedCache = false;

            if (!forceRefresh &&
                _cachedManifest is not null &&
                string.Equals(_cachedChannel, channel, StringComparison.OrdinalIgnoreCase) &&
                DateTimeOffset.UtcNow - _cachedAtUtc < CacheTtl)
            {
                manifest = _cachedManifest;
                usedCache = true;
            }
            else
            {
                var endpoint = channel == "prerelease" ? AllReleasesApiUrl : LatestReleaseApiUrl;
                using var resp = await Http.GetAsync(endpoint, ct);
                if (resp.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429)
                {
                    Fail("GitHub API rate limit reached. Please wait a few minutes and try again.");
                    return Current;
                }
                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    Current.State = NovaUpdateState.UpToDate;
                    Current.LastCheckedUtc = DateTimeOffset.UtcNow;
                    PersistLastCheck();
                    Current.StatusMessage = $"No newer published GitHub release found. Running v{Current.InstalledVersion}.";
                    EmitState();
                    return Current;
                }
                if (!resp.IsSuccessStatusCode)
                {
                    Fail($"GitHub Releases API returned HTTP {(int)resp.StatusCode}.");
                    return Current;
                }

                var rawJson = await resp.Content.ReadAsStringAsync(ct);
                manifest = await ParseGitHubReleaseToManifestAsync(rawJson, channel, ct);
                if (manifest is null)
                {
                    Fail($"Latest GitHub release does not contain valid manifest/SHA-256 metadata for {ProductId}.");
                    return Current;
                }
                _cachedManifest = manifest;
                _cachedChannel = channel;
                _cachedAtUtc = DateTimeOffset.UtcNow;
            }

            Current.LastCheckedUtc = DateTimeOffset.UtcNow;
            Current.CachedResult = usedCache;
            PersistLastCheck();

            if (channel == "stable" &&
                (string.Equals(manifest.Channel, "prerelease", StringComparison.OrdinalIgnoreCase) || IsPrerelease(manifest.Version)))
            {
                Current.State = NovaUpdateState.UpToDate;
                Current.AvailableVersion = Current.InstalledVersion;
                Current.StatusMessage = $"Up to date on stable channel (v{Current.InstalledVersion}).";
                EmitState();
                return Current;
            }

            if (!TryValidateManifestForProduct(manifest, Current.InstalledVersion, out var artifact, out var valError))
            {
                Fail(valError);
                return Current;
            }

            Current.ReleaseNotes = SanitizeReleaseNotes(manifest.ReleaseNotes);
            Current.Artifact = artifact;
            Current.AvailableVersion = artifact!.Version;
            Current.AvailableChannel = artifact.Channel;
            Current.TotalBytes = artifact.FileSize;

            if (CompareSemVer(artifact.Version, Current.InstalledVersion) <= 0)
            {
                Current.State = NovaUpdateState.UpToDate;
                Current.StatusMessage = $"{ProductId} v{Current.InstalledVersion} is up to date.";
                EmitState();
                return Current;
            }

            Current.State = NovaUpdateState.UpdateAvailable;
            Current.DownloadProgress = 0;
            Current.VerificationProgress = 0;
            Current.InstallProgress = 0;
            Current.Sha256Verified = false;
            Current.AuthenticodeStatus = null;
            Current.StatusMessage = $"Update v{artifact.Version} ({artifact.Channel}) is available for {ProductId}.";
            _audit.Record("update_available", $"Found {ProductId} v{artifact.Version} ({artifact.AssetName}).");
            EmitState();
            return Current;
        }
        catch (TaskCanceledException)
        {
            Fail("Update check timed out. Check your internet connection and retry.");
            return Current;
        }
        catch (HttpRequestException)
        {
            Fail("Network unavailable while checking GitHub Releases.");
            return Current;
        }
        catch (Exception ex)
        {
            Fail(NovaAuditRedactor.Redact($"Update check failed: {ex.Message}"));
            return Current;
        }
    }

    public async Task<NovaUpdateSnapshot> DownloadAndStageAsync(CancellationToken ct = default)
    {
        var artifact = Current.Artifact;
        if (artifact is null || Current.State != NovaUpdateState.UpdateAvailable)
        {
            Fail("No verified update is available to download.");
            return Current;
        }

        if (!IsTrustedReleaseUrl(artifact.DownloadUrl))
        {
            Fail("Blocked untrusted download URL. Updates must come from official GitHub releases over HTTPS.");
            return Current;
        }

        // Disk space check: 3x package size + 50 MB
        long requiredBytes = Math.Max(artifact.FileSize * 3L + 50L * 1024 * 1024, 64L * 1024 * 1024);
        var driveRoot = Path.GetPathRoot(_updatesRoot);
        if (!string.IsNullOrEmpty(driveRoot))
        {
            var drive = new DriveInfo(driveRoot);
            if (drive.AvailableFreeSpace < requiredBytes)
            {
                Fail($"Insufficient disk space on {drive.Name}. Need at least {requiredBytes / (1024 * 1024)} MB free for safe staging and rollback backup.");
                return Current;
            }
        }

        var versionDir = Path.Combine(_updatesRoot, "staging", SanitizePathToken(artifact.Version));
        var zipPath = Path.Combine(versionDir, "package.zip");
        var extractDir = Path.Combine(versionDir, "extracted");

        try
        {
            if (Directory.Exists(versionDir)) Directory.Delete(versionDir, recursive: true);
            Directory.CreateDirectory(versionDir);

            Current.State = NovaUpdateState.Downloading;
            Current.ErrorMessage = null;
            Current.DownloadProgress = 0;
            Current.BytesDownloaded = 0;
            Current.TotalBytes = artifact.FileSize;
            Current.StatusMessage = $"Downloading {artifact.AssetName}...";
            EmitState();

            // Streaming download + streaming SHA-256 (bounded 64 KB RAM footprint for i5-6200U / 8 GB RAM)
            using var req = new HttpRequestMessage(HttpMethod.Get, artifact.DownloadUrl);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                Fail($"Package download failed (HTTP {(int)resp.StatusCode}).");
                return Current;
            }

            // Re-verify final redirected URI stays within trusted GitHub hosts
            var finalUri = resp.RequestMessage?.RequestUri?.ToString() ?? artifact.DownloadUrl;
            if (!IsTrustedReleaseUrl(finalUri))
            {
                Fail("Download redirected to an untrusted host and was aborted.");
                return Current;
            }

            long expectedTotal = resp.Content.Headers.ContentLength ?? artifact.FileSize;
            Current.TotalBytes = expectedTotal > 0 ? expectedTotal : artifact.FileSize;

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct))
            await using (var fileStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                long received = 0;
                int lastReportedPct = -1;
                int read;
                while ((read = await remoteStream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                    sha.AppendData(buffer, 0, read);
                    received += read;
                    Current.BytesDownloaded = received;
                    int pct = Current.TotalBytes > 0 ? (int)Math.Min(100, (received * 100) / Current.TotalBytes) : 0;
                    if (pct != lastReportedPct)
                    {
                        lastReportedPct = pct;
                        Current.DownloadProgress = pct;
                        EmitState();
                    }
                }
            }

            var downloadedSize = new FileInfo(zipPath).Length;
            if (artifact.FileSize > 1 && downloadedSize != artifact.FileSize)
            {
                TryDeleteDir(versionDir);
                Fail($"Download interrupted or incomplete ({downloadedSize} of {artifact.FileSize} bytes).");
                return Current;
            }

            // Verification phase
            Current.State = NovaUpdateState.Verifying;
            Current.DownloadProgress = 100;
            Current.VerificationProgress = 30;
            Current.StatusMessage = "Verifying SHA-256 checksum against trusted manifest...";
            EmitState();

            var actualSha = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (!FixedTimeHexEquals(actualSha, artifact.Sha256))
            {
                TryDeleteDir(versionDir);
                Fail("SHA-256 checksum mismatch: package may be corrupted or modified. Execution blocked.");
                return Current;
            }
            Current.Sha256Verified = true;
            Current.VerificationProgress = 60;
            Current.StatusMessage = "Safely extracting archive (Zip-Slip protection)...";
            EmitState();

            Directory.CreateDirectory(extractDir);
            ExtractZipSafely(zipPath, extractDir);

            // Locate staged root containing ExpectedExecutableName (handle single top-level folder inside zip)
            var stagedRoot = ResolveStagedAppRoot(extractDir, ExpectedExecutableName);
            if (stagedRoot is null)
            {
                TryDeleteDir(versionDir);
                Fail($"Staged package does not contain expected executable '{ExpectedExecutableName}' for {ProductId}.");
                return Current;
            }

            // Ensure package does NOT contain the wrong product binary
            if (File.Exists(Path.Combine(stagedRoot, "NOVA.exe")))
            {
                TryDeleteDir(versionDir);
                Fail("Blocked cross-product package: WindowsNotchPro binary detected inside WindowsNotch update.");
                return Current;
            }

            var stagedExePath = Path.Combine(stagedRoot, ExpectedExecutableName);
            Current.VerificationProgress = 85;
            Current.StatusMessage = "Checking Authenticode publisher signature...";
            EmitState();

            var authStatus = VerifyAuthenticodeSignature(stagedExePath, _settings.Current.RequireSignedUpdates, out var authDetail);
            Current.AuthenticodeStatus = authStatus;
            if (authStatus is NovaAuthenticodeStatus.InvalidSignature or NovaAuthenticodeStatus.UnsignedBlocked)
            {
                TryDeleteDir(versionDir);
                Fail(authDetail);
                return Current;
            }

            Current.StagedDir = stagedRoot;
            Current.StagedExeSha256 = ComputeFileSha256(stagedExePath);
            Current.VerificationProgress = 100;
            Current.State = NovaUpdateState.AwaitingInstallation;
            Current.StatusMessage = $"Verified v{artifact.Version} ({authStatus}). Click Install & Restart when ready.";
            _audit.Record("update_verified_staged", $"Staged & verified {ProductId} v{artifact.Version} ({authStatus}).");
            EmitState();
            return Current;
        }
        catch (TaskCanceledException)
        {
            TryDeleteDir(versionDir);
            Fail("Download cancelled or timed out. Temporary staging files cleaned up.");
            return Current;
        }
        catch (Exception ex)
        {
            TryDeleteDir(versionDir);
            Fail(NovaAuditRedactor.Redact($"Download or verification failed: {ex.Message}"));
            return Current;
        }
    }

    /// <summary>
    /// Launches the out-of-process NovaUpdater.exe bootstrapper ONLY after explicit user confirmation,
    /// then invokes gracefulShutdown to close WindowsNotch cleanly.
    /// </summary>
    public bool LaunchInstallerAndRestart(bool userConfirmed, Action saveStateAndShutdown)
    {
        if (Current.State != NovaUpdateState.AwaitingInstallation ||
            Current.Artifact is null ||
            string.IsNullOrWhiteSpace(Current.StagedDir) ||
            !Directory.Exists(Current.StagedDir))
        {
            Fail("No verified staged update is ready for installation.");
            return false;
        }

        if (_settings.Current.AskBeforeInstallUpdate && !userConfirmed)
        {
            Current.StatusMessage = "Explicit confirmation required before installing update.";
            EmitState();
            return false;
        }

        try
        {
            var installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var bundledUpdater = Path.Combine(installDir, "NovaUpdater.exe");
            var stagedUpdater = Path.Combine(Current.StagedDir, "NovaUpdater.exe");
            var updaterSource = File.Exists(stagedUpdater) ? stagedUpdater : bundledUpdater;

            if (!File.Exists(updaterSource))
            {
                Fail("NovaUpdater.exe bootstrapper was not found beside the application or inside the staged package.");
                return false;
            }

            // Copy NovaUpdater.exe to a temp runner folder outside installDir so NovaUpdater.exe itself can be updated cleanly
            var runnerDir = Path.Combine(_updatesRoot, "runner");
            Directory.CreateDirectory(runnerDir);
            var runnerExe = Path.Combine(runnerDir, "NovaUpdater.exe");
            File.Copy(updaterSource, runnerExe, overwrite: true);

            var planPath = Path.Combine(_updatesRoot, "install-plan.json");
            var backupDir = Path.Combine(_updatesRoot, "backup", SanitizePathToken(Current.InstalledVersion));

            var plan = new
            {
                Product = ProductId,
                PreviousVersion = Current.InstalledVersion,
                TargetVersion = Current.Artifact.Version,
                ExpectedExecutable = ExpectedExecutableName,
                ExpectedExeSha256 = Current.StagedExeSha256 ?? string.Empty,
                ParentPid = Environment.ProcessId,
                InstallDir = installDir,
                StageDir = Current.StagedDir,
                BackupDir = backupDir,
                UserDataDir = _settings.DataDirectory,
                StatusFilePath = _statusFilePath,
                VerificationSentinelPath = _sentinelFilePath,
            };

            File.WriteAllText(planPath, JsonSerializer.Serialize(plan, JsonOpts), Encoding.UTF8);

            Current.State = NovaUpdateState.Installing;
            Current.InstallProgress = 35;
            Current.StatusMessage = $"Launching NovaUpdater to install v{Current.Artifact.Version} and restart gracefully...";
            _audit.Record("update_install_started", $"Handing off {ProductId} v{Current.InstalledVersion} -> v{Current.Artifact.Version} to NovaUpdater.");
            EmitState();

            var psi = new ProcessStartInfo
            {
                FileName = runnerExe,
                WorkingDirectory = runnerDir,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("--plan");
            psi.ArgumentList.Add(planPath);

            Process.Start(psi);

            Current.State = NovaUpdateState.RestartRequired;
            Current.InstallProgress = 65;
            EmitState();

            saveStateAndShutdown();
            return true;
        }
        catch (Exception ex)
        {
            Fail(NovaAuditRedactor.Redact($"Could not launch NovaUpdater: {ex.Message}"));
            return false;
        }
    }

    private async Task<NovaReleaseManifest?> ParseGitHubReleaseToManifestAsync(string rawJson, string channel, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(rawJson);
        JsonElement releaseEl;
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            JsonElement? match = null;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                bool draft = item.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True;
                bool pre = item.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True;
                if (draft) continue;
                if (channel == "stable" && pre) continue;
                match = item;
                break;
            }
            if (!match.HasValue) return null;
            releaseEl = match.Value;
        }
        else
        {
            releaseEl = doc.RootElement;
        }

        var tag = releaseEl.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? string.Empty).Trim() : string.Empty;
        var version = tag.TrimStart('v', 'V');
        if (!SemVerRegex.IsMatch(version)) return null;
        var body = releaseEl.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? string.Empty) : string.Empty;
        var isPre = (releaseEl.TryGetProperty("prerelease", out var preEl) && preEl.ValueKind == JsonValueKind.True) || IsPrerelease(version);
        var publishedAt = releaseEl.TryGetProperty("published_at", out var pubEl) ? (pubEl.GetString() ?? string.Empty) : string.Empty;

        if (!releaseEl.TryGetProperty("assets", out var assetsEl) || assetsEl.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string? manifestUrl = null;
        string? zipUrl = null;
        string? zipName = null;
        long zipSize = 0;
        string? shaUrl = null;

        foreach (var asset in assetsEl.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? string.Empty) : string.Empty;
            var size = asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sVal) ? sVal : 0L;
            var lower = name.ToLowerInvariant();

            if (lower == "release-manifest.json" && IsTrustedReleaseUrl(url))
            {
                manifestUrl = url;
            }
            else if (lower.EndsWith(".zip") && lower.Contains("windowsnotch-") && !lower.Contains("windowsnotchpro") && IsTrustedReleaseUrl(url))
            {
                zipUrl = url;
                zipName = name;
                zipSize = size;
            }
        }

        // 1. Prefer separate release-manifest.json
        if (!string.IsNullOrWhiteSpace(manifestUrl))
        {
            using var mResp = await Http.GetAsync(manifestUrl, ct);
            if (mResp.IsSuccessStatusCode)
            {
                var mJson = await mResp.Content.ReadAsStringAsync(ct);
                var parsed = JsonSerializer.Deserialize<NovaReleaseManifest>(mJson, JsonOpts);
                if (parsed is not null)
                {
                    if (string.IsNullOrWhiteSpace(parsed.ReleaseNotes)) parsed.ReleaseNotes = body;
                    return parsed;
                }
            }
        }

        // 2. Fallback to official .zip + .sha256 sidecar asset
        if (string.IsNullOrWhiteSpace(zipUrl) || string.IsNullOrWhiteSpace(zipName)) return null;
        foreach (var asset in assetsEl.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? string.Empty) : string.Empty;
            if (string.Equals(name, zipName + ".sha256", StringComparison.OrdinalIgnoreCase) && IsTrustedReleaseUrl(url))
            {
                shaUrl = url;
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(shaUrl)) return null;
        using var shaResp = await Http.GetAsync(shaUrl, ct);
        if (!shaResp.IsSuccessStatusCode) return null;
        var shaText = await shaResp.Content.ReadAsStringAsync(ct);
        var shaMatch = Regex.Match(shaText, "[a-f0-9]{64}", RegexOptions.IgnoreCase);
        if (!shaMatch.Success) return null;

        return new NovaReleaseManifest
        {
            SchemaVersion = 1,
            Repository = $"{RepoOwner}/{RepoName}",
            TagName = tag,
            Version = version,
            Channel = isPre ? "prerelease" : "stable",
            PublishedAt = publishedAt,
            ReleaseNotes = body,
            Products = new Dictionary<string, NovaReleaseArtifact>(StringComparer.OrdinalIgnoreCase)
            {
                [ProductId] = new NovaReleaseArtifact
                {
                    Product = ProductId,
                    Version = version,
                    Channel = isPre ? "prerelease" : "stable",
                    Architecture = "win-x64",
                    AssetName = zipName,
                    ExecutableName = ExpectedExecutableName,
                    DownloadUrl = zipUrl,
                    FileSize = zipSize,
                    Sha256 = shaMatch.Value.ToLowerInvariant(),
                    MinSupportedVersion = "4.1.0",
                }
            }
        };
    }

    public static bool TryValidateManifestForProduct(
        NovaReleaseManifest manifest,
        string installedVersion,
        out NovaReleaseArtifact? artifact,
        out string error)
    {
        artifact = null;
        error = string.Empty;
        if (manifest.SchemaVersion != 1)
        {
            error = $"Unsupported release manifest schema version {manifest.SchemaVersion}.";
            return false;
        }
        if (!string.Equals(manifest.Repository, $"{RepoOwner}/{RepoName}", StringComparison.OrdinalIgnoreCase))
        {
            error = "Untrusted release manifest repository.";
            return false;
        }
        if (manifest.Products is null || !manifest.Products.TryGetValue(ProductId, out var found) || found is null)
        {
            error = $"Release manifest does not contain a package for {ProductId}.";
            return false;
        }
        if (!string.Equals(found.Product, ProductId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(found.ExecutableName, ExpectedExecutableName, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Product/executable mismatch in manifest for {ProductId}.";
            return false;
        }
        if (!IsTrustedReleaseUrl(found.DownloadUrl))
        {
            error = "Release manifest download URL failed HTTPS GitHub trust verification.";
            return false;
        }
        if (!Sha256HexRegex.IsMatch(found.Sha256 ?? string.Empty))
        {
            error = "Release manifest is missing a valid SHA-256 checksum.";
            return false;
        }
        if (!string.IsNullOrWhiteSpace(found.MinSupportedVersion) &&
            CompareSemVer(installedVersion, found.MinSupportedVersion) < 0)
        {
            error = $"Installed v{installedVersion} is below minimum supported v{found.MinSupportedVersion}.";
            return false;
        }
        artifact = found;
        return true;
    }

    public static bool IsTrustedReleaseUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
        if (!TrustedHosts.Contains(uri.Host)) return false;
        if (uri.AbsolutePath.Contains("..", StringComparison.Ordinal)) return false;

        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
            !uri.AbsolutePath.StartsWith($"/{RepoOwner}/{RepoName}/releases/download/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) &&
            !uri.AbsolutePath.StartsWith($"/repos/{RepoOwner}/{RepoName}/releases/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }

    public static int CompareSemVer(string a, string b)
    {
        var ma = SemVerRegex.Match((a ?? string.Empty).Trim());
        var mb = SemVerRegex.Match((b ?? string.Empty).Trim());
        if (!ma.Success || !mb.Success) return 0;

        for (int i = 1; i <= 3; i++)
        {
            int diff = int.Parse(ma.Groups[i].Value).CompareTo(int.Parse(mb.Groups[i].Value));
            if (diff != 0) return diff;
        }
        var preA = ma.Groups[4].Value;
        var preB = mb.Groups[4].Value;
        if (string.IsNullOrEmpty(preA) && string.IsNullOrEmpty(preB)) return 0;
        if (string.IsNullOrEmpty(preA)) return 1;
        if (string.IsNullOrEmpty(preB)) return -1;
        return string.CompareOrdinal(preA, preB);
    }

    public static bool IsPrerelease(string version)
    {
        var m = SemVerRegex.Match((version ?? string.Empty).Trim());
        return m.Success && !string.IsNullOrEmpty(m.Groups[4].Value);
    }

    private static void ExtractZipSafely(string zipPath, string destinationDir)
    {
        var fullDestRoot = Path.GetFullPath(destinationDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var rawName = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(rawName) || rawName.StartsWith('/') || rawName.Contains(':') || rawName.Contains(".."))
            {
                throw new InvalidOperationException($"Unsafe archive entry blocked: {entry.FullName}");
            }
            var destPath = Path.GetFullPath(Path.Combine(destinationDir, entry.FullName));
            if (!destPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Archive path traversal blocked: {entry.FullName}");
            }
            if (rawName.EndsWith('/'))
            {
                Directory.CreateDirectory(destPath);
                continue;
            }
            var parent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            entry.ExtractToFile(destPath, overwrite: true);
        }
    }

    private static string? ResolveStagedAppRoot(string extractDir, string exeName)
    {
        if (File.Exists(Path.Combine(extractDir, exeName))) return extractDir;
        foreach (var subDir in Directory.EnumerateDirectories(extractDir))
        {
            if (File.Exists(Path.Combine(subDir, exeName))) return subDir;
        }
        return null;
    }

    // ── Win32 WinVerifyTrust Authenticode Signature Validation ──
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeWholeChain = 1;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint TrustENoSignature = 0x800B0100;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WinTrustData pWVTData);

    public static NovaAuthenticodeStatus VerifyAuthenticodeSignature(string filePath, bool requireSignature, out string detail)
    {
        var actionId = new Guid("{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var fileInfo = new WinTrustFileInfo
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            pcwszFilePath = filePath,
        };
        IntPtr fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
            var trustData = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeWholeChain,
                dwUnionChoice = WtdChoiceFile,
                pFile = fileInfoPtr,
                dwStateAction = WtdStateActionVerify,
            };

            uint hr = WinVerifyTrust(IntPtr.Zero, actionId, ref trustData);
            trustData.dwStateAction = WtdStateActionClose;
            _ = WinVerifyTrust(IntPtr.Zero, actionId, ref trustData);

            if (hr == 0)
            {
                detail = "Verified trusted Authenticode publisher signature.";
                return NovaAuthenticodeStatus.SignedTrusted;
            }
            if (hr == TrustENoSignature)
            {
                if (requireSignature)
                {
                    detail = "Package is unsigned and strict Authenticode signature policy is enabled.";
                    return NovaAuthenticodeStatus.UnsignedBlocked;
                }
                detail = "Verified SHA-256 against trusted release manifest (unsigned community build allowed by policy).";
                return NovaAuthenticodeStatus.UnsignedAllowedByPolicy;
            }

            detail = $"Package failed Authenticode signature verification (0x{hr:X8}) and was blocked.";
            return NovaAuthenticodeStatus.InvalidSignature;
        }
        finally
        {
            Marshal.FreeHGlobal(fileInfoPtr);
        }
    }

    private static string ComputeFileSha256(string path)
    {
        using var sha = SHA256.Create();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 65536);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    private static bool FixedTimeHexEquals(string a, string b)
    {
        var ba = Encoding.ASCII.GetBytes((a ?? string.Empty).Trim().ToLowerInvariant());
        var bb = Encoding.ASCII.GetBytes((b ?? string.Empty).Trim().ToLowerInvariant());
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    private static string SanitizePathToken(string token) =>
        Regex.Replace(token ?? "unknown", @"[^0-9A-Za-z.\-_]", "_");

    private static string SanitizeReleaseNotes(string raw) =>
        string.IsNullOrWhiteSpace(raw) ? "No release notes provided." : (raw.Length > 4000 ? raw[..4000] + "..." : raw.Trim());

    private void PersistLastCheck()
    {
        _settings.Current.LastUpdateCheckUtc = (Current.LastCheckedUtc ?? DateTimeOffset.UtcNow).ToString("O");
        _settings.Save();
    }

    private void Fail(string message)
    {
        Current.State = NovaUpdateState.Failed;
        Current.ErrorMessage = message;
        Current.StatusMessage = "Update failed.";
        _audit.Record("update_failed", message);
        EmitState();
    }

    private void EmitState() => StateChanged?.Invoke(Current);

    private static void TryDeleteDir(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }
}
