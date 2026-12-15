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

public enum ActiveHudMode { None, Volume, Wifi, PowerCharging, PowerBattery, Usb }

public enum NovaInteractionState { Idle, Listening, Thinking, Speaking }

public partial class MainWindow : Window
{
    private const double CollapsedWidth = 416;
    private const double CollapsedBaseHeight = 46;
    private const double CollapsedLyricsHeight = 68;
    private const double PowerHudHeight = 66;
    private const double PeekWidth = 468;
    private const double PeekBaseHeight = 54;
    private const double PeekLyricsHeight = 74;
    private const double ExpandedWidth = 748;
    private const double ExpandedHeight = 444;

    private readonly string[] _startupArgs;
    private readonly SettingsStore _settingsStore = new();
    private readonly MediaController _mediaController = new();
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
    private readonly GeminiLiveService _geminiLiveService = new();
    private readonly PhoneLinkService _phoneLinkService = new();
    private readonly ScreenWatcherService _screenWatcher = new();
    private readonly OfflineWakeWordService _wakeWordService = new();
    private readonly WeatherService _weatherService = new();
    private readonly WritingAssistantService _writingService = new();
    private readonly SafeAppManager _appManager = new();
    private readonly BrowserChatCopilot _browserCopilot;
    private AuditAndUndoService _auditService = null!;
    private ContactsAndMessagingService _contactsService = null!;
    private ProfileAndMemoryService _profileMemoryService = null!;
    private NovaAutonomyEngine _autonomyEngine = null!;
    private NovaPhase3IntelligenceService _phase3Service = null!;
    private NovaUpdateService _novaUpdateService = null!;
    private NovaCoreOrchestrator _coreOrchestrator = null!;
    private DateTimeOffset _lastProactiveCheckUtc = DateTimeOffset.UtcNow.AddMinutes(-20);

    private readonly DispatcherTimer _systemTick = new();
    private readonly DispatcherTimer _bubbleHideTimer = new();
    private readonly DispatcherTimer _dropletHideTimer = new();
    private readonly DispatcherTimer _hudHideTimer = new();
    private readonly List<SearchTrackResult> _upNextQueue = new();

    private CompanionWindow? _companionWindow;
    private NotchViewState _state = NotchViewState.Droplet;
    private ActiveHudMode _hudMode = ActiveHudMode.None;
    private string _activeTab = "Media";
    private bool _isSystemLocked;
    private bool _isFullscreenAppActive;
    private bool? _lastChargingState;
    private IntPtr _hwnd;
    private int _tickCount;
    private int _systemTickRunning;
    private bool _suppressSliderEvents;

    private string? _pendingPowerAction; // "restart" | "shutdown"
    private int _powerCountdownSec;
    private AlertEntry? _activeDropletAlert;
    private string _liveVoiceCaption = string.Empty;
    private string _geminiCaptionPrefix = "✨";
    private string _geminiLiveCaption = string.Empty;
    private NovaInteractionState _interactionState = NovaInteractionState.Idle;
    private System.Threading.CancellationTokenSource? _aiCommandCts;

    public MainWindow(string[]? startupArgs = null)
    {
        _startupArgs = startupArgs ?? Environment.GetCommandLineArgs();
        _browserCopilot = new BrowserChatCopilot(_appManager);
        RenderOptions.ProcessRenderMode = RenderMode.Default;

        InitializeComponent();

        _bubbleHideTimer.Interval = TimeSpan.FromSeconds(5);
        _bubbleHideTimer.Tick += (_, _) =>
        {
            _bubbleHideTimer.Stop();
            SpeechBubbleBorder.Visibility = Visibility.Collapsed;
            SyncWindowBounds();
        };

        _dropletHideTimer.Interval = TimeSpan.FromSeconds(8);
        _dropletHideTimer.Tick += (_, _) =>
        {
            if (_notificationService.IsStackExpanded) return;
            _dropletHideTimer.Stop();
            DropletSingleHost.Visibility = Visibility.Collapsed;
            ApplyCurrentSurfaceTint();
            SyncWindowBounds();
        };

        _hudHideTimer.Interval = TimeSpan.FromMilliseconds(2600);
        _hudHideTimer.Tick += (_, _) =>
        {
            _hudHideTimer.Stop();
            ClearHudMode();
        };

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.RegisterPrivacyHotkey(_hwnd);
        Win32Native.RegisterTalkHotkey(_hwnd);
        Win32Native.RegisterWritingFixHotkey(_hwnd);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _auditService = new AuditAndUndoService(_settingsStore.DataDirectory);
        _contactsService = new ContactsAndMessagingService(_settingsStore.DataDirectory);
        _profileMemoryService = new ProfileAndMemoryService(_settingsStore.DataDirectory);
        _autonomyEngine = new NovaAutonomyEngine(
            _appManager,
            _auditService,
            _batteryService,
            startFocusOrTodoCallback: (label, minutes) =>
            {
                Dispatcher.Invoke(() =>
                {
                    var due = DateTimeOffset.Now.AddMinutes(minutes);
                    _settingsStore.Todos.Insert(0, new TodoItemRecord
                    {
                        Title = label,
                        DueAt = due,
                        DueLabel = $"In {minutes} min",
                        Reminded = false,
                    });
                    _settingsStore.SaveTodos();
                    RenderTodoList();
                });
                return System.Threading.Tasks.Task.FromResult(true);
            },
            dataDirectory: _settingsStore.DataDirectory);
        _phase3Service = new NovaPhase3IntelligenceService(_settingsStore, _profileMemoryService, _screenWatcher, _auditService);
        _coreOrchestrator = new NovaCoreOrchestrator();
        _coreOrchestrator.ConfigureAdaptation(_settingsStore.Current.AutoAdaptiveMode, _settingsStore.Current.ManualAdaptiveMode);
        SyncAdaptiveWorkspaceUi(activeAppName: null, activeWindowTitle: null);
        _novaUpdateService = new NovaUpdateService(_settingsStore, _auditService);
        _novaUpdateService.StateChanged += snap => Dispatcher.BeginInvoke(() => RenderUpdateCenterUi(snap));
        var postUpdateNote = _novaUpdateService.ConfirmStartupVerificationIfPending(_startupArgs);
        if (!string.IsNullOrWhiteSpace(postUpdateNote))
        {
            PushDropletAlert("NOVA Update", postUpdateNote, "UPDATER");
            ShowSpeechBubble(postUpdateNote, _novaUpdateService.Current.State == NovaUpdateState.Completed ? JangoMood.Happy : JangoMood.Sad, speak: false);
        }
        RenderUpdateCenterUi(_novaUpdateService.Current);
        if (_settingsStore.Current.AutoUpdatesEnabled && !_settingsStore.Current.ManualUpdatesOnly)
        {
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(10));
                var checkRes = await _novaUpdateService.CheckForUpdatesAsync(forceRefresh: false);
                if (checkRes.State == NovaUpdateState.UpdateAvailable && _settingsStore.Current.NotifyOnUpdateAvailable)
                {
                    Dispatcher.BeginInvoke(() =>
                        PushDropletAlert("Update Available", $"WindowsNotch v{checkRes.AvailableVersion} is ready to review in Control → Updates.", "UPDATER"));
                }
            });
        }
        _autonomyEngine.TaskUpdated += task =>
        {
            _coreOrchestrator.EventBus.Emit(NovaEventTopic.TaskProgressed, nameof(NovaAutonomyEngine), $"{task.Goal}: {task.Status}");
            if (task.Status == AutonomyTaskStatus.Completed)
            {
                _profileMemoryService.AddStructuredMemory(
                    StructuredMemoryCategory.CompletedTasks,
                    task.Goal,
                    task.FinalReport,
                    source: "autonomy_completed_task",
                    approvedByUser: true,
                    retentionDays: _settingsStore.Current.MemoryRetentionDays);
            }
            Dispatcher.BeginInvoke(() =>
            {
                RenderAutonomyTaskCard(task);
                SyncAdaptiveWorkspaceUi();
            });
        };

        ApplyCurrentSurfaceTint();
        SyncWindowBounds();
        InitializeControlTabBindings();
        InitializeChatsSeed();
        RenderShelfList();
        RenderTodoList();
        RenderAlertsList();
        UpdateCaptionsButtonUi();
        UpdateGlassFinishButtonsUi();
        UpdateRoamCompanionUi();
        UpdateVoiceSetupUi();
        UpdatePhoneLinkUi();
        UpdateWatchScreenUi();
        UpdateSeasonalDecorations();
        SelectTab("Media");

        _weatherService.WeatherUpdated += _ => Dispatcher.BeginInvoke(RefreshControlTilesUi);
        _ = System.Threading.Tasks.Task.Run(() => _weatherService.RefreshAsync());

        _lyricsService.LyricsUpdated += () => Dispatcher.BeginInvoke(() => UpdateMediaUi(_mediaController.Latest));
        _voiceService.HypothesisReceived += OnVoiceHypothesis;
        _voiceService.FinalTranscriptReceived += OnVoiceFinalTranscript;
        _voiceService.ListeningStateChanged += OnVoiceListeningStateChanged;

        _geminiLiveService.StatusChanged += OnGeminiLiveStatusChanged;
        _geminiLiveService.UserCaptionReceived += OnGeminiLiveUserCaption;
        _geminiLiveService.NotchCaptionReceived += OnGeminiLiveNotchCaption;
        _geminiLiveService.SessionEnded += OnGeminiLiveSessionEnded;
        _geminiLiveService.ErrorOccurred += OnGeminiLiveError;
        _geminiLiveService.ToolExecutor = ExecuteGeminiLiveToolAsync;
        _geminiLiveService.IsMusicPlayingProvider = () => _mediaController.IsPlaying;
        _geminiLiveService.ContinuationContextProvider = BuildGeminiLiveContextSummary;

        // Wire Phone Link (local LAN only)
        _phoneLinkService.LoadSavedPairing(_settingsStore.Current.PairedPhoneName, _settingsStore.GetDecryptedPhoneLinkKey());
        _phoneLinkService.PairedWithKey += (devName, key) => Dispatcher.BeginInvoke(() =>
        {
            _settingsStore.SetPhoneLinkPairing(devName, key);
            UpdatePhoneLinkUi();
            PushDropletAlert("Phone Linked", $"{devName} paired privately on local Wi-Fi.", "PHONE", null, AlertAppKind.System);
            ShowSpeechBubble($"{devName} is linked!", JangoMood.Happy, speak: false);
        });
        _phoneLinkService.BatteryUpdated += (pct, charging, headsUp) => Dispatcher.BeginInvoke(() =>
        {
            UpdatePhoneLinkUi();
            if (!string.IsNullOrWhiteSpace(headsUp))
            {
                PushDropletAlert("Phone Battery", headsUp, "PHONE", null, AlertAppKind.System);
                ShowSpeechBubble(headsUp, JangoMood.Surprised, speak: false);
            }
        });
        _phoneLinkService.NotificationReceived += OnPhoneNotificationReceived;
        _phoneLinkService.FileReceivedFromPhone += (fileName, savedPath) => Dispatcher.BeginInvoke(() =>
        {
            PushDropletAlert("Received from Phone", $"{fileName} saved to Downloads\\From phone", "PHONE", null, AlertAppKind.System);
            ShowSpeechBubble($"Saved {fileName} from your phone.", JangoMood.Happy, speak: false);
        });
        _phoneLinkService.LanInfoUpdated += () => Dispatcher.BeginInvoke(UpdatePhoneLinkUi);
        _phoneLinkService.Start();
        UpdatePhoneLinkUi();

        // Wire Watch & Help screen checker
        _screenWatcher.IssueDetected += OnWatchFindingDetected;
        _screenWatcher.StatusChanged += _ => Dispatcher.BeginInvoke(UpdateWatchScreenUi);

        // Wire offline Windows wake-word ("Hey <Name>" / "Hey Notch") — starts off-UI-thread after brief startup settle
        _wakeWordService.IsSuppressed = () => _isSystemLocked || _geminiLiveService.IsActive || _voiceService.IsSpeakingNow;
        _wakeWordService.WakeWordDetected += phrase => Dispatcher.BeginInvoke(() =>
        {
            ShowSpeechBubble($"Heard \"{phrase}\" — listening!", JangoMood.Happy, speak: false);
            _ = StartTalkWithNotchAsync();
        });
        _wakeWordService.StartOrUpdate(_profileMemoryService.Profile.AssistantName, _settingsStore.Current.WakeWordEnabled, initialDelayMs: 1800);

        _clapService.IsSuppressed = () => _isSystemLocked || _geminiLiveService.IsSpeaking || _voiceService.IsSpeakingNow;
        _clapService.ClapDetected += OnClapDetected;

        InitializeGpuJango();
        NotchShell.MouseWheel += (_, wheelArgs) =>
        {
            if (_state == NotchViewState.Expanded) return;
            wheelArgs.Handled = true;
            int delta = wheelArgs.Delta > 0 ? 4 : -4;
            int next = Math.Clamp(_settingsStore.Current.Volume + delta, 0, 100);
            _settingsStore.Current.Volume = next;
            _settingsStore.Current.Muted = next == 0;
            _settingsStore.Save();
            Win32Native.SendVirtualKey(delta > 0 ? Win32Native.VkVolumeUp : Win32Native.VkVolumeDown);
            InitializeControlTabBindings();
            ShowVolumeHud(next, _settingsStore.Current.Muted);
        };
        StartDropletIntroMorph();
        UpdateCompactTelemetry(triggerPowerHudOnChange: false);
        _ = RefreshOpenAppsAndActivityAsync();

        _systemTick.Interval = TimeSpan.FromSeconds(1);
        _systemTick.Tick += OnSystemTick;
        _systemTick.Start();

        bool isAutomation = Array.Exists(_startupArgs, a =>
            string.Equals(a, "--design-qa", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));

        if (!isAutomation && _settingsStore.Current.CompanionRoaming)
        {
            LaunchOrRestoreRoamingCompanion();
        }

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
                ? "Good morning! Click the pill to expand or double-click my eyes to roam."
                : hour < 18
                    ? "Good afternoon! Double-click my eyes anytime to pop out the 3D robot."
                    : "Good evening! Drop files on the pill to pin to Shelf.";
            ShowSpeechBubble(greeting, JangoMood.Happy, speak: false);
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(ApplyCurrentSurfaceTint);
    }

    private void StartDropletIntroMorph()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(320);

        var sx = new DoubleAnimation(1.0, dur) { EasingFunction = ease };
        var sy = new DoubleAnimation(1.0, dur) { EasingFunction = ease };
        var ty = new DoubleAnimation(0.0, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(sx, 60);
        Timeline.SetDesiredFrameRate(sy, 60);
        Timeline.SetDesiredFrameRate(ty, 60);

        NotchScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        NotchScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        NotchTranslate.BeginAnimation(TranslateTransform.YProperty, ty);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(340) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            TransitionTo(NotchViewState.Collapsed);
        };
        timer.Start();
    }

    private double ComputeTargetPillHeight(NotchViewState targetState)
    {
        if (targetState == NotchViewState.Expanded) return ExpandedHeight;
        if (_hudMode is ActiveHudMode.PowerCharging or ActiveHudMode.PowerBattery or ActiveHudMode.Usb)
            return PowerHudHeight;

        bool hasLyrics = PillLyricsRow.Visibility == Visibility.Visible;
        if (targetState == NotchViewState.Peek)
            return hasLyrics ? PeekLyricsHeight : PeekBaseHeight;
        return hasLyrics ? CollapsedLyricsHeight : CollapsedBaseHeight;
    }

    public void TransitionTo(NotchViewState next)
    {
        if (_state == next && next != NotchViewState.Collapsed) return;
        _state = next;

        if (next == NotchViewState.Hidden)
        {
            Visibility = Visibility.Hidden;
            _companionWindow?.PauseForLockOrFullscreen(true);
            return;
        }

        Visibility = Visibility.Visible;
        _companionWindow?.PauseForLockOrFullscreen(false);

        if (next == NotchViewState.Expanded)
        {
            ClearHudMode();
            PillLyricsRow.Visibility = Visibility.Collapsed;
            DropletSingleHost.Visibility = Visibility.Collapsed;
            DropletStackBorder.Visibility = Visibility.Collapsed;
            _notificationService.IsStackExpanded = false;
        }

        var w = next switch
        {
            NotchViewState.Peek => PeekWidth,
            NotchViewState.Expanded => ExpandedWidth,
            _ => CollapsedWidth,
        };
        var h = ComputeTargetPillHeight(next);

        ExpandedPanel.Visibility = next == NotchViewState.Expanded ? Visibility.Visible : Visibility.Collapsed;
        CollapseBtn.Visibility = next == NotchViewState.Expanded ? Visibility.Visible : Visibility.Collapsed;
        RoamQuickBtn.Visibility = next == NotchViewState.Expanded ? Visibility.Visible : Visibility.Collapsed;

        SyncWindowBounds();
        AnimateNotchSize(w, h);

        if (next == NotchViewState.Expanded)
        {
            RefreshOpenAppsAndActivity();
        }
        else
        {
            UpdateMediaUi(_mediaController.Latest);
        }
    }

    private void AnimateNotchSize(double width, double height)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(220);

        var animW = new DoubleAnimation(width, dur) { EasingFunction = ease };
        var animH = new DoubleAnimation(height, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(animW, 60);
        Timeline.SetDesiredFrameRate(animH, 60);

        NotchShell.BeginAnimation(FrameworkElement.WidthProperty, animW);
        NotchShell.BeginAnimation(FrameworkElement.HeightProperty, animH);
    }

    private void SyncWindowBounds()
    {
        double baseW = _state switch
        {
            NotchViewState.Expanded => ExpandedWidth + 56,
            NotchViewState.Peek => PeekWidth + 56,
            _ => CollapsedWidth + 56,
        };
        double baseH = ComputeTargetPillHeight(_state) + 46;

        if (SpeechBubbleBorder.Visibility == Visibility.Visible)
        {
            baseH += 76;
        }
        if (DropletSingleHost.Visibility == Visibility.Visible)
        {
            baseH += DropletReminderActions.Visibility == Visibility.Visible ? 156 : 126;
        }
        if (DropletStackBorder.Visibility == Visibility.Visible)
        {
            int count = Math.Max(1, Math.Min(4, _notificationService.TotalCount));
            baseH += 92 + (count * 84);
        }
        if (WritingFixCardBorder.Visibility == Visibility.Visible)
        {
            baseH += 210;
            baseW = Math.Max(baseW, 470);
        }
        if (ChatCopilotCardBorder.Visibility == Visibility.Visible)
        {
            baseH += 310;
            baseW = Math.Max(baseW, 490);
        }
        if (AutonomyTaskCardBorder.Visibility == Visibility.Visible)
        {
            baseH += AutonomyApprovalBar.Visibility == Visibility.Visible ? 410 : 320;
            if (_inspectingAutonomy) baseH += 110;
            baseW = Math.Max(baseW, 512);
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

    // ========================================================================
    // SURFACE FINISH & EVENT-TINTED HUD ENGINE
    // ========================================================================
    private void ApplyCurrentSurfaceTint()
    {
        var tint = _hudMode switch
        {
            ActiveHudMode.PowerCharging => NotchSurfaceTint.ChargingEmerald,
            ActiveHudMode.PowerBattery => NotchSurfaceTint.OnBatteryWarm,
            ActiveHudMode.Volume => NotchSurfaceTint.VolumeWarm,
            ActiveHudMode.Wifi => NotchSurfaceTint.WifiCool,
            ActiveHudMode.Usb => NotchSurfaceTint.UsbBlue,
            _ => DropletSingleHost.Visibility == Visibility.Visible && _activeDropletAlert is not null
                ? _activeDropletAlert.AppKind switch
                {
                    AlertAppKind.WhatsApp => NotchSurfaceTint.WhatsAppEmerald,
                    AlertAppKind.Reminder => NotchSurfaceTint.ReminderAmber,
                    _ => _mediaController.IsPlaying ? NotchSurfaceTint.MediaWarm : NotchSurfaceTint.Default,
                }
                : _mediaController.IsPlaying
                    ? NotchSurfaceTint.MediaWarm
                    : NotchSurfaceTint.Default,
        };

        BlurHelper.ApplyPillSurface(NotchShell, _settingsStore.Current.GlassFinish, tint);
        if (_activeDropletAlert is not null)
        {
            BlurHelper.ApplyDropletSurface(DropletBannerBorder, _settingsStore.Current.GlassFinish, _activeDropletAlert.AppKind);
        }
        BlurHelper.ApplyStackContainerSurface(DropletStackBorder, _settingsStore.Current.GlassFinish);
    }

    public void ShowVolumeHud(int level, bool muted)
    {
        if (_state == NotchViewState.Expanded) return;

        _hudMode = ActiveHudMode.Volume;
        PillNormalGrid.Visibility = Visibility.Visible;
        PillLeftCluster.Visibility = Visibility.Collapsed;
        PillRightCluster.Visibility = Visibility.Collapsed;
        HudWifiGrid.Visibility = Visibility.Collapsed;
        HudPowerGrid.Visibility = Visibility.Collapsed;
        HudUsbGrid.Visibility = Visibility.Collapsed;

        HudVolumeIcon.Text = muted || level <= 0 ? "🔇" : "🔊";
        HudVolumeText.Text = muted ? "0" : level.ToString();
        HudVolumeFill.Width = Math.Clamp((muted ? 0 : level) / 100.0 * 68.0, 2, 68);
        HudVolumeGrid.Visibility = Visibility.Visible;

        ApplyCurrentSurfaceTint();
        AnimateNotchSize(_state == NotchViewState.Peek ? PeekWidth : CollapsedWidth, ComputeTargetPillHeight(_state));
        SyncWindowBounds();

        _hudHideTimer.Interval = TimeSpan.FromMilliseconds(2200);
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
    }

    public void ShowWifiHud(string networkName)
    {
        if (_state == NotchViewState.Expanded) return;

        _hudMode = ActiveHudMode.Wifi;
        PillNormalGrid.Visibility = Visibility.Visible;
        PillLeftCluster.Visibility = Visibility.Collapsed;
        PillRightCluster.Visibility = Visibility.Collapsed;
        HudVolumeGrid.Visibility = Visibility.Collapsed;
        HudPowerGrid.Visibility = Visibility.Collapsed;
        HudUsbGrid.Visibility = Visibility.Collapsed;

        HudWifiNameText.Text = string.IsNullOrWhiteSpace(networkName) ? "Home Wi-Fi" : networkName;
        HudWifiGrid.Visibility = Visibility.Visible;

        ApplyCurrentSurfaceTint();
        AnimateNotchSize(_state == NotchViewState.Peek ? PeekWidth : CollapsedWidth, ComputeTargetPillHeight(_state));
        SyncWindowBounds();

        _hudHideTimer.Interval = TimeSpan.FromMilliseconds(2600);
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
    }

    public void ShowPowerHud(bool charging, int percent)
    {
        if (_state == NotchViewState.Expanded) return;

        _hudMode = charging ? ActiveHudMode.PowerCharging : ActiveHudMode.PowerBattery;
        PillNormalGrid.Visibility = Visibility.Collapsed;
        PillLyricsRow.Visibility = Visibility.Collapsed;
        HudVolumeGrid.Visibility = Visibility.Collapsed;
        HudWifiGrid.Visibility = Visibility.Collapsed;
        HudUsbGrid.Visibility = Visibility.Collapsed;

        HudPowerGlowRing1.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;
        HudPowerGlowRing2.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;
        HudPowerBolt.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;

        var emerald = (Brush)Application.Current.Resources["AccentEmeraldBrush"];
        var white = (Brush)Application.Current.Resources["PrimaryInkBrush"];

        HudPowerBatteryFill.Background = charging ? emerald : white;
        HudPowerBatteryFill.Width = Math.Clamp(percent / 100.0 * 20.0, 3, 20);
        HudPowerTitleText.Text = charging ? "Charging" : "On battery";
        HudPowerSubtitleText.Text = charging ? "Power adapter connected" : "Running on battery power";
        HudPowerPercentText.Text = $"{percent}%";
        HudPowerPercentText.Foreground = charging ? emerald : white;

        HudPowerGrid.Visibility = Visibility.Visible;
        ApplyCurrentSurfaceTint();
        AnimateNotchSize(CollapsedWidth, PowerHudHeight);
        SyncWindowBounds();

        _hudHideTimer.Interval = TimeSpan.FromMilliseconds(3200);
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
    }

    public void ShowUsbHud(string deviceName)
    {
        if (_state == NotchViewState.Expanded) return;

        _hudMode = ActiveHudMode.Usb;
        PillNormalGrid.Visibility = Visibility.Collapsed;
        PillLyricsRow.Visibility = Visibility.Collapsed;
        HudVolumeGrid.Visibility = Visibility.Collapsed;
        HudWifiGrid.Visibility = Visibility.Collapsed;
        HudPowerGrid.Visibility = Visibility.Collapsed;

        HudUsbTitleText.Text = "Connected";
        HudUsbDeviceText.Text = string.IsNullOrWhiteSpace(deviceName) ? "USB-C Drive" : deviceName;
        HudUsbGrid.Visibility = Visibility.Visible;

        ApplyCurrentSurfaceTint();
        AnimateNotchSize(CollapsedWidth, PowerHudHeight);
        SyncWindowBounds();

        _hudHideTimer.Interval = TimeSpan.FromMilliseconds(3000);
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
    }

    private void ClearHudMode()
    {
        if (_hudMode == ActiveHudMode.None) return;
        _hudMode = ActiveHudMode.None;
        HudVolumeGrid.Visibility = Visibility.Collapsed;
        HudWifiGrid.Visibility = Visibility.Collapsed;
        HudPowerGrid.Visibility = Visibility.Collapsed;
        HudUsbGrid.Visibility = Visibility.Collapsed;

        PillNormalGrid.Visibility = Visibility.Visible;
        PillLeftCluster.Visibility = Visibility.Visible;
        PillRightCluster.Visibility = Visibility.Visible;

        UpdateMediaUi(_mediaController.Latest);
        ApplyCurrentSurfaceTint();
        if (_state != NotchViewState.Expanded)
        {
            AnimateNotchSize(_state == NotchViewState.Peek ? PeekWidth : CollapsedWidth, ComputeTargetPillHeight(_state));
            SyncWindowBounds();
        }
    }

    // ========================================================================
    // FLOATING / ROAMING 3D ROBOT COMPANION LIFECYCLE
    // ========================================================================
    public void ToggleCompanionRoaming()
    {
        if (_companionWindow is not null && _companionWindow.IsRoamingActive)
        {
            DockRoamingCompanion();
        }
        else
        {
            LaunchOrRestoreRoamingCompanion();
        }
    }

    private void LaunchOrRestoreRoamingCompanion()
    {
        if (_companionWindow is null)
        {
            _companionWindow = new CompanionWindow();
            _companionWindow.DockRequested += () => Dispatcher.BeginInvoke(DockRoamingCompanion);
            _companionWindow.PositionChanged += (x, y) =>
            {
                _settingsStore.Current.CompanionLeft = x;
                _settingsStore.Current.CompanionTop = y;
                _settingsStore.Save();
            };
            _companionWindow.Poked += () =>
            {
                Dispatcher.BeginInvoke(() => SetJangoMood(JangoMood.Happy));
            };
        }

        _settingsStore.Current.CompanionRoaming = true;
        _settingsStore.Save();

        double startLeft = Left + (Width / 2.0) - 48;
        double startTop = Top + 8;
        _companionWindow.SetMood(_jangoMood);
        _companionWindow.SetMusicDancing(_mediaController.IsPlaying);
        _companionWindow.SetSantaHat(_settingsStore.Current.ChristmasSceneEnabled && WeatherService.IsDecember(DateTime.Now));
        _companionWindow.RoamFromNotch(
            startLeft,
            startTop,
            _settingsStore.Current.CompanionLeft,
            _settingsStore.Current.CompanionTop);

        UpdateRoamCompanionUi();
    }

    private void DockRoamingCompanion()
    {
        _settingsStore.Current.CompanionRoaming = false;
        _settingsStore.Save();

        if (_companionWindow is null)
        {
            UpdateRoamCompanionUi();
            return;
        }

        double centerX = Left + (Width / 2.0);
        double topY = Top + 6;
        _companionWindow.GlideBackAndDock(centerX, topY, () =>
        {
            UpdateRoamCompanionUi();
            ShowSpeechBubble("Docked back in your Notch!", JangoMood.Happy, speak: false);
        });
    }

    private void UpdateRoamCompanionUi()
    {
        bool roaming = _settingsStore.Current.CompanionRoaming;
        if (RoamCompanionBtn is not null)
        {
            RoamCompanionBtn.Content = roaming ? "🧲 Dock to Notch" : "🤖 Roam 3D Robot";
            RoamCompanionBtn.Style = (Style)Application.Current.Resources[roaming ? "EmeraldButtonStyle" : "AccentButtonStyle"];
        }
        if (RoamQuickBtn is not null)
        {
            RoamQuickBtn.Content = roaming ? "🧲 Dock" : "🤖 Roam";
            RoamQuickBtn.Style = (Style)Application.Current.Resources[roaming ? "EmeraldButtonStyle" : "GlassButtonStyle"];
        }
        if (RoamStatusText is not null)
        {
            RoamStatusText.Text = roaming ? "Roaming desktop" : "Docked";
            RoamStatusText.Foreground = (Brush)Application.Current.Resources[roaming ? "AccentEmeraldBrush" : "MutedInkBrush"];
        }
    }

    private void RoamCompanion_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ToggleCompanionRoaming();
    }

    // ========================================================================
    // TELEMETRY, SPEECH BUBBLE & DROPLET / UNFOLDING STACK NOTIFICATIONS
    // ========================================================================
    private void UpdateCompactTelemetry(bool triggerPowerHudOnChange = true)
    {
        ClockText.Text = DateTime.Now.ToString("HH:mm");
        var (pct, charging, _) = _batteryService.Read();

        BatteryText.Text = $"{pct}%";
        var batBrush = pct <= 20 && !charging
            ? (Brush)Application.Current.Resources["AccentRoseBrush"]
            : charging
                ? (Brush)Application.Current.Resources["AccentEmeraldBrush"]
                : (Brush)Application.Current.Resources["PrimaryInkBrush"];

        BatteryText.Foreground = charging
            ? (Brush)Application.Current.Resources["AccentEmeraldBrush"]
            : (Brush)Application.Current.Resources["SecondaryInkBrush"];

        BatteryFillBar.Background = batBrush;
        BatteryFillBar.Width = Math.Clamp(pct / 100.0 * 18.0, 2.5, 18.0);
        BatteryBoltIcon.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;

        if (ControlBatteryText is not null)
        {
            ControlBatteryText.Text = charging ? $"⚡ {pct}% AC" : $"🔋 {pct}% Bat";
            ControlBatteryText.Foreground = batBrush;
        }

        if (triggerPowerHudOnChange && _lastChargingState.HasValue && _lastChargingState.Value != charging)
        {
            ShowPowerHud(charging, pct);
        }
        _lastChargingState = charging;
    }

    private void ShowSpeechBubble(string message, JangoMood? mood = null, bool speak = true, bool userInitiated = false)
    {
        if (mood.HasValue) SetJangoMood(mood.Value);
        SpeechBubbleText.Text = message;
        SpeechBubbleBorder.Visibility = Visibility.Visible;
        SyncWindowBounds();
        _bubbleHideTimer.Stop();
        _bubbleHideTimer.Start();

        if (_companionWindow is not null && _companionWindow.IsRoamingActive)
        {
            _companionWindow.ShowBubble(message.Length > 48 ? message[..45] + "..." : message);
        }

        bool allowWhileMusic = userInitiated || !(_mediaController.IsPlaying && _settingsStore.Current.QuietVoiceDuringMusic);
        if (speak && _settingsStore.Current.TtsVoiceEnabled && !_isSystemLocked && allowWhileMusic)
        {
            SpeakTextAsync(message);
        }
    }

    private void PushDropletAlert(string title, string body, string source, string? todoId = null, AlertAppKind? kindOverride = null)
    {
        var entry = _notificationService.Enqueue(title, body, source, todoId, kindOverride);
        ShowSingleDropletCard(entry);
        RenderAlertsList();
    }

    private void ShowSingleDropletCard(AlertEntry entry)
    {
        _activeDropletAlert = entry;
        _notificationService.IsStackExpanded = false;
        DropletStackBorder.Visibility = Visibility.Collapsed;

        DropletIconText.Text = NotificationService.GetIconGlyph(entry.AppKind);
        DropletSourceText.Text = entry.Source.ToUpperInvariant();
        DropletTimeText.Text = entry.RelativeTimeLabel;
        DropletTitleText.Text = entry.Title;
        DropletBodyText.Text = entry.Body;

        bool isReminder = entry.AppKind == AlertAppKind.Reminder || !string.IsNullOrEmpty(entry.TodoId);
        DropletReminderActions.Visibility = isReminder ? Visibility.Visible : Visibility.Collapsed;

        int total = _notificationService.TotalCount;
        bool showStackBadge = total > 1 && !isReminder;
        DropletViewAllBtn.Content = $"View all · {total}";
        DropletViewAllBtn.Visibility = showStackBadge ? Visibility.Visible : Visibility.Collapsed;
        DropletStackPeek.Visibility = showStackBadge ? Visibility.Visible : Visibility.Collapsed;

        BlurHelper.ApplyDropletSurface(DropletBannerBorder, _settingsStore.Current.GlassFinish, entry.AppKind);
        ApplyCurrentSurfaceTint();

        if (_state != NotchViewState.Expanded)
        {
            DropletSingleHost.Visibility = Visibility.Visible;
            var slideIn = new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Timeline.SetDesiredFrameRate(slideIn, 60);
            DropletSlideTransform.BeginAnimation(TranslateTransform.YProperty, slideIn);

            SyncWindowBounds();
            _dropletHideTimer.Stop();
            if (!isReminder) _dropletHideTimer.Start();
        }
    }

    private void UnfoldNotificationStack()
    {
        if (_notificationService.TotalCount == 0) return;

        _dropletHideTimer.Stop();
        _notificationService.IsStackExpanded = true;
        DropletSingleHost.Visibility = Visibility.Collapsed;

        StackCountText.Text = $"{_notificationService.TotalCount} notification{(_notificationService.TotalCount == 1 ? "" : "s")}";
        BlurHelper.ApplyStackContainerSurface(DropletStackBorder, _settingsStore.Current.GlassFinish);
        RenderNotificationStackItems();

        DropletStackBorder.Visibility = Visibility.Visible;
        SyncWindowBounds();

        // Smooth 60fps spring unfold matching 1e3-viewall-unfold.png -> 1e4-viewall.png
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(260);
        var sy = new DoubleAnimation(0.84, 1.0, dur) { EasingFunction = ease };
        var ty = new DoubleAnimation(-12, 0, dur) { EasingFunction = ease };
        var op = new DoubleAnimation(0.3, 1.0, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(sy, 60);
        Timeline.SetDesiredFrameRate(ty, 60);
        Timeline.SetDesiredFrameRate(op, 60);

        StackUnfoldScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        StackUnfoldTranslate.BeginAnimation(TranslateTransform.YProperty, ty);
        DropletStackBorder.BeginAnimation(OpacityProperty, op);
    }

    private void RenderNotificationStackItems()
    {
        StackItemsPanel.Children.Clear();
        int idx = 0;
        foreach (var alert in _notificationService.History.ToList())
        {
            var subCard = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(15),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                RenderTransform = new TranslateTransform(0, 0),
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconBox = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 1, 11, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = NotificationService.GetIconGlyph(alert.AppKind),
                    FontSize = 15,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Grid.SetColumn(iconBox, 0);
            grid.Children.Add(iconBox);

            var contentStack = new StackPanel();
            var topDock = new DockPanel();
            var timeTxt = new TextBlock
            {
                Text = alert.RelativeTimeLabel,
                Foreground = new SolidColorBrush(Color.FromArgb(148, 203, 213, 225)),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(timeTxt, Dock.Right);
            topDock.Children.Add(timeTxt);

            topDock.Children.Add(new TextBlock
            {
                Text = alert.Source.ToUpperInvariant(),
                Foreground = new SolidColorBrush(Color.FromArgb(190, 226, 232, 240)),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            contentStack.Children.Add(topDock);

            contentStack.Children.Add(new TextBlock
            {
                Text = alert.Title,
                Foreground = (Brush)Application.Current.Resources["PrimaryInkBrush"],
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 1, 0, 1),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

            contentStack.Children.Add(new TextBlock
            {
                Text = alert.Body,
                Foreground = new SolidColorBrush(Color.FromArgb(212, 226, 232, 240)),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
            });

            Grid.SetColumn(contentStack, 1);
            grid.Children.Add(contentStack);
            subCard.Child = grid;

            // Staggered slide-in animation per stacked card
            var slide = new DoubleAnimation(-14 - idx * 8, 0, TimeSpan.FromMilliseconds(220 + idx * 45))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Timeline.SetDesiredFrameRate(slide, 60);
            ((TranslateTransform)subCard.RenderTransform).BeginAnimation(TranslateTransform.YProperty, slide);

            StackItemsPanel.Children.Add(subCard);
            idx++;
        }
    }

    private void DropletViewAll_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        UnfoldNotificationStack();
    }

    private void DropletShowLess_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _notificationService.IsStackExpanded = false;
        DropletStackBorder.Visibility = Visibility.Collapsed;
        if (_notificationService.Latest is { } latest)
        {
            ShowSingleDropletCard(latest);
        }
        else
        {
            SyncWindowBounds();
        }
    }

    private void DropletStackClear_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _notificationService.ClearAll();
        DropletStackBorder.Visibility = Visibility.Collapsed;
        DropletSingleHost.Visibility = Visibility.Collapsed;
        ApplyCurrentSurfaceTint();
        SyncWindowBounds();
        RenderAlertsList();
    }

    private void NotchShell_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_state == NotchViewState.Collapsed && _hudMode == ActiveHudMode.None)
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
        DropletSingleHost.Visibility = Visibility.Collapsed;
        ApplyCurrentSurfaceTint();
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
            _notificationService.Dismiss(_activeDropletAlert.Id);
        }
        _dropletHideTimer.Stop();
        DropletSingleHost.Visibility = Visibility.Collapsed;
        ApplyCurrentSurfaceTint();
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
        DropletSingleHost.Visibility = Visibility.Collapsed;
        ApplyCurrentSurfaceTint();
        SyncWindowBounds();
        ShowSpeechBubble("Snoozed reminder for 10 minutes.", JangoMood.Neutral, speak: false);
    }

    private void NotchShell_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText))
        {
            e.Effects = DragDropEffects.Copy;
            PrimaryStatusText.Text = "Drop to pin";
            PrimaryStatusText.Visibility = Visibility.Visible;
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
        PrimaryStatusText.Visibility = Visibility.Collapsed;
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
        if (System.Threading.Interlocked.Exchange(ref _systemTickRunning, 1) == 1) return;

        try
        {
            _tickCount++;

            // Update compact clock/battery every 5s unless a power countdown is active to minimize idle polling
            if (_tickCount % 5 == 1 || !string.IsNullOrEmpty(_pendingPowerAction))
            {
                UpdateCompactTelemetry(triggerPowerHudOnChange: true);
            }

            var adaptiveRec = _coreOrchestrator?.CurrentRecommendation;
            bool pauseBgPolling = adaptiveRec?.BackgroundPollingPaused == true
                || adaptiveRec?.Mode is AdaptiveWorkspaceMode.Focus or AdaptiveWorkspaceMode.PrivacyLockdown;

            // Refresh local weather off-UI-thread every ~20 minutes without blocking (skip in Focus/Private)
            if (!pauseBgPolling && _tickCount % 1200 == 0)
            {
                _ = System.Threading.Tasks.Task.Run(() => _weatherService.RefreshAsync());
                UpdateSeasonalDecorations();
            }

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
                    PowerCountdownText.Text = $"{label} in {_powerCountdownSec}s — click Cancel to stop";
                    PrimaryStatusText.Text = $"{label} {_powerCountdownSec}s";
                    PrimaryStatusText.Visibility = Visibility.Visible;
                }
            }

            // Poll live Windows SMTC media every 1 second while playing (2s when idle), guarded against hung SMTC providers
            if (_mediaController.IsPlaying || _tickCount % 2 == 0)
            {
                var pollTask = _mediaController.PollAsync();
                var finished = await System.Threading.Tasks.Task.WhenAny(
                    pollTask,
                    System.Threading.Tasks.Task.Delay(2500));
                if (finished == pollTask)
                {
                    var media = await pollTask;
                    UpdateMediaUi(media);
                    _companionWindow?.SetMusicDancing(media.IsPlaying);
                }
            }

            // Event-driven context adaptation & Action Bar update off-UI-thread every 3s when expanded or authorized Context/Assistant mode (zero screen pixel polling)
            bool allowForegroundMetadata = !_isSystemLocked &&
                adaptiveRec?.Mode != AdaptiveWorkspaceMode.PrivacyLockdown &&
                (_state == NotchViewState.Expanded ||
                 !string.Equals(_settingsStore.Current.PrivacyMode, "Private", StringComparison.OrdinalIgnoreCase));
            if (_tickCount % 3 == 0 && allowForegroundMetadata)
            {
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    var (procName, winTitle, _) = Win32Native.GetForegroundAppSummary(_hwnd);
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (_state == NotchViewState.Expanded)
                        {
                            UpdateContextActionBar(procName, winTitle);
                        }
                        SyncAdaptiveWorkspaceUi(procName, winTitle);
                    });
                });
            }

            // Refresh open Windows apps & coding activity off-thread every 4 seconds ONLY while viewing Apps or Activity tab
            if (_tickCount % 4 == 0 && _state == NotchViewState.Expanded &&
                (_activeTab == "Apps" || _activeTab == "Activity"))
            {
                _ = RefreshOpenAppsAndActivityAsync();
            }

            // Check due To-do reminders ("Reminders that talk" when PC is unlocked)
            var now = DateTimeOffset.Now;
            bool todoUpdated = false;
            foreach (var todo in _settingsStore.Todos)
            {
                if (!todo.Completed && !todo.Reminded && todo.DueAt.HasValue && todo.DueAt.Value <= now)
                {
                    todo.Reminded = true;
                    todoUpdated = true;
                    if (!_isSystemLocked)
                    {
                        PushDropletAlert(todo.Title, $"Due {now:HH:mm} · from your to-do list", "REMINDER", todo.Id, AlertAppKind.Reminder);
                        if (_settingsStore.Current.TalkOnDueTodoEnabled && _settingsStore.HasGeminiApiKey)
                        {
                            string duePrompt =
                                $"The user's to-do reminder is due right now: \"{todo.Title}\". " +
                                "Tell them warmly that it's due, suggest 2 or 3 crisp first steps or ideas, and offer to help (for example by writing a note, email, or document for it).";
                            _ = StartTalkWithNotchAsync(duePrompt);
                        }
                        else
                        {
                            ShowSpeechBubble($"Reminder: {todo.Title}", JangoMood.Surprised, speak: _settingsStore.Current.TalkOnDueTodoEnabled);
                        }
                    }
                }
            }
            if (todoUpdated)
            {
                _settingsStore.SaveTodos();
                RenderTodoList();
            }

            // Poll Instagram Business / Creator DMs every 45 seconds when configured (paused in Focus/Private)
            if (!pauseBgPolling && _tickCount % 45 == 10 && _settingsStore.HasInstagramToken)
            {
                _ = PollInstagramDmsIntoChatsAsync();
            }

            // Proactive check-ins (max 3/day, 9:00-21:00, only when active at PC and not paused by Focus/Private)
            int idle = Win32Native.GetUserIdleSeconds();
            if (!pauseBgPolling &&
                _settingsStore.Current.ProactiveChatsEnabled &&
                _settingsStore.HasGeminiApiKey &&
                (DateTimeOffset.UtcNow - _lastProactiveCheckUtc).TotalMinutes >= 45 &&
                _profileMemoryService.CanSendProactiveChatNow(
                    DateTime.Now,
                    _isSystemLocked,
                    _isFullscreenAppActive,
                    _mediaController.IsPlaying,
                    _geminiLiveService.IsActive,
                    isUserActive: idle < 60))
            {
                _lastProactiveCheckUtc = DateTimeOffset.UtcNow;
                _ = TriggerProactiveCheckInAsync();
            }

            // Sleepy mood after 75s idle
            if (idle >= 75 && !_mediaController.IsPlaying && _jangoMood != JangoMood.Sleepy)
            {
                SetJangoMood(JangoMood.Sleepy);
            }
            else if (idle < 5 && _jangoMood == JangoMood.Sleepy)
            {
                SetJangoMood(JangoMood.Happy);
            }

            TickHealthyBreakAndStandby();
        }
        catch
        {
            // Never let a transient timer exception kill or stall the WPF dispatcher
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _systemTickRunning, 0);
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _isSystemLocked = true;
            _pendingPowerAction = null;
            CancelActiveAiCommand();
            PowerCountdownBanner.Visibility = Visibility.Collapsed;
            _companionWindow?.PauseForLockOrFullscreen(true);
            _gestureService.PauseForLock();
            _clapService.PauseForLock();
            _voiceService.StopForLock();
            _geminiLiveService.StopForLock();
            _screenWatcher.StopForLock();
            StopPrivacyAndBreakForLock();
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _isSystemLocked = false;
            _companionWindow?.PauseForLockOrFullscreen(false);
            if (_settingsStore.Current.HandGesturesEnabled) _gestureService.ResumeAfterUnlock();
            if (_settingsStore.Current.ClapControlsEnabled) _clapService.ResumeAfterUnlock();
            ShowSpeechBubble("Welcome back!", JangoMood.Happy, speak: false);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Native.WmHotkey)
        {
            int id = wParam.ToInt32();
            if (id == Win32Native.PrivacyHotkeyId)
            {
                if (!_isSystemLocked && !_isFullscreenAppActive)
                {
                    TogglePrivacyScreen();
                    handled = true;
                }
            }
            else if (id == Win32Native.TalkHotkeyId)
            {
                if (!_isSystemLocked)
                {
                    _ = ToggleTalkWithNotchAsync();
                    handled = true;
                }
            }
            else if (id == Win32Native.WritingFixHotkeyId)
            {
                if (!_isSystemLocked)
                {
                    _ = TriggerWritingFixAsync();
                    handled = true;
                }
            }
        }
        return IntPtr.Zero;
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        Win32Native.UnregisterPrivacyHotkey(_hwnd);
        Win32Native.UnregisterTalkHotkey(_hwnd);
        Win32Native.UnregisterWritingFixHotkey(_hwnd);
        _systemTick.Stop();
        _bubbleHideTimer.Stop();
        _dropletHideTimer.Stop();
        _hudHideTimer.Stop();
        ShutdownGpuJango();
        StopPrivacyAndBreakForLock();
        if (_companionWindow is not null)
        {
            try { _companionWindow.Close(); } catch { }
            _companionWindow = null;
        }
        CancelActiveAiCommand();
        _autonomyEngine?.CancelActiveTask();
        _gestureService.Dispose();
        _clapService.Dispose();
        _voiceService.Dispose();
        _geminiLiveService.Dispose();
        _screenWatcher.Dispose();
        _wakeWordService.Dispose();
        _phoneLinkService.Dispose();
        _phase3Service?.Dispose();
    }
}
