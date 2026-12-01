using System;
using System.Threading;
using System.Windows;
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
    private const double CollapsedWidth = 340;
    private const double CollapsedHeight = 46;
    private const double PeekWidth = 440;
    private const double PeekHeight = 64;
    private const double ExpandedWidth = 760;
    private const double ExpandedHeight = 390;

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

    public MainWindow()
    {
        // Release 1.20.1: Enforce hardware GPU rendering with automatic fallback
        RenderOptions.ProcessRenderMode = RenderMode.Default;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Width = 48;
        Height = 48;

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

        InitializeGpuJango();
        StartDropletIntroMorph();

        _systemTick.Interval = TimeSpan.FromSeconds(1);
        _systemTick.Tick += OnSystemTick;
        _systemTick.Start();

        var args = Environment.GetCommandLineArgs();
        if (Array.Exists(args, a => string.Equals(a, "--design-qa", StringComparison.OrdinalIgnoreCase)))
        {
            RunDesignQaScreenshotSuite(args);
        }
        else if (Array.Exists(args, a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase)))
        {
            RunSmokeTestsAndExit();
        }
    }

    private void StartDropletIntroMorph()
    {
        AnchorTopCenter(48);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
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

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(220);
        var area = SystemParameters.WorkArea;
        var left = area.Left + (area.Width - w) / 2.0;

        BeginAnimation(WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease });
        BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
        BeginAnimation(LeftProperty, new DoubleAnimation(left, dur) { EasingFunction = ease });
    }

    private void AnchorTopCenter(double width)
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - width) / 2.0;
        Top = area.Top + 8;
    }

    private void OnSystemTick(object? sender, EventArgs e)
    {
        if (_isSystemLocked) return;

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
