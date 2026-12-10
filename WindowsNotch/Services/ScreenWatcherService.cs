using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowsNotch.Services;

public enum PrivacyOperatingMode
{
    Private,
    Context,
    Assistant,
}

public sealed record WatchFinding(string Category, string Message, string Fingerprint);

/// <summary>
/// "Watch and help" continuous screen assistant:
/// - Captures screen via pure Win32 GDI + WPF JpegBitmapEncoder (zero NuGet).
/// - Sends screenshots to Gemini ONLY while watch mode is active AND the screen visually changed.
/// - Speaks up ONLY when something is clearly wrong; deduplicates findings so it never repeats itself.
/// - Auto-stops after the requested duration (default 60 minutes) and immediately pauses/stops when Windows locks.
/// </summary>
public sealed class ScreenWatcherService : IDisposable
{
    private const string VisionModel = "gemini-4-hydrogen";
    private const int Srccopy = 0x00CC0020;
    private const int SmCxscreen = 0;
    private const int SmCyscreen = 1;
    private const uint DibRgbColors = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int width, int height, IntPtr hdcSrc, int xSrc, int ySrc, int rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, byte[]? lpvBits, ref BitmapInfo lpbi, uint uUsage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(18) };

    private CancellationTokenSource? _cts;
    private readonly HashSet<string> _reportedFingerprints = new(StringComparer.OrdinalIgnoreCase);
    private byte[]? _lastSignature;
    private DateTimeOffset _expiresAtUtc;
    private string _watchGoal = "code or homework";
    private Func<string>? _apiKeyProvider;
    private Func<bool>? _isLockedProvider;

    public bool IsWatching { get; private set; }
    public string WatchGoal => _watchGoal;
    public DateTimeOffset ExpiresAtUtc => _expiresAtUtc;
    public PrivacyOperatingMode CurrentPrivacyMode { get; private set; } = PrivacyOperatingMode.Context;
    public string? SelectedWindowTitle { get; private set; }
    public bool StoreScreenshotsPermanently => false; // Hard privacy invariant: never persist screenshots to disk

    public event Action<WatchFinding>? IssueDetected;
    public event Action<string>? StatusChanged;
    public event Action<bool, string>? ActiveCaptureIndicatorChanged;

    public void SetPrivacyMode(PrivacyOperatingMode mode)
    {
        CurrentPrivacyMode = mode;
        if (mode == PrivacyOperatingMode.Private && IsWatching)
        {
            Stop(notify: true, reason: "Stopped screen observation immediately (switched to Private Mode).");
        }
    }

    public void AuthorizeWindowTarget(string? windowTitle)
    {
        SelectedWindowTitle = string.IsNullOrWhiteSpace(windowTitle) ? null : windowTitle.Trim();
    }

    public (bool Started, string Message) Start(
        string goal,
        int durationMinutes,
        Func<string> apiKeyProvider,
        Func<bool> isLockedProvider)
    {
        if (CurrentPrivacyMode == PrivacyOperatingMode.Private)
        {
            return (false, "Screen understanding is disabled in Private Mode. Switch to Context or Assistant Mode first.");
        }

        var key = apiKeyProvider();
        if (string.IsNullOrWhiteSpace(key))
        {
            return (false, "Add your Gemini API key in Control → Voice Setup to enable Watch and Help.");
        }

        Stop(notify: false);

        int clampedMin = Math.Clamp(durationMinutes <= 0 ? 60 : durationMinutes, 5, 180);
        _watchGoal = string.IsNullOrWhiteSpace(goal) ? "coding, writing, or homework" : goal.Trim();
        _expiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(clampedMin);
        _apiKeyProvider = apiKeyProvider;
        _isLockedProvider = isLockedProvider;
        _reportedFingerprints.Clear();
        _lastSignature = null;
        _cts = new CancellationTokenSource();
        IsWatching = true;

        var targetLabel = string.IsNullOrWhiteSpace(SelectedWindowTitle) ? "Active Display" : SelectedWindowTitle;
        ActiveCaptureIndicatorChanged?.Invoke(true, $"Capturing {targetLabel}");
        StatusChanged?.Invoke($"Watching ({_watchGoal}) · {clampedMin}m");
        _ = Task.Run(() => WatchLoopAsync(_cts.Token));
        return (true, $"Watching {targetLabel} for {_watchGoal} for up to {clampedMin} minutes. Screenshots stay in memory only and are never written to disk.");
    }

    public void Stop(bool notify = true, string reason = "Stopped watching your screen.")
    {
        bool wasWatching = IsWatching;
        IsWatching = false;
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _lastSignature = null;
        ActiveCaptureIndicatorChanged?.Invoke(false, "Capture inactive");

        if (wasWatching && notify)
        {
            StatusChanged?.Invoke(reason);
        }
    }

    public void StopForLock()
    {
        if (IsWatching)
        {
            Stop(notify: true, reason: "Paused Watch & Help because Windows locked.");
        }
    }

    private async Task WatchLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && IsWatching)
            {
                if (_isLockedProvider?.Invoke() == true)
                {
                    Stop(notify: true, reason: "Stopped Watch & Help while PC is locked.");
                    return;
                }

                if (DateTimeOffset.UtcNow >= _expiresAtUtc)
                {
                    Stop(notify: true, reason: "Watch & Help finished its scheduled session.");
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                if (!IsWatching || ct.IsCancellationRequested) return;
                if (_isLockedProvider?.Invoke() == true)
                {
                    Stop(notify: true, reason: "Stopped Watch & Help while PC is locked.");
                    return;
                }

                var capture = CaptureScreenJpegAndSignature();
                if (capture is null) continue;

                var (jpegBytes, signature) = capture.Value;
                if (!HasScreenChanged(_lastSignature, signature))
                {
                    continue;
                }
                _lastSignature = signature;

                var apiKey = _apiKeyProvider?.Invoke() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(apiKey)) continue;

                var finding = await AnalyzeScreenshotAsync(apiKey, jpegBytes, _watchGoal, ct);
                if (finding is not null && !string.IsNullOrWhiteSpace(finding.Message))
                {
                    var normKey = NormalizeFingerprint(finding.Fingerprint, finding.Message);
                    if (_reportedFingerprints.Add(normKey))
                    {
                        IssueDetected?.Invoke(finding);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    public static bool HasScreenChanged(byte[]? previous, byte[] current, double minDiffRatio = 0.035)
    {
        if (previous is null || previous.Length != current.Length || current.Length == 0)
            return true;

        int changedSamples = 0;
        for (int i = 0; i < current.Length; i++)
        {
            if (Math.Abs(previous[i] - current[i]) >= 14)
            {
                changedSamples++;
            }
        }
        return (double)changedSamples / current.Length >= minDiffRatio;
    }

    private static string NormalizeFingerprint(string rawFp, string fallbackMessage)
    {
        var source = string.IsNullOrWhiteSpace(rawFp) ? fallbackMessage : rawFp;
        var sb = new StringBuilder(source.Length);
        foreach (char c in source.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        var norm = sb.ToString();
        return norm.Length > 80 ? norm[..80] : norm;
    }

    private static (byte[] JpegBytes, byte[] Signature)? CaptureScreenJpegAndSignature()
    {
        IntPtr hScreenDc = IntPtr.Zero;
        IntPtr hMemDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr hOld = IntPtr.Zero;

        try
        {
            int width = Math.Max(320, GetSystemMetrics(SmCxscreen));
            int height = Math.Max(200, GetSystemMetrics(SmCyscreen));

            hScreenDc = GetDC(IntPtr.Zero);
            if (hScreenDc == IntPtr.Zero) return null;

            hMemDc = CreateCompatibleDC(hScreenDc);
            hBitmap = CreateCompatibleBitmap(hScreenDc, width, height);
            hOld = SelectObject(hMemDc, hBitmap);
            if (!BitBlt(hMemDc, 0, 0, width, height, hScreenDc, 0, 0, Srccopy))
                return null;

            var bi = new BitmapInfo
            {
                bmiHeader = new BitmapInfoHeader
                {
                    biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    biWidth = width,
                    biHeight = -height, // top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                }
            };

            int stride = width * 4;
            var pixels = new byte[stride * height];
            if (GetDIBits(hMemDc, hBitmap, 0, (uint)height, pixels, ref bi, DibRgbColors) == 0)
                return null;

            // Compute compact 16x16 luminance signature for change detection
            var sig = new byte[256];
            int idx = 0;
            for (int gy = 0; gy < 16; gy++)
            {
                int py = Math.Clamp((gy * height) / 16 + height / 32, 0, height - 1);
                for (int gx = 0; gx < 16; gx++)
                {
                    int px = Math.Clamp((gx * width) / 16 + width / 32, 0, width - 1);
                    int off = py * stride + px * 4;
                    byte b = pixels[off];
                    byte g = pixels[off + 1];
                    byte r = pixels[off + 2];
                    sig[idx++] = (byte)((r * 3 + g * 6 + b) / 10);
                }
            }

            // Encode downscaled JPEG (~1280px wide max) via WPF BitmapSource + JpegBitmapEncoder
            var rawSource = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
            rawSource.Freeze();
            BitmapSource finalSource = rawSource;
            if (width > 1280)
            {
                double scale = 1280.0 / width;
                var transform = new ScaleTransform(scale, scale);
                transform.Freeze();
                finalSource = new TransformedBitmap(rawSource, transform);
                finalSource.Freeze();
            }

            var encoder = new JpegBitmapEncoder { QualityLevel = 65 };
            encoder.Frames.Add(BitmapFrame.Create(finalSource));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return (ms.ToArray(), sig);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hOld != IntPtr.Zero && hMemDc != IntPtr.Zero) SelectObject(hMemDc, hOld);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (hMemDc != IntPtr.Zero) DeleteDC(hMemDc);
            if (hScreenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hScreenDc);
        }
    }

    private async Task<WatchFinding?> AnalyzeScreenshotAsync(
        string apiKey,
        byte[] jpegBytes,
        string goal,
        CancellationToken ct)
    {
        var prompt =
            $"You are Watch & Help, a quiet desktop screen helper watching the user's screen while they work on: {goal}. " +
            "Inspect this screenshot ONLY for a CLEAR, DEFINITE error (for example: a syntax error, unclosed bracket, wrong variable/type error, failing stack trace, clear math/homework mistake, or glaring factual/formula error). " +
            "Ignore style nitpicks, minor formatting, incomplete work currently being typed, or uncertain guesses. " +
            "Respond ONLY as compact JSON: {\"hasClearIssue\": boolean, \"category\": \"code\"|\"homework\"|\"writing\"|\"none\", \"message\": string, \"fingerprint\": string}. " +
            "If there is no clear definite error, return {\"hasClearIssue\":false,\"category\":\"none\",\"message\":\"\",\"fingerprint\":\"\"}. " +
            "If there IS a clear definite error, make 'message' one crisp spoken sentence (e.g. \"You have a SyntaxError on line 10: the bracket after sum(numbers isn't closed.\").";

        var body = new JsonObject
        {
            ["contents"] = new JsonArray
            {
                new JsonObject
                {
                    ["parts"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["inlineData"] = new JsonObject
                            {
                                ["mimeType"] = "image/jpeg",
                                ["data"] = Convert.ToBase64String(jpegBytes)
                            }
                        },
                        new JsonObject { ["text"] = prompt }
                    }
                }
            },
            ["generationConfig"] = new JsonObject
            {
                ["responseMimeType"] = "application/json"
            }
        };

        try
        {
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{VisionModel}:generateContent?key={Uri.EscapeDataString(apiKey.Trim())}";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            };
            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var text = doc.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")[0]
                .GetProperty("text")
                .GetString();

            if (string.IsNullOrWhiteSpace(text)) return null;
            using var parsed = JsonDocument.Parse(text);
            var root = parsed.RootElement;
            bool hasIssue = root.TryGetProperty("hasClearIssue", out var hi) && hi.ValueKind == JsonValueKind.True;
            if (!hasIssue) return null;

            string msg = root.TryGetProperty("message", out var m) ? m.GetString()?.Trim() ?? "" : "";
            string cat = root.TryGetProperty("category", out var c) ? c.GetString()?.Trim() ?? "code" : "code";
            string fp = root.TryGetProperty("fingerprint", out var f) ? f.GetString()?.Trim() ?? msg : msg;
            if (string.IsNullOrWhiteSpace(msg)) return null;

            return new WatchFinding(cat, msg, fp);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        Stop(notify: false);
    }
}
