using System;
using System.Collections.Generic;
using System.Linq;
using Nova.Core.Platform;

namespace WindowsNotchPro.Services;

/// <summary>
/// Windows 10/11 implementation of Nova.Core.Platform.INovaPlatformCapabilities
/// binding UIA window discovery and SystemTelemetryService power controls cleanly to Nova.Core.
/// </summary>
public sealed class WindowsPlatformCapabilities : INovaPlatformCapabilities
{
    public NovaPlatformKind CurrentPlatform => NovaPlatformKind.Windows;
    public bool SupportsScopedWindowCapture => true;
    public bool SupportsUiAutomation => true;
    public bool SupportsMediaSession => true;
    public bool SupportsSecureCredentialStore => true;

    public IReadOnlyList<PlatformWindowDescriptor> ListVisibleWindows()
    {
        try
        {
            var uia = new WindowsUiAutomationService();
            return uia.DiscoverAccessibleWindows(40)
                .Select(w => new PlatformWindowDescriptor(
                    HandleOrId: $"0x{w.WindowHandle.ToInt64():X}",
                    ProcessName: w.ProcessName ?? string.Empty,
                    Title: w.Title ?? string.Empty,
                    IsSensitiveWindow: w.IsSensitive))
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
            SystemTelemetryService.SetKeepAwakeExecutionState(keepAwake);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
