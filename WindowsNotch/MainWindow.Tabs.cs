using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WindowsNotch.Services;

namespace WindowsNotch;

/// <summary>
/// Interactive handlers and dynamic renderers for all 9 Windows Notch tabs
/// (Media, Apps, Shelf, Control, Chats, Search, Activity, Alerts, To-do),
/// Glass Finish switching, HUD triggers, and the Voice Live command bar.
/// </summary>
public partial class MainWindow
{
    private sealed class ChatThreadVm
    {
        public string Platform { get; set; } = string.Empty;
        public string Contact { get; set; } = string.Empty;
        public string ReplyKey { get; set; } = string.Empty;
        public string InstagramSenderId { get; set; } = string.Empty;
        public List<(string Sender, string Text, string Time, bool Outgoing)> Messages { get; } = new();
    }

    private readonly List<ChatThreadVm> _chatThreads = new();
    private int _selectedChatIdx;

    // ========================================================================
    // TAB NAVIGATION
    // ========================================================================
    private void TabButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is string tag)
        {
            SelectTab(tag);
        }
    }

    private void SelectTab(string tab)
    {
        _activeTab = tab;

        var map = new (string Name, UIElement Panel, Button Btn)[]
        {
            ("Media", TabMedia, TabBtnMedia),
            ("Apps", TabApps, TabBtnApps),
            ("Shelf", TabShelf, TabBtnShelf),
            ("Control", PanelControl, TabBtnControl),
            ("Chats", TabChats, TabBtnChats),
            ("Search", TabSearch, TabBtnSearch),
            ("Activity", TabActivity, TabBtnActivity),
            ("Alerts", TabAlerts, TabBtnAlerts),
            ("Todo", TabTodo, TabBtnTodo),
        };

        var activeBg = (Brush)Application.Current.Resources["AccentCyanBgBrush"];
        var activeBorder = (Brush)Application.Current.Resources["AccentBorderBrush"];
        var activeFg = (Brush)Application.Current.Resources["PrimaryInkBrush"];
        var mutedFg = (Brush)Application.Current.Resources["MutedInkBrush"];

        foreach (var item in map)
        {
            bool isActive = string.Equals(item.Name, tab, StringComparison.OrdinalIgnoreCase);
            item.Panel.Visibility = isActive ? Visibility.Visible : Visibility.Collapsed;
            item.Btn.Background = isActive ? activeBg : Brushes.Transparent;
            item.Btn.BorderBrush = isActive ? activeBorder : Brushes.Transparent;
            item.Btn.Foreground = isActive ? activeFg : mutedFg;
            item.Btn.FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal;
        }

        if (tab == "Apps" || tab == "Activity") RefreshOpenAppsAndActivity();
        if (tab == "Shelf") RenderShelfList();
        if (tab == "Chats") RenderChats();
        if (tab == "Alerts") RenderAlertsList();
        if (tab == "Todo") RenderTodoList();
    }

    // ========================================================================
    // 1. MEDIA TAB + COMPACT PILL ALBUM ART & KARAOKE LYRICS ROW
    // ========================================================================
    private void UpdateMediaUi(MediaSessionSnapshot snap)
    {
        bool captionsOn = _settingsStore.Current.LiveCaptionsEnabled;
        MediaSourceText.Text = $"{snap.SourceApp} · {(snap.IsPlaying ? "Playing" : snap.HasSession ? "Paused" : "Idle")}";
        MediaTitleText.Text = snap.Title;
        MediaArtistText.Text = snap.Artist;

        // Compact square album art thumbnail (left of clock) + Media tab art
        PillAlbumArtBorder.Visibility = snap.HasSession ? Visibility.Visible : Visibility.Collapsed;
        PillAlbumArtImage.Source = snap.AlbumArt;
        PillAlbumArtFallback.Visibility = snap.AlbumArt is null ? Visibility.Visible : Visibility.Collapsed;
        MediaTabAlbumArt.Source = snap.AlbumArt;

        _suppressSliderEvents = true;
        MediaProgressSlider.Maximum = Math.Max(30, snap.DurationSeconds);
        MediaProgressSlider.Value = Math.Clamp(snap.PositionSeconds, 0, MediaProgressSlider.Maximum);
        _suppressSliderEvents = false;

        MediaTimeText.Text = $"{FormatSec(snap.PositionSeconds)} / {FormatSec(snap.DurationSeconds)}";
        MediaPlayBtn.Content = snap.IsPlaying ? "⏸ Pause" : "▶ Play";

        if (snap.HasSession && captionsOn)
        {
            _ = _lyricsService.EnsureLoadedAsync(snap.Title, snap.Artist, snap.DurationSeconds);
        }

        var (prevLine, currLine, nextLine, progress) = captionsOn
            ? _lyricsService.GetKaraokeAt(snap.PositionSeconds)
            : (string.Empty, string.Empty, string.Empty, 0.0);

        MediaLyricsStateText.Text = !captionsOn
            ? "Captions · OFF"
            : _lyricsService.IsLoading
                ? "Syncing lyrics..."
                : _lyricsService.StatusNote;

        if (!captionsOn)
        {
            MediaLyricPrevText.Text = string.Empty;
            MediaLyricCurrentText.Text = "Live captions & synced lyrics are paused.";
            MediaLyricNextText.Text = "Click CC Captions to turn automatic sync back ON.";
            MediaCaptionText.Text = "Live Captions: OFF";
        }
        else if (!string.IsNullOrWhiteSpace(currLine))
        {
            MediaLyricPrevText.Text = prevLine;
            MediaLyricCurrentText.Text = currLine;
            MediaLyricNextText.Text = string.IsNullOrWhiteSpace(nextLine)
                ? $"♪ {snap.Title} — {snap.Artist}"
                : nextLine;
            MediaCaptionText.Text = _voiceService.IsSessionActive && !string.IsNullOrWhiteSpace(_liveVoiceCaption)
                ? $"🎤 {_liveVoiceCaption}"
                : $"CC · {currLine}";
        }
        else if (snap.HasSession)
        {
            MediaLyricPrevText.Text = string.Empty;
            MediaLyricCurrentText.Text = $"♪ {snap.Title}";
            MediaLyricNextText.Text = _lyricsService.IsLoading
                ? "Fetching synchronized karaoke lyrics..."
                : $"{snap.Artist} · {snap.SourceApp} live audio active";
            MediaCaptionText.Text = _voiceService.IsSessionActive && !string.IsNullOrWhiteSpace(_liveVoiceCaption)
                ? $"🎤 {_liveVoiceCaption}"
                : $"CC · {snap.SourceApp}: {snap.Title}";
        }
        else
        {
            MediaLyricPrevText.Text = string.Empty;
            MediaLyricCurrentText.Text = "Start playing a song to sync karaoke lyrics automatically.";
            MediaLyricNextText.Text = "Live captions stay ON automatically for songs and Voice Live.";
            MediaCaptionText.Text = _voiceService.IsSessionActive && !string.IsNullOrWhiteSpace(_liveVoiceCaption)
                ? $"🎤 {_liveVoiceCaption}"
                : "Live Captions: ON · Listening for lyrics & voice";
        }

        // Update compact pill karaoke lyrics row (bright active text + dimmed upcoming words)
        bool allowLyricsRow = _state != NotchViewState.Expanded
            && _hudMode is not (ActiveHudMode.PowerCharging or ActiveHudMode.PowerBattery or ActiveHudMode.Usb);

        bool wasVisible = PillLyricsRow.Visibility == Visibility.Visible;
        if (allowLyricsRow && _geminiLiveService.IsActive)
        {
            PillLyricPrefixText.Text = _geminiCaptionPrefix;
            PillLyricPrefixText.Foreground = _geminiCaptionPrefix == "🗣"
                ? (Brush)Application.Current.Resources["AccentCyanBrush"]
                : (Brush)Application.Current.Resources["AccentAmberBrush"];
            PillLyricSungRun.Text = string.IsNullOrWhiteSpace(_geminiLiveCaption)
                ? $"Listening ({_settingsStore.Current.GeminiVoiceName})..."
                : _geminiLiveCaption;
            PillLyricRestRun.Text = string.Empty;
            PillLyricsRow.Visibility = Visibility.Visible;
        }
        else if (allowLyricsRow && _voiceService.IsSessionActive && !string.IsNullOrWhiteSpace(_liveVoiceCaption))
        {
            PillLyricPrefixText.Text = "🗣";
            PillLyricPrefixText.Foreground = (Brush)Application.Current.Resources["AccentCyanBrush"];
            PillLyricSungRun.Text = _liveVoiceCaption;
            PillLyricRestRun.Text = string.Empty;
            PillLyricsRow.Visibility = Visibility.Visible;
        }
        else if (allowLyricsRow && snap.IsPlaying && captionsOn)
        {
            PillLyricPrefixText.Text = "♪";
            PillLyricPrefixText.Foreground = new SolidColorBrush(Color.FromRgb(239, 160, 112));
            var displayLine = !string.IsNullOrWhiteSpace(currLine) ? currLine : $"{snap.Title} — {snap.Artist}";
            int splitIdx = Math.Clamp((int)Math.Round(displayLine.Length * (string.IsNullOrWhiteSpace(currLine) ? 0.55 : progress)), 1, displayLine.Length);
            PillLyricSungRun.Text = displayLine[..splitIdx];
            PillLyricRestRun.Text = splitIdx < displayLine.Length ? displayLine[splitIdx..] : string.Empty;
            PillLyricsRow.Visibility = Visibility.Visible;
        }
        else
        {
            PillLyricsRow.Visibility = Visibility.Collapsed;
        }

        if (wasVisible != (PillLyricsRow.Visibility == Visibility.Visible) && _state != NotchViewState.Expanded)
        {
            ApplyCurrentSurfaceTint();
            AnimateNotchSize(_state == NotchViewState.Peek ? PeekWidth : CollapsedWidth, ComputeTargetPillHeight(_state));
            SyncWindowBounds();
        }

        SyncAdaptiveWorkspaceUi();
    }

    private void UpdateCaptionsButtonUi()
    {
        bool on = _settingsStore.Current.LiveCaptionsEnabled;
        MediaCaptionsBtn.Content = on ? "CC Captions: ON" : "CC Captions: OFF";
        MediaCaptionsBtn.Style = (Style)Application.Current.Resources[on ? "AccentButtonStyle" : "GlassButtonStyle"];
    }

    private void MediaCaptionsToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _settingsStore.Current.LiveCaptionsEnabled = !_settingsStore.Current.LiveCaptionsEnabled;
        _settingsStore.Save();
        UpdateCaptionsButtonUi();
        UpdateMediaUi(_mediaController.Latest);
        ShowSpeechBubble(
            _settingsStore.Current.LiveCaptionsEnabled
                ? "Live captions and synced lyrics are now ON."
                : "Live captions turned OFF.",
            JangoMood.Happy,
            speak: false);
    }

    private void WinLiveCaptions_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Win32Native.ToggleWindowsLiveCaptions();
        ShowSpeechBubble("Toggled Windows Live Captions (Win+Ctrl+L).", JangoMood.Happy, speak: false);
    }

    private void MediaOpenSearch_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SelectTab("Search");
    }

    private static string FormatSec(double sec)
    {
        int s = Math.Max(0, (int)sec);
        return $"{s / 60}:{s % 60:D2}";
    }

    private async void MediaPrev_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _mediaController.PreviousAsync();
    }

    private async void MediaPlayPause_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _mediaController.TogglePlayPauseAsync();
    }

    private async void MediaNext_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _mediaController.NextAsync();
    }

    private DateTimeOffset _lastSeekAtUtc = DateTimeOffset.MinValue;

    private void MediaProgressSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSliderEvents) return;
        MediaTimeText.Text = $"{FormatSec(e.NewValue)} / {FormatSec(MediaProgressSlider.Maximum)}";
        var now = DateTimeOffset.UtcNow;
        if ((now - _lastSeekAtUtc).TotalMilliseconds >= 250)
        {
            _lastSeekAtUtc = now;
            _ = _mediaController.SeekAsync(e.NewValue);
        }
    }

    // ========================================================================
    // 2. APPS TAB & 7. ACTIVITY TAB (Real Live Win32 Open Windows)
    // ========================================================================
    private void AppsRefresh_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        RefreshOpenAppsAndActivity();
    }

    private void ActivityRefresh_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        RefreshOpenAppsAndActivity();
    }

    private int _appsRefreshRunning;

    private void RefreshOpenAppsAndActivity() => _ = RefreshOpenAppsAndActivityAsync();

    private async System.Threading.Tasks.Task RefreshOpenAppsAndActivityAsync()
    {
        if (System.Threading.Interlocked.Exchange(ref _appsRefreshRunning, 1) == 1) return;
        List<OpenAppWindowInfo> windows;
        try
        {
            var selfHwnd = _hwnd;
            windows = await System.Threading.Tasks.Task.Run(() => Win32Native.GetOpenDesktopWindows(selfHwnd));
        }
        catch
        {
            System.Threading.Interlocked.Exchange(ref _appsRefreshRunning, 0);
            return;
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _appsRefreshRunning, 0);
        }

        AppsCountText.Text = $"Open Windows · {windows.Count} active · Click to switch, × to close";
        AppsListPanel.Children.Clear();

        foreach (var w in windows)
        {
            var row = CreateCardBorder(w.IsForeground);
            var dock = new DockPanel();

            var closeBtn = new Button
            {
                Content = "×",
                Style = (Style)Application.Current.Resources["DangerButtonStyle"],
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(8, 0, 0, 0),
                ToolTip = $"Close {w.ProcessName}",
            };
            closeBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                Win32Native.CloseWindow(w.Handle);
                ShowSpeechBubble($"Sent close request to {w.ProcessName}.", JangoMood.Neutral, speak: false);
                RefreshOpenAppsAndActivity();
            };
            DockPanel.SetDock(closeBtn, Dock.Right);
            dock.Children.Add(closeBtn);

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = w.ProcessName + (w.IsForeground ? " · Focused" : ""),
                Foreground = (Brush)Application.Current.Resources["PrimaryInkBrush"],
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
            });
            stack.Children.Add(new TextBlock
            {
                Text = w.Title,
                Foreground = (Brush)Application.Current.Resources["MutedInkBrush"],
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            dock.Children.Add(stack);

            row.Child = dock;
            row.Cursor = Cursors.Hand;
            row.MouseLeftButtonUp += (_, ev) =>
            {
                ev.Handled = true;
                Win32Native.FocusWindow(w.Handle);
                TransitionTo(NotchViewState.Collapsed);
            };
            AppsListPanel.Children.Add(row);
        }

        var tracked = windows.Where(w =>
        {
            var s = $"{w.ProcessName} {w.Title}".ToLowerInvariant();
            return s.Contains("code") || s.Contains("terminal") || s.Contains("powershell") ||
                   s.Contains("cmd") || s.Contains("claude") || s.Contains("chatgpt") || s.Contains("devenv");
        }).ToList();

        ActivityListPanel.Children.Clear();
        ActivitySummaryText.Text = tracked.Count > 0
            ? $"Tracked Coding & AI Sessions · {tracked.Count} active"
            : "No VS Code, Terminal, Claude, or ChatGPT windows open right now";

        _activityService.ActiveSummary = tracked.FirstOrDefault() is { } top
            ? $"{top.ProcessName} · {top.Title}"
            : string.Empty;

        foreach (var job in tracked)
        {
            var card = CreateCardBorder(job.IsForeground);
            var dock = new DockPanel();
            var openBtn = new Button
            {
                Content = "Open App",
                Style = (Style)Application.Current.Resources["AccentButtonStyle"],
                Padding = new Thickness(9, 3, 9, 3),
            };
            openBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                Win32Native.FocusWindow(job.Handle);
            };
            DockPanel.SetDock(openBtn, Dock.Right);
            dock.Children.Add(openBtn);

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = $"{job.ProcessName} · Working",
                Foreground = (Brush)Application.Current.Resources["AccentCyanBrush"],
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
            });
            info.Children.Add(new TextBlock
            {
                Text = job.Title,
                Foreground = (Brush)Application.Current.Resources["PrimaryInkBrush"],
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            dock.Children.Add(info);
            card.Child = dock;
            ActivityListPanel.Children.Add(card);
        }
    }

    // ========================================================================
    // 3. SHELF TAB (Persisted Files, Folders & Snippets)
    // ========================================================================
    private void ShelfPin_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var text = ShelfQuickInput.Text.Trim();
        if (string.IsNullOrEmpty(text)) return;
        _settingsStore.Shelf.Insert(0, new ShelfEntryRecord
        {
            Kind = "text",
            Name = text.Length > 34 ? text[..34] + "..." : text,
            PathOrContent = text,
            AddedAt = DateTime.Now.ToString("HH:mm"),
        });
        _settingsStore.SaveShelf();
        ShelfQuickInput.Clear();
        RenderShelfList();
    }

    private void RenderShelfList()
    {
        ShelfListPanel.Children.Clear();
        if (_settingsStore.Shelf.Count == 0)
        {
            ShelfListPanel.Children.Add(new TextBlock
            {
                Text = "Shelf is empty. Drag any file or folder onto the notch pill to keep it handy.",
                Foreground = (Brush)Application.Current.Resources["MutedInkBrush"],
                FontSize = 11.5,
                Margin = new Thickness(4, 12, 4, 4),
            });
            return;
        }

        foreach (var item in _settingsStore.Shelf.ToList())
        {
            var card = CreateCardBorder(false);
            var dock = new DockPanel();

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var openBtn = new Button
            {
                Content = item.Kind == "text" ? "Copy" : "Open",
                Style = (Style)Application.Current.Resources["GlassButtonStyle"],
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 4, 0),
            };
            openBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                if (item.Kind == "text")
                {
                    Clipboard.SetText(item.PathOrContent);
                    ShowSpeechBubble("Copied snippet to clipboard.", JangoMood.Happy, speak: false);
                }
                else
                {
                    TryShellOpen(item.PathOrContent);
                }
            };
            actions.Children.Add(openBtn);

            if (item.Kind != "text")
            {
                var revealBtn = new Button
                {
                    Content = "Explorer",
                    Style = (Style)Application.Current.Resources["GlassButtonStyle"],
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(0, 0, 4, 0),
                };
                revealBtn.Click += (_, ev) =>
                {
                    ev.Handled = true;
                    try { Process.Start("explorer.exe", $"/select,\"{item.PathOrContent}\""); } catch { }
                };
                actions.Children.Add(revealBtn);
            }

            var delBtn = new Button
            {
                Content = "×",
                Style = (Style)Application.Current.Resources["DangerButtonStyle"],
                Padding = new Thickness(7, 2, 7, 2),
            };
            delBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                _settingsStore.Shelf.RemoveAll(s => s.Id == item.Id);
                _settingsStore.SaveShelf();
                RenderShelfList();
            };
            actions.Children.Add(delBtn);

            DockPanel.SetDock(actions, Dock.Right);
            dock.Children.Add(actions);

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = item.Name,
                Foreground = (Brush)Application.Current.Resources["PrimaryInkBrush"],
                FontWeight = FontWeights.SemiBold,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            info.Children.Add(new TextBlock
            {
                Text = $"{item.Kind.ToUpperInvariant()} · {item.AddedAt} · {item.PathOrContent}",
                Foreground = (Brush)Application.Current.Resources["MutedInkBrush"],
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            dock.Children.Add(info);

            card.Child = dock;
            ShelfListPanel.Children.Add(card);
        }
    }

    // ========================================================================
    // 4. CONTROL TAB (Glass Finish, Roaming Robot, Power, Sliders, Toggles)
    // ========================================================================
    private DateTimeOffset _lastBrightnessAtUtc = DateTimeOffset.MinValue;

    private void InitializeControlTabBindings()
    {
        var cfg = _settingsStore.Current;
        _suppressSliderEvents = true;
        VolumeSlider.Value = cfg.Muted ? 0 : cfg.Volume;
        VolumeValueText.Text = cfg.Muted ? "Mute" : $"{cfg.Volume}%";
        MuteBtn.Content = cfg.Muted ? "🔇" : "🔊";
        BrightnessSlider.Value = Math.Clamp(cfg.Brightness, 10, 100);
        BrightnessValueText.Text = $"{Math.Clamp(cfg.Brightness, 10, 100)}%";
        _suppressSliderEvents = false;
        RefreshControlTilesUi();
    }

    private void UpdateGlassFinishButtonsUi()
    {
        var current = _settingsStore.Current.GlassFinish;
        var active = (Style)Application.Current.Resources["AccentButtonStyle"];
        var idle = (Style)Application.Current.Resources["GlassButtonStyle"];

        FinishFrostedBtn.Style = current == GlassFinish.FrostedDark ? active : idle;
        FinishCrystalBtn.Style = current == GlassFinish.CrystalAcrylic ? active : idle;
        FinishObsidianBtn.Style = current == GlassFinish.ObsidianMatte ? active : idle;
        FinishAuroraBtn.Style = current == GlassFinish.AuroraGlass ? active : idle;
    }

    private void GlassFinish_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is string tag && Enum.TryParse<GlassFinish>(tag, out var parsed))
        {
            _settingsStore.Current.GlassFinish = parsed;
            _settingsStore.Save();
            UpdateGlassFinishButtonsUi();
            ApplyCurrentSurfaceTint();
            ShowSpeechBubble($"Switched glass finish to {parsed}.", JangoMood.Happy, speak: false);
        }
    }

    private void RefreshControlTilesUi()
    {
        var cfg = _settingsStore.Current;
        var activeStyle = (Style)Application.Current.Resources["ToggleTileActiveStyle"];
        var idleStyle = (Style)Application.Current.Resources["ToggleTileStyle"];

        void ApplyTile(Button btn, TextBlock chk, bool on)
        {
            btn.Style = on ? activeStyle : idleStyle;
            chk.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        ApplyTile(TileStartWithWindows, CheckStartWithWindows, cfg.StartWithWindows);
        ApplyTile(TileHandGestures, CheckHandGestures, cfg.HandGesturesEnabled);
        ApplyTile(TileClapControls, CheckClapControls, cfg.ClapControlsEnabled);
        ApplyTile(TileHealthyBreaks, CheckHealthyBreaks, cfg.HealthyBreaksEnabled);
        TileVoiceAssistant.Style = (_settingsStore.HasGeminiApiKey || cfg.TtsVoiceEnabled) ? activeStyle : idleStyle;
        CheckVoiceAssistant.Visibility = Visibility.Visible;
        ApplyTile(TileStandbyPrivacy, CheckStandbyPrivacy, cfg.StandbyPrivacyEnabled);
        ApplyTile(TileHideFullscreen, CheckHideFullscreen, cfg.HideInFullscreen);
        ApplyTile(TileAutoUpdates, CheckAutoUpdates, cfg.AutoUpdatesEnabled);

        ClapSensorBar.Visibility = cfg.ClapControlsEnabled ? Visibility.Visible : Visibility.Collapsed;
        ControlWifiBtn.Content = cfg.WifiEnabled ? "📶 Wi-Fi HUD" : "📶 Wi-Fi Off";
        ControlBtBtn.Content = cfg.BluetoothEnabled ? "ᛒ BT On" : "ᛒ BT Off";

        var accentBtn = (Style)Application.Current.Resources["AccentButtonStyle"];
        var emeraldBtn = (Style)Application.Current.Resources["EmeraldButtonStyle"];
        var glassBtn = (Style)Application.Current.Resources["GlassButtonStyle"];
        if (TileWeatherBackdrop is not null)
        {
            var snap = _weatherService.Latest;
            TileWeatherBackdrop.Style = cfg.WeatherBackdropEnabled ? accentBtn : glassBtn;
            TileWeatherBackdrop.Content = cfg.WeatherBackdropEnabled
                ? $"🌦 {snap.TemperatureC}°C"
                : "🌦 Weather Off";
        }
        if (TileChristmasScene is not null)
        {
            TileChristmasScene.Style = cfg.ChristmasSceneEnabled ? emeraldBtn : glassBtn;
            TileChristmasScene.Content = cfg.ChristmasSceneEnabled
                ? (WeatherService.IsDecember(DateTime.Now) ? "🎄 Christmas ON" : "🎄 Dec Scene")
                : "🎄 Christmas Off";
        }
        UpdateVoiceSetupUi();
        SyncAdaptiveWorkspaceUi();
    }

    private string? _lastAdaptiveApp;
    private string? _lastAdaptiveTitle;

    private void SyncAdaptiveWorkspaceUi(string? activeAppName = null, string? activeWindowTitle = null)
    {
        if (_coreOrchestrator is null) return;
        if (activeAppName is not null) _lastAdaptiveApp = activeAppName;
        if (activeWindowTitle is not null) _lastAdaptiveTitle = activeWindowTitle;

        var cfg = _settingsStore.Current;
        var (_, charging, hasBattery) = _batteryService.Read();
        bool hasActiveTask = _autonomyEngine?.CurrentTask is { } cur &&
                             !NovaPermissionPolicy.IsTerminalStatus(cur.Status) &&
                             cur.Status != AutonomyTaskStatus.Paused;

        _coreOrchestrator.ConfigureAdaptation(cfg.AutoAdaptiveMode, cfg.ManualAdaptiveMode);
        var rec = _coreOrchestrator.SyncContext(
            cfg.PrivacyMode,
            _lastAdaptiveApp,
            _lastAdaptiveTitle,
            unreadMessageCount: 0,
            hasActiveTask: hasActiveTask,
            isFocusOrBreakActive: _privacyWindow is not null,
            onBatteryPower: hasBattery && !charging,
            contextCollectionAuthorized: cfg.ScreenUnderstandingAuthorized || !string.Equals(cfg.PrivacyMode, "Private", StringComparison.OrdinalIgnoreCase),
            isMediaPlaying: _mediaController.IsPlaying,
            mediaTitle: _mediaController.Latest?.Title);

        if (AdaptiveModeCurrentText is not null)
        {
            AdaptiveModeCurrentText.Text = rec.IsManualOverride
                ? $"Adaptive Workspace · {rec.Label} (Pinned)"
                : $"Adaptive Workspace · {rec.Label}";
        }
        if (AdaptiveReasonText is not null)
        {
            AdaptiveReasonText.Text = $"{rec.AdaptationReason} · Continuous Screen Polling: OFF";
        }
        if (AdaptiveAutoBtn is not null)
        {
            AdaptiveAutoBtn.Content = cfg.AutoAdaptiveMode ? "Auto-Adapt: ON" : "Auto-Adapt: OFF";
            AdaptiveAutoBtn.Style = (Style)Application.Current.Resources[cfg.AutoAdaptiveMode ? "AccentButtonStyle" : "GlassButtonStyle"];
        }

        var activeBtnStyle = (Style)Application.Current.Resources["AccentButtonStyle"];
        var idleBtnStyle = (Style)Application.Current.Resources["GlassButtonStyle"];
        var modeButtons = new (Button? Btn, AdaptiveWorkspaceMode Mode)[]
        {
            (AdaptiveModeCodingBtn, AdaptiveWorkspaceMode.Coding),
            (AdaptiveModeCommBtn, AdaptiveWorkspaceMode.Communication),
            (AdaptiveModeStudyBtn, AdaptiveWorkspaceMode.Study),
            (AdaptiveModeProdBtn, AdaptiveWorkspaceMode.Productivity),
            (AdaptiveModeMediaBtn, AdaptiveWorkspaceMode.Media),
            (AdaptiveModeFocusBtn, AdaptiveWorkspaceMode.Focus),
            (AdaptiveModePrivateBtn, AdaptiveWorkspaceMode.PrivacyLockdown),
        };
        foreach (var (btn, m) in modeButtons)
        {
            if (btn is not null)
            {
                btn.Style = rec.Mode == m ? activeBtnStyle : idleBtnStyle;
            }
        }

        RefreshInteractionStatusLabels();
    }

    private void SetNovaInteractionState(NovaInteractionState next)
    {
        _interactionState = next;
        RefreshInteractionStatusLabels();
    }

    private void RefreshInteractionStatusLabels()
    {
        var modeLabel = _coreOrchestrator?.CurrentRecommendation.Label ?? "Productivity";
        var stateLabel = _interactionState switch
        {
            NovaInteractionState.Listening => "Listening",
            NovaInteractionState.Thinking => "Thinking",
            NovaInteractionState.Speaking => "Speaking",
            _ => "Idle",
        };

        if (NovaPrivacyBadgeText is not null && NovaPrivacyBadgeBorder is not null)
        {
            var rawPrivacy = _settingsStore?.Current.PrivacyMode ?? "Private";
            var isPrivate = string.Equals(rawPrivacy, "Private", StringComparison.OrdinalIgnoreCase);
            var isAssistant = string.Equals(rawPrivacy, "Assistant", StringComparison.OrdinalIgnoreCase);
            NovaPrivacyBadgeText.Text = isPrivate
                ? "Privacy: Private"
                : isAssistant
                    ? "Privacy: Assistant"
                    : "Privacy: Context";
            NovaPrivacyBadgeText.Foreground = (Brush)Application.Current.Resources[
                isPrivate ? "AccentRoseBrush" : isAssistant ? "AccentEmeraldBrush" : "AccentCyanBrush"];
            NovaPrivacyBadgeBorder.Background = new SolidColorBrush(
                isPrivate ? Color.FromArgb(0x26, 0xF4, 0x3F, 0x5E)
                : isAssistant ? Color.FromArgb(0x24, 0x34, 0xD3, 0x99)
                : Color.FromArgb(0x24, 0x38, 0xBD, 0xF8));
            NovaPrivacyBadgeBorder.BorderBrush = new SolidColorBrush(
                isPrivate ? Color.FromArgb(0x55, 0xF4, 0x3F, 0x5E)
                : isAssistant ? Color.FromArgb(0x55, 0x34, 0xD3, 0x99)
                : Color.FromArgb(0x55, 0x38, 0xBD, 0xF8));
        }

        if (NovaInteractionBadgeText is not null)
        {
            NovaInteractionBadgeText.Text = $"{stateLabel} · {modeLabel}";
            NovaInteractionBadgeText.Foreground = (Brush)Application.Current.Resources[
                _interactionState switch
                {
                    NovaInteractionState.Listening => "AccentEmeraldBrush",
                    NovaInteractionState.Thinking => "AccentAmberBrush",
                    NovaInteractionState.Speaking => "AccentCyanBrush",
                    _ => "AccentCyanBrush",
                }];
        }

        if (PrimaryStatusText is not null && string.IsNullOrEmpty(_pendingPowerAction))
        {
            if (_interactionState != NovaInteractionState.Idle)
            {
                PrimaryStatusText.Text = stateLabel;
                PrimaryStatusText.Visibility = Visibility.Visible;
            }
            else if (modeLabel is "Focus" or "Private" or "Coding")
            {
                PrimaryStatusText.Text = modeLabel;
                PrimaryStatusText.Visibility = Visibility.Visible;
            }
            else
            {
                PrimaryStatusText.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void CancelActiveAiCommand()
    {
        if (_aiCommandCts is not null)
        {
            try { _aiCommandCts.Cancel(); } catch { }
            try { _aiCommandCts.Dispose(); } catch { }
            _aiCommandCts = null;
        }
        if (CommandCancelBtn is not null) CommandCancelBtn.Visibility = Visibility.Collapsed;
        if (CommandAskBtn is not null) CommandAskBtn.IsEnabled = true;
        if (_interactionState == NovaInteractionState.Thinking)
        {
            SetNovaInteractionState(NovaInteractionState.Idle);
        }
    }

    private void CommandCancel_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        CancelActiveAiCommand();
        ShowSpeechBubble("AI request cancelled.", JangoMood.Neutral, speak: false);
    }

    private void AdaptiveAutoToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var cfg = _settingsStore.Current;
        cfg.AutoAdaptiveMode = !cfg.AutoAdaptiveMode;
        if (cfg.AutoAdaptiveMode)
        {
            cfg.ManualAdaptiveMode = null;
        }
        else if (string.IsNullOrWhiteSpace(cfg.ManualAdaptiveMode))
        {
            cfg.ManualAdaptiveMode = (_coreOrchestrator?.CurrentRecommendation.Mode ?? AdaptiveWorkspaceMode.Productivity) switch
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
        _settingsStore.Save();
        SyncAdaptiveWorkspaceUi();
    }

    private void AdaptiveModeSelect_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button btn || btn.Tag is not string modeTag) return;
        var cfg = _settingsStore.Current;
        cfg.ManualAdaptiveMode = modeTag;
        if (string.Equals(modeTag, "privacy_lockdown", StringComparison.OrdinalIgnoreCase))
        {
            CancelActiveAiCommand();
        }
        _settingsStore.Save();
        SyncAdaptiveWorkspaceUi();
        ShowSpeechBubble($"Workspace pinned to {_coreOrchestrator?.CurrentRecommendation.Label ?? modeTag}.", JangoMood.Happy, speak: false);
    }

    private void ControlTile_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button btn || btn.Tag is not string key) return;

        var cfg = _settingsStore.Current;
        switch (key)
        {
            case "StartWithWindows":
                cfg.StartWithWindows = !cfg.StartWithWindows;
                Win32Native.SetStartWithWindows(cfg.StartWithWindows);
                break;
            case "HandGesturesEnabled":
                cfg.HandGesturesEnabled = !cfg.HandGesturesEnabled;
                if (cfg.HandGesturesEnabled) _gestureService.ResumeAfterUnlock();
                else _gestureService.PauseForLock();
                break;
            case "ClapControlsEnabled":
                cfg.ClapControlsEnabled = !cfg.ClapControlsEnabled;
                if (cfg.ClapControlsEnabled) _clapService.ResumeAfterUnlock();
                else _clapService.PauseForLock();
                break;
            case "HealthyBreaksEnabled":
                cfg.HealthyBreaksEnabled = !cfg.HealthyBreaksEnabled;
                break;
            case "TtsVoiceEnabled":
                cfg.TtsVoiceEnabled = !cfg.TtsVoiceEnabled;
                cfg.VoiceAssistantEnabled = cfg.TtsVoiceEnabled;
                break;
            case "StandbyPrivacyEnabled":
                cfg.StandbyPrivacyEnabled = !cfg.StandbyPrivacyEnabled;
                break;
            case "HideInFullscreen":
                cfg.HideInFullscreen = !cfg.HideInFullscreen;
                break;
            case "AutoUpdatesEnabled":
                cfg.AutoUpdatesEnabled = !cfg.AutoUpdatesEnabled;
                break;
            case "WeatherBackdropEnabled":
                cfg.WeatherBackdropEnabled = !cfg.WeatherBackdropEnabled;
                if (cfg.WeatherBackdropEnabled)
                {
                    _ = System.Threading.Tasks.Task.Run(() => _weatherService.RefreshAsync());
                }
                ShowSpeechBubble(
                    cfg.WeatherBackdropEnabled
                        ? "Live weather backdrop turned on for Privacy, Standby & Break."
                        : "Weather backdrop turned off.",
                    JangoMood.Happy,
                    speak: false);
                break;
            case "ChristmasSceneEnabled":
                cfg.ChristmasSceneEnabled = !cfg.ChristmasSceneEnabled;
                UpdateSeasonalDecorations();
                ShowSpeechBubble(
                    cfg.ChristmasSceneEnabled
                        ? "December Christmas scene & Santa hat enabled!"
                        : "Christmas scene turned off.",
                    JangoMood.Happy,
                    speak: false);
                break;
        }

        _settingsStore.Save();
        RefreshControlTilesUi();
    }

    private void LockPc_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Win32Native.LockWorkStation();
    }

    private void SleepPc_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Win32Native.PutPcToSleep();
    }

    private void RestartCountdown_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        StartPowerCountdown("restart");
    }

    private void ShutdownCountdown_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        StartPowerCountdown("shutdown");
    }

    private void StartPowerCountdown(string action)
    {
        _pendingPowerAction = action;
        _powerCountdownSec = 10;
        PowerCountdownText.Text = $"{(action == "restart" ? "Restarting Windows" : "Shutting down Windows")} in 10s";
        PowerCountdownBanner.Visibility = Visibility.Visible;
        ShowSpeechBubble($"Scheduled {action} in 10 seconds. Cancel anytime.", JangoMood.Surprised, speak: true, userInitiated: true);
    }

    private void CancelCountdown_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _pendingPowerAction = null;
        PowerCountdownBanner.Visibility = Visibility.Collapsed;
        PrimaryStatusText.Visibility = Visibility.Collapsed;
        ShowSpeechBubble("Power countdown cancelled.", JangoMood.Happy, speak: true, userInitiated: true);
    }

    private static void ExecuteConfirmedPowerAction(string action)
    {
        try
        {
            var flag = action == "restart" ? "/r /t 0" : "/s /t 0";
            Process.Start(new ProcessStartInfo("shutdown.exe", flag) { CreateNoWindow = true, UseShellExecute = false });
        }
        catch { }
    }

    private void StartBreakNow_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        LaunchHealthyBreakOverlay();
    }

    private void PrivacyScreen_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        TogglePrivacyScreen();
    }

    private void CameraPreview_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        bool open = CameraCalibrationPanel.Visibility != Visibility.Visible;
        CameraCalibrationPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        CameraPreviewBtn.Content = open ? "📷 Close Camera" : "📷 Camera Preview";
        CameraPreviewBtn.Style = (Style)Application.Current.Resources[open ? "AccentButtonStyle" : "GlassButtonStyle"];
    }

    private void GestureFist_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ShowSpeechBubble("Closed fist gesture calibrated → Locks PC when active.", JangoMood.Surprised, speak: true, userInitiated: true);
    }

    private void GesturePalm_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        StartPowerCountdown("restart");
    }

    private void GestureCancel_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (!string.IsNullOrEmpty(_pendingPowerAction))
        {
            _pendingPowerAction = null;
            PowerCountdownBanner.Visibility = Visibility.Collapsed;
            PrimaryStatusText.Visibility = Visibility.Collapsed;
            ShowSpeechBubble("Hold gesture detected — countdown cancelled!", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else
        {
            ShowSpeechBubble("Hold gesture ready to cancel any active countdown.", JangoMood.Happy, speak: false);
        }
    }

    private async void ControlWifi_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var ssid = await _networkService.GetActiveWifiNameAsync(_settingsStore.Current.LastWifiName);
        _settingsStore.Current.LastWifiName = ssid;
        _settingsStore.Save();
        TransitionTo(NotchViewState.Collapsed);
        ShowWifiHud(ssid);
    }

    private void ControlBt_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        TryShellOpen("ms-settings:bluetooth");
    }

    private void MuteToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _settingsStore.Current.Muted = !_settingsStore.Current.Muted;
        _settingsStore.Save();
        MuteBtn.Content = _settingsStore.Current.Muted ? "🔇" : "🔊";
        VolumeValueText.Text = _settingsStore.Current.Muted ? "Mute" : $"{_settingsStore.Current.Volume}%";
        Win32Native.SendVirtualKey(Win32Native.VkVolumeMute);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSliderEvents || VolumeValueText is null) return;
        int next = (int)Math.Round(e.NewValue);
        int prev = _settingsStore.Current.Volume;
        _settingsStore.Current.Volume = next;
        _settingsStore.Current.Muted = false;
        MuteBtn.Content = "🔊";
        VolumeValueText.Text = $"{next}%";
        if (next > prev) Win32Native.SendVirtualKey(Win32Native.VkVolumeUp);
        else if (next < prev) Win32Native.SendVirtualKey(Win32Native.VkVolumeDown);
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSliderEvents || BrightnessValueText is null) return;
        int next = Math.Clamp((int)Math.Round(e.NewValue), 10, 100);
        _settingsStore.Current.Brightness = next;
        BrightnessValueText.Text = $"{next}%";
        var now = DateTimeOffset.UtcNow;
        if ((now - _lastBrightnessAtUtc).TotalMilliseconds >= 300)
        {
            _lastBrightnessAtUtc = now;
            _settingsStore.Save();
            Win32Native.SetScreenBrightness(next);
        }
    }

    private void TestDoubleClap_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ClapLevelFill.Width = 42;
        _clapService.TriggerManual(ClapActionKind.DoubleClap);
    }

    private void TestTripleClap_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ClapLevelFill.Width = 48;
        _clapService.TriggerManual(ClapActionKind.TripleClap);
    }

    private void TestQuadClap_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ClapLevelFill.Width = 50;
        _clapService.TriggerManual(ClapActionKind.QuadClap);
    }

    private void OnClapDetected(ClapActionKind kind)
    {
        Dispatcher.BeginInvoke(async () =>
        {
            if (_geminiLiveService.IsSpeaking || _voiceService.IsSpeakingNow) return;

            switch (kind)
            {
                case ClapActionKind.DoubleClap:
                    if (!string.IsNullOrEmpty(_pendingPowerAction))
                    {
                        _pendingPowerAction = null;
                        PowerCountdownBanner.Visibility = Visibility.Collapsed;
                        PrimaryStatusText.Visibility = Visibility.Collapsed;
                        ShowSpeechBubble("Double clap detected — countdown cancelled!", JangoMood.Happy, speak: true, userInitiated: true);
                    }
                    else
                    {
                        ShowSpeechBubble("Double clap calibrated: locks PC or cancels countdown.", JangoMood.Surprised, speak: true, userInitiated: true);
                    }
                    break;
                case ClapActionKind.TripleClap:
                    StartPowerCountdown("restart");
                    break;
                case ClapActionKind.QuadClap:
                    if (_settingsStore.HasGeminiApiKey)
                    {
                        await ToggleTalkWithNotchAsync();
                    }
                    else
                    {
                        _settingsStore.Current.TtsVoiceEnabled = !_settingsStore.Current.TtsVoiceEnabled;
                        _settingsStore.Current.VoiceAssistantEnabled = _settingsStore.Current.TtsVoiceEnabled;
                        _settingsStore.Save();
                        UpdateVoiceSetupUi();
                        ShowSpeechBubble(
                            _settingsStore.Current.TtsVoiceEnabled
                                ? "4 claps: Speaking voice turned ON."
                                : "4 claps: Speaking voice turned OFF.",
                            JangoMood.Happy,
                            speak: _settingsStore.Current.TtsVoiceEnabled,
                            userInitiated: true);
                    }
                    break;
            }
        });
    }

    // ========================================================================
    // GEMINI LIVE VOICE SETUP (CONTROL VOICE CHIP) & TALK WITH THE NOTCH
    // ========================================================================
    private void UpdateVoiceSetupUi()
    {
        var cfg = _settingsStore.Current;
        bool hasKey = _settingsStore.HasGeminiApiKey;
        string voice = string.IsNullOrWhiteSpace(cfg.GeminiVoiceName) ? "Kore" : cfg.GeminiVoiceName;

        if (VoiceChipLabelText is not null)
        {
            VoiceChipLabelText.Text = hasKey ? $"🎙 Voice · {voice}" : "🎙 Voice Setup";
        }
        if (VoiceKeyStatusText is not null)
        {
            VoiceKeyStatusText.Text = hasKey
                ? $"Gemini key encrypted on this PC · Voice: {voice} · 4 claps starts/stops Talk"
                : "No Gemini key saved · 4 claps toggles speaking voice on/off";
            VoiceKeyStatusText.Foreground = (Brush)Application.Current.Resources[hasKey ? "AccentEmeraldBrush" : "MutedInkBrush"];
        }
        if (TtsVoiceToggleBtn is not null)
        {
            TtsVoiceToggleBtn.Content = cfg.TtsVoiceEnabled ? "Speaking Voice: ON" : "Speaking Voice: OFF";
            TtsVoiceToggleBtn.Style = (Style)Application.Current.Resources[cfg.TtsVoiceEnabled ? "AccentButtonStyle" : "GlassButtonStyle"];
        }
        if (TestClap4Btn is not null)
        {
            TestClap4Btn.Content = hasKey ? "4 Claps (Talk)" : "4 Claps (Voice)";
        }

        var active = (Style)Application.Current.Resources["AccentButtonStyle"];
        var idle = (Style)Application.Current.Resources["GlassButtonStyle"];
        if (VoiceKoreBtn is not null) VoiceKoreBtn.Style = voice.Equals("Kore", StringComparison.OrdinalIgnoreCase) ? active : idle;
        if (VoicePuckBtn is not null) VoicePuckBtn.Style = voice.Equals("Puck", StringComparison.OrdinalIgnoreCase) ? active : idle;
        if (VoiceAoedeBtn is not null) VoiceAoedeBtn.Style = voice.Equals("Aoede", StringComparison.OrdinalIgnoreCase) ? active : idle;
        if (VoiceCharonBtn is not null) VoiceCharonBtn.Style = voice.Equals("Charon", StringComparison.OrdinalIgnoreCase) ? active : idle;
        if (VoiceFenrirBtn is not null) VoiceFenrirBtn.Style = voice.Equals("Fenrir", StringComparison.OrdinalIgnoreCase) ? active : idle;
        if (VoiceZephyrBtn is not null) VoiceZephyrBtn.Style = voice.Equals("Zephyr", StringComparison.OrdinalIgnoreCase) ? active : idle;

        var botName = _profileMemoryService?.Profile.AssistantName ?? "Notch";
        if (WakeWordToggleBtn is not null)
        {
            WakeWordToggleBtn.Content = cfg.WakeWordEnabled ? $"👋 Hey {botName}: ON" : $"👋 Hey {botName}: OFF";
            WakeWordToggleBtn.Style = cfg.WakeWordEnabled ? active : idle;
        }
        if (ProactiveChatToggleBtn is not null)
        {
            ProactiveChatToggleBtn.Content = cfg.ProactiveChatsEnabled ? "💬 Proactive Chats: ON" : "💬 Proactive Chats: OFF";
            ProactiveChatToggleBtn.Style = cfg.ProactiveChatsEnabled ? active : idle;
        }
        if (TodoTalkToggleBtn is not null)
        {
            TodoTalkToggleBtn.Content = cfg.TalkOnDueTodoEnabled
                ? "⏰ Talk to me when a to-do is due: ON"
                : "⏰ Talk to me when a to-do is due: OFF";
            TodoTalkToggleBtn.Style = cfg.TalkOnDueTodoEnabled ? active : idle;
        }
        if (InstagramTokenStatusText is not null)
        {
            bool hasIg = _settingsStore.HasInstagramToken;
            InstagramTokenStatusText.Text = hasIg
                ? "Instagram Business/Creator token encrypted locally · Polling DMs into Chats tab"
                : "Instagram Business/Creator access token (optional · instagram_business_basic + instagram_business_manage_messages)";
            InstagramTokenStatusText.Foreground = (Brush)Application.Current.Resources[hasIg ? "AccentEmeraldBrush" : "MutedInkBrush"];
        }
        if (ProfileMemorySummaryText is not null && _profileMemoryService is not null)
        {
            var p = _profileMemoryService.Profile;
            var who = string.IsNullOrWhiteSpace(p.UserName) ? "Not introduced yet" : $"User: {p.UserName}";
            ProfileMemorySummaryText.Text =
                $"{who} · Bot: {p.AssistantName} · {_profileMemoryService.Exchanges.Count}/300 chats · {_profileMemoryService.LongTermNotes.Count} notes · {_contactsService?.Contacts.Count ?? 0} contacts (local PC only)";
        }
        SyncAiProviderManagerUi();
    }

    private void VoiceSetupChip_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        bool open = VoiceSetupPanel.Visibility != Visibility.Visible;
        VoiceSetupPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        UpdateVoiceSetupUi();
    }

    private void TtsVoiceToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _settingsStore.Current.TtsVoiceEnabled = !_settingsStore.Current.TtsVoiceEnabled;
        _settingsStore.Current.VoiceAssistantEnabled = _settingsStore.Current.TtsVoiceEnabled;
        _settingsStore.Save();
        UpdateVoiceSetupUi();
    }

    private void GeminiVoiceSelect_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is string voice)
        {
            _settingsStore.Current.GeminiVoiceName = voice;
            _settingsStore.Save();
            UpdateVoiceSetupUi();
            ShowSpeechBubble($"Gemini Live voice set to {voice}.", JangoMood.Happy, speak: false);
        }
    }

    private bool _syncingAiProviderUi;

    private string GetSelectedAiProviderTag()
    {
        if (AiProviderCombo?.SelectedItem is ComboBoxItem item && item.Tag is string tag && !string.IsNullOrWhiteSpace(tag))
        {
            return tag;
        }
        return string.IsNullOrWhiteSpace(_settingsStore.Current.AiProvider) ? "Gemini" : _settingsStore.Current.AiProvider;
    }

    private void SyncAiProviderManagerUi()
    {
        if (AiProviderCombo is null || AiModelCombo is null) return;
        _syncingAiProviderUi = true;
        try
        {
            var provider = string.IsNullOrWhiteSpace(_settingsStore.Current.AiProvider) ? "Gemini" : _settingsStore.Current.AiProvider;
            foreach (var obj in AiProviderCombo.Items)
            {
                if (obj is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), provider, StringComparison.OrdinalIgnoreCase))
                {
                    AiProviderCombo.SelectedItem = ci;
                    break;
                }
            }

            var defaults = NovaPhase3IntelligenceService.GetDefaultModelsForProvider(provider);
            var currentModel = string.IsNullOrWhiteSpace(_settingsStore.Current.AiModel) ? defaults[0] : _settingsStore.Current.AiModel;
            AiModelCombo.Items.Clear();
            foreach (var m in defaults) AiModelCombo.Items.Add(m);
            if (!defaults.Any(d => d.Equals(currentModel, StringComparison.OrdinalIgnoreCase)))
            {
                AiModelCombo.Items.Add(currentModel);
            }
            AiModelCombo.Text = currentModel;

            if (AiProviderStatusText is not null)
            {
                bool hasProviderKey = provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrWhiteSpace(_settingsStore.GetDecryptedProviderKey(provider));
                AiProviderStatusText.Text = hasProviderKey
                    ? $"Provider: {provider} · Model: {currentModel} · Encrypted key ready"
                    : $"Provider: {provider} · Model: {currentModel} · Enter API key below & click Save Encrypted";
                AiProviderStatusText.Foreground = (Brush)Application.Current.Resources[hasProviderKey ? "AccentEmeraldBrush" : "MutedInkBrush"];
            }
        }
        finally
        {
            _syncingAiProviderUi = false;
        }
    }

    private void AiProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingAiProviderUi || _settingsStore is null) return;
        var provider = GetSelectedAiProviderTag();
        var defaults = NovaPhase3IntelligenceService.GetDefaultModelsForProvider(provider);
        _settingsStore.Current.AiProvider = provider;
        _settingsStore.Current.AiModel = defaults[0];
        _settingsStore.Save();
        SyncAiProviderManagerUi();
    }

    private void AiModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingAiProviderUi || _settingsStore is null) return;
        var model = AiModelCombo?.SelectedItem?.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(model)) return;
        _settingsStore.Current.AiModel = model;
        _settingsStore.Save();
        SyncAiProviderManagerUi();
    }

    private async void RefreshAiModels_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var provider = GetSelectedAiProviderTag();
        if (!provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            SyncAiProviderManagerUi();
            if (AiProviderStatusText is not null)
            {
                AiProviderStatusText.Text = $"Loaded default models for {provider}. Dynamic discovery is supported for Google Gemini.";
            }
            return;
        }

        if (RefreshAiModelsBtn is not null) RefreshAiModelsBtn.IsEnabled = false;
        if (AiProviderStatusText is not null) AiProviderStatusText.Text = "Querying available Google Gemini models...";
        try
        {
            var (ok, models, msg) = await _phase3Service.ListGeminiModelsAsync();
            _syncingAiProviderUi = true;
            try
            {
                if (AiModelCombo is not null)
                {
                    var prev = AiModelCombo.Text?.Trim();
                    AiModelCombo.Items.Clear();
                    foreach (var m in models) AiModelCombo.Items.Add(m);
                    AiModelCombo.Text = !string.IsNullOrWhiteSpace(prev) && models.Contains(prev, StringComparer.OrdinalIgnoreCase)
                        ? prev
                        : models[0];
                    _settingsStore.Current.AiModel = AiModelCombo.Text;
                    _settingsStore.Save();
                }
            }
            finally
            {
                _syncingAiProviderUi = false;
            }
            if (AiProviderStatusText is not null)
            {
                AiProviderStatusText.Text = msg;
                AiProviderStatusText.Foreground = (Brush)Application.Current.Resources[ok ? "AccentEmeraldBrush" : "MutedInkBrush"];
            }
        }
        finally
        {
            if (RefreshAiModelsBtn is not null) RefreshAiModelsBtn.IsEnabled = true;
        }
    }

    private async void TestAiConnection_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var provider = GetSelectedAiProviderTag();
        var model = AiModelCombo?.Text?.Trim();
        if (string.IsNullOrWhiteSpace(model))
        {
            model = NovaPhase3IntelligenceService.GetDefaultModelsForProvider(provider)[0];
        }
        _settingsStore.Current.AiProvider = provider;
        _settingsStore.Current.AiModel = model;
        _settingsStore.Save();

        if (TestAiConnectionBtn is not null) TestAiConnectionBtn.IsEnabled = false;
        if (AiProviderStatusText is not null) AiProviderStatusText.Text = $"Testing {provider} ({model})...";
        try
        {
            var outcome = await _phase3Service.TestProviderConnectionAsync(provider, model);
            if (AiProviderStatusText is not null)
            {
                AiProviderStatusText.Text = outcome.Ok
                    ? $"✓ {provider} ({outcome.Model}): {outcome.Message}"
                    : $"✗ {provider} ({model}): {outcome.Message}";
                AiProviderStatusText.Foreground = (Brush)Application.Current.Resources[outcome.Ok ? "AccentEmeraldBrush" : "AccentRoseBrush"];
            }
            ShowSpeechBubble(
                outcome.Ok ? $"{provider} connected ({outcome.LatencyMs} ms)." : outcome.Message,
                outcome.Ok ? JangoMood.Happy : JangoMood.Sad,
                speak: false);
        }
        finally
        {
            if (TestAiConnectionBtn is not null) TestAiConnectionBtn.IsEnabled = true;
        }
    }

    private void SaveGeminiKey_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var provider = GetSelectedAiProviderTag();
        var key = GeminiApiKeyInput.Password?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
        {
            ShowSpeechBubble($"Paste your {provider} API key first.", JangoMood.Sad, speak: false);
            return;
        }
        _settingsStore.SetProviderKey(provider, key);
        _settingsStore.Current.AiProvider = provider;
        if (AiModelCombo is not null && !string.IsNullOrWhiteSpace(AiModelCombo.Text))
        {
            _settingsStore.Current.AiModel = AiModelCombo.Text.Trim();
        }
        _settingsStore.Save();
        GeminiApiKeyInput.Clear();
        UpdateVoiceSetupUi();
        SyncAiProviderManagerUi();
        ShowSpeechBubble($"{provider} API key encrypted on this PC via DPAPI! Click Test Connection to verify.", JangoMood.Happy, speak: true, userInitiated: true);
    }

    private void ClearGeminiKey_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var provider = GetSelectedAiProviderTag();
        _settingsStore.SetProviderKey(provider, string.Empty);
        GeminiApiKeyInput.Clear();
        UpdateVoiceSetupUi();
        SyncAiProviderManagerUi();
        ShowSpeechBubble($"Removed saved {provider} API key from this PC.", JangoMood.Neutral, speak: false);
    }

    private void OpenAiStudioKey_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        TryShellOpen("https://aistudio.google.com/apikey");
    }

    private void WakeWordToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _settingsStore.Current.WakeWordEnabled = !_settingsStore.Current.WakeWordEnabled;
        _settingsStore.Save();
        _wakeWordService.StartOrUpdate(_profileMemoryService.Profile.AssistantName, _settingsStore.Current.WakeWordEnabled);
        UpdateVoiceSetupUi();
    }

    private void ProactiveChatToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _settingsStore.Current.ProactiveChatsEnabled = !_settingsStore.Current.ProactiveChatsEnabled;
        _settingsStore.Save();
        UpdateVoiceSetupUi();
    }

    private void TodoTalkToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _settingsStore.Current.TalkOnDueTodoEnabled = !_settingsStore.Current.TalkOnDueTodoEnabled;
        _settingsStore.Save();
        UpdateVoiceSetupUi();
    }

    private void SaveInstagramToken_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var tok = InstagramTokenInput.Password?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tok))
        {
            ShowSpeechBubble("Paste your Meta Instagram Business/Creator access token first.", JangoMood.Sad, speak: false);
            return;
        }
        _settingsStore.SetInstagramToken(tok);
        InstagramTokenInput.Clear();
        UpdateVoiceSetupUi();
        _ = PollInstagramDmsIntoChatsAsync();
        ShowSpeechBubble("Instagram access token encrypted locally on this PC.", JangoMood.Happy, speak: false);
    }

    private void ClearInstagramToken_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _settingsStore.SetInstagramToken(string.Empty);
        InstagramTokenInput.Clear();
        UpdateVoiceSetupUi();
        ShowSpeechBubble("Cleared saved Instagram access token.", JangoMood.Neutral, speak: false);
    }

    private void ForgetMemory_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _profileMemoryService.ForgetAllConversations();
        UpdateVoiceSetupUi();
        ShowSpeechBubble("Cleared talk-memory.json and talk-notes.json from this PC.", JangoMood.Neutral, speak: false);
    }

    private void UpdatePhoneLinkUi()
    {
        if (TilePhoneLink is not null)
        {
            if (_phoneLinkService.IsLinked)
            {
                var bat = _phoneLinkService.PhoneBatteryPercent.HasValue
                    ? $" · {_phoneLinkService.PhoneBatteryPercent}%{(_phoneLinkService.PhoneCharging ? "⚡" : "")}"
                    : " · Linked";
                TilePhoneLink.Content = $"📱 Phone{bat}";
                TilePhoneLink.Style = (Style)Application.Current.Resources["EmeraldButtonStyle"];
            }
            else
            {
                TilePhoneLink.Content = "📱 Phone · Pair";
                TilePhoneLink.Style = (Style)Application.Current.Resources["GlassButtonStyle"];
            }
        }
        if (PhonePairingCodeText is not null)
        {
            PhonePairingCodeText.Text = _phoneLinkService.PairingCode;
        }
        if (PhoneStatusText is not null)
        {
            PhoneStatusText.Text = _phoneLinkService.IsLinked
                ? $"Linked to {_phoneLinkService.PairedDeviceName} · Battery: {(_phoneLinkService.PhoneBatteryPercent.HasValue ? _phoneLinkService.PhoneBatteryPercent + "%" : "waiting")}"
                : "Not linked · In Notch Island (Android) tap Link with your PC → Find my PC, then enter the 6-digit code";
        }
        if (PhoneLanInfoText is not null)
        {
            PhoneLanInfoText.Text = $"Private LAN only ({_phoneLinkService.LocalLanAddress}:{PhoneLinkService.LocalHttpPort}) · Zero internet relay · Phone files land in Downloads\\From phone";
        }
    }

    private void PhoneSetupChip_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        PhoneSetupPanel.Visibility = PhoneSetupPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        UpdatePhoneLinkUi();
    }

    private void PhoneRegenCode_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _phoneLinkService.RegeneratePairingCode();
        UpdatePhoneLinkUi();
    }

    private void PhoneFind_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var (_, msg) = _phoneLinkService.FindMyPhone(30);
        ShowSpeechBubble(msg, JangoMood.Happy, speak: false);
    }

    private void PhoneSendFile_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        string? candidate = null;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                if (files.Count > 0) candidate = files[0];
            }
            else if (Clipboard.ContainsText())
            {
                var txt = Clipboard.GetText().Trim();
                if (txt.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    txt.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                    File.Exists(txt))
                {
                    candidate = txt;
                }
            }
        }
        catch { }

        if (string.IsNullOrWhiteSpace(candidate) && _settingsStore.Shelf.Count > 0)
        {
            candidate = _settingsStore.Shelf[0].PathOrContent;
        }

        if (string.IsNullOrWhiteSpace(candidate))
        {
            ShowSpeechBubble("Copy a file or link (or drop a file on Shelf) then click Send File/Link.", JangoMood.Neutral, speak: false);
            return;
        }

        var (_, msg) = _phoneLinkService.SendFileOrLinkToPhone(candidate);
        ShowSpeechBubble(msg, JangoMood.Happy, speak: false);
    }

    private void PhoneUnlink_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _phoneLinkService.Unlink();
        _settingsStore.SetPhoneLinkPairing(string.Empty, string.Empty);
        UpdatePhoneLinkUi();
        ShowSpeechBubble("Unlinked phone from this PC.", JangoMood.Neutral, speak: false);
    }

    private void UpdateWatchScreenUi()
    {
        if (TileWatchScreen is null) return;
        TileWatchScreen.Content = _screenWatcher.IsWatching ? "👀 Watching · Stop" : "👀 Watch Screen";
        TileWatchScreen.Style = (Style)Application.Current.Resources[
            _screenWatcher.IsWatching ? "AccentButtonStyle" : "GlassButtonStyle"];
    }

    private void WatchScreenChip_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_screenWatcher.IsWatching)
        {
            _screenWatcher.Stop(notify: true);
            UpdateWatchScreenUi();
            ShowSpeechBubble("Stopped watching your screen.", JangoMood.Neutral, speak: false);
            return;
        }

        var (ok, msg) = _screenWatcher.Start(
            "code or homework",
            60,
            () => _settingsStore.GetDecryptedGeminiApiKey(),
            () => _isSystemLocked);
        UpdateWatchScreenUi();
        ShowSpeechBubble(msg, ok ? JangoMood.Happy : JangoMood.Sad, speak: false);
    }

    private void OnWatchFindingDetected(WatchFinding finding)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_geminiLiveService.IsActive)
            {
                _ = _geminiLiveService.InjectPromptAsync(
                    $"Watch & Help just noticed a clear error on the user's screen: {finding.Message} Mention it briefly and clearly right now.");
            }
            else
            {
                PushDropletAlert($"Watch & Help · {finding.Category}", finding.Message, "WATCH & HELP", null, AlertAppKind.System);
                ShowSpeechBubble(finding.Message, JangoMood.Surprised, speak: _settingsStore.Current.TtsVoiceEnabled);
            }
        });
    }

    private void OnPhoneNotificationReceived(PhoneNotificationPayload payload)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var appLower = payload.AppName.ToLowerInvariant();
            var kind = appLower.Contains("whatsapp") ? AlertAppKind.WhatsApp
                : appLower.Contains("slack") ? AlertAppKind.Slack
                : appLower.Contains("mail") ? AlertAppKind.Mail
                : AlertAppKind.System;
            PushDropletAlert(payload.Sender, payload.Message, payload.AppName.ToUpperInvariant(), null, kind);

            // Mirror chat apps straight into the Chats tab so user can reply through the phone's own Reply action
            if (appLower.Contains("whatsapp") || appLower.Contains("instagram") ||
                appLower.Contains("telegram") || appLower.Contains("messenger") ||
                appLower.Contains("slack") || appLower.Contains("sms") ||
                !string.IsNullOrWhiteSpace(payload.ReplyKey))
            {
                UpsertChatThread(
                    ContactsAndMessagingService.NormalizePlatform(payload.AppName),
                    payload.Sender,
                    payload.Message,
                    payload.Timestamp,
                    payload.ReplyKey,
                    string.Empty);
            }
        });
    }

    private void UpsertChatThread(
        string platform,
        string sender,
        string text,
        string time,
        string replyKey,
        string instagramSenderId)
    {
        var thread = _chatThreads.FirstOrDefault(t =>
            string.Equals(t.Platform, platform, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(t.Contact, sender, StringComparison.OrdinalIgnoreCase));
        if (thread is null)
        {
            thread = new ChatThreadVm { Platform = platform, Contact = sender };
            _chatThreads.Insert(0, thread);
        }
        if (!string.IsNullOrWhiteSpace(replyKey)) thread.ReplyKey = replyKey;
        if (!string.IsNullOrWhiteSpace(instagramSenderId)) thread.InstagramSenderId = instagramSenderId;
        if (!thread.Messages.Any(m => m.Text == text && !m.Outgoing))
        {
            thread.Messages.Add((sender, text, time, false));
        }
        RenderChats();
    }

    private async System.Threading.Tasks.Task PollInstagramDmsIntoChatsAsync()
    {
        var token = _settingsStore.GetDecryptedInstagramToken();
        if (string.IsNullOrWhiteSpace(token)) return;
        var msgs = await _contactsService.PollInstagramBusinessDmsAsync(token);
        if (msgs.Count == 0) return;

        await Dispatcher.InvokeAsync(() =>
        {
            foreach (var dm in msgs)
            {
                UpsertChatThread("Instagram", dm.SenderName, dm.Text, dm.Timestamp, string.Empty, dm.SenderId);
            }
        });
    }

    private async System.Threading.Tasks.Task TriggerProactiveCheckInAsync()
    {
        var apiKey = _settingsStore.GetDecryptedGeminiApiKey();
        if (string.IsNullOrWhiteSpace(apiKey)) return;
        string starter = await _profileMemoryService.BuildProactiveStarterAsync(apiKey);
        _profileMemoryService.MarkProactiveChatSent(DateTime.Now);

        await Dispatcher.InvokeAsync(() =>
        {
            if (_isSystemLocked || _isFullscreenAppActive || _mediaController.IsPlaying || _geminiLiveService.IsActive)
                return;
            _ = StartTalkWithNotchAsync(
                $"Start a brief warm proactive chat right now by sharing this naturally with the user and inviting them to chat: {starter}");
        });
    }

    private string BuildGeminiLiveContextSummary()
    {
        var (pct, charging, _) = _batteryService.Read();
        int openTodos = _settingsStore.Todos.Count(t => !t.Completed);
        string phoneInfo = _phoneLinkService.IsLinked
            ? $"{_phoneLinkService.PairedDeviceName} ({(_phoneLinkService.PhoneBatteryPercent.HasValue ? _phoneLinkService.PhoneBatteryPercent + "%" : "linked")})"
            : "not linked";
        string pcSnap =
            $"Time {DateTime.Now:HH:mm}, PC Battery {pct}% ({(charging ? "charging" : "on battery")}), " +
            $"Phone: {phoneInfo}, Volume {_settingsStore.Current.Volume}%, Brightness {_settingsStore.Current.Brightness}%, " +
            $"Media: {(_mediaController.IsPlaying ? _mediaController.Latest.Title : "none")}, Pending tasks: {openTodos}, " +
            $"Watch mode: {(_screenWatcher.IsWatching ? "ON (" + _screenWatcher.WatchGoal + ")" : "OFF")}.";

        return $"{_profileMemoryService.BuildPersonalizationContextBlock()}\nLive PC snapshot: {pcSnap}";
    }

    private async void HeaderVoiceMic_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await ToggleTalkWithNotchAsync();
    }

    private async System.Threading.Tasks.Task ToggleTalkWithNotchAsync()
    {
        if (_geminiLiveService.IsActive)
        {
            await _geminiLiveService.StopAsync("Conversation ended.");
            return;
        }
        await StartTalkWithNotchAsync();
    }

    private async System.Threading.Tasks.Task StartTalkWithNotchAsync(string? initialPrompt = null)
    {
        var apiKey = _settingsStore.GetDecryptedGeminiApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            TransitionTo(NotchViewState.Expanded);
            SelectTab("Control");
            VoiceSetupPanel.Visibility = Visibility.Visible;
            UpdateVoiceSetupUi();
            GeminiApiKeyInput.Focus();
            ShowSpeechBubble(
                "Add your Gemini API key in Voice Setup to talk live with Gemini (stored encrypted on this PC only).",
                JangoMood.Happy,
                speak: true,
                userInitiated: true);
            return;
        }

        if (_voiceService.IsSessionActive)
        {
            await _voiceService.StopListeningAsync();
        }
        _voiceService.StopSpeaking();
        _wakeWordService.PauseForLiveSession();

        string ctx = BuildGeminiLiveContextSummary();

        _geminiCaptionPrefix = "✨";
        _geminiLiveCaption = $"Connecting ({_settingsStore.Current.GeminiVoiceName})...";
        UpdateMediaUi(_mediaController.Latest);

        var (started, msg) = await _geminiLiveService.StartAsync(
            apiKey,
            _settingsStore.Current.GeminiVoiceName,
            ctx,
            initialPrompt);
        if (!started)
        {
            _geminiLiveCaption = string.Empty;
            _wakeWordService.ResumeAfterLiveSession();
            UpdateMediaUi(_mediaController.Latest);
            ShowSpeechBubble(msg, JangoMood.Sad, speak: false);
        }
    }

    private void OnGeminiLiveStatusChanged(string status)
    {
        Dispatcher.BeginInvoke(() =>
        {
            bool live = status is "connecting" or "live" or "speaking";
            HeaderVoiceMicBtn.Content = status switch
            {
                "connecting" => "⏳",
                "speaking" => "⏹",
                "live" => "⏹",
                _ => "🎙",
            };
            HeaderVoiceMicBtn.Style = (Style)Application.Current.Resources[
                status == "speaking" ? "EmeraldButtonStyle"
                : live ? "DangerButtonStyle"
                : "GlassButtonStyle"];
            HeaderVoiceMicBtn.ToolTip = live
                ? "Stop Talk with the Notch (Ctrl+Alt+T or 4 claps)"
                : "Talk with the Notch (Gemini Live · Ctrl+Alt+T or 4 claps)";

            VoiceLiveBtn.Content = status switch
            {
                "connecting" => "🎙 Connecting...",
                "speaking" => "⏹ Notch Speaking",
                "live" => "⏹ End Talk",
                _ => "🎤 Voice Live",
            };
            VoiceLiveBtn.Style = (Style)Application.Current.Resources[live ? "DangerButtonStyle" : "GlassButtonStyle"];

            if (status == "speaking")
            {
                SetJangoMood(JangoMood.Happy);
                SetNovaInteractionState(NovaInteractionState.Speaking);
            }
            else if (status == "live" || status == "connecting")
            {
                SetNovaInteractionState(NovaInteractionState.Listening);
            }
            else if (status == "disconnected")
            {
                _geminiLiveCaption = string.Empty;
                _wakeWordService.ResumeAfterLiveSession();
                SetNovaInteractionState(NovaInteractionState.Idle);
            }
            UpdateMediaUi(_mediaController.Latest);
        });
    }

    private void OnGeminiLiveUserCaption(string text)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _geminiCaptionPrefix = "🗣";
            _geminiLiveCaption = text.Trim();
            MediaCaptionText.Text = $"🗣 {_geminiLiveCaption}";
            _profileMemoryService.RecordExchange("user", _geminiLiveCaption);
            UpdateMediaUi(_mediaController.Latest);
        });
    }

    private void OnGeminiLiveNotchCaption(string text)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _geminiCaptionPrefix = "✨";
            _geminiLiveCaption = text.Trim();
            MediaCaptionText.Text = $"✨ {_geminiLiveCaption}";
            _profileMemoryService.RecordExchange("notch", _geminiLiveCaption);
            UpdateMediaUi(_mediaController.Latest);
        });
    }

    private void OnGeminiLiveSessionEnded(string reason)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _geminiLiveCaption = string.Empty;
            UpdateMediaUi(_mediaController.Latest);
            UpdateVoiceSetupUi();
            ShowSpeechBubble(reason, JangoMood.Neutral, speak: false);
        });
    }

    private void OnGeminiLiveError(string error)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _geminiLiveCaption = string.Empty;
            UpdateMediaUi(_mediaController.Latest);
            ShowSpeechBubble(error, JangoMood.Sad, speak: false);
        });
    }

    private async System.Threading.Tasks.Task<string> ExecuteGeminiLiveToolAsync(GeminiLiveToolCall call)
    {
        var op = Dispatcher.InvokeAsync<System.Threading.Tasks.Task<string>>(async () =>
        {
            switch (call.Name)
            {
                case "set_volume":
                {
                    bool? mute = call.Args["mute"]?.GetValue<bool>();
                    int? level = call.Args["level"]?.GetValue<int>();
                    if (mute.HasValue)
                    {
                        _settingsStore.Current.Muted = mute.Value;
                        Win32Native.SendVirtualKey(Win32Native.VkVolumeMute);
                    }
                    if (level.HasValue)
                    {
                        int next = Math.Clamp(level.Value, 0, 100);
                        int prev = _settingsStore.Current.Volume;
                        _settingsStore.Current.Volume = next;
                        _settingsStore.Current.Muted = next == 0;
                        int steps = Math.Clamp(Math.Abs(next - prev) / 4, 1, 12);
                        byte vk = next >= prev ? Win32Native.VkVolumeUp : Win32Native.VkVolumeDown;
                        for (int i = 0; i < steps; i++) Win32Native.SendVirtualKey(vk);
                    }
                    _settingsStore.Save();
                    InitializeControlTabBindings();
                    ShowVolumeHud(_settingsStore.Current.Volume, _settingsStore.Current.Muted);
                    return _settingsStore.Current.Muted ? "Volume muted." : $"Volume set to {_settingsStore.Current.Volume}%.";
                }
                case "set_brightness":
                {
                    int lvl = Math.Clamp(call.Args["level"]?.GetValue<int>() ?? 80, 10, 100);
                    _settingsStore.Current.Brightness = lvl;
                    _settingsStore.Save();
                    InitializeControlTabBindings();
                    Win32Native.SetScreenBrightness(lvl);
                    return $"Screen brightness set to {lvl}%.";
                }
                case "play_music":
                {
                    var q = (call.Args["query"]?.GetValue<string>() ?? string.Empty).Trim();
                    if (!string.IsNullOrWhiteSpace(q))
                    {
                        SearchQueryInput.Text = q;
                        RunMusicSearch();
                        // Duck slightly while talking together so user voice remains clearly above lyrics
                        if (_settingsStore.Current.DuckMediaDuringSpeech && _settingsStore.Current.Volume > 38)
                        {
                            Win32Native.SendVirtualKey(Win32Native.VkVolumeDown);
                            Win32Native.SendVirtualKey(Win32Native.VkVolumeDown);
                        }
                        return $"Playing {q}. Chat is staying open — just say 'stop it', 'next song', or keep talking.";
                    }
                    _ = _mediaController.TogglePlayPauseAsync();
                    return "Resumed playback while keeping chat open.";
                }
                case "control_media":
                {
                    var act = (call.Args["action"]?.GetValue<string>() ?? "play_pause").ToLowerInvariant();
                    if (act.Contains("next")) _ = _mediaController.NextAsync();
                    else if (act.Contains("prev")) _ = _mediaController.PreviousAsync();
                    else _ = _mediaController.TogglePlayPauseAsync();
                    return $"Executed media action: {act}.";
                }
                case "watch_screen":
                {
                    var act = (call.Args["action"]?.GetValue<string>() ?? "start").ToLowerInvariant();
                    if (act == "stop")
                    {
                        _screenWatcher.Stop(notify: true);
                        UpdateWatchScreenUi();
                        return "Stopped watching your screen.";
                    }
                    var goal = call.Args["goal"]?.GetValue<string>() ?? "coding or homework";
                    int mins = call.Args["duration_minutes"]?.GetValue<int>() ?? 60;
                    var (_, wMsg) = _screenWatcher.Start(goal, mins, () => _settingsStore.GetDecryptedGeminiApiKey(), () => _isSystemLocked);
                    UpdateWatchScreenUi();
                    return wMsg;
                }
                case "find_my_phone":
                {
                    int sec = call.Args["duration_seconds"]?.GetValue<int>() ?? 30;
                    var (_, pMsg) = _phoneLinkService.FindMyPhone(sec);
                    return pMsg;
                }
                case "send_to_phone":
                {
                    var target = call.Args["target"]?.GetValue<string>() ?? string.Empty;
                    var (_, sMsg) = _phoneLinkService.SendFileOrLinkToPhone(target);
                    return sMsg;
                }
                case "save_contact_nickname":
                {
                    var nick = call.Args["nickname"]?.GetValue<string>() ?? string.Empty;
                    var full = call.Args["full_name"]?.GetValue<string>() ?? nick;
                    var plat = call.Args["platform"]?.GetValue<string>() ?? "WhatsApp";
                    var handle = call.Args["handle_or_phone"]?.GetValue<string>() ?? string.Empty;
                    var saved = _contactsService.SaveNickname(nick, full, plat, handle);
                    UpdateVoiceSetupUi();
                    return $"Saved locally: {saved.Nickname} = {saved.FullName} on {saved.Platform}.";
                }
                case "draft_message":
                {
                    var recipient = call.Args["recipient"]?.GetValue<string>() ?? string.Empty;
                    var message = call.Args["message"]?.GetValue<string>() ?? string.Empty;
                    var plat = call.Args["platform"]?.GetValue<string>();
                    var resolved = _contactsService.ResolveContact(recipient, plat);
                    var thread = _chatThreads.FirstOrDefault(t =>
                        t.Contact.Equals(recipient, StringComparison.OrdinalIgnoreCase) ||
                        (resolved is not null && t.Contact.Equals(resolved.FullName, StringComparison.OrdinalIgnoreCase)));
                    return _contactsService.StageDraft(
                        recipient,
                        message,
                        plat,
                        thread?.ReplyKey,
                        thread?.InstagramSenderId);
                }
                case "update_message_draft":
                {
                    var revised = call.Args["message"]?.GetValue<string>() ?? string.Empty;
                    return _contactsService.UpdateDraftText(revised);
                }
                case "confirm_send_message":
                {
                    bool yes = call.Args["confirm"]?.GetValue<bool>() ?? false;
                    if (!yes)
                    {
                        _contactsService.CancelDraft();
                        return "Cancelled message draft — nothing was sent.";
                    }
                    var (_, sendOutcome) = await _contactsService.ConfirmAndSendActiveDraftAsync(
                        _phoneLinkService,
                        _settingsStore.GetDecryptedInstagramToken());
                    return sendOutcome;
                }
                case "read_latest_messages":
                {
                    var contactQuery = call.Args["contact"]?.GetValue<string>()?.Trim();
                    if (!string.IsNullOrWhiteSpace(contactQuery))
                    {
                        var resolved = _contactsService.ResolveContact(contactQuery);
                        var match = _chatThreads.FirstOrDefault(t =>
                            t.Contact.Contains(contactQuery, StringComparison.OrdinalIgnoreCase) ||
                            (resolved is not null && t.Contact.Contains(resolved.FullName, StringComparison.OrdinalIgnoreCase)));
                        if (match is null || match.Messages.Count == 0)
                            return $"No recent messages from {contactQuery}.";
                        var latest = match.Messages.TakeLast(2).Select(m => $"{m.Sender} ({m.Time}): {m.Text}");
                        return $"{match.Contact} on {match.Platform}: {string.Join(" | ", latest)}";
                    }
                    if (_chatThreads.Count == 0) return "No recent messages in your Chats tab.";
                    var summary = _chatThreads.Take(4).Select(t =>
                    {
                        var last = t.Messages.LastOrDefault();
                        return $"{t.Contact} ({t.Platform}): {last.Text}";
                    });
                    return "Latest messages: " + string.Join(" ; ", summary);
                }
                case "write_document":
                {
                    var fileName = call.Args["file_name"]?.GetValue<string>() ?? "Document.docx";
                    var content = call.Args["content"]?.GetValue<string>() ?? string.Empty;
                    var loc = call.Args["location"]?.GetValue<string>() ?? "Documents";
                    bool overwrite = call.Args["allow_overwrite"]?.GetValue<bool>() ?? false;
                    var (ok, savedPath, wMsg) = DocumentWriterService.WriteDocument(fileName, content, loc, overwrite);
                    if (ok)
                    {
                        PushDropletAlert("File Saved", wMsg, "WRITER", null, AlertAppKind.System);
                    }
                    return ok ? $"{wMsg} Full path: {savedPath}" : wMsg;
                }
                case "update_user_profile":
                {
                    var uName = call.Args["user_name"]?.GetValue<string>();
                    var aName = call.Args["assistant_name"]?.GetValue<string>();
                    var hobbiesCsv = call.Args["hobbies"]?.GetValue<string>();
                    var hobbies = string.IsNullOrWhiteSpace(hobbiesCsv)
                        ? null
                        : hobbiesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    _profileMemoryService.UpdateProfile(uName, aName, hobbies);
                    _wakeWordService.StartOrUpdate(_profileMemoryService.Profile.AssistantName, _settingsStore.Current.WakeWordEnabled);
                    UpdateVoiceSetupUi();
                    return $"Saved locally in profile.json (User: {_profileMemoryService.Profile.UserName}, Assistant: {_profileMemoryService.Profile.AssistantName}).";
                }
                case "save_long_term_note":
                {
                    var noteText = call.Args["note"]?.GetValue<string>() ?? string.Empty;
                    var dueHint = call.Args["due_hint"]?.GetValue<string>();
                    var saved = _profileMemoryService.AddLongTermNote(noteText, dueHint);
                    UpdateVoiceSetupUi();
                    return $"Saved long-term note: {saved.Note}.";
                }
                case "complete_long_term_note":
                {
                    var q = call.Args["query"]?.GetValue<string>() ?? string.Empty;
                    bool removed = _profileMemoryService.CompleteAndRemoveNote(q);
                    UpdateVoiceSetupUi();
                    return removed ? $"Removed finished note matching '{q}'." : $"No active note matched '{q}'.";
                }
                case "search_past_chats":
                {
                    var q = call.Args["query"]?.GetValue<string>() ?? string.Empty;
                    var hits = _profileMemoryService.SearchPastChats(q, 6);
                    if (hits.Count == 0) return $"No past exchanges matched '{q}'.";
                    return string.Join(" | ", hits.Select(h => $"[{h.Timestamp}] {h.Speaker}: {h.Text}"));
                }
                case "forget_conversations":
                {
                    bool ok = call.Args["confirm"]?.GetValue<bool>() ?? true;
                    if (ok)
                    {
                        _profileMemoryService.ForgetAllConversations();
                        UpdateVoiceSetupUi();
                        return "Cleared talk-memory.json and talk-notes.json from this PC.";
                    }
                    return "Kept your conversation memory intact.";
                }
                case "add_todo":
                {
                    var rawTitle = call.Args["title"]?.GetValue<string>() ?? "New reminder";
                    var parsed = _todoService.Parse(rawTitle, DateTimeOffset.Now);
                    _settingsStore.Todos.Insert(0, new TodoItemRecord
                    {
                        Title = parsed.Title,
                        DueAt = parsed.DueAt,
                        DueLabel = parsed.DueLabel,
                        Completed = false,
                    });
                    _settingsStore.SaveTodos();
                    RenderTodoList();
                    return $"Added reminder: {parsed.Title} ({parsed.DueLabel}).";
                }
                case "open_app":
                {
                    var appName = (call.Args["name"]?.GetValue<string>() ?? string.Empty).Trim();
                    var profile = call.Args["profile"]?.GetValue<string>()?.Trim();
                    var url = call.Args["url"]?.GetValue<string>()?.Trim();
                    if (!string.IsNullOrWhiteSpace(profile) ||
                        ((appName.Contains("chrome", StringComparison.OrdinalIgnoreCase) || appName.Contains("edge", StringComparison.OrdinalIgnoreCase)) && !string.IsNullOrWhiteSpace(url)))
                    {
                        var browser = appName.Contains("edge", StringComparison.OrdinalIgnoreCase) ? BrowserKind.Edge : BrowserKind.Chrome;
                        var res = await Task.Run(() => _appManager.LaunchBrowserWithProfile(browser, profile ?? _settingsStore.Current.DefaultChromeProfile, url));
                        return res.Message;
                    }
                    var appRes = await Task.Run(() => _appManager.LaunchOrFocusApp(appName));
                    return appRes.Message;
                }
                case "browser_chat_copilot":
                {
                    var instruction = (call.Args["instruction"]?.GetValue<string>() ?? string.Empty).Trim();
                    var plan = CommandParser.ParseActionPlan(instruction, _settingsStore.Current.DefaultChromeProfile);
                    if (!plan.HasActionSteps)
                    {
                        return "Tell me which browser profile, platform, and contact to check.";
                    }
                    _ = ExecuteActionPlanAsync(plan);
                    return $"Running workflow: {plan.Summary}. Any drafted reply will wait for your approval before sending.";
                }
                case "switch_tab":
                {
                    var tab = call.Args["tab"]?.GetValue<string>() ?? "Media";
                    TransitionTo(NotchViewState.Expanded);
                    SelectTab(tab);
                    return $"Opened {tab} tab.";
                }
                case "control_power":
                {
                    var act = (call.Args["action"]?.GetValue<string>() ?? string.Empty).ToLowerInvariant();
                    if (act == "lock") { Win32Native.LockWorkStation(); return "Locking Windows."; }
                    if (act == "sleep") { Win32Native.PutPcToSleep(); return "Putting PC to sleep."; }
                    if (act == "restart" || act == "shutdown")
                    {
                        return "Restart and shut down are deliberately disabled for voice — please use the Notch buttons or hand/clap gestures.";
                    }
                    if (act == "cancel")
                    {
                        _pendingPowerAction = null;
                        PowerCountdownBanner.Visibility = Visibility.Collapsed;
                        PrimaryStatusText.Visibility = Visibility.Collapsed;
                        return "Cancelled power countdown.";
                    }
                    return "Unknown power command.";
                }
                case "toggle_roaming":
                {
                    bool roam = call.Args["roam"]?.GetValue<bool>() ?? !_settingsStore.Current.CompanionRoaming;
                    if (roam) LaunchOrRestoreRoamingCompanion();
                    else DockRoamingCompanion();
                    return roam ? "3D robot companion is now roaming." : "3D robot companion docked back into Notch.";
                }
                case "start_break":
                {
                    LaunchHealthyBreakOverlay();
                    return "Started healthy break overlay.";
                }
                case "open_privacy_standby":
                {
                    TogglePrivacyScreen();
                    return "Toggled Privacy Standby screen.";
                }
                case "get_system_status":
                {
                    var (pct, charging, _) = _batteryService.Read();
                    int openTodos = _settingsStore.Todos.Count(t => !t.Completed);
                    string phoneBat = _phoneLinkService.IsLinked && _phoneLinkService.PhoneBatteryPercent.HasValue
                        ? $", phone battery {_phoneLinkService.PhoneBatteryPercent}%"
                        : "";
                    return $"Time {DateTime.Now:h:mm tt}, PC battery {pct}% ({(charging ? "charging" : "on battery")}){phoneBat}, volume {_settingsStore.Current.Volume}%, pending tasks {openTodos}.";
                }
                default:
                    return $"Action {call.Name} acknowledged.";
            }
        });
        return await (await op.Task);
    }

    private bool _syncingUpdateUi;

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (UpdateCenterPanel is not null)
        {
            UpdateCenterPanel.Visibility = Visibility.Visible;
        }
        await RunUpdateCheckAsync(forceRefresh: true);
    }

    private void UpdateCenterToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (UpdateCenterPanel is null) return;
        UpdateCenterPanel.Visibility = UpdateCenterPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (UpdateCenterPanel.Visibility == Visibility.Visible && _novaUpdateService is not null)
        {
            RenderUpdateCenterUi(_novaUpdateService.Current);
        }
    }

    private async void UpdateCheckNow_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await RunUpdateCheckAsync(forceRefresh: true);
    }

    private async System.Threading.Tasks.Task RunUpdateCheckAsync(bool forceRefresh)
    {
        if (_novaUpdateService is null) return;
        if (UpdateCheckNowBtn is not null) UpdateCheckNowBtn.IsEnabled = false;
        try
        {
            var snap = await _novaUpdateService.CheckForUpdatesAsync(forceRefresh);
            RenderUpdateCenterUi(snap);
            if (snap.State == NovaUpdateState.UpdateAvailable)
            {
                PushDropletAlert("Update Available", $"WindowsNotch v{snap.AvailableVersion} verified on GitHub Releases.", "UPDATER");
            }
            else if (snap.State == NovaUpdateState.UpToDate)
            {
                PushDropletAlert("Up to Date", $"WindowsNotch v{snap.InstalledVersion} is the latest release.", "UPDATER");
            }
        }
        finally
        {
            if (UpdateCheckNowBtn is not null) UpdateCheckNowBtn.IsEnabled = true;
        }
    }

    private async void UpdateDownload_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_novaUpdateService is null) return;
        if (UpdateDownloadBtn is not null) UpdateDownloadBtn.IsEnabled = false;
        try
        {
            var snap = await _novaUpdateService.DownloadAndStageAsync();
            RenderUpdateCenterUi(snap);
            if (snap.State == NovaUpdateState.AwaitingInstallation)
            {
                PushDropletAlert("Update Verified", $"v{snap.AvailableVersion} passed SHA-256 & safety checks. Click Install & Restart when ready.", "UPDATER");
            }
        }
        finally
        {
            if (UpdateDownloadBtn is not null && _novaUpdateService.Current.State == NovaUpdateState.UpdateAvailable)
            {
                UpdateDownloadBtn.IsEnabled = true;
            }
        }
    }

    private void UpdateInstallRestart_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_novaUpdateService is null) return;

        var targetVer = _novaUpdateService.Current.AvailableVersion ?? "latest";
        if (_settingsStore.Current.AskBeforeInstallUpdate)
        {
            var confirm = MessageBox.Show(
                $"Install verified WindowsNotch v{targetVer} and restart now?\n\n" +
                "Your settings, DPAPI API credentials, approved memory, to-dos, and task history will be preserved, " +
                "and a rollback backup of your current version will be created automatically.",
                "Confirm NOVA-AI Update",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }
        }

        _novaUpdateService.LaunchInstallerAndRestart(
            userConfirmed: true,
            saveStateAndShutdown: () =>
            {
                _settingsStore.Save();
                _settingsStore.SaveTodos();
                _settingsStore.SaveShelf();
                Application.Current.Shutdown();
            });
    }

    private void UpdateChannelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingUpdateUi || _settingsStore is null) return;
        if (UpdateChannelCombo?.SelectedItem is ComboBoxItem ci && ci.Tag is string tag)
        {
            _settingsStore.Current.UpdateChannel = NovaUpdateService.NormalizeChannel(tag);
            _settingsStore.Save();
            if (_novaUpdateService is not null) RenderUpdateCenterUi(_novaUpdateService.Current);
        }
    }

    private void UpdatePolicyToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button btn || btn.Tag is not string key) return;
        switch (key)
        {
            case "AutoUpdatesEnabled":
                _settingsStore.Current.AutoUpdatesEnabled = !_settingsStore.Current.AutoUpdatesEnabled;
                _settingsStore.Current.ManualUpdatesOnly = !_settingsStore.Current.AutoUpdatesEnabled;
                break;
            case "NotifyOnUpdateAvailable":
                _settingsStore.Current.NotifyOnUpdateAvailable = !_settingsStore.Current.NotifyOnUpdateAvailable;
                break;
            case "AskBeforeDownloadUpdate":
                _settingsStore.Current.AskBeforeDownloadUpdate = !_settingsStore.Current.AskBeforeDownloadUpdate;
                break;
            case "AskBeforeInstallUpdate":
                _settingsStore.Current.AskBeforeInstallUpdate = !_settingsStore.Current.AskBeforeInstallUpdate;
                break;
            case "RequireSignedUpdates":
                _settingsStore.Current.RequireSignedUpdates = !_settingsStore.Current.RequireSignedUpdates;
                break;
        }
        _settingsStore.Save();
        if (_novaUpdateService is not null) RenderUpdateCenterUi(_novaUpdateService.Current);
    }

    private void RenderUpdateCenterUi(NovaUpdateSnapshot snap)
    {
        if (UpdateStateBadgeText is null) return;
        _syncingUpdateUi = true;
        try
        {
            UpdateStateBadgeText.Text = snap.State.ToString();
            UpdateInstalledVersionText.Text = $"Installed: v{snap.InstalledVersion}";
            UpdateLatestVersionText.Text = string.IsNullOrWhiteSpace(snap.AvailableVersion)
                ? "Latest: —"
                : $"Latest: v{snap.AvailableVersion} ({snap.AvailableChannel})";
            UpdateLastCheckedText.Text = snap.LastCheckedUtc.HasValue
                ? $"Last check: {snap.LastCheckedUtc.Value.ToLocalTime():HH:mm}"
                : "Last check: Never";

            if (CheckUpdateBtn is not null)
            {
                CheckUpdateBtn.Content = snap.State == NovaUpdateState.UpdateAvailable
                    ? $"⬇ Update v{snap.AvailableVersion}"
                    : $"v{snap.InstalledVersion} · Updates";
            }

            UpdateDownloadProgressBar.Value = snap.DownloadProgress;
            UpdateVerifyProgressBar.Value = snap.VerificationProgress;
            UpdateInstallProgressBar.Value = snap.InstallProgress;
            UpdateDownloadPctText.Text = $"Download: {snap.DownloadProgress}%";
            UpdateVerifyPctText.Text = snap.Sha256Verified ? "Verify (SHA-256 ✓): 100%" : $"Verify (SHA-256): {snap.VerificationProgress}%";
            UpdateInstallPctText.Text = $"Install: {snap.InstallProgress}%";

            UpdateStatusMessageText.Text = !string.IsNullOrWhiteSpace(snap.ErrorMessage)
                ? snap.ErrorMessage
                : snap.StatusMessage;
            UpdateStatusMessageText.Foreground = (Brush)Application.Current.Resources[
                !string.IsNullOrWhiteSpace(snap.ErrorMessage) ? "AccentRoseBrush" :
                snap.State is NovaUpdateState.Completed or NovaUpdateState.AwaitingInstallation ? "AccentEmeraldBrush" :
                "SecondaryInkBrush"];

            if (!string.IsNullOrWhiteSpace(snap.ReleaseNotes))
            {
                UpdateReleaseNotesText.Text = snap.ReleaseNotes;
            }

            UpdateDownloadBtn.IsEnabled = snap.State == NovaUpdateState.UpdateAvailable;
            UpdateInstallRestartBtn.Visibility = snap.State == NovaUpdateState.AwaitingInstallation
                ? Visibility.Visible
                : Visibility.Collapsed;

            var activeChannel = NovaUpdateService.NormalizeChannel(_settingsStore.Current.UpdateChannel);
            foreach (var obj in UpdateChannelCombo.Items)
            {
                if (obj is ComboBoxItem ci && string.Equals(ci.Tag?.ToString(), activeChannel, StringComparison.OrdinalIgnoreCase))
                {
                    UpdateChannelCombo.SelectedItem = ci;
                    break;
                }
            }

            var accentStyle = (Style)Application.Current.Resources["AccentButtonStyle"];
            var glassStyle = (Style)Application.Current.Resources["GlassButtonStyle"];
            PolicyAutoCheckBtn.Content = $"Auto-Check: {(_settingsStore.Current.AutoUpdatesEnabled ? "ON" : "OFF")}";
            PolicyAutoCheckBtn.Style = _settingsStore.Current.AutoUpdatesEnabled ? accentStyle : glassStyle;
            PolicyNotifyBtn.Content = $"Notify: {(_settingsStore.Current.NotifyOnUpdateAvailable ? "ON" : "OFF")}";
            PolicyNotifyBtn.Style = _settingsStore.Current.NotifyOnUpdateAvailable ? accentStyle : glassStyle;
            PolicyAskDownloadBtn.Content = $"Ask Download: {(_settingsStore.Current.AskBeforeDownloadUpdate ? "ON" : "OFF")}";
            PolicyAskDownloadBtn.Style = _settingsStore.Current.AskBeforeDownloadUpdate ? accentStyle : glassStyle;
            PolicyAskInstallBtn.Content = $"Ask Install: {(_settingsStore.Current.AskBeforeInstallUpdate ? "ON" : "OFF")}";
            PolicyAskInstallBtn.Style = _settingsStore.Current.AskBeforeInstallUpdate ? accentStyle : glassStyle;
            PolicyRequireSignedBtn.Content = $"Require Signed: {(_settingsStore.Current.RequireSignedUpdates ? "ON" : "OFF")}";
            PolicyRequireSignedBtn.Style = _settingsStore.Current.RequireSignedUpdates ? accentStyle : glassStyle;
        }
        finally
        {
            _syncingUpdateUi = false;
        }
    }

    // ========================================================================
    // 5. CHATS TAB
    // ========================================================================
    private void InitializeChatsSeed()
    {
        if (_chatThreads.Count > 0) return;
        var t1 = new ChatThreadVm { Platform = "WhatsApp", Contact = "Ana" };
        t1.Messages.Add(("Ana", "Are you coming tonight? We're at the usual place 🍕", "19:45", false));
        _chatThreads.Add(t1);

        var t2 = new ChatThreadVm { Platform = "Slack", Contact = "#design" };
        t2.Messages.Add(("Mia", "New mockups for the island are up!", "19:42", false));
        _chatThreads.Add(t2);

        var t3 = new ChatThreadVm { Platform = "Telegram", Contact = "Core Eng" };
        t3.Messages.Add(("Core Eng", "v3.5.1 Talk with the Notch (Gemini Live) & roaming 3D robot ready.", "19:30", false));
        _chatThreads.Add(t3);
    }

    private void RenderChats()
    {
        ChatsThreadPanel.Children.Clear();
        for (int i = 0; i < _chatThreads.Count; i++)
        {
            int idx = i;
            var th = _chatThreads[i];
            var card = CreateCardBorder(idx == _selectedChatIdx);
            card.Cursor = Cursors.Hand;
            card.MouseLeftButtonUp += (_, ev) =>
            {
                ev.Handled = true;
                _selectedChatIdx = idx;
                RenderChats();
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = th.Contact,
                Foreground = (Brush)Application.Current.Resources["PrimaryInkBrush"],
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
            });
            sp.Children.Add(new TextBlock
            {
                Text = $"{th.Platform} · {th.Messages.LastOrDefault().Text}",
                Foreground = (Brush)Application.Current.Resources["MutedInkBrush"],
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            card.Child = sp;
            ChatsThreadPanel.Children.Add(card);
        }

        if (_chatThreads.Count == 0) return;
        var active = _chatThreads[Math.Clamp(_selectedChatIdx, 0, _chatThreads.Count - 1)];
        ChatActiveHeaderText.Text = $"{active.Contact} · {active.Platform}";
        ChatMessagesPanel.Children.Clear();
        foreach (var m in active.Messages)
        {
            var bubble = new Border
            {
                Background = m.Outgoing
                    ? (Brush)Application.Current.Resources["AccentCyanBgBrush"]
                    : (Brush)Application.Current.Resources["CardSurfaceBrush"],
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 5),
                HorizontalAlignment = m.Outgoing ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            };
            bubble.Child = new TextBlock
            {
                Text = $"{m.Text}  ({m.Time})",
                Foreground = (Brush)Application.Current.Resources["PrimaryInkBrush"],
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
            };
            ChatMessagesPanel.Children.Add(bubble);
        }
    }

    private void ChatSend_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SendActiveChatReply();
    }

    private void ChatReplyInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SendActiveChatReply();
        }
    }

    private async void SendActiveChatReply()
    {
        var text = ChatReplyInput.Text.Trim();
        if (string.IsNullOrEmpty(text) || _chatThreads.Count == 0) return;
        var active = _chatThreads[Math.Clamp(_selectedChatIdx, 0, _chatThreads.Count - 1)];
        active.Messages.Add(("You", text, DateTime.Now.ToString("HH:mm"), true));
        ChatReplyInput.Clear();
        RenderChats();

        if (!string.IsNullOrWhiteSpace(active.ReplyKey) && _phoneLinkService.IsLinked)
        {
            var (_, msg) = _phoneLinkService.QueueNotificationReply(active.ReplyKey, text);
            ShowSpeechBubble(msg, JangoMood.Happy, speak: false);
            return;
        }

        if (string.Equals(active.Platform, "Instagram", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(active.InstagramSenderId) &&
            _settingsStore.HasInstagramToken)
        {
            _contactsService.StageDraft(active.Contact, text, "Instagram", null, active.InstagramSenderId);
            var (_, outcome) = await _contactsService.ConfirmAndSendActiveDraftAsync(
                _phoneLinkService,
                _settingsStore.GetDecryptedInstagramToken());
            ShowSpeechBubble(outcome, JangoMood.Happy, speak: false);
            return;
        }

        try { Clipboard.SetText(text); } catch { }
        ShowSpeechBubble($"Reply logged & copied for {active.Contact} ({active.Platform}).", JangoMood.Happy, speak: false);
    }

    // ========================================================================
    // 6. SEARCH TAB (Live YouTube / Music Search + Up-Next Queue)
    // ========================================================================
    private void SearchQueryInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            RunMusicSearch();
        }
    }

    private void SearchGo_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        RunMusicSearch();
    }

    private async void RunMusicSearch()
    {
        var q = SearchQueryInput.Text.Trim();
        if (string.IsNullOrEmpty(q)) return;

        SearchStatusText.Text = $"Searching \"{q}\"...";
        var results = await _searchService.SearchAsync(q);
        SearchResultsPanel.Children.Clear();
        SearchStatusText.Text = results.Count > 0
            ? $"Found {results.Count} tracks for \"{q}\""
            : $"No instant results — try another track for \"{q}\".";

        foreach (var track in results)
        {
            var card = CreateCardBorder(false);
            var dock = new DockPanel();
            var btns = new StackPanel { Orientation = Orientation.Horizontal };

            var openBtn = new Button
            {
                Content = "Play",
                Style = (Style)Application.Current.Resources["AccentButtonStyle"],
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 4, 0),
            };
            openBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                TryShellOpen(track.YoutubeSearchUrl);
            };
            btns.Children.Add(openBtn);

            var qBtn = new Button
            {
                Content = "+ Queue",
                Style = (Style)Application.Current.Resources["GlassButtonStyle"],
                Padding = new Thickness(8, 2, 8, 2),
            };
            qBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                _upNextQueue.Add(track);
                RenderUpNextQueue();
            };
            btns.Children.Add(qBtn);

            DockPanel.SetDock(btns, Dock.Right);
            dock.Children.Add(btns);

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = track.Title,
                Foreground = (Brush)Application.Current.Resources["PrimaryInkBrush"],
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            info.Children.Add(new TextBlock
            {
                Text = $"{track.Artist} · {track.DurationLabel}",
                Foreground = (Brush)Application.Current.Resources["MutedInkBrush"],
                FontSize = 10.5,
            });
            dock.Children.Add(info);
            card.Child = dock;
            SearchResultsPanel.Children.Add(card);
        }
    }

    private void RenderUpNextQueue()
    {
        SearchQueuePanel.Children.Clear();
        foreach (var item in _upNextQueue)
        {
            SearchQueuePanel.Children.Add(new TextBlock
            {
                Text = $"• {item.Title} — {item.Artist}",
                Foreground = (Brush)Application.Current.Resources["SecondaryInkBrush"],
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 0, 4),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
    }

    // ========================================================================
    // 8. ALERTS TAB (Includes Single Droplet, 4-Stack Unfold & HUD Previews)
    // ========================================================================
    private void AlertsClear_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _notificationService.ClearAll();
        DropletSingleHost.Visibility = Visibility.Collapsed;
        DropletStackBorder.Visibility = Visibility.Collapsed;
        ApplyCurrentSurfaceTint();
        SyncWindowBounds();
        RenderAlertsList();
    }

    private void AlertsTestStack_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var top = _notificationService.EnqueueDemoStack();
        RenderAlertsList();
        TransitionTo(NotchViewState.Collapsed);
        ShowSingleDropletCard(top);
    }

    private void AlertsTestReminder_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        TransitionTo(NotchViewState.Collapsed);
        PushDropletAlert("Call mom", $"Due {DateTime.Now:HH:mm} · from your to-do list", "REMINDER", kindOverride: AlertAppKind.Reminder);
    }

    private void AlertsTestUsb_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        TransitionTo(NotchViewState.Collapsed);
        ShowUsbHud("SanDisk Extreme SSD");
        _notificationService.Enqueue("Connected", "SanDisk Extreme SSD · USB drive", "USB", kindOverride: AlertAppKind.Usb);
        RenderAlertsList();
    }

    private void AlertsTestBattery_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var (pct, charging, _) = _batteryService.Read();
        TransitionTo(NotchViewState.Collapsed);
        ShowPowerHud(charging, pct);
    }

    private void AlertsTestChat_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        TransitionTo(NotchViewState.Collapsed);
        PushDropletAlert("Ana", "Are you coming tonight? We're at the usual place 🍕", "WHATSAPP", kindOverride: AlertAppKind.WhatsApp);
    }

    private void RenderAlertsList()
    {
        int unread = _notificationService.UnreadCount;
        AlertsSummaryText.Text = $"Notification History · {_notificationService.TotalCount} total · {unread} unread";
        AlertsListPanel.Children.Clear();

        if (_notificationService.TotalCount == 0)
        {
            AlertsListPanel.Children.Add(new TextBlock
            {
                Text = "All caught up — click + 4 Stack or + Reminder to preview the frosted droplet banners.",
                Foreground = (Brush)Application.Current.Resources["MutedInkBrush"],
                FontSize = 11.5,
                Margin = new Thickness(4, 10, 4, 4),
            });
            return;
        }

        foreach (var alert in _notificationService.History)
        {
            var card = CreateCardBorder(alert.Unread);
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = $"{NotificationService.GetIconGlyph(alert.AppKind)}  {alert.Source.ToUpperInvariant()} · {alert.RelativeTimeLabel}",
                Foreground = (Brush)Application.Current.Resources["AccentCyanBrush"],
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
            });
            sp.Children.Add(new TextBlock
            {
                Text = alert.Title,
                Foreground = (Brush)Application.Current.Resources["PrimaryInkBrush"],
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
            });
            sp.Children.Add(new TextBlock
            {
                Text = alert.Body,
                Foreground = (Brush)Application.Current.Resources["MutedInkBrush"],
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
            });
            card.Child = sp;
            AlertsListPanel.Children.Add(card);
        }
    }

    // ========================================================================
    // 9. TO-DO TAB (Natural Language + Quick Chips + Local Persistence)
    // ========================================================================
    private void TodoAdd_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        AddTodoFromText(TodoInputBox.Text, null);
    }

    private void TodoInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            AddTodoFromText(TodoInputBox.Text, null);
        }
    }

    private void TodoQuickChip_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is string preset)
        {
            var raw = string.IsNullOrWhiteSpace(TodoInputBox.Text) ? "Quick reminder" : TodoInputBox.Text.Trim();
            AddTodoFromText(raw, preset);
        }
    }

    private void AddTodoFromText(string raw, string? preset)
    {
        var clean = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(clean)) return;

        var parsed = _todoService.Parse(clean, DateTimeOffset.Now);
        DateTimeOffset? dueAt = parsed.DueAt;
        string dueLabel = parsed.DueLabel;

        if (!string.IsNullOrEmpty(preset))
        {
            var now = DateTimeOffset.Now;
            (dueAt, dueLabel) = preset switch
            {
                "15m" => (now.AddMinutes(15), "In 15 min"),
                "1h" => (now.AddHours(1), "In 1 hr"),
                "tonight" => (new DateTimeOffset(now.Year, now.Month, now.Day, 20, 0, 0, now.Offset), "Tonight · 8:00 PM"),
                _ => (new DateTimeOffset(now.AddDays(1).Year, now.AddDays(1).Month, now.AddDays(1).Day, 9, 0, 0, now.Offset), "Tomorrow · 9:00 AM"),
            };
        }

        _settingsStore.Todos.Insert(0, new TodoItemRecord
        {
            Title = parsed.Title,
            DueAt = dueAt,
            DueLabel = dueLabel,
            Completed = false,
        });
        _settingsStore.SaveTodos();
        TodoInputBox.Clear();
        RenderTodoList();
        ShowSpeechBubble($"Added task: {parsed.Title} ({dueLabel}).", JangoMood.Happy, speak: false);
    }

    private void RenderTodoList()
    {
        TodoListPanel.Children.Clear();
        foreach (var todo in _settingsStore.Todos.ToList())
        {
            var card = CreateCardBorder(false);
            var dock = new DockPanel();

            var del = new Button
            {
                Content = "×",
                Style = (Style)Application.Current.Resources["DangerButtonStyle"],
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(6, 0, 0, 0),
            };
            del.Click += (_, ev) =>
            {
                ev.Handled = true;
                _settingsStore.Todos.RemoveAll(t => t.Id == todo.Id);
                _settingsStore.SaveTodos();
                RenderTodoList();
            };
            DockPanel.SetDock(del, Dock.Right);
            dock.Children.Add(del);

            var chk = new CheckBox
            {
                IsChecked = todo.Completed,
                Content = $"{todo.Title}  ·  {todo.DueLabel}",
                Style = (Style)Application.Current.Resources["GlassCheckStyle"],
                VerticalAlignment = VerticalAlignment.Center,
            };
            chk.Click += (_, ev) =>
            {
                ev.Handled = true;
                todo.Completed = chk.IsChecked == true;
                _settingsStore.SaveTodos();
                RenderTodoList();
            };
            dock.Children.Add(chk);
            card.Child = dock;
            TodoListPanel.Children.Add(card);
        }
    }

    // ========================================================================
    // BOTTOM VOICE LIVE (IN-APP ONLY — NO WIN+H), SPEAK & QUICK COMMAND BAR
    // ========================================================================
    private void SpeakBriefing_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var typed = CommandInputBox.Text.Trim();
        if (!string.IsNullOrEmpty(typed))
        {
            ExecuteQuickCommand(typed);
            return;
        }
        SpeakLiveBriefing();
    }

    private void SpeakLiveBriefing()
    {
        var (pct, charging, _) = _batteryService.Read();
        int openTodos = _settingsStore.Todos.Count(t => !t.Completed);
        var hour = DateTime.Now.Hour;
        string greeting = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
        string powerPart = charging ? $"charging at {pct} percent" : $"on battery at {pct} percent";
        string mediaPart = _mediaController.IsPlaying
            ? $" Playing {_mediaController.Latest.Title}."
            : string.Empty;
        string todoPart = openTodos > 0
            ? $" You have {openTodos} pending {(openTodos == 1 ? "task" : "tasks")}."
            : " Your to-do list is clear.";

        var briefing = $"{greeting}! It's {DateTime.Now:h:mm tt}, {powerPart}.{mediaPart}{todoPart}";
        ShowSpeechBubble(briefing, JangoMood.Happy, speak: true, userInitiated: true);
    }

    private async void VoiceLive_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_geminiLiveService.IsActive || _settingsStore.HasGeminiApiKey)
        {
            await ToggleTalkWithNotchAsync();
            return;
        }
        if (_voiceService.IsSessionActive)
        {
            await _voiceService.StopListeningAsync();
            _liveVoiceCaption = string.Empty;
            ShowSpeechBubble("Voice listener paused. I can still speak whenever you type or click Speak.", JangoMood.Neutral, speak: true, userInitiated: true);
            UpdateMediaUi(_mediaController.Latest);
            return;
        }

        VoiceLiveBtn.Content = "🎤 Starting...";
        var (started, _) = await _voiceService.StartListeningAsync();
        if (started)
        {
            _liveVoiceCaption = "Listening inside Notch... say status, play, roam, or add a task";
            ShowSpeechBubble("I'm listening right here inside Notch. How can I help?", JangoMood.Happy, speak: true, userInitiated: true);
            UpdateMediaUi(_mediaController.Latest);
        }
        else
        {
            // Never launch Windows Voice Typing (Win+H); stay 100% inside Notch and speak clearly via TTS
            VoiceLiveBtn.Content = "🎤 Voice Live";
            VoiceLiveBtn.Style = (Style)Application.Current.Resources["GlassButtonStyle"];
            CommandInputBox.Focus();
            ShowSpeechBubble(
                "No active desktop microphone was available, so I kept Windows mic off. Type a command or click Speak and I'll talk back directly!",
                JangoMood.Happy,
                speak: true,
                userInitiated: true);
        }
    }

    private void OnVoiceHypothesis(string partial)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _liveVoiceCaption = partial;
            if (_settingsStore.Current.LiveCaptionsEnabled)
            {
                MediaCaptionText.Text = $"🎤 {partial}";
                UpdateMediaUi(_mediaController.Latest);
            }
        });
    }

    private void OnVoiceFinalTranscript(string transcript)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _liveVoiceCaption = transcript;
            if (_settingsStore.Current.LiveCaptionsEnabled)
            {
                MediaCaptionText.Text = $"🎤 {transcript}";
            }
            ExecuteQuickCommand(transcript);
        });
    }

    private void OnVoiceListeningStateChanged(bool active, string label)
    {
        Dispatcher.BeginInvoke(() =>
        {
            VoiceLiveBtn.Content = active ? "🔴 Listening..." : "🎤 Voice Live";
            VoiceLiveBtn.Style = (Style)Application.Current.Resources[active ? "EmeraldButtonStyle" : "GlassButtonStyle"];
            SetNovaInteractionState(active ? NovaInteractionState.Listening : NovaInteractionState.Idle);
            if (!active)
            {
                _liveVoiceCaption = string.Empty;
                UpdateMediaUi(_mediaController.Latest);
            }
        });
    }

    private void MoodCycle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var moods = (JangoMood[])Enum.GetValues(typeof(JangoMood));
        int nextIdx = (Array.IndexOf(moods, _jangoMood) + 1) % moods.Length;
        SetJangoMood(moods[nextIdx]);
        ShowSpeechBubble($"Companion mood: {moods[nextIdx]}", moods[nextIdx], speak: false);
    }

    private void CommandAsk_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ExecuteQuickCommand(CommandInputBox.Text);
    }

    private void CommandInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && ApplyInlinePromptTypoFix())
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ExecuteQuickCommand(CommandInputBox.Text);
        }
    }

    private async void ExecuteQuickCommand(string raw)
    {
        var text = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text)) return;
        CommandInputBox.Clear();
        var lower = text.ToLowerInvariant();

        // Phase 1: Multi-step controlled autonomy workflows ("Prepare my programming workspace", "Organize my Downloads", etc.)
        if (NovaAutonomyEngine.CanPlanWorkflow(text))
        {
            await RunAutonomousWorkflowAsync(text);
            return;
        }

        // v3.9.0: Multi-step chained action plan routing (LaunchApp, LaunchBrowserProfile, OpenAndAnalyzeChat, SendApprovedReply, WritingFix, UndoLast)
        var actionPlan = CommandParser.ParseActionPlan(text, _settingsStore.Current.DefaultChromeProfile);
        if (actionPlan.HasActionSteps)
        {
            bool handled = await ExecuteActionPlanAsync(actionPlan);
            if (handled) return;
        }

        if (lower.Contains("stop listening"))
        {
            await _voiceService.StopListeningAsync();
            ShowSpeechBubble("Stopped listening. I'm here whenever you need me.", JangoMood.Neutral, speak: true, userInitiated: true);
        }
        else if (lower.Contains("stop speaking") || lower == "quiet" || lower == "be quiet")
        {
            _voiceService.StopSpeaking();
            ShowSpeechBubble("Muted my voice for now.", JangoMood.Neutral, speak: false);
        }
        else if (lower.Contains("briefing") || lower.Contains("read status") || lower == "status")
        {
            SpeakLiveBriefing();
        }
        else if (lower.Contains("roam") || lower.Contains("pop out"))
        {
            LaunchOrRestoreRoamingCompanion();
            ShowSpeechBubble("3D robot companion is now roaming your desktop!", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("dock") || lower.Contains("come back"))
        {
            DockRoamingCompanion();
        }
        else if (lower.Contains("volume up"))
        {
            int next = Math.Clamp(_settingsStore.Current.Volume + 10, 0, 100);
            _settingsStore.Current.Volume = next;
            _settingsStore.Current.Muted = false;
            _settingsStore.Save();
            Win32Native.SendVirtualKey(Win32Native.VkVolumeUp);
            InitializeControlTabBindings();
            TransitionTo(NotchViewState.Collapsed);
            ShowVolumeHud(next, false);
            ShowSpeechBubble($"Volume raised to {next} percent.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("volume down"))
        {
            int next = Math.Clamp(_settingsStore.Current.Volume - 10, 0, 100);
            _settingsStore.Current.Volume = next;
            _settingsStore.Current.Muted = next == 0;
            _settingsStore.Save();
            Win32Native.SendVirtualKey(Win32Native.VkVolumeDown);
            InitializeControlTabBindings();
            TransitionTo(NotchViewState.Collapsed);
            ShowVolumeHud(next, next == 0);
            ShowSpeechBubble($"Volume lowered to {next} percent.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("volume"))
        {
            TransitionTo(NotchViewState.Collapsed);
            ShowVolumeHud(_settingsStore.Current.Volume, _settingsStore.Current.Muted);
            ShowSpeechBubble($"Volume is at {_settingsStore.Current.Volume} percent.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("wifi") || lower.Contains("wi-fi"))
        {
            var ssid = _networkService.GetActiveWifiName(_settingsStore.Current.LastWifiName);
            TransitionTo(NotchViewState.Collapsed);
            ShowWifiHud(ssid);
            ShowSpeechBubble($"Connected to {ssid}.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.StartsWith("open "))
        {
            var target = lower[5..].Trim();
            string? matchedTab = target switch
            {
                "media" => "Media",
                "apps" => "Apps",
                "shelf" => "Shelf",
                "control" or "controls" => "Control",
                "chats" or "chat" => "Chats",
                "search" => "Search",
                "activity" => "Activity",
                "alerts" or "notifications" => "Alerts",
                "todo" or "to-do" or "tasks" => "Todo",
                _ => null,
            };
            if (matchedTab is not null)
            {
                TransitionTo(NotchViewState.Expanded);
                SelectTab(matchedTab);
                ShowSpeechBubble($"Opened {matchedTab}.", JangoMood.Happy, speak: true, userInitiated: true);
            }
            else
            {
                var launchRes = await Task.Run(() => _appManager.LaunchOrFocusApp(target));
                if (!launchRes.Success)
                {
                    PushDropletAlert("App Not Found", launchRes.Message, "LAUNCHER", null, AlertAppKind.System);
                }
                ShowSpeechBubble(launchRes.Message, launchRes.Success ? JangoMood.Happy : JangoMood.Sad, speak: true, userInitiated: true);
            }
        }
        else if (lower is "hello" or "hi" or "hey" || lower.StartsWith("hello ") || lower.StartsWith("hi ") || lower.StartsWith("hey jango") || lower.StartsWith("hey notch") || lower.Contains("good morning") || lower.Contains("good evening"))
        {
            ShowSpeechBubble("Hey! I'm Notch, speaking directly from my built-in voice. Ask me for a status briefing, music control, or reminders.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("how are you"))
        {
            ShowSpeechBubble("Doing great! Smooth 60 FPS GPU animations and ready to help.", JangoMood.Love, speak: true, userInitiated: true);
        }
        else if (lower.Contains("what time") || lower == "time")
        {
            ShowSpeechBubble($"It is currently {DateTime.Now:h:mm tt}.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("what day") || lower == "date" || lower.Contains("today's date"))
        {
            ShowSpeechBubble($"Today is {DateTime.Now:dddd, MMMM d}.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("battery"))
        {
            var (pct, charging, _) = _batteryService.Read();
            TransitionTo(NotchViewState.Collapsed);
            ShowPowerHud(charging, pct);
            ShowSpeechBubble($"Battery is at {pct} percent and {(charging ? "charging" : "running on battery")}.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("caption") || lower.Contains("lyrics"))
        {
            bool enable = !lower.Contains("off") && !lower.Contains("disable") && !lower.Contains("stop");
            _settingsStore.Current.LiveCaptionsEnabled = enable;
            _settingsStore.Save();
            UpdateCaptionsButtonUi();
            UpdateMediaUi(_mediaController.Latest);
            ShowSpeechBubble(enable ? "Live captions and synced lyrics are now on." : "Live captions turned off.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("mute") || lower.Contains("unmute"))
        {
            Win32Native.SendVirtualKey(Win32Native.VkVolumeMute);
            ShowSpeechBubble("Toggled system audio mute.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.StartsWith("add ") || lower.StartsWith("remind "))
        {
            AddTodoFromText(text.Substring(text.IndexOf(' ') + 1), null);
            SelectTab("Todo");
            ShowSpeechBubble("Saved your reminder to the To-do tab.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("previous") || lower.Contains("prev"))
        {
            await _mediaController.PreviousAsync();
            ShowSpeechBubble("Playing previous track.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("play") || lower.Contains("pause"))
        {
            await _mediaController.TogglePlayPauseAsync();
            ShowSpeechBubble("Toggled media playback.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("next") || lower.Contains("skip"))
        {
            await _mediaController.NextAsync();
            ShowSpeechBubble("Skipped to next track.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("lock"))
        {
            Win32Native.LockWorkStation();
        }
        else if (lower.Contains("break"))
        {
            LaunchHealthyBreakOverlay();
        }
        else if (lower.Contains("privacy") || lower.Contains("standby"))
        {
            TogglePrivacyScreen();
        }
        else if (lower.StartsWith("search "))
        {
            SelectTab("Search");
            SearchQueryInput.Text = text[7..].Trim();
            RunMusicSearch();
            ShowSpeechBubble($"Searching YouTube for {SearchQueryInput.Text}.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else
        {
            var activeProvider = string.IsNullOrWhiteSpace(_settingsStore.Current.AiProvider)
                ? "Gemini"
                : _settingsStore.Current.AiProvider;
            bool providerReady = activeProvider.Equals("Ollama", StringComparison.OrdinalIgnoreCase) ||
                                 !string.IsNullOrWhiteSpace(_settingsStore.GetDecryptedProviderKey(activeProvider));
            if (providerReady)
            {
                CancelActiveAiCommand();
                var cts = new System.Threading.CancellationTokenSource();
                _aiCommandCts = cts;
                CommandCancelBtn.Visibility = Visibility.Visible;
                CommandAskBtn.IsEnabled = false;
                SetNovaInteractionState(NovaInteractionState.Thinking);
                try
                {
                    var aiOutcome = await _phase3Service.AskMultiProviderAsync(
                        "You are NOVA, a concise, helpful Windows Dynamic Island assistant. Answer clearly in 1-3 short sentences.",
                        text,
                        cts.Token);
                    if (cts.IsCancellationRequested) return;
                    SetNovaInteractionState(aiOutcome.Ok ? NovaInteractionState.Speaking : NovaInteractionState.Idle);
                    if (aiOutcome.Ok && !string.IsNullOrWhiteSpace(aiOutcome.Output))
                    {
                        ShowSpeechBubble(aiOutcome.Output, JangoMood.Happy, speak: true, userInitiated: true);
                        return;
                    }
                    if (!aiOutcome.Ok && !string.IsNullOrWhiteSpace(aiOutcome.Output))
                    {
                        ShowSpeechBubble(aiOutcome.Output, JangoMood.Sad, speak: false);
                        return;
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                finally
                {
                    if (ReferenceEquals(_aiCommandCts, cts))
                    {
                        _aiCommandCts = null;
                        CommandCancelBtn.Visibility = Visibility.Collapsed;
                        CommandAskBtn.IsEnabled = true;
                    }
                    cts.Dispose();
                    if (_interactionState == NovaInteractionState.Thinking)
                    {
                        SetNovaInteractionState(NovaInteractionState.Idle);
                    }
                }
            }
            ShowSpeechBubble($"Got it: \"{text}\". Configure Google Gemini (or another provider) in Voice -> Setup for AI replies, or try 'status briefing', 'play', 'volume up', or 'open chrome'.", JangoMood.Happy, speak: true, userInitiated: true);
        }
    }

    // ========================================================================
    // SHARED VISUAL HELPERS
    // ========================================================================
    private static Border CreateCardBorder(bool highlighted)
    {
        return new Border
        {
            Background = highlighted
                ? (Brush)Application.Current.Resources["AccentCyanBgBrush"]
                : (Brush)Application.Current.Resources["CardSurfaceBrush"],
            BorderBrush = highlighted
                ? (Brush)Application.Current.Resources["AccentBorderBrush"]
                : (Brush)Application.Current.Resources["GlassBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 6),
        };
    }

    private static void TryShellOpen(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch { }
    }
}
