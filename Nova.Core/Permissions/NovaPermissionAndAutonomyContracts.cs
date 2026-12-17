using System;
using System.Collections.Generic;
using System.Linq;
using Nova.Core.Security;

namespace Nova.Core.Permissions;

public enum CorePermissionLevel
{
    Level1ReadOnly = 1,
    Level2ReversibleProductivity = 2,
    Level3Consequential = 3,
}

public enum CoreVerificationStatus
{
    Verified,
    Failed,
    Unknown,
    NotRequired,
}

public sealed record PermissionToolAssessment(
    bool Allowed,
    CorePermissionLevel Level,
    bool RequiresApproval,
    string Reason);

public sealed record VerifiedEvidenceDecision(
    CoreVerificationStatus Status,
    string EvidenceSource,
    bool ModelClaimsExcluded,
    string Note);

/// <summary>
/// Canonical NOVA permission evaluator, payload-hash binder, and strict verification gate.
/// Ensures consequential L3 actions always require exact payload-hash authorization and never
/// accepts model claims as verified execution evidence.
/// </summary>
public static class NovaPermissionEvaluator
{
    private static readonly HashSet<string> Level1Tools = new(StringComparer.OrdinalIgnoreCase)
    {
        "get_system_health",
        "list_running_apps",
        "inspect_downloads",
        "inspect_workspace",
        "read_authorized_notifications",
        "get_active_context",
        "search_memory",
        "verify_file_or_process_state",
    };

    private static readonly HashSet<string> Level2Tools = new(StringComparer.OrdinalIgnoreCase)
    {
        "open_application",
        "focus_window",
        "start_focus_timer",
        "create_todo",
        "create_sandboxed_folder",
        "control_media",
        "open_documentation_url",
        "keep_pc_awake",
        "adjust_volume_safe",
    };

    private static readonly HashSet<string> Level3Tools = new(StringComparer.OrdinalIgnoreCase)
    {
        "close_application",
        "rename_sandboxed_folder",
        "delete_sandboxed_folder",
        "organize_downloads_move",
        "send_authorized_message",
        "apply_writing_replacement",
        "install_app_update",
        "restart_or_shutdown",
        "lock_workstation",
    };

    public static PermissionToolAssessment EvaluateTool(string? toolName, string? target, IReadOnlyDictionary<string, string>? args = null)
    {
        var cleanTool = (toolName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleanTool))
        {
            return new PermissionToolAssessment(false, CorePermissionLevel.Level3Consequential, true, "Missing tool name.");
        }

        if (Level1Tools.Contains(cleanTool))
        {
            return new PermissionToolAssessment(true, CorePermissionLevel.Level1ReadOnly, false, "Level 1 read-only diagnostic tool.");
        }

        if (Level2Tools.Contains(cleanTool))
        {
            return new PermissionToolAssessment(true, CorePermissionLevel.Level2ReversibleProductivity, false, "Level 2 reversible productivity tool.");
        }

        if (Level3Tools.Contains(cleanTool))
        {
            if (cleanTool.Equals("open_documentation_url", StringComparison.OrdinalIgnoreCase) &&
                args is not null && args.TryGetValue("url", out var url) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return new PermissionToolAssessment(false, CorePermissionLevel.Level3Consequential, true, "Only HTTPS documentation URLs are permitted.");
            }
            return new PermissionToolAssessment(true, CorePermissionLevel.Level3Consequential, true, $"Level 3 consequential action '{cleanTool}' requires explicit user approval.");
        }

        return new PermissionToolAssessment(false, CorePermissionLevel.Level3Consequential, true, $"Unknown tool '{cleanTool}' is blocked by default allowlist.");
    }

    public static string ComputePayloadHash(
        string toolName,
        string target,
        IReadOnlyDictionary<string, string>? args,
        string taskId,
        string stepId,
        int planRevision)
    {
        var orderedArgs = args is null
            ? string.Empty
            : string.Join("&", args.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => $"{k.Key}={k.Value}"));
        var canonical = $"{taskId}|{stepId}|rev={planRevision}|tool={toolName}|target={target}|args={orderedArgs}";
        return NovaPayloadIntegrity.ComputeSha256Hex(canonical);
    }

    public static bool IsApprovalBindingValid(string? expectedHash, string? approvedHash) =>
        !string.IsNullOrWhiteSpace(expectedHash) &&
        !string.IsNullOrWhiteSpace(approvedHash) &&
        NovaPayloadIntegrity.FixedTimeEquals(expectedHash, approvedHash);

    /// <summary>
    /// Enforces the NOVA 4.3/4.5 rule: NEVER accept an AI/LLM self-report as verified execution evidence.
    /// </summary>
    public static VerifiedEvidenceDecision ValidateRuntimeVerification(
        bool toolSucceeded,
        CoreVerificationStatus claimedStatus,
        string? evidenceSource,
        string? note)
    {
        var cleanSource = (evidenceSource ?? "unverified").Trim();
        bool isModelClaim =
            cleanSource.Contains("model", StringComparison.OrdinalIgnoreCase) ||
            cleanSource.Contains("llm", StringComparison.OrdinalIgnoreCase) ||
            cleanSource.Contains("ai_claim", StringComparison.OrdinalIgnoreCase) ||
            cleanSource.Equals("unverified", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(cleanSource);

        if (isModelClaim)
        {
            return new VerifiedEvidenceDecision(
                Status: toolSucceeded ? CoreVerificationStatus.Unknown : CoreVerificationStatus.Failed,
                EvidenceSource: "rejected_model_claim",
                ModelClaimsExcluded: true,
                Note: "Model-generated claims are excluded from verified execution evidence; runtime verifier check required.");
        }

        return new VerifiedEvidenceDecision(
            Status: toolSucceeded ? claimedStatus : CoreVerificationStatus.Failed,
            EvidenceSource: cleanSource,
            ModelClaimsExcluded: true,
            Note: NovaSecretRedactor.Redact(note ?? "Verified by runtime tool check."));
    }
}
