using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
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
    private readonly SettingsService _settingsService;
    private readonly AiBrainService _aiBrain;
    private readonly SafeFileManager _fileManager;
    private readonly SafeAppManager _appManager;
    private readonly SecurityVault _securityVault;
    private readonly MediaController _mediaController;
    private readonly NotificationService _notificationService;
    private readonly CommandParser _commandParser;
    private readonly SystemControlService _systemControl;
    private readonly SystemTelemetryService _telemetryService;
    private readonly NovaAutonomyEngine _autonomyEngine;
    private readonly NovaContextIntelligenceService _contextIntelligence;
    private readonly NovaCoreOrchestrator _coreOrchestrator;
    private readonly NovaUpdateService _updateService;
    private readonly CompanionServer _companionServer;
    private string? _activeApprovalHash;
    private bool _showingAutonomyHistory;
    private bool _syncingProAiUi;
    private bool _syncingProUpdateUi;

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
        _settingsService = new SettingsService();
        _settings = _settingsService.Current;
        _aiBrain = new AiBrainService(_settingsService);

        _fileManager = new SafeFileManager(AuditLogger.Instance);
        _appManager = new SafeAppManager(AuditLogger.Instance);
        _securityVault = new SecurityVault(AuditLogger.Instance);
        _mediaController = new MediaController(AuditLogger.Instance);
        _notificationService = new NotificationService(Dispatcher, _settings.NotificationsEnabled);
        _commandParser = new CommandParser(_fileManager, _appManager, _securityVault, _mediaController, AuditLogger.Instance);
        _systemControl = new SystemControlService(AuditLogger.Instance);
        _telemetryService = new SystemTelemetryService();
        _contextIntelligence = new NovaContextIntelligenceService(_settingsStore, AuditLogger.Instance);
        _coreOrchestrator = new NovaCoreOrchestrator();
        _coreOrchestrator.SyncContext(
            _contextIntelligence.CurrentPrivacyMode,
            activeAppName: null,
            activeWindowTitle: null,
            unreadMessageCount: 0,
            hasActiveTask: false,
            isFocusOrBreakActive: false,
            onBatteryPower: false);
        _updateService = new NovaUpdateService(_settingsService, AuditLogger.Instance);
        _updateService.StateChanged += snap => Dispatcher.BeginInvoke(() => RenderProUpdateCenterUi(snap));
        var postUpdateMsg = _updateService.ConfirmStartupVerificationIfPending();
        if (!string.IsNullOrWhiteSpace(postUpdateMsg))
        {
            _notificationService.Enqueue("NOVA Update", postUpdateMsg, "Updater", durationMs: 5200);
        }
        RenderProUpdateCenterUi(_updateService.Current);
        if (_settingsService.Current.AutoUpdatesEnabled && !_settingsService.Current.ManualUpdatesOnly)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(10));
                var res = await _updateService.CheckForUpdatesAsync(forceRefresh: false);
                if (res.State == NovaUpdateState.UpdateAvailable && _settingsService.Current.NotifyOnUpdateAvailable)
                {
                    Dispatcher.BeginInvoke(() =>
                        _notificationService.Enqueue("Update Available", $"WindowsNotchPro v{res.AvailableVersion} is ready to review in Updates.", "Updater", durationMs: 5000));
                }
            });
        }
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
        _autonomyEngine.TaskUpdated += task =>
        {
            _coreOrchestrator.EventBus.Emit(NovaEventTopic.TaskProgressed, nameof(NovaAutonomyEngine), $"{task.Goal}: {task.Status}");
            Dispatcher.BeginInvoke(() => UpdateAutonomyBanner(task));
        };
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
        SyncProAiProviderUi();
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
        if (_isExpanded && AiProviderPanel?.Visibility == Visibility.Visible)
        {
            height += 116;
        }
        if (_isExpanded && ProUpdateCenterPanel?.Visibility == Visibility.Visible)
        {
            height += 210;
        }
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

        // Route general conversational questions through configured AI provider (Google Gemini first-class + multi-provider fallback)
        if (result.Succeeded &&
            result.Reply.StartsWith("Try 'Open Chrome'", StringComparison.Ordinal) &&
            _aiBrain.IsConfigured)
        {
            var (ok, aiReply, _) = await _aiBrain.AskAsync(
                prompt,
                ExecuteAiToolAsync);
            AssistantReplyText.Text = aiReply;
            VoiceStateSubtitle.Text = ok
                ? $"{_aiBrain.ProviderBadge} · {_aiBrain.LastLatencyMs} ms"
                : "AI provider error";
            SpeakReply(aiReply);
            return;
        }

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

    // --- AI Provider Manager (Google Gemini First-Class + Multi-Provider DPAPI Storage) ---
    private string GetSelectedProAiProviderTag()
    {
        if (ProAiProviderCombo?.SelectedItem is ComboBoxItem item && item.Tag is string tag && !string.IsNullOrWhiteSpace(tag))
        {
            return tag;
        }
        return string.IsNullOrWhiteSpace(_settingsService.Current.AiProvider) ||
               _settingsService.Current.AiProvider.Equals("None", StringComparison.OrdinalIgnoreCase)
            ? "Gemini"
            : _settingsService.Current.AiProvider;
    }

    private void SyncProAiProviderUi()
    {
        if (ProAiProviderCombo is null || ProAiModelCombo is null) return;
        _syncingProAiUi = true;
        try
        {
            var provider = string.IsNullOrWhiteSpace(_settingsService.Current.AiProvider) ||
                           _settingsService.Current.AiProvider.Equals("None", StringComparison.OrdinalIgnoreCase)
                ? "Gemini"
                : _settingsService.Current.AiProvider;

            foreach (var obj in ProAiProviderCombo.Items)
            {
                if (obj is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), provider, StringComparison.OrdinalIgnoreCase))
                {
                    ProAiProviderCombo.SelectedItem = ci;
                    break;
                }
            }

            var defaults = AiBrainService.GetDefaultModelsForProvider(provider);
            var currentModel = string.IsNullOrWhiteSpace(_settingsService.Current.AiModel) ? defaults[0] : _settingsService.Current.AiModel;
            ProAiModelCombo.Items.Clear();
            foreach (var m in defaults) ProAiModelCombo.Items.Add(m);
            bool found = false;
            foreach (var d in defaults)
            {
                if (d.Equals(currentModel, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
            }
            if (!found) ProAiModelCombo.Items.Add(currentModel);
            ProAiModelCombo.Text = currentModel;

            bool hasKey = provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase) ||
                          !string.IsNullOrWhiteSpace(_settingsService.GetApiKeyForProvider(provider));
            if (ProAiStatusText is not null)
            {
                ProAiStatusText.Text = hasKey
                    ? $"Provider: {provider} · Model: {currentModel} · DPAPI encrypted key saved"
                    : $"Provider: {provider} · Model: {currentModel} · Paste key and click Save Key";
                ProAiStatusText.Foreground = (Brush)FindResource(hasKey ? "AccentEmeraldBrush" : "MutedTextBrush");
            }
            if (AiProviderToggleBtn is not null)
            {
                AiProviderToggleBtn.Content = hasKey ? $"AI · {provider}" : "AI";
            }
        }
        finally
        {
            _syncingProAiUi = false;
        }
    }

    private void AiProviderToggle_Click(object sender, RoutedEventArgs e)
    {
        bool open = AiProviderPanel.Visibility != Visibility.Visible;
        AiProviderPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            if (ProUpdateCenterPanel is not null) ProUpdateCenterPanel.Visibility = Visibility.Collapsed;
            SyncProAiProviderUi();
        }
        AnimateWindowBounds();
    }

    private void ProUpdatesToggle_Click(object sender, RoutedEventArgs e)
    {
        bool open = ProUpdateCenterPanel.Visibility != Visibility.Visible;
        ProUpdateCenterPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            if (AiProviderPanel is not null) AiProviderPanel.Visibility = Visibility.Collapsed;
            RenderProUpdateCenterUi(_updateService.Current);
        }
        AnimateWindowBounds();
    }

    private async void ProUpdateCheck_Click(object sender, RoutedEventArgs e)
    {
        ProUpdateCheckBtn.IsEnabled = false;
        try
        {
            var snap = await _updateService.CheckForUpdatesAsync(forceRefresh: true);
            RenderProUpdateCenterUi(snap);
            if (snap.State == NovaUpdateState.UpdateAvailable)
            {
                _notificationService.Enqueue("Update Available", $"WindowsNotchPro v{snap.AvailableVersion} verified on GitHub Releases.", "Updater", durationMs: 4200);
            }
        }
        finally
        {
            ProUpdateCheckBtn.IsEnabled = true;
        }
    }

    private async void ProUpdateDownload_Click(object sender, RoutedEventArgs e)
    {
        ProUpdateDownloadBtn.IsEnabled = false;
        try
        {
            var snap = await _updateService.DownloadAndStageAsync();
            RenderProUpdateCenterUi(snap);
            if (snap.State == NovaUpdateState.AwaitingInstallation)
            {
                _notificationService.Enqueue("Update Verified", $"v{snap.AvailableVersion} passed SHA-256 checks. Click Install & Restart when ready.", "Updater", durationMs: 4200);
            }
        }
        finally
        {
            if (_updateService.Current.State == NovaUpdateState.UpdateAvailable)
            {
                ProUpdateDownloadBtn.IsEnabled = true;
            }
        }
    }

    private void ProUpdateInstall_Click(object sender, RoutedEventArgs e)
    {
        var targetVer = _updateService.Current.AvailableVersion ?? "latest";
        if (_settingsService.Current.AskBeforeInstallUpdate)
        {
            var confirm = MessageBox.Show(
                $"Install verified WindowsNotchPro v{targetVer} and restart now?\n\n" +
                "Your settings, DPAPI API credentials, memory, and task history will be preserved, " +
                "and a rollback backup of your current version will be created automatically.",
                "Confirm NOVA-AI Update",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
        }

        _updateService.LaunchInstallerAndRestart(
            userConfirmed: true,
            saveStateAndShutdown: () =>
            {
                _settingsService.Save();
                _settingsStore.Save(_settings);
                Application.Current.Shutdown();
            });
    }

    private void ProUpdateChannelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingProUpdateUi || _settingsService is null) return;
        if (ProUpdateChannelCombo?.SelectedItem is ComboBoxItem ci && ci.Tag is string tag)
        {
            _settingsService.Current.UpdateChannel = NovaUpdateService.NormalizeChannel(tag);
            _settingsService.Save();
            RenderProUpdateCenterUi(_updateService.Current);
        }
    }

    private void ProUpdatePolicyToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string key) return;
        switch (key)
        {
            case "AutoUpdatesEnabled":
                _settingsService.Current.AutoUpdatesEnabled = !_settingsService.Current.AutoUpdatesEnabled;
                _settingsService.Current.ManualUpdatesOnly = !_settingsService.Current.AutoUpdatesEnabled;
                break;
            case "NotifyOnUpdateAvailable":
                _settingsService.Current.NotifyOnUpdateAvailable = !_settingsService.Current.NotifyOnUpdateAvailable;
                break;
            case "AskBeforeInstallUpdate":
                _settingsService.Current.AskBeforeInstallUpdate = !_settingsService.Current.AskBeforeInstallUpdate;
                break;
            case "RequireSignedUpdates":
                _settingsService.Current.RequireSignedUpdates = !_settingsService.Current.RequireSignedUpdates;
                break;
        }
        _settingsService.Save();
        RenderProUpdateCenterUi(_updateService.Current);
    }

    private void RenderProUpdateCenterUi(NovaUpdateSnapshot snap)
    {
        if (ProUpdateStateBadgeText is null) return;
        _syncingProUpdateUi = true;
        try
        {
            ProUpdateStateBadgeText.Text = snap.State.ToString();
            ProUpdateInstalledText.Text = $"Installed: v{snap.InstalledVersion}";
            ProUpdateLatestText.Text = string.IsNullOrWhiteSpace(snap.AvailableVersion)
                ? "Latest: —"
                : $"Latest: v{snap.AvailableVersion} ({snap.AvailableChannel})";
            ProUpdateLastCheckText.Text = snap.LastCheckedUtc.HasValue
                ? $"Last check: {snap.LastCheckedUtc.Value.ToLocalTime():HH:mm}"
                : "Last check: Never";

            ProUpdatesToggleBtn.Content = snap.State == NovaUpdateState.UpdateAvailable
                ? $"⬇ v{snap.AvailableVersion}"
                : "Updates";

            ProUpdateDownloadBar.Value = snap.DownloadProgress;
            ProUpdateVerifyBar.Value = snap.VerificationProgress;
            ProUpdateInstallBar.Value = snap.InstallProgress;
            ProUpdateDownloadPctText.Text = $"Download: {snap.DownloadProgress}%";
            ProUpdateVerifyPctText.Text = snap.Sha256Verified ? "Verify ✓: 100%" : $"Verify: {snap.VerificationProgress}%";
            ProUpdateInstallPctText.Text = $"Install: {snap.InstallProgress}%";

            ProUpdateStatusText.Text = !string.IsNullOrWhiteSpace(snap.ErrorMessage) ? snap.ErrorMessage : snap.StatusMessage;
            ProUpdateStatusText.Foreground = (Brush)FindResource(
                !string.IsNullOrWhiteSpace(snap.ErrorMessage) ? "AccentRoseBrush" :
                snap.State is NovaUpdateState.Completed or NovaUpdateState.AwaitingInstallation ? "AccentEmeraldBrush" :
                "MutedTextBrush");

            if (!string.IsNullOrWhiteSpace(snap.ReleaseNotes))
            {
                ProUpdateNotesText.Text = snap.ReleaseNotes;
            }

            ProUpdateDownloadBtn.IsEnabled = snap.State == NovaUpdateState.UpdateAvailable;
            ProUpdateInstallBtn.Visibility = snap.State == NovaUpdateState.AwaitingInstallation ? Visibility.Visible : Visibility.Collapsed;

            var ch = NovaUpdateService.NormalizeChannel(_settingsService.Current.UpdateChannel);
            foreach (var obj in ProUpdateChannelCombo.Items)
            {
                if (obj is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), ch, StringComparison.OrdinalIgnoreCase))
                {
                    ProUpdateChannelCombo.SelectedItem = ci;
                    break;
                }
            }

            ProPolicyAutoCheckBtn.Content = $"Auto-Check: {(_settingsService.Current.AutoUpdatesEnabled ? "ON" : "OFF")}";
            ProPolicyNotifyBtn.Content = $"Notify: {(_settingsService.Current.NotifyOnUpdateAvailable ? "ON" : "OFF")}";
            ProPolicyAskInstallBtn.Content = $"Ask Install: {(_settingsService.Current.AskBeforeInstallUpdate ? "ON" : "OFF")}";
            ProPolicySignedBtn.Content = $"Require Signed: {(_settingsService.Current.RequireSignedUpdates ? "ON" : "OFF")}";
        }
        finally
        {
            _syncingProUpdateUi = false;
        }
    }

    private void ProAiProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingProAiUi || _settingsService is null) return;
        var provider = GetSelectedProAiProviderTag();
        var defaults = AiBrainService.GetDefaultModelsForProvider(provider);
        _settingsService.Current.AiProvider = provider;
        _settingsService.Current.AiModel = defaults[0];
        _settingsService.Save();
        SyncProAiProviderUi();
    }

    private void ProAiModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingProAiUi || _settingsService is null) return;
        var model = ProAiModelCombo?.SelectedItem?.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(model)) return;
        _settingsService.Current.AiModel = model;
        _settingsService.Save();
        SyncProAiProviderUi();
    }

    private async void ProRefreshModels_Click(object sender, RoutedEventArgs e)
    {
        var provider = GetSelectedProAiProviderTag();
        if (!provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            SyncProAiProviderUi();
            if (ProAiStatusText is not null)
            {
                ProAiStatusText.Text = $"Loaded default models for {provider}. Dynamic discovery is supported for Google Gemini.";
            }
            return;
        }

        ProRefreshModelsBtn.IsEnabled = false;
        ProAiStatusText.Text = "Loading available Google Gemini models...";
        try
        {
            var (ok, models, msg) = await _aiBrain.ListGeminiModelsAsync();
            _syncingProAiUi = true;
            try
            {
                var prev = ProAiModelCombo.Text?.Trim();
                ProAiModelCombo.Items.Clear();
                foreach (var m in models) ProAiModelCombo.Items.Add(m);
                bool hasPrev = !string.IsNullOrWhiteSpace(prev) && models.Exists(x => x.Equals(prev, StringComparison.OrdinalIgnoreCase));
                ProAiModelCombo.Text = hasPrev ? prev! : models[0];
                _settingsService.Current.AiModel = ProAiModelCombo.Text;
                _settingsService.Save();
            }
            finally
            {
                _syncingProAiUi = false;
            }
            ProAiStatusText.Text = msg;
            ProAiStatusText.Foreground = (Brush)FindResource(ok ? "AccentEmeraldBrush" : "MutedTextBrush");
        }
        finally
        {
            ProRefreshModelsBtn.IsEnabled = true;
        }
    }

    private void ProSaveKey_Click(object sender, RoutedEventArgs e)
    {
        var provider = GetSelectedProAiProviderTag();
        var key = ProApiKeyInput.Password?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
        {
            ProAiStatusText.Text = $"Enter your {provider} API key first.";
            ProAiStatusText.Foreground = (Brush)FindResource("AccentRoseBrush");
            return;
        }
        _settingsService.Current.AiProvider = provider;
        if (!string.IsNullOrWhiteSpace(ProAiModelCombo.Text))
        {
            _settingsService.Current.AiModel = ProAiModelCombo.Text.Trim();
        }
        _settingsService.SetApiKeyForProvider(provider, key);
        ProApiKeyInput.Clear();
        SyncProAiProviderUi();
        _notificationService.Enqueue($"{provider} Key Saved", "Stored locally with Windows DPAPI encryption.", "AI Provider", durationMs: 2800);
    }

    private void ProClearKey_Click(object sender, RoutedEventArgs e)
    {
        var provider = GetSelectedProAiProviderTag();
        _settingsService.SetApiKeyForProvider(provider, string.Empty);
        ProApiKeyInput.Clear();
        SyncProAiProviderUi();
        _notificationService.Enqueue($"{provider} Key Removed", "Cleared saved encrypted key from this PC.", "AI Provider", durationMs: 2600);
    }

    private async void ProTestConnection_Click(object sender, RoutedEventArgs e)
    {
        var provider = GetSelectedProAiProviderTag();
        var model = ProAiModelCombo.Text?.Trim();
        if (string.IsNullOrWhiteSpace(model))
        {
            model = AiBrainService.GetDefaultModelsForProvider(provider)[0];
        }
        _settingsService.Current.AiProvider = provider;
        _settingsService.Current.AiModel = model;
        _settingsService.Save();

        ProTestConnectionBtn.IsEnabled = false;
        ProAiStatusText.Text = $"Testing {provider} ({model})...";
        try
        {
            var (ok, _, msg) = await _aiBrain.TestConnectionAsync(provider, model);
            ProAiStatusText.Text = ok ? $"✓ {provider} ({model}): {msg}" : $"✗ {provider} ({model}): {msg}";
            ProAiStatusText.Foreground = (Brush)FindResource(ok ? "AccentEmeraldBrush" : "AccentRoseBrush");
        }
        finally
        {
            ProTestConnectionBtn.IsEnabled = true;
        }
    }

    private async Task<string> ExecuteAiToolAsync(string toolName, JsonElement args)
    {
        static string GetStr(JsonElement el, string prop, string fallback = "") =>
            el.ValueKind == JsonValueKind.Object &&
            el.TryGetProperty(prop, out var v) &&
            v.ValueKind == JsonValueKind.String
                ? (v.GetString() ?? fallback)
                : fallback;

        static int GetInt(JsonElement el, string prop, int fallback = 0) =>
            el.ValueKind == JsonValueKind.Object &&
            el.TryGetProperty(prop, out var v) &&
            v.TryGetInt32(out var n)
                ? n
                : fallback;

        static bool GetBool(JsonElement el, string prop, bool fallback = false) =>
            el.ValueKind == JsonValueKind.Object &&
            el.TryGetProperty(prop, out var v) &&
            (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
                ? v.GetBoolean()
                : fallback;

        switch ((toolName ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "open_app":
                return _appManager.OpenApp(GetStr(args, "name")).Message;
            case "close_app":
                return _appManager.CloseApp(GetStr(args, "name")).Message;
            case "list_running_apps":
                var apps = _appManager.ListRunningApps(10);
                return apps.Count == 0
                    ? "No visible desktop apps detected."
                    : string.Join(", ", apps.Select(a => $"{a.Name} ({a.MemoryMb} MB)"));
            case "window_action":
                return _systemControl.WindowAction(GetStr(args, "action"));
            case "media_control":
                var mediaAct = GetStr(args, "action").Trim().ToLowerInvariant();
                if (mediaAct == "next") { await _mediaController.NextAsync(); return "Skipped to next track."; }
                if (mediaAct == "previous") { await _mediaController.PreviousAsync(); return "Returned to previous track."; }
                if (mediaAct == "stop") { await _mediaController.StopAsync(); return "Stopped media playback."; }
                await _mediaController.PlayPauseAsync();
                return "Toggled media playback.";
            case "open_settings":
                return _systemControl.OpenWindowsSettings(GetStr(args, "page"));
            case "power_action":
                return _systemControl.PowerAction(GetStr(args, "action"));
            case "take_screenshot":
                return _systemControl.TakeScreenshot().Message;
            case "type_text":
                return _systemControl.TypeText(GetStr(args, "text"));
            case "press_hotkey":
                return _systemControl.PressHotkey(GetStr(args, "combo"));
            case "create_folder":
                return _fileManager.CreateFolder(GetStr(args, "name"), GetStr(args, "root", "Desktop")).Message;
            case "delete_folder":
                return _fileManager.DeleteFolder(GetStr(args, "name"), GetStr(args, "root", "Desktop")).Message;
            case "write_text_file":
                return _systemControl.WriteTextFile(GetStr(args, "fileName"), GetStr(args, "content"), GetStr(args, "root", "Desktop"));
            case "read_text_file":
                return _systemControl.ReadTextFile(GetStr(args, "fileName"), GetStr(args, "root", "Desktop"));
            case "clipboard_action":
                var clipAct = GetStr(args, "action").Trim().ToLowerInvariant();
                return clipAct == "set"
                    ? SystemControlService.SetClipboardText(GetStr(args, "text"))
                    : SystemControlService.GetClipboardText();
            case "open_url":
                return _systemControl.OpenUrl(GetStr(args, "url"));
            case "web_search":
                var q = GetStr(args, "query");
                return _systemControl.OpenUrl($"https://www.google.com/search?q={Uri.EscapeDataString(q)}");
            case "get_system_stats":
                var snap = _telemetryService.Capture();
                return $"CPU {snap.CpuPercent:F0}%, RAM {snap.RamUsedGb:F1}/{snap.RamTotalGb:F1} GB ({snap.RamPercent:F0}%), Battery {snap.BatteryPercent}%.";
            case "set_focus_timer":
                var mins = Math.Clamp(GetInt(args, "minutes", 25), 1, 180);
                Dispatcher.Invoke(() =>
                {
                    _focusSecondsRemaining = mins * 60;
                    _focusRunning = true;
                    FocusTimerToggleBtn.Content = "Pause";
                    FocusTimerText.Text = TimeSpan.FromSeconds(_focusSecondsRemaining).ToString(@"mm\:ss");
                });
                return $"Started {mins}-minute focus timer.";
            case "set_keep_awake":
                var enabled = GetBool(args, "enabled", true);
                Dispatcher.Invoke(() => SetKeepAwake(enabled));
                return enabled ? "Keep-awake enabled." : "Keep-awake disabled.";
            default:
                return $"Tool '{toolName}' is not enabled in this mode.";
        }
    }
}
