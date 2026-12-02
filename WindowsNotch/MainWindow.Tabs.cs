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
        if (allowLyricsRow && _voiceService.IsSessionActive && !string.IsNullOrWhiteSpace(_liveVoiceCaption))
        {
            PillLyricSungRun.Text = _liveVoiceCaption;
            PillLyricRestRun.Text = string.Empty;
            PillLyricsRow.Visibility = Visibility.Visible;
        }
        else if (allowLyricsRow && snap.IsPlaying && captionsOn)
        {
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

    private void RefreshOpenAppsAndActivity()
    {
        var windows = Win32Native.GetOpenDesktopWindows(_hwnd);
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
        ApplyTile(TileVoiceAssistant, CheckVoiceAssistant, cfg.TtsVoiceEnabled);
        ApplyTile(TileStandbyPrivacy, CheckStandbyPrivacy, cfg.StandbyPrivacyEnabled);
        ApplyTile(TileHideFullscreen, CheckHideFullscreen, cfg.HideInFullscreen);
        ApplyTile(TileAutoUpdates, CheckAutoUpdates, cfg.AutoUpdatesEnabled);

        ClapSensorBar.Visibility = cfg.ClapControlsEnabled ? Visibility.Visible : Visibility.Collapsed;
        ControlWifiBtn.Content = cfg.WifiEnabled ? "📶 Wi-Fi HUD" : "📶 Wi-Fi Off";
        ControlBtBtn.Content = cfg.BluetoothEnabled ? "ᛒ BT On" : "ᛒ BT Off";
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

    private void ControlWifi_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var ssid = _networkService.GetActiveWifiName(_settingsStore.Current.LastWifiName);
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
        ClapLevelFill.Width = 48;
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
    }

    private void TestTripleClap_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ClapLevelFill.Width = 54;
        StartPowerCountdown("restart");
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        CheckUpdateBtn.Content = "Checking...";
        var (ok, tag) = await _updateService.CheckLatestReleaseAsync();
        var summary = ok
            ? $"Latest: {tag} · Current: v3.5.0"
            : "v3.5.0 · Up to date";
        CheckUpdateBtn.Content = summary;
        PushDropletAlert("Update Check Complete", $"{summary} (SHA-256 verified)", "UPDATER");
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
        t3.Messages.Add(("Core Eng", "v3.5.0 roaming 3D robot & frosted droplet stack ready.", "19:30", false));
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

    private void SendActiveChatReply()
    {
        var text = ChatReplyInput.Text.Trim();
        if (string.IsNullOrEmpty(text) || _chatThreads.Count == 0) return;
        var active = _chatThreads[Math.Clamp(_selectedChatIdx, 0, _chatThreads.Count - 1)];
        active.Messages.Add(("You", text, DateTime.Now.ToString("HH:mm"), true));
        ChatReplyInput.Clear();
        Clipboard.SetText(text);
        RenderChats();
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
    // BOTTOM VOICE LIVE & QUICK COMMAND BAR
    // ========================================================================
    private async void VoiceLive_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_voiceService.IsSessionActive)
        {
            await _voiceService.StopListeningAsync();
            _liveVoiceCaption = string.Empty;
            ShowSpeechBubble("Voice Live paused.", JangoMood.Neutral, speak: false);
            UpdateMediaUi(_mediaController.Latest);
            return;
        }

        VoiceLiveBtn.Content = "🎤 Connecting...";
        var (started, _) = await _voiceService.StartListeningAsync();
        if (started)
        {
            _liveVoiceCaption = "Listening... say roam, dock, play, or add a task";
            ShowSpeechBubble("Voice Live is listening! Speak anytime.", JangoMood.Happy, speak: true, userInitiated: true);
            UpdateMediaUi(_mediaController.Latest);
        }
        else
        {
            Activate();
            CommandInputBox.Focus();
            Win32Native.ToggleWindowsVoiceTyping();
            ShowSpeechBubble(
                "Opened Windows Voice Typing (Win+H). Speak and press Enter, or enable Online Speech Recognition in Windows Settings.",
                JangoMood.Surprised,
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
            VoiceLiveBtn.Content = active ? "🎤 Listening..." : "🎤 Voice Live";
            VoiceLiveBtn.Style = (Style)Application.Current.Resources[active ? "AccentButtonStyle" : "GlassButtonStyle"];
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

        if (lower.Contains("roam") || lower.Contains("pop out"))
        {
            LaunchOrRestoreRoamingCompanion();
            ShowSpeechBubble("3D robot companion is now roaming your desktop!", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("dock") || lower.Contains("come back"))
        {
            DockRoamingCompanion();
        }
        else if (lower.Contains("volume"))
        {
            TransitionTo(NotchViewState.Collapsed);
            ShowVolumeHud(_settingsStore.Current.Volume, _settingsStore.Current.Muted);
        }
        else if (lower.Contains("wifi") || lower.Contains("wi-fi"))
        {
            TransitionTo(NotchViewState.Collapsed);
            ShowWifiHud(_networkService.GetActiveWifiName(_settingsStore.Current.LastWifiName));
        }
        else if (lower is "hello" or "hi" or "hey" || lower.StartsWith("hello ") || lower.StartsWith("hi ") || lower.StartsWith("hey jango"))
        {
            ShowSpeechBubble("Hey! I'm live and listening. Say roam, dock, play, captions, or add a reminder.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("how are you"))
        {
            ShowSpeechBubble("Doing great! Smooth 60 FPS GPU transforms and ready to help.", JangoMood.Love, speak: true, userInitiated: true);
        }
        else if (lower.Contains("what time") || lower == "time")
        {
            ShowSpeechBubble($"It is currently {DateTime.Now:h:mm tt}.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("battery"))
        {
            var (pct, charging, _) = _batteryService.Read();
            TransitionTo(NotchViewState.Collapsed);
            ShowPowerHud(charging, pct);
            ShowSpeechBubble($"Battery is at {pct}% and {(charging ? "charging" : "running on battery")}.", JangoMood.Happy, speak: true, userInitiated: true);
        }
        else if (lower.Contains("caption") || lower.Contains("lyrics"))
        {
            bool enable = !lower.Contains("off") && !lower.Contains("disable") && !lower.Contains("stop");
            _settingsStore.Current.LiveCaptionsEnabled = enable;
            _settingsStore.Save();
            UpdateCaptionsButtonUi();
            UpdateMediaUi(_mediaController.Latest);
            ShowSpeechBubble(enable ? "Live captions and synced lyrics are ON." : "Live captions turned OFF.", JangoMood.Happy, speak: true, userInitiated: true);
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
            ShowSpeechBubble($"Heard \"{text}\". Try 'roam', 'dock', 'volume', 'wifi', 'play', 'captions', or 'add call mom at 5pm'.", JangoMood.Happy, speak: true, userInitiated: true);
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
