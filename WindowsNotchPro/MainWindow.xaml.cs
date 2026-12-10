using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using WindowsNotchPro.Services;

namespace WindowsNotchPro;

public partial class MainWindow : Window
{
    private const double CollapsedWidth = 248;
    private const double CollapsedHeight = 48;
    private const double CollapsedNotifyWidth = 376;
    private const double CollapsedNotifyHeight = 108;
    private const double ExpandedWidth = 688;
    private const double ExpandedHeight = 352;
    private const double ExpandedNotifyHeight = 408;
    private const int WmSettingChange = 0x001A;
    private const int WmDpiChanged = 0x02E0;
    private const int WmThemeChanged = 0x031A;
    private const int WmDwmColorizationColorChanged = 0x0320;
    private const int SapiSpeakAsyncPurge = 3; // SVSFlagsAsync (1) | SVSFPurgeBeforeSpeak (2)

    private readonly SettingsStore _settingsStore;
    private readonly SafeFileManager _fileManager;
    private readonly SafeAppManager _appManager;
    private readonly SecurityVault _securityVault;
    private readonly MediaController _mediaController;
    private readonly NotificationService _notificationService;
    private readonly CommandParser _commandParser;
    private readonly SystemControlService _systemControl;
    private readonly SystemTelemetryService _telemetryService;
    private readonly NovaAutonomyEngine _autonomyEngine;
    private readonly CompanionServer _companionServer;
    private string? _activeApprovalHash;
    private bool _showingAutonomyHistory;

    private NotchSettings _settings;
    private IntPtr _hwnd;
    private object? _sapiVoice;
    private Type? _sapiVoiceType;
    private bool _isListening;
    private bool _ttsMuted;
    private bool _isExpanded;
    private bool _autoAurora = true;
    private int _auroraIndex;
    private bool _keepAwakeActive;
    private CancellationTokenSource? _patrolCts;

    private readonly DispatcherTimer _clockTimer = new();
    private readonly DispatcherTimer _auroraTimer = new();
    private readonly DispatcherTimer _focusTimer = new();
    private int _focusSecondsRemaining = 25 * 60;
    private bool _focusRunning;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private static readonly (Color Primary, Color Secondary)[] AuroraThemes =
    {
        (Color.FromRgb(56, 189, 248), Color.FromRgb(139, 92, 246)),  // Aurora Cyan-Violet
        (Color.FromRgb(236, 72, 153), Color.FromRgb(168, 85, 247)),  // Rose-Magenta
        (Color.FromRgb(52, 211, 153), Color.FromRgb(20, 184, 166)),  // Emerald Pulse
        (Color.FromRgb(245, 158, 11), Color.FromRgb(249, 115, 22)),  // Solar Amber
    };

    public MainWindow()
    {
        InitializeComponent();

        _settingsStore = new SettingsStore(AuditLogger.Instance);
        _settings = _settingsStore.Load();

        _fileManager = new SafeFileManager(AuditLogger.Instance);
        _appManager = new SafeAppManager(AuditLogger.Instance);
        _securityVault = new SecurityVault(AuditLogger.Instance);
        _mediaController = new MediaController(AuditLogger.Instance);
        _notificationService = new NotificationService(Dispatcher, _settings.NotificationsEnabled);
        _commandParser = new CommandParser(_fileManager, _appManager, _securityVault, _mediaController, AuditLogger.Instance);
        _systemControl = new SystemControlService(AuditLogger.Instance);
        _telemetryService = new SystemTelemetryService();
        _autonomyEngine = new NovaAutonomyEngine(
            _appManager,
            _fileManager,
            _mediaController,
            _systemControl,
            AuditLogger.Instance,
            startFocusMinutes: mins =>
            {
                Dispatcher.Invoke(() =>
                {
                    _focusSecondsRemaining = Math.Clamp(mins, 1, 180) * 60;
                    _focusRunning = true;
                    FocusTimerToggleBtn.Content = "Pause";
                    FocusTimerText.Text = TimeSpan.FromSeconds(_focusSecondsRemaining).ToString(@"mm\:ss");
                });
            },
            telemetry: _telemetryService);
        _autonomyEngine.TaskUpdated += task => Dispatcher.BeginInvoke(() => UpdateAutonomyBanner(task));
        _companionServer = new CompanionServer(
            _commandParser,
            _securityVault,
            _settingsStore,
            _notificationService,
            _mediaController,
            AuditLogger.Instance);

        _autoAurora = _settings.AutoAurora;
        _auroraIndex = Math.Clamp(_settings.ThemeIndex, 0, AuroraThemes.Length - 1);
        _ttsMuted = _settings.TtsMuted;
        _commandParser.SetAssistantName(_settings.AssistantName);

        AssistantNameText.Text = _commandParser.AssistantName;
        CollapsedStatusText.Text = $"{_commandParser.AssistantName} · Armed";
        AutoAuroraButton.Content = _autoAurora ? "Auto" : "Manual";
        MuteTtsButton.Content = _ttsMuted ? "Voice: Muted" : "Voice: On";

        CommandInputBox.TextChanged += (_, _) =>
        {
            CommandPlaceholder.Visibility = string.IsNullOrEmpty(CommandInputBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        };

        _notificationService.ActiveChanged += OnNotificationChanged;
        _mediaController.SessionChanged += OnMediaSessionChanged;

        ConfigureSpeechSynthesis();
        ConfigureTimers();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeInterop.EnableRoundedCorners(_hwnd);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);
        SystemEvents.UserPreferenceChanged += OnSystemUserPreferenceChanged;

        // Automatically match Windows Light/Dark/Transparency/High-Contrast appearance when enabled
        if (_settings.AutoGlassFinish)
        {
            SyncGlassFinishToWindowsAppearance(notifyOnChange: false, forceApply: true);
        }
        else
        {
            ApplyGlassFinish(_settings.GlassFinish, persist: false);
        }
        ApplyAuroraTheme(AuroraThemes[_auroraIndex].Primary, AuroraThemes[_auroraIndex].Secondary);
        AnchorTopCenter(CollapsedWidth);

        _mediaController.Start();

        _companionServer.OnCommandExecuted += reply =>
        {
            Dispatcher.Invoke(() =>
            {
                AssistantReplyText.Text = reply;
                SpeakReply(reply);
            });
        };
        _companionServer.OnSettingsUpdated += updated =>
        {
            Dispatcher.Invoke(() =>
            {
                _settings = updated;
                _autoAurora = updated.AutoAurora;
                _auroraIndex = Math.Clamp(updated.ThemeIndex, 0, AuroraThemes.Length - 1);
                _ttsMuted = updated.TtsMuted;
                _notificationService.SetEnabled(updated.NotificationsEnabled);
                AutoAuroraButton.Content = _autoAurora ? "Auto" : "Manual";
                MuteTtsButton.Content = _ttsMuted ? "Voice: Muted" : "Voice: On";
                if (updated.AutoGlassFinish)
                {
                    SyncGlassFinishToWindowsAppearance(notifyOnChange: false, forceApply: true);
                }
                else
                {
                    ApplyGlassFinish(updated.GlassFinish, persist: false);
                }
                ApplyAuroraTheme(AuroraThemes[_auroraIndex].Primary, AuroraThemes[_auroraIndex].Secondary);
            });
        };
        _companionServer.Start();

        AuditLogger.Instance.Log(
            "system",
            "notch_started",
            "allowed",
            $"Per-Monitor V2 DPI · Finish={_settings.GlassFinish} (Auto={_settings.AutoGlassFinish}) · Companion={_companionServer.ListenUrl}");
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnSystemUserPreferenceChanged;
        StopKeepAwakePatrol();
        _autonomyEngine.CancelActiveTask();
        _clockTimer.Stop();
        _auroraTimer.Stop();
        _focusTimer.Stop();
        _mediaController.Dispose();
        _notificationService.Dispose();
        _companionServer.Dispose();
        if (_sapiVoice is not null)
        {
            Marshal.FinalReleaseComObject(_sapiVoice);
            _sapiVoice = null;
        }
    }

    private void OnSystemUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility or UserPreferenceCategory.Color)
        {
            Dispatcher.BeginInvoke(() => SyncGlassFinishToWindowsAppearance(notifyOnChange: true));
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmDpiChanged)
        {
            Dispatcher.BeginInvoke(() => AnchorTopCenter(GetTargetWidth()));
        }
        else if (msg is WmSettingChange or WmThemeChanged or WmDwmColorizationColorChanged)
        {
            Dispatcher.BeginInvoke(() => SyncGlassFinishToWindowsAppearance(notifyOnChange: true));
        }
        return IntPtr.Zero;
    }

    private double GetTargetWidth()
    {
        bool bannerVisible = AutonomyTaskBanner?.Visibility == Visibility.Visible;
        if (_isExpanded) return ExpandedWidth;
        if (bannerVisible) return Math.Max(CollapsedNotifyWidth, 460);
        return _notificationService.HasActive ? CollapsedNotifyWidth : CollapsedWidth;
    }

    private double GetTargetHeight()
    {
        double height = _isExpanded
            ? (_notificationService.HasActive ? ExpandedNotifyHeight : ExpandedHeight)
            : (_notificationService.HasActive ? CollapsedNotifyHeight : CollapsedHeight);
        if (AutonomyTaskBanner?.Visibility == Visibility.Visible)
        {
            height += AutonomyHistoryListPanel?.Visibility == Visibility.Visible ? 176 : 86;
        }
        return height;
    }

    private void AnchorTopCenter(double targetWidth)
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - targetWidth) / 2.0;
        Top = area.Top + 6;
    }

    private void ConfigureSpeechSynthesis()
    {
        try
        {
            _sapiVoiceType = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (_sapiVoiceType is not null)
            {
                _sapiVoice = Activator.CreateInstance(_sapiVoiceType);
                if (_sapiVoice is not null)
                {
                    _sapiVoiceType.InvokeMember("Rate", BindingFlags.SetProperty, null, _sapiVoice, new object[] { 1 });
                    _sapiVoiceType.InvokeMember("Volume", BindingFlags.SetProperty, null, _sapiVoice, new object[] { 95 });
                }
            }
        }
        catch (Exception ex)
        {
            AuditLogger.Instance.Log("system", "tts_init_warning", "warning", ex.Message);
        }
    }

    private void ConfigureTimers()
    {
        _clockTimer.Interval = TimeSpan.FromSeconds(1);
        _clockTimer.Tick += (_, _) => CollapsedClockText.Text = DateTime.Now.ToString("HH:mm");
        _clockTimer.Start();
        CollapsedClockText.Text = DateTime.Now.ToString("HH:mm");

        _auroraTimer.Interval = TimeSpan.FromSeconds(4.5);
        _auroraTimer.Tick += (_, _) =>
        {
            if (!_autoAurora) return;
            // Pause ambient color animation while collapsed & idle to minimize idle CPU/GPU wakeups
            if (!_isExpanded && !_isListening && !_notificationService.HasActive) return;
            _auroraIndex = (_auroraIndex + 1) % AuroraThemes.Length;
            ApplyAuroraTheme(AuroraThemes[_auroraIndex].Primary, AuroraThemes[_auroraIndex].Secondary);
        };
        _auroraTimer.Start();

        _focusTimer.Interval = TimeSpan.FromSeconds(1);
        _focusTimer.Tick += (_, _) =>
        {
            if (!_focusRunning) return;
            if (_focusSecondsRemaining > 0)
            {
                _focusSecondsRemaining--;
                var ts = TimeSpan.FromSeconds(_focusSecondsRemaining);
                FocusTimerText.Text = ts.ToString(@"mm\:ss");
            }
            else
            {
                _focusRunning = false;
                FocusTimerToggleBtn.Content = "Focus";
                _notificationService.Enqueue("Focus session complete", "Your focus timer has finished.", "Focus Timer");
                SpeakReply("Focus session complete.");
            }
        };
        _focusTimer.Start();
    }

    private void ApplyAuroraTheme(Color primary, Color secondary)
    {
        var duration = TimeSpan.FromMilliseconds(1200);
        var animA = new ColorAnimation(primary, duration);
        var animB = new ColorAnimation(secondary, duration);
        Timeline.SetDesiredFrameRate(animA, 60);
        Timeline.SetDesiredFrameRate(animB, 60);
        AuroraStopPrimary.BeginAnimation(GradientStop.ColorProperty, animA);
        AuroraStopSecondary.BeginAnimation(GradientStop.ColorProperty, animB);
        CollapsedOrbCore.BeginAnimation(GradientStop.ColorProperty, animA);
        ExpandedOrbCore.BeginAnimation(GradientStop.ColorProperty, animA);
    }

    private void SyncGlassFinishToWindowsAppearance(bool notifyOnChange, bool forceApply = false)
    {
        if (!_settings.AutoGlassFinish) return;

        var (resolvedFinish, reason) = BlurHelper.ResolveFinishForWindowsAppearance();
        bool changed = resolvedFinish != _settings.GlassFinish;
        if (!changed && !forceApply) return;

        ApplyGlassFinish(resolvedFinish, persist: changed);
        if (changed && notifyOnChange)
        {
            _notificationService.Enqueue(
                $"Glass finish: {resolvedFinish}",
                $"{reason}. Saved to settings and applied.",
                "Appearance",
                durationMs: 3200);
        }
    }

    private void ApplyGlassFinish(GlassFinish finish, bool persist)
    {
        _settings.GlassFinish = finish;
        BlurHelper.ApplyFinish(_hwnd, finish, NotchShell, AuroraBackdrop);
        UpdateFinishButtonHighlights(finish);

        if (persist)
        {
            _settingsStore.Save(_settings);
        }
    }

    private void UpdateFinishButtonHighlights(GlassFinish active)
    {
        bool autoMode = _settings.AutoGlassFinish;
        FinishAutoBtn.Background = new SolidColorBrush(autoMode ? Color.FromArgb(72, 56, 189, 248) : Color.FromArgb(20, 255, 255, 255));
        FinishAutoBtn.BorderBrush = new SolidColorBrush(autoMode ? Color.FromArgb(156, 103, 232, 249) : Color.FromArgb(32, 255, 255, 255));

        var buttons = new (Button Btn, GlassFinish Finish)[]
        {
            (FinishFrostedBtn, GlassFinish.FrostedDark),
            (FinishCrystalBtn, GlassFinish.CrystalAcrylic),
            (FinishObsidianBtn, GlassFinish.ObsidianMatte),
            (FinishAuroraBtn, GlassFinish.AuroraGlass),
        };

        foreach (var (btn, f) in buttons)
        {
            bool isSelected = f == active;
            byte alpha = isSelected ? (autoMode ? (byte)38 : (byte)64) : (byte)20;
            btn.Background = new SolidColorBrush(isSelected ? Color.FromArgb(alpha, 56, 189, 248) : Color.FromArgb(20, 255, 255, 255));
            btn.BorderBrush = new SolidColorBrush(isSelected ? Color.FromArgb(autoMode ? (byte)84 : (byte)140, 103, 232, 249) : Color.FromArgb(32, 255, 255, 255));
        }
    }

    private void AnimateWindowBounds(bool pulseScale = false)
    {
        var targetW = GetTargetWidth();
        var targetH = GetTargetHeight();
        var area = SystemParameters.WorkArea;
        var targetLeft = area.Left + (area.Width - targetW) / 2.0;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(220);

        var animW = new DoubleAnimation(targetW, duration) { EasingFunction = ease };
        var animH = new DoubleAnimation(targetH, duration) { EasingFunction = ease };
        var animL = new DoubleAnimation(targetLeft, duration) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(animW, 60);
        Timeline.SetDesiredFrameRate(animH, 60);
        Timeline.SetDesiredFrameRate(animL, 60);

        BeginAnimation(WidthProperty, animW);
        BeginAnimation(HeightProperty, animH);
        BeginAnimation(LeftProperty, animL);

        if (pulseScale)
        {
            var scaleAnim = new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(scaleAnim, 60);
            NotchScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            NotchScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        }
    }

    private void SetExpanded(bool expand)
    {
        if (_isExpanded == expand) return;
        _isExpanded = expand;

        AnimateWindowBounds(pulseScale: true);
        NotchShell.CornerRadius = new CornerRadius(expand || _notificationService.HasActive ? 26 : 22);
        CollapsedPillView.Visibility = expand ? Visibility.Collapsed : Visibility.Visible;
        ExpandedCardView.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;

        if (expand)
        {
            Activate();
            CommandInputBox.Focus();
        }
    }

    private void OnNotificationChanged(NotchNotification? active, int queuedCount)
    {
        if (active is null)
        {
            NotificationBanner.Visibility = Visibility.Collapsed;
            NotchShell.CornerRadius = new CornerRadius(_isExpanded ? 26 : 22);
            AnimateWindowBounds();
            return;
        }

        var suffix = queuedCount > 0 ? $" (+{queuedCount})" : string.Empty;
        NotificationTitleText.Text = $"{active.Title} · {active.Source}{suffix}";
        NotificationBodyText.Text = active.Body;
        NotificationBanner.Visibility = Visibility.Visible;
        NotchShell.CornerRadius = new CornerRadius(26);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var pulse = new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease };
        var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(pulse, 60);
        Timeline.SetDesiredFrameRate(fade, 60);
        NotificationScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        NotificationScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        NotificationBanner.BeginAnimation(OpacityProperty, fade);

        AnimateWindowBounds();
    }

    private void OnMediaSessionChanged(MediaSessionState state)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!state.HasSession)
            {
                MediaTrackText.Text = "Media: No active session";
                MediaPlayPauseBtn.Content = "Play/Pause";
                return;
            }

            var artistSuffix = string.IsNullOrWhiteSpace(state.Artist) ? string.Empty : $" — {state.Artist}";
            MediaTrackText.Text = $"{state.Title}{artistSuffix}";
            MediaPlayPauseBtn.Content = state.IsPlaying ? "Pause" : "Play";
        });
    }

    private void SpeakReply(string reply)
    {
        if (_ttsMuted || string.IsNullOrWhiteSpace(reply) || _sapiVoice is null || _sapiVoiceType is null) return;
        try
        {
            _sapiVoiceType.InvokeMember(
                "Speak",
                BindingFlags.InvokeMethod,
                null,
                _sapiVoice,
                new object[] { reply, SapiSpeakAsyncPurge });
        }
        catch
        {
            // Ignore audio device contention errors
        }
    }

    private async Task ExecuteUserPromptAsync(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return;

        // Close Windows Voice Typing before speaking back so speaker audio never loops back into the mic
        if (_isListening)
        {
            _isListening = false;
            VoiceListenButton.Content = "Mic";
            ToggleWindowsVoiceTyping();
        }

        VoiceStateSubtitle.Text = "Processing...";

        if (NovaAutonomyEngine.CanPlanWorkflow(prompt))
        {
            var taskResult = await _autonomyEngine.RunWorkflowAsync(prompt);
            AssistantReplyText.Text = taskResult.FinalReport;
            VoiceStateSubtitle.Text = $"Autonomy · {NovaPermissionPolicy.FormatStatusBadge(taskResult.Status)}";
            SpeakReply(taskResult.FinalReport);
            return;
        }

        var result = await _commandParser.ExecuteAsync(prompt);

        AssistantNameText.Text = _commandParser.AssistantName;
        CollapsedStatusText.Text = $"{_commandParser.AssistantName} · Armed";
        AssistantReplyText.Text = result.Reply;
        VoiceStateSubtitle.Text = result.Succeeded ? "Native Win32 · Ready" : "Action blocked by policy";

        if (_settings.AssistantName != _commandParser.AssistantName)
        {
            _settings.AssistantName = _commandParser.AssistantName;
            _settingsStore.Save(_settings);
        }

        if (result.ToggleAutoGlassFinish.HasValue)
        {
            _settings.AutoGlassFinish = result.ToggleAutoGlassFinish.Value;
            if (_settings.AutoGlassFinish)
            {
                SyncGlassFinishToWindowsAppearance(notifyOnChange: true, forceApply: true);
            }
            else
            {
                UpdateFinishButtonHighlights(_settings.GlassFinish);
                _settingsStore.Save(_settings);
            }
        }
        else if (result.RequestedFinish.HasValue)
        {
            _settings.AutoGlassFinish = false;
            ApplyGlassFinish(result.RequestedFinish.Value, persist: true);
        }

        if (!result.Succeeded)
        {
            _notificationService.Enqueue("Policy Guard", result.Reply, "Security");
        }

        if (result.TriggerLockWorkstation)
        {
            StopKeepAwakePatrol();
            NativeInterop.LockWorkstation();
        }
        else if (result.ToggleKeepAwake.HasValue)
        {
            SetKeepAwake(result.ToggleKeepAwake.Value);
        }

        SpeakReply(result.Reply);
    }

    private static void ToggleWindowsVoiceTyping()
    {
        const byte vkLWin = 0x5B;
        const byte vkH = 0x48;
        const uint keyEventKeyUp = 0x0002;
        keybd_event(vkLWin, 0, 0, UIntPtr.Zero);
        keybd_event(vkH, 0, 0, UIntPtr.Zero);
        keybd_event(vkH, 0, keyEventKeyUp, UIntPtr.Zero);
        keybd_event(vkLWin, 0, keyEventKeyUp, UIntPtr.Zero);
    }

    private void SetKeepAwake(bool enabled)
    {
        if (enabled == _keepAwakeActive) return;
        _keepAwakeActive = enabled;
        KeepAwakeButton.Content = enabled ? "Coffee: Always" : "Coffee: Off";

        if (enabled)
        {
            NativeInterop.ResetEmergencyStop();
            _patrolCts = new CancellationTokenSource();
            var ct = _patrolCts.Token;
            _notificationService.Enqueue("Keep-Awake Active", "Mouse patrol enabled. Press Esc to stop.", "Coffee");
            _ = Task.Run(async () =>
            {
                var rng = new Random();
                while (!ct.IsCancellationRequested && !NativeInterop.IsEmergencyStopped())
                {
                    int x = rng.Next(260, 920);
                    int y = rng.Next(200, 620);
                    NativeInterop.MoveMouseSmooth(x, y, 420);
                    await Task.Delay(TimeSpan.FromSeconds(18), ct);
                }
            }, ct);
        }
        else
        {
            StopKeepAwakePatrol();
        }
    }

    private void StopKeepAwakePatrol()
    {
        _keepAwakeActive = false;
        KeepAwakeButton.Content = "Coffee: Off";
        NativeInterop.TriggerEmergencyStop();
        _patrolCts?.Cancel();
        _patrolCts?.Dispose();
        _patrolCts = null;
    }

    // --- UI Event Handlers ---
    private void Window_MouseEnter(object sender, MouseEventArgs e) => SetExpanded(true);

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!CommandInputBox.IsKeyboardFocused && !_isListening)
        {
            SetExpanded(false);
        }
    }

    private void CollapsedPill_Click(object sender, MouseButtonEventArgs e) => SetExpanded(true);
    private void CollapseNotch_Click(object sender, RoutedEventArgs e) => SetExpanded(false);
    private void DismissNotification_Click(object sender, RoutedEventArgs e) => _notificationService.DismissCurrent();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            StopKeepAwakePatrol();
            SetExpanded(false);
        }
    }

    private async void CommandInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            var text = CommandInputBox.Text.Trim();
            CommandInputBox.Clear();
            await ExecuteUserPromptAsync(text);
        }
    }

    private async void SubmitCommand_Click(object sender, RoutedEventArgs e)
    {
        var text = CommandInputBox.Text.Trim();
        CommandInputBox.Clear();
        await ExecuteUserPromptAsync(text);
    }

    private void VoiceListen_Click(object sender, RoutedEventArgs e)
    {
        _isListening = !_isListening;
        if (_isListening)
        {
            // Stop any active SAPI playback before opening microphone so TTS never echoes into voice input
            if (_sapiVoice is not null && _sapiVoiceType is not null)
            {
                try
                {
                    _sapiVoiceType.InvokeMember("Speak", BindingFlags.InvokeMethod, null, _sapiVoice, new object[] { string.Empty, SapiSpeakAsyncPurge });
                }
                catch { }
            }
            CommandInputBox.Focus();
            VoiceListenButton.Content = "Listening";
            VoiceStateSubtitle.Text = "Windows Voice Typing active — speak & press Enter";
            ApplyAuroraTheme(Color.FromRgb(20, 184, 166), Color.FromRgb(56, 189, 248));
            ToggleWindowsVoiceTyping();
        }
        else
        {
            VoiceListenButton.Content = "Mic";
            VoiceStateSubtitle.Text = "Native Win32 · Ready";
            ToggleWindowsVoiceTyping();
        }
    }

    private void AutoGlassFinish_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoGlassFinish = !_settings.AutoGlassFinish;
        if (_settings.AutoGlassFinish)
        {
            var (resolvedFinish, reason) = BlurHelper.ResolveFinishForWindowsAppearance();
            ApplyGlassFinish(resolvedFinish, persist: true);
            _notificationService.Enqueue(
                $"Glass finish: {resolvedFinish}",
                $"Auto appearance enabled. {reason}.",
                "Appearance",
                durationMs: 3200);
        }
        else
        {
            UpdateFinishButtonHighlights(_settings.GlassFinish);
            _settingsStore.Save(_settings);
        }
    }

    private void GlassFinish_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && Enum.TryParse<GlassFinish>(btn.Tag?.ToString(), ignoreCase: true, out var finish))
        {
            _settings.AutoGlassFinish = false;
            ApplyGlassFinish(finish, persist: true);
            _notificationService.Enqueue($"Glass finish: {finish}", "Saved to settings and applied to the Dynamic Notch surface.", "Appearance", durationMs: 3200);
        }
    }

    private void ThemeDot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int idx))
        {
            _autoAurora = false;
            _auroraIndex = Math.Clamp(idx, 0, AuroraThemes.Length - 1);
            ApplyAuroraTheme(AuroraThemes[_auroraIndex].Primary, AuroraThemes[_auroraIndex].Secondary);
            AutoAuroraButton.Content = "Manual";
            _settings.AutoAurora = false;
            _settings.ThemeIndex = _auroraIndex;
            _settingsStore.Save(_settings);
        }
    }

    private void AutoAurora_Click(object sender, RoutedEventArgs e)
    {
        _autoAurora = !_autoAurora;
        AutoAuroraButton.Content = _autoAurora ? "Auto" : "Manual";
        _settings.AutoAurora = _autoAurora;
        _settingsStore.Save(_settings);
    }

    private async void MediaPrev_Click(object sender, RoutedEventArgs e) => await _mediaController.PreviousAsync();
    private async void MediaPlayPause_Click(object sender, RoutedEventArgs e) => await _mediaController.PlayPauseAsync();
    private async void MediaNext_Click(object sender, RoutedEventArgs e) => await _mediaController.NextAsync();

    private void FocusTimerToggle_Click(object sender, RoutedEventArgs e)
    {
        _focusRunning = !_focusRunning;
        FocusTimerToggleBtn.Content = _focusRunning ? "Pause" : "Focus";
    }

    private void KeepAwake_Click(object sender, RoutedEventArgs e) => SetKeepAwake(!_keepAwakeActive);

    private void MuteTts_Click(object sender, RoutedEventArgs e)
    {
        _ttsMuted = !_ttsMuted;
        MuteTtsButton.Content = _ttsMuted ? "Voice: Muted" : "Voice: On";
        _settings.TtsMuted = _ttsMuted;
        _settingsStore.Save(_settings);
        if (_ttsMuted && _sapiVoice is not null && _sapiVoiceType is not null)
        {
            try
            {
                _sapiVoiceType.InvokeMember("Speak", BindingFlags.InvokeMethod, null, _sapiVoice, new object[] { string.Empty, SapiSpeakAsyncPurge });
            }
            catch { }
        }
    }

    private void LockPc_Click(object sender, RoutedEventArgs e)
    {
        StopKeepAwakePatrol();
        AuditLogger.Instance.Log("security", "lock_workstation", "allowed", "Manual LockWorkStation()");
        NativeInterop.LockWorkstation();
    }

    private void UpdateAutonomyBanner(AutonomyTaskRecord task)
    {
        AutonomyTaskBanner.Visibility = Visibility.Visible;
        var badge = NovaPermissionPolicy.FormatStatusBadge(task.Status);
        int done = task.Steps.FindAll(s => s.State == AutonomyStepState.Completed).Count;
        AutonomyProgressBar.Value = task.Steps.Count == 0
            ? (task.Status == AutonomyTaskStatus.Completed ? 100 : 0)
            : Math.Clamp(done * 100.0 / task.Steps.Count, 0, 100);
        AutonomyStatusText.Text = $"{badge} · {task.Goal} ({done}/{task.Steps.Count})";

        if (task.PendingApproval is not null && task.Status == AutonomyTaskStatus.AwaitingApproval)
        {
            _activeApprovalHash = task.PendingApproval.PayloadHash;
            AutonomyStepSummaryText.Text =
                $"Approval required (L3 · {task.PendingApproval.ToolName} -> {task.PendingApproval.Target}): {task.PendingApproval.PreviewSummary}";
            AutonomyApproveBtn.Visibility = Visibility.Visible;
            AutonomyDeclineBtn.Visibility = Visibility.Visible;
        }
        else
        {
            _activeApprovalHash = null;
            AutonomyApproveBtn.Visibility = Visibility.Collapsed;
            AutonomyDeclineBtn.Visibility = Visibility.Collapsed;
            var activeStep = task.Steps.Find(s => s.State is AutonomyStepState.Running or AutonomyStepState.Verifying or AutonomyStepState.Recovering);
            AutonomyStepSummaryText.Text = activeStep is not null
                ? $"Step {activeStep.Index}/{task.Steps.Count} ({activeStep.State}): {activeStep.Title}"
                : task.FinalReport;
        }

        bool isTerminal = NovaPermissionPolicy.IsTerminalStatus(task.Status);
        AutonomyResumeBtn.Visibility = isTerminal && task.Resumable ? Visibility.Visible : Visibility.Collapsed;
        AutonomyHistoryBtn.Content = _showingAutonomyHistory ? "Hide History" : $"History ({_autonomyEngine.History.Count})";
        AutonomyCancelBtn.Content = isTerminal ? "Dismiss" : "Cancel";
        if (_showingAutonomyHistory) RenderAutonomyHistory();
        AnimateWindowBounds();
    }

    private void RenderAutonomyHistory()
    {
        AutonomyHistoryListPanel.Children.Clear();
        var items = _autonomyEngine.History;
        int shown = 0;
        foreach (var rec in items)
        {
            if (shown++ >= 5) break;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(btns, Dock.Right);

            if (rec.Resumable && NovaPermissionPolicy.IsTerminalStatus(rec.Status))
            {
                var rBtn = new Button
                {
                    Content = "Resume",
                    Style = (Style)FindResource("NotchIconButtonStyle"),
                    Padding = new Thickness(6, 2, 6, 2),
                    FontSize = 9.5,
                    Margin = new Thickness(0, 0, 4, 0),
                };
                var id = rec.TaskId;
                rBtn.Click += async (_, _) =>
                {
                    _showingAutonomyHistory = false;
                    AutonomyHistoryListPanel.Visibility = Visibility.Collapsed;
                    var resumed = await _autonomyEngine.ResumeTaskAsync(id);
                    Dispatcher.Invoke(() => UpdateAutonomyBanner(resumed));
                };
                btns.Children.Add(rBtn);
            }

            if (NovaPermissionPolicy.IsTerminalStatus(rec.Status))
            {
                var dBtn = new Button
                {
                    Content = "Discard",
                    Style = (Style)FindResource("NotchIconButtonStyle"),
                    Padding = new Thickness(6, 2, 6, 2),
                    FontSize = 9.5,
                };
                var id = rec.TaskId;
                dBtn.Click += (_, _) =>
                {
                    _autonomyEngine.DiscardTask(id);
                    RenderAutonomyHistory();
                };
                btns.Children.Add(dBtn);
            }

            row.Children.Add(btns);
            row.Children.Add(new TextBlock
            {
                Text = $"{rec.StartedAtUtc.ToLocalTime():HH:mm} · {rec.Goal} [{NovaPermissionPolicy.FormatStatusBadge(rec.Status)}]",
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            AutonomyHistoryListPanel.Children.Add(row);
        }
    }

    private void AutonomyHistoryToggle_Click(object sender, RoutedEventArgs e)
    {
        _showingAutonomyHistory = !_showingAutonomyHistory;
        AutonomyHistoryListPanel.Visibility = _showingAutonomyHistory ? Visibility.Visible : Visibility.Collapsed;
        AutonomyHistoryBtn.Content = _showingAutonomyHistory ? "Hide History" : $"History ({_autonomyEngine.History.Count})";
        if (_showingAutonomyHistory) RenderAutonomyHistory();
        AnimateWindowBounds();
    }

    private async void AutonomyResume_Click(object sender, RoutedEventArgs e)
    {
        var cur = _autonomyEngine.CurrentTask;
        if (cur is null) return;
        var resumed = await _autonomyEngine.ResumeTaskAsync(cur.TaskId);
        Dispatcher.Invoke(() => UpdateAutonomyBanner(resumed));
    }

    private void AutonomyApprove_Click(object sender, RoutedEventArgs e)
    {
        _autonomyEngine.RespondToPendingApproval(approve: true, expectedPayloadHash: _activeApprovalHash);
    }

    private void AutonomyDecline_Click(object sender, RoutedEventArgs e)
    {
        _autonomyEngine.RespondToPendingApproval(approve: false, expectedPayloadHash: _activeApprovalHash);
    }

    private void AutonomyCancel_Click(object sender, RoutedEventArgs e)
    {
        var cur = _autonomyEngine.CurrentTask;
        bool isTerminal = cur is null || NovaPermissionPolicy.IsTerminalStatus(cur.Status);
        if (isTerminal)
        {
            AutonomyTaskBanner.Visibility = Visibility.Collapsed;
            AnimateWindowBounds();
            return;
        }
        _autonomyEngine.CancelActiveTask();
    }
}
