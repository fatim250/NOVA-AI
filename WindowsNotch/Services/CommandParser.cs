using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace WindowsNotch.Services;

public enum ActionStepKind
{
    LaunchApp,
    LaunchBrowserProfile,
    OpenAndAnalyzeChat,
    SendApprovedReply,
    CancelSend,
    WritingFix,
    UndoLast,
}

public sealed class ActionPlanStep
{
    public ActionStepKind Kind { get; set; }
    public string? AppName { get; set; }
    public BrowserKind Browser { get; set; } = BrowserKind.Chrome;
    public string? ProfileQuery { get; set; }
    public string? TargetUrl { get; set; }
    public string? Platform { get; set; }
    public string? ContactName { get; set; }
    public string? GoalTone { get; set; }
    public string? MessageText { get; set; }
    public WritingTone WritingTone { get; set; } = WritingTone.Natural;
}

public sealed class ParsedActionPlan
{
    public List<ActionPlanStep> Steps { get; } = new();
    public bool HasActionSteps => Steps.Count > 0;
    public string Summary => Steps.Count == 0
        ? string.Empty
        : string.Join(" → ", Steps.Select(s => s.Kind switch
        {
            ActionStepKind.LaunchApp => $"LaunchApp({s.AppName})",
            ActionStepKind.LaunchBrowserProfile => $"LaunchBrowserProfile({s.Browser}, {s.ProfileQuery ?? "Default"})",
            ActionStepKind.OpenAndAnalyzeChat => $"OpenAndAnalyzeChat({s.Platform}, {s.ContactName}, {s.GoalTone})",
            ActionStepKind.SendApprovedReply => "SendApprovedReply",
            ActionStepKind.CancelSend => "CancelSend",
            ActionStepKind.WritingFix => $"WritingFix({s.WritingTone})",
            ActionStepKind.UndoLast => "UndoLast",
            _ => s.Kind.ToString(),
        }));
}

/// <summary>
/// Multi-step natural-language command router for Windows Notch.
/// Converts single prompts (e.g. "Open Chrome Profile 1, open Instagram, check my messages with Person1,
/// analyze our conversation, and help me reply / flirt naturally") into an executable chained action plan:
///   LaunchApp / LaunchBrowserProfile / OpenAndAnalyzeChat / SendApprovedReply / WritingFix / UndoLast.
/// </summary>
public static class CommandParser
{
    private static readonly HashSet<string> NotchTabNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "media", "apps", "shelf", "control", "controls", "chats", "chat",
        "search", "activity", "alerts", "notifications", "todo", "to-do", "tasks"
    };

    public static string ResolvePlatformUrl(string platform) => (platform ?? string.Empty).ToLowerInvariant() switch
    {
        "whatsapp" => "https://web.whatsapp.com/",
        "telegram" => "https://web.telegram.org/",
        "messenger" => "https://www.messenger.com/",
        _ => "https://www.instagram.com/direct/inbox/",
    };

    public static ParsedActionPlan ParseActionPlan(string? rawInput, string defaultChromeProfile = "Profile 1")
    {
        var plan = new ParsedActionPlan();
        var clean = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(clean)) return plan;
        var lower = clean.ToLowerInvariant();

        // 1. Explicit send approval / cancel / undo
        if (Regex.IsMatch(clean, @"^(yes,?\s*send(\s+it)?|confirm\s*&?\s*send|send\s+it(\s+now)?|go\s+ahead\s+and\s+send)$", RegexOptions.IgnoreCase))
        {
            plan.Steps.Add(new ActionPlanStep { Kind = ActionStepKind.SendApprovedReply });
            return plan;
        }
        if (Regex.IsMatch(clean, @"^(cancel(\s+send|\s+draft)?|don'?t\s+send|never\s*mind|abort\s+send)$", RegexOptions.IgnoreCase))
        {
            plan.Steps.Add(new ActionPlanStep { Kind = ActionStepKind.CancelSend });
            return plan;
        }
        if (Regex.IsMatch(clean, @"^(undo(\s+last)?|revert(\s+that|\s+last)?|undo\s+text|undo\s+rename)$", RegexOptions.IgnoreCase))
        {
            plan.Steps.Add(new ActionPlanStep { Kind = ActionStepKind.UndoLast });
            return plan;
        }

        // 2. Writing / grammar fix
        if (Regex.IsMatch(lower, @"\b(fix\s+my\s+text|fix\s+(this|my)\s+(grammar|spelling|typos?|writing)|proofread|polish\s+my\s+text|correct\s+my\s+text)\b"))
        {
            var tone = WritingAssistantService.ParseTone(lower);
            var quoted = Regex.Match(clean, @"[:""]\s*([^""]+?)\s*""?$");
            plan.Steps.Add(new ActionPlanStep
            {
                Kind = ActionStepKind.WritingFix,
                WritingTone = tone,
                MessageText = quoted.Success && quoted.Groups[1].Value.Trim().Length >= 4
                    ? quoted.Groups[1].Value.Trim()
                    : null,
            });
            return plan;
        }

        // 3. Detect browser profile + social/DM multi-step workflow
        bool mentionsChrome = Regex.IsMatch(lower, @"\b(google\s+)?chrome\b");
        bool mentionsEdge = Regex.IsMatch(lower, @"\b(microsoft\s+)?edge\b");
        bool mentionsProfile = lower.Contains("profile");
        bool mentionsPlatform = Regex.IsMatch(lower, @"\b(instagram|ig|whatsapp|telegram|messenger)\b");
        bool mentionsChatIntent = Regex.IsMatch(lower,
            @"\b(check\s+(my\s+)?(messages?|dms?|chat)?|messages?\s+(with|from)|analyze\s+(our\s+)?(conversation|chat|thread)|help\s+me\s+(reply|flirt|respond)|read\s+(my\s+)?(dms?|messages?)|dm\s+with)\b");

        string? detectedPlatform = null;
        if (Regex.IsMatch(lower, @"\b(instagram|ig)\b")) detectedPlatform = "Instagram";
        else if (lower.Contains("whatsapp")) detectedPlatform = "WhatsApp";
        else if (lower.Contains("telegram")) detectedPlatform = "Telegram";
        else if (lower.Contains("messenger")) detectedPlatform = "Messenger";

        string? extractedContact = ExtractContactName(clean);
        bool hasDmWorkflow = mentionsChatIntent || (mentionsPlatform && !string.IsNullOrEmpty(extractedContact));

        if ((mentionsChrome || mentionsEdge) && (mentionsProfile || mentionsPlatform || hasDmWorkflow))
        {
            var browser = mentionsEdge && !mentionsChrome ? BrowserKind.Edge : BrowserKind.Chrome;
            var profileQuery = ExtractProfileQuery(clean) ?? defaultChromeProfile;
            var platform = detectedPlatform ?? (hasDmWorkflow ? "Instagram" : null);
            var targetUrl = platform is not null ? ResolvePlatformUrl(platform) : ExtractDirectUrlOrSite(lower);

            plan.Steps.Add(new ActionPlanStep
            {
                Kind = ActionStepKind.LaunchBrowserProfile,
                Browser = browser,
                ProfileQuery = profileQuery,
                TargetUrl = targetUrl,
                Platform = platform,
            });

            if (hasDmWorkflow)
            {
                plan.Steps.Add(new ActionPlanStep
                {
                    Kind = ActionStepKind.OpenAndAnalyzeChat,
                    Platform = platform ?? "Instagram",
                    ContactName = extractedContact ?? "Contact",
                    GoalTone = ExtractGoalTone(lower),
                });
            }
            return plan;
        }

        // Chat copilot request without naming a browser explicitly (e.g. "check my Instagram messages with Person1 and help me flirt")
        if (hasDmWorkflow)
        {
            var platform = detectedPlatform ?? "Instagram";
            plan.Steps.Add(new ActionPlanStep
            {
                Kind = ActionStepKind.LaunchBrowserProfile,
                Browser = BrowserKind.Chrome,
                ProfileQuery = ExtractProfileQuery(clean) ?? defaultChromeProfile,
                TargetUrl = ResolvePlatformUrl(platform),
                Platform = platform,
            });
            plan.Steps.Add(new ActionPlanStep
            {
                Kind = ActionStepKind.OpenAndAnalyzeChat,
                Platform = platform,
                ContactName = extractedContact ?? "Contact",
                GoalTone = ExtractGoalTone(lower),
            });
            return plan;
        }

        // 4. Universal Desktop App Launch / Switch ("open Chrome", "launch VS Code", "switch to Spotify", "open WhatsApp")
        var launchMatch = Regex.Match(clean, @"^(?:open|launch|start|run|switch\s+to|focus)\s+(.+)$", RegexOptions.IgnoreCase);
        if (launchMatch.Success)
        {
            var rawTarget = launchMatch.Groups[1].Value.Trim().TrimEnd('.', '!', '?');
            // Let existing Notch tab navigation handle exact Notch tab names ("open media", "open control", etc.)
            if (!string.IsNullOrWhiteSpace(rawTarget) && !NotchTabNames.Contains(rawTarget))
            {
                // Support chained "open spotify and open vscode"
                var segments = Regex.Split(rawTarget, @"\s+(?:and\s+then|then|and)\s+(?:open|launch|start)\s+", RegexOptions.IgnoreCase);
                foreach (var seg in segments)
                {
                    var app = seg.Trim();
                    if (string.IsNullOrWhiteSpace(app) || NotchTabNames.Contains(app)) continue;
                    plan.Steps.Add(new ActionPlanStep
                    {
                        Kind = ActionStepKind.LaunchApp,
                        AppName = app,
                    });
                }
            }
        }

        return plan;
    }

    private static string? ExtractProfileQuery(string clean)
    {
        var numMatch = Regex.Match(clean, @"\bprofile\s+(\d{1,2})\b", RegexOptions.IgnoreCase);
        if (numMatch.Success) return $"Profile {numMatch.Groups[1].Value}";

        if (Regex.IsMatch(clean, @"\bdefault\s+profile\b|\bprofile\s+default\b", RegexOptions.IgnoreCase))
            return "Default";

        // Named profiles like "Chrome profile Work", "profile 'Personal'", "Work profile"
        var quoted = Regex.Match(clean, @"\bprofile\s+[""']([^""']{1,40})[""']", RegexOptions.IgnoreCase);
        if (quoted.Success) return quoted.Groups[1].Value.Trim();

        var afterWord = Regex.Match(clean, @"\bprofile\s+([A-Za-z][A-Za-z0-9 _.-]{0,28}?)(?=\s*(?:,|then\b|and\b|open\b|to\b|check\b|with\b|$))", RegexOptions.IgnoreCase);
        if (afterWord.Success)
        {
            var candidate = afterWord.Groups[1].Value.Trim();
            if (!Regex.IsMatch(candidate, @"^(and|then|open|check|with|to|for|in)$", RegexOptions.IgnoreCase))
                return candidate;
        }

        var beforeProfile = Regex.Match(clean, @"\b(?:chrome|edge)\s+([A-Za-z][A-Za-z0-9_-]{1,24})\s+profile\b", RegexOptions.IgnoreCase);
        if (beforeProfile.Success) return beforeProfile.Groups[1].Value.Trim();

        return null;
    }

    private static string? ExtractContactName(string clean)
    {
        // Matches "with Person1", "from Person1", "check Person1", "message Person1"
        var withMatch = Regex.Match(
            clean,
            @"\b(?:with|from)\s+([A-Za-z0-9_.-]+(?:\s+[A-Za-z0-9_.-]+)?)(?=\s*(?:,|then\b|and\b|analyze\b|help\b|reply\b|flirt\b|on\b|$))",
            RegexOptions.IgnoreCase);
        if (withMatch.Success)
        {
            var c = withMatch.Groups[1].Value.Trim();
            if (!IsStopWord(c)) return c;
        }

        var checkMatch = Regex.Match(
            clean,
            @"\bcheck\s+(?:my\s+)?(?:messages?\s+(?:with|from)\s+|dms?\s+(?:with|from)\s+)?([A-Za-z0-9_.-]+)(?=\s*(?:,|then\b|and\b|analyze\b|help\b|reply\b|flirt\b|$))",
            RegexOptions.IgnoreCase);
        if (checkMatch.Success)
        {
            var c = checkMatch.Groups[1].Value.Trim();
            if (!IsStopWord(c)) return c;
        }

        return null;
    }

    private static bool IsStopWord(string candidate) =>
        Regex.IsMatch(candidate, @"^(my|the|chrome|edge|instagram|ig|whatsapp|telegram|messenger|messages?|dms?|chat|conversation|profile)$", RegexOptions.IgnoreCase);

    private static string ExtractGoalTone(string lower)
    {
        if (lower.Contains("flirt")) return "flirt naturally";
        if (lower.Contains("professional") || lower.Contains("formal")) return "reply professionally";
        if (lower.Contains("witty") || lower.Contains("funny")) return "reply playfully and witty";
        return "reply naturally";
    }

    private static string? ExtractDirectUrlOrSite(string lower)
    {
        var urlMatch = Regex.Match(lower, @"https://[^\s,]+");
        if (urlMatch.Success) return urlMatch.Value.TrimEnd('.', ')', ',');
        if (lower.Contains("youtube")) return "https://www.youtube.com/";
        if (lower.Contains("gmail")) return "https://mail.google.com/";
        if (lower.Contains("github")) return "https://github.com/";
        return null;
    }
}
