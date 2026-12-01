using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using WindowsNotch.Services;

namespace WindowsNotch;

public enum NotchViewState { Droplet, Collapsed, Peek, Expanded, Hidden }

public partial class MainWindow : Window
{
    private const double CollapsedWidth = 396;
    private const double CollapsedHeight = 46;
    private const double PeekWidth = 480;
    private const double PeekHeight = 56;
    private const double ExpandedWidth = 700;
    private const double ExpandedHeight = 360;

    private readonly string[] _startupArgs;
    private readonly SettingsStore _settingsStore = new();
    private readonly MediaService _mediaService = new();
    private readonly LyricsService _lyricsService = new();
    private readonly NotificationService _notificationService = new();
    private readonly ChatService _chatService = new();
    private readonly ActivityTrackerService _activityService = new();
    private readonly FileShelfService _shelfService = new();
    private readonly TodoParserService _todoService = new();
    private readonly BatteryPowerService _batteryService = new();
    private readonly NetworkService _networkService = new();
    private readonly BrightnessVolumeService _hardwareService = new();
    private readonly ClapDetectionService _clapService = new();
    private readonly GestureTrackingService _gestureService = new();
    private readonly UpdateService _updateService = new();
    private readonly SpeechAndGeminiService _voiceService = new();
    private readonly PhoneLinkService _phoneLinkService = new();

    private readonly DispatcherTimer _systemTick = new();
    private NotchViewState _state = NotchViewState.Droplet;
    private bool _isSystemLocked;
    private bool _isFullscreenAppActive;
    private IntPtr _hwnd;

    public MainWindow(string[]? startupArgs = null)
    {
        _startupArgs = startupArgs ?? Environment.GetCommandLineArgs();

        // Release 1.20.1: Enforce hardware GPU rendering with automatic fallback
        RenderOptions.ProcessRenderMode = RenderMode.Default;

        InitializeComponent();

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.EnableRoundedCorners(_hwnd);
        Win32Native.EnableSmokedGlassBlur(_hwnd);
        Win32Native.RegisterPrivacyHotkey(_hwnd);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        SystemEvents.SessionSwitch += OnSessionSwitch;

        AnchorTopCenter(Width);
        InitializeGpuJango();
        StartDropletIntroMorph();
        UpdateCompactTelemetry();

        _systemTick.Interval = TimeSpan.FromSeconds(1);
        _systemTick.Tick += OnSystemTick;
        _systemTick.Start();

        if (Array.Exists(_startupArgs, a => string.Equals(a, "--design-qa", StringComparison.OrdinalIgnoreCase)))
        {
            RunDesignQaScreenshotSuite(_startupArgs);
        }
        else if (Array.Exists(_startupArgs, a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase)))
        {
            RunSmokeTestsAndExit();
        }
    }

    private void StartDropletIntroMorph()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(320);

        NotchScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
        NotchScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
        NotchTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, dur) { EasingFunction = ease });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(340) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            TransitionTo(NotchViewState.Collapsed);
        };
        timer.Start();
    }

    public void TransitionTo(NotchViewState next)
    {
        if (_state == next) return;
        _state = next;

        if (next == NotchViewState.Hidden)
        {
            Visibility = Visibility.Hidden;
            return;
        }

        Visibility = Visibility.Visible;
        var (w, h) = next switch
        {
            NotchViewState.Peek => (PeekWidth, PeekHeight),
            NotchViewState.Expanded => (ExpandedWidth, ExpandedHeight),
            _ => (CollapsedWidth, CollapsedHeight),
        };

        ExpandedPanel.Visibility = next == NotchViewState.Expanded
            ? Visibility.Visible
            : Visibility.Collapsed;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(220);

        NotchShell.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease });
        NotchShell.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
    }

    private void AnchorTopCenter(double width)
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - width) / 2.0;
        Top = area.Top + 6;
    }

    private void UpdateCompactTelemetry()
    {
        ClockText.Text = DateTime.Now.ToString("HH:mm");
        BatteryText.Text = $"{_batteryService.Percent}%";
    }

    private void NotchShell_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_state == NotchViewState.Collapsed)
        {
            TransitionTo(NotchViewState.Peek);
        }
    }

    private void NotchShell_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_state == NotchViewState.Peek)
        {
            TransitionTo(NotchViewState.Collapsed);
        }
    }

    private void NotchShell_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_state == NotchViewState.Expanded)
        {
            TransitionTo(NotchViewState.Collapsed);
        }
        else
        {
            TransitionTo(NotchViewState.Expanded);
        }
    }

    private void JangoHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            SetJangoMood(JangoMood.Love);
            SecondaryStatusText.Text = "Jango · Appreciate you!";
        }
        else
        {
            SetJangoMood(JangoMood.Surprised);
            SecondaryStatusText.Text = "Jango · Hey! Need a hand?";
        }
    }

    private void TabButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button btn) return;
        var tag = btn.Tag?.ToString() ?? "Media";
        ActiveTabSummaryText.Text = tag switch
        {
            "Apps" => "Apps · Open Windows list with instant switch, focus, and hover-to-close controls.",
            "Shelf" => "Shelf · Persistent drag-and-drop file, folder, and snippet tray under %APPDATA%\\WindowsNotch.",
            "Control" => "Control · Lock, Sleep, Restart/Shutdown countdowns, local Camera Gestures, Clap Controls, Breaks & SHA-256 Updates.",
            "Chats" => "Chats · Grouped WhatsApp, Instagram, Telegram, and Messenger threads with quick reply.",
            "Search" => "Search · Live YouTube search suggestions, in-notch playback, and Up-Next queue.",
            "Activity" => "Activity · Tracks Claude Code, Terminal, ChatGPT, Claude, and VS Code with live elapsed timers.",
            "Alerts" => "Alerts · Liquid droplet notification banners with stack view, Snooze, Done, and quick reply.",
            "Todo" => "To-do · Natural-language reminder parser (e.g. 'call mom at 5pm') saved locally.",
            _ => "Media · Synchronized karaoke lyrics, YouTube search playback, and live system captions.",
        };
    }

    private void OnSystemTick(object? sender, EventArgs e)
    {
        if (_isSystemLocked) return;

        UpdateCompactTelemetry();

        bool fs = Win32Native.IsForegroundWindowFullscreen(_hwnd);
        if (fs != _isFullscreenAppActive)
        {
            _isFullscreenAppActive = fs;
            if (fs && _settingsStore.Current.HideInFullscreen)
            {
                TransitionTo(NotchViewState.Hidden);
            }
            else if (!fs && _state == NotchViewState.Hidden)
            {
                TransitionTo(NotchViewState.Collapsed);
            }
        }

        TickHealthyBreakAndStandby();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _isSystemLocked = true;
            // Release camera, microphone, voice, privacy, and break listeners while locked
            _gestureService.PauseForLock();
            _clapService.PauseForLock();
            _voiceService.StopForLock();
            StopPrivacyAndBreakForLock();
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _isSystemLocked = false;
            if (_settingsStore.Current.HandGesturesEnabled) _gestureService.ResumeAfterUnlock();
            if (_settingsStore.Current.ClapControlsEnabled) _clapService.ResumeAfterUnlock();
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Native.WmHotkey && wParam.ToInt32() == Win32Native.PrivacyHotkeyId)
        {
            if (!_isSystemLocked && !_isFullscreenAppActive)
            {
                TogglePrivacyScreen();
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        Win32Native.UnregisterPrivacyHotkey(_hwnd);
        _systemTick.Stop();
        _gestureService.Dispose();
        _clapService.Dispose();
        _voiceService.Dispose();
    }
}
