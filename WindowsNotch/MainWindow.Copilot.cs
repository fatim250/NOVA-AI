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
    // 3. PROFILE-AWARE BROWSER & CHAT COPILOT (Mandatory Human Approval Gate)
    // ========================================================================
    private async Task RunBrowserChatCopilotAsync(ParsedCopilotWorkflow workflow)
    {
        _lastCopilotWorkflow = workflow;

        var (launched, launchMsg) = _browserCopilot.LaunchBrowserProfile(
            workflow.Browser,
            workflow.ProfileName,
            workflow.TargetUrl);

        _auditService.Append(
            category: "browser_launch",
            summary: $"{workflow.Browser} ({workflow.ProfileName}) → {workflow.Platform}",
            undoable: false);

        if (!launched)
        {
            ShowSpeechBubble(launchMsg, JangoMood.Angry, speak: true, userInitiated: true);
            return;
        }

        Dispatcher.Invoke(() =>
        {
            WritingFixCardBorder.Visibility = Visibility.Collapsed;
            ChatCopilotCardBorder.Visibility = Visibility.Visible;
            ChatCopilotHeaderText.Text = $"{workflow.Platform} · {workflow.ContactName} ({workflow.ProfileName})";
            ChatCopilotMoodText.Text = $"Opened {workflow.Browser} ({workflow.ProfileName}). Reading visible thread & analyzing vibe...";
            ChatCopilotDraftBox.Text = string.Empty;
            ChatCopilotSuggestionsPanel.Children.Clear();
            SetJangoMood(JangoMood.Surprised);
            SyncWindowBounds();
        });

        // Gather matching local chat messages if available
        var seedMsgs = _chatService.Threads
            .Where(t => t.ContactName.Contains(workflow.ContactName, StringComparison.OrdinalIgnoreCase))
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
            apiKey));

        _activeChatCopilot = analysis;

        _auditService.Append(
            category: "chat_draft",
            summary: $"Drafted {analysis.Platform} reply for {analysis.ContactName} (awaiting approval)",
            undoable: false);

        Dispatcher.Invoke(() =>
        {
            ChatCopilotHeaderText.Text = $"{analysis.Platform} · {analysis.ContactName} · {analysis.VibeTag}";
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
                    $"Draft ready for {analysis.ContactName} on {analysis.Platform}. Click Send or say yes, send it to approve.",
                    userInitiated: true);
            }
        });
    }

    private void ChatCopilotSend_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ApproveAndSendCopilotDraft();
    }

    private void ApproveAndSendCopilotDraft()
    {
        var draft = (ChatCopilotDraftBox.Text ?? string.Empty).Trim();
        if (_activeChatCopilot is null || string.IsNullOrWhiteSpace(draft)) return;

        try
        {
            if (_browserCopilot.SendGate.State != ChatSendGateState.AwaitingApproval ||
                !string.Equals(_browserCopilot.SendGate.DraftText, draft, StringComparison.Ordinal))
            {
                _browserCopilot.SendGate.StageDraft(draft);
            }

            _browserCopilot.SendGate.ApproveExplicitly();
            _browserCopilot.SendGate.ExecuteApprovedSend(approvedText =>
            {
                // Copy approved reply cleanly & paste into active chat window (or record in Chats tab)
                try { Clipboard.SetText(approvedText); } catch { }
                var matchingThread = _chatService.Threads.FirstOrDefault(t =>
                    t.ContactName.Contains(_activeChatCopilot.ContactName, StringComparison.OrdinalIgnoreCase));
                if (matchingThread is not null)
                {
                    matchingThread.Messages.Add(new ChatMessageRecord
                    {
                        Sender = "You",
                        Text = approvedText,
                        Timestamp = DateTime.Now.ToString("HH:mm"),
                        Outgoing = true,
                    });
                }
            });

            _auditService.Append(
                category: "chat_sent",
                summary: $"Sent approved {_activeChatCopilot.Platform} reply to {_activeChatCopilot.ContactName}",
                undoable: false);

            ChatCopilotCardBorder.Visibility = Visibility.Collapsed;
            ShowSpeechBubble($"Approved & sent reply to {_activeChatCopilot.ContactName}.", JangoMood.Happy, speak: false);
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
            await RunBrowserChatCopilotAsync(_lastCopilotWorkflow);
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
}
