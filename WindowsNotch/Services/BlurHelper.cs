using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace WindowsNotch.Services;

public enum NotchSurfaceTint
{
    Default,
    MediaWarm,
    ChargingEmerald,
    OnBatteryWarm,
    WhatsAppEmerald,
    ReminderAmber,
    UsbBlue,
    VolumeWarm,
    WifiCool,
}

/// <summary>
/// Manages smoked-glass translucent surfaces and event-tinted ambient glows for the
/// floating Dynamic Island pill and notification droplets without corrupting layered
/// AllowsTransparency="True" WPF windows with opaque DWM backdrop boxes.
/// Gracefully degrades on Remote Desktop or when Windows Transparency Effects are disabled.
/// </summary>
public static class BlurHelper
{
    public static bool IsTransparencyAvailable()
    {
        try
        {
            if (SystemParameters.IsRemoteSession || SystemParameters.HighContrast)
                return false;

            using var key = Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                writable: false);
            if (key?.GetValue("EnableTransparency") is int enabled)
            {
                return enabled != 0;
            }
            return true;
        }
        catch
        {
            return true;
        }
    }

    public static GlassFinish ResolveEffectiveFinish(GlassFinish requested)
    {
        if (!IsTransparencyAvailable())
        {
            return GlassFinish.ObsidianMatte;
        }
        return requested;
    }

    public static void ApplyPillSurface(Border pillBorder, GlassFinish requestedFinish, NotchSurfaceTint tint)
    {
        if (pillBorder is null) return;

        var finish = ResolveEffectiveFinish(requestedFinish);
        byte alpha = finish switch
        {
            GlassFinish.CrystalAcrylic => 214,
            GlassFinish.AuroraGlass => 228,
            GlassFinish.ObsidianMatte => 252,
            _ => 238, // FrostedDark
        };

        var (topLeftColor, midColor, bottomRightColor, borderColor) = tint switch
        {
            NotchSurfaceTint.ChargingEmerald => (
                Color.FromArgb(alpha, 18, 52, 34),
                Color.FromArgb(alpha, 14, 24, 20),
                Color.FromArgb(alpha, 9, 12, 16),
                Color.FromArgb(112, 74, 222, 128)),
            NotchSurfaceTint.WhatsAppEmerald => (
                Color.FromArgb(alpha, 24, 72, 44),
                Color.FromArgb(alpha, 15, 36, 25),
                Color.FromArgb(alpha, 11, 20, 17),
                Color.FromArgb(95, 74, 222, 128)),
            NotchSurfaceTint.ReminderAmber => (
                Color.FromArgb(alpha, 64, 58, 28),
                Color.FromArgb(alpha, 28, 30, 22),
                Color.FromArgb(alpha, 13, 15, 18),
                Color.FromArgb(96, 217, 195, 118)),
            NotchSurfaceTint.OnBatteryWarm or NotchSurfaceTint.VolumeWarm or NotchSurfaceTint.MediaWarm => (
                Color.FromArgb(alpha, 66, 46, 32),
                Color.FromArgb(alpha, 28, 21, 19),
                Color.FromArgb(alpha, 11, 11, 14),
                Color.FromArgb(62, 255, 232, 208)),
            NotchSurfaceTint.UsbBlue => (
                Color.FromArgb(alpha, 22, 42, 68),
                Color.FromArgb(alpha, 14, 20, 32),
                Color.FromArgb(alpha, 10, 12, 18),
                Color.FromArgb(96, 96, 165, 250)),
            NotchSurfaceTint.WifiCool => (
                Color.FromArgb(alpha, 46, 38, 34),
                Color.FromArgb(alpha, 21, 19, 20),
                Color.FromArgb(alpha, 11, 12, 15),
                Color.FromArgb(56, 226, 232, 240)),
            _ => finish switch
            {
                GlassFinish.CrystalAcrylic => (
                    Color.FromArgb(alpha, 34, 42, 56),
                    Color.FromArgb(alpha, 18, 22, 32),
                    Color.FromArgb(alpha, 12, 15, 22),
                    Color.FromArgb(78, 226, 232, 240)),
                GlassFinish.AuroraGlass => (
                    Color.FromArgb(alpha, 26, 48, 62),
                    Color.FromArgb(alpha, 22, 20, 44),
                    Color.FromArgb(alpha, 12, 14, 24),
                    Color.FromArgb(90, 56, 189, 248)),
                GlassFinish.ObsidianMatte => (
                    Color.FromArgb(alpha, 14, 16, 21),
                    Color.FromArgb(alpha, 11, 13, 17),
                    Color.FromArgb(alpha, 9, 10, 14),
                    Color.FromArgb(46, 255, 255, 255)),
                _ => (
                    Color.FromArgb(alpha, 38, 30, 26),
                    Color.FromArgb(alpha, 18, 17, 20),
                    Color.FromArgb(alpha, 11, 12, 15),
                    Color.FromArgb(54, 255, 255, 255)),
            }
        };

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0),
        };
        brush.GradientStops.Add(new GradientStop(topLeftColor, 0.0));
        brush.GradientStops.Add(new GradientStop(midColor, 0.52));
        brush.GradientStops.Add(new GradientStop(bottomRightColor, 1.0));
        brush.Freeze();

        var borderBrush = new SolidColorBrush(borderColor);
        borderBrush.Freeze();

        pillBorder.Background = brush;
        pillBorder.BorderBrush = borderBrush;
    }

    public static void ApplyDropletSurface(Border cardBorder, GlassFinish requestedFinish, AlertAppKind appKind)
    {
        if (cardBorder is null) return;

        var finish = ResolveEffectiveFinish(requestedFinish);
        byte alpha = finish switch
        {
            GlassFinish.CrystalAcrylic => 222,
            GlassFinish.ObsidianMatte => 250,
            _ => 240,
        };

        var (c1, c2, c3, stroke) = appKind switch
        {
            AlertAppKind.WhatsApp => (
                Color.FromArgb(alpha, 30, 82, 50),
                Color.FromArgb(alpha, 24, 52, 37),
                Color.FromArgb(alpha, 22, 26, 28),
                Color.FromArgb(90, 110, 231, 183)),
            AlertAppKind.Reminder => (
                Color.FromArgb(alpha, 90, 82, 42),
                Color.FromArgb(alpha, 48, 52, 38),
                Color.FromArgb(alpha, 28, 32, 34),
                Color.FromArgb(92, 234, 214, 132)),
            AlertAppKind.Usb => (
                Color.FromArgb(alpha, 28, 54, 88),
                Color.FromArgb(alpha, 20, 32, 48),
                Color.FromArgb(alpha, 18, 22, 30),
                Color.FromArgb(88, 96, 165, 250)),
            AlertAppKind.Power => (
                Color.FromArgb(alpha, 24, 68, 46),
                Color.FromArgb(alpha, 20, 36, 30),
                Color.FromArgb(alpha, 18, 22, 24),
                Color.FromArgb(88, 74, 222, 128)),
            _ => (
                Color.FromArgb(alpha, 44, 46, 50),
                Color.FromArgb(alpha, 34, 36, 40),
                Color.FromArgb(alpha, 26, 28, 33),
                Color.FromArgb(68, 255, 255, 255)),
        };

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0),
        };
        brush.GradientStops.Add(new GradientStop(c1, 0.0));
        brush.GradientStops.Add(new GradientStop(c2, 0.55));
        brush.GradientStops.Add(new GradientStop(c3, 1.0));
        brush.Freeze();

        var borderBrush = new SolidColorBrush(stroke);
        borderBrush.Freeze();

        cardBorder.Background = brush;
        cardBorder.BorderBrush = borderBrush;
    }

    public static void ApplyStackContainerSurface(Border stackBorder, GlassFinish requestedFinish)
    {
        if (stackBorder is null) return;

        var finish = ResolveEffectiveFinish(requestedFinish);
        byte alpha = finish == GlassFinish.ObsidianMatte ? (byte)250 : (byte)238;

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, 32, 38, 38), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, 46, 46, 46), 0.5));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, 36, 38, 42), 1.0));
        brush.Freeze();

        var borderBrush = new SolidColorBrush(Color.FromArgb(72, 255, 255, 255));
        borderBrush.Freeze();

        stackBorder.Background = brush;
        stackBorder.BorderBrush = borderBrush;
    }
}
