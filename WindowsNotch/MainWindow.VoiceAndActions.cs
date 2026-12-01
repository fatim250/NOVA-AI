using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WindowsNotch.Services;

namespace WindowsNotch;

/// <summary>
/// Voice assistant coordination, healthy break & privacy standby orchestration,
/// plus Design-QA screenshot & smoke-test CLI hooks.
/// </summary>
public partial class MainWindow
{
    private bool _privacyScreenActive;
    private bool _healthyBreakActive;
    private int _activeUsageSeconds;

    private void TickHealthyBreakAndStandby()
    {
        var idleSec = Win32Native.GetUserIdleSeconds();
        var cfg = _settingsStore.Current;

        if (cfg.StandbyPrivacyEnabled && !_privacyScreenActive && !_isFullscreenAppActive && idleSec >= cfg.StandbyIdleSeconds)
        {
            TogglePrivacyScreen();
        }

        if (cfg.HealthyBreaksEnabled && !_healthyBreakActive)
        {
            if (idleSec >= 180)
            {
                _activeUsageSeconds = 0; // Reset active work timer after natural rest
            }
            else if (idleSec < 30)
            {
                _activeUsageSeconds++;
                if (_activeUsageSeconds >= cfg.BreakIntervalMinutes * 60)
                {
                    _healthyBreakActive = true;
                    _activeUsageSeconds = 0;
                    _notificationService.Enqueue("Healthy Break", "Time to stretch, hydrate, and rest your eyes.", "Breaks");
                }
            }
        }
    }

    public void TogglePrivacyScreen()
    {
        if (_isSystemLocked || _isFullscreenAppActive) return;
        _privacyScreenActive = !_privacyScreenActive;
    }

    private void StopPrivacyAndBreakForLock()
    {
        _privacyScreenActive = false;
        _healthyBreakActive = false;
    }

    /// <summary>
    /// --design-qa CLI hook: captures PNG screenshots of every notch state and Jango mood
    /// for visual regression testing.
    /// </summary>
    private void RunDesignQaScreenshotSuite(string[] args)
    {
        string outDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "WindowsNotch-QA");

        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--out", StringComparison.OrdinalIgnoreCase))
            {
                outDir = args[i + 1];
            }
        }

        Directory.CreateDirectory(outDir);
        foreach (var state in new[] { NotchViewState.Collapsed, NotchViewState.Peek, NotchViewState.Expanded })
        {
            TransitionTo(state);
            CaptureWindowPng(Path.Combine(outDir, $"notch_{state.ToString().ToLowerInvariant()}.png"));
        }

        foreach (JangoMood mood in Enum.GetValues(typeof(JangoMood)))
        {
            SetJangoMood(mood);
            CaptureWindowPng(Path.Combine(outDir, $"jango_{mood.ToString().ToLowerInvariant()}.png"));
        }

        Application.Current.Shutdown(0);
    }

    private void CaptureWindowPng(string path)
    {
        UpdateLayout();
        int w = Math.Max(1, (int)ActualWidth);
        int h = Math.Max(1, (int)ActualHeight);
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(this);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private void RunSmokeTestsAndExit()
    {
        bool settingsOk = _settingsStore.Current is not null;
        var parsed = _todoService.Parse("call mom at 5pm", DateTimeOffset.Now);
        bool todoOk = parsed.DueAt.HasValue && parsed.Title.Contains("call mom", StringComparison.OrdinalIgnoreCase);
        bool hashOk = UpdateService.VerifySha256Hex(Array.Empty<byte>(), "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
        Application.Current.Shutdown(settingsOk && todoOk && hashOk ? 0 : 1);
    }
}
