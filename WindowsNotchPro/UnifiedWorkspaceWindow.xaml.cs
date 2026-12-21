using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nova.Core.Migration;
using Nova.Core.Security;
using WindowsNotchPro.Services;

namespace WindowsNotchPro;

public partial class UnifiedWorkspaceWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly AiBrainService _aiBrain;
    private readonly NovaAutonomyEngine _autonomyEngine;
    private readonly NovaContextIntelligenceService _contextIntelligence;
    private readonly UserProfileService _userProfileService;
    private bool _darkTheme = true;
    private bool _syncing;
    private string _activeTab = "tasks";

    public UnifiedWorkspaceWindow(
        SettingsService settingsService,
        AiBrainService aiBrain,
        NovaAutonomyEngine autonomyEngine,
        NovaContextIntelligenceService contextIntelligence,
        UserProfileService userProfileService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _aiBrain = aiBrain;
        _autonomyEngine = autonomyEngine;
        _contextIntelligence = contextIntelligence;
        _userProfileService = userProfileService;

        Closing += (_, e) =>
        {
            // Keep instance reusable while the notch host runs
            if (Application.Current?.MainWindow?.IsLoaded == true)
            {
                e.Cancel = true;
                Hide();
            }
        };

        ApplyTheme(dark: true);
        SelectTab("tasks");
        RefreshAll();
    }

    public void ShowAndRefresh(string? tab = null)
    {
        if (!string.IsNullOrWhiteSpace(tab))
        {
            SelectTab(tab);
        }
        RefreshAll();
        if (!IsVisible) Show();
        Activate();
    }

    private void ApplyTheme(bool dark)
    {
        _darkTheme = dark;
        if (dark)
        {
            Background = new SolidColorBrush(Color.FromRgb(12, 16, 24));
            Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252));
            SidebarBorder.Background = new SolidColorBrush(Color.FromRgb(16, 21, 32));
            SidebarBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
            BrandTitleText.Foreground = Brushes.White;
            BrandSubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            SectionTitleText.Foreground = Brushes.White;
            SectionSubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            ThemeToggleBtn.Content = "Theme: Dark";
        }
        else
        {
            Background = new SolidColorBrush(Color.FromRgb(243, 246, 251));
            Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            SidebarBorder.Background = new SolidColorBrush(Color.FromRgb(233, 238, 246));
            SidebarBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(38, 15, 23, 42));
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
        _activeTab = tab.ToLowerInvariant();
        TasksPanel.Visibility = _activeTab == "tasks" ? Visibility.Visible : Visibility.Collapsed;
        MemoryPanel.Visibility = _activeTab == "memory" ? Visibility.Visible : Visibility.Collapsed;
        ProvidersPanel.Visibility = _activeTab == "providers" ? Visibility.Visible : Visibility.Collapsed;
        AuditPanel.Visibility = _activeTab == "audit" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = _activeTab == "settings" ? Visibility.Visible : Visibility.Collapsed;

        (SectionTitleText.Text, SectionSubtitleText.Text) = _activeTab switch
        {
            "memory" => ("Memory", "Approved structured memories and recent conversation turns."),
            "providers" => ("Providers", "Multi-provider AI routing with DPAPI-encrypted keys."),
            "audit" => ("Audit", "Latest redacted security, permission, and tool audit events."),
            "settings" => ("Settings", "Appearance, Orb Tuck, privacy modes, and voice preferences."),
            _ => ("Tasks", "Autonomy execution timeline, approvals, and verified task history."),
        };

        HighlightNavButtons();
    }

    private void HighlightNavButtons()
    {
        var buttons = new[] { NavTasksBtn, NavMemoryBtn, NavProvidersBtn, NavAuditBtn, NavSettingsBtn };
        foreach (var btn in buttons)
        {
            bool active = string.Equals(btn.Tag?.ToString(), _activeTab, StringComparison.OrdinalIgnoreCase);
            btn.Background = new SolidColorBrush(active
                ? Color.FromArgb(62, 56, 189, 248)
                : (_darkTheme ? Color.FromArgb(16, 255, 255, 255) : Color.FromArgb(18, 15, 23, 42)));
            btn.BorderBrush = new SolidColorBrush(active
                ? Color.FromArgb(145, 103, 232, 249)
                : (_darkTheme ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(32, 15, 23, 42)));
            btn.Foreground = _darkTheme
                ? (active ? Brushes.White : new SolidColorBrush(Color.FromRgb(203, 213, 225)))
                : (active ? new SolidColorBrush(Color.FromRgb(12, 74, 110)) : new SolidColorBrush(Color.FromRgb(30, 41, 59)));
        }
    }

    private void RefreshAll()
    {
        UpdatePrivacyChip();
        RenderTasks();
        RenderMemories(MemorySearchBox.Text);
        SyncProvidersUi();
        RenderAuditTail();
        SyncSettingsUi();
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
            Background = new SolidColorBrush(_darkTheme ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(210, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(_darkTheme ? Color.FromArgb(28, 255, 255, 255) : Color.FromArgb(32, 15, 23, 42)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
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
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _darkTheme ? Brushes.White : new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            TextWrapping = TextWrapping.Wrap,
        });
        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 10.8,
            Foreground = new SolidColorBrush(_darkTheme ? Color.FromRgb(148, 163, 184) : Color.FromRgb(71, 85, 105)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        });
        dock.Children.Add(stack);
        card.Child = dock;
        return card;
    }

    private void RenderTasks()
    {
        TasksListPanel.Children.Clear();
        var items = _autonomyEngine.History;
        if (items.Count == 0 && _autonomyEngine.CurrentTask is null)
        {
            TasksListPanel.Children.Add(MakeRowCard("No autonomous tasks recorded yet", "Ask NOVA for a multi-step task to view live plan steps, approvals, and verified outcomes."));
            return;
        }

        if (_autonomyEngine.CurrentTask is { } cur)
        {
            TasksListPanel.Children.Add(MakeRowCard(
                $"Active · {NovaPermissionPolicy.FormatStatusBadge(cur.Status)} — {cur.Goal}",
                $"Steps: {cur.Steps.Count} · Revision {cur.PlanRevision} · {cur.FinalReport}"));
        }

        foreach (var rec in items.Take(20))
        {
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            bool terminal = NovaPermissionPolicy.IsTerminalStatus(rec.Status);
            if (rec.Resumable && (terminal || rec.Status == AutonomyTaskStatus.Paused))
            {
                var rBtn = new Button
                {
                    Content = "Resume",
                    Style = (Style)FindResource("NotchIconButtonStyle"),
                    Margin = new Thickness(0, 0, 5, 0),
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
        var turns = _userProfileService.SearchTalkMemory(query ?? string.Empty, limit: 12);

        if (structured.Count == 0 && turns.Count == 0)
        {
            MemoryListPanel.Children.Add(MakeRowCard("No matching memories", "Approved preferences, project notes, and recent turns will appear here."));
            return;
        }

        foreach (var mem in structured)
        {
            MemoryListPanel.Children.Add(MakeRowCard(
                $"{mem.Title} · {mem.Category}",
                NovaSecretRedactor.Redact(mem.Content)));
        }
        foreach (var turn in turns)
        {
            MemoryListPanel.Children.Add(MakeRowCard(
                $"{turn.Role} · {turn.TimestampUtc.ToLocalTime():HH:mm}",
                NovaSecretRedactor.Redact(turn.Text)));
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
            bool hasKey = provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase) ||
                          !string.IsNullOrWhiteSpace(_settingsService.GetApiKeyForProvider(provider));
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

    private void NavTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tab) SelectTab(tab);
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e) => ApplyTheme(!_darkTheme);
    private void RefreshAll_Click(object sender, RoutedEventArgs e) => RefreshAll();

    private void MemorySearch_Click(object sender, RoutedEventArgs e) => RenderMemories(MemorySearchBox.Text);
    private void MemorySearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) RenderMemories(MemorySearchBox.Text);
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
    }

    private void WsClearKey_Click(object sender, RoutedEventArgs e)
    {
        var provider = SelectedWsProvider();
        _settingsService.SetApiKeyForProvider(provider, string.Empty);
        WsApiKeyBox.Clear();
        SyncProvidersUi();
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
        }
    }
}
