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
using Nova.Core.Voice;
using WindowsNotchPro.Controls;
using WindowsNotchPro.Services;

namespace WindowsNotchPro;

public enum ProInteractionState { Idle, Connecting, Listening, Thinking, Speaking, Error, Disconnected }

public partial class MainWindow : Window
{
    private const double OrbTuckWidth = 112;
    private const double CollapsedWidth = 356;
    private const double CollapsedNotifyWidth = 468;
    private const double ExpandedWidth = 620;
    private const double MinOrbHeightDip = 72;
    private const double MinCollapsedHeightDip = 82;
    private const double MinExpandedHeightDip = 520;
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
    private readonly AudioBrightnessService _audioBrightness = new();
    private readonly SystemTelemetryService _telemetryService;
    private readonly NovaAutonomyEngine _autonomyEngine;
    private readonly NovaContextIntelligenceService _contextIntelligence;
    private readonly NovaCoreOrchestrator _coreOrchestrator;
    private readonly NovaUpdateService _updateService;
    private readonly CompanionServer _companionServer;
    private readonly Nova.Core.Modules.NovaServiceContainer _serviceContainer = new();
    private readonly Nova.Core.Modules.NovaModuleRegistry _moduleRegistry = new();
    private readonly WeatherService _weatherService;
    private readonly WritingAssistantService _writingAssistant;
    private readonly ContactsAndMessagingService _contactsService;
    private readonly PhoneLinkService _phoneLinkService;
    private readonly UserProfileService _userProfileService;
    private readonly GeminiLiveVoiceService _liveVoice;
    private string? _activeApprovalHash;
    private bool _showingAutonomyHistory;
    private bool _syncingProAiUi;
    private bool _syncingProUpdateUi;

    private NotchSettings _settings;
    private IntPtr _hwnd;
    private object? _sapiVoice;
    private Type? _sapiVoiceType;
    private bool _isListening;
    private bool _isClosing;
    private bool _ttsMuted;
    private bool _isExpanded;
    private bool _isOrbTucked;
    private bool _autoAurora = true;
    private int _auroraIndex;
    private bool _keepAwakeActive;
    private CancellationTokenSource? _patrolCts;
    private CancellationTokenSource? _aiRequestCts;
    private ProInteractionState _interactionState = ProInteractionState.Idle;
    private double _liveAudioLevel;
    private readonly System.Text.StringBuilder _liveInputTranscript = new();
    private readonly System.Text.StringBuilder _liveOutputTranscript = new();
    private IntPtr _winEventHook;
    private NativeInterop.WinEventDelegate? _winEventDelegate;
    private UnifiedWorkspaceWindow? _workspaceWindow;
    private NovaDesktopHostState _hostState = null!;
    private TrayIconService? _trayIcon;
    private bool? _reducedMotionOverride;
    private bool _isAiBusy;
    private string _lastStatusSubtitle = "Idle · Ready";
    private string? _pendingTypoFix;
    private string? _activeNotificationTitle;

    private readonly DispatcherTimer _clockTimer = new();
    private readonly DispatcherTimer _auroraTimer = new();
    private readonly DispatcherTimer _focusTimer = new();
    private readonly DispatcherTimer _waveTimer = new();
    private readonly DispatcherTimer _orbEvalTimer = new();
    private int _focusSecondsRemaining = 25 * 60;
    private bool _focusRunning;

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

        var unifiedDir = Nova.Core.Migration.NovaUnifiedPaths.UnifiedDataDir;
        _settingsStore = new SettingsStore(AuditLogger.Instance, unifiedDir);
        _settingsService = new SettingsService(_settingsStore);
        _settings = _settingsService.Current;
        _settingsStore.SettingsChanged += updated => Dispatcher.BeginInvoke(() => SynchronizeSettingsState(updated));
        _aiBrain = new AiBrainService(_settingsService);

        _fileManager = new SafeFileManager(AuditLogger.Instance);
        _appManager = new SafeAppManager(AuditLogger.Instance);
        _securityVault = new SecurityVault(AuditLogger.Instance, unifiedDir);
        _mediaController = new MediaController(AuditLogger.Instance);
        _notificationService = new NotificationService(Dispatcher, _settings.NotificationsEnabled);
        _commandParser = new CommandParser(_fileManager, _appManager, _securityVault, _mediaController, AuditLogger.Instance);
        _systemControl = new SystemControlService(AuditLogger.Instance);
        _telemetryService = new SystemTelemetryService();
        _contextIntelligence = new NovaContextIntelligenceService(_settingsStore, AuditLogger.Instance);
        _coreOrchestrator = new NovaCoreOrchestrator();
        _coreOrchestrator.ConfigureAdaptation(_settingsService.Current.AutoAdaptiveMode, _settingsService.Current.ManualAdaptiveMode);
        SyncProAdaptiveWorkspace();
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
                        _notificationService.Enqueue("Update Available", $"NOVA v{res.AvailableVersion} is ready to review in Updates.", "Updater", durationMs: 5000));
                }
            });
        }

        // v4.6.0 Unified migrated capabilities & DI composition
        _weatherService = new WeatherService();
        _writingAssistant = new WritingAssistantService();
        _contactsService = new ContactsAndMessagingService(unifiedDir);
        _phoneLinkService = new PhoneLinkService();
        _userProfileService = new UserProfileService(unifiedDir);
        _liveVoice = new GeminiLiveVoiceService(_settingsService)
        {
            ToolExecutor = ExecuteAiToolAsync,
        };
        WireLiveVoiceEvents();

        _serviceContainer.RegisterSingleton(_settingsStore);
        _serviceContainer.RegisterSingleton(_settingsService);
        _serviceContainer.RegisterSingleton(_aiBrain);
        _serviceContainer.RegisterSingleton(_contextIntelligence);
        _serviceContainer.RegisterSingleton(_coreOrchestrator);
        _serviceContainer.RegisterSingleton(_updateService);
        _serviceContainer.RegisterSingleton(_weatherService);
        _serviceContainer.RegisterSingleton(_writingAssistant);
        _serviceContainer.RegisterSingleton(_contactsService);
        _serviceContainer.RegisterSingleton(_phoneLinkService);
        _serviceContainer.RegisterSingleton(_userProfileService);
        _serviceContainer.RegisterSingleton(_liveVoice);
        _serviceContainer.RegisterSingleton(_moduleRegistry);
        InitializeUnifiedModules();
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
            telemetry: _telemetryService,
            dataDirectory: unifiedDir);
        _autonomyEngine.TaskUpdated += task =>
        {
            _coreOrchestrator.EventBus.Emit(NovaEventTopic.TaskProgressed, nameof(NovaAutonomyEngine), $"{task.Goal}: {task.Status}");
            Dispatcher.BeginInvoke(() =>
            {
                UpdateAutonomyBanner(task);
                SyncProAdaptiveWorkspace();
            });
        };
        _companionServer = new CompanionServer(
            _commandParser,
            _securityVault,
            _settingsStore,
            _notificationService,
            _mediaController,
            AuditLogger.Instance);

        _hostState = new NovaDesktopHostState(
            _settingsService,
            _aiBrain,
            _autonomyEngine,
            _contextIntelligence,
            _userProfileService,
            _liveVoice,
            _moduleRegistry,
            _updateService,
            _telemetryService,
            _coreOrchestrator)
        {
            SubmitPromptAsync = ExecuteUserPromptAsync,
            CancelPrompt = CancelActiveAiRequest,
            ToggleVoiceAsync = ToggleLiveVoiceFromAnySurfaceAsync,
            ToggleNotch = () => Dispatcher.BeginInvoke(() => { Show(); Activate(); SetExpanded(!_isExpanded); }),
            LockWorkstation = () => Dispatcher.BeginInvoke(() => { StopKeepAwakePatrol(); NativeInterop.LockWorkstation(); }),
            ApplyGlassOrThemeChanged = () => Dispatcher.BeginInvoke(() => SynchronizeSettingsState(_settingsService.Current)),
            SetModuleEnabledRequested = (modId, enable) => Dispatcher.BeginInvoke(() => SetUnifiedModuleEnabled(modId, enable)),
            ToggleReducedMotionRequested = () => Dispatcher.BeginInvoke(() =>
            {
                bool current = _reducedMotionOverride ?? !SystemParameters.ClientAreaAnimation;
                _reducedMotionOverride = !current;
                ApplyNovaEyesState();
                PublishHostState();
            }),
            ClearConversationRequested = () => Dispatcher.BeginInvoke(() =>
            {
                _hostState.ClearActiveConversation();
                AssistantReplyText.Text = "Conversation cleared.";
                PublishHostState();
            }),
            CheckUpdatesAsync = async () => { await _updateService.CheckForUpdatesAsync(forceRefresh: true); PublishHostState(); },
            DownloadUpdateAsync = async () => { await _updateService.DownloadAndStageAsync(); PublishHostState(); },
            InstallUpdate = () => Dispatcher.BeginInvoke(() => ProUpdateInstall_Click(this, new RoutedEventArgs())),
            RunAutonomyGoalAsync = async goal =>
            {
                var taskRes = await _autonomyEngine.RunWorkflowAsync(goal);
                Dispatcher.BeginInvoke(() =>
                {
                    AssistantReplyText.Text = taskRes.FinalReport;
                    _hostState.RecordConversationTurn("assistant", taskRes.FinalReport, "Autonomy", "verified");
                    SetProInteractionState(ProInteractionState.Idle, $"Autonomy · {NovaPermissionPolicy.FormatStatusBadge(taskRes.Status)}");
                    SpeakReply(taskRes.FinalReport);
                });
            },
        };
        _serviceContainer.RegisterSingleton(_hostState);

        _autoAurora = _settings.AutoAurora;
        _auroraIndex = Math.Clamp(_settings.ThemeIndex, 0, AuroraThemes.Length - 1);
        _ttsMuted = _settings.TtsMuted;
        _commandParser.SetAssistantName(_settings.AssistantName);

        AssistantNameText.Text = _commandParser.AssistantName;
        CollapsedStatusText.Text = _commandParser.AssistantName;
        AutoAuroraButton.Content = _autoAurora ? "Auto" : "Manual";
        MuteTtsButton.Content = _ttsMuted ? "Voice: Muted" : "Voice: On";

        CommandInputBox.TextChanged += (_, _) =>
        {
            var raw = CommandInputBox.Text ?? string.Empty;
            CommandPlaceholder.Visibility = string.IsNullOrEmpty(raw)
                ? Visibility.Visible
                : Visibility.Collapsed;
            UpdateLiveTypoChip(raw);
        };

        _notificationService.ActiveChanged += OnNotificationChanged;
        _mediaController.SessionChanged += OnMediaSessionChanged;

        ConfigureSpeechSynthesis();
        ConfigureTimers();
        SyncProAiProviderUi();
        SyncProAdaptiveWorkspace();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        // Disable rectangular DWM rounding/backdrops on our layered capsule window so no dark square box appears
        NativeInterop.DisableRoundedFrameAndBackdrop(_hwnd);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);
        SystemEvents.UserPreferenceChanged += OnSystemUserPreferenceChanged;

        // Event-driven Win32 hook detects maximized/fullscreen browsers without tight polling
        _winEventDelegate = OnWinEventCallback;
        _winEventHook = NativeInterop.RegisterForegroundEventHook(_winEventDelegate);

        if (_settings.AutoGlassFinish)
        {
            SyncGlassFinishToWindowsAppearance(notifyOnChange: false, forceApply: true);
        }
        else
        {
            ApplyGlassFinish(_settings.GlassFinish, persist: false);
        }
        ApplyAuroraTheme(AuroraThemes[_auroraIndex].Primary, AuroraThemes[_auroraIndex].Secondary);
        ApplyNovaEyesState();
        EvaluateMaximizedOrbTuck();
        ApplyWindowBoundsAtomic(pulseScale: false);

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
            Dispatcher.Invoke(() => SynchronizeSettingsState(updated));
        };
        _companionServer.Start();
        InitializeTrayIcon();
        PublishHostState();

        AuditLogger.Instance.Log(
            "system",
            "notch_started",
            "allowed",
            $"NOVA v5.0.1 · Per-Monitor V2 DPI · LiveVoice=Gemini · Finish={_settings.GlassFinish} (Auto={_settings.AutoGlassFinish}) · OrbTuck={_settings.OrbTuckOnMaximize} · Companion={_companionServer.ListenUrl}");
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _isClosing = true;
        SystemEvents.UserPreferenceChanged -= OnSystemUserPreferenceChanged;
        NativeInterop.UnregisterEventHook(_winEventHook);
        _winEventHook = IntPtr.Zero;
        _winEventDelegate = null;
        _orbEvalTimer.Stop();
        CancelActiveAiRequest();
        StopKeepAwakePatrol();
        _liveVoice.Dispose();
        _autonomyEngine.CancelActiveTask();
        _clockTimer.Stop();
        _auroraTimer.Stop();
        _focusTimer.Stop();
        _waveTimer.Stop();
        _mediaController.Dispose();
        _notificationService.Dispose();
        _companionServer.Dispose();
        _moduleRegistry.StopAll();
        _phoneLinkService.Dispose();
        _trayIcon?.Dispose();
        _trayIcon = null;
        if (_workspaceWindow is not null)
        {
            try
            {
                _workspaceWindow.PrepareForShutdown();
                _workspaceWindow.Close();
            }
            catch { }
            _workspaceWindow = null;
        }
        _hostState?.Dispose();
        _serviceContainer.Dispose();
        if (_sapiVoice is not null)
        {
            Marshal.FinalReleaseComObject(_sapiVoice);
            _sapiVoice = null;
        }
    }

    private void OnWinEventCallback(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        // Only react to top-level window events (OBJID_WINDOW == 0)
        if (idObject != 0 || hwnd == IntPtr.Zero || hwnd == _hwnd) return;
        Dispatcher.BeginInvoke(() =>
        {
            _orbEvalTimer.Stop();
            _orbEvalTimer.Start();
        });
    }

    private void OnSystemUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility or UserPreferenceCategory.Color)
        {
            Dispatcher.BeginInvoke(() =>
            {
                SyncGlassFinishToWindowsAppearance(notifyOnChange: true);
                ApplyNovaEyesState();
            });
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmDpiChanged)
        {
            Dispatcher.BeginInvoke(() => ApplyWindowBoundsAtomic(pulseScale: false));
        }
        else if (msg is WmSettingChange or WmThemeChanged or WmDwmColorizationColorChanged)
        {
            Dispatcher.BeginInvoke(() => SyncGlassFinishToWindowsAppearance(notifyOnChange: true));
        }
        return IntPtr.Zero;
    }

    private (double DpiX, double DpiY) GetCurrentDpiScale()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            return (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0, dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0);
        }
        catch
        {
            return (1.0, 1.0);
        }
    }

    private double GetTargetWidth()
    {
        bool bannerVisible = AutonomyTaskBanner?.Visibility == Visibility.Visible;
        if (_isExpanded) return ExpandedWidth;
        if (bannerVisible) return Math.Max(CollapsedNotifyWidth, 500);
        if (_notificationService.HasActive) return CollapsedNotifyWidth;
        return _isOrbTucked ? OrbTuckWidth : CollapsedWidth;
    }

    private double MeasureTargetHeightDip(double targetWidthDip, double maxHeightDip)
    {
        double desiredMin = _isExpanded
            ? Math.Min(MinExpandedHeightDip, maxHeightDip)
            : (_isOrbTucked && !_notificationService.HasActive && AutonomyTaskBanner?.Visibility != Visibility.Visible
                ? MinOrbHeightDip
                : MinCollapsedHeightDip);

        double safeMax = Math.Max(desiredMin, maxHeightDip);
        if (NotchRootGrid is null) return desiredMin;
        NotchRootGrid.Measure(new Size(targetWidthDip, double.PositiveInfinity));
        double measured = Math.Ceiling(NotchRootGrid.DesiredSize.Height) + 2;
        return Math.Clamp(Math.Max(measured, desiredMin), desiredMin, safeMax);
    }

    private void ApplyWindowBoundsAtomic(bool pulseScale = false)
    {
        var (dpiX, dpiY) = GetCurrentDpiScale();
        var targetWidthDip = GetTargetWidth();

        NativeInterop.WinRect workPx = _hwnd != IntPtr.Zero
            ? NativeInterop.GetWorkAreaForHwndPixels(_hwnd)
            : default;

        if (workPx.Width <= 0 || workPx.Height <= 0)
        {
            var wa = SystemParameters.WorkArea;
            workPx = new NativeInterop.WinRect
            {
                Left = (int)Math.Round(wa.Left * dpiX),
                Top = (int)Math.Round(wa.Top * dpiY),
                Right = (int)Math.Round(wa.Right * dpiX),
                Bottom = (int)Math.Round(wa.Bottom * dpiY),
            };
        }

        double maxWidthDip = Math.Max(260, (workPx.Width / dpiX) - 24);
        double maxHeightDip = Math.Max(160, (workPx.Height / dpiY) - 16);
        targetWidthDip = Math.Min(targetWidthDip, maxWidthDip);
        double targetHeightDip = MeasureTargetHeightDip(targetWidthDip, maxHeightDip);

        // Keep WPF layout bounds in sync with physical Win32 size
        Width = targetWidthDip;
        Height = targetHeightDip;

        if (_hwnd != IntPtr.Zero)
        {
            int pxW = (int)Math.Ceiling(targetWidthDip * dpiX);
            int pxH = (int)Math.Ceiling(targetHeightDip * dpiY);
            int pxX = workPx.Left + (workPx.Width - pxW) / 2;
            int pxY = workPx.Top + (int)Math.Round((_isOrbTucked && !_isExpanded ? 2 : 4) * dpiY);
            NativeInterop.SetWindowPosPixels(_hwnd, pxX, pxY, pxW, pxH, noActivate: true);
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + (wa.Width - targetWidthDip) / 2.0;
            Top = wa.Top + 4;
        }

        if (pulseScale && NotchScaleTransform is not null && SystemParameters.ClientAreaAnimation)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var scaleAnim = new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(scaleAnim, 60);
            NotchScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            NotchScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        }
    }

    private void UpdateSurfaceVisibility()
    {
        bool showOrb = !_isExpanded && _isOrbTucked && !_notificationService.HasActive && AutonomyTaskBanner?.Visibility != Visibility.Visible;
        if (CollapsedOrbView is not null) CollapsedOrbView.Visibility = showOrb ? Visibility.Visible : Visibility.Collapsed;
        if (CollapsedPillView is not null) CollapsedPillView.Visibility = (!_isExpanded && !showOrb) ? Visibility.Visible : Visibility.Collapsed;
        if (ExpandedCardScroll is not null) ExpandedCardScroll.Visibility = _isExpanded ? Visibility.Visible : Visibility.Collapsed;
        if (ExpandedCardView is not null) ExpandedCardView.Visibility = _isExpanded ? Visibility.Visible : Visibility.Collapsed;
        if (NotchShell is not null)
        {
            NotchShell.CornerRadius = new CornerRadius(showOrb ? 22 : (_isExpanded || _notificationService.HasActive ? 24 : 22));
        }
    }

    private void EvaluateMaximizedOrbTuck()
    {
        if (_isExpanded || _isListening || _hwnd == IntPtr.Zero) return;
        bool shouldTuck = _settings.OrbTuckOnMaximize
            && !_notificationService.HasActive
            && AutonomyTaskBanner?.Visibility != Visibility.Visible
            && NativeInterop.IsForegroundWindowMaximizedOrFullscreen(_hwnd);

        if (shouldTuck == _isOrbTucked) return;
        _isOrbTucked = shouldTuck;
        UpdateSurfaceVisibility();
        ApplyWindowBoundsAtomic(pulseScale: true);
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
        // Clock displays HH:mm only — 15s tick minimizes idle CPU wakeups on battery laptops
        _clockTimer.Interval = TimeSpan.FromSeconds(15);
        _clockTimer.Tick += (_, _) =>
        {
            var hm = DateTime.Now.ToString("HH:mm");
            if (!string.Equals(CollapsedClockText.Text, hm, StringComparison.Ordinal))
            {
                CollapsedClockText.Text = hm;
            }
        };
        _clockTimer.Start();
        CollapsedClockText.Text = DateTime.Now.ToString("HH:mm");

        _auroraTimer.Interval = TimeSpan.FromSeconds(4.5);
        _auroraTimer.Tick += (_, _) =>
        {
            if (!_autoAurora) return;
            var mode = _coreOrchestrator?.CurrentRecommendation.Mode ?? AdaptiveWorkspaceMode.Productivity;
            // Pause ambient color animation while tucked, collapsed & idle, or in Focus/Private mode to save CPU/GPU
            if ((!_isExpanded && !_isListening && !_notificationService.HasActive && _interactionState == ProInteractionState.Idle) ||
                _isOrbTucked ||
                mode is AdaptiveWorkspaceMode.Focus or AdaptiveWorkspaceMode.PrivacyLockdown)
            {
                return;
            }
            _auroraIndex = (_auroraIndex + 1) % AuroraThemes.Length;
            ApplyAuroraTheme(AuroraThemes[_auroraIndex].Primary, AuroraThemes[_auroraIndex].Secondary);
        };
        _auroraTimer.Start();

        _orbEvalTimer.Interval = TimeSpan.FromMilliseconds(180);
        _orbEvalTimer.Tick += (_, _) =>
        {
            _orbEvalTimer.Stop();
            EvaluateMaximizedOrbTuck();
        };

        _waveTimer.Interval = TimeSpan.FromMilliseconds(45);
        _waveTimer.Tick += (_, _) =>
        {
            if (_interactionState is not (ProInteractionState.Connecting or ProInteractionState.Listening or ProInteractionState.Speaking))
            {
                _waveTimer.Stop();
                return;
            }
            double amp = _liveVoice.IsActive ? Math.Max(0.18, _liveAudioLevel) : 0.72;
            double t = Environment.TickCount64 / (_interactionState == ProInteractionState.Speaking ? 110.0 : 165.0);
            ProWaveScale1.ScaleY = Math.Clamp(0.22 + Math.Abs(Math.Sin(t * 1.5)) * 0.78 * amp, 0.22, 1.0);
            ProWaveScale2.ScaleY = Math.Clamp(0.28 + Math.Abs(Math.Cos(t * 1.9)) * 0.72 * amp, 0.22, 1.0);
            ProWaveScale3.ScaleY = Math.Clamp(0.32 + Math.Abs(Math.Sin(t * 1.4 + 0.6)) * 0.68 * amp, 0.22, 1.0);
            ProWaveScale4.ScaleY = Math.Clamp(0.25 + Math.Abs(Math.Cos(t * 1.7 + 1.2)) * 0.75 * amp, 0.22, 1.0);
            ProWaveScale5.ScaleY = Math.Clamp(0.22 + Math.Abs(Math.Sin(t * 1.3 + 2.0)) * 0.78 * amp, 0.22, 1.0);
        };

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
                SyncProAdaptiveWorkspace();
                _notificationService.Enqueue("Focus session complete", "Your focus timer has finished.", "Focus Timer");
                SpeakReply("Focus session complete.");
            }
        };
        _focusTimer.Start();
    }

    private void ApplyAuroraTheme(Color primary, Color secondary)
    {
        if (AuroraStopPrimary is null || AuroraStopSecondary is null) return;
        if (!SystemParameters.ClientAreaAnimation)
        {
            AuroraStopPrimary.BeginAnimation(GradientStop.ColorProperty, null);
            AuroraStopSecondary.BeginAnimation(GradientStop.ColorProperty, null);
            AuroraStopPrimary.Color = primary;
            AuroraStopSecondary.Color = secondary;
            return;
        }
        var duration = TimeSpan.FromMilliseconds(1200);
        var mode = _coreOrchestrator?.CurrentRecommendation.Mode ?? AdaptiveWorkspaceMode.Productivity;
        int fps = mode is AdaptiveWorkspaceMode.Focus or AdaptiveWorkspaceMode.PrivacyLockdown ? 30 : 45;
        var animA = new ColorAnimation(primary, duration);
        var animB = new ColorAnimation(secondary, duration);
        Timeline.SetDesiredFrameRate(animA, fps);
        Timeline.SetDesiredFrameRate(animB, fps);
        AuroraStopPrimary.BeginAnimation(GradientStop.ColorProperty, animA);
        AuroraStopSecondary.BeginAnimation(GradientStop.ColorProperty, animB);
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

    private void AnimateWindowBounds(bool pulseScale = false) => ApplyWindowBoundsAtomic(pulseScale);

    private void SetExpanded(bool expand)
    {
        if (_isExpanded == expand) return;
        _isExpanded = expand;
        if (expand) _isOrbTucked = false;

        UpdateSurfaceVisibility();
        ApplyWindowBoundsAtomic(pulseScale: true);

        if (expand)
        {
            Activate();
            CommandInputBox.Focus();
        }
        else
        {
            EvaluateMaximizedOrbTuck();
        }
    }

    private void OnNotificationChanged(NotchNotification? active, int queuedCount)
    {
        if (active is null)
        {
            _activeNotificationTitle = null;
            NotificationBanner.Visibility = Visibility.Collapsed;
            EvaluateMaximizedOrbTuck();
            UpdateSurfaceVisibility();
            ApplyWindowBoundsAtomic();
            return;
        }

        _activeNotificationTitle = active.Title;
        var suffix = queuedCount > 0 ? $" (+{queuedCount})" : string.Empty;
        NotificationTitleText.Text = $"{active.Title} · {active.Source}{suffix}";
        NotificationBodyText.Text = active.Body;
        NotificationBanner.Visibility = Visibility.Visible;
        UpdateSurfaceVisibility();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var pulse = new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
        var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(pulse, 60);
        Timeline.SetDesiredFrameRate(fade, 60);
        NotificationScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        NotificationScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        NotificationBanner.BeginAnimation(OpacityProperty, fade);

        ApplyWindowBoundsAtomic();
    }

    private void OnMediaSessionChanged(MediaSessionState state)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!state.HasSession)
            {
                MediaTrackText.Text = "Media: No active session";
                MediaPlayPauseBtn.Content = "Play/Pause";
            }
            else
            {
                var artistSuffix = string.IsNullOrWhiteSpace(state.Artist) ? string.Empty : $" — {state.Artist}";
                MediaTrackText.Text = $"{state.Title}{artistSuffix}";
                MediaPlayPauseBtn.Content = state.IsPlaying ? "Pause" : "Play";
            }
            SyncProAdaptiveWorkspace();
        });
    }

    private void SetProInteractionState(ProInteractionState state, string? detail = null)
    {
        _interactionState = state;
        var modeLabel = _coreOrchestrator?.CurrentRecommendation.Label ?? "Productivity";
        var stateLabel = state switch
        {
            ProInteractionState.Connecting => "Connecting",
            ProInteractionState.Listening => "Listening",
            ProInteractionState.Thinking => "Thinking",
            ProInteractionState.Speaking => "Speaking",
            ProInteractionState.Error => "Error",
            ProInteractionState.Disconnected => "Disconnected",
            _ => "Idle",
        };

        if (CollapsedStatusText is not null)
        {
            CollapsedStatusText.Text = state == ProInteractionState.Idle
                ? _commandParser.AssistantName
                : $"{_commandParser.AssistantName} · {stateLabel}";
        }
        if (VoiceStateSubtitle is not null)
        {
            VoiceStateSubtitle.Text = string.IsNullOrWhiteSpace(detail)
                ? $"{stateLabel} · {modeLabel}"
                : detail;
        }

        var privacyMode = _contextIntelligence?.CurrentPrivacyMode ?? PrivacyOperatingMode.Private;
        if (ProPrivacyBadgeText is not null && ProPrivacyBadgeBorder is not null)
        {
            ProPrivacyBadgeText.Text = privacyMode switch
            {
                PrivacyOperatingMode.Private => "Privacy: Private",
                PrivacyOperatingMode.Assistant => "Privacy: Assistant",
                _ => "Privacy: Context",
            };
            ProPrivacyBadgeText.Foreground = new SolidColorBrush(privacyMode switch
            {
                PrivacyOperatingMode.Private => Color.FromRgb(0xFD, 0xA4, 0xAF),
                PrivacyOperatingMode.Assistant => Color.FromRgb(0x6E, 0xE7, 0xB7),
                _ => Color.FromRgb(0x7D, 0xD3, 0xFC),
            });
            ProPrivacyBadgeBorder.Background = new SolidColorBrush(privacyMode switch
            {
                PrivacyOperatingMode.Private => Color.FromArgb(0x26, 0xF4, 0x3F, 0x5E),
                PrivacyOperatingMode.Assistant => Color.FromArgb(0x24, 0x34, 0xD3, 0x99),
                _ => Color.FromArgb(0x24, 0x38, 0xBD, 0xF8),
            });
            ProPrivacyBadgeBorder.BorderBrush = new SolidColorBrush(privacyMode switch
            {
                PrivacyOperatingMode.Private => Color.FromArgb(0x55, 0xF4, 0x3F, 0x5E),
                PrivacyOperatingMode.Assistant => Color.FromArgb(0x55, 0x34, 0xD3, 0x99),
                _ => Color.FromArgb(0x55, 0x38, 0xBD, 0xF8),
            });
        }

        if (CollapsedPrivacyText is not null && CollapsedPrivacyPill is not null)
        {
            CollapsedPrivacyText.Text = privacyMode switch
            {
                PrivacyOperatingMode.Private => "PRIV",
                PrivacyOperatingMode.Assistant => "ASST",
                _ => "CTX",
            };
            CollapsedPrivacyText.Foreground = ProPrivacyBadgeText?.Foreground ?? Brushes.White;
            CollapsedPrivacyPill.Background = ProPrivacyBadgeBorder?.Background ?? Brushes.Transparent;
            CollapsedPrivacyPill.BorderBrush = ProPrivacyBadgeBorder?.BorderBrush ?? Brushes.Transparent;
        }
        var dotBrush = ProPrivacyBadgeText?.Foreground ?? Brushes.White;
        if (CollapsedPrivacyDot is not null) CollapsedPrivacyDot.Fill = dotBrush;
        if (TuckPrivacyDot is not null) TuckPrivacyDot.Fill = dotBrush;

        if (ProVoiceWavePanel is not null)
        {
            bool showWave = state is ProInteractionState.Connecting or ProInteractionState.Listening or ProInteractionState.Speaking;
            ProVoiceWavePanel.Visibility = showWave ? Visibility.Visible : Visibility.Collapsed;
            if (showWave)
            {
                if (!_waveTimer.IsEnabled) _waveTimer.Start();
            }
            else
            {
                _waveTimer.Stop();
                _liveAudioLevel = 0;
            }
        }
        UpdateMicButtonVisual(state);
        _lastStatusSubtitle = string.IsNullOrWhiteSpace(detail) ? $"{stateLabel} · {modeLabel}" : detail;
        ApplyNovaEyesState();
        PublishHostState();
    }

    private NovaEyeVisualState ResolveCurrentEyeState()
    {
        if (_interactionState == ProInteractionState.Error) return NovaEyeVisualState.Error;
        if (_interactionState == ProInteractionState.Listening) return NovaEyeVisualState.Listening;
        if (_interactionState is ProInteractionState.Connecting or ProInteractionState.Thinking) return NovaEyeVisualState.Thinking;
        if (_interactionState == ProInteractionState.Speaking) return NovaEyeVisualState.Responding;

        if (_autonomyEngine?.CurrentTask is { } task && AutonomyTaskBanner?.Visibility == Visibility.Visible)
        {
            return task.Status switch
            {
                AutonomyTaskStatus.AwaitingApproval => NovaEyeVisualState.Warning,
                AutonomyTaskStatus.Failed or AutonomyTaskStatus.Cancelled => NovaEyeVisualState.Error,
                AutonomyTaskStatus.Paused => NovaEyeVisualState.Paused,
                AutonomyTaskStatus.Completed => NovaEyeVisualState.Success,
                AutonomyTaskStatus.PartiallyCompleted => NovaEyeVisualState.Warning,
                _ => NovaEyeVisualState.Executing,
            };
        }

        if (_interactionState == ProInteractionState.Disconnected) return NovaEyeVisualState.Paused;
        if (_contextIntelligence?.CurrentPrivacyMode == PrivacyOperatingMode.Private) return NovaEyeVisualState.Idle;
        return NovaEyeVisualState.Idle;
    }

    private void ApplyNovaEyesState()
    {
        var eyeState = ResolveCurrentEyeState();
        bool reducedMotion = _reducedMotionOverride ?? !SystemParameters.ClientAreaAnimation;
        foreach (var eye in new[] { CollapsedNovaEyes, ExpandedNovaEyes, TuckNovaEyes })
        {
            if (eye is null) continue;
            eye.ReducedMotion = reducedMotion;
            eye.EyeState = eyeState;
        }
    }

    private void PublishHostState()
    {
        if (_hostState is null || _isClosing) return;
        var provider = _settingsService.Current.AiProvider;
        _hostState.PublishState(new DesktopHostStateSnapshot(
            ConversationId: _hostState.ActiveConversationId,
            InteractionState: _interactionState,
            EyeState: ResolveCurrentEyeState(),
            StatusSubtitle: _lastStatusSubtitle,
            AssistantName: _commandParser.AssistantName,
            ActiveProvider: provider,
            ActiveModel: _settingsService.Current.AiModel,
            HasApiKey: _hostState.CredentialResolver.HasApiKey(provider),
            IsAiBusy: _isAiBusy,
            VoiceActive: _liveVoice.IsActive,
            VoiceConnected: _liveVoice.IsConnected,
            LiveAudioLevel: _liveAudioLevel,
            LiveUserTranscript: _liveInputTranscript.ToString().Trim(),
            LiveAssistantTranscript: _liveOutputTranscript.ToString().Trim(),
            LastReply: AssistantReplyText?.Text ?? string.Empty,
            PrivacyMode: _contextIntelligence?.CurrentPrivacyMode ?? PrivacyOperatingMode.Private,
            AdaptiveModeTitle: _coreOrchestrator?.CurrentRecommendation.Label ?? "Productivity",
            AdaptiveModeReason: _coreOrchestrator?.CurrentRecommendation.AdaptationReason ?? string.Empty,
            UpdateSnapshot: _updateService.Current,
            ReducedMotion: _reducedMotionOverride ?? !SystemParameters.ClientAreaAnimation));
    }

    private void InitializeTrayIcon()
    {
        try
        {
            _trayIcon = new TrayIconService();
            _trayIcon.ToggleNotchRequested += () => Dispatcher.BeginInvoke(() =>
            {
                if (!IsVisible) Show();
                Activate();
                SetExpanded(!_isExpanded);
            });
            _trayIcon.OpenTabRequested += tab => Dispatcher.BeginInvoke(() => OpenOrShowWorkspace(tab));
            _trayIcon.ToggleKeepAwakeRequested += () => Dispatcher.BeginInvoke(() => SetKeepAwake(!_keepAwakeActive));
            _trayIcon.LockPcRequested += () => Dispatcher.BeginInvoke(() =>
            {
                StopKeepAwakePatrol();
                NativeInterop.LockWorkstation();
            });
            _trayIcon.ExitRequested += () => Dispatcher.BeginInvoke(() => Application.Current.Shutdown());
        }
        catch (Exception ex)
        {
            AuditLogger.Instance.Log("system", "tray_init_skipped", "warning", ex.Message);
        }
    }

    private async Task ToggleLiveVoiceFromAnySurfaceAsync()
    {
        if (_isClosing) return;
        if (_liveVoice.IsActive)
        {
            _liveVoice.Stop();
            return;
        }
        await _liveVoice.StartLiveAsync();
    }

    private void SetUnifiedModuleEnabled(string modId, bool enable)
    {
        var (ok, message) = enable
            ? _moduleRegistry.EnableModule(modId)
            : _moduleRegistry.DisableModule(modId);
        _settingsService.Current.EnabledModules = _moduleRegistry.ExportEnabledStates();
        _settingsService.Save();
        RenderProModulesUi();
        _notificationService.Enqueue(ok ? "NOVA Modules" : "Module Blocked", message, "Modules", durationMs: 3200);
        PublishHostState();
    }

    private void UpdateMicButtonVisual(ProInteractionState state)
    {
        if (VoiceListenButton is not null)
        {
            VoiceListenButton.Content = state switch
            {
                ProInteractionState.Connecting => "Cancel",
                ProInteractionState.Listening => "Stop",
                ProInteractionState.Thinking => "Stop",
                ProInteractionState.Speaking => "Stop",
                ProInteractionState.Error => "Retry",
                _ => "Mic",
            };
            VoiceListenButton.ToolTip = state switch
            {
                ProInteractionState.Connecting => "Cancel Gemini Live connection",
                ProInteractionState.Listening => "Stop NOVA Live Voice session",
                ProInteractionState.Thinking => "Stop NOVA Live Voice session",
                ProInteractionState.Speaking => "Stop NOVA Live Voice session",
                ProInteractionState.Error => "Retry NOVA Live Voice",
                _ => "Start NOVA Gemini Live Voice (hands-free)",
            };
        }
        if (CollapsedMicBtn is not null)
        {
            bool active = state is ProInteractionState.Connecting or ProInteractionState.Listening or ProInteractionState.Thinking or ProInteractionState.Speaking;
            CollapsedMicBtn.Foreground = active
                ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                : (state == ProInteractionState.Error
                    ? new SolidColorBrush(Color.FromRgb(251, 113, 133))
                    : (Brush)FindResource("PrimaryTextBrush"));
            CollapsedMicBtn.ToolTip = active ? "Stop NOVA Live Voice" : "Start NOVA Live Voice";
        }
    }

    private void CancelActiveAiRequest()
    {
        if (_aiRequestCts is not null)
        {
            try { _aiRequestCts.Cancel(); } catch { }
            try { _aiRequestCts.Dispose(); } catch { }
            _aiRequestCts = null;
        }
        if (CancelAiButton is not null) CancelAiButton.Visibility = Visibility.Collapsed;
        if (SubmitCommandBtn is not null) SubmitCommandBtn.IsEnabled = true;
        if (_interactionState == ProInteractionState.Thinking)
        {
            SetProInteractionState(ProInteractionState.Idle);
        }
    }

    private void CancelAiRequest_Click(object sender, RoutedEventArgs e)
    {
        CancelActiveAiRequest();
        AssistantReplyText.Text = "AI request cancelled.";
        SetProInteractionState(ProInteractionState.Idle, "Cancelled · Ready");
    }

    private void SyncProAdaptiveWorkspace(string? activeAppName = null, string? activeWindowTitle = null)
    {
        if (_coreOrchestrator is null || _settingsService is null) return;
        var cfg = _settingsService.Current;
        bool hasActiveTask = _autonomyEngine?.CurrentTask is { } cur &&
                             !NovaPermissionPolicy.IsTerminalStatus(cur.Status) &&
                             cur.Status != AutonomyTaskStatus.Paused;
        var snap = _telemetryService.Capture();
        bool mediaPlaying = string.Equals(MediaPlayPauseBtn?.Content?.ToString(), "Pause", StringComparison.Ordinal);

        _coreOrchestrator.ConfigureAdaptation(cfg.AutoAdaptiveMode, cfg.ManualAdaptiveMode);
        var rec = _coreOrchestrator.SyncContext(
            _contextIntelligence.CurrentPrivacyMode,
            activeAppName,
            activeWindowTitle,
            unreadMessageCount: 0,
            hasActiveTask: hasActiveTask,
            isFocusOrBreakActive: _focusRunning,
            onBatteryPower: snap.HasBattery && !snap.IsCharging,
            contextCollectionAuthorized: cfg.ScreenUnderstandingAuthorized || _contextIntelligence.CurrentPrivacyMode != PrivacyOperatingMode.Private,
            isMediaPlaying: mediaPlaying,
            mediaTitle: MediaTrackText?.Text);

        if (ProAdaptiveToggleBtn is not null)
        {
            ProAdaptiveToggleBtn.Content = $"Mode · {rec.Label}";
        }
        if (ProAdaptiveModeLabel is not null)
        {
            ProAdaptiveModeLabel.Text = rec.IsManualOverride
                ? $"Adaptive Workspace · {rec.Label} (Pinned)"
                : $"Adaptive Workspace · {rec.Label}";
        }
        if (ProAdaptiveReasonText is not null)
        {
            ProAdaptiveReasonText.Text = $"{rec.AdaptationReason} · Continuous Screen Polling: OFF";
        }
        if (ProAdaptiveAutoBtn is not null)
        {
            ProAdaptiveAutoBtn.Content = cfg.AutoAdaptiveMode ? "Auto-Adapt: ON" : "Auto-Adapt: OFF";
        }

        var modeButtons = new (Button? Btn, AdaptiveWorkspaceMode Mode)[]
        {
            (ProModeCodingBtn, AdaptiveWorkspaceMode.Coding),
            (ProModeCommBtn, AdaptiveWorkspaceMode.Communication),
            (ProModeStudyBtn, AdaptiveWorkspaceMode.Study),
            (ProModeProdBtn, AdaptiveWorkspaceMode.Productivity),
            (ProModeMediaBtn, AdaptiveWorkspaceMode.Media),
            (ProModeFocusBtn, AdaptiveWorkspaceMode.Focus),
            (ProModePrivateBtn, AdaptiveWorkspaceMode.PrivacyLockdown),
        };
        foreach (var (btn, m) in modeButtons)
        {
            if (btn is not null)
            {
                bool active = rec.Mode == m;
                btn.Background = new SolidColorBrush(active ? Color.FromArgb(64, 56, 189, 248) : Color.FromArgb(20, 255, 255, 255));
                btn.BorderBrush = new SolidColorBrush(active ? Color.FromArgb(148, 103, 232, 249) : Color.FromArgb(32, 255, 255, 255));
            }
        }

        if (_interactionState == ProInteractionState.Idle && CollapsedStatusText is not null)
        {
            CollapsedStatusText.Text = _commandParser.AssistantName;
        }
    }

    private void StopSapiSpeech()
    {
        if (_sapiVoice is null || _sapiVoiceType is null) return;
        try
        {
            _sapiVoiceType.InvokeMember(
                "Speak",
                BindingFlags.InvokeMethod,
                null,
                _sapiVoice,
                new object[] { string.Empty, SapiSpeakAsyncPurge });
        }
        catch { }
    }

    private void SpeakReply(string reply)
    {
        // Never overlap SAPI TTS with an active Gemini Live native-audio voice session
        if (_liveVoice.IsActive || _ttsMuted || string.IsNullOrWhiteSpace(reply) || _sapiVoice is null || _sapiVoiceType is null) return;
        try
        {
            SetProInteractionState(ProInteractionState.Speaking, "Speaking · SAPI TTS");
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

    private void WireLiveVoiceEvents()
    {
        _liveVoice.VoiceStateChanged += (state, detail) =>
        {
            if (_isClosing) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosing) return;
                _isListening = state is NovaVoiceState.Connecting or NovaVoiceState.Listening or NovaVoiceState.Thinking or NovaVoiceState.Speaking;
                var mapped = state switch
                {
                    NovaVoiceState.Connecting => ProInteractionState.Connecting,
                    NovaVoiceState.Listening => ProInteractionState.Listening,
                    NovaVoiceState.Thinking => ProInteractionState.Thinking,
                    NovaVoiceState.Speaking => ProInteractionState.Speaking,
                    NovaVoiceState.Error => ProInteractionState.Error,
                    NovaVoiceState.Disconnected => ProInteractionState.Disconnected,
                    _ => ProInteractionState.Idle,
                };
                SetProInteractionState(mapped, detail);
                if (state == NovaVoiceState.Listening)
                {
                    ApplyAuroraTheme(Color.FromRgb(20, 184, 166), Color.FromRgb(56, 189, 248));
                }
                else if (state == NovaVoiceState.Error)
                {
                    ApplyAuroraTheme(Color.FromRgb(244, 63, 94), Color.FromRgb(249, 115, 22));
                }
                else if (state is NovaVoiceState.Disconnected or NovaVoiceState.Idle)
                {
                    ApplyAuroraTheme(AuroraThemes[_auroraIndex].Primary, AuroraThemes[_auroraIndex].Secondary);
                }
            });
        };

        _liveVoice.AudioLevelChanged += level =>
        {
            if (_isClosing) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosing) return;
                bool changed = Math.Abs(level - _liveAudioLevel) >= 0.06 || (level == 0 && _liveAudioLevel != 0);
                _liveAudioLevel = level;
                if (changed && _workspaceWindow?.IsVisible == true) PublishHostState();
            });
        };

        _liveVoice.InputTranscriptDelta += delta =>
        {
            if (_isClosing || string.IsNullOrEmpty(delta)) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosing) return;
                _liveInputTranscript.Append(delta);
                RenderLiveVoiceTranscript();
            });
        };

        _liveVoice.OutputTranscriptDelta += delta =>
        {
            if (_isClosing || string.IsNullOrEmpty(delta)) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosing) return;
                _liveOutputTranscript.Append(delta);
                RenderLiveVoiceTranscript();
            });
        };

        _liveVoice.TurnCompleted += () =>
        {
            if (_isClosing) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosing) return;
                RenderLiveVoiceTranscript();
                // Clear transcript buffers cleanly for the next natural hands-free turn
                _liveInputTranscript.Clear();
                _liveOutputTranscript.Clear();
            });
        };

        _liveVoice.ErrorOccurred += msg =>
        {
            if (_isClosing) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosing) return;
                AssistantReplyText.Text = msg;
                _notificationService.Enqueue("NOVA Voice", msg, "Voice", durationMs: 5200);
            });
        };
    }

    private void RenderLiveVoiceTranscript()
    {
        var you = _liveInputTranscript.ToString().Trim();
        var nova = _liveOutputTranscript.ToString().Trim();
        if (string.IsNullOrEmpty(you) && string.IsNullOrEmpty(nova)) return;

        var lines = new System.Collections.Generic.List<string>(2);
        if (!string.IsNullOrEmpty(you)) lines.Add($"You: {you}");
        if (!string.IsNullOrEmpty(nova)) lines.Add($"{_commandParser.AssistantName}: {nova}");
        AssistantReplyText.Text = string.Join("\n\n", lines);
        PublishHostState();
    }

    private async Task ExecuteUserPromptAsync(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return;

        // If Gemini Live Voice is active, send typed prompt directly into the live session to avoid duplicate SAPI/REST replies
        if (_liveVoice.IsConnected)
        {
            _liveInputTranscript.Clear();
            _liveOutputTranscript.Clear();
            _liveInputTranscript.Append(prompt.Trim());
            RenderLiveVoiceTranscript();
            await _liveVoice.SendTextMessageAsync(prompt);
            return;
        }

        CancelActiveAiRequest();
        SetProInteractionState(ProInteractionState.Thinking, "Thinking · Parsing intent...");

        if (NovaAutonomyEngine.CanPlanWorkflow(prompt))
        {
            _hostState.RecordConversationTurn("user", prompt);
            var taskResult = await _autonomyEngine.RunWorkflowAsync(prompt);
            AssistantReplyText.Text = taskResult.FinalReport;
            _hostState.RecordConversationTurn("assistant", taskResult.FinalReport, "Autonomy", "verified");
            SetProInteractionState(ProInteractionState.Idle, $"Autonomy · {NovaPermissionPolicy.FormatStatusBadge(taskResult.Status)}");
            SpeakReply(taskResult.FinalReport);
            return;
        }

        var result = await _commandParser.ExecuteAsync(prompt);

        // Route general conversational questions through shared UnifiedConversationEngine
        // (Gemini, OpenAI, Anthropic, Ollama) with seamless fallback to AiBrainService for tool calls & other providers.
        if (result.Succeeded &&
            result.Reply.StartsWith("Try 'Open Chrome'", StringComparison.Ordinal) &&
            (_aiBrain.IsConfigured || _hostState.SupportsUnifiedRouter(_settingsService.Current.AiProvider)))
        {
            var cts = new CancellationTokenSource();
            _aiRequestCts = cts;
            _isAiBusy = true;
            CancelAiButton.Visibility = Visibility.Visible;
            SubmitCommandBtn.IsEnabled = false;
            var activeProvider = _settingsService.Current.AiProvider;
            var activeModel = _settingsService.Current.AiModel;
            SetProInteractionState(ProInteractionState.Thinking, $"Thinking · {activeProvider}...");

            try
            {
                string aiReply;
                bool ok;
                string badge;

                if (_hostState.SupportsUnifiedRouter(activeProvider) && _hostState.CredentialResolver.HasApiKey(activeProvider))
                {
                    var unifiedResp = await _hostState.SendViaUnifiedEngineAsync(prompt, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    if (unifiedResp.Succeeded && unifiedResp.ToolCalls.Count == 0)
                    {
                        ok = true;
                        aiReply = unifiedResp.Content;
                        badge = $"{unifiedResp.ProviderId} · {unifiedResp.LatencyMs} ms";
                        _userProfileService.RecordTurn("user", prompt);
                        _userProfileService.RecordTurn("assistant", aiReply);
                    }
                    else
                    {
                        var (fallbackOk, fallbackReply, _) = await _aiBrain.AskAsync(prompt, ExecuteAiToolAsync, cts.Token);
                        if (cts.IsCancellationRequested) return;
                        ok = fallbackOk;
                        aiReply = fallbackReply;
                        badge = ok ? $"{_aiBrain.ProviderBadge} · {_aiBrain.LastLatencyMs} ms" : "AI provider error";
                        _hostState.RecordConversationTurn("user", prompt);
                        _hostState.RecordConversationTurn("assistant", aiReply, activeProvider, activeModel);
                    }
                }
                else
                {
                    var (legacyOk, legacyReply, _) = await _aiBrain.AskAsync(prompt, ExecuteAiToolAsync, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    ok = legacyOk;
                    aiReply = legacyReply;
                    badge = ok ? $"{_aiBrain.ProviderBadge} · {_aiBrain.LastLatencyMs} ms" : "AI provider error";
                    _hostState.RecordConversationTurn("user", prompt);
                    _hostState.RecordConversationTurn("assistant", aiReply, activeProvider, activeModel);
                }

                AssistantReplyText.Text = aiReply;
                SetProInteractionState(ok ? ProInteractionState.Speaking : ProInteractionState.Idle, badge);
                SpeakReply(aiReply);
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                _isAiBusy = false;
                if (ReferenceEquals(_aiRequestCts, cts))
                {
                    _aiRequestCts = null;
                    CancelAiButton.Visibility = Visibility.Collapsed;
                    SubmitCommandBtn.IsEnabled = true;
                }
                cts.Dispose();
                if (_interactionState == ProInteractionState.Thinking)
                {
                    SetProInteractionState(ProInteractionState.Idle);
                }
                else
                {
                    PublishHostState();
                }
            }
        }

        _hostState.RecordConversationTurn("user", prompt);
        _hostState.RecordConversationTurn("assistant", result.Reply, "Local", "command");
        AssistantNameText.Text = _commandParser.AssistantName;
        AssistantReplyText.Text = result.Reply;
        SetProInteractionState(ProInteractionState.Idle, result.Succeeded ? "Idle · Ready" : "Action blocked by policy");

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
        if (ProAiProviderCombo?.IsDropDownOpen == true ||
            ProAiModelCombo?.IsDropDownOpen == true ||
            ProUpdateChannelCombo?.IsDropDownOpen == true)
        {
            return;
        }
        if (!CommandInputBox.IsKeyboardFocused && !_isListening)
        {
            SetExpanded(false);
        }
    }

    private void CollapsedPill_Click(object sender, MouseButtonEventArgs e) => SetExpanded(true);
    private void CollapsedOrb_Click(object sender, MouseButtonEventArgs e) => SetExpanded(true);
    private void ExpandNotch_Click(object sender, RoutedEventArgs e) => SetExpanded(true);
    private void CollapseNotch_Click(object sender, RoutedEventArgs e) => SetExpanded(false);
    private void DismissNotification_Click(object sender, RoutedEventArgs e) => _notificationService.DismissCurrent();

    private void ReplyNotification_Click(object sender, RoutedEventArgs e)
    {
        var target = string.IsNullOrWhiteSpace(_activeNotificationTitle) ? "notification" : _activeNotificationTitle;
        _notificationService.DismissCurrent();
        SetExpanded(true);
        CommandInputBox.Text = $"Reply to {target}: ";
        CommandInputBox.CaretIndex = CommandInputBox.Text.Length;
        CommandInputBox.Focus();
    }

    private void UpdateLiveTypoChip(string text)
    {
        if (LiveTypoFixChip is null || LiveTypoFixText is null || _writingAssistant is null) return;
        if (string.IsNullOrWhiteSpace(text) || text.Length < 4)
        {
            _pendingTypoFix = null;
            LiveTypoFixChip.Visibility = Visibility.Collapsed;
            return;
        }
        var suggestion = _writingAssistant.DetectInlineTypos(text);
        if (!suggestion.HasTypos || string.Equals(suggestion.FixedText, text, StringComparison.Ordinal))
        {
            _pendingTypoFix = null;
            if (LiveTypoFixChip.Visibility == Visibility.Visible)
            {
                LiveTypoFixChip.Visibility = Visibility.Collapsed;
                if (_isExpanded) ApplyWindowBoundsAtomic();
            }
            return;
        }
        _pendingTypoFix = suggestion.FixedText;
        var first = suggestion.Changes[0];
        LiveTypoFixText.Text = $"Fix: \"{first.Original}\" → \"{first.Fixed}\"";
        if (LiveTypoFixChip.Visibility != Visibility.Visible)
        {
            LiveTypoFixChip.Visibility = Visibility.Visible;
            if (_isExpanded) ApplyWindowBoundsAtomic();
        }
    }

    private void ApplyLiveTypoFix_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_pendingTypoFix)) return;
        CommandInputBox.Text = _pendingTypoFix;
        CommandInputBox.CaretIndex = CommandInputBox.Text.Length;
        CommandInputBox.Focus();
        _pendingTypoFix = null;
        LiveTypoFixChip.Visibility = Visibility.Collapsed;
        if (_isExpanded) ApplyWindowBoundsAtomic();
    }

    private void GlassDrawerToggle_Click(object sender, RoutedEventArgs e)
    {
        if (GlassFinishDrawer is null) return;
        bool open = GlassFinishDrawer.Visibility != Visibility.Visible;
        CloseSubDrawers();
        GlassFinishDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ApplyWindowBoundsAtomic();
    }

    private void OpenWorkspace_Click(object sender, RoutedEventArgs e) => OpenOrShowWorkspace("home");

    private void OpenOrShowWorkspace(string? tab = "home")
    {
        if (_workspaceWindow is null)
        {
            _workspaceWindow = new UnifiedWorkspaceWindow(_hostState);
        }
        _workspaceWindow.ShowAndRefresh(tab);
        PublishHostState();
    }

    private void CloseSubDrawers()
    {
        if (GlassFinishDrawer is not null) GlassFinishDrawer.Visibility = Visibility.Collapsed;
        if (AiProviderPanel is not null) AiProviderPanel.Visibility = Visibility.Collapsed;
        if (ProUpdateCenterPanel is not null) ProUpdateCenterPanel.Visibility = Visibility.Collapsed;
        if (ProAdaptivePanel is not null) ProAdaptivePanel.Visibility = Visibility.Collapsed;
        if (ProModulesPanel is not null) ProModulesPanel.Visibility = Visibility.Collapsed;
    }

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

    private async void VoiceListen_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing) return;

        // Clicking Mic while connecting or live cleanly stops/cancels NOVA's own voice session
        if (_liveVoice.IsActive)
        {
            _liveVoice.Stop();
            _isListening = false;
            SetProInteractionState(ProInteractionState.Disconnected, "Voice stopped · Ready");
            return;
        }

        if (!_isExpanded) SetExpanded(true);
        StopSapiSpeech();
        CancelActiveAiRequest();

        bool voiceModEnabled = _moduleRegistry.IsModuleEnabled("voice");
        var geminiKey = _settingsService.GetApiKeyForProvider("Gemini");
        var check = NovaVoiceDiagnostics.CheckLaunchEligibility(
            _settingsService.Current.AiProvider,
            geminiKey,
            liveVoiceEnabled: voiceModEnabled);

        if (!check.CanStartImmediately)
        {
            if (check.Status == NovaVoiceLaunchEligibility.NonGeminiWithSavedKey)
            {
                var useSavedGemini = MessageBox.Show(
                    $"{check.Message}\n\n" +
                    "Click Yes to start hands-free NOVA Live Voice using your saved encrypted Gemini key, " +
                    "or No to keep using your current provider with typed commands and SAPI TTS.",
                    "NOVA Live Voice",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information,
                    MessageBoxResult.Yes);
                if (useSavedGemini != MessageBoxResult.Yes)
                {
                    AssistantReplyText.Text = $"{check.Message}\n{check.SuggestedFallback}";
                    SetProInteractionState(ProInteractionState.Idle, "Typed chat + SAPI TTS ready");
                    CommandInputBox.Focus();
                    return;
                }
            }
            else
            {
                AssistantReplyText.Text = $"{check.Message}\n{check.SuggestedFallback}";
                SetProInteractionState(ProInteractionState.Error, check.Message);
                _notificationService.Enqueue("NOVA Voice", check.Message, "Voice", durationMs: 4800);
                return;
            }
        }

        _liveInputTranscript.Clear();
        _liveOutputTranscript.Clear();
        AssistantReplyText.Text = "Connecting to NOVA Gemini Live Voice (16 kHz mic → 24 kHz natural voice)...";
        SetProInteractionState(ProInteractionState.Connecting, "Connecting to Gemini Live Voice...");

        var started = await _liveVoice.StartLiveAsync();
        if (!started && !_isClosing)
        {
            _isListening = false;
            // Error state and diagnostic message are already surfaced via ErrorOccurred / VoiceStateChanged
            if (_interactionState == ProInteractionState.Connecting)
            {
                SetProInteractionState(ProInteractionState.Idle, "Disconnected · Ready");
            }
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
        SyncProAdaptiveWorkspace();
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
        if (_ttsMuted && _interactionState == ProInteractionState.Speaking)
        {
            SetProInteractionState(ProInteractionState.Idle);
        }
    }

    private void LockPc_Click(object sender, RoutedEventArgs e)
    {
        CancelActiveAiRequest();
        StopKeepAwakePatrol();
        AuditLogger.Instance.Log("security", "lock_workstation", "allowed", "Manual LockWorkStation()");
        NativeInterop.LockWorkstation();
    }

    private bool _inspectingAutonomy;

    private static string FormatProApprovalStatus(AutonomyPlanStep step, AutonomyTaskRecord task)
    {
        if (step.Permission != PermissionLevel.Level3Consequential) return "Auto (L1/L2)";
        if (task.PendingApproval?.StepId == step.StepId && task.Status == AutonomyTaskStatus.AwaitingApproval)
            return "Awaiting L3 approval";
        if (!string.IsNullOrEmpty(step.ApprovedHash) && step.ApprovalPlanRevision == task.PlanRevision)
            return $"Approved (rev {step.ApprovalPlanRevision})";
        if (step.State == AutonomyStepState.Paused || task.Status == AutonomyTaskStatus.Paused)
            return "Cleared on pause — re-approval required";
        return "Confirmation gate";
    }

    private void RenderAutonomyInspectTimeline(AutonomyTaskRecord task)
    {
        AutonomyInspectPanel.Children.Clear();
        foreach (var step in task.Steps)
        {
            var result = task.StepResults.FindLast(r => string.Equals(r.StepId, step.StepId, StringComparison.OrdinalIgnoreCase));
            var verifyStatus = result?.VerificationStatus ?? step.VerificationStatus;
            var verifySource = result?.VerificationSource ?? step.VerificationSource ?? "unverified";
            var claimsExcluded = result?.ModelClaimsExcluded ?? step.ModelClaimsExcluded;
            var sourceLabel = verifySource switch
            {
                "runtime_verifier" => claimsExcluded ? "Runtime verifier (AI claims excluded)" : "Runtime verifier",
                "not_required" => claimsExcluded ? "Policy check (AI claims excluded)" : "Not required",
                _ => "Awaiting runtime verifier (AI claims excluded)",
            };
            var actualResult = !string.IsNullOrWhiteSpace(step.ErrorMessage)
                ? step.ErrorMessage
                : !string.IsNullOrWhiteSpace(result?.ActualOutput)
                    ? result!.ActualOutput
                    : !string.IsNullOrWhiteSpace(step.ResultOutput)
                        ? step.ResultOutput
                        : step.PreviewSummary;
            var recCount = Math.Max(step.RecoveryAttempts.Count, result?.RecoveryAttempts.Count ?? 0);

            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 6),
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = $"{step.Index}. {step.Title} · L{(int)step.Permission} · {FormatProApprovalStatus(step, task)} · {step.State}",
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            stack.Children.Add(new TextBlock
            {
                Text = $"Result: {actualResult} | Verify: {verifyStatus?.ToString() ?? "Pending"} via {sourceLabel} | Attempts: {step.Attempts}, Recoveries: {recCount}",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
            });
            card.Child = stack;
            AutonomyInspectPanel.Children.Add(card);
        }
    }

    private void UpdateAutonomyBanner(AutonomyTaskRecord task)
    {
        AutonomyTaskBanner.Visibility = Visibility.Visible;
        var badge = NovaPermissionPolicy.FormatStatusBadge(task.Status);
        int done = task.Steps.FindAll(s => s.State == AutonomyStepState.Completed).Count;
        int verified = task.Steps.FindAll(s => s.VerificationStatus == AutonomyVerificationStatus.Verified).Count;
        AutonomyProgressBar.Value = task.Steps.Count == 0
            ? (task.Status == AutonomyTaskStatus.Completed ? 100 : 0)
            : Math.Clamp(done * 100.0 / task.Steps.Count, 0, 100);
        var originalGoal = string.IsNullOrWhiteSpace(task.UserRequest) ? task.Goal : task.UserRequest;
        AutonomyStatusText.Text = $"{badge} · {originalGoal} ({verified}/{task.Steps.Count} verified)";
        AutonomyObjectiveText.Text = string.IsNullOrWhiteSpace(task.InterpretedIntent?.Objective)
            ? $"Plan rev {task.PlanRevision} · Step {Math.Clamp(task.CurrentStepIndex, 0, task.Steps.Count)}/{task.Steps.Count}"
            : $"Objective: {task.InterpretedIntent.Objective} · rev {task.PlanRevision}";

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
            var activeStep = task.Steps.Find(s => s.State is AutonomyStepState.Running or AutonomyStepState.Verifying or AutonomyStepState.Recovering or AutonomyStepState.Paused);
            AutonomyStepSummaryText.Text = activeStep is not null
                ? $"Step {activeStep.Index}/{task.Steps.Count} ({activeStep.State}): {activeStep.Title}"
                : task.FinalReport;
        }

        bool isTerminal = NovaPermissionPolicy.IsTerminalStatus(task.Status);
        bool isPaused = task.Status == AutonomyTaskStatus.Paused;
        AutonomyPauseBtn.Visibility = (!isTerminal && !isPaused) ? Visibility.Visible : Visibility.Collapsed;
        AutonomyResumeBtn.Visibility = ((isPaused || isTerminal) && task.Resumable) ? Visibility.Visible : Visibility.Collapsed;
        AutonomyInspectBtn.Content = _inspectingAutonomy ? "Compact" : "Inspect";
        AutonomyInspectScroll.Visibility = _inspectingAutonomy ? Visibility.Visible : Visibility.Collapsed;
        if (_inspectingAutonomy) RenderAutonomyInspectTimeline(task);

        AutonomyHistoryBtn.Content = _showingAutonomyHistory ? "Hide History" : $"History ({_autonomyEngine.History.Count})";
        AutonomyCancelBtn.Content = (isTerminal && !isPaused) ? "Dismiss" : "Cancel";
        if (_showingAutonomyHistory) RenderAutonomyHistory();
        UpdateSurfaceVisibility();
        ApplyNovaEyesState();
        ApplyWindowBoundsAtomic();
        PublishHostState();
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

            bool recTerminal = NovaPermissionPolicy.IsTerminalStatus(rec.Status);
            if (rec.Resumable && (recTerminal || rec.Status == AutonomyTaskStatus.Paused))
            {
                var rBtn = new Button
                {
                    Content = "Resume",
                    Style = (Style)FindResource("NotchIconButtonStyle"),
                    Padding = new Thickness(10, 4, 10, 4),
                    MinHeight = 30,
                    FontSize = 11.5,
                    Margin = new Thickness(0, 0, 6, 0),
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

            if (recTerminal && rec.Status != AutonomyTaskStatus.Paused)
            {
                var dBtn = new Button
                {
                    Content = "Discard",
                    Style = (Style)FindResource("NotchIconButtonStyle"),
                    Padding = new Thickness(10, 4, 10, 4),
                    MinHeight = 30,
                    FontSize = 11.5,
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
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            AutonomyHistoryListPanel.Children.Add(row);
        }
    }

    private void AutonomyInspectToggle_Click(object sender, RoutedEventArgs e)
    {
        _inspectingAutonomy = !_inspectingAutonomy;
        AutonomyInspectScroll.Visibility = _inspectingAutonomy ? Visibility.Visible : Visibility.Collapsed;
        AutonomyInspectBtn.Content = _inspectingAutonomy ? "Compact" : "Inspect";
        var cur = _autonomyEngine.CurrentTask;
        if (_inspectingAutonomy && cur is not null)
        {
            RenderAutonomyInspectTimeline(cur);
        }
        AnimateWindowBounds();
    }

    private void AutonomyPause_Click(object sender, RoutedEventArgs e)
    {
        _autonomyEngine.PauseActiveTask();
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
        if (isTerminal && cur?.Status != AutonomyTaskStatus.Paused)
        {
            AutonomyTaskBanner.Visibility = Visibility.Collapsed;
            ApplyNovaEyesState();
            EvaluateMaximizedOrbTuck();
            UpdateSurfaceVisibility();
            ApplyWindowBoundsAtomic();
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
            if (HeaderProviderBadgeText is not null)
            {
                var keyTag = hasKey ? "Ready" : "Key needed";
                HeaderProviderBadgeText.Text = $"{provider} · {currentModel} · {keyTag}";
            }
        }
        finally
        {
            _syncingProAiUi = false;
        }
    }

    private void ProAdaptiveToggle_Click(object sender, RoutedEventArgs e)
    {
        bool open = ProAdaptivePanel.Visibility != Visibility.Visible;
        CloseSubDrawers();
        ProAdaptivePanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) SyncProAdaptiveWorkspace();
        ApplyWindowBoundsAtomic();
    }

    private void ProAdaptiveAutoToggle_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.AutoAdaptiveMode = !_settingsService.Current.AutoAdaptiveMode;
        if (_settingsService.Current.AutoAdaptiveMode)
        {
            _settingsService.Current.ManualAdaptiveMode = null;
        }
        else if (string.IsNullOrWhiteSpace(_settingsService.Current.ManualAdaptiveMode))
        {
            _settingsService.Current.ManualAdaptiveMode = (_coreOrchestrator?.CurrentRecommendation.Mode ?? AdaptiveWorkspaceMode.Productivity) switch
            {
                AdaptiveWorkspaceMode.Coding => "coding",
                AdaptiveWorkspaceMode.Communication => "communication",
                AdaptiveWorkspaceMode.Study => "study",
                AdaptiveWorkspaceMode.Media => "media",
                AdaptiveWorkspaceMode.Focus => "focus",
                AdaptiveWorkspaceMode.PrivacyLockdown => "privacy_lockdown",
                _ => "productivity",
            };
        }
        _settingsService.Save();
        SyncProAdaptiveWorkspace();
    }

    private void ProAdaptiveModeSelect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string modeTag) return;
        _settingsService.Current.ManualAdaptiveMode = modeTag;
        if (string.Equals(modeTag, "privacy_lockdown", StringComparison.OrdinalIgnoreCase))
        {
            CancelActiveAiRequest();
        }
        _settingsService.Save();
        SyncProAdaptiveWorkspace();
    }

    private void AiProviderToggle_Click(object sender, RoutedEventArgs e)
    {
        bool open = AiProviderPanel.Visibility != Visibility.Visible;
        CloseSubDrawers();
        AiProviderPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) SyncProAiProviderUi();
        ApplyWindowBoundsAtomic();
    }

    private void ProUpdatesToggle_Click(object sender, RoutedEventArgs e)
    {
        bool open = ProUpdateCenterPanel.Visibility != Visibility.Visible;
        CloseSubDrawers();
        ProUpdateCenterPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) RenderProUpdateCenterUi(_updateService.Current);
        ApplyWindowBoundsAtomic();
    }

    private void SynchronizeSettingsState(NotchSettings updated)
    {
        if (updated is null) return;
        _settings = updated;
        _autoAurora = updated.AutoAurora;
        _auroraIndex = Math.Clamp(updated.ThemeIndex, 0, AuroraThemes.Length - 1);
        _ttsMuted = updated.TtsMuted;
        _notificationService.SetEnabled(updated.NotificationsEnabled);
        _commandParser.SetAssistantName(updated.AssistantName);
        _coreOrchestrator.ConfigureAdaptation(updated.AutoAdaptiveMode, updated.ManualAdaptiveMode);
        if (AssistantNameText is not null) AssistantNameText.Text = _commandParser.AssistantName;
        if (AutoAuroraButton is not null) AutoAuroraButton.Content = _autoAurora ? "Auto" : "Manual";
        if (MuteTtsButton is not null) MuteTtsButton.Content = _ttsMuted ? "Voice: Muted" : "Voice: On";
        if (_hwnd != IntPtr.Zero)
        {
            if (updated.AutoGlassFinish)
            {
                SyncGlassFinishToWindowsAppearance(notifyOnChange: false, forceApply: true);
            }
            else
            {
                ApplyGlassFinish(updated.GlassFinish, persist: false);
            }
            ApplyAuroraTheme(AuroraThemes[_auroraIndex].Primary, AuroraThemes[_auroraIndex].Secondary);
        }
        SyncProAiProviderUi();
        SyncProAdaptiveWorkspace();
        SetProInteractionState(_interactionState);
        EvaluateMaximizedOrbTuck();
        UpdateSurfaceVisibility();
        if (_hwnd != IntPtr.Zero) ApplyWindowBoundsAtomic();
    }

    private void InitializeUnifiedModules()
    {
        _moduleRegistry.PermissionChecked += (moduleId, permission, allowed, reason) =>
        {
            if (!allowed)
            {
                AuditLogger.Instance.LogSecurityDecision(
                    "module_permission_check",
                    "denied",
                    $"module={moduleId}, permission={permission}, reason={reason}");
            }
        };

        var saved = _settingsService.Current.EnabledModules;
        var savedPerms = _settingsService.Current.GrantedPermissions;
        var defaultCatalog = Nova.Core.Modules.NovaModuleRegistry.CreateDefaultCatalog();

        if (savedPerms is { Count: > 0 })
        {
            _moduleRegistry.ApplyGrantedPermissions(savedPerms);
        }
        else
        {
            // Explicit fail-closed baseline grants for enabled core & standard utility modules only
            foreach (var desc in defaultCatalog)
            {
                bool willEnable = desc.IsCore || (saved.TryGetValue(desc.Id, out var flag) ? flag : desc.DefaultEnabled);
                if (!willEnable) continue;
                foreach (var perm in desc.RequiredPermissions)
                {
                    _moduleRegistry.GrantPermission(perm);
                }
            }
            _settingsService.Current.GrantedPermissions = _moduleRegistry.ExportGrantedPermissions().ToList();
            _settingsService.Save();
        }

        // Core modules always keep their declared core permissions
        foreach (var desc in defaultCatalog.Where(d => d.IsCore))
        {
            foreach (var perm in desc.RequiredPermissions)
            {
                _moduleRegistry.GrantPermission(perm);
            }
        }

        foreach (var desc in defaultCatalog)
        {
            Action? onStart = desc.Id switch
            {
                "weather" => () => { _weatherService.IsEnabled = true; _ = _weatherService.RefreshAsync(force: false); },
                "writing_assistant" => () => _writingAssistant.IsEnabled = true,
                "phone_link" => () => _phoneLinkService.Start(),
                _ => null,
            };
            Action? onStop = desc.Id switch
            {
                "weather" => () => _weatherService.IsEnabled = false,
                "writing_assistant" => () => _writingAssistant.IsEnabled = false,
                "phone_link" => () => _phoneLinkService.Stop(),
                "screen_watcher" => () => _contextIntelligence.StopCapture(),
                "voice" => () => _liveVoice.Stop(),
                _ => null,
            };

            bool? savedFlag = saved.TryGetValue(desc.Id, out var val) ? val : null;
            _moduleRegistry.Register(new Nova.Core.Modules.DelegateNovaModule(desc, onStart, onStop), savedFlag);
        }

        _moduleRegistry.StartEnabledModules();
        RenderProModulesUi();
    }

    private void RenderProModulesUi()
    {
        if (ProModulesWrapPanel is null) return;
        var snaps = _moduleRegistry.GetSnapshots();
        int activeCount = snaps.Count(s => s.State == Nova.Core.Modules.NovaModuleState.Enabled);
        if (ProModulesCountText is not null)
        {
            ProModulesCountText.Text = $"{activeCount}/{snaps.Count} active";
        }
        if (ProMigrationStatusText is not null)
        {
            ProMigrationStatusText.Text = string.IsNullOrWhiteSpace(_settingsService.Current.MigrationSummary)
                ? @"Data dir: %LocalAppData%\NOVA · Single-instance unified host active."
                : _settingsService.Current.MigrationSummary;
        }

        ProModulesWrapPanel.Children.Clear();
        foreach (var mod in snaps)
        {
            var enabled = mod.State == Nova.Core.Modules.NovaModuleState.Enabled;
            var btn = new Button
            {
                Tag = mod.Id,
                Content = mod.IsCore ? $"{mod.Name} · Core" : $"{mod.Name}: {(enabled ? "ON" : "OFF")}",
                ToolTip = $"{mod.Description} (Origin: {mod.OriginEdition})",
                Style = (Style)FindResource("NotchIconButtonStyle"),
                Padding = new Thickness(12, 6, 12, 6),
                MinHeight = 36,
                FontSize = 12,
                Margin = new Thickness(0, 0, 6, 6),
                IsEnabled = !mod.IsCore,
                Opacity = mod.IsCore ? 0.85 : 1.0,
            };
            btn.Click += ProModuleItemToggle_Click;
            ProModulesWrapPanel.Children.Add(btn);
        }
    }

    private void ProModulesToggle_Click(object sender, RoutedEventArgs e)
    {
        bool open = ProModulesPanel.Visibility != Visibility.Visible;
        CloseSubDrawers();
        ProModulesPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) RenderProModulesUi();
        ApplyWindowBoundsAtomic();
    }

    private void ProModuleItemToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string modId) return;
        SetUnifiedModuleEnabled(modId, enable: !_moduleRegistry.IsModuleEnabled(modId));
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
        PublishHostState();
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

        var normalizedTool = (toolName ?? string.Empty).Trim().ToLowerInvariant();
        var argMap = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (args.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in args.EnumerateObject())
            {
                argMap[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => prop.Value.GetRawText(),
                    _ => prop.Value.GetRawText(),
                };
            }
        }

        var classification = Nova.Core.Security.NovaToolActionGate.Classify(normalizedTool, argMap);
        bool permGranted = _moduleRegistry.HasRequiredPermission(classification.RequiredModuleId, classification.RequiredPermission);
        var decision = Nova.Core.Security.NovaToolActionGate.Evaluate(
            normalizedTool,
            argMap,
            modulePermissionGranted: permGranted,
            explicitUserApproved: false);

        if (decision.BypassAttemptDetected || (!decision.Allowed && !decision.RequiresApproval))
        {
            AuditLogger.Instance.LogSecurityDecision(
                $"ai_tool:{normalizedTool}",
                "denied",
                $"{decision.Reason} · {decision.SafeSummary}",
                actor: "ai_model");
            return $"Permission denied: {decision.Reason}";
        }

        if (decision.RequiresApproval)
        {
            bool userApproved = false;
            Dispatcher.Invoke(() =>
            {
                var confirm = MessageBox.Show(
                    $"NOVA AI is requesting a Level-3 protected action:\n\n" +
                    $"Action: {decision.SafeSummary}\n" +
                    $"Reason: {decision.Reason}\n\n" +
                    "Do you want to approve and run this action?",
                    "NOVA Level-3 Security Confirmation",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);
                userApproved = confirm == MessageBoxResult.Yes;
            });

            if (!userApproved)
            {
                AuditLogger.Instance.LogSecurityDecision(
                    $"ai_tool:{normalizedTool}",
                    "denied",
                    $"User declined Level-3 confirmation · {decision.SafeSummary}",
                    actor: "user");
                return $"Action denied by user: '{normalizedTool}' was not executed.";
            }

            decision = Nova.Core.Security.NovaToolActionGate.Evaluate(
                normalizedTool,
                argMap,
                modulePermissionGranted: permGranted,
                explicitUserApproved: true);
            if (!decision.Allowed)
            {
                AuditLogger.Instance.LogSecurityDecision(
                    $"ai_tool:{normalizedTool}",
                    "denied",
                    $"{decision.Reason} · {decision.SafeSummary}",
                    actor: "host_gate");
                return $"Permission denied: {decision.Reason}";
            }

            AuditLogger.Instance.LogSecurityDecision(
                $"ai_tool:{normalizedTool}",
                "approved",
                $"User approved Level-3 action · {decision.SafeSummary}",
                actor: "user");
        }

        string outcome;
        switch (normalizedTool)
        {
            case "open_app":
                outcome = _appManager.OpenApp(GetStr(args, "name")).Message;
                break;
            case "close_app":
                outcome = _appManager.CloseApp(GetStr(args, "name")).Message;
                break;
            case "focus_app":
                var focusTarget = GetStr(args, "name").Trim();
                var match = _appManager.ListRunningApps(40).FirstOrDefault(a =>
                    a.Name.Contains(focusTarget, StringComparison.OrdinalIgnoreCase) ||
                    a.WindowTitle.Contains(focusTarget, StringComparison.OrdinalIgnoreCase));
                outcome = match is not null && _appManager.FocusApp(match.Pid)
                    ? $"Focused {match.Name}."
                    : $"Could not find a running window matching '{focusTarget}'.";
                break;
            case "list_running_apps":
                var apps = _appManager.ListRunningApps(10);
                outcome = apps.Count == 0
                    ? "No visible desktop apps detected."
                    : string.Join(", ", apps.Select(a => $"{a.Name} ({a.MemoryMb} MB)"));
                break;
            case "window_action":
                outcome = _systemControl.WindowAction(GetStr(args, "action"));
                break;
            case "set_volume":
                var volTarget = Math.Clamp(GetInt(args, "percent", 50), 0, 100);
                outcome = _audioBrightness.SetMasterVolume(volTarget)
                    ? $"Volume set to {volTarget}%."
                    : "Failed to set master volume.";
                break;
            case "toggle_mute":
                var muteTarget = GetBool(args, "muted", false);
                outcome = _audioBrightness.SetMute(muteTarget)
                    ? (muteTarget ? "Master audio muted." : "Master audio unmuted.")
                    : "Failed to change mute state.";
                break;
            case "set_brightness":
                var brightTarget = Math.Clamp(GetInt(args, "percent", 75), 5, 100);
                _audioBrightness.SetBrightnessAsync(_hwnd, brightTarget);
                outcome = $"Brightness adjustment to {brightTarget}% requested.";
                break;
            case "media_control":
                var mediaAct = GetStr(args, "action").Trim().ToLowerInvariant();
                if (mediaAct == "next") { await _mediaController.NextAsync(); outcome = "Skipped to next track."; }
                else if (mediaAct == "previous") { await _mediaController.PreviousAsync(); outcome = "Returned to previous track."; }
                else if (mediaAct == "stop") { await _mediaController.StopAsync(); outcome = "Stopped media playback."; }
                else { await _mediaController.PlayPauseAsync(); outcome = "Toggled media playback."; }
                break;
            case "open_settings":
                outcome = _systemControl.OpenWindowsSettings(GetStr(args, "page"));
                break;
            case "power_action":
                outcome = _systemControl.PowerAction(GetStr(args, "action"));
                break;
            case "lock_pc":
                outcome = _systemControl.PowerAction("lock");
                break;
            case "take_screenshot":
                outcome = _systemControl.TakeScreenshot().Message;
                break;
            case "type_text":
                outcome = _systemControl.TypeText(GetStr(args, "text"));
                break;
            case "press_hotkey":
                outcome = _systemControl.PressHotkey(GetStr(args, "combo"));
                break;
            case "mouse_action":
                var mouseAct = GetStr(args, "action").Trim().ToLowerInvariant();
                outcome = mouseAct == "scroll"
                    ? _systemControl.ScrollMouse(GetInt(args, "amount", -120))
                    : $"Mouse action '{mouseAct}' is not supported by SystemControlService (only 'scroll' is implemented).";
                break;
            case "create_folder":
                outcome = _fileManager.CreateFolder(GetStr(args, "name"), GetStr(args, "root", "Desktop")).Message;
                break;
            case "delete_folder":
                outcome = _fileManager.DeleteFolder(GetStr(args, "name"), GetStr(args, "root", "Desktop")).Message;
                break;
            case "write_text_file":
                outcome = _systemControl.WriteTextFile(GetStr(args, "fileName"), GetStr(args, "content"), GetStr(args, "root", "Desktop"));
                break;
            case "read_text_file":
                outcome = _systemControl.ReadTextFile(GetStr(args, "fileName"), GetStr(args, "root", "Desktop"));
                break;
            case "clipboard_action":
                var clipAct = GetStr(args, "action").Trim().ToLowerInvariant();
                outcome = clipAct == "set"
                    ? SystemControlService.SetClipboardText(GetStr(args, "text"))
                    : SystemControlService.GetClipboardText();
                break;
            case "open_url":
                outcome = _systemControl.OpenUrl(GetStr(args, "url"));
                break;
            case "web_search":
                var q = GetStr(args, "query");
                outcome = _systemControl.OpenUrl($"https://www.google.com/search?q={Uri.EscapeDataString(q)}");
                break;
            case "get_system_stats":
                var snap = _telemetryService.Capture();
                outcome = $"CPU {snap.CpuPercent:F0}%, RAM {snap.RamUsedGb:F1}/{snap.RamTotalGb:F1} GB ({snap.RamPercent:F0}%), Battery {snap.BatteryPercent}%.";
                break;
            case "set_focus_timer":
                var mins = Math.Clamp(GetInt(args, "minutes", 25), 1, 180);
                Dispatcher.Invoke(() =>
                {
                    _focusSecondsRemaining = mins * 60;
                    _focusRunning = true;
                    FocusTimerToggleBtn.Content = "Pause";
                    FocusTimerText.Text = TimeSpan.FromSeconds(_focusSecondsRemaining).ToString(@"mm\:ss");
                });
                outcome = $"Started {mins}-minute focus timer.";
                break;
            case "set_keep_awake":
                var enabled = GetBool(args, "enabled", true);
                Dispatcher.Invoke(() => SetKeepAwake(enabled));
                outcome = enabled ? "Keep-awake enabled." : "Keep-awake disabled.";
                break;
            default:
                outcome = $"Tool '{toolName}' is not enabled in this mode.";
                break;
        }

        AuditLogger.Instance.LogSecurityDecision(
            $"ai_tool:{normalizedTool}",
            "executed",
            $"{decision.SafeSummary} -> {NovaAuditRedactor.Redact(outcome)}",
            actor: decision.RequiresApproval ? "user_approved_ai" : "ai_tool");
        return outcome;
    }
}
