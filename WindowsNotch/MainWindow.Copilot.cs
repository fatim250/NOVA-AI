using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WindowsNotch.Services;

namespace WindowsNotch;

public partial class MainWindow
{
    private IntPtr _lastCapturedSourceHwnd = IntPtr.Zero;
    private WritingCorrectionResult? _activeWritingFix;
    private ChatAnalysisResult? _activeChatCopilot;
    private ParsedCopilotWorkflow? _lastCopilotWorkflow;
    private InlineTypoSuggestion? _lastInlineTypo;

    // ========================================================================
    // 1. REAL-TIME WRITING & TYPO COPILOT (Ctrl+Shift+G / "Fix my text")
    // ========================================================================
    private async Task TriggerWritingFixAsync(string? explicitText = null, WritingTone? overrideTone = null)
    {
        if (_isSystemLocked) return;

        var tone = overrideTone ?? WritingAssistantService.ParseTone(_settingsStore.Current.PreferredWritingTone);
        string sourceText = (explicitText ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(sourceText))
        {
            _lastCapturedSourceHwnd = Win32Native.GetForegroundWindowHandle();
            if (_lastCapturedSourceHwnd == _hwnd) _lastCapturedSourceHwnd = IntPtr.Zero;

            var (captured, _) = await _writingService.CaptureSelectedTextSafeAsync();
            sourceText = captured;
        }

        if (string.IsNullOrWhiteSpace(sourceText))
        {
            ShowSpeechBubble("Select text in any app first, then press Ctrl+Shift+G.", JangoMood.Neutral, speak: false);
            return;
        }

        Dispatcher.Invoke(() =>
        {
            ChatCopilotCardBorder.Visibility = Visibility.Collapsed;
            WritingFixCardBorder.Visibility = Visibility.Visible;
            WritingFixOriginalText.Text = sourceText;
            WritingFixCorrectedText.Text = $"Polishing spelling, grammar & clarity ({WritingAssistantService.ToneDisplayName(tone)})...";
            WritingFixSummaryText.Text = "Analyzing with Writing Copilot...";
            UpdateWritingToneButtonsUi(tone);
            SetJangoMood(JangoMood.Surprised);
            SyncWindowBounds();
        });

        var apiKey = _settingsStore.GetDecryptedGeminiApiKey();
        var result = await Task.Run(() => _writingService.FixTextAsync(sourceText, tone, apiKey));
        _activeWritingFix = result;

        Dispatcher.Invoke(() =>
        {
            if (!result.Success)
            {
                WritingFixCorrectedText.Text = result.ErrorMessage ?? "Could not fix text right now.";
                WritingFixSummaryText.Text = "Try again or verify your Gemini key in Control → Voice.";
                SetJangoMood(JangoMood.Sad);
            }
            else
            {
                WritingFixOriginalText.Text = result.OriginalText;
                WritingFixCorrectedText.Text = result.CorrectedText;
                WritingFixSummaryText.Text = result.ChangesSummary;
                SetJangoMood(JangoMood.Happy);
            }
            SyncWindowBounds();
        });
    }

    private void UpdateWritingToneButtonsUi(WritingTone activeTone)
    {
        var accent = (Style)Application.Current.Resources["AccentButtonStyle"];
        var glass = (Style)Application.Current.Resources["GlassButtonStyle"];
        WritingToneNaturalBtn.Style = activeTone == WritingTone.Natural ? accent : glass;
        WritingToneProBtn.Style = activeTone == WritingTone.Professional ? accent : glass;
        WritingToneWittyBtn.Style = activeTone == WritingTone.WittyCasual ? accent : glass;
    }

    private async void WritingToneSelect_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button btn || btn.Tag is not string rawTone) return;
        var tone = WritingAssistantService.ParseTone(rawTone);
        _settingsStore.Current.PreferredWritingTone = WritingAssistantService.ToneDisplayName(tone);
        _settingsStore.Save();
        UpdateWritingToneButtonsUi(tone);
        if (_activeWritingFix is not null && !string.IsNullOrWhiteSpace(_activeWritingFix.OriginalText))
        {
            await TriggerWritingFixAsync(_activeWritingFix.OriginalText, tone);
        }
    }

    private async void WritingFixAccept_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_activeWritingFix is null || !_activeWritingFix.Success || string.IsNullOrWhiteSpace(_activeWritingFix.CorrectedText))
            return;

        var original = _activeWritingFix.OriginalText;
        var replacement = _activeWritingFix.CorrectedText;
        var toneName = WritingAssistantService.ToneDisplayName(_activeWritingFix.Tone);

        WritingFixCardBorder.Visibility = Visibility.Collapsed;
        SyncWindowBounds();

        await _writingService.PasteAcceptedTextAsync(replacement, _lastCapturedSourceHwnd);
        _auditService.Append(
            category: "writing_fix",
            summary: $"Replaced text ({toneName})",
            undoable: true,
            undoKind: "text_replace",
            previousValue: original,
            nextValue: replacement);

        RefreshQuickUndoUi();
        ShowSpeechBubble("Replaced text cleanly. Click Undo anytime to revert.", JangoMood.Happy, speak: false);
    }

    private void WritingFixCopy_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_activeWritingFix is null || string.IsNullOrWhiteSpace(_activeWritingFix.CorrectedText)) return;
        try { Clipboard.SetText(_activeWritingFix.CorrectedText); } catch { }
        ShowSpeechBubble("Copied polished text to clipboard.", JangoMood.Happy, speak: false);
    }

    private void WritingFixDismiss_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        WritingFixCardBorder.Visibility = Visibility.Collapsed;
        _activeWritingFix = null;
        SyncWindowBounds();
    }

    // ========================================================================
    // 2. LIVE NOTCH PROMPT-BAR INLINE TYPO AUTO-FIX (Tab or Fix pill)
    // ========================================================================
    private void CommandInputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var text = CommandInputBox.Text ?? string.Empty;
        var check = _writingService.DetectInlineTypos(text);
        _lastInlineTypo = check;
        if (PromptTypoFixBtn is not null)
        {
            PromptTypoFixBtn.Visibility = check.HasTypos ? Visibility.Visible : Visibility.Collapsed;
            if (check.HasTypos)
            {
                var preview = string.Join(", ", check.Changes.Take(2).Select(c => $"{c.Original}→{c.Fixed}"));
                PromptTypoFixBtn.ToolTip = $"Fix {preview} (or press Tab)";
            }
        }
    }

    private void PromptTypoFix_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ApplyInlinePromptTypoFix();
    }

    private bool ApplyInlinePromptTypoFix()
    {
        if (_lastInlineTypo is null || !_lastInlineTypo.HasTypos) return false;
        CommandInputBox.Text = _lastInlineTypo.FixedText;
        CommandInputBox.CaretIndex = CommandInputBox.Text.Length;
        PromptTypoFixBtn.Visibility = Visibility.Collapsed;
        return true;
    }

    // ========================================================================
    // 3. MULTI-STEP ACTION PLAN, APP LAUNCHER & DM CHAT COPILOT
    // ========================================================================
    private async Task<bool> ExecuteActionPlanAsync(ParsedActionPlan plan)
    {
        if (!plan.HasActionSteps) return false;

        IntPtr lastLaunchedHwnd = IntPtr.Zero;
        string activeProfile = _settingsStore.Current.DefaultChromeProfile;
        BrowserKind activeBrowser = BrowserKind.Chrome;
        string activeUrl = CommandParser.ResolvePlatformUrl("Instagram");

        foreach (var step in plan.Steps)
        {
            switch (step.Kind)
            {
                case ActionStepKind.SendApprovedReply:
                    if (ChatCopilotCardBorder.Visibility == Visibility.Visible)
                    {
                        await ApproveAndSendCopilotDraftAsync();
                        return true;
                    }
                    return false;

                case ActionStepKind.CancelSend:
                    if (ChatCopilotCardBorder.Visibility == Visibility.Visible)
                    {
                        _browserCopilot.SendGate.Cancel();
                        ChatCopilotCardBorder.Visibility = Visibility.Collapsed;
                        _activeChatCopilot = null;
                        SyncWindowBounds();
                        ShowSpeechBubble("Cancelled drafted reply. Nothing was sent.", JangoMood.Neutral, speak: false);
                        return true;
                    }
                    return false;

                case ActionStepKind.UndoLast:
                {
                    var (ok, msg, rec) = _auditService.TryUndoLatest();
                    if (ok && rec is not null && rec.UndoKind == "text_replace" && !string.IsNullOrEmpty(rec.PreviousValue))
                    {
                        await _writingService.PasteAcceptedTextAsync(rec.PreviousValue, _lastCapturedSourceHwnd);
                    }
                    RefreshQuickUndoUi();
                    ShowSpeechBubble(msg, ok ? JangoMood.Happy : JangoMood.Neutral, speak: false);
                    return true;
                }

                case ActionStepKind.WritingFix:
                    await TriggerWritingFixAsync(step.MessageText, step.WritingTone);
                    return true;

                case ActionStepKind.LaunchApp:
                {
                    var appName = step.AppName ?? string.Empty;
                    var launchRes = await Task.Run(() => _appManager.LaunchOrFocusApp(appName));
                    _auditService.Append(
                        category: "app_action",
                        summary: $"LaunchApp({appName}) → {(launchRes.Success ? "OK" : "Not found")}",
                        undoable: false);
                    if (launchRes.Success)
                    {
                        lastLaunchedHwnd = launchRes.WindowHandle;
                        ShowSpeechBubble(launchRes.Message, JangoMood.Happy, speak: true, userInitiated: true);
                    }
                    else
                    {
                        PushDropletAlert("App Not Found", launchRes.Message, "LAUNCHER", null, AlertAppKind.System);
                        ShowSpeechBubble(launchRes.Message, JangoMood.Sad, speak: true, userInitiated: true);
                        return true;
                    }
                    break;
                }

                case ActionStepKind.LaunchBrowserProfile:
                {
                    activeBrowser = step.Browser;
                    activeProfile = string.IsNullOrWhiteSpace(step.ProfileQuery)
                        ? _settingsStore.Current.DefaultChromeProfile
                        : step.ProfileQuery;
                    activeUrl = string.IsNullOrWhiteSpace(step.TargetUrl)
                        ? string.Empty
                        : step.TargetUrl;

                    var launchRes = await Task.Run(() =>
                        _browserCopilot.LaunchBrowserProfileDetailed(activeBrowser, activeProfile, activeUrl));

                    _auditService.Append(
                        category: "browser_launch",
                        summary: $"{activeBrowser} ({launchRes.ResolvedProfileDirectory ?? activeProfile}) → {(string.IsNullOrEmpty(activeUrl) ? "Home" : activeUrl)}",
                        undoable: false);

                    if (!launchRes.Success)
                    {
                        PushDropletAlert($"{activeBrowser} Profile Not Found", launchRes.Message, "BROWSER", null, AlertAppKind.System);
                        ShowSpeechBubble(launchRes.Message, JangoMood.Angry, speak: true, userInitiated: true);
                        return true;
                    }

                    lastLaunchedHwnd = launchRes.WindowHandle;
                    if (!string.IsNullOrEmpty(launchRes.ResolvedProfileDirectory))
                    {
                        activeProfile = launchRes.ResolvedProfileDirectory;
                    }

                    // If there's no follow-up chat analysis step, celebrate launch cleanly
                    if (!plan.Steps.Any(s => s.Kind == ActionStepKind.OpenAndAnalyzeChat))
                    {
                        ShowSpeechBubble(launchRes.Message, JangoMood.Happy, speak: true, userInitiated: true);
                    }
                    else
                    {
                        // Allow newly opened browser tab time to load before CDP / Vision inspection
                        await Task.Delay(1100);
                    }
                    break;
                }

                case ActionStepKind.OpenAndAnalyzeChat:
                {
                    var workflow = new ParsedCopilotWorkflow
                    {
                        Kind = CopilotWorkflowKind.BrowserChatCopilot,
                        Browser = activeBrowser,
                        ProfileName = activeProfile,
                        Platform = step.Platform ?? "Instagram",
                        TargetUrl = string.IsNullOrWhiteSpace(activeUrl)
                            ? CommandParser.ResolvePlatformUrl(step.Platform ?? "Instagram")
                            : activeUrl,
                        ContactName = step.ContactName ?? "Contact",
                        Goal = step.GoalTone ?? "reply naturally",
                    };
                    await RunBrowserChatCopilotAsync(workflow, alreadyLaunched: lastLaunchedHwnd != IntPtr.Zero || plan.Steps.Any(s => s.Kind == ActionStepKind.LaunchBrowserProfile), targetWindowHandle: lastLaunchedHwnd);
                    return true;
                }
            }
        }

        return true;
    }

    private async Task RunBrowserChatCopilotAsync(
        ParsedCopilotWorkflow workflow,
        bool alreadyLaunched = false,
        IntPtr targetWindowHandle = default)
    {
        _lastCopilotWorkflow = workflow;

        if (!alreadyLaunched)
        {
            var launchRes = await Task.Run(() => _browserCopilot.LaunchBrowserProfileDetailed(
                workflow.Browser,
                workflow.ProfileName,
                workflow.TargetUrl));

            _auditService.Append(
                category: "browser_launch",
                summary: $"{workflow.Browser} ({launchRes.ResolvedProfileDirectory ?? workflow.ProfileName}) → {workflow.Platform}",
                undoable: false);

            if (!launchRes.Success)
            {
                PushDropletAlert($"{workflow.Browser} Profile Not Found", launchRes.Message, "BROWSER", null, AlertAppKind.System);
                ShowSpeechBubble(launchRes.Message, JangoMood.Angry, speak: true, userInitiated: true);
                return;
            }
            targetWindowHandle = launchRes.WindowHandle;
            if (!string.IsNullOrEmpty(launchRes.ResolvedProfileDirectory))
            {
                workflow.ProfileName = launchRes.ResolvedProfileDirectory;
            }
            await Task.Delay(1100);
        }

        Dispatcher.Invoke(() =>
        {
            WritingFixCardBorder.Visibility = Visibility.Collapsed;
            ChatCopilotCardBorder.Visibility = Visibility.Visible;
            ChatCopilotHeaderText.Text = $"{workflow.Platform} · {workflow.ContactName} ({workflow.ProfileName})";
            ChatCopilotMoodText.Text = $"Opened {workflow.Browser} ({workflow.ProfileName}). Reading visible thread via CDP / Vision & analyzing vibe...";
            ChatCopilotDraftBox.Text = string.Empty;
            ChatCopilotSuggestionsPanel.Children.Clear();
            SetJangoMood(JangoMood.Surprised);
            SyncWindowBounds();
        });

        // Gather matching local chat messages if available
        var seedMsgs = _chatThreads
            .Where(t => t.Contact.Contains(workflow.ContactName, StringComparison.OrdinalIgnoreCase))
            .SelectMany(t => t.Messages)
            .Select(m => $"{m.Sender}: {m.Text}")
            .ToList();

        var apiKey = _settingsStore.GetDecryptedGeminiApiKey();
        var analysis = await Task.Run(() => _browserCopilot.AnalyzeConversationAsync(
            workflow.ContactName,
            workflow.Platform,
            workflow.ProfileName,
            workflow.Goal,
            seedMsgs,
            apiKey,
            targetWindowHandle));

        _activeChatCopilot = analysis;

        _auditService.Append(
            category: "chat_draft",
            summary: $"Drafted {analysis.Platform} reply for {analysis.ContactName} via {analysis.ContextSource} (awaiting approval)",
            undoable: false);

        Dispatcher.Invoke(() =>
        {
            ChatCopilotHeaderText.Text = $"{analysis.Platform} · {analysis.ContactName} · {analysis.VibeTag} ({analysis.ContextSource})";
            ChatCopilotMoodText.Text = analysis.MoodSummary;
            ChatCopilotSuggestionsPanel.Children.Clear();

            foreach (var opt in analysis.Suggestions)
            {
                var btn = new Button
                {
                    Content = $"{opt.Style}: {opt.Text}",
                    Style = (Style)Application.Current.Resources["GlassButtonStyle"],
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 4),
                    Padding = new Thickness(8, 4, 8, 4),
                    FontSize = 11,
                };
                btn.Click += (_, ev) =>
                {
                    ev.Handled = true;
                    ChatCopilotDraftBox.Text = opt.Text;
                    _browserCopilot.SendGate.StageDraft(opt.Text);
                    if (opt.Style.Contains("Flirt", StringComparison.OrdinalIgnoreCase))
                    {
                        SetJangoMood(JangoMood.Love);
                    }
                };
                ChatCopilotSuggestionsPanel.Children.Add(btn);
            }

            if (analysis.Suggestions.Count > 0)
            {
                ChatCopilotDraftBox.Text = analysis.Suggestions[0].Text;
            }

            SetJangoMood(analysis.SuggestLoveEyes ? JangoMood.Love : JangoMood.Happy);
            SyncWindowBounds();

            if (_settingsStore.Current.TtsVoiceEnabled)
            {
                _voiceService.Speak(
                    $"Draft ready for {analysis.ContactName} on {analysis.Platform}. Click Send or say yes, send it to approve.");
            }
        });
    }

    private async void ChatCopilotSend_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await ApproveAndSendCopilotDraftAsync();
    }

    private void ChatCopilotEdit_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var current = (ChatCopilotDraftBox.Text ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(current))
        {
            _browserCopilot.SendGate.StageDraft(current);
        }
        ChatCopilotDraftBox.Focus();
        ChatCopilotDraftBox.SelectAll();
        ShowSpeechBubble("Edit the reply below, then click Send when ready.", JangoMood.Neutral, speak: false);
    }

    private async Task ApproveAndSendCopilotDraftAsync()
    {
        var draft = (ChatCopilotDraftBox.Text ?? string.Empty).Trim();
        if (_activeChatCopilot is null || string.IsNullOrWhiteSpace(draft)) return;

        var activeContext = _activeChatCopilot;
        try
        {
            if (_browserCopilot.SendGate.State != ChatSendGateState.AwaitingApproval ||
                !string.Equals(_browserCopilot.SendGate.DraftText, draft, StringComparison.Ordinal))
            {
                _browserCopilot.SendGate.StageDraft(draft);
            }

            _browserCopilot.SendGate.ApproveExplicitly();
            var (_, method) = await _browserCopilot.DeliverApprovedReplyAsync(activeContext);

            var matchingThread = _chatThreads.FirstOrDefault(t =>
                t.Contact.Contains(activeContext.ContactName, StringComparison.OrdinalIgnoreCase));
            if (matchingThread is not null)
            {
                matchingThread.Messages.Add(("You", draft, DateTime.Now.ToString("HH:mm"), true));
                if (_activeTab == "Chats") RenderChats();
            }

            _auditService.Append(
                category: "chat_sent",
                summary: $"Sent approved {activeContext.Platform} reply to {activeContext.ContactName} ({method})",
                undoable: false);

            ChatCopilotCardBorder.Visibility = Visibility.Collapsed;
            ShowSpeechBubble($"Approved & sent reply to {activeContext.ContactName} via {method}.", JangoMood.Happy, speak: false);
            _activeChatCopilot = null;
            SyncWindowBounds();
        }
        catch (Exception ex)
        {
            ShowSpeechBubble(ex.Message, JangoMood.Sad, speak: false);
        }
    }

    private async void ChatCopilotRegenerate_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_lastCopilotWorkflow is not null)
        {
            await RunBrowserChatCopilotAsync(_lastCopilotWorkflow, alreadyLaunched: true, targetWindowHandle: _activeChatCopilot?.TargetWindowHandle ?? IntPtr.Zero);
        }
    }

    private void ChatCopilotCancel_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _browserCopilot.SendGate.Cancel();
        ChatCopilotCardBorder.Visibility = Visibility.Collapsed;
        _activeChatCopilot = null;
        SyncWindowBounds();
        ShowSpeechBubble("Cancelled drafted reply. Nothing was sent.", JangoMood.Neutral, speak: false);
    }

    // ========================================================================
    // 4. UNIVERSAL CONTEXT-AWARE ACTION BAR & ONE-CLICK UNDO
    // ========================================================================
    private void UpdateContextActionBar(string processName, string windowTitle)
    {
        if (ContextAppLabel is null || ContextActionPrimaryBtn is null) return;
        var lower = $"{processName} {windowTitle}".ToLowerInvariant();

        if (lower.Contains("code"))
        {
            ContextAppLabel.Text = "VS Code";
            ContextActionPrimaryBtn.Content = "✨ Explain Error";
            ContextActionPrimaryBtn.Tag = "explain_error";
        }
        else if (lower.Contains("chrome") || lower.Contains("msedge"))
        {
            ContextAppLabel.Text = lower.Contains("msedge") ? "Edge" : "Chrome";
            ContextActionPrimaryBtn.Content = "✨ Summarize Page";
            ContextActionPrimaryBtn.Tag = "summarize_page";
        }
        else if (lower.Contains("explorer"))
        {
            ContextAppLabel.Text = "Explorer";
            ContextActionPrimaryBtn.Content = "✨ Organize Folder";
            ContextActionPrimaryBtn.Tag = "organize_folder";
        }
        else if (lower.Contains("winword") || lower.Contains("notepad"))
        {
            ContextAppLabel.Text = lower.Contains("winword") ? "Word" : "Notepad";
            ContextActionPrimaryBtn.Content = "✨ Fix Grammar";
            ContextActionPrimaryBtn.Tag = "fix_text";
        }
        else
        {
            ContextAppLabel.Text = string.IsNullOrWhiteSpace(processName) ? "Desktop" : processName;
            ContextActionPrimaryBtn.Content = "✨ Fix Text (Ctrl+Shift+G)";
            ContextActionPrimaryBtn.Tag = "fix_text";
        }

        RefreshQuickUndoUi();
    }

    private void RefreshQuickUndoUi()
    {
        if (QuickUndoBtn is null) return;
        var latest = _auditService.PeekLatestUndoable();
        QuickUndoBtn.Visibility = latest is not null ? Visibility.Visible : Visibility.Collapsed;
        if (latest is not null)
        {
            QuickUndoBtn.ToolTip = $"Undo: {latest.Summary}";
        }
    }

    private async void ContextActionPrimary_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var tag = (sender as Button)?.Tag as string ?? "fix_text";
        if (tag == "fix_text")
        {
            await TriggerWritingFixAsync();
        }
        else if (tag == "summarize_page")
        {
            ShowSpeechBubble("Opened browser copilot — ask me to check a chat or summarize this tab.", JangoMood.Happy, speak: false);
        }
        else if (tag == "explain_error")
        {
            await TriggerWritingFixAsync();
        }
        else
        {
            SelectTab("Shelf");
            ShowSpeechBubble("Drag files onto the Shelf to organize them cleanly.", JangoMood.Happy, speak: false);
        }
    }

    private async void ContextActionFixText_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await TriggerWritingFixAsync();
    }

    private async void QuickUndo_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var (ok, msg, record) = _auditService.TryUndoLatest();
        if (ok && record is not null &&
            string.Equals(record.UndoKind, "text_replace", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(record.PreviousValue))
        {
            await _writingService.PasteAcceptedTextAsync(record.PreviousValue, _lastCapturedSourceHwnd);
        }
        RefreshQuickUndoUi();
        ShowSpeechBubble(msg, ok ? JangoMood.Happy : JangoMood.Neutral, speak: false);
    }

    // ========================================================================
    // 5. PHASE 2 / v4.3 VERIFIED AUTONOMY TIMELINE — TASK CENTER & HISTORY
    // ========================================================================
    private string? _activeApprovalPayloadHash;
    private bool _showingAutonomyHistory;
    private bool _inspectingAutonomy;

    private static string FormatStepApprovalLabel(AutonomyPlanStep step, AutonomyTaskRecord task)
    {
        if (step.Permission != PermissionLevel.Level3Consequential) return "Auto (L1/L2)";
        if (task.PendingApproval?.StepId == step.StepId && task.Status == AutonomyTaskStatus.AwaitingApproval)
            return "Awaiting L3 approval";
        if (!string.IsNullOrEmpty(step.ApprovedHash) && step.ApprovalPlanRevision == task.PlanRevision)
            return $"Approved (rev {step.ApprovalPlanRevision})";
        if (step.State == AutonomyStepState.Paused || task.Status == AutonomyTaskStatus.Paused)
            return "Cleared on pause — re-approval needed";
        if (step.State == AutonomyStepState.Failed && (step.ErrorMessage?.Contains("declin", StringComparison.OrdinalIgnoreCase) ?? false))
            return "Declined";
        return "Confirmation gate";
    }

    private static string FormatVerificationSourceLabel(string? source, bool modelClaimsExcluded)
    {
        var suffix = modelClaimsExcluded ? " (AI claims excluded)" : string.Empty;
        return source switch
        {
            "runtime_verifier" => $"Runtime verifier{suffix}",
            "not_required" => $"Policy — not required{suffix}",
            _ => $"Awaiting runtime verifier{suffix}",
        };
    }

    private async Task RunAutonomousWorkflowAsync(string goal)
    {
        if (_autonomyEngine is null) return;
        Dispatcher.Invoke(() =>
        {
            _showingAutonomyHistory = false;
            WritingFixCardBorder.Visibility = Visibility.Collapsed;
            ChatCopilotCardBorder.Visibility = Visibility.Collapsed;
            AutonomyTaskCardBorder.Visibility = Visibility.Visible;
            SyncWindowBounds();
        });

        var result = await _autonomyEngine.RunWorkflowAsync(goal, _settingsStore.Current.DefaultChromeProfile);
        Dispatcher.Invoke(() =>
        {
            RenderAutonomyTaskCard(result);
            if (!string.IsNullOrWhiteSpace(result.FinalReport))
            {
                var mood = result.Status == AutonomyTaskStatus.Completed
                    ? JangoMood.Happy
                    : result.Status == AutonomyTaskStatus.Failed
                        ? JangoMood.Sad
                        : JangoMood.Neutral;
                ShowSpeechBubble(result.FinalReport, mood, speak: false);
            }
        });
    }

    private void RenderAutonomyTaskCard(AutonomyTaskRecord task)
    {
        if (AutonomyTaskCardBorder is null) return;

        AutonomyTaskCardBorder.Visibility = Visibility.Visible;
        AutonomyGoalText.Text = string.IsNullOrWhiteSpace(task.UserRequest) ? task.Goal : task.UserRequest;
        if (AutonomyObjectiveText is not null)
        {
            var obj = string.IsNullOrWhiteSpace(task.InterpretedIntent?.Objective)
                ? "Structured autonomous execution plan"
                : task.InterpretedIntent.Objective;
            AutonomyObjectiveText.Text = $"Objective: {obj}";
        }

        int completedCount = task.Steps.Count(s => s.State == AutonomyStepState.Completed);
        int verifiedCount = task.Steps.Count(s => s.VerificationStatus == AutonomyVerificationStatus.Verified);
        double pct = task.Steps.Count == 0 ? (task.Status == AutonomyTaskStatus.Completed ? 100 : 0) : (completedCount * 100.0 / task.Steps.Count);
        AutonomyProgressBar.Value = Math.Clamp(pct, 0, 100);

        var maxPerm = task.RequiredPermissions.Count > 0
            ? $"L{(int)task.RequiredPermissions.Max()}"
            : "L1";
        var activeStep = task.Steps.FirstOrDefault(s =>
            s.State is AutonomyStepState.Running or AutonomyStepState.Verifying or AutonomyStepState.Recovering or AutonomyStepState.AwaitingApproval or AutonomyStepState.Paused);
        var stepPos = activeStep is not null ? activeStep.Index : Math.Clamp(task.CurrentStepIndex, 0, task.Steps.Count);

        var elapsed = (task.CompletedAtUtc ?? DateTimeOffset.UtcNow) - task.StartedAtUtc;
        AutonomyMetaText.Text = $"{task.TaskId} · rev {task.PlanRevision} · Step {stepPos}/{task.Steps.Count} · {maxPerm} · {verifiedCount}/{task.Steps.Count} verified · {Math.Max(0, (int)elapsed.TotalSeconds)}s";
        AutonomyStatusText.Text = NovaPermissionPolicy.FormatStatusBadge(task.Status);

        AutonomyStepsPanel.Visibility = _showingAutonomyHistory ? Visibility.Collapsed : Visibility.Visible;
        AutonomyHistoryPanel.Visibility = _showingAutonomyHistory ? Visibility.Visible : Visibility.Collapsed;
        AutonomyHistoryToggleBtn.Content = _showingAutonomyHistory ? "Timeline" : $"History ({_autonomyEngine?.History.Count ?? 0})";
        if (AutonomyInspectBtn is not null)
        {
            AutonomyInspectBtn.Content = _inspectingAutonomy ? "Compact" : "Inspect";
            AutonomyInspectBtn.Visibility = _showingAutonomyHistory ? Visibility.Collapsed : Visibility.Visible;
        }

        if (_showingAutonomyHistory)
        {
            RenderAutonomyHistoryPanel();
        }
        else
        {
            AutonomyStepsPanel.Children.Clear();
            foreach (var step in task.Steps)
            {
                var icon = step.State switch
                {
                    AutonomyStepState.Completed => "✓",
                    AutonomyStepState.Running => "▶",
                    AutonomyStepState.Verifying => "◎",
                    AutonomyStepState.Recovering => "↻",
                    AutonomyStepState.Paused => "⏸",
                    AutonomyStepState.AwaitingApproval => "!",
                    AutonomyStepState.Failed => "✕",
                    AutonomyStepState.Cancelled => "–",
                    AutonomyStepState.Skipped => "↷",
                    _ => "○",
                };

                bool isCurrent = ReferenceEquals(step, activeStep) ||
                    step.State is AutonomyStepState.Running or AutonomyStepState.Verifying or AutonomyStepState.Recovering or AutonomyStepState.AwaitingApproval;

                var row = new Border
                {
                    Background = new System.Windows.Media.SolidColorBrush(isCurrent
                        ? System.Windows.Media.Color.FromArgb(28, 56, 189, 248)
                        : System.Windows.Media.Color.FromArgb(18, 255, 255, 255)),
                    BorderBrush = new System.Windows.Media.SolidColorBrush(isCurrent
                        ? System.Windows.Media.Color.FromArgb(80, 56, 189, 248)
                        : System.Windows.Media.Color.FromArgb(0, 0, 0, 0)),
                    BorderThickness = new Thickness(isCurrent ? 1 : 0),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(9, 5, 9, 5),
                    Margin = new Thickness(0, 0, 0, 4),
                };

                var stepResult = task.stepResultsSafeFind(step.StepId);
                var verifyStatus = stepResult?.VerificationStatus ?? step.VerificationStatus;
                var verifySource = stepResult?.VerificationSource ?? step.VerificationSource;
                var claimsExcluded = stepResult?.ModelClaimsExcluded ?? step.ModelClaimsExcluded;
                var approvalLabel = FormatStepApprovalLabel(step, task);
                var verifyTag = verifyStatus.HasValue ? $" · {verifyStatus.Value}" : string.Empty;
                var recoveryCount = Math.Max(step.RecoveryAttempts.Count, stepResult?.RecoveryAttempts.Count ?? 0);
                var recoveryTag = recoveryCount > 0 ? $" · {recoveryCount} recovery" : string.Empty;

                var actualResult = !string.IsNullOrWhiteSpace(step.ErrorMessage)
                    ? step.ErrorMessage
                    : !string.IsNullOrWhiteSpace(stepResult?.ActualOutput)
                        ? stepResult!.ActualOutput
                        : !string.IsNullOrWhiteSpace(step.ResultOutput)
                            ? step.ResultOutput
                            : step.PreviewSummary;

                var stack = new StackPanel();
                stack.Children.Add(new TextBlock
                {
                    Text = $"{icon}  {step.Index}. {step.Title}  · L{(int)step.Permission} · {approvalLabel}{verifyTag}{recoveryTag}",
                    Foreground = (System.Windows.Media.Brush)Application.Current.Resources["PrimaryInkBrush"],
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });

                if (_inspectingAutonomy)
                {
                    var evidenceSourceText = FormatVerificationSourceLabel(verifySource, claimsExcluded);
                    var verifiedTime = (stepResult?.VerifiedAtUtc ?? step.VerifiedAtUtc) is DateTimeOffset vt
                        ? $" · {vt.ToLocalTime():HH:mm:ss}"
                        : string.Empty;
                    var noteSuffix = !string.IsNullOrWhiteSpace(step.VerificationNote)
                        ? $" — {step.VerificationNote}"
                        : string.Empty;

                    stack.Children.Add(new TextBlock
                    {
                        Text = $"Tool: {step.ToolName} ({step.Target}) · State: {step.State} · Attempts: {step.Attempts}",
                        Foreground = (System.Windows.Media.Brush)Application.Current.Resources["MutedInkBrush"],
                        FontSize = 9.5,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(16, 2, 0, 0),
                    });
                    stack.Children.Add(new TextBlock
                    {
                        Text = $"Actual result: {actualResult}",
                        Foreground = (System.Windows.Media.Brush)Application.Current.Resources["SecondaryInkBrush"],
                        FontSize = 9.5,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(16, 1, 0, 0),
                    });
                    stack.Children.Add(new TextBlock
                    {
                        Text = $"Verification evidence: {verifyStatus?.ToString() ?? "Pending"} · {evidenceSourceText}{verifiedTime}{noteSuffix}",
                        Foreground = (System.Windows.Media.Brush)Application.Current.Resources["MutedInkBrush"],
                        FontSize = 9.5,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(16, 1, 0, 0),
                    });
                }
                else if (!string.IsNullOrWhiteSpace(actualResult))
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = actualResult,
                        Foreground = (System.Windows.Media.Brush)Application.Current.Resources["MutedInkBrush"],
                        FontSize = 9.5,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(16, 1, 0, 0),
                    });
                }

                row.Child = stack;
                AutonomyStepsPanel.Children.Add(row);
            }
        }

        if (task.PendingApproval is not null && task.Status == AutonomyTaskStatus.AwaitingApproval)
        {
            _activeApprovalPayloadHash = task.PendingApproval.PayloadHash;
            var argsText = task.PendingApproval.Args.Count == 0
                ? "none"
                : string.Join(", ", task.PendingApproval.Args.Select(kv => $"{kv.Key}={kv.Value}"));
            var remainingSec = Math.Max(0, (int)(task.PendingApproval.ExpiresAtUtc - DateTimeOffset.UtcNow).TotalSeconds);
            AutonomyApprovalHeaderText.Text = $"Confirmation required (Level 3 · expires in {remainingSec}s)";
            AutonomyApprovalPreviewText.Text = task.PendingApproval.PreviewSummary;
            AutonomyApprovalDetailsText.Text = $"Tool: {task.PendingApproval.ToolName} · Target: {task.PendingApproval.Target} · Args: {argsText}";
            AutonomyApprovalBar.Visibility = Visibility.Visible;
        }
        else
        {
            _activeApprovalPayloadHash = null;
            AutonomyApprovalBar.Visibility = Visibility.Collapsed;
        }

        bool isTerminal = NovaPermissionPolicy.IsTerminalStatus(task.Status);
        bool isPaused = task.Status == AutonomyTaskStatus.Paused;
        if (AutonomyPauseBtn is not null)
        {
            AutonomyPauseBtn.Visibility = (!isTerminal && !isPaused) ? Visibility.Visible : Visibility.Collapsed;
        }
        AutonomyResumeBtn.Visibility = ((isPaused || isTerminal) && task.Resumable) ? Visibility.Visible : Visibility.Collapsed;
        AutonomyCancelBtn.Content = (isTerminal && !isPaused) ? "Dismiss" : "Cancel";
        AutonomyReportText.Text = string.IsNullOrWhiteSpace(task.FinalReport)
            ? (isPaused ? "Task paused cleanly. Click Resume to continue." : "Executing planned steps...")
            : task.FinalReport;
        SyncWindowBounds();
    }

    private void RenderAutonomyHistoryPanel()
    {
        AutonomyHistoryPanel.Children.Clear();
        var items = _autonomyEngine?.History.Take(6).ToList() ?? new List<AutonomyTaskRecord>();
        if (items.Count == 0)
        {
            AutonomyHistoryPanel.Children.Add(new TextBlock
            {
                Text = "No recorded autonomous tasks yet.",
                Foreground = (System.Windows.Media.Brush)Application.Current.Resources["MutedInkBrush"],
                FontSize = 10.5,
                Margin = new Thickness(4, 4, 4, 4),
            });
            return;
        }

        foreach (var rec in items)
        {
            var card = new Border
            {
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(18, 255, 255, 255)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 4),
            };
            var dock = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);

            bool recTerminal = NovaPermissionPolicy.IsTerminalStatus(rec.Status);
            if (rec.Resumable && (recTerminal || rec.Status == AutonomyTaskStatus.Paused))
            {
                var resumeBtn = new Button
                {
                    Content = "Resume",
                    Style = (Style)Application.Current.Resources["GlassButtonStyle"],
                    Padding = new Thickness(7, 2, 7, 2),
                    FontSize = 9.5,
                    Margin = new Thickness(0, 0, 4, 0),
                };
                var capturedId = rec.TaskId;
                resumeBtn.Click += async (_, args) =>
                {
                    args.Handled = true;
                    _showingAutonomyHistory = false;
                    if (_autonomyEngine is not null)
                    {
                        var resumed = await _autonomyEngine.ResumeTaskAsync(capturedId);
                        Dispatcher.Invoke(() => RenderAutonomyTaskCard(resumed));
                    }
                };
                actions.Children.Add(resumeBtn);
            }

            if (recTerminal && rec.Status != AutonomyTaskStatus.Paused)
            {
                var discardBtn = new Button
                {
                    Content = "Discard",
                    Style = (Style)Application.Current.Resources["GlassButtonStyle"],
                    Padding = new Thickness(7, 2, 7, 2),
                    FontSize = 9.5,
                };
                var capturedId = rec.TaskId;
                discardBtn.Click += (_, args) =>
                {
                    args.Handled = true;
                    _autonomyEngine?.DiscardTask(capturedId);
                    RenderAutonomyHistoryPanel();
                    SyncWindowBounds();
                };
                actions.Children.Add(discardBtn);
            }

            dock.Children.Add(actions);

            var info = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            int verifiedCount = rec.Steps.Count(s => s.VerificationStatus == AutonomyVerificationStatus.Verified);
            info.Children.Add(new TextBlock
            {
                Text = $"{rec.Goal} · {NovaPermissionPolicy.FormatStatusBadge(rec.Status)}",
                Foreground = (System.Windows.Media.Brush)Application.Current.Resources["PrimaryInkBrush"],
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            info.Children.Add(new TextBlock
            {
                Text = $"{rec.StartedAtUtc.ToLocalTime():HH:mm} · {verifiedCount}/{rec.Steps.Count} verified · {rec.FinalReport}",
                Foreground = (System.Windows.Media.Brush)Application.Current.Resources["MutedInkBrush"],
                FontSize = 9.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            dock.Children.Add(info);
            card.Child = dock;
            AutonomyHistoryPanel.Children.Add(card);
        }
    }

    private void AutonomyInspectToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _inspectingAutonomy = !_inspectingAutonomy;
        var current = _autonomyEngine?.CurrentTask ?? _autonomyEngine?.History.FirstOrDefault();
        if (current is not null)
        {
            RenderAutonomyTaskCard(current);
        }
    }

    private void AutonomyHistoryToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _showingAutonomyHistory = !_showingAutonomyHistory;
        var current = _autonomyEngine?.CurrentTask ?? _autonomyEngine?.History.FirstOrDefault();
        if (current is not null)
        {
            RenderAutonomyTaskCard(current);
        }
        else
        {
            AutonomyStepsPanel.Visibility = Visibility.Collapsed;
            AutonomyHistoryPanel.Visibility = Visibility.Visible;
            RenderAutonomyHistoryPanel();
            SyncWindowBounds();
        }
    }

    private void AutonomyPause_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _autonomyEngine?.PauseActiveTask();
    }

    private async void AutonomyResume_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var current = _autonomyEngine?.CurrentTask;
        if (_autonomyEngine is null || current is null) return;
        _showingAutonomyHistory = false;
        var resumed = await _autonomyEngine.ResumeTaskAsync(current.TaskId);
        Dispatcher.Invoke(() => RenderAutonomyTaskCard(resumed));
    }

    private void AutonomyApprove_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _autonomyEngine?.RespondToPendingApproval(approve: true, expectedPayloadHash: _activeApprovalPayloadHash);
    }

    private void AutonomyDecline_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _autonomyEngine?.RespondToPendingApproval(approve: false, expectedPayloadHash: _activeApprovalPayloadHash);
    }

    private void AutonomyCancel_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var current = _autonomyEngine?.CurrentTask;
        bool isTerminal = current is null || NovaPermissionPolicy.IsTerminalStatus(current.Status);
        if (isTerminal && current?.Status != AutonomyTaskStatus.Paused)
        {
            AutonomyTaskCardBorder.Visibility = Visibility.Collapsed;
            SyncWindowBounds();
            return;
        }
        _autonomyEngine?.CancelActiveTask();
    }
}

internal static class AutonomyTaskRecordExtensions
{
    public static AutonomyStepResultRecord? stepResultsSafeFind(this AutonomyTaskRecord task, string stepId)
        => task.StepResults?.LastOrDefault(r => string.Equals(r.StepId, stepId, StringComparison.OrdinalIgnoreCase));
}
