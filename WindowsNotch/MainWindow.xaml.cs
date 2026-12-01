using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
    private const double CollapsedWidth = 436;
    private const double CollapsedHeight = 48;
    private const double PeekWidth = 516;
    private const double PeekHeight = 58;
    private const double ExpandedWidth = 744;
    private const double ExpandedHeight = 418;

    private readonly string[] _startupArgs;
    private readonly SettingsStore _settingsStore = new();
    private readonly MediaService _mediaService = new();
    private readonly LyricsService _lyricsService = new();
    private readonly NotificationService _notificationService = new();
    private readonly ChatService _chatService = new();
    private readonly ActivityTrackerService _activityService = new();
    private readonly FileShelfService _shelfService = new();
    private readonly TodoParserService _todoService = new();
    private readonly YouTubeSearchService _searchService = new();
    private readonly BatteryPowerService _batteryService = new();
    private readonly NetworkService _networkService = new();
    private readonly BrightnessVolumeService _hardwareService = new();
    private readonly ClapDetectionService _clapService = new();
    private readonly GestureTrackingService _gestureService = new();
    private readonly UpdateService _updateService = new();
    private readonly SpeechAndGeminiService _voiceService = new();
    private readonly PhoneLinkService _phoneLinkService = new();

    private readonly DispatcherTimer _systemTick = new();
    private readonly DispatcherTimer _bubbleHideTimer = new();
    private readonly DispatcherTimer _dropletHideTimer = new();
    private readonly List<SearchTrackResult> _upNextQueue = new();

    private NotchViewState _state = NotchViewState.Droplet;
    private string _activeTab = "Media";
    private bool _isSystemLocked;
    private bool _isFullscreenAppActive;
    private IntPtr _hwnd;
    private int _tickCount;
    private bool _suppressSliderEvents;

    private string? _pendingPowerAction; // "restart" | "shutdown"
    private int _powerCountdownSec;
    private AlertEntry? _activeDropletAlert;
    private string _liveVoiceCaption = string.Empty;

    public MainWindow(string[]? startupArgs = null)
    {
        _startupArgs = startupArgs ?? Environment.GetCommandLineArgs();
        RenderOptions.ProcessRenderMode = RenderMode.Default;

        InitializeComponent();

        _bubbleHideTimer.Interval = TimeSpan.FromSeconds(5);
        _bubbleHideTimer.Tick += (_, _) =>
        {
            _bubbleHideTimer.Stop();
            SpeechBubbleBorder.Visibility = Visibility.Collapsed;
            SyncWindowBounds();
        };

        _dropletHideTimer.Interval = TimeSpan.FromSeconds(7);
        _dropletHideTimer.Tick += (_, _) =>
        {
            _dropletHideTimer.Stop();
            DropletBannerBorder.Visibility = Visibility.Collapsed;
            SyncWindowBounds();
        };

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        // NOTE: Do NOT apply DWMWA_SYSTEMBACKDROP_TYPE or DWMWA_WINDOW_CORNER_PREFERENCE to an
        // AllowsTransparency=True layered WPF window — Windows 11 DWM fills the entire HWND
        // rectangle with an opaque/gray acrylic backdrop behind the floating pill.
        Win32Native.RegisterPrivacyHotkey(_hwnd);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        SystemEvents.SessionSwitch += OnSessionSwitch;

        SyncWindowBounds();
        InitializeControlTabBindings();
        InitializeChatsSeed();
        RenderShelfList();
        RenderTodoList();
        RenderAlertsList();
        UpdateCaptionsButtonUi();
        SelectTab("Media");

        _lyricsService.LyricsUpdated += () => Dispatcher.BeginInvoke(() => UpdateMediaUi(_mediaService.Latest));
        _voiceService.HypothesisReceived += OnVoiceHypothesis;
        _voiceService.FinalTranscriptReceived += OnVoiceFinalTranscript;
        _voiceService.ListeningStateChanged += OnVoiceListeningStateChanged;

        InitializeGpuJango();
        StartDropletIntroMorph();
        UpdateCompactTelemetry();
        RefreshOpenAppsAndActivity();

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
        else
        {
            var hour = DateTime.Now.Hour;
            var greeting = hour < 12
                ? "Good morning! Click the pill to open all 9 tabs."
                : hour < 18
                    ? "Good afternoon! Jango is running on GPU transforms."
                    : "Good evening! Drop files on the pill to pin to Shelf.";
            ShowSpeechBubble(greeting, JangoMood.Happy, speak: false);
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

        ExpandedPanel.Visibility = next == NotchViewState.Expanded ? Visibility.Visible : Visibility.Collapsed;
        CollapseBtn.Visibility = next == NotchViewState.Expanded ? Visibility.Visible : Visibility.Collapsed;

        SyncWindowBounds();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(220);

        NotchShell.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease });
        NotchShell.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });

        if (next == NotchViewState.Expanded)
        {
            RefreshOpenAppsAndActivity();
        }
    }

    private void SyncWindowBounds()
    {
        double baseW = _state switch
        {
            NotchViewState.Expanded => ExpandedWidth + 56,
            NotchViewState.Peek => PeekWidth + 56,
            _ => CollapsedWidth + 56,
        };
        double baseH = _state switch
        {
            NotchViewState.Expanded => ExpandedHeight + 52,
            NotchViewState.Peek => PeekHeight + 52,
            _ => CollapsedHeight + 52,
        };

        if (SpeechBubbleBorder.Visibility == Visibility.Visible)
        {
            baseH += 76;
        }
        if (DropletBannerBorder.Visibility == Visibility.Visible)
        {
            baseH += 136;
        }

        Width = baseW;
        Height = baseH;
        AnchorTopCenter(baseW);
    }

    private void AnchorTopCenter(double width)
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - width) / 2.0;
        Top = area.Top + 4;
    }

    private void UpdateCompactTelemetry()
    {
        ClockText.Text = DateTime.Now.ToString("HH:mm");
        var (pct, charging, _) = _batteryService.Read();
        BatteryText.Text = charging ? $"⚡{pct}%" : $"{pct}%";
        var batBrush = pct <= 20 && !charging
            ? (Brush)Application.Current.Resources["AccentRoseBrush"]
            : charging
                ? (Brush)Application.Current.Resources["AccentEmeraldBrush"]
                : (Brush)Application.Current.Resources["SecondaryInkBrush"];
        BatteryText.Foreground = batBrush;

        if (ControlBatteryText is not null)
        {
            ControlBatteryText.Text = charging ? $"⚡ {pct}% AC" : $"🔋 {pct}% Bat";
            ControlBatteryText.Foreground = batBrush;
        }
    }

    private void ShowSpeechBubble(string message, JangoMood? mood = null, bool speak = true, bool userInitiated = false)
    {
        if (mood.HasValue) SetJangoMood(mood.Value);
        SpeechBubbleText.Text = message;
        SpeechBubbleBorder.Visibility = Visibility.Visible;
        SyncWindowBounds();
        _bubbleHideTimer.Stop();
        _bubbleHideTimer.Start();

        bool allowWhileMusic = userInitiated || !(_mediaService.IsPlaying && _settingsStore.Current.QuietVoiceDuringMusic);
        if (speak && _settingsStore.Current.TtsVoiceEnabled && !_isSystemLocked && allowWhileMusic)
        {
            SpeakTextAsync(message);
        }
    }

    private void PushDropletAlert(string title, string body, string source, string? todoId = null)
    {
        var entry = _notificationService.Enqueue(title, body, source, todoId);
        _activeDropletAlert = entry;
        DropletSourceText.Text = $"{entry.Source} · {entry.Timestamp}";
        DropletTitleText.Text = entry.Title;
        DropletBodyText.Text = entry.Body;
        DropletBannerBorder.Visibility = Visibility.Visible;
        SyncWindowBounds();
        _dropletHideTimer.Stop();
        _dropletHideTimer.Start();
        RenderAlertsList();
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
        if (_state != NotchViewState.Expanded)
        {
            TransitionTo(NotchViewState.Expanded);
        }
    }

    private void CollapseBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        TransitionTo(NotchViewState.Collapsed);
    }

    private void CloseBubble_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _bubbleHideTimer.Stop();
        SpeechBubbleBorder.Visibility = Visibility.Collapsed;
        SyncWindowBounds();
    }

    private void DropletDismiss_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _dropletHideTimer.Stop();
        DropletBannerBorder.Visibility = Visibility.Collapsed;
        SyncWindowBounds();
    }

    private void DropletDone_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_activeDropletAlert is not null)
        {
            _activeDropletAlert.Unread = false;
            if (!string.IsNullOrEmpty(_activeDropletAlert.TodoId))
            {
                var todo = _settingsStore.Todos.FirstOrDefault(t => t.Id == _activeDropletAlert.TodoId);
                if (todo is not null)
                {
                    todo.Completed = true;
                    _settingsStore.SaveTodos();
                    RenderTodoList();
                }
            }
        }
        _dropletHideTimer.Stop();
        DropletBannerBorder.Visibility = Visibility.Collapsed;
        SyncWindowBounds();
        RenderAlertsList();
    }

    private void DropletSnooze_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_activeDropletAlert?.TodoId is string todoId)
        {
            var todo = _settingsStore.Todos.FirstOrDefault(t => t.Id == todoId);
            if (todo is not null)
            {
                todo.DueAt = DateTimeOffset.Now.AddMinutes(10);
                todo.DueLabel = "Snoozed · 10m";
                todo.Reminded = false;
                _settingsStore.SaveTodos();
                RenderTodoList();
            }
        }
        _dropletHideTimer.Stop();
        DropletBannerBorder.Visibility = Visibility.Collapsed;
        SyncWindowBounds();
        ShowSpeechBubble("Snoozed reminder for 10 minutes.", JangoMood.Neutral, speak: false);
    }

    private void NotchShell_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText))
        {
            e.Effects = DragDropEffects.Copy;
            PrimaryStatusText.Text = "Drop to pin onto Shelf";
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void NotchShell_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        int added = 0;

        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var file in files)
            {
                if (string.IsNullOrWhiteSpace(file)) continue;
                bool isDir = Directory.Exists(file);
                _settingsStore.Shelf.Insert(0, new ShelfEntryRecord
                {
                    Kind = isDir ? "folder" : "file",
                    Name = Path.GetFileName(file.TrimEnd('\\')) is { Length: > 0 } n ? n : file,
                    PathOrContent = file,
                    AddedAt = DateTime.Now.ToString("HH:mm"),
                });
                added++;
            }
        }
        else if (e.Data.GetDataPresent(DataFormats.UnicodeText) && e.Data.GetData(DataFormats.UnicodeText) is string txt && !string.IsNullOrWhiteSpace(txt))
        {
            var clean = txt.Trim();
            _settingsStore.Shelf.Insert(0, new ShelfEntryRecord
            {
                Kind = "text",
                Name = clean.Length > 34 ? clean[..34] + "..." : clean,
                PathOrContent = clean,
                AddedAt = DateTime.Now.ToString("HH:mm"),
            });
            added++;
        }

        if (added > 0)
        {
            _settingsStore.SaveShelf();
            RenderShelfList();
            TransitionTo(NotchViewState.Expanded);
            SelectTab("Shelf");
            ShowSpeechBubble($"Pinned {added} item(s) to your Shelf.", JangoMood.Happy, speak: false);
        }
    }

    private async void OnSystemTick(object? sender, EventArgs e)
    {
        if (_isSystemLocked) return;
        _tickCount++;

        UpdateCompactTelemetry();

        // Fullscreen detection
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

        // Power countdown tick
        if (!string.IsNullOrEmpty(_pendingPowerAction))
        {
            _powerCountdownSec--;
            if (_powerCountdownSec <= 0)
            {
                var act = _pendingPowerAction;
                _pendingPowerAction = null;
                PowerCountdownBanner.Visibility = Visibility.Collapsed;
                ExecuteConfirmedPowerAction(act);
            }
            else
            {
                var label = _pendingPowerAction == "restart" ? "Restarting" : "Shutting down";
                PowerCountdownText.Text = $"{label} in {_powerCountdownSec}s — click Cancel Now to stop";
                PrimaryStatusText.Text = $"{label} in {_powerCountdownSec}s";
            }
        }

        // Poll real Windows SMTC media every 1 second while playing (2s when idle) for smooth karaoke & timestamps
        if (_mediaService.IsPlaying || _tickCount % 2 == 0)
        {
            var media = await _mediaService.PollAsync();
            UpdateMediaUi(media);
        }

        // Refresh open Windows apps & coding activity every 3 seconds when expanded
        if (_tickCount % 3 == 0 && _state == NotchViewState.Expanded)
        {
            RefreshOpenAppsAndActivity();
        }

        // Check due To-do reminders
        var now = DateTimeOffset.Now;
        bool todoUpdated = false;
        foreach (var todo in _settingsStore.Todos)
        {
            if (!todo.Completed && !todo.Reminded && todo.DueAt.HasValue && todo.DueAt.Value <= now)
            {
                todo.Reminded = true;
                todoUpdated = true;
                PushDropletAlert($"Reminder Due · {todo.Title}", $"Scheduled for {todo.DueLabel}", "To-do", todo.Id);
                ShowSpeechBubble($"Reminder: {todo.Title}", JangoMood.Surprised, speak: true);
            }
        }
        if (todoUpdated)
        {
            _settingsStore.SaveTodos();
            RenderTodoList();
        }

        // Sleepy mood after 75s idle
        int idle = Win32Native.GetUserIdleSeconds();
        if (idle >= 75 && !_mediaService.IsPlaying && _jangoMood != JangoMood.Sleepy)
        {
            SetJangoMood(JangoMood.Sleepy);
        }
        else if (idle < 5 && _jangoMood == JangoMood.Sleepy)
        {
            SetJangoMood(JangoMood.Neutral);
        }

        TickHealthyBreakAndStandby();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _isSystemLocked = true;
            _pendingPowerAction = null;
            PowerCountdownBanner.Visibility = Visibility.Collapsed;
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
            ShowSpeechBubble("Welcome back!", JangoMood.Happy, speak: false);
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
        _bubbleHideTimer.Stop();
        _dropletHideTimer.Stop();
        StopPrivacyAndBreakForLock();
        _gestureService.Dispose();
        _clapService.Dispose();
        _voiceService.Dispose();
    }
}
