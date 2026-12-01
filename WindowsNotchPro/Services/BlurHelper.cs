using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace WindowsNotchPro.Services;

public static class BlurHelper
{
    /// <summary>
    /// Reads live Windows 10/11 appearance preferences (High Contrast, RDP, Transparency Effects,
    /// Light/Dark theme, and DWM Accent Color Prevalence) and resolves the matching glass finish.
    /// </summary>
    public static (GlassFinish Finish, string Reason) ResolveFinishForWindowsAppearance()
    {
        if (SystemParameters.HighContrast)
        {
            return (GlassFinish.ObsidianMatte, "Matched Windows High Contrast appearance");
        }

        if (SystemParameters.IsRemoteSession)
        {
            return (GlassFinish.ObsidianMatte, "Matched Remote Desktop session appearance");
        }

        bool transparencyEnabled = ReadHkcuDword(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "EnableTransparency",
            defaultValue: 1) != 0;

        if (!transparencyEnabled)
        {
            return (GlassFinish.ObsidianMatte, "Matched Windows transparency-off appearance");
        }

        bool appsLightTheme = ReadHkcuDword(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme",
            defaultValue: 0) != 0;

        bool systemLightTheme = ReadHkcuDword(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme",
            defaultValue: 0) != 0;

        if (appsLightTheme || systemLightTheme)
        {
            return (GlassFinish.CrystalAcrylic, "Matched Windows Light appearance");
        }

        bool colorPrevalence = ReadHkcuDword(
            @"SOFTWARE\Microsoft\Windows\DWM",
            "ColorPrevalence",
            defaultValue: 0) != 0;

        if (colorPrevalence)
        {
            return (GlassFinish.AuroraGlass, "Matched Windows Dark + Accent Color appearance");
        }

        return (GlassFinish.FrostedDark, "Matched Windows Dark appearance");
    }

    private static int ReadHkcuDword(string subKeyPath, string valueName, int defaultValue)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
            if (key?.GetValue(valueName) is int dw)
            {
                return dw;
            }
        }
        catch
        {
            // Fall back safely on restricted environments
        }
        return defaultValue;
    }

    public static void ApplyFinish(IntPtr hwnd, GlassFinish finish, Border shell, Border auroraBackdrop)
    {
        bool allowLiveBlur = hwnd != IntPtr.Zero && !SystemParameters.IsRemoteSession;
        bool nativeBlurApplied = false;

        if (allowLiveBlur)
        {
            nativeBlurApplied = finish switch
            {
                GlassFinish.FrostedDark =>
                    TryApplyAcrylicOrDwm(hwnd, NativeInterop.BackdropAcrylic, NativeInterop.AccentAcrylicBlurBehind, 0xCC1C1412),
                GlassFinish.CrystalAcrylic =>
                    TryApplyAcrylicOrDwm(hwnd, NativeInterop.BackdropAcrylic, NativeInterop.AccentAcrylicBlurBehind, 0xA82A1C16),
                GlassFinish.ObsidianMatte =>
                    DisableBlur(hwnd),
                GlassFinish.AuroraGlass =>
                    TryApplyAcrylicOrDwm(hwnd, NativeInterop.BackdropTabbed, NativeInterop.AccentBlurBehind, 0xB8241511),
                _ => false,
            };
        }

        // Preserve WCAG-legible text contrast across both live DWM/Acrylic and fallback translucent brushes
        switch (finish)
        {
            case GlassFinish.CrystalAcrylic:
                shell.Background = new SolidColorBrush(nativeBlurApplied
                    ? Color.FromArgb(168, 22, 28, 42)
                    : Color.FromArgb(206, 22, 28, 42));
                shell.BorderBrush = new SolidColorBrush(Color.FromArgb(72, 226, 232, 240));
                auroraBackdrop.Opacity = 0.34;
                break;

            case GlassFinish.ObsidianMatte:
                shell.Background = new SolidColorBrush(Color.FromArgb(244, 9, 11, 16));
                shell.BorderBrush = new SolidColorBrush(Color.FromArgb(56, 148, 163, 184));
                auroraBackdrop.Opacity = 0.14;
                break;

            case GlassFinish.AuroraGlass:
                shell.Background = new SolidColorBrush(nativeBlurApplied
                    ? Color.FromArgb(184, 17, 21, 36)
                    : Color.FromArgb(216, 17, 21, 36));
                shell.BorderBrush = new SolidColorBrush(Color.FromArgb(96, 103, 232, 249));
                auroraBackdrop.Opacity = 0.56;
                break;

            case GlassFinish.FrostedDark:
            default:
                shell.Background = new SolidColorBrush(nativeBlurApplied
                    ? Color.FromArgb(196, 18, 20, 28)
                    : Color.FromArgb(224, 18, 20, 28));
                shell.BorderBrush = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255));
                auroraBackdrop.Opacity = 0.42;
                break;
        }
    }

    private static bool TryApplyAcrylicOrDwm(IntPtr hwnd, int dwmBackdrop, int accentState, uint gradientAbgr)
    {
        bool accentOk = NativeInterop.SetWindowAccentBlur(hwnd, accentState, gradientAbgr);
        bool dwmOk = false;
        if (Environment.OSVersion.Version.Build >= 22621)
        {
            dwmOk = NativeInterop.SetWindowBackdrop(hwnd, dwmBackdrop);
        }
        return accentOk || dwmOk;
    }

    private static bool DisableBlur(IntPtr hwnd)
    {
        NativeInterop.SetWindowAccentBlur(hwnd, NativeInterop.AccentDisabled, 0);
        if (Environment.OSVersion.Version.Build >= 22621)
        {
            NativeInterop.SetWindowBackdrop(hwnd, NativeInterop.BackdropNone);
        }
        return false;
    }
}
