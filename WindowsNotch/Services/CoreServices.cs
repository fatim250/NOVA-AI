using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace WindowsNotch.Services;

public sealed class AppSettings
{
    public bool StartWithWindows { get; set; } = true;
    public bool HideInFullscreen { get; set; } = true;
    public bool HandGesturesEnabled { get; set; } = false;
    public bool ClapControlsEnabled { get; set; } = true;
    public bool HealthyBreaksEnabled { get; set; } = true;
    public int BreakIntervalMinutes { get; set; } = 45;
    public int BreakDurationSeconds { get; set; } = 180;
    public bool VoiceAssistantEnabled { get; set; } = true;
    public bool QuietVoiceDuringMusic { get; set; } = true;
    public bool DuckMediaDuringSpeech { get; set; } = true;
    public bool StandbyPrivacyEnabled { get; set; } = true;
    public int StandbyIdleSeconds { get; set; } = 180;
    public bool AutoUpdatesEnabled { get; set; } = true;
    public bool GpuAcceleratedJango { get; set; } = true;
}

/// <summary>
/// Persists all settings, shelf items, tasks, profile, and memory locally under %APPDATA%\WindowsNotch,
/// preserving user data safely across automatic updates.
/// </summary>
public sealed class SettingsStore
{
    public string DataDirectory { get; }
    public AppSettings Current { get; private set; }

    public SettingsStore()
    {
        DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WindowsNotch");
        Directory.CreateDirectory(DataDirectory);
        Current = Load();
    }

    private AppSettings Load()
    {
        var path = Path.Combine(DataDirectory, "settings.json");
        if (!File.Exists(path)) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path, Encoding.UTF8)) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        var path = Path.Combine(DataDirectory, "settings.json");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }
}

public static class Win32Native
{
    public const int WmHotkey = 0x0312;
    public const int PrivacyHotkeyId = 0x5041;
    private const uint ModControl = 0x0002;
    private const uint ModAlt = 0x0001;
    private const uint VkP = 0x50;

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point pt);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo plii);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    public static Point GetCursorScreenPosition() => GetCursorPos(out var pt) ? pt : default;
    public static void RegisterPrivacyHotkey(IntPtr hwnd) => RegisterHotKey(hwnd, PrivacyHotkeyId, ModControl | ModAlt, VkP);
    public static void UnregisterPrivacyHotkey(IntPtr hwnd) => UnregisterHotKey(hwnd, PrivacyHotkeyId);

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
        return (r.Right - r.Left) >= (int)System.Windows.SystemParameters.PrimaryScreenWidth
            && (r.Bottom - r.Top) >= (int)System.Windows.SystemParameters.PrimaryScreenHeight;
    }
}

public sealed record ParsedTodo(string Title, DateTimeOffset? DueAt);

public sealed class TodoParserService
{
    public ParsedTodo Parse(string raw, DateTimeOffset now)
    {
        var text = (raw ?? string.Empty).Trim();
        var match = Regex.Match(text, @"\b(?:at\s+)?(\d{1,2})(?::(\d{2}))?\s*(am|pm)\b", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            int h = int.Parse(match.Groups[1].Value);
            int m = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 0;
            var mer = match.Groups[3].Value.ToLowerInvariant();
            if (mer == "pm" && h < 12) h += 12;
            if (mer == "am" && h == 12) h = 0;
            var target = new DateTimeOffset(now.Year, now.Month, now.Day, h, m, 0, now.Offset);
            if (target <= now) target = target.AddDays(1);
            var clean = text.Replace(match.Value, string.Empty).Trim();
            return new ParsedTodo(string.IsNullOrEmpty(clean) ? text : clean, target);
        }
        return new ParsedTodo(text, null);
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

    public async Task<string> CheckLatestReleaseAsync(string repoSlug = "fatim250/NOVA-AI")
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repoSlug}/releases/latest");
            req.Headers.UserAgent.ParseAdd("WindowsNotch/1.20.1");
            using var resp = await Http.SendAsync(req);
            return resp.IsSuccessStatusCode ? await resp.Content.ReadAsStringAsync() : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}

public sealed class MediaService { public bool IsPlaying { get; set; } }
public sealed class LyricsService { public string CurrentLine { get; set; } = string.Empty; }
public sealed class NotificationService
{
    public List<(string Title, string Body, string Source)> History { get; } = new();
    public void Enqueue(string title, string body, string source) => History.Add((title, body, source));
}
public sealed class ChatService { public bool RequireVoiceConfirmationBeforeSend => true; }
public sealed class ActivityTrackerService { public string ActiveSummary { get; set; } = string.Empty; }
public sealed class FileShelfService { public List<string> Items { get; } = new(); }
public sealed class BatteryPowerService { public int Percent => 86; }
public sealed class NetworkService { public string ActiveNetwork => "Studio-5G"; }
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
