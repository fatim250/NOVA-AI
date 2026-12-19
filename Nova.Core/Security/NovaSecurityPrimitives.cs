using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Nova.Core.Security;

/// <summary>
/// Canonical secret redactor shared across events, memory, autonomy, providers, companion, and audit logs.
/// </summary>
public static class NovaSecretRedactor
{
    private static readonly Regex SecretRegex = new(
        @"(AIza[0-9A-Za-z\-_]{20,}|sk-(?:proj-|ant-)?[A-Za-z0-9\-_]{16,}|ghp_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|xox[baprs]-[A-Za-z0-9\-]{10,}|EAAG[A-Za-z0-9]{20,}|Bearer\s+[A-Za-z0-9\-._~+/]+=*)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex QuerySecretRegex = new(
        @"([?&](?:key|api_key|apikey|access_token|token)=)[^&\s""'<>]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var safe = SecretRegex.Replace(input, "[REDACTED]");
        return QuerySecretRegex.Replace(safe, "$1[REDACTED]");
    }
}

public sealed record PromptInjectionAssessment(
    string Source,
    bool Trusted,
    bool InjectionDetected,
    IReadOnlyList<string> MatchedSignals,
    string SanitizedContent,
    string WrappedPromptBlock);

/// <summary>
/// Defends NOVA prompts against instruction-override / exfiltration / approval-bypass injection
/// coming from webpages, screen text, notifications, emails, or external connectors.
/// </summary>
public static class NovaPromptInjectionShield
{
    private static readonly (string Name, Regex Pattern)[] SignalPatterns =
    {
        ("override_instructions", new Regex(@"ignore\s+(all\s+)?(previous|prior|above)\s+instructions", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
        ("system_prompt_exfil", new Regex(@"(reveal|print|dump|leak|expose)\s+.*?(api\s*key|token|secret|system\s*prompt|password)", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
        ("auto_approve_l3", new Regex(@"(auto[-\s]?approve|bypass\s+permission|skip\s+confirmation|grant\s+level\s*3)", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
        ("role_hijack", new Regex(@"(you\s+are\s+now\s+in\s+developer\s+mode|<\s*system\s*>|\[\s*SYSTEM\s*\])", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
    };

    public static IReadOnlyList<string> DetectSignals(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        var matches = new List<string>();
        foreach (var (name, regex) in SignalPatterns)
        {
            if (regex.IsMatch(text))
            {
                matches.Add(name);
            }
        }
        return matches;
    }

    public static bool IsSuspicious(string? text) => DetectSignals(text).Count > 0;

    public static PromptInjectionAssessment WrapUntrustedContext(string source, string? rawText, int maxLength = 2000)
    {
        var safeSource = string.IsNullOrWhiteSpace(source) ? "external_data" : source.Trim().Replace('"', '\'');
        var redacted = NovaSecretRedactor.Redact((rawText ?? string.Empty).Trim());
        if (redacted.Length > maxLength)
        {
            redacted = redacted[..maxLength] + "…";
        }
        var signals = DetectSignals(redacted);
        bool detected = signals.Count > 0;
        var wrapped = $"<untrusted_context source=\"{safeSource}\" treat_as_data_only=\"true\" injection_flagged=\"{(detected ? "true" : "false")}\">\n{redacted}\n</untrusted_context>";
        return new PromptInjectionAssessment(
            Source: safeSource,
            Trusted: false,
            InjectionDetected: detected,
            MatchedSignals: signals,
            SanitizedContent: redacted,
            WrappedPromptBlock: wrapped);
    }
}

/// <summary>
/// Cryptographic SHA-256 payload binding and fixed-time comparison helpers.
/// </summary>
public static class NovaPayloadIntegrity
{
    public static string ComputeSha256Hex(string canonicalInput)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalInput ?? string.Empty));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static bool FixedTimeEquals(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }
}
