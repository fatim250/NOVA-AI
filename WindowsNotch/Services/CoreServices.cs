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
    public const int TalkHotkeyId = 0x5441;
    public const int WritingFixHotkeyId = 0x4741;
    private const uint ModControl = 0x0002;
    private const uint ModAlt = 0x0001;
    private const uint ModShift = 0x0004;
    private const uint VkP = 0x50;
    private const uint VkT = 0x54;
    private const uint VkG = 0x47;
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
    public static void RegisterTalkHotkey(IntPtr hwnd) => RegisterHotKey(hwnd, TalkHotkeyId, ModControl | ModAlt, VkT);
    public static void UnregisterTalkHotkey(IntPtr hwnd) => UnregisterHotKey(hwnd, TalkHotkeyId);
    public static void RegisterWritingFixHotkey(IntPtr hwnd) => RegisterHotKey(hwnd, WritingFixHotkeyId, ModControl | ModShift, VkG);
    public static void UnregisterWritingFixHotkey(IntPtr hwnd) => UnregisterHotKey(hwnd, WritingFixHotkeyId);

    public static void SendVirtualKey(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, KeyEventFKeyUp, UIntPtr.Zero);
    }

    public static void SendCtrlC()
    {
        const byte vkControl = 0x11;
        const byte vkC = 0x43;
        keybd_event(vkControl, 0, 0, UIntPtr.Zero);
        keybd_event(vkC, 0, 0, UIntPtr.Zero);
        keybd_event(vkC, 0, KeyEventFKeyUp, UIntPtr.Zero);
        keybd_event(vkControl, 0, KeyEventFKeyUp, UIntPtr.Zero);
    }

    public static void SendCtrlV()
    {
        const byte vkControl = 0x11;
        const byte vkV = 0x56;
        keybd_event(vkControl, 0, 0, UIntPtr.Zero);
        keybd_event(vkV, 0, 0, UIntPtr.Zero);
        keybd_event(vkV, 0, KeyEventFKeyUp, UIntPtr.Zero);
        keybd_event(vkControl, 0, KeyEventFKeyUp, UIntPtr.Zero);
    }

    public static void SendEnter()
    {
        const byte vkReturn = 0x0D;
        keybd_event(vkReturn, 0, 0, UIntPtr.Zero);
        keybd_event(vkReturn, 0, KeyEventFKeyUp, UIntPtr.Zero);
    }

    public static IntPtr GetForegroundWindowHandle() => GetForegroundWindow();

    public static void FocusWindowHandle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            ShowWindow(hwnd, SwRestore);
            SetForegroundWindow(hwnd);
        }
        catch { }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int width, int height, IntPtr hdcSrc, int xSrc, int ySrc, int rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);

    /// <summary>
    /// Captures a targeted JPEG screenshot of a specific top-level window (pure Win32 GDI + WPF Imaging)
    /// for Gemini Vision fallback when CDP is unavailable.
    /// </summary>
    public static byte[]? CaptureWindowJpegBytes(IntPtr hwnd, int jpegQuality = 68)
    {
        if (hwnd == IntPtr.Zero) return null;
        if (!GetWindowRect(hwnd, out var rect)) return null;
        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        if (width < 80 || height < 80 || width > 4096 || height > 4096) return null;

        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;
        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return null;
            memDc = CreateCompatibleDC(screenDc);
            hBitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (hBitmap == IntPtr.Zero) return null;

            oldObj = SelectObject(memDc, hBitmap);
            const int srccopy = 0x00CC0020;
            if (!BitBlt(memDc, 0, 0, width, height, screenDc, rect.Left, rect.Top, srccopy))
                return null;

            var bmpSource = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                System.Windows.Int32Rect.Empty,
                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            bmpSource.Freeze();

            var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder
            {
                QualityLevel = Math.Clamp(jpegQuality, 35, 90),
            };
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmpSource));
            using var ms = new System.IO.MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldObj);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static (string ProcessName, string WindowTitle, IntPtr Handle) GetForegroundAppSummary(IntPtr selfHwnd)
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == selfHwnd) return ("Desktop", string.Empty, IntPtr.Zero);
            int len = GetWindowTextLength(fg);
            var sb = new StringBuilder(Math.Max(1, len + 1));
            if (len > 0) GetWindowText(fg, sb, sb.Capacity);
            GetWindowThreadProcessId(fg, out uint pid);
            string procName = "Desktop";
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
            }
            catch { }
            return (procName, sb.ToString().Trim(), fg);
        }
        catch
        {
            return ("Desktop", string.Empty, IntPtr.Zero);
        }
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
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
            }
            catch { }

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
            req.Headers.UserAgent.ParseAdd("WindowsNotch/3.6.0");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return (false, "v3.6.0");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "v3.6.0" : "v3.6.0";
            return (true, tag);
        }
        catch
        {
            return (false, "v3.6.0");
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
    private volatile string _cachedSsid = "Home Wi-Fi";
    private DateTimeOffset _lastChecked = DateTimeOffset.MinValue;
    private int _refreshing;

    public string ActiveNetwork => GetActiveWifiName("Home Wi-Fi");

    public string GetActiveWifiName(string fallback = "Home Wi-Fi")
    {
        if ((DateTimeOffset.UtcNow - _lastChecked).TotalSeconds >= 20)
        {
            _ = GetActiveWifiNameAsync(fallback);
        }
        return string.IsNullOrWhiteSpace(_cachedSsid)
            ? (string.IsNullOrWhiteSpace(fallback) ? "Home Wi-Fi" : fallback)
            : _cachedSsid;
    }

    public async Task<string> GetActiveWifiNameAsync(string fallback = "Home Wi-Fi")
    {
        if ((DateTimeOffset.UtcNow - _lastChecked).TotalSeconds < 20)
            return _cachedSsid;

        if (System.Threading.Interlocked.Exchange(ref _refreshing, 1) == 1)
            return _cachedSsid;

        _lastChecked = DateTimeOffset.UtcNow;
        try
        {
            var resolved = await Task.Run(() =>
            {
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
                        var readTask = proc.StandardOutput.ReadToEndAsync();
                        if (readTask.Wait(1200))
                        {
                            var match = Regex.Match(readTask.Result, @"^\s*SSID\s*:\s*(.+)$", RegexOptions.Multiline);
                            if (match.Success)
                            {
                                var ssid = match.Groups[1].Value.Trim();
                                if (!string.IsNullOrWhiteSpace(ssid)) return ssid;
                            }
                        }
                        else
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                        }
                    }
                }
                catch { }
                return string.Empty;
            });

            if (!string.IsNullOrWhiteSpace(resolved))
            {
                _cachedSsid = resolved;
                return _cachedSsid;
            }
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _refreshing, 0);
        }

        if (string.IsNullOrWhiteSpace(_cachedSsid))
        {
            _cachedSsid = string.IsNullOrWhiteSpace(fallback) ? "Home Wi-Fi" : fallback;
        }
        return _cachedSsid;
    }
}

public sealed class BrightnessVolumeService { public int Volume { get; set; } = 62; }

public enum ClapActionKind { DoubleClap = 2, TripleClap = 3, QuadClap = 4 }

/// <summary>
/// Local-only transient clap sequence classifier (2 claps = Lock/Cancel, 3 claps = Restart,
/// 4 claps = Start/Stop Gemini Live when key is set OR toggle speaking voice when no key is set;
/// 5+ claps rejected as applause; suppressed whenever Notch is speaking or PC is locked).
/// </summary>
public sealed class ClapDetectionService : IDisposable
{
    private const long MinGapMs = 130;
    private const long MaxGapMs = 780;
    private const long SettleWindowMs = 680;
    private const int ApplauseRejectCount = 5;

    private readonly List<long> _timestamps = new();
    public bool IsPaused { get; private set; }
    public Func<bool>? IsSuppressed { get; set; }
    public event Action<ClapActionKind>? ClapDetected;

    public void PauseForLock()
    {
        IsPaused = true;
        _timestamps.Clear();
    }

    public void ResumeAfterUnlock() => IsPaused = false;

    public void RecordImpulse(long nowMs)
    {
        if (IsPaused || (IsSuppressed?.Invoke() == true))
        {
            _timestamps.Clear();
            return;
        }

        if (_timestamps.Count > 0)
        {
            long delta = nowMs - _timestamps[^1];
            if (delta < MinGapMs) return;
            if (delta > MaxGapMs) _timestamps.Clear();
        }
        _timestamps.Add(nowMs);
    }

    public void Evaluate(long nowMs)
    {
        if (_timestamps.Count == 0) return;
        if (IsPaused || (IsSuppressed?.Invoke() == true))
        {
            _timestamps.Clear();
            return;
        }

        if (nowMs - _timestamps[^1] < SettleWindowMs) return;

        int count = _timestamps.Count;
        _timestamps.Clear();
        if (count >= ApplauseRejectCount) return;

        if (count == 2) ClapDetected?.Invoke(ClapActionKind.DoubleClap);
        else if (count == 3) ClapDetected?.Invoke(ClapActionKind.TripleClap);
        else if (count == 4) ClapDetected?.Invoke(ClapActionKind.QuadClap);
    }

    public void TriggerManual(ClapActionKind kind)
    {
        if (IsPaused || (IsSuppressed?.Invoke() == true)) return;
        ClapDetected?.Invoke(kind);
    }

    public void Dispose() => _timestamps.Clear();
}

public sealed class GestureTrackingService : IDisposable
{
    public bool IsCameraReleased { get; private set; } = true;
    public void PauseForLock() => IsCameraReleased = true;
    public void ResumeAfterUnlock() => IsCameraReleased = false;
    public void Dispose() => IsCameraReleased = true;
}

/// <summary>
/// Native Windows In-App Voice Engine (Zero Windows Voice Typing / Win+H popups):
/// - Independent COM SAPI.SpVoice TTS talk-back with automatic best-voice selection
///   (works anytime without turning on any microphone)
/// - Tier 1: Built-in offline Windows System.Speech Recognition (hidden STA worker,
///   high-accuracy Notch Command Grammar + Dictation, no Online Speech privacy blocker)
/// - Tier 2: WinRT SpeechRecognizer automatic in-app fallback
/// - Built-in acoustic echo-loop suppression while Notch is speaking
/// </summary>
public sealed class SpeechAndGeminiService : IDisposable
{
    private const int SapiSpeakAsyncPurge = 3; // SVSFlagsAsync (1) | SVSFPurgeBeforeSpeak (2)

    private object? _sapiVoice;
    private Type? _sapiVoiceType;
    private readonly System.Collections.Concurrent.BlockingCollection<Action> _sapiQueue = new(16);
    private System.Threading.Thread? _sapiThread;
    private volatile bool _sapiDisposed;
    private SpeechRecognizer? _winRtRecognizer;
    private Process? _offlineRecoProcess;
    private DateTimeOffset _muteMicUntilUtc = DateTimeOffset.MinValue;
    private string _lastTranscript = string.Empty;
    private DateTimeOffset _lastTranscriptAtUtc = DateTimeOffset.MinValue;

    public bool IsSessionActive { get; private set; }
    public bool IsSpeakingNow => DateTimeOffset.UtcNow < _muteMicUntilUtc;
    public string ActiveEngineName { get; private set; } = "In-App Voice";

    public event Action<string>? HypothesisReceived;
    public event Action<string>? FinalTranscriptReceived;
    public event Action<bool, string>? ListeningStateChanged;

    public SpeechAndGeminiService()
    {
        // Defer SAPI COM initialization lazily onto a dedicated background STA worker so startup NEVER blocks the UI thread.
    }

    private void EnsureSapiWorkerStarted()
    {
        if (_sapiDisposed || _sapiThread is not null) return;
        lock (_sapiQueue)
        {
            if (_sapiDisposed || _sapiThread is not null) return;
            _sapiThread = new System.Threading.Thread(SapiWorkerLoop)
            {
                IsBackground = true,
                Name = "WindowsNotch.SapiStaWorker"
            };
            _sapiThread.SetApartmentState(System.Threading.ApartmentState.STA);
            _sapiThread.Start();
        }
    }

    private void SapiWorkerLoop()
    {
        try
        {
            foreach (var work in _sapiQueue.GetConsumingEnumerable())
            {
                if (_sapiDisposed) break;
                try { work(); } catch { }
            }
        }
        catch { }
        finally
        {
            if (_sapiVoice is not null)
            {
                try { Marshal.FinalReleaseComObject(_sapiVoice); } catch { }
                _sapiVoice = null;
            }
        }
    }

    private void EnqueueSapiWork(Action work)
    {
        if (_sapiDisposed) return;
        EnsureSapiWorkerStarted();
        try { _sapiQueue.TryAdd(work); } catch { }
    }

    private void InitSapiOnWorker()
    {
        if (_sapiVoice is not null) return;
        try
        {
            _sapiVoiceType = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (_sapiVoiceType is not null)
            {
                _sapiVoice = Activator.CreateInstance(_sapiVoiceType);
                if (_sapiVoice is not null)
                {
                    TrySelectPreferredSapiVoice();
                    _sapiVoiceType.InvokeMember("Rate", BindingFlags.SetProperty, null, _sapiVoice, new object[] { 1 });
                    _sapiVoiceType.InvokeMember("Volume", BindingFlags.SetProperty, null, _sapiVoice, new object[] { 100 });
                }
            }
        }
        catch
        {
            _sapiVoice = null;
        }
    }

    private void TrySelectPreferredSapiVoice()
    {
        if (_sapiVoice is null || _sapiVoiceType is null) return;
        try
        {
            var voices = _sapiVoiceType.InvokeMember("GetVoices", BindingFlags.InvokeMethod, null, _sapiVoice, null);
            if (voices is null) return;
            var voicesType = voices.GetType();
            int count = Convert.ToInt32(voicesType.InvokeMember("Count", BindingFlags.GetProperty, null, voices, null));

            string[] preferred = { "aria", "jenny", "guy", "zira", "mark", "david" };
            object? bestToken = null;
            int bestRank = int.MaxValue;

            for (int i = 0; i < count; i++)
            {
                var token = voicesType.InvokeMember("Item", BindingFlags.InvokeMethod, null, voices, new object[] { i });
                if (token is null) continue;
                var descObj = token.GetType().InvokeMember("GetDescription", BindingFlags.InvokeMethod, null, token, null);
                var desc = (descObj?.ToString() ?? string.Empty).ToLowerInvariant();
                for (int r = 0; r < preferred.Length; r++)
                {
                    if (desc.Contains(preferred[r]) && r < bestRank)
                    {
                        bestRank = r;
                        bestToken = token;
                        break;
                    }
                }
            }

            if (bestToken is not null)
            {
                _sapiVoiceType.InvokeMember("Voice", BindingFlags.SetProperty, null, _sapiVoice, new object[] { bestToken });
            }
        }
        catch
        {
            // Keep default Windows SAPI voice cleanly
        }
    }

    public void Speak(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || _sapiDisposed) return;

        int wordCount = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        double estSeconds = Math.Clamp(wordCount * 0.42 + 0.9, 1.4, 10.0);
        _muteMicUntilUtc = DateTimeOffset.UtcNow.AddSeconds(estSeconds);

        EnqueueSapiWork(() =>
        {
            InitSapiOnWorker();
            if (_sapiVoice is not null && _sapiVoiceType is not null)
            {
                _sapiVoiceType.InvokeMember(
                    "Speak",
                    BindingFlags.InvokeMethod,
                    null,
                    _sapiVoice,
                    new object[] { text, SapiSpeakAsyncPurge });
            }
        });
    }

    public void StopSpeaking()
    {
        _muteMicUntilUtc = DateTimeOffset.MinValue;
        if (_sapiThread is null || _sapiDisposed) return;
        EnqueueSapiWork(() =>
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
        });
    }

    public async Task<(bool Started, string Message)> StartListeningAsync()
    {
        if (IsSessionActive)
            return (true, $"Voice Live already listening ({ActiveEngineName}).");

        // Tier 1: Local offline Windows System.Speech engine (no Win+H popup, no Online Speech privacy blocker)
        var offline = await TryStartOfflineSpeechWorkerAsync();
        if (offline.Started)
        {
            IsSessionActive = true;
            ActiveEngineName = "Offline In-App Speech";
            ListeningStateChanged?.Invoke(true, "Listening...");
            return (true, ActiveEngineName);
        }

        // Tier 2: In-app WinRT SpeechRecognizer fallback (still 100% inside Notch, never opens Win+H)
        try
        {
            CleanupWinRtRecognizer();
            _winRtRecognizer = new SpeechRecognizer();
            var compile = await _winRtRecognizer.CompileConstraintsAsync();
            if (compile.Status != SpeechRecognitionResultStatus.Success)
            {
                CleanupWinRtRecognizer();
                return (false, offline.Message);
            }

            _winRtRecognizer.HypothesisGenerated += OnHypothesisGenerated;
            _winRtRecognizer.ContinuousRecognitionSession.ResultGenerated += OnResultGenerated;
            _winRtRecognizer.ContinuousRecognitionSession.Completed += OnSessionCompleted;

            await _winRtRecognizer.ContinuousRecognitionSession.StartAsync();
            IsSessionActive = true;
            ActiveEngineName = "WinRT In-App Speech";
            ListeningStateChanged?.Invoke(true, "Listening...");
            return (true, ActiveEngineName);
        }
        catch (Exception ex)
        {
            CleanupWinRtRecognizer();
            IsSessionActive = false;
            ListeningStateChanged?.Invoke(false, "Voice Live");
            return (false, string.IsNullOrWhiteSpace(offline.Message) ? ex.Message : offline.Message);
        }
    }

    private async Task<(bool Started, string Message)> TryStartOfflineSpeechWorkerAsync()
    {
        try
        {
            CleanupOfflineWorker();

            const string script = """
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Speech
$engine = $null
try {
  $engine = New-Object System.Speech.Recognition.SpeechRecognitionEngine([System.Globalization.CultureInfo]::CurrentUICulture)
} catch {
  $engine = New-Object System.Speech.Recognition.SpeechRecognitionEngine
}
$choices = New-Object System.Speech.Recognition.Choices
$phrases = @(
  'hello', 'hi', 'hey notch', 'hey jango', 'how are you',
  'good morning', 'good evening', 'what time is it', 'what day is it',
  'status briefing', 'read status', 'battery status', 'battery',
  'play music', 'pause music', 'play', 'pause', 'next song', 'previous song',
  'mute', 'unmute', 'volume up', 'volume down', 'wifi',
  'captions on', 'captions off', 'roam', 'dock',
  'take a break', 'privacy mode', 'standby', 'lock computer',
  'open media', 'open apps', 'open shelf', 'open control', 'open chats',
  'open search', 'open activity', 'open alerts', 'open todo',
  'stop listening', 'stop speaking', 'quiet'
)
$choices.Add([string[]]$phrases)
$gb = New-Object System.Speech.Recognition.GrammarBuilder
$gb.Culture = $engine.RecognizerInfo.Culture
$gb.Append($choices)
$cmdGrammar = New-Object System.Speech.Recognition.Grammar($gb)
$cmdGrammar.Name = 'NotchCommands'
$cmdGrammar.Priority = 127
$engine.LoadGrammar($cmdGrammar)
try {
  $dict = New-Object System.Speech.Recognition.DictationGrammar
  $dict.Name = 'Dictation'
  $engine.LoadGrammar($dict)
} catch {}
$engine.SetInputToDefaultAudioDevice()
$null = Register-ObjectEvent -InputObject $engine -EventName SpeechHypothesized -SourceIdentifier 'Hyp'
$null = Register-ObjectEvent -InputObject $engine -EventName SpeechRecognized -SourceIdentifier 'Fin'
$engine.RecognizeAsync([System.Speech.Recognition.RecognizeMode]::Multiple)
[Console]::Out.WriteLine('READY')
[Console]::Out.Flush()
try {
  while ($true) {
    $ev = Wait-Event -Timeout 1
    if ($null -ne $ev) {
      $id = $ev.SourceIdentifier
      $res = $ev.SourceEventArgs.Result
      if ($null -ne $res -and -not [string]::IsNullOrWhiteSpace($res.Text)) {
        if ($id -eq 'Hyp') {
          [Console]::Out.WriteLine("HYP:$($res.Text)")
          [Console]::Out.Flush()
        } elseif ($id -eq 'Fin' -and $res.Confidence -ge 0.45) {
          [Console]::Out.WriteLine("FIN:$($res.Text)")
          [Console]::Out.Flush()
        }
      }
      Remove-Event -EventIdentifier $ev.EventIdentifier -ErrorAction SilentlyContinue
    }
  }
} finally {
  try { $engine.RecognizeAsyncCancel() } catch {}
  try { $engine.Dispose() } catch {}
}
""";

            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var readyTcs = new TaskCompletionSource<(bool Ok, string Error)>(TaskCreationOptions.RunContinuationsAsynchronously);
            var stderrBuf = new StringBuilder();

            proc.OutputDataReceived += (_, e) =>
            {
                var line = e.Data;
                if (string.IsNullOrWhiteSpace(line)) return;

                if (line == "READY")
                {
                    readyTcs.TrySetResult((true, string.Empty));
                    return;
                }

                if (!IsSessionActive || IsSpeakingNow) return;

                if (line.StartsWith("HYP:", StringComparison.Ordinal))
                {
                    var partial = line[4..].Trim();
                    if (!string.IsNullOrWhiteSpace(partial))
                    {
                        HypothesisReceived?.Invoke(partial);
                    }
                }
                else if (line.StartsWith("FIN:", StringComparison.Ordinal))
                {
                    EmitDedupedFinal(line[4..].Trim());
                }
            };

            proc.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    stderrBuf.AppendLine(e.Data);
                }
            };

            proc.Exited += (_, _) =>
            {
                readyTcs.TrySetResult((false, stderrBuf.ToString().Trim()));
                if (IsSessionActive && ReferenceEquals(_offlineRecoProcess, proc))
                {
                    IsSessionActive = false;
                    ListeningStateChanged?.Invoke(false, "Voice Live");
                }
            };

            if (!proc.Start())
            {
                proc.Dispose();
                return (false, "Could not launch offline speech worker.");
            }

            _offlineRecoProcess = proc;
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            var completed = await Task.WhenAny(readyTcs.Task, Task.Delay(5500));
            if (completed == readyTcs.Task && readyTcs.Task.Result.Ok)
            {
                return (true, string.Empty);
            }

            var err = completed == readyTcs.Task ? readyTcs.Task.Result.Error : "Offline speech worker timed out.";
            CleanupOfflineWorker();
            return (false, err);
        }
        catch (Exception ex)
        {
            CleanupOfflineWorker();
            return (false, ex.Message);
        }
    }

    public async Task StopListeningAsync()
    {
        IsSessionActive = false;
        CleanupOfflineWorker();
        try
        {
            if (_winRtRecognizer is not null)
            {
                await _winRtRecognizer.ContinuousRecognitionSession.StopAsync();
            }
        }
        catch { }
        CleanupWinRtRecognizer();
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

        EmitDedupedFinal(args.Result.Text?.Trim() ?? string.Empty);
    }

    private void EmitDedupedFinal(string text)
    {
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

    private void CleanupOfflineWorker()
    {
        if (_offlineRecoProcess is null) return;
        var proc = _offlineRecoProcess;
        _offlineRecoProcess = null;
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch { }
        try { proc.Dispose(); } catch { }
    }

    private void CleanupWinRtRecognizer()
    {
        if (_winRtRecognizer is null) return;
        try
        {
            _winRtRecognizer.HypothesisGenerated -= OnHypothesisGenerated;
            _winRtRecognizer.ContinuousRecognitionSession.ResultGenerated -= OnResultGenerated;
            _winRtRecognizer.ContinuousRecognitionSession.Completed -= OnSessionCompleted;
            _winRtRecognizer.Dispose();
        }
        catch { }
        _winRtRecognizer = null;
    }

    public void StopForLock()
    {
        IsSessionActive = false;
        StopSpeaking();
        CleanupOfflineWorker();
        CleanupWinRtRecognizer();
        ListeningStateChanged?.Invoke(false, "Voice Live");
    }

    public void Dispose()
    {
        StopForLock();
        _sapiDisposed = true;
        try { _sapiQueue.CompleteAdding(); } catch { }
    }
}
