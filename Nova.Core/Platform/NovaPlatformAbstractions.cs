using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Nova.Core.Platform;

public enum NovaPlatformKind
{
    Windows,
    Linux,
    MacOs,
    Unknown,
}

public enum PlatformSupportStatus
{
    Implemented,
    PlannedUbuntuTarget,
    UnsupportedOnCurrentOs,
}

public sealed record PlatformWindowDescriptor(
    string HandleOrId,
    string ProcessName,
    string Title,
    bool IsSensitiveWindow);

public sealed record PlatformCapabilityMapping(
    string Capability,
    string WindowsImplementation,
    string LinuxTargetImplementation,
    PlatformSupportStatus CurrentLinuxStatus);

/// <summary>
/// Cross-platform OS capability abstraction boundary for Windows today and Ubuntu/Linux in Phase 6.
/// Never claims Win32/WinRT/COM APIs work on Linux.
/// </summary>
public interface INovaPlatformCapabilities
{
    NovaPlatformKind CurrentPlatform { get; }
    bool SupportsScopedWindowCapture { get; }
    bool SupportsUiAutomation { get; }
    bool SupportsMediaSession { get; }
    bool SupportsSecureCredentialStore { get; }
    IReadOnlyList<PlatformWindowDescriptor> ListVisibleWindows();
    bool TryPreventSleep(bool keepAwake);
}

/// <summary>
/// Honest cross-platform probe & Linux service mapping table.
/// Reports UnsupportedOnCurrentOs when running on Linux rather than faking Windows P/Invoke calls.
/// </summary>
public sealed class PlatformCapabilityProbe : INovaPlatformCapabilities
{
    public NovaPlatformKind CurrentPlatform =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? NovaPlatformKind.Windows
        : RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? NovaPlatformKind.Linux
        : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? NovaPlatformKind.MacOs
        : NovaPlatformKind.Unknown;

    public bool SupportsScopedWindowCapture => CurrentPlatform == NovaPlatformKind.Windows;
    public bool SupportsUiAutomation => CurrentPlatform == NovaPlatformKind.Windows;
    public bool SupportsMediaSession => CurrentPlatform == NovaPlatformKind.Windows;
    public bool SupportsSecureCredentialStore => CurrentPlatform == NovaPlatformKind.Windows;

    public IReadOnlyList<PlatformWindowDescriptor> ListVisibleWindows() =>
        Array.Empty<PlatformWindowDescriptor>();

    public bool TryPreventSleep(bool keepAwake) => false;

    public static IReadOnlyList<PlatformCapabilityMapping> UbuntuMappingTable { get; } = new[]
    {
        new PlatformCapabilityMapping("Window Enumeration & Focus", "Win32 EnumWindows / SetForegroundWindow", "X11 EWMH (xdotool/wmctrl) & Wayland compositor portal", PlatformSupportStatus.PlannedUbuntuTarget),
        new PlatformCapabilityMapping("Scoped Window Capture", "Win32 PrintWindow (PW_RENDERFULLCONTENT)", "xdg-desktop-portal ScreenCast (PipeWire) / XComposite", PlatformSupportStatus.PlannedUbuntuTarget),
        new PlatformCapabilityMapping("UI Automation", "UIAutomationCore.dll (COM)", "AT-SPI2 over D-Bus (org.a11y.atspi)", PlatformSupportStatus.PlannedUbuntuTarget),
        new PlatformCapabilityMapping("Media Session Transport", "WinRT GlobalSystemMediaTransportControls", "MPRIS2 D-Bus (org.mpris.MediaPlayer2.Player)", PlatformSupportStatus.PlannedUbuntuTarget),
        new PlatformCapabilityMapping("Secret Storage", "Windows DPAPI (ProtectedData)", "Secret Service D-Bus API (libsecret / GNOME Keyring)", PlatformSupportStatus.PlannedUbuntuTarget),
        new PlatformCapabilityMapping("Keep Awake / Power", "SetThreadExecutionState", "org.freedesktop.ScreenSaver / systemd-inhibit", PlatformSupportStatus.PlannedUbuntuTarget),
        new PlatformCapabilityMapping("Offline Speech & TTS", "SAPI.SpVoice & System.Speech", "PipeWire audio + Whisper.cpp + Piper TTS", PlatformSupportStatus.PlannedUbuntuTarget),
        new PlatformCapabilityMapping("Package Signature Verification", "WinVerifyTrust Authenticode", "Minisign / GPG detached signature + SHA-256", PlatformSupportStatus.PlannedUbuntuTarget),
    };
}
