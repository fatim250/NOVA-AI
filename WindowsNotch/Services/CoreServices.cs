using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Media.SpeechRecognition;

namespace WindowsNotch.Services;

public sealed class OpenAppWindowInfo
{
    public IntPtr Handle { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public bool IsForeground { get; set; }
}

public sealed class SearchTrackResult
{
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string DurationLabel { get; set; } = "3:00";
    public string YoutubeSearchUrl { get; set; } = string.Empty;
}

public static class Win32Native
{
    public const int WmHotkey = 0x0312;
    public const int WmClose = 0x0010;
    public const int PrivacyHotkeyId = 0x5041;
    private const uint ModControl = 0x0002;
    private const uint ModAlt = 0x0001;
    private const uint VkP = 0x50;
    private const int SwRestore = 9;
    private const uint KeyEventFKeyUp = 0x0002;

    public const byte VkMediaNextTrack = 0xB0;
    public const byte VkMediaPrevTrack = 0xB1;
    public const byte VkMediaPlayPause = 0xB3;
    public const byte VkVolumeMute = 0xAD;
    public const byte VkVolumeDown = 0xAE;
    public const byte VkVolumeUp = 0xAF;

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint cbSize; public uint dwTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point pt);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo plii);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SystemPowerStatus lpSystemPowerStatus);
    [DllImport("powrprof.dll", SetLastError = true)] private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    public static Point GetCursorScreenPosition() => GetCursorPos(out var pt) ? pt : default;
    public static void RegisterPrivacyHotkey(IntPtr hwnd) => RegisterHotKey(hwnd, PrivacyHotkeyId, ModControl | ModAlt, VkP);
    public static void UnregisterPrivacyHotkey(IntPtr hwnd) => UnregisterHotKey(hwnd, PrivacyHotkeyId);

    public static void SendVirtualKey(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, KeyEventFKeyUp, UIntPtr.Zero);
    }

    public static void ToggleWindowsVoiceTyping()
    {
        const byte vkLWin = 0x5B;
        const byte vkH = 0x48;
        keybd_event(vkLWin, 0, 0, UIntPtr.Zero);
        keybd_event(vkH, 0, 0, UIntPtr.Zero);
        keybd_event(vkH, 0, KeyEventFKeyUp, UIntPtr.Zero);
        keybd_event(vkLWin, 0, KeyEventFKeyUp, UIntPtr.Zero);
    }

    public static void ToggleWindowsLiveCaptions()
    {
        const byte vkLWin = 0x5B;
        const byte vkControl = 0x11;
        const byte vkL = 0x4C;
        keybd_event(vkLWin, 0, 0, UIntPtr.Zero);
        keybd_event(vkControl, 0, 0, UIntPtr.Zero);
        keybd_event(vkL, 0, 0, UIntPtr.Zero);
        keybd_event(vkL, 0, KeyEventFKeyUp, UIntPtr.Zero);
        keybd_event(vkControl, 0, KeyEventFKeyUp, UIntPtr.Zero);
        keybd_event(vkLWin, 0, KeyEventFKeyUp, UIntPtr.Zero);
    }

    public static void PutPcToSleep()
    {
        try { SetSuspendState(false, false, false); } catch { }
    }

    public static void SetScreenBrightness(int percent)
    {
        int clamped = Math.Clamp(percent, 10, 100);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -WindowStyle Hidden -Command \"(Get-WmiObject -Namespace root/WMI -Class WmiMonitorBrightnessMethods).WmiSetBrightness(1,{clamped})\"",
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            Process.Start(psi);
        }
        catch { }
    }

    public static (int Percent, bool Charging, bool HasBattery) GetBatteryInfo()
    {
        if (!GetSystemPowerStatus(out var st))
            return (95, true, false);

        bool hasBattery = (st.BatteryFlag & 128) == 0 && st.BatteryLifePercent <= 100;
        int pct = hasBattery ? st.BatteryLifePercent : 100;
        bool charging = st.ACLineStatus == 1;
        return (pct, charging, hasBattery);
    }

    public static List<OpenAppWindowInfo> GetOpenDesktopWindows(IntPtr selfHwnd)
    {
        var results = new List<OpenAppWindowInfo>();
        var fg = GetForegroundWindow();
        uint currentPid = (uint)Environment.ProcessId;

        EnumWindows((hWnd, _) =>
        {
            if (hWnd == selfHwnd || !IsWindowVisible(hWnd)) return true;
            int len = GetWindowTextLength(hWnd);
            if (len <= 0) return true;

            var sb = new StringBuilder(len + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            var title = sb.ToString().Trim();
            if (string.IsNullOrEmpty(title) || title == "Program Manager") return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == currentPid) return true;

            string procName = "Window";
            try { procName = Process.GetProcessById((int)pid).ProcessName; } catch { }

            results.Add(new OpenAppWindowInfo
            {
                Handle = hWnd,
                Title = title,
                ProcessName = procName,
                IsForeground = hWnd == fg,
            });
            return true;
        }, IntPtr.Zero);

        return results.Take(14).ToList();
    }

    public static void FocusWindow(IntPtr hWnd)
    {
        try
        {
            ShowWindow(hWnd, SwRestore);
            SetForegroundWindow(hWnd);
        }
        catch { }
    }

    public static void CloseWindow(IntPtr hWnd)
    {
        try { PostMessage(hWnd, WmClose, IntPtr.Zero, IntPtr.Zero); } catch { }
    }

    public static void SetStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key is null) return;
            var exePath = Environment.ProcessPath;
            if (enabled && !string.IsNullOrWhiteSpace(exePath))
            {
                key.SetValue("WindowsNotch", $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue("WindowsNotch", throwOnMissingValue: false);
            }
        }
        catch { }
    }

    public static int GetUserIdleSeconds()
    {
        var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info)) return 0;
        uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return (int)(elapsedMs / 1000);
    }

    public static bool IsForegroundWindowFullscreen(IntPtr selfHwnd)
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == selfHwnd) return false;
        if (!GetWindowRect(fg, out var r)) return false;
        var sb = new StringBuilder(64);
        GetWindowText(fg, sb, sb.Capacity);
        if (sb.ToString() == "Program Manager") return false;
        return (r.Right - r.Left) >= (int)System.Windows.SystemParameters.PrimaryScreenWidth
            && (r.Bottom - r.Top) >= (int)System.Windows.SystemParameters.PrimaryScreenHeight;
    }
}

public sealed record ParsedTodo(string Title, DateTimeOffset? DueAt, string DueLabel);

public sealed class TodoParserService
{
    public ParsedTodo Parse(string raw, DateTimeOffset now)
    {
        var text = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text))
            return new ParsedTodo(string.Empty, null, "Anytime");

        var rel = Regex.Match(text, @"\bin\s+(\d+)\s*(min(?:ute)?s?|m|hr?s?|hours?)\b", RegexOptions.IgnoreCase);
        if (rel.Success)
        {
            int qty = Math.Max(1, int.Parse(rel.Groups[1].Value));
            bool isHr = rel.Groups[2].Value.StartsWith("h", StringComparison.OrdinalIgnoreCase);
            var target = isHr ? now.AddHours(qty) : now.AddMinutes(qty);
            var clean = text.Replace(rel.Value, string.Empty).Trim();
            return new ParsedTodo(string.IsNullOrEmpty(clean) ? text : clean, target, isHr ? $"In {qty} hr" : $"In {qty} min");
        }

        bool isTomorrow = Regex.IsMatch(text, @"\btomorrow\b", RegexOptions.IgnoreCase);
        bool isTonight = Regex.IsMatch(text, @"\btonight\b", RegexOptions.IgnoreCase);
        var working = Regex.Replace(text, @"\b(tomorrow|tonight|today)\b", string.Empty, RegexOptions.IgnoreCase);

        var match = Regex.Match(working, @"\b(?:at\s+)?(\d{1,2})(?::(\d{2}))?\s*(am|pm)\b", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            int h = int.Parse(match.Groups[1].Value);
            int m = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 0;
            var mer = match.Groups[3].Value.ToLowerInvariant();
            if (mer == "pm" && h < 12) h += 12;
            if (mer == "am" && h == 12) h = 0;

            var baseDate = isTomorrow ? now.AddDays(1) : now;
            var target = new DateTimeOffset(baseDate.Year, baseDate.Month, baseDate.Day, h, m, 0, now.Offset);
            if (!isTomorrow && target <= now) target = target.AddDays(1);
            var clean = working.Replace(match.Value, string.Empty).Trim();
            var label = target.Date == now.Date ? $"Today · {target:h:mm tt}" : $"Tomorrow · {target:h:mm tt}";
            return new ParsedTodo(string.IsNullOrEmpty(clean) ? text : clean, target, label);
        }

        if (isTomorrow)
        {
            var t = new DateTimeOffset(now.AddDays(1).Year, now.AddDays(1).Month, now.AddDays(1).Day, 9, 0, 0, now.Offset);
            return new ParsedTodo(string.IsNullOrWhiteSpace(working) ? text : working.Trim(), t, "Tomorrow · 9:00 AM");
        }

        if (isTonight)
        {
            var t = new DateTimeOffset(now.Year, now.Month, now.Day, 20, 0, 0, now.Offset);
            if (t <= now) t = now.AddHours(1);
            return new ParsedTodo(string.IsNullOrWhiteSpace(working) ? text : working.Trim(), t, $"Tonight · {t:h:mm tt}");
        }

        return new ParsedTodo(text, null, "Anytime");
    }
}

public sealed class YouTubeSearchService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public async Task<List<SearchTrackResult>> SearchAsync(string query)
    {
        var results = new List<SearchTrackResult>();
        var clean = (query ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(clean)) return results;

        try
        {
            var url = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(clean)}&media=music&entity=song&limit=6";
            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return results;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("results", out var arr)) return results;

            foreach (var item in arr.EnumerateArray())
            {
                var title = item.TryGetProperty("trackName", out var t) ? t.GetString() ?? "Track" : "Track";
                var artist = item.TryGetProperty("artistName", out var a) ? a.GetString() ?? "Artist" : "Artist";
                int ms = item.TryGetProperty("trackTimeMillis", out var d) && d.TryGetInt32(out var v) ? v : 180000;
                int sec = Math.Max(30, ms / 1000);
                results.Add(new SearchTrackResult
                {
                    Title = title,
                    Artist = artist,
                    DurationLabel = $"{sec / 60}:{sec % 60:D2}",
                    YoutubeSearchUrl = $"https://www.youtube.com/results?search_query={Uri.EscapeDataString($"{title} {artist}")}",
                });
            }
        }
        catch { }

        return results;
    }
}

public sealed class UpdateService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static bool VerifySha256Hex(byte[] payload, string expectedHex)
    {
        var actual = Convert.ToHexString(SHA256.HashData(payload));
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(actual.ToLowerInvariant()),
            Encoding.ASCII.GetBytes(expectedHex.Trim().ToLowerInvariant()));
    }

    public async Task<(bool Ok, string LatestTag)> CheckLatestReleaseAsync(string repoSlug = "fatim250/NOVA-AI")
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repoSlug}/releases/latest");
            req.Headers.UserAgent.ParseAdd("WindowsNotch/3.5.0");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return (false, "v3.5.0");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "v3.5.0" : "v3.5.0";
            return (true, tag);
        }
        catch
        {
            return (false, "v3.5.0");
        }
    }
}

public sealed class ChatService { public bool RequireVoiceConfirmationBeforeSend => true; }
public sealed class ActivityTrackerService { public string ActiveSummary { get; set; } = string.Empty; }
public sealed class FileShelfService { public List<string> Items { get; } = new(); }

public sealed class BatteryPowerService
{
    public (int Percent, bool Charging, bool HasBattery) Read() => Win32Native.GetBatteryInfo();
}

public sealed class NetworkService
{
    private string _cachedSsid = "Home Wi-Fi";
    private DateTimeOffset _lastChecked = DateTimeOffset.MinValue;

    public string ActiveNetwork => GetActiveWifiName("Home Wi-Fi");

    public string GetActiveWifiName(string fallback = "Home Wi-Fi")
    {
        if ((DateTimeOffset.UtcNow - _lastChecked).TotalSeconds < 20)
            return _cachedSsid;

        _lastChecked = DateTimeOffset.UtcNow;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh.exe",
                Arguments = "wlan show interfaces",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi);
            if (proc is not null)
            {
                var output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(1200);
                var match = Regex.Match(output, @"^\s*SSID\s*:\s*(.+)$", RegexOptions.Multiline);
                if (match.Success)
                {
                    var ssid = match.Groups[1].Value.Trim();
                    if (!string.IsNullOrWhiteSpace(ssid))
                    {
                        _cachedSsid = ssid;
                        return _cachedSsid;
                    }
                }
            }
        }
        catch { }

        _cachedSsid = string.IsNullOrWhiteSpace(fallback) ? "Home Wi-Fi" : fallback;
        return _cachedSsid;
    }
}

public sealed class BrightnessVolumeService { public int Volume { get; set; } = 62; }
public sealed class PhoneLinkService { public bool IsLinked { get; set; } }

public sealed class ClapDetectionService : IDisposable
{
    public bool IsPaused { get; private set; }
    public void PauseForLock() => IsPaused = true;
    public void ResumeAfterUnlock() => IsPaused = false;
    public void Dispose() { }
}

public sealed class GestureTrackingService : IDisposable
{
    public bool IsCameraReleased { get; private set; } = true;
    public void PauseForLock() => IsCameraReleased = true;
    public void ResumeAfterUnlock() => IsCameraReleased = false;
    public void Dispose() => IsCameraReleased = true;
}

/// <summary>
/// Native Windows Voice Live engine:
/// - Instant COM SAPI.SpVoice talk-back (zero latency, purges previous utterance)
/// - WinRT SpeechRecognizer continuous dictation with live captions & echo-loop suppression
/// </summary>
public sealed class SpeechAndGeminiService : IDisposable
{
    private const int SapiSpeakAsyncPurge = 3; // SVSFlagsAsync (1) | SVSFPurgeBeforeSpeak (2)

    private object? _sapiVoice;
    private Type? _sapiVoiceType;
    private SpeechRecognizer? _recognizer;
    private DateTimeOffset _muteMicUntilUtc = DateTimeOffset.MinValue;
    private string _lastTranscript = string.Empty;
    private DateTimeOffset _lastTranscriptAtUtc = DateTimeOffset.MinValue;

    public bool IsSessionActive { get; private set; }
    public bool IsSpeakingNow => DateTimeOffset.UtcNow < _muteMicUntilUtc;

    public event Action<string>? HypothesisReceived;
    public event Action<string>? FinalTranscriptReceived;
    public event Action<bool, string>? ListeningStateChanged;

    public SpeechAndGeminiService()
    {
        InitSapi();
    }

    private void InitSapi()
    {
        try
        {
            _sapiVoiceType = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (_sapiVoiceType is not null)
            {
                _sapiVoice = Activator.CreateInstance(_sapiVoiceType);
                if (_sapiVoice is not null)
                {
                    _sapiVoiceType.InvokeMember("Rate", BindingFlags.SetProperty, null, _sapiVoice, new object[] { 1 });
                    _sapiVoiceType.InvokeMember("Volume", BindingFlags.SetProperty, null, _sapiVoice, new object[] { 96 });
                }
            }
        }
        catch
        {
            _sapiVoice = null;
        }
    }

    public void Speak(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        int wordCount = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        double estSeconds = Math.Clamp(wordCount * 0.42 + 0.9, 1.4, 9.0);
        _muteMicUntilUtc = DateTimeOffset.UtcNow.AddSeconds(estSeconds);

        try
        {
            if (_sapiVoice is null) InitSapi();
            if (_sapiVoice is not null && _sapiVoiceType is not null)
            {
                _sapiVoiceType.InvokeMember(
                    "Speak",
                    BindingFlags.InvokeMethod,
                    null,
                    _sapiVoice,
                    new object[] { text, SapiSpeakAsyncPurge });
            }
        }
        catch
        {
            // Ignore audio device contention errors
        }
    }

    public void StopSpeaking()
    {
        _muteMicUntilUtc = DateTimeOffset.MinValue;
        try
        {
            if (_sapiVoice is not null && _sapiVoiceType is not null)
            {
                _sapiVoiceType.InvokeMember(
                    "Speak",
                    BindingFlags.InvokeMethod,
                    null,
                    _sapiVoice,
                    new object[] { string.Empty, SapiSpeakAsyncPurge });
            }
        }
        catch { }
    }

    public async Task<(bool Started, string Message)> StartListeningAsync()
    {
        if (IsSessionActive)
            return (true, "Voice Live already listening.");

        try
        {
            CleanupRecognizer();
            _recognizer = new SpeechRecognizer();
            var compile = await _recognizer.CompileConstraintsAsync();
            if (compile.Status != SpeechRecognitionResultStatus.Success)
            {
                CleanupRecognizer();
                return (false, "Speech grammar compile failed");
            }

            _recognizer.HypothesisGenerated += OnHypothesisGenerated;
            _recognizer.ContinuousRecognitionSession.ResultGenerated += OnResultGenerated;
            _recognizer.ContinuousRecognitionSession.Completed += OnSessionCompleted;

            await _recognizer.ContinuousRecognitionSession.StartAsync();
            IsSessionActive = true;
            ListeningStateChanged?.Invoke(true, "Listening...");
            return (true, "Voice Live active");
        }
        catch (Exception ex)
        {
            CleanupRecognizer();
            IsSessionActive = false;
            ListeningStateChanged?.Invoke(false, "Voice Live");
            return (false, ex.Message);
        }
    }

    public async Task StopListeningAsync()
    {
        IsSessionActive = false;
        try
        {
            if (_recognizer is not null)
            {
                await _recognizer.ContinuousRecognitionSession.StopAsync();
            }
        }
        catch { }
        CleanupRecognizer();
        ListeningStateChanged?.Invoke(false, "Voice Live");
    }

    private void OnHypothesisGenerated(SpeechRecognizer sender, SpeechRecognitionHypothesisGeneratedEventArgs args)
    {
        if (!IsSessionActive || IsSpeakingNow) return;
        var text = args.Hypothesis?.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(text))
        {
            HypothesisReceived?.Invoke(text);
        }
    }

    private void OnResultGenerated(SpeechContinuousRecognitionSession sender, SpeechContinuousRecognitionResultGeneratedEventArgs args)
    {
        if (!IsSessionActive || IsSpeakingNow) return;
        if (args.Result is null || args.Result.Confidence == SpeechRecognitionConfidence.Rejected) return;

        var text = args.Result.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;

        var now = DateTimeOffset.UtcNow;
        if (string.Equals(text, _lastTranscript, StringComparison.OrdinalIgnoreCase) &&
            (now - _lastTranscriptAtUtc).TotalSeconds < 3.5)
        {
            return;
        }

        _lastTranscript = text;
        _lastTranscriptAtUtc = now;
        FinalTranscriptReceived?.Invoke(text);
    }

    private void OnSessionCompleted(SpeechContinuousRecognitionSession sender, SpeechContinuousRecognitionCompletedEventArgs args)
    {
        if (IsSessionActive)
        {
            IsSessionActive = false;
            ListeningStateChanged?.Invoke(false, "Voice Live");
        }
    }

    private void CleanupRecognizer()
    {
        if (_recognizer is null) return;
        try
        {
            _recognizer.HypothesisGenerated -= OnHypothesisGenerated;
            _recognizer.ContinuousRecognitionSession.ResultGenerated -= OnResultGenerated;
            _recognizer.ContinuousRecognitionSession.Completed -= OnSessionCompleted;
            _recognizer.Dispose();
        }
        catch { }
        _recognizer = null;
    }

    public void StopForLock()
    {
        IsSessionActive = false;
        StopSpeaking();
        CleanupRecognizer();
        ListeningStateChanged?.Invoke(false, "Voice Live");
    }

    public void Dispose()
    {
        StopForLock();
        if (_sapiVoice is not null)
        {
            try { Marshal.FinalReleaseComObject(_sapiVoice); } catch { }
            _sapiVoice = null;
        }
    }
}
