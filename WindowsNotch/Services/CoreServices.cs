using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Media.Control;

namespace WindowsNotch.Services;

public sealed class AppSettings
{
    public bool StartWithWindows { get; set; } = false;
    public bool HideInFullscreen { get; set; } = true;
    public bool HandGesturesEnabled { get; set; } = false;
    public bool ClapControlsEnabled { get; set; } = true;
    public bool HealthyBreaksEnabled { get; set; } = true;
    public int BreakIntervalMinutes { get; set; } = 45;
    public int BreakDurationSeconds { get; set; } = 180;
    public bool VoiceAssistantEnabled { get; set; } = true;
    public bool TtsVoiceEnabled { get; set; } = true;
    public bool QuietVoiceDuringMusic { get; set; } = true;
    public bool DuckMediaDuringSpeech { get; set; } = true;
    public bool StandbyPrivacyEnabled { get; set; } = true;
    public int StandbyIdleSeconds { get; set; } = 300;
    public bool AutoUpdatesEnabled { get; set; } = true;
    public bool GpuAcceleratedJango { get; set; } = true;
    public int Volume { get; set; } = 72;
}

public sealed class ShelfEntryRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "file"; // file | folder | text
    public string Name { get; set; } = string.Empty;
    public string PathOrContent { get; set; } = string.Empty;
    public string AddedAt { get; set; } = DateTime.Now.ToString("HH:mm");
}

public sealed class TodoItemRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset? DueAt { get; set; }
    public string DueLabel { get; set; } = "Anytime";
    public bool Completed { get; set; }
    public bool Reminded { get; set; }
}

public sealed class OpenAppWindowInfo
{
    public IntPtr Handle { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public bool IsForeground { get; set; }
}

public sealed class MediaSessionSnapshot
{
    public bool HasSession { get; set; }
    public bool IsPlaying { get; set; }
    public string Title { get; set; } = "No media playing";
    public string Artist { get; set; } = "Start Spotify, YouTube, or Search tab";
    public string SourceApp { get; set; } = "Windows Media";
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; } = 180;
}

public sealed class SearchTrackResult
{
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string DurationLabel { get; set; } = "3:00";
    public string YoutubeSearchUrl { get; set; } = string.Empty;
}

public sealed class AlertEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Source { get; set; } = "Windows Notch";
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Timestamp { get; set; } = DateTime.Now.ToString("HH:mm");
    public bool Unread { get; set; } = true;
    public string? TodoId { get; set; }
}

/// <summary>
/// Persists settings, shelf items, and to-dos locally under %APPDATA%\WindowsNotch,
/// preserving user data safely across updates.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public string DataDirectory { get; }
    public AppSettings Current { get; private set; }
    public List<ShelfEntryRecord> Shelf { get; private set; }
    public List<TodoItemRecord> Todos { get; private set; }

    public SettingsStore()
    {
        DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WindowsNotch");
        Directory.CreateDirectory(DataDirectory);
        Current = LoadJson("settings.json", new AppSettings());
        Shelf = LoadJson("shelf.json", new List<ShelfEntryRecord>());
        Todos = LoadJson("todos.json", CreateStarterTodos());
    }

    private static List<TodoItemRecord> CreateStarterTodos() => new()
    {
        new TodoItemRecord
        {
            Title = "Explore Windows Notch tabs & drag a file onto Shelf",
            DueAt = DateTimeOffset.Now.AddHours(1),
            DueLabel = "In 1 hr",
            Completed = false,
        }
    };

    private T LoadJson<T>(string fileName, T fallback)
    {
        var path = Path.Combine(DataDirectory, fileName);
        if (!File.Exists(path)) return fallback;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)) ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private void SaveJson<T>(string fileName, T data)
    {
        try
        {
            var path = Path.Combine(DataDirectory, fileName);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, JsonOpts), Encoding.UTF8);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Safe atomic persistence fallback
        }
    }

    public void Save() => SaveJson("settings.json", Current);
    public void SaveShelf() => SaveJson("shelf.json", Shelf);
    public void SaveTodos() => SaveJson("todos.json", Todos);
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
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    public static Point GetCursorScreenPosition() => GetCursorPos(out var pt) ? pt : default;
    public static void RegisterPrivacyHotkey(IntPtr hwnd) => RegisterHotKey(hwnd, PrivacyHotkeyId, ModControl | ModAlt, VkP);
    public static void UnregisterPrivacyHotkey(IntPtr hwnd) => UnregisterHotKey(hwnd, PrivacyHotkeyId);

    public static void SendVirtualKey(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, KeyEventFKeyUp, UIntPtr.Zero);
    }

    public static void PutPcToSleep()
    {
        try { SetSuspendState(false, false, false); } catch { }
    }

    public static (int Percent, bool Charging, bool HasBattery) GetBatteryInfo()
    {
        if (!GetSystemPowerStatus(out var st))
            return (100, true, false);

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

    public static void EnableRoundedCorners(IntPtr hwnd)
    {
        try { int v = 2; DwmSetWindowAttribute(hwnd, 33, ref v, sizeof(int)); } catch { }
    }

    public static void EnableSmokedGlassBlur(IntPtr hwnd)
    {
        try { int v = 3; DwmSetWindowAttribute(hwnd, 38, ref v, sizeof(int)); } catch { }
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

/// <summary>
/// Live Windows System Media Transport Controls (SMTC) bridge (Spotify, Chrome, YouTube, Edge, VLC).
/// </summary>
public sealed class MediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    public bool IsPlaying { get; set; }
    public MediaSessionSnapshot Latest { get; private set; } = new();

    public async Task<MediaSessionSnapshot> PollAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is null)
            {
                IsPlaying = false;
                Latest = new MediaSessionSnapshot();
                return Latest;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            bool playing = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            IsPlaying = playing;

            double duration = Math.Max(30, timeline.EndTime.TotalSeconds - timeline.StartTime.TotalSeconds);
            double pos = Math.Clamp(timeline.Position.TotalSeconds - timeline.StartTime.TotalSeconds, 0, duration);

            Latest = new MediaSessionSnapshot
            {
                HasSession = true,
                IsPlaying = playing,
                Title = string.IsNullOrWhiteSpace(props?.Title) ? "Playing Media" : props.Title,
                Artist = string.IsNullOrWhiteSpace(props?.Artist) ? "Unknown Artist" : props.Artist,
                SourceApp = FormatSourceApp(session.SourceAppUserModelId),
                PositionSeconds = pos,
                DurationSeconds = duration,
            };
            return Latest;
        }
        catch
        {
            return Latest;
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is not null)
            {
                await session.TryTogglePlayPauseAsync();
                return;
            }
        }
        catch { }
        Win32Native.SendVirtualKey(Win32Native.VkMediaPlayPause);
    }

    public async Task NextAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is not null) { await session.TrySkipNextAsync(); return; }
        }
        catch { }
        Win32Native.SendVirtualKey(Win32Native.VkMediaNextTrack);
    }

    public async Task PreviousAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is not null) { await session.TrySkipPreviousAsync(); return; }
        }
        catch { }
        Win32Native.SendVirtualKey(Win32Native.VkMediaPrevTrack);
    }

    private static string FormatSourceApp(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "System Audio";
        var lower = aumid.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("chrome")) return "Google Chrome";
        if (lower.Contains("edge")) return "Microsoft Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("vlc")) return "VLC";
        return aumid.Split('!').FirstOrDefault()?.Split('.').LastOrDefault() ?? "Media";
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

        // Relative offset: "in 15m", "in 20 minutes", "in 2 hours"
        var rel = Regex.Match(text, @"\bin\s+(\d+)\s*(min(?:ute)?s?|m|hr?s?|hours?)\b", RegexOptions.IgnoreCase);
        if (rel.Success)
        {
            int qty = Math.Max(1, int.Parse(rel.Groups[1].Value));
            bool isHr = rel.Groups[2].Value.StartsWith("h", StringComparison.OrdinalIgnoreCase);
            var target = isHr ? now.AddHours(qty) : now.AddMinutes(qty);
            var clean = text.Replace(rel.Value, string.Empty).Trim();
            return new ParsedTodo(string.IsNullOrEmpty(clean) ? text : clean, target, isHr ? $"In {qty} hr" : $"In {qty} min");
        }

        // Day keywords + optional clock time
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
            req.Headers.UserAgent.ParseAdd("WindowsNotch/3.4.0");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return (false, "v3.4.0");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "v3.4.0" : "v3.4.0";
            return (true, tag);
        }
        catch
        {
            return (false, "v3.4.0");
        }
    }
}

public sealed class LyricsService { public string CurrentLine { get; set; } = string.Empty; }
public sealed class NotificationService
{
    public List<AlertEntry> History { get; } = new();
    public AlertEntry Enqueue(string title, string body, string source, string? todoId = null)
    {
        var entry = new AlertEntry { Title = title, Body = body, Source = source, TodoId = todoId };
        History.Insert(0, entry);
        if (History.Count > 30) History.RemoveAt(History.Count - 1);
        return entry;
    }
}
public sealed class ChatService { public bool RequireVoiceConfirmationBeforeSend => true; }
public sealed class ActivityTrackerService { public string ActiveSummary { get; set; } = string.Empty; }
public sealed class FileShelfService { public List<string> Items { get; } = new(); }
public sealed class BatteryPowerService
{
    public (int Percent, bool Charging, bool HasBattery) Read() => Win32Native.GetBatteryInfo();
}
public sealed class NetworkService { public string ActiveNetwork => "Connected"; }
public sealed class BrightnessVolumeService { public int Volume { get; set; } = 72; }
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

public sealed class SpeechAndGeminiService : IDisposable
{
    public bool IsSessionActive { get; private set; }
    public void StopForLock() => IsSessionActive = false;
    public void Dispose() => IsSessionActive = false;
}
