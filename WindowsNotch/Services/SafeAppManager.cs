using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace WindowsNotch.Services;

public sealed record BrowserProfileInfo(
    string DirectoryName,
    string DisplayName,
    string UserName,
    BrowserKind Browser);

public sealed record AppLaunchResult(
    bool Success,
    string Message,
    bool FocusedExisting = false,
    int ProcessId = 0,
    IntPtr WindowHandle = default,
    string? ResolvedProfileDirectory = null,
    IReadOnlyList<BrowserProfileInfo>? AvailableProfiles = null);

/// <summary>
/// Universal, injection-safe Windows App &amp; Browser Profile Launcher:
/// Resolution order:
///   1) Already running process -> restore &amp; bring existing window to foreground via Win32
///   2) Known browsers &amp; desktop apps catalog + Registry App Paths (HKCU / HKLM)
///   3) Start Menu .lnk shortcuts (%ProgramData% and %APPDATA% Start Menu\Programs)
///   4) Microsoft Store / UWP apps (explorer.exe shell:AppsFolder\&lt;AUMID&gt;)
/// Plus exact Chrome / Edge Local State (profile.info_cache) profile discovery and safe
/// ProcessStartInfo.ArgumentList launching (UseShellExecute = false, zero cmd /c concatenation).
/// </summary>
public sealed class SafeAppManager
{
    public const int DefaultCdpPort = 9222;

    private static readonly Regex SafeProfileRx = new(@"^[A-Za-z0-9 _.-]{1,48}$", RegexOptions.Compiled);
    private static readonly Regex SafeAumidRx = new(@"^[A-Za-z0-9._!\\-]{4,180}$", RegexOptions.Compiled);

    private sealed record KnownAppSpec(
        string DisplayName,
        string[] ProcessNames,
        string[] ExeNames,
        string[] KnownRelativePaths,
        string? UwpAumid = null);

    private static readonly Dictionary<string, KnownAppSpec> KnownApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = new("Google Chrome", new[] { "chrome" }, new[] { "chrome.exe" }, new[]
        {
            @"Google\Chrome\Application\chrome.exe",
        }),
        ["google chrome"] = new("Google Chrome", new[] { "chrome" }, new[] { "chrome.exe" }, new[]
        {
            @"Google\Chrome\Application\chrome.exe",
        }),
        ["edge"] = new("Microsoft Edge", new[] { "msedge" }, new[] { "msedge.exe" }, new[]
        {
            @"Microsoft\Edge\Application\msedge.exe",
        }),
        ["microsoft edge"] = new("Microsoft Edge", new[] { "msedge" }, new[] { "msedge.exe" }, new[]
        {
            @"Microsoft\Edge\Application\msedge.exe",
        }),
        ["firefox"] = new("Mozilla Firefox", new[] { "firefox" }, new[] { "firefox.exe" }, new[]
        {
            @"Mozilla Firefox\firefox.exe",
        }),
        ["vscode"] = new("Visual Studio Code", new[] { "Code" }, new[] { "Code.exe" }, new[]
        {
            @"Programs\Microsoft VS Code\Code.exe",
            @"Microsoft VS Code\Code.exe",
        }),
        ["vs code"] = new("Visual Studio Code", new[] { "Code" }, new[] { "Code.exe" }, new[]
        {
            @"Programs\Microsoft VS Code\Code.exe",
            @"Microsoft VS Code\Code.exe",
        }),
        ["visual studio code"] = new("Visual Studio Code", new[] { "Code" }, new[] { "Code.exe" }, new[]
        {
            @"Programs\Microsoft VS Code\Code.exe",
            @"Microsoft VS Code\Code.exe",
        }),
        ["code"] = new("Visual Studio Code", new[] { "Code" }, new[] { "Code.exe" }, new[]
        {
            @"Programs\Microsoft VS Code\Code.exe",
            @"Microsoft VS Code\Code.exe",
        }),
        ["spotify"] = new("Spotify", new[] { "Spotify" }, new[] { "Spotify.exe" }, new[]
        {
            @"Spotify\Spotify.exe",
        }, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify"),
        ["whatsapp"] = new("WhatsApp", new[] { "WhatsApp", "WhatsApp.Root" }, new[] { "WhatsApp.exe" }, new[]
        {
            @"WhatsApp\WhatsApp.exe",
        }, "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App"),
        ["instagram"] = new("Instagram", new[] { "Instagram" }, new[] { "Instagram.exe" }, Array.Empty<string>(),
            "Facebook.InstagramBeta_8xx8rvfyw5nnt!App"),
        ["discord"] = new("Discord", new[] { "Discord" }, new[] { "Update.exe", "Discord.exe" }, new[]
        {
            @"Discord\Update.exe",
        }),
        ["telegram"] = new("Telegram", new[] { "Telegram" }, new[] { "Telegram.exe" }, new[]
        {
            @"Telegram Desktop\Telegram.exe",
        }),
        ["word"] = new("Microsoft Word", new[] { "WINWORD" }, new[] { "WINWORD.EXE" }, new[]
        {
            @"Microsoft Office\root\Office16\WINWORD.EXE",
        }),
        ["excel"] = new("Microsoft Excel", new[] { "EXCEL" }, new[] { "EXCEL.EXE" }, new[]
        {
            @"Microsoft Office\root\Office16\EXCEL.EXE",
        }),
        ["powerpoint"] = new("Microsoft PowerPoint", new[] { "POWERPNT" }, new[] { "POWERPNT.EXE" }, new[]
        {
            @"Microsoft Office\root\Office16\POWERPNT.EXE",
        }),
        ["notepad"] = new("Notepad", new[] { "notepad" }, new[] { "notepad.exe" }, Array.Empty<string>()),
        ["calculator"] = new("Calculator", new[] { "CalculatorApp", "calc" }, new[] { "calc.exe" }, Array.Empty<string>(),
            "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
        ["calc"] = new("Calculator", new[] { "CalculatorApp", "calc" }, new[] { "calc.exe" }, Array.Empty<string>(),
            "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
        ["explorer"] = new("File Explorer", new[] { "explorer" }, new[] { "explorer.exe" }, Array.Empty<string>()),
        ["file explorer"] = new("File Explorer", new[] { "explorer" }, new[] { "explorer.exe" }, Array.Empty<string>()),
        ["files"] = new("File Explorer", new[] { "explorer" }, new[] { "explorer.exe" }, Array.Empty<string>()),
        ["terminal"] = new("Windows Terminal", new[] { "WindowsTerminal" }, new[] { "wt.exe" }, Array.Empty<string>(),
            "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
        ["windows terminal"] = new("Windows Terminal", new[] { "WindowsTerminal" }, new[] { "wt.exe" }, Array.Empty<string>(),
            "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
        ["slack"] = new("Slack", new[] { "slack" }, new[] { "slack.exe" }, new[]
        {
            @"slack\slack.exe",
        }),
        ["notion"] = new("Notion", new[] { "Notion" }, new[] { "Notion.exe" }, new[]
        {
            @"Programs\Notion\Notion.exe",
        }),
        ["obsidian"] = new("Obsidian", new[] { "Obsidian" }, new[] { "Obsidian.exe" }, new[]
        {
            @"Programs\obsidian\Obsidian.exe",
        }),
        ["vlc"] = new("VLC", new[] { "vlc" }, new[] { "vlc.exe" }, new[]
        {
            @"VideoLAN\VLC\vlc.exe",
        }),
        ["steam"] = new("Steam", new[] { "steam" }, new[] { "steam.exe" }, new[]
        {
            @"Steam\steam.exe",
        }),
    };

    /// <summary>
    /// Strictly sanitizes a Chrome/Edge --profile-directory value to block flag, quote,
    /// path-traversal, and shell metacharacter injection.
    /// </summary>
    public static string? SanitizeProfileDirectory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim().Trim('"', '\'').Trim();
        if (trimmed.Length == 0 || trimmed.Length > 48) return null;
        if (trimmed.StartsWith('-') ||
            trimmed.Contains("--", StringComparison.Ordinal) ||
            trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Contains('/') ||
            trimmed.Contains('\\') ||
            Regex.IsMatch(trimmed, @"[;&|`$<>'""\r\n\t]"))
        {
            return null;
        }
        return SafeProfileRx.IsMatch(trimmed) ? trimmed : null;
    }

    public static bool TryValidateHttpsUrl(string? raw, out string safeUrl)
    {
        safeUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            safeUrl = uri.AbsoluteUri;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Parses Chrome or Edge's Local State JSON (profile.info_cache) into structured profile records.
    /// Pure helper so unit tests can verify exact profile resolution deterministically.
    /// </summary>
    public static List<BrowserProfileInfo> ParseLocalStateProfiles(string localStateJson, BrowserKind browser)
    {
        var results = new List<BrowserProfileInfo>();
        if (string.IsNullOrWhiteSpace(localStateJson)) return results;

        try
        {
            using var doc = JsonDocument.Parse(localStateJson);
            if (!doc.RootElement.TryGetProperty("profile", out var profileObj) ||
                !profileObj.TryGetProperty("info_cache", out var infoCache) ||
                infoCache.ValueKind != JsonValueKind.Object)
            {
                return results;
            }

            foreach (var prop in infoCache.EnumerateObject())
            {
                var safeDir = SanitizeProfileDirectory(prop.Name);
                if (safeDir is null) continue;

                var val = prop.Value;
                string displayName = safeDir;
                if (val.TryGetProperty("name", out var nameProp) && !string.IsNullOrWhiteSpace(nameProp.GetString()))
                {
                    displayName = nameProp.GetString()!.Trim();
                }
                else if (val.TryGetProperty("shortcut_name", out var scProp) && !string.IsNullOrWhiteSpace(scProp.GetString()))
                {
                    displayName = scProp.GetString()!.Trim();
                }
                else if (val.TryGetProperty("gaia_name", out var gaiaProp) && !string.IsNullOrWhiteSpace(gaiaProp.GetString()))
                {
                    displayName = gaiaProp.GetString()!.Trim();
                }

                string userName = val.TryGetProperty("user_name", out var uProp)
                    ? (uProp.GetString() ?? string.Empty).Trim()
                    : string.Empty;

                results.Add(new BrowserProfileInfo(safeDir, displayName, userName, browser));
            }
        }
        catch
        {
            // Ignore corrupt Local State JSON gracefully
        }

        return results;
    }

    /// <summary>
    /// Reads installed Chrome or Edge profiles from %LOCALAPPDATA%\...\User Data\Local State.
    /// </summary>
    public IReadOnlyList<BrowserProfileInfo> DiscoverBrowserProfiles(BrowserKind browser)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var relPath = browser == BrowserKind.Edge
            ? @"Microsoft\Edge\User Data\Local State"
            : @"Google\Chrome\User Data\Local State";
        var fullPath = Path.Combine(localAppData, relPath);

        if (!File.Exists(fullPath))
        {
            return Array.Empty<BrowserProfileInfo>();
        }

        try
        {
            var json = File.ReadAllText(fullPath);
            return ParseLocalStateProfiles(json, browser);
        }
        catch
        {
            return Array.Empty<BrowserProfileInfo>();
        }
    }

    /// <summary>
    /// Resolves either a folder name ("Profile 1", "Default") or a user-friendly name ("Work", "Personal")
    /// to the exact Chrome/Edge --profile-directory value.
    /// </summary>
    public (bool Found, string? DirectoryName, IReadOnlyList<BrowserProfileInfo> Available) ResolveBrowserProfile(
        BrowserKind browser,
        string? profileQuery,
        IReadOnlyList<BrowserProfileInfo>? overrideProfiles = null)
    {
        var profiles = overrideProfiles ?? DiscoverBrowserProfiles(browser);
        var query = (profileQuery ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(query))
        {
            var fallback = profiles.FirstOrDefault()?.DirectoryName ?? "Default";
            return (true, fallback, profiles);
        }

        // Normalize bare numbers like "1" -> "Profile 1"
        if (Regex.IsMatch(query, @"^\d{1,2}$"))
        {
            query = $"Profile {query}";
        }

        if (profiles.Count > 0)
        {
            // 1. Exact directory name match ("Profile 1", "Default")
            var byDir = profiles.FirstOrDefault(p =>
                p.DirectoryName.Equals(query, StringComparison.OrdinalIgnoreCase));
            if (byDir is not null) return (true, byDir.DirectoryName, profiles);

            // 2. Exact display name or email prefix match ("Work", "Personal")
            var byDisplay = profiles.FirstOrDefault(p =>
                p.DisplayName.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(p.UserName) && p.UserName.Equals(query, StringComparison.OrdinalIgnoreCase)));
            if (byDisplay is not null) return (true, byDisplay.DirectoryName, profiles);

            // 3. Partial display name match ("Work" matching "Work - ACME")
            var byPartial = profiles.FirstOrDefault(p =>
                p.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(p.UserName) && p.UserName.StartsWith(query + "@", StringComparison.OrdinalIgnoreCase)));
            if (byPartial is not null) return (true, byPartial.DirectoryName, profiles);

            // Profile explicitly requested but not found in Local State!
            return (false, null, profiles);
        }

        // Local State unavailable (e.g. fresh install or non-standard data dir): allow sanitized standard directory names
        var safeDir = SanitizeProfileDirectory(query);
        if (safeDir is not null &&
            (safeDir.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
             Regex.IsMatch(safeDir, @"^Profile\s+\d{1,2}$", RegexOptions.IgnoreCase)))
        {
            return (true, safeDir, profiles);
        }

        return (false, null, profiles);
    }

    /// <summary>
    /// Checks whether the local CDP debugging port (127.0.0.1:9222) is currently accepting connections.
    /// </summary>
    public static bool IsLocalPortListening(int port = DefaultCdpPort)
    {
        try
        {
            using var client = new TcpClient();
            var task = client.ConnectAsync("127.0.0.1", port);
            return task.Wait(85) && client.Connected;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Resolves and launches Chrome or Edge with the exact --profile-directory argument
    /// using ProcessStartInfo.ArgumentList (UseShellExecute = false).
    /// Adds --remote-debugging-port=9222 when free so the DM chat copilot can attach cleanly.
    /// </summary>
    public AppLaunchResult LaunchBrowserWithProfile(
        BrowserKind browser,
        string? profileQuery,
        string? httpsUrl = null,
        bool enableRemoteDebuggingIfFree = true)
    {
        var (foundProfile, resolvedDir, available) = ResolveBrowserProfile(browser, profileQuery);
        if (!foundProfile || string.IsNullOrEmpty(resolvedDir))
        {
            var listed = available.Count > 0
                ? string.Join(", ", available.Select(p => $"{p.DisplayName} ({p.DirectoryName})"))
                : "none detected in Local State";
            return new AppLaunchResult(
                false,
                $"{browser} profile '{profileQuery}' was not found. Detected profiles: {listed}.",
                AvailableProfiles: available);
        }

        string? safeUrl = null;
        if (!string.IsNullOrWhiteSpace(httpsUrl))
        {
            if (!TryValidateHttpsUrl(httpsUrl, out var validated))
            {
                return new AppLaunchResult(false, "Blocked non-HTTPS URL for browser launch.");
            }
            safeUrl = validated;
        }

        var exePath = ResolveBrowserExecutable(browser);
        if (string.IsNullOrEmpty(exePath))
        {
            return new AppLaunchResult(
                false,
                $"{browser} is not installed or could not be found in Program Files, LocalAppData, or Registry App Paths.",
                AvailableProfiles: available);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
            };

            psi.ArgumentList.Add($"--profile-directory={resolvedDir}");

            if (enableRemoteDebuggingIfFree && !IsLocalPortListening(DefaultCdpPort))
            {
                psi.ArgumentList.Add($"--remote-debugging-port={DefaultCdpPort}");
            }

            if (!string.IsNullOrEmpty(safeUrl))
            {
                psi.ArgumentList.Add(safeUrl);
            }

            var proc = Process.Start(psi);
            int pid = 0;
            try { pid = proc?.Id ?? 0; } catch { }

            // Bring the browser window to foreground after launch
            var procName = browser == BrowserKind.Edge ? "msedge" : "chrome";
            var hwnd = WaitForAndFocusProcessWindow(procName, timeoutMs: 1200);

            var displayLabel = available.FirstOrDefault(p => p.DirectoryName == resolvedDir)?.DisplayName ?? resolvedDir;
            var urlSuffix = string.IsNullOrEmpty(safeUrl) ? string.Empty : $" → {safeUrl}";
            return new AppLaunchResult(
                true,
                $"Opened {browser} ({displayLabel} · {resolvedDir}){urlSuffix}.",
                FocusedExisting: false,
                ProcessId: pid,
                WindowHandle: hwnd,
                ResolvedProfileDirectory: resolvedDir,
                AvailableProfiles: available);
        }
        catch (Exception ex)
        {
            return new AppLaunchResult(false, $"Could not launch {browser}: {ex.Message}", AvailableProfiles: available);
        }
    }

    /// <summary>
    /// Universal Windows App Launcher:
    /// 1) Focus already-running window via ShowWindow(SW_RESTORE) + SetForegroundWindow
    /// 2) Resolve via Known Apps + Registry App Paths (HKCU / HKLM)
    /// 3) Resolve via Start Menu .lnk shortcuts
    /// 4) Resolve via UWP shell:AppsFolder\&lt;AUMID&gt;
    /// </summary>
    public AppLaunchResult LaunchOrFocusApp(string rawAppName, bool focusIfRunning = true)
    {
        var query = (rawAppName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(query) || query.Length > 80)
        {
            return new AppLaunchResult(false, "Tell me which Windows app you want to open.");
        }

        KnownApps.TryGetValue(query, out var knownSpec);
        string displayName = knownSpec?.DisplayName ?? query;

        // 1. Check already-running processes & focus existing window
        if (focusIfRunning)
        {
            var runningNames = knownSpec?.ProcessNames ?? new[] { query.Replace(".exe", "", StringComparison.OrdinalIgnoreCase) };
            var existingHwnd = TryFocusRunningProcess(runningNames, query);
            if (existingHwnd != IntPtr.Zero)
            {
                return new AppLaunchResult(
                    true,
                    $"Switched to running {displayName}.",
                    FocusedExisting: true,
                    WindowHandle: existingHwnd);
            }
        }

        // 2. Known executable / Registry App Paths / Standard install folders
        var exeCandidates = new List<string>();
        if (knownSpec is not null)
        {
            exeCandidates.AddRange(knownSpec.ExeNames);
        }
        else if (Regex.IsMatch(query, @"^[A-Za-z0-9._ -]{1,48}$"))
        {
            exeCandidates.Add(query.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? query : $"{query}.exe");
        }

        foreach (var exeName in exeCandidates)
        {
            var resolvedPath = ResolveExecutableFromRegistryOrPaths(exeName, knownSpec?.KnownRelativePaths);
            if (!string.IsNullOrEmpty(resolvedPath))
            {
                return LaunchResolvedExecutable(resolvedPath, displayName, knownSpec);
            }
        }

        // 3. Start Menu .lnk shortcuts (%ProgramData% & %APPDATA%)
        var lnkPath = FindStartMenuShortcut(query, displayName);
        if (!string.IsNullOrEmpty(lnkPath))
        {
            var targetExe = TryResolveShortcutTarget(lnkPath);
            if (!string.IsNullOrEmpty(targetExe) && File.Exists(targetExe))
            {
                return LaunchResolvedExecutable(targetExe, displayName, knownSpec);
            }
            try
            {
                // Launch verified .lnk located strictly inside Start Menu\Programs
                var psi = new ProcessStartInfo(lnkPath) { UseShellExecute = true };
                Process.Start(psi);
                return new AppLaunchResult(true, $"Launched {displayName} from Start Menu.");
            }
            catch (Exception ex)
            {
                return new AppLaunchResult(false, $"Found {displayName} shortcut, but launch failed: {ex.Message}");
            }
        }

        // 4. Microsoft Store / UWP AppsFolder\<AUMID>
        if (!string.IsNullOrWhiteSpace(knownSpec?.UwpAumid) && SafeAumidRx.IsMatch(knownSpec.UwpAumid))
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    UseShellExecute = false,
                };
                psi.ArgumentList.Add($"shell:AppsFolder\\{knownSpec.UwpAumid}");
                Process.Start(psi);
                return new AppLaunchResult(true, $"Launched {displayName} (Windows Store app).");
            }
            catch (Exception ex)
            {
                return new AppLaunchResult(false, $"Could not open {displayName}: {ex.Message}");
            }
        }

        return new AppLaunchResult(
            false,
            $"Couldn't find '{query}' running, in Registry App Paths, Start Menu, or installed Store apps.");
    }

    public IntPtr TryFocusBrowserOrAppWindow(string appOrPlatformHint)
    {
        var lower = (appOrPlatformHint ?? string.Empty).ToLowerInvariant();
        if (lower.Contains("edge")) return TryFocusRunningProcess(new[] { "msedge" }, "Edge");
        if (lower.Contains("whatsapp"))
        {
            var wa = TryFocusRunningProcess(new[] { "WhatsApp", "WhatsApp.Root" }, "WhatsApp");
            if (wa != IntPtr.Zero) return wa;
        }
        if (lower.Contains("instagram"))
        {
            var ig = TryFocusRunningProcess(new[] { "Instagram" }, "Instagram");
            if (ig != IntPtr.Zero) return ig;
        }
        return TryFocusRunningProcess(new[] { "chrome", "msedge" }, appOrPlatformHint);
    }

    private static AppLaunchResult LaunchResolvedExecutable(string exePath, string displayName, KnownAppSpec? spec)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
            };

            // Discord Squirrel launcher requires --processStart Discord.exe
            if (displayName.Equals("Discord", StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(exePath).Equals("Update.exe", StringComparison.OrdinalIgnoreCase))
            {
                psi.ArgumentList.Add("--processStart");
                psi.ArgumentList.Add("Discord.exe");
            }

            var proc = Process.Start(psi);
            int pid = 0;
            try { pid = proc?.Id ?? 0; } catch { }

            var procName = spec?.ProcessNames.FirstOrDefault() ?? Path.GetFileNameWithoutExtension(exePath);
            var hwnd = WaitForAndFocusProcessWindow(procName, timeoutMs: 900);
            return new AppLaunchResult(true, $"Opened {displayName}.", ProcessId: pid, WindowHandle: hwnd);
        }
        catch (Exception ex)
        {
            return new AppLaunchResult(false, $"Could not launch {displayName}: {ex.Message}");
        }
    }

    private static IntPtr TryFocusRunningProcess(IEnumerable<string> processNames, string titleHint)
    {
        foreach (var procName in processNames)
        {
            if (string.IsNullOrWhiteSpace(procName)) continue;
            Process[] procs;
            try { procs = Process.GetProcessesByName(procName); }
            catch { continue; }

            try
            {
                // Prefer a window whose title matches the hint, else any top-level MainWindowHandle
                IntPtr fallback = IntPtr.Zero;
                foreach (var p in procs)
                {
                    try
                    {
                        var h = p.MainWindowHandle;
                        if (h == IntPtr.Zero) continue;
                        if (!string.IsNullOrWhiteSpace(titleHint) &&
                            p.MainWindowTitle.Contains(titleHint, StringComparison.OrdinalIgnoreCase))
                        {
                            Win32Native.FocusWindowHandle(h);
                            return h;
                        }
                        if (fallback == IntPtr.Zero) fallback = h;
                    }
                    catch { }
                }
                if (fallback != IntPtr.Zero)
                {
                    Win32Native.FocusWindowHandle(fallback);
                    return fallback;
                }
            }
            finally
            {
                foreach (var p in procs)
                {
                    try { p.Dispose(); } catch { }
                }
            }
        }

        // Fallback: scan visible top-level windows by title/process name
        var openWindows = Win32Native.GetOpenDesktopWindows(IntPtr.Zero);
        var match = openWindows.FirstOrDefault(w =>
            w.Title.Contains(titleHint, StringComparison.OrdinalIgnoreCase) ||
            w.ProcessName.Equals(titleHint, StringComparison.OrdinalIgnoreCase));
        if (match is not null && match.Handle != IntPtr.Zero)
        {
            Win32Native.FocusWindowHandle(match.Handle);
            return match.Handle;
        }

        return IntPtr.Zero;
    }

    private static IntPtr WaitForAndFocusProcessWindow(string processName, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + Math.Clamp(timeoutMs, 150, 2500);
        using var waitEvt = new ManualResetEventSlim(false);
        while (Environment.TickCount64 < deadline)
        {
            var h = TryFocusRunningProcess(new[] { processName }, string.Empty);
            if (h != IntPtr.Zero) return h;
            waitEvt.Wait(110);
        }
        return IntPtr.Zero;
    }

    public static string? ResolveBrowserExecutable(BrowserKind browser)
    {
        var exeName = browser == BrowserKind.Edge ? "msedge.exe" : "chrome.exe";
        var relPaths = browser == BrowserKind.Edge
            ? new[] { @"Microsoft\Edge\Application\msedge.exe" }
            : new[] { @"Google\Chrome\Application\chrome.exe" };
        return ResolveExecutableFromRegistryOrPaths(exeName, relPaths);
    }

    private static string? ResolveExecutableFromRegistryOrPaths(string exeName, string[]? relativeInstallPaths)
    {
        // 1. Windows Registry App Paths (HKCU then HKLM)
        var regPath = QueryAppPathRegistry(Registry.CurrentUser, exeName)
                      ?? QueryAppPathRegistry(Registry.LocalMachine, exeName);
        if (!string.IsNullOrEmpty(regPath) && File.Exists(regPath))
        {
            return regPath;
        }

        // 2. Standard install roots (Program Files, Program Files (x86), LocalAppData, AppData)
        if (relativeInstallPaths is not null)
        {
            string[] roots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            };
            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                foreach (var rel in relativeInstallPaths)
                {
                    var candidate = Path.Combine(root, rel);
                    if (File.Exists(candidate)) return candidate;
                }
            }
        }

        // 3. System32 / Windows directory / PATH lookup
        var sys32 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exeName);
        if (File.Exists(sys32)) return sys32;

        var winDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), exeName);
        if (File.Exists(winDir)) return winDir;

        var envPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }

        return null;
    }

    private static string? QueryAppPathRegistry(RegistryKey hive, string exeName)
    {
        try
        {
            using var key = hive.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}");
            var raw = key?.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return raw.Trim().Trim('"');
        }
        catch
        {
            return null;
        }
    }

    private static string? FindStartMenuShortcut(string query, string displayName)
    {
        string[] startMenuRoots =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
        };

        string? partialMatch = null;
        foreach (var root in startMenuRoots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            var fullRoot = Path.GetFullPath(root);
            try
            {
                foreach (var file in Directory.EnumerateFiles(fullRoot, "*.lnk", SearchOption.AllDirectories))
                {
                    var fullFile = Path.GetFullPath(file);
                    if (!fullFile.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var name = Path.GetFileNameWithoutExtension(fullFile);
                    if (name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(displayName, StringComparison.OrdinalIgnoreCase))
                    {
                        return fullFile;
                    }
                    if (partialMatch is null &&
                        (name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                         name.Contains(displayName, StringComparison.OrdinalIgnoreCase)))
                    {
                        partialMatch = fullFile;
                    }
                }
            }
            catch { }
        }

        return partialMatch;
    }

    private static string? TryResolveShortcutTarget(string lnkPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return null;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell is null) return null;
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            string? target = shortcut.TargetPath as string;
            return string.IsNullOrWhiteSpace(target) ? null : target.Trim();
        }
        catch
        {
            return null;
        }
    }
}
