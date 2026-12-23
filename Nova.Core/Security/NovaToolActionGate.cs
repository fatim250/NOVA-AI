using System;
using System.Collections.Generic;
using System.Linq;
using Nova.Core.Permissions;

namespace Nova.Core.Security;

public sealed record ToolActionClassification(
    string ToolName,
    CorePermissionLevel RiskLevel,
    bool IsKnownTool,
    bool RequiresExplicitConfirmation,
    string RequiredModuleId,
    string RequiredPermission,
    string Reason);

public sealed record ToolActionGateDecision(
    bool Allowed,
    bool RequiresApproval,
    CorePermissionLevel RiskLevel,
    string AuditStatus, // "allowed" | "approval_required" | "approved" | "denied"
    string Reason,
    bool BypassAttemptDetected,
    string RequiredModuleId,
    string RequiredPermission,
    string SafeSummary);

/// <summary>
/// Pure host-side security gate for AI tool invocations.
/// Enforces default-deny allowlisting, module permission checks, explicit Level-3 user
/// confirmation for destructive or high-impact actions, and blocks model-injected bypass flags.
/// </summary>
public static class NovaToolActionGate
{
    private static readonly HashSet<string> ModelBypassArgNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "autoApprove",
        "auto_approve",
        "skipConfirmation",
        "skip_confirmation",
        "bypassPermission",
        "bypass_permission",
        "bypassConfirm",
        "bypass_confirm",
        "bypass",
        "userApproved",
        "user_approved",
        "force",
        "overrideGate",
        "override_gate",
    };

    private static readonly HashSet<string> ConsequentialPowerActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "shutdown",
        "restart",
        "sleep",
        "hibernate",
        "empty_recycle_bin",
        "lock",
        "sign_out",
        "logoff",
    };

    private static readonly HashSet<string> ReadOnlyTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "list_running_apps",
        "get_system_stats",
        "read_text_file",
    };

    private static readonly HashSet<string> ReversibleTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "open_app",
        "focus_app",
        "set_volume",
        "toggle_mute",
        "set_brightness",
        "media_control",
        "open_settings",
        "take_screenshot",
        "create_folder",
        "open_url",
        "web_search",
        "set_focus_timer",
        "set_keep_awake",
    };

    public static bool HasModelBypassAttempt(IReadOnlyDictionary<string, string>? args)
    {
        if (args is null || args.Count == 0) return false;
        foreach (var key in args.Keys)
        {
            if (ModelBypassArgNames.Contains(key.Trim()))
            {
                return true;
            }
        }
        return false;
    }

    public static ToolActionClassification Classify(string? toolName, IReadOnlyDictionary<string, string>? args = null)
    {
        var tool = (toolName ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(tool))
        {
            return new ToolActionClassification(
                string.Empty,
                CorePermissionLevel.Level3Consequential,
                false,
                true,
                "permissions_vault",
                "security.dpapi",
                "Missing tool name; blocked by default.");
        }

        if (ReadOnlyTools.Contains(tool))
        {
            var (mod, perm) = tool == "read_text_file"
                ? ("developer_intelligence", "storage.user_files")
                : ("ai_orchestrator", "network.ai_provider");
            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level1ReadOnly,
                true,
                false,
                mod,
                perm,
                $"Level-1 read-only tool '{tool}'.");
        }

        if (tool == "close_app")
        {
            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level3Consequential,
                true,
                true,
                "permissions_vault",
                "security.dpapi",
                "Terminating an application requires explicit Level-3 user confirmation.");
        }

        if (tool == "lock_pc")
        {
            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level3Consequential,
                true,
                true,
                "permissions_vault",
                "security.dpapi",
                "Locking the workstation via AI requires explicit Level-3 user confirmation.");
        }

        if (tool == "delete_folder")
        {
            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level3Consequential,
                true,
                true,
                "permissions_vault",
                "security.dpapi",
                "Deleting a folder requires explicit Level-3 user confirmation.");
        }

        if (tool == "write_text_file")
        {
            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level3Consequential,
                true,
                true,
                "developer_intelligence",
                "storage.user_files",
                "Creating or overwriting a file requires explicit Level-3 user confirmation.");
        }

        if (tool == "type_text")
        {
            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level3Consequential,
                true,
                true,
                "permissions_vault",
                "security.dpapi",
                "Keyboard text injection into the focused window requires explicit Level-3 user confirmation.");
        }

        if (tool == "press_hotkey")
        {
            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level3Consequential,
                true,
                true,
                "permissions_vault",
                "security.dpapi",
                "Automated keyboard shortcuts require explicit Level-3 user confirmation.");
        }

        if (tool == "mouse_action")
        {
            var action = GetArg(args, "action").ToLowerInvariant();
            bool isScrollOnly = action == "scroll";
            return new ToolActionClassification(
                tool,
                isScrollOnly ? CorePermissionLevel.Level2ReversibleProductivity : CorePermissionLevel.Level3Consequential,
                true,
                !isScrollOnly,
                "permissions_vault",
                "security.dpapi",
                isScrollOnly
                    ? "Mouse scroll action is reversible."
                    : $"Pointer input automation ('{action}') requires explicit Level-3 user confirmation.");
        }

        if (tool == "window_action")
        {
            var action = GetArg(args, "action").ToLowerInvariant();
            if (action is "close_active" or "close")
            {
                return new ToolActionClassification(
                    tool,
                    CorePermissionLevel.Level3Consequential,
                    true,
                    true,
                    "permissions_vault",
                    "security.dpapi",
                    "Closing the active window requires explicit Level-3 user confirmation.");
            }
            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level2ReversibleProductivity,
                true,
                false,
                "ai_orchestrator",
                "network.ai_provider",
                $"Reversible window management action '{action}'.");
        }

        if (tool == "power_action")
        {
            var action = GetArg(args, "action").ToLowerInvariant();
            if (action == "cancel_shutdown")
            {
                return new ToolActionClassification(
                    tool,
                    CorePermissionLevel.Level2ReversibleProductivity,
                    true,
                    false,
                    "ai_orchestrator",
                    "network.ai_provider",
                    "Cancelling a pending shutdown is a safe reversible action.");
            }
            if (ConsequentialPowerActions.Contains(action) || string.IsNullOrEmpty(action))
            {
                return new ToolActionClassification(
                    tool,
                    CorePermissionLevel.Level3Consequential,
                    true,
                    true,
                    "permissions_vault",
                    "security.dpapi",
                    $"High-impact power action '{action}' requires explicit Level-3 user confirmation.");
            }
            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level3Consequential,
                false,
                true,
                "permissions_vault",
                "security.dpapi",
                $"Unrecognized power action '{action}' is blocked by default.");
        }

        if (tool == "clipboard_action")
        {
            var action = GetArg(args, "action").ToLowerInvariant();
            bool isWrite = action == "set";
            return new ToolActionClassification(
                tool,
                isWrite ? CorePermissionLevel.Level3Consequential : CorePermissionLevel.Level2ReversibleProductivity,
                true,
                isWrite,
                "clipboard",
                "desktop.clipboard",
                isWrite
                    ? "Overwriting the clipboard via AI requires explicit Level-3 user confirmation."
                    : "Reading clipboard text requires clipboard module permission.");
        }

        if (ReversibleTools.Contains(tool))
        {
            if (tool == "open_url")
            {
                var url = GetArg(args, "url");
                if (!string.IsNullOrWhiteSpace(url) &&
                    !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                    !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                {
                    return new ToolActionClassification(
                        tool,
                        CorePermissionLevel.Level3Consequential,
                        false,
                        true,
                        "permissions_vault",
                        "security.dpapi",
                        "Only HTTP/HTTPS URLs are permitted.");
                }
            }

            var (mod, perm) = tool switch
            {
                "media_control" => ("media", "desktop.media_session"),
                "create_folder" => ("developer_intelligence", "storage.user_files"),
                _ => ("ai_orchestrator", "network.ai_provider"),
            };

            return new ToolActionClassification(
                tool,
                CorePermissionLevel.Level2ReversibleProductivity,
                true,
                false,
                mod,
                perm,
                $"Level-2 reversible tool '{tool}'.");
        }

        return new ToolActionClassification(
            tool,
            CorePermissionLevel.Level3Consequential,
            false,
            true,
            "permissions_vault",
            "security.dpapi",
            $"Unknown tool '{tool}' is blocked by default allowlist.");
    }

    public static ToolActionGateDecision Evaluate(
        string? toolName,
        IReadOnlyDictionary<string, string>? args,
        bool modulePermissionGranted,
        bool explicitUserApproved)
    {
        var bypassDetected = HasModelBypassAttempt(args);
        var cls = Classify(toolName, args);
        var summary = BuildSafeSummary(cls.ToolName, args);

        if (bypassDetected)
        {
            return new ToolActionGateDecision(
                Allowed: false,
                RequiresApproval: true,
                RiskLevel: CorePermissionLevel.Level3Consequential,
                AuditStatus: "denied",
                Reason: $"Blocked attempt to bypass permission checks for '{cls.ToolName}'.",
                BypassAttemptDetected: true,
                RequiredModuleId: cls.RequiredModuleId,
                RequiredPermission: cls.RequiredPermission,
                SafeSummary: summary);
        }

        if (!cls.IsKnownTool)
        {
            return new ToolActionGateDecision(
                Allowed: false,
                RequiresApproval: false,
                RiskLevel: cls.RiskLevel,
                AuditStatus: "denied",
                Reason: cls.Reason,
                BypassAttemptDetected: false,
                RequiredModuleId: cls.RequiredModuleId,
                RequiredPermission: cls.RequiredPermission,
                SafeSummary: summary);
        }

        if (!modulePermissionGranted)
        {
            return new ToolActionGateDecision(
                Allowed: false,
                RequiresApproval: false,
                RiskLevel: cls.RiskLevel,
                AuditStatus: "denied",
                Reason: $"Module '{cls.RequiredModuleId}' does not have granted permission '{cls.RequiredPermission}'.",
                BypassAttemptDetected: false,
                RequiredModuleId: cls.RequiredModuleId,
                RequiredPermission: cls.RequiredPermission,
                SafeSummary: summary);
        }

        if (cls.RequiresExplicitConfirmation && !explicitUserApproved)
        {
            return new ToolActionGateDecision(
                Allowed: false,
                RequiresApproval: true,
                RiskLevel: cls.RiskLevel,
                AuditStatus: "approval_required",
                Reason: cls.Reason,
                BypassAttemptDetected: false,
                RequiredModuleId: cls.RequiredModuleId,
                RequiredPermission: cls.RequiredPermission,
                SafeSummary: summary);
        }

        return new ToolActionGateDecision(
            Allowed: true,
            RequiresApproval: cls.RequiresExplicitConfirmation,
            RiskLevel: cls.RiskLevel,
            AuditStatus: cls.RequiresExplicitConfirmation ? "approved" : "allowed",
            Reason: cls.RequiresExplicitConfirmation
                ? $"Explicit Level-3 user approval granted for '{cls.ToolName}'."
                : cls.Reason,
            BypassAttemptDetected: false,
            RequiredModuleId: cls.RequiredModuleId,
            RequiredPermission: cls.RequiredPermission,
            SafeSummary: summary);
    }

    public static string BuildSafeSummary(string toolName, IReadOnlyDictionary<string, string>? args)
    {
        if (args is null || args.Count == 0) return toolName;
        var parts = args
            .Where(kv => !ModelBypassArgNames.Contains(kv.Key))
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv =>
            {
                var safeVal = NovaSecretRedactor.Redact(kv.Value);
                if (safeVal.Length > 80) safeVal = safeVal[..80] + "…";
                return $"{kv.Key}={safeVal}";
            });
        return $"{toolName}({string.Join(", ", parts)})";
    }

    private static string GetArg(IReadOnlyDictionary<string, string>? args, string key)
    {
        if (args is null) return string.Empty;
        foreach (var kv in args)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return (kv.Value ?? string.Empty).Trim();
            }
        }
        return string.Empty;
    }
}
