using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WindowsNotch.Services;

namespace WindowsNotch;

/// <summary>
/// Fullscreen Healthy Break overlay (blocking normal close with emergency hold),
/// fullscreen Privacy & Standby clock overlay (Ctrl+Alt+P / idle),
/// plus Design-QA screenshot & smoke-test CLI hooks.
/// </summary>
public partial class MainWindow
{
    private Window? _privacyWindow;
    private Window? _breakWindow;
    private int _activeUsageSeconds;

    private void TickHealthyBreakAndStandby()
    {
        var idleSec = Win32Native.GetUserIdleSeconds();
        var cfg = _settingsStore.Current;

        if (cfg.StandbyPrivacyEnabled && _privacyWindow is null && !_isFullscreenAppActive && !_mediaController.IsPlaying && idleSec >= cfg.StandbyIdleSeconds)
        {
            TogglePrivacyScreen();
        }

        if (cfg.HealthyBreaksEnabled && _breakWindow is null)
        {
            if (idleSec >= 180)
            {
                _activeUsageSeconds = 0;
            }
            else if (idleSec < 30)
            {
                _activeUsageSeconds++;
                if (_activeUsageSeconds == (cfg.BreakIntervalMinutes * 60) - 60)
                {
                    PushDropletAlert("Healthy Break in 1 Minute", "Wrap up your current line — eye rest starts in 60 seconds.", "REMINDER", kindOverride: AlertAppKind.Reminder);
                }
                else if (_activeUsageSeconds >= cfg.BreakIntervalMinutes * 60)
                {
                    _activeUsageSeconds = 0;
                    LaunchHealthyBreakOverlay();
                }
            }
        }
    }

    public void TogglePrivacyScreen()
    {
        if (_isSystemLocked || _isFullscreenAppActive) return;

        if (_privacyWindow is not null)
        {
            _privacyWindow.Close();
            _privacyWindow = null;
            return;
        }

        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            WindowState = WindowState.Maximized,
            Topmost = true,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.FromArgb(242, 6, 8, 12)),
            Cursor = Cursors.None,
        };

        var date = new TextBlock
        {
            Text = DateTime.Now.ToString("dddd d MMMM"),
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 18,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 6),
        };
        var clock = new TextBlock
        {
            Text = DateTime.Now.ToString("HH:mm"),
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontSize = 118,
            FontWeight = FontWeights.Light,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var (pct, charging, _) = _batteryService.Read();
        var statusLine = new TextBlock
        {
            Text = _mediaController.Latest.HasSession
                ? $"♪ {_mediaController.Latest.Title}  ·  {(charging ? "⚡ " : "")}{pct}%"
                : $"{(charging ? "⚡ Charging" : "On battery")}  ·  {pct}%",
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 26, 0, 0),
        };
        var hint = new TextBlock
        {
            Text = "Privacy Standby · Move mouse or press any key to resume",
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            FontSize = 11.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0),
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(date);
        stack.Children.Add(clock);
        stack.Children.Add(statusLine);
        stack.Children.Add(hint);
        win.Content = stack;

        var armedAt = Environment.TickCount64 + 450;
        var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tick.Tick += (_, _) =>
        {
            clock.Text = DateTime.Now.ToString("HH:mm");
            date.Text = DateTime.Now.ToString("dddd d MMMM");
        };
        tick.Start();

        void Dismiss()
        {
            if (Environment.TickCount64 < armedAt) return;
            tick.Stop();
            _privacyWindow = null;
            win.Close();
        }

        win.MouseMove += (_, _) => Dismiss();
        win.MouseDown += (_, _) => Dismiss();
        win.KeyDown += (_, _) => Dismiss();
        win.Closed += (_, _) => { tick.Stop(); _privacyWindow = null; };

        _privacyWindow = win;
        win.Show();
    }

    public void LaunchHealthyBreakOverlay()
    {
        if (_isSystemLocked || _breakWindow is not null) return;

        int remaining = Math.Max(30, _settingsStore.Current.BreakDurationSeconds);
        bool allowClose = false;

        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            WindowState = WindowState.Maximized,
            Topmost = true,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.FromArgb(242, 7, 11, 18)),
        };

        var timerText = new TextBlock
        {
            Text = FormatSec(remaining),
            Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 86,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var cueTitle = new TextBlock
        {
            Text = "20-20-20 Eye Rest · Stretch & Hydrate",
            Foreground = Brushes.White,
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 6),
        };
        var cueBody = new TextBlock
        {
            Text = "Look 20 feet away, roll your shoulders back, and drink a glass of water.",
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var emergencyBtn = new Button
        {
            Content = "Hold 2s for Emergency Dismiss",
            Style = (Style)Application.Current.Resources["DangerButtonStyle"],
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(0, 34, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
        holdTimer.Tick += (_, _) =>
        {
            holdTimer.Stop();
            allowClose = true;
            win.Close();
        };
        emergencyBtn.PreviewMouseLeftButtonDown += (_, _) =>
        {
            emergencyBtn.Content = "Holding... (release to keep resting)";
            holdTimer.Start();
        };
        emergencyBtn.PreviewMouseLeftButtonUp += (_, _) =>
        {
            holdTimer.Stop();
            emergencyBtn.Content = "Hold 2s for Emergency Dismiss";
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(timerText);
        stack.Children.Add(cueTitle);
        stack.Children.Add(cueBody);
        stack.Children.Add(emergencyBtn);
        win.Content = stack;

        var countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        countdown.Tick += (_, _) =>
        {
            remaining--;
            if (remaining <= 0)
            {
                countdown.Stop();
                allowClose = true;
                win.Close();
            }
            else
            {
                timerText.Text = FormatSec(remaining);
            }
        };
        countdown.Start();

        win.Closing += (_, ev) =>
        {
            if (!allowClose) ev.Cancel = true;
            else
            {
                countdown.Stop();
                holdTimer.Stop();
                _breakWindow = null;
            }
        };

        _breakWindow = win;
        win.Show();
    }

    private void StopPrivacyAndBreakForLock()
    {
        if (_privacyWindow is not null)
        {
            try { _privacyWindow.Close(); } catch { }
            _privacyWindow = null;
        }
        if (_breakWindow is not null)
        {
            try { _breakWindow.Hide(); } catch { }
            _breakWindow = null;
        }
    }

    /// <summary>
    /// --design-qa CLI hook: captures PNG screenshots of notch states, HUDs, droplets, and moods.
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

        TransitionTo(NotchViewState.Collapsed);
        ShowVolumeHud(62, false);
        CaptureWindowPng(Path.Combine(outDir, "hud_volume.png"));

        ShowWifiHud("Home Wi-Fi");
        CaptureWindowPng(Path.Combine(outDir, "hud_wifi.png"));

        ShowPowerHud(true, 79);
        CaptureWindowPng(Path.Combine(outDir, "hud_charging.png"));

        ShowPowerHud(false, 79);
        CaptureWindowPng(Path.Combine(outDir, "hud_on_battery.png"));

        ClearHudMode();
        var top = _notificationService.EnqueueDemoStack();
        ShowSingleDropletCard(top);
        CaptureWindowPng(Path.Combine(outDir, "droplet_single.png"));

        UnfoldNotificationStack();
        CaptureWindowPng(Path.Combine(outDir, "droplet_stack.png"));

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
        bool settingsOk = _settingsStore.Current is not null
            && Enum.IsDefined(typeof(GlassFinish), _settingsStore.Current.GlassFinish);
        var parsed = _todoService.Parse("call mom at 5pm", DateTimeOffset.Now);
        bool todoOk = parsed.DueAt.HasValue && parsed.Title.Contains("call mom", StringComparison.OrdinalIgnoreCase);
        bool hashOk = UpdateService.VerifySha256Hex(Array.Empty<byte>(), "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
        Application.Current.Shutdown(settingsOk && todoOk && hashOk ? 0 : 1);
    }
}
