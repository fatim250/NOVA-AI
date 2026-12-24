using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nova.Core.Intelligence;
using Nova.Core.Migration;
using Nova.Core.Modules;
using Nova.Core.Security;
using WindowsNotchPro.Controls;
using WindowsNotchPro.Services;

namespace WindowsNotchPro;

public partial class UnifiedWorkspaceWindow : Window
{
    private readonly NovaDesktopHostState _host;
    private readonly SettingsService _settingsService;
    private readonly AiBrainService _aiBrain;
    private readonly NovaAutonomyEngine _autonomyEngine;
    private readonly NovaContextIntelligenceService _contextIntelligence;
    private readonly UserProfileService _userProfileService;
    private readonly Action<DesktopHostStateSnapshot> _hostStateHandler;

    private bool _darkTheme = true;
    private bool _syncing;
    private string _activeTab = "home";
    private bool _allowClose;

    public UnifiedWorkspaceWindow(NovaDesktopHostState host)
    {
        InitializeComponent();
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _settingsService = host.SettingsService;
        _aiBrain = host.AiBrain;
        _autonomyEngine = host.AutonomyEngine;
        _contextIntelligence = host.ContextIntelligence;
        _userProfileService = host.UserProfile;

        _hostStateHandler = snap => Dispatcher.BeginInvoke(() => ApplyHostSnapshot(snap));
        _host.StateChanged += _hostStateHandler;

        Loaded += (_, _) => ClampToCurrentWorkArea();

        Closing += (_, e) =>
        {
            // Keep instance reusable and never terminate NOVA when the workspace window closes
            if (!_allowClose && Application.Current?.MainWindow?.IsLoaded == true)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            _host.StateChanged -= _hostStateHandler;
        };

        ApplyTheme(dark: true);
        SelectTab("home");
        RefreshAll();
        ApplyHostSnapshot(_host.Current);
    }

    public void PrepareForShutdown()
    {
        _allowClose = true;
        _host.StateChanged -= _hostStateHandler;
    }

    public void ShowAndRefresh(string? tab = null)
    {
        ClampToCurrentWorkArea();
        if (!string.IsNullOrWhiteSpace(tab))
        {
            SelectTab(tab);
        }
        RefreshAll();
        ApplyHostSnapshot(_host.Current);
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void ClampToCurrentWorkArea()
    {
        try
        {
            var wa = SystemParameters.WorkArea;
            if (wa.Width < 320 || wa.Height < 240) return;

            double maxW = Math.Max(640, wa.Width - 28);
            double maxH = Math.Max(420, wa.Height - 28);
            MinWidth = Math.Min(840, maxW);
            MinHeight = Math.Min(540, maxH);

            double targetW = Math.Clamp(Width > 0 ? Width : 1180, MinWidth, maxW);
            double targetH = Math.Clamp(Height > 0 ? Height : 760, MinHeight, maxH);
            Width = targetW;
            Height = targetH;

            if (Left < wa.Left || Left + Width > wa.Right)
            {
                Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
            }
            if (Top < wa.Top || Top + Height > wa.Bottom)
            {
                Top = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
            }
        }
        catch
        {
            // Keep default XAML bounds if screen metrics are unavailable
        }
    }

    private void ApplyTheme(bool dark)
    {
        _darkTheme = dark;
        if (dark)
        {
            Background = new SolidColorBrush(Color.FromRgb(8, 12, 20));
            Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252));
            SidebarBorder.Background = new SolidColorBrush(Color.FromRgb(13, 19, 32));
            SidebarBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
            TopBarBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
            BrandTitleText.Foreground = Brushes.White;
            BrandSubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            SectionTitleText.Foreground = Brushes.White;
            SectionSubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225));
            ThemeToggleBtn.Content = "Theme: Dark";
        }
        else
        {
            Background = new SolidColorBrush(Color.FromRgb(243, 246, 251));
            Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            SidebarBorder.Background = new SolidColorBrush(Color.FromRgb(233, 238, 246));
            SidebarBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(38, 15, 23, 42));
            TopBarBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(34, 15, 23, 42));
            BrandTitleText.Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            BrandSubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105));
            SectionTitleText.Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            SectionSubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105));
            ThemeToggleBtn.Content = "Theme: Light";
        }
        HighlightNavButtons();
    }

    private void SelectTab(string tab)
    {
        var normalized = (tab ?? "home").Trim().ToLowerInvariant();
        if (normalized == "ai") normalized = "chat";
        _activeTab = normalized switch
        {
            "home" or "chat" or "tasks" or "memory" or "skills" or "voice" or
            "system" or "updates" or "providers" or "audit" or "settings" => normalized,
            _ => "home",
        };

        HomePanel.Visibility = _activeTab == "home" ? Visibility.Visible : Visibility.Collapsed;
        ChatPanel.Visibility = _activeTab == "chat" ? Visibility.Visible : Visibility.Collapsed;
        TasksPanel.Visibility = _activeTab == "tasks" ? Visibility.Visible : Visibility.Collapsed;
        MemoryPanel.Visibility = _activeTab == "memory" ? Visibility.Visible : Visibility.Collapsed;
        SkillsPanel.Visibility = _activeTab == "skills" ? Visibility.Visible : Visibility.Collapsed;
        VoicePanel.Visibility = _activeTab == "voice" ? Visibility.Visible : Visibility.Collapsed;
        SystemPanel.Visibility = _activeTab == "system" ? Visibility.Visible : Visibility.Collapsed;
        UpdatesPanel.Visibility = _activeTab == "updates" ? Visibility.Visible : Visibility.Collapsed;
        ProvidersPanel.Visibility = _activeTab == "providers" ? Visibility.Visible : Visibility.Collapsed;
        AuditPanel.Visibility = _activeTab == "audit" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = _activeTab == "settings" ? Visibility.Visible : Visibility.Collapsed;

        (SectionTitleText.Text, SectionSubtitleText.Text) = _activeTab switch
        {
            "chat" => ("Chat", "Unified Conversation Engine shared live with Floating Notch Mode."),
            "tasks" => ("Tasks", "Autonomous execution timeline, Level 3 approvals, and verified task history."),
            "memory" => ("Memory", "Approved 6-category structured memories and recent conversation turns."),
            "skills" => ("Skills", "Fail-closed modules, declared permissions, and unified capability registry."),
            "voice" => ("Voice", "Native Gemini Live Voice, microphone diagnostics, and live captions."),
            "system" => ("System", "Live CPU, memory, power, network telemetry, and adaptive mode status."),
            "updates" => ("Updates", "Verified GitHub Releases, SHA-256 staging, and rollback-safe installs."),
            "providers" => ("Providers", "Multi-provider AI routing with DPAPI-encrypted keys."),
            "audit" => ("Audit", "Latest redacted security, permission, and tool audit events."),
            "settings" => ("Settings", "Appearance, Orb Tuck, privacy modes, and voice preferences."),
            _ => ("Home", "Command Center, live readiness, quick actions, and unified intelligence."),
        };

        HighlightNavButtons();

        if (_activeTab == "system") RenderSystemTelemetry();
        if (_activeTab == "chat") RenderChatHistory();
        if (_activeTab == "skills") RenderSkills();
        if (_activeTab == "updates") RenderUpdateSnapshot(_host.UpdateService.Current);
    }

    private void HighlightNavButtons()
    {
        var buttons = new[]
        {
            NavHomeBtn, NavChatBtn, NavTasksBtn, NavMemoryBtn, NavSkillsBtn, NavVoiceBtn,
            NavSystemBtn, NavUpdatesBtn, NavProvidersBtn, NavAuditBtn, NavSettingsBtn,
        };
        foreach (var btn in buttons)
        {
            if (btn is null) continue;
            bool active = string.Equals(btn.Tag?.ToString(), _activeTab, StringComparison.OrdinalIgnoreCase);
            btn.Background = new SolidColorBrush(active
                ? Color.FromArgb(62, 56, 189, 248)
                : (_darkTheme ? Color.FromArgb(14, 255, 255, 255) : Color.FromArgb(18, 15, 23, 42)));
            btn.BorderBrush = new SolidColorBrush(active
                ? Color.FromArgb(155, 103, 232, 249)
                : (_darkTheme ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(32, 15, 23, 42)));
            btn.Foreground = _darkTheme
                ? (active ? Brushes.White : new SolidColorBrush(Color.FromRgb(203, 213, 225)))
                : (active ? new SolidColorBrush(Color.FromRgb(12, 74, 110)) : new SolidColorBrush(Color.FromRgb(30, 41, 59)));
        }
    }

    private void RefreshAll()
    {
        UpdatePrivacyChip();
        RenderHomeOverview();
        RenderChatHistory();
        RenderTasks();
        RenderMemories(MemorySearchBox.Text);
        RenderSkills();
        RenderSystemTelemetry();
        RenderUpdateSnapshot(_host.UpdateService.Current);
        SyncProvidersUi();
        SyncVoiceUi(_host.Current);
        RenderAuditTail();
        SyncSettingsUi();
    }

    private void ApplyHostSnapshot(DesktopHostStateSnapshot snap)
    {
        foreach (var eye in new[] { WorkspaceNovaEyes, HomeHeroNovaEyes, ChatNovaEyes, VoiceHeroNovaEyes })
        {
            if (eye is null) continue;
            eye.ReducedMotion = snap.ReducedMotion;
            eye.EyeState = snap.EyeState;
        }

        if (HomeMotionToggleBtn is not null)
        {
            HomeMotionToggleBtn.Content = snap.ReducedMotion ? "Motion: Reduced" : "Motion: Standard";
        }

        if (BrandSubtitleText is not null)
        {
            BrandSubtitleText.Text = $"{snap.AdaptiveModeTitle} · {snap.PrivacyMode}";
        }

        var greetingPrefix = DateTime.Now.Hour switch
        {
            < 12 => "Good morning",
            < 18 => "Good afternoon",
            _ => "Good evening",
        };
        var userName = string.IsNullOrWhiteSpace(_userProfileService.Profile.DisplayName)
            ? "Operator"
            : _userProfileService.Profile.DisplayName;
        if (HomeGreetingText is not null) HomeGreetingText.Text = $"{greetingPrefix}, {userName}.";
        if (HomeEyebrowText is not null) HomeEyebrowText.Text = $"{snap.AssistantName} — See. Talk. Call. Connect. · v{snap.UpdateSnapshot.InstalledVersion}";
        if (HomeSubtitleText is not null && !string.IsNullOrWhiteSpace(snap.AdaptiveModeReason))
        {
            HomeSubtitleText.Text = snap.AdaptiveModeReason;
        }

        if (HomeProviderTitleText is not null)
        {
            HomeProviderTitleText.Text = $"{snap.ActiveProvider} · {snap.ActiveModel}";
        }
        if (HomeProviderMetaText is not null)
        {
            HomeProviderMetaText.Text = snap.HasApiKey
                ? "Encrypted API key saved (DPAPI)"
                : "Offline fallback · Configure provider key";
        }
        if (HomeStateTitleText is not null)
        {
            HomeStateTitleText.Text = $"{snap.AssistantName} · {snap.InteractionState}";
        }
        if (HomeStateMetaText is not null)
        {
            HomeStateMetaText.Text = $"Voice: {_host.LiveVoice.ActiveVoice} · {(snap.VoiceConnected ? "Live session active" : "Ready")}";
        }

        if (HomeStopBtn is not null) HomeStopBtn.Visibility = snap.IsAiBusy ? Visibility.Visible : Visibility.Collapsed;
        if (ChatStopBtn is not null) ChatStopBtn.Visibility = snap.IsAiBusy ? Visibility.Visible : Visibility.Collapsed;
        if (HomeRunBtn is not null) HomeRunBtn.IsEnabled = !snap.IsAiBusy;
        if (ChatSendBtn is not null) ChatSendBtn.IsEnabled = !snap.IsAiBusy;
        if (HomeVoiceBtn is not null) HomeVoiceBtn.Content = snap.VoiceActive ? "Stop Voice" : "Voice";
        if (ChatVoiceBtn is not null) ChatVoiceBtn.Content = snap.VoiceActive ? "Stop Voice" : "Voice";

        if (ChatProviderLabel is not null)
        {
            ChatProviderLabel.Text = $"{snap.ActiveProvider} · {snap.ActiveModel}";
        }
        if (ChatLiveCaptionText is not null)
        {
            ChatLiveCaptionText.Text = !string.IsNullOrWhiteSpace(snap.LiveUserTranscript)
                ? $"You: {snap.LiveUserTranscript}"
                : !string.IsNullOrWhiteSpace(snap.LiveAssistantTranscript)
                    ? $"{snap.AssistantName}: {snap.LiveAssistantTranscript}"
                    : snap.StatusSubtitle;
        }

        if (TopUpdatesCtaBtn is not null)
        {
            TopUpdatesCtaBtn.Content = snap.UpdateSnapshot.State == NovaUpdateState.UpdateAvailable
                ? $"Update v{snap.UpdateSnapshot.AvailableVersion}"
                : "Updates";
        }

        UpdatePrivacyChip();
        SyncVoiceUi(snap);
        RenderUpdateSnapshot(snap.UpdateSnapshot);
        RenderHomeOverview();
        RenderTasks();
        if (_activeTab == "chat") RenderChatHistory();
    }

    private void UpdatePrivacyChip()
    {
        var mode = _contextIntelligence.CurrentPrivacyMode;
        WorkspacePrivacyText.Text = $"Privacy: {mode}";
        (WorkspacePrivacyText.Foreground, WorkspacePrivacyChip.Background, WorkspacePrivacyChip.BorderBrush) = mode switch
        {
            PrivacyOperatingMode.Assistant => (
                new SolidColorBrush(Color.FromRgb(110, 231, 183)),
                new SolidColorBrush(Color.FromArgb(36, 52, 211, 153)),
                new SolidColorBrush(Color.FromArgb(88, 52, 211, 153))),
            PrivacyOperatingMode.Context => (
                new SolidColorBrush(Color.FromRgb(125, 211, 252)),
                new SolidColorBrush(Color.FromArgb(36, 56, 189, 248)),
                new SolidColorBrush(Color.FromArgb(88, 56, 189, 248))),
            _ => (
                new SolidColorBrush(Color.FromRgb(253, 164, 175)),
                new SolidColorBrush(Color.FromArgb(36, 244, 63, 94)),
                new SolidColorBrush(Color.FromArgb(88, 244, 63, 94))),
        };
    }

    private Border MakeRowCard(string title, string subtitle, UIElement? rightElement = null)
    {
        var card = new Border
        {
            Background = new SolidColorBrush(_darkTheme ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(215, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(_darkTheme ? Color.FromArgb(28, 255, 255, 255) : Color.FromArgb(32, 15, 23, 42)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 11, 14, 11),
            Margin = new Thickness(0, 0, 0, 8),
        };
        var dock = new DockPanel();
        if (rightElement is not null)
        {
            DockPanel.SetDock(rightElement, Dock.Right);
            dock.Children.Add(rightElement);
        }
        var stack = new StackPanel { Margin = new Thickness(0, 0, rightElement is null ? 0 : 12, 0) };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = _darkTheme ? Brushes.White : new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            TextWrapping = TextWrapping.Wrap,
        });
        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 11.8,
            Foreground = new SolidColorBrush(_darkTheme ? Color.FromRgb(148, 163, 184) : Color.FromRgb(71, 85, 105)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0),
        });
        dock.Children.Add(stack);
        card.Child = dock;
        return card;
    }

    private void RenderHomeOverview()
    {
        // Active Task card
        var cur = _autonomyEngine.CurrentTask;
        if (cur is not null)
        {
            int done = cur.Steps.Count(s => s.State == AutonomyStepState.Completed);
            HomeTaskStatusText.Text = $"{NovaPermissionPolicy.FormatStatusBadge(cur.Status)} · {cur.Goal}";
            HomeTaskDetailText.Text = $"{done}/{cur.Steps.Count} step(s) completed · rev {cur.PlanRevision}";
            HomeTaskProgressBar.Value = cur.Steps.Count == 0
                ? (cur.Status == AutonomyTaskStatus.Completed ? 100 : 0)
                : Math.Clamp(done * 100.0 / cur.Steps.Count, 0, 100);
        }
        else if (_autonomyEngine.History.Count > 0)
        {
            var last = _autonomyEngine.History[0];
            HomeTaskStatusText.Text = $"Last: {NovaPermissionPolicy.FormatStatusBadge(last.Status)} · {last.Goal}";
            HomeTaskDetailText.Text = string.IsNullOrWhiteSpace(last.FinalReport) ? $"{last.Steps.Count} step(s)" : last.FinalReport;
            HomeTaskProgressBar.Value = last.Status == AutonomyTaskStatus.Completed ? 100 : 0;
        }
        else
        {
            HomeTaskStatusText.Text = "No autonomous task running.";
            HomeTaskDetailText.Text = "Launch a workflow from Quick Actions or ask NOVA for a multi-step task.";
            HomeTaskProgressBar.Value = 0;
        }

        // Recent conversations card
        HomeRecentConversationsPanel.Children.Clear();
        var recent = _host.GetConversationMessages().TakeLast(4).Reverse().ToList();
        if (recent.Count == 0)
        {
            HomeRecentConversationsPanel.Children.Add(new TextBlock
            {
                Text = "No conversation turns yet. Send a message from the command bar above or open Chat.",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        else
        {
            foreach (var msg in recent)
            {
                var roleLabel = msg.Role == ConversationRole.User ? "You" : _settingsService.Current.AssistantName;
                var preview = NovaSecretRedactor.Redact(msg.Content);
                if (preview.Length > 140) preview = preview[..140] + "…";
                HomeRecentConversationsPanel.Children.Add(MakeRowCard(
                    $"{roleLabel} · {msg.TimestampUtc.ToLocalTime():HH:mm}",
                    preview));
            }
        }

        // Update summary line
        var u = _host.UpdateService.Current;
        HomeUpdateSummaryText.Text = u.State == NovaUpdateState.UpdateAvailable
            ? $"NOVA v{u.AvailableVersion} is available (installed v{u.InstalledVersion})."
            : $"NOVA v{u.InstalledVersion} · {u.StatusMessage}";
    }

    private void RenderChatHistory()
    {
        WsChatMessagesPanel.Children.Clear();
        var msgs = _host.GetConversationMessages();
        if (msgs.Count == 0)
        {
            WsChatMessagesPanel.Children.Add(MakeRowCard(
                "Start a conversation",
                "Messages sent here use the same UnifiedConversationEngine and conversation history as the Floating Notch."));
            return;
        }

        foreach (var msg in msgs)
        {
            bool isUser = msg.Role == ConversationRole.User;
            var card = new Border
            {
                Background = new SolidColorBrush(isUser
                    ? Color.FromArgb(46, 56, 189, 248)
                    : (_darkTheme ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(230, 255, 255, 255))),
                BorderBrush = new SolidColorBrush(isUser
                    ? Color.FromArgb(110, 56, 189, 248)
                    : (_darkTheme ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(36, 15, 23, 42))),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(15, 11, 15, 11),
                Margin = new Thickness(isUser ? 80 : 0, 0, isUser ? 0 : 80, 10),
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            };
            var stack = new StackPanel();
            var meta = isUser
                ? $"You · {msg.TimestampUtc.ToLocalTime():HH:mm}"
                : $"{_settingsService.Current.AssistantName}" +
                  (!string.IsNullOrWhiteSpace(msg.ProviderId) ? $" · {msg.ProviderId}" : string.Empty) +
                  $" · {msg.TimestampUtc.ToLocalTime():HH:mm}";
            stack.Children.Add(new TextBlock
            {
                Text = meta,
                FontSize = 11.2,
                FontWeight = FontWeights.SemiBold,
                Foreground = isUser
                    ? new SolidColorBrush(Color.FromRgb(125, 211, 252))
                    : new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                Margin = new Thickness(0, 0, 0, 4),
            });
            stack.Children.Add(new TextBlock
            {
                Text = NovaSecretRedactor.Redact(msg.Content),
                FontSize = 13.5,
                LineHeight = 20,
                Foreground = _darkTheme ? Brushes.White : new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                TextWrapping = TextWrapping.Wrap,
            });
            card.Child = stack;
            WsChatMessagesPanel.Children.Add(card);
        }
        ChatScrollViewer?.ScrollToEnd();
    }

    private void RenderTasks()
    {
        var cur = _autonomyEngine.CurrentTask;
        if (cur is not null)
        {
            int done = cur.Steps.Count(s => s.State == AutonomyStepState.Completed);
            WsActiveTaskHeaderText.Text = $"{NovaPermissionPolicy.FormatStatusBadge(cur.Status)} · {cur.Goal}";
            WsActiveTaskDetailText.Text = $"Steps: {done}/{cur.Steps.Count} · Revision {cur.PlanRevision} · {cur.FinalReport}";
            WsActiveTaskProgressBar.Value = cur.Steps.Count == 0
                ? (cur.Status == AutonomyTaskStatus.Completed ? 100 : 0)
                : Math.Clamp(done * 100.0 / cur.Steps.Count, 0, 100);

            bool awaiting = cur.Status == AutonomyTaskStatus.AwaitingApproval && cur.PendingApproval is not null;
            bool paused = cur.Status == AutonomyTaskStatus.Paused;
            bool running = !NovaPermissionPolicy.IsTerminalStatus(cur.Status) && !paused && !awaiting;
            WsTaskApproveBtn.Visibility = awaiting ? Visibility.Visible : Visibility.Collapsed;
            WsTaskDeclineBtn.Visibility = awaiting ? Visibility.Visible : Visibility.Collapsed;
            WsTaskPauseBtn.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            WsTaskResumeBtn.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
            WsTaskCancelBtn.Visibility = (!NovaPermissionPolicy.IsTerminalStatus(cur.Status) || paused) ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            WsActiveTaskHeaderText.Text = "Active Autonomous Task";
            WsActiveTaskDetailText.Text = "No active task. Launch a verified workflow below.";
            WsActiveTaskProgressBar.Value = 0;
            WsTaskApproveBtn.Visibility = Visibility.Collapsed;
            WsTaskDeclineBtn.Visibility = Visibility.Collapsed;
            WsTaskPauseBtn.Visibility = Visibility.Collapsed;
            WsTaskResumeBtn.Visibility = Visibility.Collapsed;
            WsTaskCancelBtn.Visibility = Visibility.Collapsed;
        }

        TasksListPanel.Children.Clear();
        var items = _autonomyEngine.History;
        if (items.Count == 0 && cur is null)
        {
            TasksListPanel.Children.Add(MakeRowCard("No autonomous tasks recorded yet", "Ask NOVA for a multi-step task to view live plan steps, approvals, and verified outcomes."));
            return;
        }

        foreach (var rec in items.Take(25))
        {
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            bool terminal = NovaPermissionPolicy.IsTerminalStatus(rec.Status);
            if (rec.Resumable && (terminal || rec.Status == AutonomyTaskStatus.Paused))
            {
                var rBtn = new Button
                {
                    Content = "Resume",
                    Style = (Style)FindResource("NotchIconButtonStyle"),
                    MinHeight = 34,
                    Margin = new Thickness(0, 0, 6, 0),
                };
                var taskId = rec.TaskId;
                rBtn.Click += async (_, _) =>
                {
                    await _autonomyEngine.ResumeTaskAsync(taskId);
                    Dispatcher.Invoke(RenderTasks);
                };
                btns.Children.Add(rBtn);
            }
            if (terminal && rec.Status != AutonomyTaskStatus.Paused)
            {
                var dBtn = new Button
                {
                    Content = "Discard",
                    Style = (Style)FindResource("NotchIconButtonStyle"),
                    MinHeight = 34,
                };
                var taskId = rec.TaskId;
                dBtn.Click += (_, _) =>
                {
                    _autonomyEngine.DiscardTask(taskId);
                    RenderTasks();
                };
                btns.Children.Add(dBtn);
            }

            TasksListPanel.Children.Add(MakeRowCard(
                $"{rec.StartedAtUtc.ToLocalTime():MMM d, HH:mm} · {rec.Goal} [{NovaPermissionPolicy.FormatStatusBadge(rec.Status)}]",
                string.IsNullOrWhiteSpace(rec.FinalReport) ? $"{rec.Steps.Count} step(s)" : rec.FinalReport,
                btns.Children.Count > 0 ? btns : null));
        }
    }

    private void RenderMemories(string? query)
    {
        MemoryListPanel.Children.Clear();
        var structured = _contextIntelligence.SearchStructuredMemories(query, categoryFilter: null, limit: 25);
        var turns = _userProfileService.SearchTalkMemory(query ?? string.Empty, limit: 15);

        if (structured.Count == 0 && turns.Count == 0)
        {
            MemoryListPanel.Children.Add(MakeRowCard("No matching memories", "Approved preferences, project notes, and recent turns will appear here."));
            return;
        }

        foreach (var mem in structured)
        {
            var delBtn = new Button
            {
                Content = "Delete",
                Style = (Style)FindResource("NotchIconButtonStyle"),
                MinHeight = 34,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var memId = mem.Id;
            delBtn.Click += (_, _) =>
            {
                _contextIntelligence.DeleteMemory(memId);
                RenderMemories(MemorySearchBox.Text);
            };
            MemoryListPanel.Children.Add(MakeRowCard(
                $"{mem.Title} · {mem.Category}",
                NovaSecretRedactor.Redact(mem.Content),
                delBtn));
        }
        foreach (var turn in turns)
        {
            MemoryListPanel.Children.Add(MakeRowCard(
                $"{turn.Role} · {turn.TimestampUtc.ToLocalTime():HH:mm}",
                NovaSecretRedactor.Redact(turn.Text)));
        }
    }

    private void RenderSkills()
    {
        WsSkillsListPanel.Children.Clear();
        var snaps = _host.ModuleRegistry.GetSnapshots();
        int activeCount = snaps.Count(s => s.State == NovaModuleState.Enabled);
        WsSkillsCountText.Text = $"{activeCount}/{snaps.Count} active";
        WsSkillsSummaryText.Text = string.IsNullOrWhiteSpace(_settingsService.Current.MigrationSummary)
            ? $"Unified host: {NovaUnifiedPaths.UnifiedDataDir} · Fail-closed permissions enforced."
            : _settingsService.Current.MigrationSummary;

        foreach (var mod in snaps)
        {
            bool enabled = mod.State == NovaModuleState.Enabled;
            var toggleBtn = new Button
            {
                Content = mod.IsCore ? "Core (Locked)" : (enabled ? "Enabled" : "Disabled"),
                Style = enabled ? (Style)FindResource("NotchAccentButtonStyle") : (Style)FindResource("NotchPillButtonStyle"),
                MinHeight = 36,
                MinWidth = 112,
                IsEnabled = !mod.IsCore,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var modId = mod.Id;
            toggleBtn.Click += (_, _) =>
            {
                _host.SetModuleEnabledRequested?.Invoke(modId, !enabled);
                RenderSkills();
            };

            var perms = mod.RequiredPermissions.Count == 0
                ? "None"
                : string.Join(", ", mod.RequiredPermissions);
            WsSkillsListPanel.Children.Add(MakeRowCard(
                $"{mod.Name} · {mod.Category} (from {mod.OriginEdition})",
                $"{mod.Description}\nPermissions: {perms}",
                toggleBtn));
        }
    }

    private void SyncVoiceUi(DesktopHostStateSnapshot snap)
    {
        if (WsVoiceStateText is null) return;
        WsVoiceStateText.Text = $"Gemini Live Voice · {snap.InteractionState}";
        WsVoiceModelText.Text = $"Model: {_settingsService.Current.GeminiLiveModel} · Voice: {_host.LiveVoice.ActiveVoice}";
        WsVoiceLevelBar.Value = Math.Clamp(snap.LiveAudioLevel * 100.0, 0, 100);
        WsVoicePrimaryBtn.Content = snap.VoiceActive ? "Stop Live Voice" : "Start Live Voice";

        var diag = _host.LiveVoice.LastMicDiagnostic;
        WsVoiceDiagnosticText.Text = diag is null
            ? "Microphone ready check runs automatically when you start Live Voice."
            : $"{(diag.Succeeded ? "Microphone OK" : $"Mic Error ({diag.FailureKind}, code {diag.MmResultCode})")}: {diag.UserMessage}";

        bool hasGeminiKey = _host.CredentialResolver.HasApiKey("Gemini");
        WsVoiceKeyReadinessText.Text = hasGeminiKey
            ? "Google Gemini DPAPI key present — ready for Live Voice."
            : "No Google Gemini API key saved yet. Add one in Providers to enable Live Voice.";

        WsVoiceUserCaptionText.Text = string.IsNullOrWhiteSpace(snap.LiveUserTranscript)
            ? "You: (Waiting for voice input)"
            : $"You: {snap.LiveUserTranscript}";
        WsVoiceAssistantCaptionText.Text = string.IsNullOrWhiteSpace(snap.LiveAssistantTranscript)
            ? $"{snap.AssistantName}: (Waiting for live reply)"
            : $"{snap.AssistantName}: {snap.LiveAssistantTranscript}";

        _syncing = true;
        try
        {
            var curVoice = _host.LiveVoice.ActiveVoice;
            foreach (var obj in WsVoiceCombo.Items)
            {
                if (obj is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), curVoice, StringComparison.OrdinalIgnoreCase))
                {
                    WsVoiceCombo.SelectedItem = ci;
                    break;
                }
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RenderSystemTelemetry()
    {
        try
        {
            var s = _host.TelemetryService.Capture();
            WsSysCpuText.Text = $"{s.CpuPercent:0}%";
            WsSysRamText.Text = $"{s.RamPercent:0}%";
            WsSysBatteryText.Text = s.HasBattery
                ? $"{s.BatteryPercent}%{(s.IsCharging ? " ⚡" : string.Empty)}"
                : "AC Power";
            WsSysUptimeText.Text = s.Uptime.TotalHours >= 1
                ? $"{(int)s.Uptime.TotalHours}h {s.Uptime.Minutes}m"
                : $"{s.Uptime.Minutes}m";
            WsSysNetworkText.Text = s.IsNetworkConnected
                ? $"Network: Connected (↓ {s.NetDownMbps:0.0} Mbps · ↑ {s.NetUpMbps:0.0} Mbps)"
                : "Network: Offline";
            WsSysAdaptiveText.Text = $"Adaptive mode: {_host.CoreOrchestrator.CurrentRecommendation.Label} — {_host.CoreOrchestrator.CurrentRecommendation.AdaptationReason}";
            WsSysDataDirText.Text = $"Unified data directory: {NovaUnifiedPaths.UnifiedDataDir}";

            HomeSystemSummaryText.Text = $"CPU {s.CpuPercent:0}% · RAM {s.RamPercent:0}% ({s.RamUsedGb:0.0}/{s.RamTotalGb:0.0} GB) · {(s.IsNetworkConnected ? "Online" : "Offline")}";
        }
        catch (Exception ex)
        {
            WsSysNetworkText.Text = $"Telemetry unavailable: {NovaSecretRedactor.Redact(ex.Message)}";
        }
    }

    private void RenderUpdateSnapshot(NovaUpdateSnapshot snap)
    {
        if (WsUpdateStateBadge is null) return;
        _syncing = true;
        try
        {
            WsUpdateStateBadge.Text = snap.State.ToString();
            WsUpdateInstalledText.Text = $"Installed: v{snap.InstalledVersion}";
            var latest = string.IsNullOrWhiteSpace(snap.AvailableVersion) ? "—" : $"v{snap.AvailableVersion}";
            var lastCheck = snap.LastCheckedUtc.HasValue ? snap.LastCheckedUtc.Value.ToLocalTime().ToString("MMM d, HH:mm") : "Never";
            WsUpdateLatestText.Text = $"Latest: {latest} ({snap.AvailableChannel}) · Last check: {lastCheck}";
            WsUpdateStatusText.Text = !string.IsNullOrWhiteSpace(snap.ErrorMessage) ? snap.ErrorMessage : snap.StatusMessage;
            WsUpdateDownloadBar.Value = snap.DownloadProgress;
            WsUpdateVerifyBar.Value = snap.Sha256Verified ? 100 : snap.VerificationProgress;
            WsUpdateDownloadBtn.IsEnabled = snap.State == NovaUpdateState.UpdateAvailable;
            WsUpdateInstallBtn.Visibility = snap.State == NovaUpdateState.AwaitingInstallation ? Visibility.Visible : Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(snap.ReleaseNotes))
            {
                WsUpdateNotesText.Text = snap.ReleaseNotes;
            }
            var ch = NovaUpdateService.NormalizeChannel(_settingsService.Current.UpdateChannel);
            foreach (var obj in WsUpdateChannelCombo.Items)
            {
                if (obj is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), ch, StringComparison.OrdinalIgnoreCase))
                {
                    WsUpdateChannelCombo.SelectedItem = ci;
                    break;
                }
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncProvidersUi()
    {
        _syncing = true;
        try
        {
            var provider = _settingsService.Current.AiProvider;
            foreach (var obj in WsProviderCombo.Items)
            {
                if (obj is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), provider, StringComparison.OrdinalIgnoreCase))
                {
                    WsProviderCombo.SelectedItem = ci;
                    break;
                }
            }
            WsModelBox.Text = _settingsService.Current.AiModel;
            bool hasKey = _host.CredentialResolver.HasApiKey(provider);
            WsProviderStatusText.Text = hasKey
                ? $"{provider} · Key saved encrypted via DPAPI."
                : $"{provider} · No saved API key yet.";
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RenderAuditTail()
    {
        AuditListPanel.Children.Clear();
        var auditPath = Path.Combine(NovaUnifiedPaths.UnifiedDataDir, "audit.jsonl");
        if (!File.Exists(auditPath))
        {
            AuditListPanel.Children.Add(MakeRowCard("No audit entries yet", auditPath));
            return;
        }

        try
        {
            var lines = File.ReadLines(auditPath, Encoding.UTF8).TakeLast(80).Reverse().ToList();
            if (lines.Count == 0)
            {
                AuditListPanel.Children.Add(MakeRowCard("Audit log is empty", auditPath));
                return;
            }
            foreach (var line in lines)
            {
                AuditListPanel.Children.Add(MakeRowCard("Audit Entry", NovaSecretRedactor.Redact(line)));
            }
        }
        catch (Exception ex)
        {
            AuditListPanel.Children.Add(MakeRowCard("Could not read audit log", NovaSecretRedactor.Redact(ex.Message)));
        }
    }

    private void SyncSettingsUi()
    {
        _syncing = true;
        try
        {
            var cfg = _settingsService.Current;
            WsAutoGlassCheck.IsChecked = cfg.AutoGlassFinish;
            WsOrbTuckCheck.IsChecked = cfg.OrbTuckOnMaximize;
            WsNotificationsCheck.IsChecked = cfg.NotificationsEnabled;
            WsTtsMuteCheck.IsChecked = cfg.TtsMuted;
            WsAutoUpdatesCheck.IsChecked = cfg.AutoUpdatesEnabled;
            WsDataDirText.Text = $"Unified data directory: {NovaUnifiedPaths.UnifiedDataDir}";

            foreach (var obj in WsGlassCombo.Items)
            {
                if (obj is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), cfg.GlassFinish.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    WsGlassCombo.SelectedItem = ci;
                    break;
                }
            }
            foreach (var obj in WsPrivacyCombo.Items)
            {
                if (obj is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), _contextIntelligence.CurrentPrivacyMode.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    WsPrivacyCombo.SelectedItem = ci;
                    break;
                }
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private async Task SubmitPromptFromWorkspaceAsync(string? raw)
    {
        var prompt = (raw ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(prompt)) return;
        if (_host.SubmitPromptAsync is not null)
        {
            await _host.SubmitPromptAsync(prompt);
            RenderChatHistory();
            RenderHomeOverview();
        }
    }

    // Navigation & quick action handlers
    private void NavTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tab) SelectTab(tab);
    }

    private void SwitchToNotch_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _host.ToggleNotch?.Invoke();
    }

    private void TopUpdatesCta_Click(object sender, RoutedEventArgs e) => SelectTab("updates");
    private void HomeOpenProviders_Click(object sender, RoutedEventArgs e) => SelectTab("providers");
    private void HomeOpenVoice_Click(object sender, RoutedEventArgs e) => SelectTab("voice");
    private void QuickOpenChat_Click(object sender, RoutedEventArgs e) => SelectTab("chat");
    private void QuickOpenTasks_Click(object sender, RoutedEventArgs e) => SelectTab("tasks");
    private void QuickOpenSkills_Click(object sender, RoutedEventArgs e) => SelectTab("skills");
    private void QuickOpenSystem_Click(object sender, RoutedEventArgs e) => SelectTab("system");
    private void QuickOpenAudit_Click(object sender, RoutedEventArgs e) => SelectTab("audit");
    private void ThemeToggle_Click(object sender, RoutedEventArgs e) => ApplyTheme(!_darkTheme);
    private void RefreshAll_Click(object sender, RoutedEventArgs e) => RefreshAll();
    private void ReducedMotionToggle_Click(object sender, RoutedEventArgs e) => _host.ToggleReducedMotionRequested?.Invoke();

    private async void HomeRunPrompt_Click(object sender, RoutedEventArgs e)
    {
        var text = HomeCommandBox.Text;
        HomeCommandBox.Clear();
        SelectTab("chat");
        await SubmitPromptFromWorkspaceAsync(text);
    }

    private async void HomeCommandBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        var text = HomeCommandBox.Text;
        HomeCommandBox.Clear();
        SelectTab("chat");
        await SubmitPromptFromWorkspaceAsync(text);
    }

    private async void ChatSend_Click(object sender, RoutedEventArgs e)
    {
        var text = ChatInputBox.Text;
        ChatInputBox.Clear();
        await SubmitPromptFromWorkspaceAsync(text);
    }

    private async void ChatInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        var text = ChatInputBox.Text;
        ChatInputBox.Clear();
        await SubmitPromptFromWorkspaceAsync(text);
    }

    private void ChatClear_Click(object sender, RoutedEventArgs e)
    {
        _host.ClearConversationRequested?.Invoke();
        RenderChatHistory();
        RenderHomeOverview();
    }

    private async void WsVoiceToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_host.ToggleVoiceAsync is not null)
        {
            await _host.ToggleVoiceAsync();
        }
    }

    private void WsCancelPrompt_Click(object sender, RoutedEventArgs e) => _host.CancelPrompt?.Invoke();

    private async void QuickRunDevPlan_Click(object sender, RoutedEventArgs e)
    {
        SelectTab("tasks");
        if (_host.RunAutonomyGoalAsync is not null)
        {
            await _host.RunAutonomyGoalAsync("Prepare my development environment");
        }
    }

    private async void QuickRunCustomGoal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string goal && !string.IsNullOrWhiteSpace(goal))
        {
            SelectTab("tasks");
            if (_host.RunAutonomyGoalAsync is not null)
            {
                await _host.RunAutonomyGoalAsync(goal);
            }
        }
    }

    private void WsTaskApprove_Click(object sender, RoutedEventArgs e)
    {
        var hash = _autonomyEngine.CurrentTask?.PendingApproval?.PayloadHash;
        _autonomyEngine.RespondToPendingApproval(approve: true, expectedPayloadHash: hash);
    }

    private void WsTaskDecline_Click(object sender, RoutedEventArgs e)
    {
        var hash = _autonomyEngine.CurrentTask?.PendingApproval?.PayloadHash;
        _autonomyEngine.RespondToPendingApproval(approve: false, expectedPayloadHash: hash);
    }

    private void WsTaskPause_Click(object sender, RoutedEventArgs e) => _autonomyEngine.PauseActiveTask();

    private async void WsTaskResume_Click(object sender, RoutedEventArgs e)
    {
        if (_autonomyEngine.CurrentTask is { } cur)
        {
            await _autonomyEngine.ResumeTaskAsync(cur.TaskId);
            RenderTasks();
        }
    }

    private void WsTaskCancel_Click(object sender, RoutedEventArgs e) => _autonomyEngine.CancelActiveTask();

    private void MemorySearch_Click(object sender, RoutedEventArgs e) => RenderMemories(MemorySearchBox.Text);
    private void MemorySearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) RenderMemories(MemorySearchBox.Text);
    }

    private void WsVoiceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (WsVoiceCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string voice)
        {
            _settingsService.Current.GeminiVoice = voice;
            _settingsService.Save();
            SyncVoiceUi(_host.Current);
        }
    }

    private void WsLockPc_Click(object sender, RoutedEventArgs e) => _host.LockWorkstation?.Invoke();

    private async void WsUpdateCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_host.CheckUpdatesAsync is not null)
        {
            WsUpdateCheckBtn.IsEnabled = false;
            try { await _host.CheckUpdatesAsync(); }
            finally { WsUpdateCheckBtn.IsEnabled = true; }
        }
    }

    private async void WsUpdateDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_host.DownloadUpdateAsync is not null)
        {
            WsUpdateDownloadBtn.IsEnabled = false;
            try { await _host.DownloadUpdateAsync(); }
            finally { WsUpdateDownloadBtn.IsEnabled = _host.UpdateService.Current.State == NovaUpdateState.UpdateAvailable; }
        }
    }

    private void WsUpdateInstall_Click(object sender, RoutedEventArgs e) => _host.InstallUpdate?.Invoke();

    private void WsUpdateChannelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (WsUpdateChannelCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string tag)
        {
            _settingsService.Current.UpdateChannel = NovaUpdateService.NormalizeChannel(tag);
            _settingsService.Save();
            RenderUpdateSnapshot(_host.UpdateService.Current);
        }
    }

    private string SelectedWsProvider() =>
        (WsProviderCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? _settingsService.Current.AiProvider;

    private void WsProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        var provider = SelectedWsProvider();
        var defaults = AiBrainService.GetDefaultModelsForProvider(provider);
        _settingsService.Current.AiProvider = provider;
        _settingsService.Current.AiModel = defaults[0];
        _settingsService.Save();
        SyncProvidersUi();
        _host.ApplyGlassOrThemeChanged?.Invoke();
    }

    private void WsSaveKey_Click(object sender, RoutedEventArgs e)
    {
        var provider = SelectedWsProvider();
        var key = WsApiKeyBox.Password?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
        {
            WsProviderStatusText.Text = $"Enter a {provider} API key first.";
            return;
        }
        _settingsService.Current.AiProvider = provider;
        if (!string.IsNullOrWhiteSpace(WsModelBox.Text))
        {
            _settingsService.Current.AiModel = WsModelBox.Text.Trim();
        }
        _settingsService.SetApiKeyForProvider(provider, key);
        WsApiKeyBox.Clear();
        SyncProvidersUi();
        _host.ApplyGlassOrThemeChanged?.Invoke();
    }

    private void WsClearKey_Click(object sender, RoutedEventArgs e)
    {
        var provider = SelectedWsProvider();
        _settingsService.SetApiKeyForProvider(provider, string.Empty);
        WsApiKeyBox.Clear();
        SyncProvidersUi();
        _host.ApplyGlassOrThemeChanged?.Invoke();
    }

    private async void WsTestConnection_Click(object sender, RoutedEventArgs e)
    {
        var provider = SelectedWsProvider();
        var model = string.IsNullOrWhiteSpace(WsModelBox.Text)
            ? AiBrainService.GetDefaultModelsForProvider(provider)[0]
            : WsModelBox.Text.Trim();
        _settingsService.Current.AiProvider = provider;
        _settingsService.Current.AiModel = model;
        _settingsService.Save();

        WsTestBtn.IsEnabled = false;
        WsProviderStatusText.Text = $"Testing {provider} ({model})...";
        try
        {
            var (ok, _, msg) = await _aiBrain.TestConnectionAsync(provider, model);
            WsProviderStatusText.Text = ok ? $"Connected: {msg}" : $"Error: {NovaSecretRedactor.Redact(msg)}";
        }
        finally
        {
            WsTestBtn.IsEnabled = true;
        }
    }

    private void WsSettingToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        var cfg = _settingsService.Current;
        cfg.AutoGlassFinish = WsAutoGlassCheck.IsChecked == true;
        cfg.OrbTuckOnMaximize = WsOrbTuckCheck.IsChecked == true;
        cfg.NotificationsEnabled = WsNotificationsCheck.IsChecked == true;
        cfg.TtsMuted = WsTtsMuteCheck.IsChecked == true;
        cfg.AutoUpdatesEnabled = WsAutoUpdatesCheck.IsChecked == true;
        cfg.ManualUpdatesOnly = !cfg.AutoUpdatesEnabled;
        _settingsService.Save();
        _host.ApplyGlassOrThemeChanged?.Invoke();
    }

    private void WsGlassCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (WsGlassCombo.SelectedItem is ComboBoxItem ci && Enum.TryParse<GlassFinish>(ci.Tag?.ToString(), true, out var finish))
        {
            _settingsService.Current.AutoGlassFinish = false;
            _settingsService.Current.GlassFinish = finish;
            _settingsService.Save();
            WsAutoGlassCheck.IsChecked = false;
            _host.ApplyGlassOrThemeChanged?.Invoke();
        }
    }

    private void WsPrivacyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (WsPrivacyCombo.SelectedItem is ComboBoxItem ci && Enum.TryParse<PrivacyOperatingMode>(ci.Tag?.ToString(), true, out var mode))
        {
            _contextIntelligence.SetPrivacyMode(mode);
            _settingsService.Current.PrivacyMode = mode.ToString();
            _settingsService.Save();
            UpdatePrivacyChip();
            _host.ApplyGlassOrThemeChanged?.Invoke();
        }
    }
}
