using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Nova.Core.Platform;

namespace WindowsNotch.Services;

/// <summary>
/// Windows 10/11 implementation of Nova.Core.Platform.INovaPlatformCapabilities
/// binding Win32 window enumeration and Keep-Awake controls to shared NOVA abstractions.
/// </summary>
public sealed class WindowsPlatformCapabilities : INovaPlatformCapabilities
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsDisplayRequired = 0x00000002;
    private const uint EsSystemRequired = 0x00000001;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    public NovaPlatformKind CurrentPlatform => NovaPlatformKind.Windows;
    public bool SupportsScopedWindowCapture => true;
    public bool SupportsUiAutomation => true;
    public bool SupportsMediaSession => true;
    public bool SupportsSecureCredentialStore => true;

    public IReadOnlyList<PlatformWindowDescriptor> ListVisibleWindows()
    {
        try
        {
            return Win32Native.GetOpenDesktopWindows(IntPtr.Zero)
                .Select(w => new PlatformWindowDescriptor(
                    HandleOrId: $"0x{w.Handle.ToInt64():X}",
                    ProcessName: w.ProcessName ?? string.Empty,
                    Title: w.Title ?? string.Empty,
                    IsSensitiveWindow: WindowsUiAutomationService.IsSensitiveOrRestrictedWindow(w.Title ?? string.Empty, w.ProcessName ?? string.Empty)))
                .ToList();
        }
        catch
        {
            return Array.Empty<PlatformWindowDescriptor>();
        }
    }

    public bool TryPreventSleep(bool keepAwake)
    {
        try
        {
            uint flags = keepAwake
                ? (EsContinuous | EsSystemRequired | EsDisplayRequired)
                : EsContinuous;
            return SetThreadExecutionState(flags) != 0;
        }
        catch
        {
            return false;
        }
    }
}
