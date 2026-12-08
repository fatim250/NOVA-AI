using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotch.Services;

public enum BrowserKind
{
    Chrome,
    Edge,
}

public enum CopilotWorkflowKind
{
    None,
    WritingFix,
    BrowserChatCopilot,
    ConfirmSend,
    CancelSend,
    UndoLast,
}

public sealed class ParsedCopilotWorkflow
{
    public CopilotWorkflowKind Kind { get; set; } = CopilotWorkflowKind.None;
    public BrowserKind Browser { get; set; } = BrowserKind.Chrome;
    public string ProfileName { get; set; } = "Profile 1";
    public string Platform { get; set; } = "Instagram";
    public string TargetUrl { get; set; } = "https://www.instagram.com/direct/inbox/";
    public string ContactName { get; set; } = string.Empty;
    public string Goal { get; set; } = "reply naturally";
    public WritingTone Tone { get; set; } = WritingTone.Natural;
    public string? ExplicitText { get; set; }
}

public sealed class ReplySuggestionOption
{
    public string Style { get; set; } = "Warm & Genuine";
    public string Text { get; set; } = string.Empty;
}

public sealed class ChatAnalysisResult
{
    public bool Success { get; set; }
    public string ContactName { get; set; } = string.Empty;
    public string Platform { get; set; } = "Instagram";
    public string ProfileName { get; set; } = "Profile 1";
    public string MoodSummary { get; set; } = string.Empty;
    public string VibeTag { get; set; } = "Warm Vibe";
    public string ResponseStyle { get; set; } = "Casual";
    public List<string> RecentTopics { get; } = new();
    public List<ReplySuggestionOption> Suggestions { get; } = new();
    public bool SuggestLoveEyes { get; set; }
    public string? ErrorMessage { get; set; }
}

public enum ChatSendGateState
{
    Idle,
    Analyzing,
    AwaitingApproval,
    ApprovedSending,
    Sent,
    Cancelled,
}

/// <summary>
/// Enforces the mandatory Human-in-the-Loop send gate: NO chat reply can ever be sent
/// until the user explicitly approves the current draft revision.
/// </summary>
public sealed class ChatSendGateStateMachine
{
    public ChatSendGateState State { get; private set; } = ChatSendGateState.Idle;
    public string ContactName { get; private set; } = string.Empty;
    public string Platform { get; private set; } = "Instagram";
    public string ProfileName { get; private set; } = "Profile 1";
    public string DraftText { get; private set; } = string.Empty;
    public bool ExplicitUserApproved { get; private set; }
    public int Revision { get; private set; }

    public void BeginAnalysis(string contactName, string platform, string profileName)
    {
        State = ChatSendGateState.Analyzing;
        ContactName = contactName;
        Platform = platform;
        ProfileName = profileName;
        DraftText = string.Empty;
        ExplicitUserApproved = false;
        Revision++;
    }

    public void StageDraft(string draftText)
    {
        var clean = (draftText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(clean)) throw new ArgumentException("Draft text cannot be empty.");
        DraftText = clean;
        ExplicitUserApproved = false;
        State = ChatSendGateState.AwaitingApproval;
        Revision++;
    }

    public void ApproveExplicitly()
    {
        if (State != ChatSendGateState.AwaitingApproval || string.IsNullOrWhiteSpace(DraftText))
        {
            throw new InvalidOperationException("No staged draft is awaiting approval.");
        }
        ExplicitUserApproved = true;
        State = ChatSendGateState.ApprovedSending;
    }

    public void ExecuteApprovedSend(Action<string> sendAction)
    {
        if (State != ChatSendGateState.ApprovedSending || !ExplicitUserApproved)
        {
            throw new InvalidOperationException("Safety gate blocked auto-send: explicit user approval is required.");
        }
        sendAction(DraftText);
        State = ChatSendGateState.Sent;
        ExplicitUserApproved = false;
    }

    public void Cancel()
    {
        State = ChatSendGateState.Cancelled;
        ExplicitUserApproved = false;
        DraftText = string.Empty;
    }
}

/// <summary>
/// Profile-Aware Browser &amp; Chat Copilot:
/// - Safely launches Chrome/Edge with validated --profile-directory via ProcessStartInfo.ArgumentList
///   (never asks for or stores social passwords, never concatenates shell strings)
/// - Inspects visible thread via local Chrome CDP (127.0.0.1:9222) or Windows UI Automation (reflection)
///   with graceful fallback to on-demand screenshot analysis
/// - Generates 3 tailored reply options and enforces mandatory human confirmation before send
/// </summary>
public sealed class BrowserChatCopilot
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(18) };
    private static readonly Regex SafeProfileRx = new(@"^[A-Za-z0-9 _.-]{1,48}$", RegexOptions.Compiled);

    public ChatSendGateStateMachine SendGate { get; } = new();

    public static string? SanitizeProfileDirectory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim().Trim('"', '\'').Trim();
        if (trimmed.Length == 0 || trimmed.Length > 48) return null;
        if (trimmed.StartsWith('-') ||
            trimmed.Contains("--", StringComparison.Ordinal) ||
            trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Contains('/') ||
            trimmed.Contains('\\') ||
            Regex.IsMatch(trimmed, @"[;&|`$<>'""\r\n\t]"))
        {
            return null;
        }
        return SafeProfileRx.IsMatch(trimmed) ? trimmed : null;
    }

    public static bool TryValidateHttpsUrl(string? raw, out string safeUrl)
    {
        safeUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            safeUrl = uri.AbsoluteUri;
            return true;
        }
        return false;
    }

    public ParsedCopilotWorkflow ParseWorkflowCommand(string raw, string defaultProfile = "Profile 1")
    {
        var clean = (raw ?? string.Empty).Trim();
        var lower = clean.ToLowerInvariant();
        if (string.IsNullOrEmpty(clean)) return new ParsedCopilotWorkflow();

        if (Regex.IsMatch(clean, @"^(yes,?\s*send(\s+it)?|confirm\s*&?\s*send|send\s+it(\s+now)?)$", RegexOptions.IgnoreCase))
            return new ParsedCopilotWorkflow { Kind = CopilotWorkflowKind.ConfirmSend };

        if (Regex.IsMatch(clean, @"^(cancel(\s+send|\s+draft)?|don'?t\s+send|never\s*mind)$", RegexOptions.IgnoreCase))
            return new ParsedCopilotWorkflow { Kind = CopilotWorkflowKind.CancelSend };

        if (Regex.IsMatch(clean, @"^(undo(\s+last)?|revert(\s+that|\s+last)?)$", RegexOptions.IgnoreCase))
            return new ParsedCopilotWorkflow { Kind = CopilotWorkflowKind.UndoLast };

        if (Regex.IsMatch(lower, @"\b(fix\s+my\s+text|fix\s+(this|my)\s+(grammar|spelling|typos?|writing)|proofread|polish\s+my\s+text)\b"))
        {
            var tone = WritingAssistantService.ParseTone(lower);
            return new ParsedCopilotWorkflow { Kind = CopilotWorkflowKind.WritingFix, Tone = tone };
        }

        bool mentionsProfile = Regex.IsMatch(lower, @"\b(chrome|edge)\b") && lower.Contains("profile");
        bool mentionsChat = Regex.IsMatch(lower, @"\b(check\s+(my\s+)?messages?|analyze\s+(our\s+)?(conversation|chat|thread)|help\s+me\s+(reply|flirt|respond)|read\s+(my\s+)?(dms?|messages?))\b");

        if (mentionsProfile || mentionsChat)
        {
            var browser = lower.Contains("edge") ? BrowserKind.Edge : BrowserKind.Chrome;
            var profile = defaultProfile;
            var numMatch = Regex.Match(clean, @"\bprofile\s+(\d{1,2})\b", RegexOptions.IgnoreCase);
            if (numMatch.Success) profile = $"Profile {numMatch.Groups[1].Value}";
            else if (Regex.IsMatch(lower, @"\bdefault\s+profile\b")) profile = "Default";

            string platform = "Instagram";
            string targetUrl = "https://www.instagram.com/direct/inbox/";
            if (lower.Contains("whatsapp")) { platform = "WhatsApp"; targetUrl = "https://web.whatsapp.com/"; }
            else if (lower.Contains("telegram")) { platform = "Telegram"; targetUrl = "https://web.telegram.org/"; }
            else if (lower.Contains("messenger")) { platform = "Messenger"; targetUrl = "https://www.messenger.com/"; }

            string contact = "Contact";
            var contactMatch = Regex.Match(
                clean,
                @"\b(?:with|from|to)\s+([A-Za-z0-9_.-]+(?:\s+[A-Za-z0-9_.-]+)?)(?=\s*(?:,|and\b|analyze\b|help\b|reply\b|flirt\b|$))",
                RegexOptions.IgnoreCase);
            if (contactMatch.Success)
            {
                var candidate = contactMatch.Groups[1].Value.Trim();
                if (!Regex.IsMatch(candidate, @"^(my|the|chrome|edge|instagram|whatsapp|messages?)$", RegexOptions.IgnoreCase))
                {
                    contact = candidate;
                }
            }

            string goal = lower.Contains("flirt") ? "flirt naturally" : "reply naturally";
            return new ParsedCopilotWorkflow
            {
                Kind = CopilotWorkflowKind.BrowserChatCopilot,
                Browser = browser,
                ProfileName = SanitizeProfileDirectory(profile) ?? "Profile 1",
                Platform = platform,
                TargetUrl = targetUrl,
                ContactName = contact,
                Goal = goal,
            };
        }

        return new ParsedCopilotWorkflow();
    }

    /// <summary>
    /// Safely launches Chrome or Edge with the requested profile directory using ArgumentList
    /// (zero shell string concatenation, strictly HTTPS URLs).
    /// </summary>
    public (bool Launched, string Message) LaunchBrowserProfile(BrowserKind browser, string profileName, string httpsUrl)
    {
        var safeProfile = SanitizeProfileDirectory(profileName);
        if (safeProfile is null)
        {
            return (false, $"Blocked unsafe browser profile name: '{profileName}'.");
        }
        if (!TryValidateHttpsUrl(httpsUrl, out var safeUrl))
        {
            return (false, "Only HTTPS URLs are permitted for browser copilot launch.");
        }

        var exePath = ResolveBrowserExecutable(browser);
        if (string.IsNullOrEmpty(exePath))
        {
            return (false, $"{browser} executable was not found on this PC.");
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add($"--profile-directory={safeProfile}");
            psi.ArgumentList.Add(safeUrl);
            Process.Start(psi);
            return (true, $"Opened {browser} ({safeProfile}) to {safeUrl}.");
        }
        catch (Exception ex)
        {
            return (false, $"Could not launch {browser}: {ex.Message}");
        }
    }

    private static string ResolveBrowserExecutable(BrowserKind browser)
    {
        string[] candidates = browser == BrowserKind.Edge
            ? new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
                "msedge.exe",
            }
            : new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe"),
                "chrome.exe",
            };

        return candidates.FirstOrDefault(File.Exists) ?? candidates[^1];
    }

    /// <summary>
    /// Attempts to read visible browser/chat text via local Chrome CDP (127.0.0.1:9222/json)
    /// and Windows UI Automation reflection without requiring NuGet packages.
    /// </summary>
    public async Task<string> ReadVisibleContextSnippetAsync(CancellationToken ct = default)
    {
        var sb = new StringBuilder();

        // 1. Probe local Chrome CDP tab titles if user runs Chrome with --remote-debugging-port=9222
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMilliseconds(450));
            var json = await Http.GetStringAsync("http://127.0.0.1:9222/json", cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in doc.RootElement.EnumerateArray().Take(4))
                {
                    if (item.TryGetProperty("title", out var tProp))
                    {
                        var title = tProp.GetString();
                        if (!string.IsNullOrWhiteSpace(title)) sb.AppendLine($"Tab: {title}");
                    }
                }
            }
        }
        catch
        {
            // CDP not enabled; fall back gracefully
        }

        // 2. Reflection probe of System.Windows.Automation.AutomationElement.FocusedElement (zero NuGet)
        try
        {
            var uiaAsm = Assembly.Load("UIAutomationClient");
            var elemType = uiaAsm.GetType("System.Windows.Automation.AutomationElement");
            var focused = elemType?.GetProperty("FocusedElement", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var current = focused?.GetType().GetProperty("Current")?.GetValue(focused);
            var name = current?.GetType().GetProperty("Name")?.GetValue(current) as string;
            if (!string.IsNullOrWhiteSpace(name))
            {
                sb.AppendLine($"Focused UI Element: {name}");
            }
        }
        catch
        {
            // UIA unavailable; graceful fallback
        }

        return sb.ToString().Trim();
    }

    public async Task<ChatAnalysisResult> AnalyzeConversationAsync(
        string contactName,
        string platform,
        string profileName,
        string goal,
        IEnumerable<string> recentMessages,
        string geminiApiKey,
        CancellationToken ct = default)
    {
        SendGate.BeginAnalysis(contactName, platform, profileName);
        var uiSnippet = await ReadVisibleContextSnippetAsync(ct).ConfigureAwait(false);
        var joinedMsgs = string.Join("\n", recentMessages.TakeLast(12));
        bool wantsFlirty = goal.Contains("flirt", StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(geminiApiKey))
        {
            try
            {
                var endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent?key={Uri.EscapeDataString(geminiApiKey)}";
                var prompt =
                    $"Analyze this {platform} chat with {contactName} (goal: {goal}). " +
                    $"Visible UI context: {uiSnippet}\nRecent messages:\n{joinedMsgs}\n" +
                    "Return strict JSON with keys: moodSummary, vibeTag, responseStyle, recentTopics (string[]), " +
                    "suggestions (array of 3 objects with style in ['Playful/Flirty','Warm & Genuine','Short & Witty'] and text). " +
                    "All replies are drafts for human approval only.";

                var payload = new
                {
                    contents = new[] { new { parts = new[] { new { text = prompt } } } },
                    generationConfig = new { responseMimeType = "application/json" }
                };

                using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
                };
                using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(body);
                    var rawJson = doc.RootElement
                        .GetProperty("candidates")[0]
                        .GetProperty("content")
                        .GetProperty("parts")[0]
                        .GetProperty("text")
                        .GetString();

                    if (!string.IsNullOrWhiteSpace(rawJson))
                    {
                        using var inner = JsonDocument.Parse(rawJson);
                        var res = new ChatAnalysisResult
                        {
                            Success = true,
                            ContactName = contactName,
                            Platform = platform,
                            ProfileName = profileName,
                            MoodSummary = inner.RootElement.TryGetProperty("moodSummary", out var m) ? m.GetString() ?? "Friendly vibe." : "Friendly vibe.",
                            VibeTag = inner.RootElement.TryGetProperty("vibeTag", out var v) ? v.GetString() ?? "Warm Vibe" : "Warm Vibe",
                            ResponseStyle = inner.RootElement.TryGetProperty("responseStyle", out var rs) ? rs.GetString() ?? "Casual" : "Casual",
                            SuggestLoveEyes = wantsFlirty,
                        };
                        if (inner.RootElement.TryGetProperty("suggestions", out var sArr) && sArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in sArr.EnumerateArray().Take(3))
                            {
                                var st = item.TryGetProperty("style", out var sp) ? sp.GetString() ?? "Warm & Genuine" : "Warm & Genuine";
                                var tx = item.TryGetProperty("text", out var tp) ? tp.GetString() ?? string.Empty : string.Empty;
                                if (!string.IsNullOrWhiteSpace(tx))
                                {
                                    res.Suggestions.Add(new ReplySuggestionOption { Style = st, Text = tx.Trim() });
                                }
                            }
                        }
                        if (res.Suggestions.Count > 0)
                        {
                            SendGate.StageDraft(res.Suggestions[0].Text);
                            return res;
                        }
                    }
                }
            }
            catch
            {
                // Fall back to safe local coaching suggestions below
            }
        }

        var fallback = new ChatAnalysisResult
        {
            Success = true,
            ContactName = contactName,
            Platform = platform,
            ProfileName = profileName,
            MoodSummary = $"Opened {platform} ({profileName}) for {contactName}. Review the visible thread and pick or edit a draft below.",
            VibeTag = wantsFlirty ? "Playful & Warm" : "Friendly & Open",
            ResponseStyle = "Natural & concise",
            SuggestLoveEyes = wantsFlirty,
        };
        fallback.Suggestions.Add(new ReplySuggestionOption
        {
            Style = "Playful/Flirty",
            Text = $"Not gonna lie, you just made my day better — when are we grabbing that coffee?",
        });
        fallback.Suggestions.Add(new ReplySuggestionOption
        {
            Style = "Warm & Genuine",
            Text = $"Good to hear from you! I'd love to catch up properly sometime this week.",
        });
        fallback.Suggestions.Add(new ReplySuggestionOption
        {
            Style = "Short & Witty",
            Text = $"Say less — name the time and I'm there.",
        });
        SendGate.StageDraft(fallback.Suggestions[0].Text);
        return fallback;
    }
}
