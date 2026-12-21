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
        // IMPORTANT: MainWindow uses WindowStyle="None" + AllowsTransparency="True" (WS_EX_LAYERED)
        // with transparent padding around the rounded capsule for soft drop shadows. Applying
        // SetWindowCompositionAttribute (AccentAcrylicBlurBehind / BlurBehind) or DWMWA_SYSTEMBACKDROP_TYPE
        // directly to a layered HWND paints a dark rectangular box behind the rounded corners.
        // Disable rectangular DWM rounding/backdrops and render crisp WPF layered glass instead.
        if (hwnd != IntPtr.Zero)
        {
            NativeInterop.DisableRoundedFrameAndBackdrop(hwnd);
        }

        switch (finish)
        {
            case GlassFinish.CrystalAcrylic:
                shell.Background = MakeVerticalGlass(
                    Color.FromArgb(204, 30, 38, 56),
                    Color.FromArgb(186, 19, 25, 40),
                    Color.FromArgb(200, 14, 19, 32));
                shell.BorderBrush = MakeRimBrush(
                    Color.FromArgb(128, 226, 232, 240),
                    Color.FromArgb(52, 186, 230, 253),
                    Color.FromArgb(72, 148, 163, 184));
                auroraBackdrop.Opacity = 0.28;
                break;

            case GlassFinish.ObsidianMatte:
                shell.Background = MakeVerticalGlass(
                    Color.FromArgb(246, 14, 16, 22),
                    Color.FromArgb(248, 9, 11, 16),
                    Color.FromArgb(250, 6, 8, 12));
                shell.BorderBrush = MakeRimBrush(
                    Color.FromArgb(72, 148, 163, 184),
                    Color.FromArgb(30, 100, 116, 139),
                    Color.FromArgb(44, 71, 85, 105));
                auroraBackdrop.Opacity = 0.12;
                break;

            case GlassFinish.AuroraGlass:
                shell.Background = MakeVerticalGlass(
                    Color.FromArgb(218, 20, 24, 44),
                    Color.FromArgb(212, 14, 18, 34),
                    Color.FromArgb(224, 12, 14, 28));
                shell.BorderBrush = MakeRimBrush(
                    Color.FromArgb(132, 56, 189, 248),
                    Color.FromArgb(62, 255, 255, 255),
                    Color.FromArgb(138, 139, 92, 246));
                auroraBackdrop.Opacity = 0.50;
                break;

            case GlassFinish.FrostedDark:
            default:
                shell.Background = MakeVerticalGlass(
                    Color.FromArgb(224, 24, 27, 38),
                    Color.FromArgb(222, 16, 19, 28),
                    Color.FromArgb(230, 12, 14, 22));
                shell.BorderBrush = MakeRimBrush(
                    Color.FromArgb(92, 255, 255, 255),
                    Color.FromArgb(34, 255, 255, 255),
                    Color.FromArgb(56, 148, 163, 184));
                auroraBackdrop.Opacity = 0.34;
                break;
        }
    }

    private static LinearGradientBrush MakeVerticalGlass(Color top, Color mid, Color bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        brush.GradientStops.Add(new GradientStop(top, 0.0));
        brush.GradientStops.Add(new GradientStop(mid, 0.48));
        brush.GradientStops.Add(new GradientStop(bottom, 1.0));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush MakeRimBrush(Color start, Color mid, Color end)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0.8),
        };
        brush.GradientStops.Add(new GradientStop(start, 0.0));
        brush.GradientStops.Add(new GradientStop(mid, 0.5));
        brush.GradientStops.Add(new GradientStop(end, 1.0));
        brush.Freeze();
        return brush;
    }
}
