using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotchPro.Services;

public enum AutonomyTaskStatus
{
    Created,
    Waiting,
    Understanding,
    Planning,
    Validating,
    AwaitingApproval,
    Ready,
    Executing,
    Running,
    Verifying,
    Recovering,
    Paused,
    Completed,
    PartiallyCompleted,
    Failed,
    Cancelled
}

public enum PermissionLevel
{
    Level1ReadOnly = 1,
    Level2ReversibleProductivity = 2,
    Level3Consequential = 3
}

public enum AutonomyStepState
{
    Pending,
    AwaitingApproval,
    Running,
    Verifying,
    Recovering,
    Paused,
    Completed,
    Failed,
    Skipped,
    Cancelled
}

public enum AutonomyVerificationStatus
{
    Verified,
    Failed,
    Unknown,
    NotRequired
}

public enum AutonomyVerificationStrategy
{
    ProcessOrWindowCheck,
    DirectoryExistsCheck,
    FileMoveAuditCheck,
    TelemetrySnapshotCheck,
    None
}

public sealed class AutonomyStepRetryPolicy
{
    public int MaxRetries { get; set; } = 1;
    public bool RetryOnTimeout { get; set; } = true;
    public bool AllowNonIdempotentRetry { get; set; }
}

public sealed class AutonomyInterpretedIntent
{
    public string Category { get; set; } = "system_health";
    public string Objective { get; set; } = string.Empty;
    public bool IsFeasible { get; set; } = true;
    public int EstimatedStepCount { get; set; }
    public string? MissingInfoQuestion { get; set; }
}

public sealed class AutonomyRecoveryAttempt
{
    public int Attempt { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Strategy { get; set; } = string.Empty;
    public bool Succeeded { get; set; }
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AutonomyStepResultRecord
{
    public string StepId { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public bool Succeeded { get; set; }
    public string ActualOutput { get; set; } = string.Empty;
    public AutonomyVerificationStatus VerificationStatus { get; set; } = AutonomyVerificationStatus.Unknown;
    public string VerificationNote { get; set; } = string.Empty;
    public string VerificationSource { get; set; } = "unverified";
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public bool ModelClaimsExcluded { get; set; } = true;
    public List<AutonomyRecoveryAttempt> RecoveryAttempts { get; set; } = new();
    public long DurationMs { get; set; }
    public DateTimeOffset ExecutedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? ErrorCode { get; set; }
}

public sealed class AutonomyPolicyOptions
{
    public int MaxStepsPerTask { get; set; } = 8;
    public int MaxRetriesPerRecoverableStep { get; set; } = 2;
    public int MaxToolDurationMs { get; set; } = 15_000;
    public int MaxTaskDurationMs { get; set; } = 120_000;
    public int MaxConcurrentTasks { get; set; } = 1;
    public int ApprovalTimeoutMs { get; set; } = 120_000;
    public int MaxHistoryEntries { get; set; } = 30;
    public bool AllowLevel1Auto { get; set; } = true;
    public bool AllowLevel2Auto { get; set; } = true;
    public bool RequireLevel3Approval { get; set; } = true;
}

public sealed class AutonomyToolResult
{
    public bool Success { get; init; }
    public string Output { get; init; } = string.Empty;
    public bool Verified { get; init; }
    public AutonomyVerificationStatus VerificationStatus { get; init; } = AutonomyVerificationStatus.Unknown;
    public string VerificationNote { get; init; } = string.Empty;
    public bool Recoverable { get; init; }
    public string? ErrorCode { get; init; }
}

public sealed class AutonomyPlanStep
{
    public string StepId { get; set; } = $"step_{Guid.NewGuid():N}"[..11];
    public int Index { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public Dictionary<string, string> Args { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Dependencies { get; set; } = new();
    public PermissionLevel Permission { get; set; } = PermissionLevel.Level1ReadOnly;
    public string ExpectedOutcome { get; set; } = string.Empty;
    public AutonomyVerificationStrategy VerificationStrategy { get; set; } = AutonomyVerificationStrategy.None;
    public AutonomyStepRetryPolicy RetryPolicy { get; set; } = new();
    public bool Optional { get; set; }
    public AutonomyStepState State { get; set; } = AutonomyStepState.Pending;
    public string? ApprovalPayloadHash { get; set; }
    public string? ApprovedHash { get; set; }
    public int? ApprovalPlanRevision { get; set; }
    public DateTimeOffset? ApprovalExpiresAtUtc { get; set; }
    public string PreviewSummary { get; set; } = string.Empty;
    public string? ResultOutput { get; set; }
    public AutonomyVerificationStatus? VerificationStatus { get; set; }
    public string? VerificationNote { get; set; }
    public string? VerificationSource { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public bool ModelClaimsExcluded { get; set; } = true;
    public string? ErrorMessage { get; set; }
    public int Attempts { get; set; }
    public List<AutonomyRecoveryAttempt> RecoveryAttempts { get; set; } = new();

    public string ComputeCanonicalPayloadHash(string taskId = "", int planRevision = 1) =>
        NovaPermissionPolicy.ComputePayloadHash(ToolName, Target, Args, taskId, StepId, planRevision);

    public bool HasValidApproval(string taskId, int planRevision, DateTimeOffset nowUtc)
    {
        if (Permission != PermissionLevel.Level3Consequential) return true;
        if (string.IsNullOrEmpty(ApprovedHash)) return false;
        if (ApprovalPlanRevision != planRevision) return false;
        if (ApprovalExpiresAtUtc.HasValue && nowUtc > ApprovalExpiresAtUtc.Value) return false;
        return string.Equals(ApprovedHash, ComputeCanonicalPayloadHash(taskId, planRevision), StringComparison.Ordinal);
    }
}

public sealed class AutonomyApprovalRequest
{
    public string TaskId { get; set; } = string.Empty;
    public string StepId { get; set; } = string.Empty;
    public int PlanRevision { get; set; } = 1;
    public string ToolName { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public Dictionary<string, string> Args { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string Reason { get; set; } = string.Empty;
    public string PreviewSummary { get; set; } = string.Empty;
    public PermissionLevel Permission { get; set; } = PermissionLevel.Level3Consequential;
    public string PayloadHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAtUtc { get; set; } = DateTimeOffset.UtcNow.AddMinutes(2);
}

public sealed class AutonomyTaskRecord
{
    public string TaskId { get; set; } = $"task_{Guid.NewGuid():N}"[..13];
    public string Goal { get; set; } = string.Empty;
    public string UserRequest { get; set; } = string.Empty;
    public AutonomyInterpretedIntent InterpretedIntent { get; set; } = new();
    public int PlanRevision { get; set; } = 1;
    public AutonomyTaskStatus Status { get; set; } = AutonomyTaskStatus.Created;
    public int CurrentStepIndex { get; set; } = -1;
    public List<AutonomyPlanStep> Steps { get; set; } = new();
    public List<AutonomyStepResultRecord> StepResults { get; set; } = new();
    public List<PermissionLevel> RequiredPermissions { get; set; } = new();
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public string FinalReport { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public string? FailureReason { get; set; }
    public bool Resumable { get; set; }
    public string? ContextSummary { get; set; }
    public List<string> MemoryHints { get; set; } = new();
    [JsonIgnore]
    public AutonomyApprovalRequest? PendingApproval { get; set; }
}

public sealed record AutonomyToolArgSpec(
    string Name,
    bool Required,
    string Type,
    int? MinInt = null,
    int? MaxInt = null,
    int MaxLength = 260);

public sealed record NovaToolDefinition(
    string Name,
    string Description,
    PermissionLevel Permission,
    bool Idempotent,
    AutonomyVerificationStrategy DefaultVerification,
    int DefaultTimeoutMs,
    IReadOnlyList<AutonomyToolArgSpec> ArgsSchema);

public sealed record AutonomyPlanValidationResult(bool Valid, IReadOnlyList<string> Errors);

public static class NovaAuditRedactor
{
    private static readonly Regex SecretPatterns = new(
        @"(AIza[0-9A-Za-z_\-]{20,}|sk-[0-9A-Za-z_\-]{16,}|Bearer\s+[0-9A-Za-z._\-]{12,}|(?:api[_-]?key|password|passphrase|secret|token)\s*[:=]\s*\S+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return SecretPatterns.Replace(input, "[REDACTED]");
    }
}

public static class NovaToolRegistry
{
    private static readonly Dictionary<string, NovaToolDefinition> Tools = new(StringComparer.OrdinalIgnoreCase)
    {
        ["inspect_downloads"] = new(
            "inspect_downloads",
            "Inspect loose top-level files in Downloads without modifying them.",
            PermissionLevel.Level1ReadOnly,
            Idempotent: true,
            AutonomyVerificationStrategy.DirectoryExistsCheck,
            10_000,
            new[] { new AutonomyToolArgSpec("path", true, "safe_path", MaxLength: 260) }),

        ["read_system_status"] = new(
            "read_system_status",
            "Read local CPU, memory, battery, and network telemetry snapshot.",
            PermissionLevel.Level1ReadOnly,
            Idempotent: true,
            AutonomyVerificationStrategy.TelemetrySnapshotCheck,
            8_000,
            Array.Empty<AutonomyToolArgSpec>()),

        ["list_running_apps"] = new(
            "list_running_apps",
            "List active desktop applications and memory footprint.",
            PermissionLevel.Level1ReadOnly,
            Idempotent: true,
            AutonomyVerificationStrategy.TelemetrySnapshotCheck,
            8_000,
            Array.Empty<AutonomyToolArgSpec>()),

        ["check_project_folder"] = new(
            "check_project_folder",
            "Verify that a workspace directory exists safely.",
            PermissionLevel.Level1ReadOnly,
            Idempotent: true,
            AutonomyVerificationStrategy.DirectoryExistsCheck,
            8_000,
            new[] { new AutonomyToolArgSpec("path", true, "safe_path", MaxLength: 260) }),

        ["launch_app"] = new(
            "launch_app",
            "Launch an installed desktop application via SafeAppManager.",
            PermissionLevel.Level2ReversibleProductivity,
            Idempotent: true,
            AutonomyVerificationStrategy.ProcessOrWindowCheck,
            12_000,
            new[] { new AutonomyToolArgSpec("app", true, "string", MaxLength: 100) }),

        ["create_folder"] = new(
            "create_folder",
            "Create a sandboxed folder in Desktop, Documents, or Downloads.",
            PermissionLevel.Level2ReversibleProductivity,
            Idempotent: false,
            AutonomyVerificationStrategy.None,
            8_000,
            new[]
            {
                new AutonomyToolArgSpec("name", true, "string", MaxLength: 120),
                new AutonomyToolArgSpec("root", false, "string", MaxLength: 32),
            }),

        ["open_url"] = new(
            "open_url",
            "Open a validated HTTPS documentation or repository URL.",
            PermissionLevel.Level2ReversibleProductivity,
            Idempotent: true,
            AutonomyVerificationStrategy.None,
            10_000,
            new[] { new AutonomyToolArgSpec("url", true, "https_url", MaxLength: 500) }),

        ["start_focus_timer"] = new(
            "start_focus_timer",
            "Start a bounded focus session timer.",
            PermissionLevel.Level2ReversibleProductivity,
            Idempotent: true,
            AutonomyVerificationStrategy.None,
            5_000,
            new[] { new AutonomyToolArgSpec("minutes", true, "integer", MinInt: 1, MaxInt: 180) }),

        ["media_control"] = new(
            "media_control",
            "Control active local media playback.",
            PermissionLevel.Level2ReversibleProductivity,
            Idempotent: true,
            AutonomyVerificationStrategy.None,
            5_000,
            new[] { new AutonomyToolArgSpec("action", true, "string", MaxLength: 32) }),

        ["organize_downloads_move"] = new(
            "organize_downloads_move",
            "Move loose Downloads files into category subfolders without overwriting.",
            PermissionLevel.Level3Consequential,
            Idempotent: false,
            AutonomyVerificationStrategy.FileMoveAuditCheck,
            25_000,
            new[]
            {
                new AutonomyToolArgSpec("path", true, "safe_path", MaxLength: 260),
                new AutonomyToolArgSpec("mode", true, "string", MaxLength: 60),
            }),

        ["delete_folder"] = new(
            "delete_folder",
            "Soft-delete a sandboxed folder to the Windows Recycle Bin.",
            PermissionLevel.Level3Consequential,
            Idempotent: false,
            AutonomyVerificationStrategy.None,
            12_000,
            new[]
            {
                new AutonomyToolArgSpec("name", true, "string", MaxLength: 120),
                new AutonomyToolArgSpec("root", false, "string", MaxLength: 32),
            }),

        ["close_app"] = new(
            "close_app",
            "Gracefully close a non-protected user application.",
            PermissionLevel.Level3Consequential,
            Idempotent: true,
            AutonomyVerificationStrategy.ProcessOrWindowCheck,
            10_000,
            new[] { new AutonomyToolArgSpec("app", true, "string", MaxLength: 100) }),

        ["power_action"] = new(
            "power_action",
            "Execute a Windows power action with explicit approval.",
            PermissionLevel.Level3Consequential,
            Idempotent: false,
            AutonomyVerificationStrategy.None,
            10_000,
            new[] { new AutonomyToolArgSpec("action", true, "string", MaxLength: 32) }),

        ["send_external_message"] = new(
            "send_external_message",
            "Send an external message after explicit per-message approval.",
            PermissionLevel.Level3Consequential,
            Idempotent: false,
            AutonomyVerificationStrategy.None,
            15_000,
            new[]
            {
                new AutonomyToolArgSpec("recipient", true, "string", MaxLength: 120),
                new AutonomyToolArgSpec("message", true, "string", MaxLength: 2000),
            }),
    };

    public static bool TryGet(string? toolName, out NovaToolDefinition definition)
    {
        var key = (toolName ?? string.Empty).Trim();
        return Tools.TryGetValue(key, out definition!);
    }

    public static IReadOnlyCollection<NovaToolDefinition> All => Tools.Values;

    public static (bool Valid, string Reason) ValidateArguments(
        NovaToolDefinition def,
        IReadOnlyDictionary<string, string> args)
    {
        var allowedKeys = new HashSet<string>(def.ArgsSchema.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var key in args.Keys)
        {
            if (!allowedKeys.Contains(key))
            {
                return (false, $"Invalid argument '{key}' for tool '{def.Name}'.");
            }
        }

        foreach (var spec in def.ArgsSchema)
        {
            args.TryGetValue(spec.Name, out var rawVal);
            var trimmed = (rawVal ?? string.Empty).Trim();

            if (spec.Required && string.IsNullOrEmpty(trimmed))
            {
                return (false, $"Missing required argument '{spec.Name}' for tool '{def.Name}'.");
            }
            if (string.IsNullOrEmpty(trimmed)) continue;

            if (trimmed.Length > spec.MaxLength)
            {
                return (false, $"Argument '{spec.Name}' exceeds maximum length ({spec.MaxLength}).");
            }

            switch (spec.Type)
            {
                case "integer":
                    if (!int.TryParse(trimmed, out int parsed))
                    {
                        return (false, $"Argument '{spec.Name}' must be an integer.");
                    }
                    if (spec.MinInt.HasValue && parsed < spec.MinInt.Value)
                    {
                        return (false, $"Argument '{spec.Name}' must be >= {spec.MinInt.Value}.");
                    }
                    if (spec.MaxInt.HasValue && parsed > spec.MaxInt.Value)
                    {
                        return (false, $"Argument '{spec.Name}' must be <= {spec.MaxInt.Value}.");
                    }
                    break;

                case "https_url":
                    if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
                        !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                    {
                        return (false, $"Argument '{spec.Name}' must be a valid https:// URL.");
                    }
                    break;

                case "safe_path":
                    if (trimmed.Contains("..", StringComparison.Ordinal))
                    {
                        return (false, "Blocked by safety policy: path traversal ('..') is prohibited.");
                    }
                    if (Regex.IsMatch(trimmed, @"^[A-Za-z]:\\(Windows|Program Files|ProgramData)(\\|$)", RegexOptions.IgnoreCase))
                    {
                        return (false, "Blocked by safety policy: protected Windows system path is prohibited.");
                    }
                    break;
            }
        }

        return (true, "Arguments validated.");
    }
}

public static class NovaPermissionPolicy
{
    private static readonly HashSet<string> BlockedShellTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "shell", "run_shell", "exec", "cmd", "powershell", "pwsh", "bash", "sh", "eval", "raw_command"
    };

    private static readonly Dictionary<AutonomyTaskStatus, HashSet<AutonomyTaskStatus>> AllowedTransitions = new()
    {
        [AutonomyTaskStatus.Created] = new() { AutonomyTaskStatus.Understanding, AutonomyTaskStatus.Planning, AutonomyTaskStatus.Cancelled, AutonomyTaskStatus.Failed },
        [AutonomyTaskStatus.Waiting] = new() { AutonomyTaskStatus.Understanding, AutonomyTaskStatus.Planning, AutonomyTaskStatus.Cancelled, AutonomyTaskStatus.Failed },
        [AutonomyTaskStatus.Understanding] = new() { AutonomyTaskStatus.Planning, AutonomyTaskStatus.Completed, AutonomyTaskStatus.Failed, AutonomyTaskStatus.Cancelled },
        [AutonomyTaskStatus.Planning] = new() { AutonomyTaskStatus.Validating, AutonomyTaskStatus.Ready, AutonomyTaskStatus.Paused, AutonomyTaskStatus.Failed, AutonomyTaskStatus.Cancelled },
        [AutonomyTaskStatus.Validating] = new() { AutonomyTaskStatus.Ready, AutonomyTaskStatus.AwaitingApproval, AutonomyTaskStatus.Paused, AutonomyTaskStatus.Failed, AutonomyTaskStatus.Cancelled },
        [AutonomyTaskStatus.Ready] = new() { AutonomyTaskStatus.Executing, AutonomyTaskStatus.Running, AutonomyTaskStatus.AwaitingApproval, AutonomyTaskStatus.Paused, AutonomyTaskStatus.Cancelled, AutonomyTaskStatus.Failed },
        [AutonomyTaskStatus.AwaitingApproval] = new() { AutonomyTaskStatus.Ready, AutonomyTaskStatus.Executing, AutonomyTaskStatus.Running, AutonomyTaskStatus.Paused, AutonomyTaskStatus.Cancelled, AutonomyTaskStatus.Failed, AutonomyTaskStatus.PartiallyCompleted },
        [AutonomyTaskStatus.Executing] = new() { AutonomyTaskStatus.Verifying, AutonomyTaskStatus.Recovering, AutonomyTaskStatus.AwaitingApproval, AutonomyTaskStatus.Paused, AutonomyTaskStatus.Completed, AutonomyTaskStatus.PartiallyCompleted, AutonomyTaskStatus.Failed, AutonomyTaskStatus.Cancelled },
        [AutonomyTaskStatus.Running] = new() { AutonomyTaskStatus.Verifying, AutonomyTaskStatus.Recovering, AutonomyTaskStatus.AwaitingApproval, AutonomyTaskStatus.Paused, AutonomyTaskStatus.Completed, AutonomyTaskStatus.PartiallyCompleted, AutonomyTaskStatus.Failed, AutonomyTaskStatus.Cancelled },
        [AutonomyTaskStatus.Verifying] = new() { AutonomyTaskStatus.Executing, AutonomyTaskStatus.Running, AutonomyTaskStatus.Recovering, AutonomyTaskStatus.AwaitingApproval, AutonomyTaskStatus.Paused, AutonomyTaskStatus.Completed, AutonomyTaskStatus.PartiallyCompleted, AutonomyTaskStatus.Failed, AutonomyTaskStatus.Cancelled },
        [AutonomyTaskStatus.Recovering] = new() { AutonomyTaskStatus.Executing, AutonomyTaskStatus.Running, AutonomyTaskStatus.Verifying, AutonomyTaskStatus.Paused, AutonomyTaskStatus.PartiallyCompleted, AutonomyTaskStatus.Failed, AutonomyTaskStatus.Cancelled },
        [AutonomyTaskStatus.Paused] = new() { AutonomyTaskStatus.Validating, AutonomyTaskStatus.Ready, AutonomyTaskStatus.Executing, AutonomyTaskStatus.Running, AutonomyTaskStatus.PartiallyCompleted, AutonomyTaskStatus.Failed, AutonomyTaskStatus.Cancelled },
        [AutonomyTaskStatus.Completed] = new(),
        [AutonomyTaskStatus.PartiallyCompleted] = new(),
        [AutonomyTaskStatus.Failed] = new(),
        [AutonomyTaskStatus.Cancelled] = new(),
    };

    public static bool IsTerminalStatus(AutonomyTaskStatus status) =>
        status is AutonomyTaskStatus.Completed or AutonomyTaskStatus.PartiallyCompleted or AutonomyTaskStatus.Failed or AutonomyTaskStatus.Cancelled;

    public static bool CanTransition(AutonomyTaskStatus from, AutonomyTaskStatus to)
    {
        if (from == to) return !IsTerminalStatus(from);
        return AllowedTransitions.TryGetValue(from, out var next) && next.Contains(to);
    }

    public static (bool Allowed, PermissionLevel Level, string Reason) EvaluateTool(
        string toolName,
        string target,
        IReadOnlyDictionary<string, string> args)
    {
        var cleanTool = (toolName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleanTool))
        {
            return (false, PermissionLevel.Level3Consequential, "Tool name is empty.");
        }

        if (BlockedShellTools.Contains(cleanTool) ||
            cleanTool.Contains("shell", StringComparison.OrdinalIgnoreCase) ||
            cleanTool.Contains("powershell", StringComparison.OrdinalIgnoreCase))
        {
            return (false, PermissionLevel.Level3Consequential,
                $"Blocked by safety policy: unrestricted shell tool '{cleanTool}' is not permitted.");
        }

        if (!NovaToolRegistry.TryGet(cleanTool, out var def))
        {
            return (false, PermissionLevel.Level3Consequential,
                $"Blocked by safety policy: unknown tool '{cleanTool}' is not registered.");
        }

        var (valid, reason) = NovaToolRegistry.ValidateArguments(def, args);
        if (!valid)
        {
            return (false, def.Permission, reason);
        }

        return (true, def.Permission, "Tool validated.");
    }

    public static string ComputePayloadHash(
        string toolName,
        string target,
        IReadOnlyDictionary<string, string> args,
        string taskId = "",
        string stepId = "",
        int planRevision = 1)
    {
        var canonical = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in args)
        {
            canonical[kv.Key] = kv.Value ?? string.Empty;
        }
        var raw = $"{taskId.Trim()}|{stepId.Trim()}|rev:{planRevision}|{toolName.Trim().ToLowerInvariant()}|{(target ?? string.Empty).Trim()}|{JsonSerializer.Serialize(canonical)}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string FormatStatusBadge(AutonomyTaskStatus status) => status switch
    {
        AutonomyTaskStatus.Created => "Created",
        AutonomyTaskStatus.Waiting => "Waiting",
        AutonomyTaskStatus.Understanding => "Understanding",
        AutonomyTaskStatus.Planning => "Planning",
        AutonomyTaskStatus.Validating => "Validating",
        AutonomyTaskStatus.AwaitingApproval => "Awaiting Approval",
        AutonomyTaskStatus.Ready => "Ready",
        AutonomyTaskStatus.Executing or AutonomyTaskStatus.Running => "Executing",
        AutonomyTaskStatus.Verifying => "Verifying",
        AutonomyTaskStatus.Recovering => "Recovering",
        AutonomyTaskStatus.Completed => "Completed",
        AutonomyTaskStatus.PartiallyCompleted => "Partially Completed",
        AutonomyTaskStatus.Failed => "Failed",
        AutonomyTaskStatus.Cancelled => "Cancelled",
        _ => status.ToString(),
    };
}

public sealed class AutonomyTaskHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;
    private readonly int _maxEntries;
    private readonly object _fileLock = new();

    public AutonomyTaskHistoryStore(string dataDirectory, int maxEntries = 30)
    {
        Directory.CreateDirectory(dataDirectory);
        _filePath = Path.Combine(dataDirectory, "autonomy-tasks.json");
        _maxEntries = Math.Clamp(maxEntries, 5, 100);
    }

    public List<AutonomyTaskRecord> Load()
    {
        lock (_fileLock)
        {
            try
            {
                if (!File.Exists(_filePath)) return new List<AutonomyTaskRecord>();
                var json = File.ReadAllText(_filePath);
                var list = JsonSerializer.Deserialize<List<AutonomyTaskRecord>>(json, JsonOptions);
                if (list is null) return new List<AutonomyTaskRecord>();

                foreach (var record in list)
                {
                    record.PendingApproval = null;
                    foreach (var step in record.Steps)
                    {
                        if (step.Permission == PermissionLevel.Level3Consequential)
                        {
                            step.ApprovedHash = null;
                            step.ApprovalExpiresAtUtc = null;
                        }
                    }
                }
                return list.Take(_maxEntries).ToList();
            }
            catch
            {
                return new List<AutonomyTaskRecord>();
            }
        }
    }

    public void Save(IEnumerable<AutonomyTaskRecord> records)
    {
        lock (_fileLock)
        {
            try
            {
                var sanitized = records
                    .Take(_maxEntries)
                    .Select(Sanitize)
                    .ToList();
                var json = JsonSerializer.Serialize(sanitized, JsonOptions);
                var tmpPath = _filePath + ".tmp";
                File.WriteAllText(tmpPath, json, Encoding.UTF8);
                File.Move(tmpPath, _filePath, overwrite: true);
            }
            catch
            {
                // Ignore non-fatal persistence errors
            }
        }
    }

    private static AutonomyTaskRecord Sanitize(AutonomyTaskRecord src)
    {
        var copy = new AutonomyTaskRecord
        {
            TaskId = src.TaskId,
            Goal = NovaAuditRedactor.Redact(src.Goal),
            UserRequest = NovaAuditRedactor.Redact(src.UserRequest),
            InterpretedIntent = new AutonomyInterpretedIntent
            {
                Category = src.InterpretedIntent.Category,
                Objective = NovaAuditRedactor.Redact(src.InterpretedIntent.Objective),
                IsFeasible = src.InterpretedIntent.IsFeasible,
                EstimatedStepCount = src.InterpretedIntent.EstimatedStepCount,
                MissingInfoQuestion = src.InterpretedIntent.MissingInfoQuestion is null
                    ? null
                    : NovaAuditRedactor.Redact(src.InterpretedIntent.MissingInfoQuestion),
            },
            PlanRevision = src.PlanRevision,
            Status = src.Status,
            CurrentStepIndex = src.CurrentStepIndex,
            RequiredPermissions = src.RequiredPermissions.ToList(),
            CreatedAtUtc = src.CreatedAtUtc,
            StartedAtUtc = src.StartedAtUtc,
            CompletedAtUtc = src.CompletedAtUtc,
            FinalReport = NovaAuditRedactor.Redact(src.FinalReport),
            ErrorMessage = src.ErrorMessage is null ? null : NovaAuditRedactor.Redact(src.ErrorMessage),
            FailureReason = src.FailureReason is null ? null : NovaAuditRedactor.Redact(src.FailureReason),
            Resumable = src.Resumable,
            PendingApproval = null,
        };

        foreach (var step in src.Steps)
        {
            var cleanArgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in step.Args)
            {
                cleanArgs[kv.Key] = NovaAuditRedactor.Redact(kv.Value);
            }

            copy.Steps.Add(new AutonomyPlanStep
            {
                StepId = step.StepId,
                Index = step.Index,
                Title = NovaAuditRedactor.Redact(step.Title),
                Description = NovaAuditRedactor.Redact(step.Description),
                ToolName = step.ToolName,
                Target = NovaAuditRedactor.Redact(step.Target),
                Args = cleanArgs,
                Dependencies = step.Dependencies.ToList(),
                Permission = step.Permission,
                ExpectedOutcome = NovaAuditRedactor.Redact(step.ExpectedOutcome),
                VerificationStrategy = step.VerificationStrategy,
                RetryPolicy = new AutonomyStepRetryPolicy
                {
                    MaxRetries = step.RetryPolicy.MaxRetries,
                    RetryOnTimeout = step.RetryPolicy.RetryOnTimeout,
                    AllowNonIdempotentRetry = step.RetryPolicy.AllowNonIdempotentRetry,
                },
                Optional = step.Optional,
                State = step.State,
                PreviewSummary = NovaAuditRedactor.Redact(step.PreviewSummary),
                ApprovedHash = step.Permission == PermissionLevel.Level3Consequential ? null : step.ApprovedHash,
                ApprovalPlanRevision = step.Permission == PermissionLevel.Level3Consequential ? null : step.ApprovalPlanRevision,
                ApprovalExpiresAtUtc = null,
                ResultOutput = step.ResultOutput is null ? null : NovaAuditRedactor.Redact(step.ResultOutput),
                VerificationStatus = step.VerificationStatus,
                VerificationNote = step.VerificationNote is null ? null : NovaAuditRedactor.Redact(step.VerificationNote),
                VerificationSource = step.VerificationSource,
                VerifiedAtUtc = step.VerifiedAtUtc,
                ModelClaimsExcluded = step.ModelClaimsExcluded,
                ErrorMessage = step.ErrorMessage is null ? null : NovaAuditRedactor.Redact(step.ErrorMessage),
                Attempts = step.Attempts,
                RecoveryAttempts = step.RecoveryAttempts.Select(r => new AutonomyRecoveryAttempt
                {
                    Attempt = r.Attempt,
                    Reason = NovaAuditRedactor.Redact(r.Reason),
                    Strategy = NovaAuditRedactor.Redact(r.Strategy),
                    Succeeded = r.Succeeded,
                    TimestampUtc = r.TimestampUtc,
                }).ToList(),
            });
        }

        foreach (var r in src.StepResults)
        {
            copy.StepResults.Add(new AutonomyStepResultRecord
            {
                StepId = r.StepId,
                ToolName = r.ToolName,
                Target = NovaAuditRedactor.Redact(r.Target),
                Succeeded = r.Succeeded,
                ActualOutput = NovaAuditRedactor.Redact(r.ActualOutput),
                VerificationStatus = r.VerificationStatus,
                VerificationNote = NovaAuditRedactor.Redact(r.VerificationNote),
                VerificationSource = r.VerificationSource,
                VerifiedAtUtc = r.VerifiedAtUtc,
                ModelClaimsExcluded = r.ModelClaimsExcluded,
                DurationMs = r.DurationMs,
                ExecutedAtUtc = r.ExecutedAtUtc,
                ErrorCode = r.ErrorCode,
                RecoveryAttempts = r.RecoveryAttempts.Select(a => new AutonomyRecoveryAttempt
                {
                    Attempt = a.Attempt,
                    Reason = NovaAuditRedactor.Redact(a.Reason),
                    Strategy = NovaAuditRedactor.Redact(a.Strategy),
                    Succeeded = a.Succeeded,
                    TimestampUtc = a.TimestampUtc,
                }).ToList(),
            });
        }

        return copy;
    }
}

/// <summary>
/// Phase 2 Advanced Autonomous Execution Engine for WindowsNotchPro (NOVA).
/// Maintains full architectural parity with WindowsNotch while reusing SafeAppManager
/// (including Start Menu index refresh during recovery), SafeFileManager, MediaController,
/// SystemControlService, SystemTelemetryService, and AuditLogger.
/// </summary>
public sealed class NovaAutonomyEngine
{
    private readonly SafeAppManager _apps;
    private readonly SafeFileManager _files;
    private readonly MediaController _media;
    private readonly SystemControlService _systemControl;
    private readonly AuditLogger _audit;
    private readonly SystemTelemetryService? _telemetry;
    private readonly Action<int>? _startFocusMinutes;
    private readonly AutonomyPolicyOptions _policy;
    private readonly AutonomyTaskHistoryStore _historyStore;

    private readonly object _sync = new();
    private CancellationTokenSource? _activeCts;
    private bool _pauseRequested;
    private TaskCompletionSource<bool>? _pendingApprovalTcs;
    private string? _pendingApprovalExpectedHash;
    private DateTimeOffset? _pendingApprovalExpiresAtUtc;
    private AutonomyTaskRecord? _currentTask;
    private int _activeTaskCount;
    private readonly List<AutonomyTaskRecord> _history = new();

    public AutonomyTaskRecord? CurrentTask
    {
        get { lock (_sync) return _currentTask; }
    }

    public IReadOnlyList<AutonomyTaskRecord> History
    {
        get { lock (_sync) return _history.ToList(); }
    }

    public bool IsBusy
    {
        get { lock (_sync) return _activeTaskCount > 0; }
    }

    public event Action<AutonomyTaskRecord>? TaskUpdated;
    public event Action<AutonomyApprovalRequest>? ApprovalRequested;

    public NovaAutonomyEngine(
        SafeAppManager apps,
        SafeFileManager files,
        MediaController media,
        SystemControlService systemControl,
        AuditLogger audit,
        Action<int>? startFocusMinutes = null,
        AutonomyPolicyOptions? policy = null,
        SystemTelemetryService? telemetry = null,
        string? dataDirectory = null)
    {
        _apps = apps;
        _files = files;
        _media = media;
        _systemControl = systemControl;
        _audit = audit;
        _startFocusMinutes = startFocusMinutes;
        _policy = policy ?? new AutonomyPolicyOptions();
        _telemetry = telemetry;

        var dir = string.IsNullOrWhiteSpace(dataDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowsNotchPro")
            : dataDirectory;
        _historyStore = new AutonomyTaskHistoryStore(dir, _policy.MaxHistoryEntries);

        var loaded = _historyStore.Load();
        lock (_sync)
        {
            foreach (var rec in loaded)
            {
                if (!NovaPermissionPolicy.IsTerminalStatus(rec.Status))
                {
                    rec.Status = AutonomyTaskStatus.PartiallyCompleted;
                    rec.Resumable = rec.Steps.Any(s => s.State is AutonomyStepState.Pending or AutonomyStepState.Running or AutonomyStepState.AwaitingApproval);
                    rec.FailureReason ??= "Interrupted when application closed.";
                    rec.FinalReport = string.IsNullOrWhiteSpace(rec.FinalReport)
                        ? "Task was interrupted before completion. Resume or discard it from History."
                        : rec.FinalReport;
                }
                _history.Add(rec);
            }
        }
    }

    public static bool CanPlanWorkflow(string? rawGoal)
    {
        var lower = (rawGoal ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(lower)) return false;

        return Regex.IsMatch(lower,
            @"\b(prepare\s+(my\s+)?(programming|coding|dev|developer|development|work)\s+(workspace|environment)|setup\s+(my\s+)?(coding|dev|development)\s+(workspace|environment)|organize\s+(my\s+)?downloads(\s+folder)?|clean\s+up\s+(my\s+)?downloads|system\s+health\s+check|check\s+(my\s+)?pc\s+status)\b");
    }

    public static AutonomyInterpretedIntent UnderstandIntent(string rawGoal)
    {
        var goal = (rawGoal ?? string.Empty).Trim();
        var lower = goal.ToLowerInvariant();

        if (Regex.IsMatch(lower, @"\b(programming|coding|dev|developer|development|work)\s+(workspace|environment)\b"))
        {
            return new AutonomyInterpretedIntent
            {
                Category = "dev_environment",
                Objective = "Check running tools, verify project folder, open VS Code, open docs, and start a focus session.",
                IsFeasible = true,
                EstimatedStepCount = 5,
            };
        }

        if (Regex.IsMatch(lower, @"\b(organize|clean\s+up)\s+(my\s+)?downloads\b"))
        {
            return new AutonomyInterpretedIntent
            {
                Category = "organize_downloads",
                Objective = "Inspect Downloads safely and organize loose files into non-overwriting categories after approval.",
                IsFeasible = true,
                EstimatedStepCount = 2,
            };
        }

        if (Regex.IsMatch(lower, @"\b(system\s+health|check\s+(my\s+)?pc\s+status|pc\s+status|health\s+check)\b"))
        {
            return new AutonomyInterpretedIntent
            {
                Category = "system_health",
                Objective = "Read workstation telemetry and running apps.",
                IsFeasible = true,
                EstimatedStepCount = 2,
            };
        }

        if (Regex.IsMatch(lower, @"\b(send\s+(a\s+)?message|delete\s+(a\s+)?folder)\b") &&
            !Regex.IsMatch(lower, @"\bto\s+\S+|\b""[^""]+"""))
        {
            return new AutonomyInterpretedIntent
            {
                Category = "clarification_needed",
                Objective = "Clarify required target before creating a consequential plan.",
                IsFeasible = false,
                EstimatedStepCount = 0,
                MissingInfoQuestion = "Which exact recipient or folder name should NOVA target?",
            };
        }

        return new AutonomyInterpretedIntent
        {
            Category = "system_health",
            Objective = "Inspect current workstation apps and status.",
            IsFeasible = true,
            EstimatedStepCount = 1,
        };
    }

    public AutonomyTaskRecord BuildPlan(string goal)
    {
        var trimmed = (goal ?? string.Empty).Trim();
        var intent = UnderstandIntent(trimmed);
        var task = new AutonomyTaskRecord
        {
            Goal = trimmed,
            UserRequest = trimmed,
            InterpretedIntent = intent,
            Status = AutonomyTaskStatus.Planning,
            PlanRevision = 1,
        };

        if (intent.Category == "clarification_needed")
        {
            task.FinalReport = intent.MissingInfoQuestion ?? "Please specify the target before proceeding.";
            return task;
        }

        if (intent.Category == "dev_environment")
        {
            var projectDir = ResolveDefaultProjectsFolder();
            task.Steps.Add(new AutonomyPlanStep
            {
                StepId = "step_1",
                Index = 1,
                Title = "Inspect running applications",
                Description = "Check which development applications are already open.",
                ToolName = "list_running_apps",
                Target = "Windows Workstation",
                Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                Dependencies = new List<string>(),
                Permission = PermissionLevel.Level1ReadOnly,
                ExpectedOutcome = "List of active desktop windows.",
                VerificationStrategy = AutonomyVerificationStrategy.TelemetrySnapshotCheck,
                RetryPolicy = new AutonomyStepRetryPolicy { MaxRetries = 1, RetryOnTimeout = true },
                PreviewSummary = "Inspect currently active desktop applications",
            });
            task.Steps.Add(new AutonomyPlanStep
            {
                StepId = "step_2",
                Index = 2,
                Title = "Verify projects folder",
                Description = $"Confirm projects folder ({projectDir}) exists.",
                ToolName = "check_project_folder",
                Target = projectDir,
                Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["path"] = projectDir },
                Dependencies = new List<string> { "step_1" },
                Permission = PermissionLevel.Level1ReadOnly,
                ExpectedOutcome = $"Directory {projectDir} exists.",
                VerificationStrategy = AutonomyVerificationStrategy.DirectoryExistsCheck,
                RetryPolicy = new AutonomyStepRetryPolicy { MaxRetries = 1, RetryOnTimeout = true },
                PreviewSummary = $"Verify projects directory ({projectDir})",
            });
            task.Steps.Add(new AutonomyPlanStep
            {
                StepId = "step_3",
                Index = 3,
                Title = "Open Visual Studio Code",
                Description = "Launch Visual Studio Code via SafeAppManager.",
                ToolName = "launch_app",
                Target = "vscode",
                Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["app"] = "vscode" },
                Dependencies = new List<string> { "step_2" },
                Permission = PermissionLevel.Level2ReversibleProductivity,
                ExpectedOutcome = "VS Code process is running.",
                VerificationStrategy = AutonomyVerificationStrategy.ProcessOrWindowCheck,
                RetryPolicy = new AutonomyStepRetryPolicy { MaxRetries = 1, RetryOnTimeout = true },
                PreviewSummary = "Launch Visual Studio Code",
            });
            task.Steps.Add(new AutonomyPlanStep
            {
                StepId = "step_4",
                Index = 4,
                Title = "Open documentation in browser",
                Description = "Open repository and documentation portal via HTTPS.",
                ToolName = "open_url",
                Target = "https://github.com/",
                Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["url"] = "https://github.com/" },
                Dependencies = new List<string> { "step_1" },
                Permission = PermissionLevel.Level2ReversibleProductivity,
                ExpectedOutcome = "Default browser opens HTTPS documentation URL.",
                VerificationStrategy = AutonomyVerificationStrategy.None,
                RetryPolicy = new AutonomyStepRetryPolicy { MaxRetries = 1, RetryOnTimeout = true },
                Optional = true,
                PreviewSummary = "Open repositories and docs in browser",
            });
            task.Steps.Add(new AutonomyPlanStep
            {
                StepId = "step_5",
                Index = 5,
                Title = "Start 25-minute focus timer",
                Description = "Begin a 25-minute focus session.",
                ToolName = "start_focus_timer",
                Target = "25 minutes",
                Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["minutes"] = "25" },
                Dependencies = new List<string> { "step_3" },
                Permission = PermissionLevel.Level2ReversibleProductivity,
                ExpectedOutcome = "Focus timer running for 25 minutes.",
                VerificationStrategy = AutonomyVerificationStrategy.None,
                RetryPolicy = new AutonomyStepRetryPolicy { MaxRetries = 0, RetryOnTimeout = false },
                Optional = true,
                PreviewSummary = "Start 25-minute focus session",
            });
        }
        else if (intent.Category == "organize_downloads")
        {
            var downloadsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            task.Steps.Add(new AutonomyPlanStep
            {
                StepId = "step_1",
                Index = 1,
                Title = "Inspect Downloads folder",
                Description = $"Scan loose files in {downloadsDir} without modifying anything.",
                ToolName = "inspect_downloads",
                Target = downloadsDir,
                Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["path"] = downloadsDir },
                Dependencies = new List<string>(),
                Permission = PermissionLevel.Level1ReadOnly,
                ExpectedOutcome = "Inventory of loose Downloads files.",
                VerificationStrategy = AutonomyVerificationStrategy.DirectoryExistsCheck,
                RetryPolicy = new AutonomyStepRetryPolicy { MaxRetries = 1, RetryOnTimeout = true },
                PreviewSummary = $"Scan loose files in {downloadsDir}",
            });
            task.Steps.Add(new AutonomyPlanStep
            {
                StepId = "step_2",
                Index = 2,
                Title = "Move files into category subfolders",
                Description = "Move loose Downloads files into category subfolders without overwriting.",
                ToolName = "organize_downloads_move",
                Target = downloadsDir,
                Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["path"] = downloadsDir,
                    ["mode"] = "non_overwriting_categories",
                },
                Dependencies = new List<string> { "step_1" },
                Permission = PermissionLevel.Level3Consequential,
                ExpectedOutcome = "Loose files moved into non-overwriting category folders.",
                VerificationStrategy = AutonomyVerificationStrategy.FileMoveAuditCheck,
                RetryPolicy = new AutonomyStepRetryPolicy { MaxRetries = 0, RetryOnTimeout = false, AllowNonIdempotentRetry = false },
                PreviewSummary = "Move loose Downloads files into Documents, Images, Archives, Installers, and Media (never overwrites existing files)",
            });
        }
        else
        {
            task.Steps.Add(new AutonomyPlanStep
            {
                StepId = "step_1",
                Index = 1,
                Title = "Inspect workstation status",
                Description = "Capture CPU, RAM, battery, and network telemetry.",
                ToolName = "read_system_status",
                Target = "Windows Workstation",
                Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                Dependencies = new List<string>(),
                Permission = PermissionLevel.Level1ReadOnly,
                ExpectedOutcome = "Fresh workstation telemetry snapshot.",
                VerificationStrategy = AutonomyVerificationStrategy.TelemetrySnapshotCheck,
                RetryPolicy = new AutonomyStepRetryPolicy { MaxRetries = 1, RetryOnTimeout = true },
                PreviewSummary = "Read live system telemetry",
            });
            task.Steps.Add(new AutonomyPlanStep
            {
                StepId = "step_2",
                Index = 2,
                Title = "Inspect running apps",
                Description = "List currently open desktop windows and memory usage.",
                ToolName = "list_running_apps",
                Target = "Windows Workstation",
                Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                Dependencies = new List<string> { "step_1" },
                Permission = PermissionLevel.Level1ReadOnly,
                ExpectedOutcome = "List of active desktop applications.",
                VerificationStrategy = AutonomyVerificationStrategy.TelemetrySnapshotCheck,
                RetryPolicy = new AutonomyStepRetryPolicy { MaxRetries = 1, RetryOnTimeout = true },
                PreviewSummary = "Read currently active desktop windows",
            });
        }

        task.RequiredPermissions = task.Steps.Select(s => s.Permission).Distinct().OrderBy(p => p).ToList();
        return task;
    }

    public AutonomyPlanValidationResult ValidatePlan(AutonomyTaskRecord task)
    {
        var errors = new List<string>();
        if (task.Steps.Count == 0 && task.InterpretedIntent.Category != "clarification_needed")
        {
            errors.Add("Execution plan contains no steps.");
        }
        if (task.Steps.Count > _policy.MaxStepsPerTask)
        {
            errors.Add($"Step limit ({_policy.MaxStepsPerTask}) exceeded: plan has {task.Steps.Count} steps.");
        }

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orderMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < task.Steps.Count; i++)
        {
            var step = task.Steps[i];
            if (!seenIds.Add(step.StepId))
            {
                errors.Add($"Duplicate stepId '{step.StepId}' in execution plan.");
            }
            orderMap[step.StepId] = i;

            var eval = NovaPermissionPolicy.EvaluateTool(step.ToolName, step.Target, step.Args);
            if (!eval.Allowed)
            {
                errors.Add($"Step {step.Index} ({step.StepId}): {eval.Reason}");
            }
        }

        for (int i = 0; i < task.Steps.Count; i++)
        {
            var step = task.Steps[i];
            foreach (var dep in step.Dependencies)
            {
                if (!orderMap.TryGetValue(dep, out int depIdx))
                {
                    errors.Add($"Step '{step.StepId}' references unknown dependency '{dep}'.");
                }
                else if (depIdx >= i)
                {
                    errors.Add($"Step '{step.StepId}' has invalid or cyclic dependency on '{dep}'.");
                }
            }
        }

        return new AutonomyPlanValidationResult(errors.Count == 0, errors);
    }

    public async Task<AutonomyTaskRecord> RunWorkflowAsync(string goal)
    {
        lock (_sync)
        {
            if (_activeTaskCount >= _policy.MaxConcurrentTasks)
            {
                return new AutonomyTaskRecord
                {
                    Goal = (goal ?? string.Empty).Trim(),
                    UserRequest = (goal ?? string.Empty).Trim(),
                    Status = AutonomyTaskStatus.Failed,
                    FailureReason = "CONCURRENT_TASK_LIMIT",
                    ErrorMessage = $"Concurrent task limit ({_policy.MaxConcurrentTasks}) reached.",
                    FinalReport = $"Blocked: another task is currently running (limit {_policy.MaxConcurrentTasks}).",
                    CompletedAtUtc = DateTimeOffset.UtcNow,
                };
            }
            _activeTaskCount++;
        }

        try
        {
            var task = BuildPlan(goal);
            return await ExecuteTaskInternalAsync(task, isResume: false);
        }
        finally
        {
            lock (_sync) _activeTaskCount = Math.Max(0, _activeTaskCount - 1);
        }
    }

    public async Task<AutonomyTaskRecord> ResumeTaskAsync(string taskId)
    {
        AutonomyTaskRecord? existing;
        lock (_sync)
        {
            if (_activeTaskCount >= _policy.MaxConcurrentTasks)
            {
                return new AutonomyTaskRecord
                {
                    Goal = "Resume task",
                    Status = AutonomyTaskStatus.Failed,
                    FailureReason = "CONCURRENT_TASK_LIMIT",
                    ErrorMessage = "Another autonomous task is currently running.",
                    FinalReport = "Cannot resume while another task is active.",
                    CompletedAtUtc = DateTimeOffset.UtcNow,
                };
            }
            existing = _history.FirstOrDefault(t => string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                return new AutonomyTaskRecord
                {
                    Goal = "Resume task",
                    Status = AutonomyTaskStatus.Failed,
                    FailureReason = "TASK_NOT_FOUND",
                    ErrorMessage = $"Task '{taskId}' not found.",
                    FinalReport = $"Task '{taskId}' not found.",
                    CompletedAtUtc = DateTimeOffset.UtcNow,
                };
            }
            if ((!existing.Resumable && existing.Status != AutonomyTaskStatus.Paused) || existing.Status == AutonomyTaskStatus.Completed)
            {
                return existing;
            }
            _activeTaskCount++;
        }

        try
        {
            existing.PlanRevision++;
            foreach (var step in existing.Steps)
            {
                if (step.State != AutonomyStepState.Completed)
                {
                    step.State = AutonomyStepState.Pending;
                    step.ErrorMessage = null;
                }
                if (step.Permission == PermissionLevel.Level3Consequential)
                {
                    step.ApprovedHash = null;
                    step.ApprovalExpiresAtUtc = null;
                    step.ApprovalPlanRevision = null;
                }
            }
            existing.Status = AutonomyTaskStatus.Validating;
            existing.CompletedAtUtc = null;
            existing.ErrorMessage = null;
            existing.FailureReason = null;

            return await ExecuteTaskInternalAsync(existing, isResume: true);
        }
        finally
        {
            lock (_sync) _activeTaskCount = Math.Max(0, _activeTaskCount - 1);
        }
    }

    public bool DiscardTask(string taskId)
    {
        bool removed;
        lock (_sync)
        {
            if (_currentTask is not null && string.Equals(_currentTask.TaskId, taskId, StringComparison.OrdinalIgnoreCase) && _activeTaskCount > 0)
            {
                return false;
            }
            int idx = _history.FindIndex(t => string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return false;
            _history.RemoveAt(idx);
            if (_currentTask is not null && string.Equals(_currentTask.TaskId, taskId, StringComparison.OrdinalIgnoreCase))
            {
                _currentTask = null;
            }
            removed = true;
        }
        if (removed) PersistHistory();
        return removed;
    }

    private async Task<AutonomyTaskRecord> ExecuteTaskInternalAsync(AutonomyTaskRecord task, bool isResume)
    {
        if (NovaPermissionPolicy.IsTerminalStatus(task.Status))
        {
            return task;
        }

        var cts = new CancellationTokenSource(_policy.MaxTaskDurationMs);

        lock (_sync)
        {
            _pauseRequested = false;
            _activeCts = cts;
            _currentTask = task;
            if (!isResume)
            {
                _history.RemoveAll(t => string.Equals(t.TaskId, task.TaskId, StringComparison.OrdinalIgnoreCase));
                _history.Insert(0, task);
                if (_history.Count > _policy.MaxHistoryEntries)
                {
                    _history.RemoveRange(_policy.MaxHistoryEntries, _history.Count - _policy.MaxHistoryEntries);
                }
            }
        }

        if (task.InterpretedIntent.Category == "clarification_needed")
        {
            TransitionStatus(task, AutonomyTaskStatus.Completed);
            task.CompletedAtUtc = DateTimeOffset.UtcNow;
            task.Resumable = false;
            task.FinalReport = task.InterpretedIntent.MissingInfoQuestion ?? "Clarification required.";
            PersistAndNotify(task);
            return task;
        }

        TransitionStatus(task, AutonomyTaskStatus.Validating);
        var validation = ValidatePlan(task);
        if (!validation.Valid)
        {
            var reason = string.Join(" ", validation.Errors);
            TransitionStatus(task, AutonomyTaskStatus.Failed);
            task.ErrorMessage = reason;
            task.FailureReason = "PLAN_VALIDATION_FAILED";
            task.FinalReport = $"Plan validation failed: {reason}";
            task.CompletedAtUtc = DateTimeOffset.UtcNow;
            task.Resumable = false;
            _audit.Log("autonomy", "plan_invalid", "blocked", NovaAuditRedactor.Redact($"{task.TaskId}: {reason}"));
            PersistAndNotify(task);
            return task;
        }

        TransitionStatus(task, AutonomyTaskStatus.Ready);
        _audit.Log("autonomy", isResume ? "task_resumed" : "task_started", "allowed",
            NovaAuditRedactor.Redact($"{task.TaskId}: {task.Goal} ({task.Steps.Count} steps, rev {task.PlanRevision})"));
        PersistAndNotify(task);

        var executedFingerprints = new HashSet<string>(StringComparer.Ordinal);
        foreach (var doneStep in task.Steps.Where(s => s.State == AutonomyStepState.Completed))
        {
            executedFingerprints.Add(doneStep.ComputeCanonicalPayloadHash(task.TaskId, task.PlanRevision));
        }

        int completedCount = task.Steps.Count(s => s.State == AutonomyStepState.Completed);
        int failedOptionalCount = 0;

        try
        {
            for (int i = 0; i < task.Steps.Count; i++)
            {
                cts.Token.ThrowIfCancellationRequested();
                task.CurrentStepIndex = i;
                var step = task.Steps[i];

                if (step.State == AutonomyStepState.Completed) continue;

                var unmetDep = step.Dependencies
                    .Select(depId => task.Steps.FirstOrDefault(s => string.Equals(s.StepId, depId, StringComparison.OrdinalIgnoreCase)))
                    .FirstOrDefault(dep => dep is null || dep.State != AutonomyStepState.Completed);
                if (unmetDep is not null)
                {
                    step.State = AutonomyStepState.Skipped;
                    step.ErrorMessage = $"Skipped because prerequisite '{unmetDep.Title}' did not complete.";
                    PersistAndNotify(task);
                    continue;
                }

                var policyCheck = NovaPermissionPolicy.EvaluateTool(step.ToolName, step.Target, step.Args);
                if (!policyCheck.Allowed)
                {
                    step.State = AutonomyStepState.Failed;
                    step.ErrorMessage = policyCheck.Reason;
                    TransitionStatus(task, completedCount > 0 ? AutonomyTaskStatus.PartiallyCompleted : AutonomyTaskStatus.Failed);
                    task.ErrorMessage = policyCheck.Reason;
                    task.FailureReason = "PERMISSION_DENIED";
                    task.FinalReport = $"Stopped safely at step {step.Index}: {policyCheck.Reason}";
                    task.CompletedAtUtc = DateTimeOffset.UtcNow;
                    task.Resumable = false;
                    _audit.Log("autonomy", "tool_blocked", "blocked", NovaAuditRedactor.Redact(policyCheck.Reason));
                    PersistAndNotify(task);
                    return task;
                }

                var payloadHash = step.ComputeCanonicalPayloadHash(task.TaskId, task.PlanRevision);
                if (!executedFingerprints.Add(payloadHash))
                {
                    step.State = AutonomyStepState.Skipped;
                    step.ResultOutput = "Skipped duplicate tool call.";
                    step.VerificationStatus = AutonomyVerificationStatus.NotRequired;
                    PersistAndNotify(task);
                    continue;
                }

                if (policyCheck.Level == PermissionLevel.Level3Consequential && _policy.RequireLevel3Approval &&
                    !step.HasValidApproval(task.TaskId, task.PlanRevision, DateTimeOffset.UtcNow))
                {
                    var nowUtc = DateTimeOffset.UtcNow;
                    var expiresAt = nowUtc.AddMilliseconds(_policy.ApprovalTimeoutMs);
                    step.ApprovalPayloadHash = payloadHash;
                    step.State = AutonomyStepState.AwaitingApproval;
                    TransitionStatus(task, AutonomyTaskStatus.AwaitingApproval);

                    var req = new AutonomyApprovalRequest
                    {
                        TaskId = task.TaskId,
                        StepId = step.StepId,
                        PlanRevision = task.PlanRevision,
                        ToolName = step.ToolName,
                        Target = step.Target,
                        Args = new Dictionary<string, string>(step.Args, StringComparer.OrdinalIgnoreCase),
                        Reason = step.Description,
                        PreviewSummary = step.PreviewSummary,
                        Permission = policyCheck.Level,
                        PayloadHash = payloadHash,
                        CreatedAtUtc = nowUtc,
                        ExpiresAtUtc = expiresAt,
                    };

                    var approvalTask = WaitForApprovalAsync(payloadHash, expiresAt, cts.Token);
                    task.PendingApproval = req;
                    PersistAndNotify(task);
                    ApprovalRequested?.Invoke(req);

                    var (approved, expired) = await approvalTask;
                    task.PendingApproval = null;

                    if (expired)
                    {
                        step.State = AutonomyStepState.Failed;
                        step.ErrorMessage = "Approval request expired before user responded.";
                        TransitionStatus(task, completedCount > 0 ? AutonomyTaskStatus.PartiallyCompleted : AutonomyTaskStatus.Failed);
                        task.ErrorMessage = step.ErrorMessage;
                        task.FailureReason = "APPROVAL_EXPIRED";
                        task.FinalReport = $"Approval timed out at step {step.Index} ({step.Title}). No consequential change was made.";
                        task.CompletedAtUtc = DateTimeOffset.UtcNow;
                        task.Resumable = true;
                        _audit.Log("autonomy", "approval_expired", "warning", NovaAuditRedactor.Redact($"{task.TaskId}: {step.ToolName}"));
                        PersistAndNotify(task);
                        return task;
                    }

                    if (!approved)
                    {
                        step.State = AutonomyStepState.Cancelled;
                        step.ErrorMessage = "User declined consequential action.";
                        TransitionStatus(task, AutonomyTaskStatus.Cancelled);
                        task.FailureReason = "USER_DECLINED";
                        task.FinalReport = $"Cancelled at step {step.Index} ({step.Title}). No consequential change was made.";
                        task.CompletedAtUtc = DateTimeOffset.UtcNow;
                        task.Resumable = true;
                        _audit.Log("autonomy", "approval_declined", "blocked", NovaAuditRedactor.Redact($"{task.TaskId}: {step.ToolName}"));
                        PersistAndNotify(task);
                        return task;
                    }

                    if (!string.Equals(step.ComputeCanonicalPayloadHash(task.TaskId, task.PlanRevision), payloadHash, StringComparison.Ordinal) ||
                        DateTimeOffset.UtcNow > expiresAt)
                    {
                        step.State = AutonomyStepState.Failed;
                        step.ErrorMessage = "Approval invalidated because target, arguments, or plan revision changed.";
                        TransitionStatus(task, completedCount > 0 ? AutonomyTaskStatus.PartiallyCompleted : AutonomyTaskStatus.Failed);
                        task.ErrorMessage = step.ErrorMessage;
                        task.FailureReason = "APPROVAL_INVALIDATED";
                        task.FinalReport = step.ErrorMessage;
                        task.CompletedAtUtc = DateTimeOffset.UtcNow;
                        task.Resumable = true;
                        PersistAndNotify(task);
                        return task;
                    }

                    step.ApprovedHash = payloadHash;
                    step.ApprovalPlanRevision = task.PlanRevision;
                    step.ApprovalExpiresAtUtc = expiresAt;
                }

                bool hasToolDef = NovaToolRegistry.TryGet(step.ToolName, out var toolDef);
                bool isIdempotent = hasToolDef && toolDef.Idempotent;
                int maxRetries = Math.Min(step.RetryPolicy.MaxRetries, _policy.MaxRetriesPerRecoverableStep);
                if (!isIdempotent && !step.RetryPolicy.AllowNonIdempotentRetry)
                {
                    maxRetries = 0;
                }
                int maxAttempts = 1 + Math.Max(0, maxRetries);
                int stepTimeoutMs = Math.Min(hasToolDef ? toolDef.DefaultTimeoutMs : _policy.MaxToolDurationMs, _policy.MaxToolDurationMs);

                AutonomyToolResult? stepResult = null;
                var sw = Stopwatch.StartNew();

                for (int attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    step.Attempts = attempt;
                    step.State = AutonomyStepState.Running;
                    TransitionStatus(task, AutonomyTaskStatus.Executing);
                    NotifyUpdate(task);

                    stepResult = await ExecuteStepWithTimeoutAsync(step, stepTimeoutMs, cts.Token);

                    if (stepResult.Success)
                    {
                        step.State = AutonomyStepState.Verifying;
                        TransitionStatus(task, AutonomyTaskStatus.Verifying);
                        NotifyUpdate(task);

                        var (verStatus, verifyNote) = await VerifyStepAsync(step, stepResult, cts.Token);
                        bool passedVerification = verStatus is AutonomyVerificationStatus.Verified or AutonomyVerificationStatus.NotRequired;

                        stepResult = new AutonomyToolResult
                        {
                            Success = stepResult.Success && passedVerification,
                            Output = stepResult.Output,
                            Verified = passedVerification,
                            VerificationStatus = verStatus,
                            VerificationNote = verifyNote,
                            Recoverable = false,
                            ErrorCode = passedVerification ? null : "VERIFICATION_FAILED",
                        };
                    }

                    if (stepResult.Success && stepResult.Verified) break;

                    bool isRetryableError = stepResult.ErrorCode is not ("PERMISSION_DENIED" or "VERIFICATION_FAILED" or "UNSUPPORTED_TOOL")
                        && (stepResult.Recoverable || (stepResult.ErrorCode == "STEP_TIMEOUT" && step.RetryPolicy.RetryOnTimeout && isIdempotent));

                    if (!isRetryableError || attempt >= maxAttempts) break;

                    step.State = AutonomyStepState.Recovering;
                    TransitionStatus(task, AutonomyTaskStatus.Recovering);
                    NotifyUpdate(task);

                    string strategy;
                    if (stepResult.ErrorCode == "APP_NOT_FOUND")
                    {
                        strategy = "Refresh Start Menu application index and retry launch";
                        await Task.Run(() => _apps.RefreshStartMenuIndex(), cts.Token);
                    }
                    else if (stepResult.ErrorCode == "STEP_TIMEOUT")
                    {
                        strategy = "Cancel timed-out operation and retry idempotent step";
                    }
                    else
                    {
                        strategy = "Bounded retry after transient failure";
                    }

                    await Task.Delay(300, cts.Token);
                    step.RecoveryAttempts.Add(new AutonomyRecoveryAttempt
                    {
                        Attempt = attempt,
                        Reason = stepResult.ErrorCode ?? stepResult.Output,
                        Strategy = strategy,
                        Succeeded = false,
                        TimestampUtc = DateTimeOffset.UtcNow,
                    });
                }

                sw.Stop();
                if (stepResult is not null && stepResult.Success && stepResult.Verified && step.RecoveryAttempts.Count > 0)
                {
                    step.RecoveryAttempts[^1].Succeeded = true;
                }

                var verSource = stepResult?.VerificationStatus == AutonomyVerificationStatus.NotRequired
                    ? "not_required"
                    : stepResult?.VerificationStatus is AutonomyVerificationStatus.Verified or AutonomyVerificationStatus.Failed
                    ? "runtime_verifier"
                    : "unverified";
                var verifiedUtc = DateTimeOffset.UtcNow;

                task.StepResults.Add(new AutonomyStepResultRecord
                {
                    StepId = step.StepId,
                    ToolName = step.ToolName,
                    Target = step.Target,
                    Succeeded = stepResult is not null && stepResult.Success && stepResult.Verified,
                    ActualOutput = stepResult?.Output ?? "No output returned.",
                    VerificationStatus = stepResult?.VerificationStatus ?? AutonomyVerificationStatus.Failed,
                    VerificationNote = stepResult?.VerificationNote ?? string.Empty,
                    VerificationSource = verSource,
                    VerifiedAtUtc = verifiedUtc,
                    ModelClaimsExcluded = true,
                    RecoveryAttempts = step.RecoveryAttempts.ToList(),
                    DurationMs = sw.ElapsedMilliseconds,
                    ExecutedAtUtc = verifiedUtc,
                    ErrorCode = stepResult?.ErrorCode,
                });

                if (stepResult is null || !stepResult.Success || !stepResult.Verified)
                {
                    var err = !string.IsNullOrWhiteSpace(stepResult?.VerificationNote) && stepResult.ErrorCode == "VERIFICATION_FAILED"
                        ? stepResult.VerificationNote
                        : (stepResult?.Output ?? "Step execution failed.");
                    step.State = AutonomyStepState.Failed;
                    step.VerificationStatus = stepResult?.VerificationStatus ?? AutonomyVerificationStatus.Failed;
                    step.VerificationNote = stepResult?.VerificationNote;
                    step.VerificationSource = verSource;
                    step.VerifiedAtUtc = verifiedUtc;
                    step.ModelClaimsExcluded = true;
                    step.ErrorMessage = err;

                    _audit.Log("autonomy", "step_failed", "warning", NovaAuditRedactor.Redact($"{task.TaskId}/{step.ToolName}: {err}"));

                    if (step.Optional)
                    {
                        failedOptionalCount++;
                        PersistAndNotify(task);
                        continue;
                    }

                    foreach (var remaining in task.Steps.Skip(i + 1))
                    {
                        if (remaining.Dependencies.Contains(step.StepId, StringComparer.OrdinalIgnoreCase))
                        {
                            remaining.State = AutonomyStepState.Skipped;
                            remaining.ErrorMessage = $"Skipped because prerequisite '{step.Title}' failed.";
                        }
                    }

                    TransitionStatus(task, completedCount > 0 ? AutonomyTaskStatus.PartiallyCompleted : AutonomyTaskStatus.Failed);
                    task.ErrorMessage = err;
                    task.FailureReason = stepResult?.ErrorCode ?? "STEP_FAILED";
                    task.FinalReport = completedCount > 0
                        ? $"Partially completed ({completedCount}/{task.Steps.Count} verified). Stopped at step {step.Index} ({step.Title}): {err}"
                        : $"Failed at step {step.Index} ({step.Title}): {err}";
                    task.CompletedAtUtc = DateTimeOffset.UtcNow;
                    task.Resumable = true;
                    PersistAndNotify(task);
                    return task;
                }

                step.State = AutonomyStepState.Completed;
                step.ResultOutput = stepResult.Output;
                step.VerificationStatus = stepResult.VerificationStatus;
                step.VerificationNote = stepResult.VerificationNote;
                step.VerificationSource = verSource;
                step.VerifiedAtUtc = verifiedUtc;
                step.ModelClaimsExcluded = true;
                completedCount++;

                if (step.ToolName == "inspect_downloads" && i + 1 < task.Steps.Count && task.Steps[i + 1].ToolName == "organize_downloads_move")
                {
                    task.Steps[i + 1].PreviewSummary = $"{stepResult.Output} Approve moving loose files into category folders without overwriting?";
                }

                _audit.Log("autonomy", "step_completed", "allowed", NovaAuditRedactor.Redact($"{task.TaskId}/{step.ToolName} [{stepResult.VerificationStatus}]: {stepResult.Output}"));
                PersistAndNotify(task);
            }

            if (failedOptionalCount > 0)
            {
                TransitionStatus(task, AutonomyTaskStatus.PartiallyCompleted);
                task.Resumable = true;
                task.FinalReport = $"Partially completed {completedCount}/{task.Steps.Count} verified step(s) for \"{task.Goal}\" ({failedOptionalCount} optional step failed).";
            }
            else
            {
                TransitionStatus(task, AutonomyTaskStatus.Completed);
                task.Resumable = false;
                task.FinalReport = $"Completed {completedCount}/{task.Steps.Count} verified step(s) for \"{task.Goal}\".";
            }

            task.CompletedAtUtc = DateTimeOffset.UtcNow;
            _audit.Log("autonomy", "task_completed", "allowed", NovaAuditRedactor.Redact($"{task.TaskId}: {task.FinalReport}"));
            PersistAndNotify(task);
            return task;
        }
        catch (OperationCanceledException)
        {
            bool wasPaused;
            lock (_sync)
            {
                wasPaused = _pauseRequested;
                _pauseRequested = false;
            }

            if (wasPaused)
            {
                foreach (var s in task.Steps.Where(s => s.State is AutonomyStepState.Running or AutonomyStepState.Verifying or AutonomyStepState.Recovering or AutonomyStepState.AwaitingApproval))
                {
                    s.State = AutonomyStepState.Paused;
                    s.ErrorMessage = null;
                }
                task.PendingApproval = null;
                TransitionStatus(task, AutonomyTaskStatus.Paused);
                task.FailureReason = "PAUSED_BY_USER";
                task.CompletedAtUtc = null;
                task.Resumable = true;
                task.FinalReport = $"Task paused after {completedCount}/{task.Steps.Count} completed step(s). Ready to inspect or resume.";
                _audit.Log("autonomy", "task_paused", "warning", NovaAuditRedactor.Redact(task.TaskId));
                PersistAndNotify(task);
                return task;
            }

            foreach (var s in task.Steps.Where(s => s.State is AutonomyStepState.Running or AutonomyStepState.Verifying or AutonomyStepState.Recovering or AutonomyStepState.AwaitingApproval or AutonomyStepState.Paused))
            {
                s.State = AutonomyStepState.Cancelled;
            }
            task.PendingApproval = null;
            TransitionStatus(task, AutonomyTaskStatus.Cancelled);
            task.FailureReason = "CANCELLED";
            task.CompletedAtUtc = DateTimeOffset.UtcNow;
            task.Resumable = task.Steps.Any(s => s.State != AutonomyStepState.Completed);
            task.FinalReport = $"Task cancelled after {completedCount}/{task.Steps.Count} completed step(s).";
            _audit.Log("autonomy", "task_cancelled", "warning", NovaAuditRedactor.Redact(task.TaskId));
            PersistAndNotify(task);
            return task;
        }
        catch (Exception ex)
        {
            task.PendingApproval = null;
            TransitionStatus(task, completedCount > 0 ? AutonomyTaskStatus.PartiallyCompleted : AutonomyTaskStatus.Failed);
            task.ErrorMessage = ex.Message;
            task.FailureReason = "UNHANDLED_EXCEPTION";
            task.CompletedAtUtc = DateTimeOffset.UtcNow;
            task.Resumable = true;
            task.FinalReport = $"Task stopped with error: {ex.Message}";
            _audit.Log("autonomy", "task_error", "warning", NovaAuditRedactor.Redact($"{task.TaskId}: {ex.Message}"));
            PersistAndNotify(task);
            return task;
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_activeCts, cts))
                {
                    _activeCts = null;
                }
            }
            try { cts.Dispose(); } catch { }
        }
    }

    public bool RespondToPendingApproval(bool approve, string? expectedPayloadHash = null)
    {
        TaskCompletionSource<bool>? tcs;
        lock (_sync)
        {
            if (_pendingApprovalTcs is null) return false;
            if (_pendingApprovalExpiresAtUtc.HasValue && DateTimeOffset.UtcNow > _pendingApprovalExpiresAtUtc.Value)
            {
                tcs = _pendingApprovalTcs;
                _pendingApprovalTcs = null;
                _pendingApprovalExpectedHash = null;
                _pendingApprovalExpiresAtUtc = null;
                tcs.TrySetResult(false);
                return false;
            }
            if (!string.IsNullOrEmpty(expectedPayloadHash) &&
                !string.Equals(expectedPayloadHash, _pendingApprovalExpectedHash, StringComparison.Ordinal))
            {
                return false;
            }
            tcs = _pendingApprovalTcs;
            _pendingApprovalTcs = null;
            _pendingApprovalExpectedHash = null;
            _pendingApprovalExpiresAtUtc = null;
        }
        return tcs.TrySetResult(approve);
    }

    public bool PauseActiveTask()
    {
        CancellationTokenSource? cts;
        TaskCompletionSource<bool>? tcs;
        lock (_sync)
        {
            if (_activeCts is null || _currentTask is null || NovaPermissionPolicy.IsTerminalStatus(_currentTask.Status))
            {
                return false;
            }
            _pauseRequested = true;
            cts = _activeCts;
            tcs = _pendingApprovalTcs;
            _pendingApprovalTcs = null;
            _pendingApprovalExpectedHash = null;
            _pendingApprovalExpiresAtUtc = null;
        }
        tcs?.TrySetResult(false);
        try { cts.Cancel(); } catch { }
        return true;
    }

    public void CancelActiveTask()
    {
        CancellationTokenSource? cts;
        TaskCompletionSource<bool>? tcs;
        lock (_sync)
        {
            _pauseRequested = false;
            cts = _activeCts;
            _activeCts = null;
            tcs = _pendingApprovalTcs;
            _pendingApprovalTcs = null;
            _pendingApprovalExpectedHash = null;
            _pendingApprovalExpiresAtUtc = null;
        }
        tcs?.TrySetResult(false);
        try { cts?.Cancel(); } catch { }
    }

    private async Task<(bool Approved, bool Expired)> WaitForApprovalAsync(
        string payloadHash,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            _pendingApprovalTcs = tcs;
            _pendingApprovalExpectedHash = payloadHash;
            _pendingApprovalExpiresAtUtc = expiresAtUtc;
        }

        var timeoutDelay = expiresAtUtc - DateTimeOffset.UtcNow;
        if (timeoutDelay < TimeSpan.FromMilliseconds(50))
        {
            timeoutDelay = TimeSpan.FromMilliseconds(50);
        }

        using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
        var delayTask = Task.Delay(timeoutDelay, ct);
        var winner = await Task.WhenAny(tcs.Task, delayTask);

        if (winner == delayTask && !tcs.Task.IsCompleted)
        {
            lock (_sync)
            {
                if (ReferenceEquals(_pendingApprovalTcs, tcs))
                {
                    _pendingApprovalTcs = null;
                    _pendingApprovalExpectedHash = null;
                    _pendingApprovalExpiresAtUtc = null;
                }
            }
            tcs.TrySetResult(false);
            return (false, true);
        }

        bool result = await tcs.Task;
        return (result, false);
    }

    private async Task<AutonomyToolResult> ExecuteStepWithTimeoutAsync(
        AutonomyPlanStep step,
        int timeoutMs,
        CancellationToken parentCt)
    {
        using var stepCts = CancellationTokenSource.CreateLinkedTokenSource(parentCt);
        stepCts.CancelAfter(Math.Max(500, timeoutMs));

        try
        {
            return await ExecuteStepAsync(step, stepCts.Token);
        }
        catch (OperationCanceledException) when (!parentCt.IsCancellationRequested)
        {
            return new AutonomyToolResult
            {
                Success = false,
                Output = $"Step timed out after {timeoutMs} ms.",
                VerificationStatus = AutonomyVerificationStatus.Failed,
                Recoverable = true,
                ErrorCode = "STEP_TIMEOUT",
            };
        }
    }

    private async Task<AutonomyToolResult> ExecuteStepAsync(AutonomyPlanStep step, CancellationToken ct)
    {
        return step.ToolName switch
        {
            "read_system_status" => await Task.Run(() =>
            {
                if (_telemetry is not null)
                {
                    var snap = _telemetry.Capture();
                    var bat = snap.HasBattery ? $"{snap.BatteryPercent}% ({(snap.IsCharging ? "Charging" : "Battery")})" : "AC Power";
                    return new AutonomyToolResult
                    {
                        Success = true,
                        Output = $"CPU {snap.CpuPercent:0.#}%, RAM {snap.RamUsedGb:0.0}/{snap.RamTotalGb:0.0} GB ({snap.RamPercent:0}%), {bat}, Network {(snap.IsNetworkConnected ? "Online" : "Offline")}.",
                    };
                }
                var running = _apps.ListRunningApps(6);
                return new AutonomyToolResult
                {
                    Success = true,
                    Output = $"Workstation active with {running.Count} desktop app window(s).",
                };
            }, ct),

            "check_project_folder" => await Task.Run(() =>
            {
                var dir = step.Args.GetValueOrDefault("path", ResolveDefaultProjectsFolder());
                bool exists = Directory.Exists(dir);
                return new AutonomyToolResult
                {
                    Success = exists,
                    Output = exists ? $"Verified folder {dir}." : $"Directory not found: {dir}",
                    ErrorCode = exists ? null : "DIR_MISSING",
                };
            }, ct),

            "launch_app" => await Task.Run(() =>
            {
                var res = _apps.OpenApp(step.Args.GetValueOrDefault("app", step.Target));
                return new AutonomyToolResult
                {
                    Success = res.Ok,
                    Output = res.Message,
                    Recoverable = !res.Ok,
                    ErrorCode = res.Ok ? null : "APP_NOT_FOUND",
                };
            }, ct),

            "open_url" => await Task.Run(() =>
            {
                var msg = _systemControl.OpenUrl(step.Args.GetValueOrDefault("url", step.Target));
                bool ok = !msg.StartsWith("Blocked", StringComparison.OrdinalIgnoreCase) && !msg.StartsWith("Could not", StringComparison.OrdinalIgnoreCase);
                return new AutonomyToolResult
                {
                    Success = ok,
                    Output = msg,
                    ErrorCode = ok ? null : "URL_OPEN_FAILED",
                };
            }, ct),

            "start_focus_timer" => await Task.Run(() =>
            {
                int mins = int.TryParse(step.Args.GetValueOrDefault("minutes"), out var m) ? Math.Clamp(m, 1, 180) : 25;
                _startFocusMinutes?.Invoke(mins);
                return new AutonomyToolResult { Success = true, Output = $"Started {mins}-minute focus timer." };
            }, ct),

            "list_running_apps" => await Task.Run(() =>
            {
                var running = _apps.ListRunningApps(6);
                var msg = running.Count == 0
                    ? "No open desktop windows detected."
                    : "Running apps: " + string.Join(", ", running.Select(a => $"{a.Name} ({a.MemoryMb} MB)"));
                return new AutonomyToolResult { Success = true, Output = msg };
            }, ct),

            "inspect_downloads" => await Task.Run(() => InspectDownloadsSafe(step.Args.GetValueOrDefault("path", step.Target)), ct),

            "organize_downloads_move" => await Task.Run(() => OrganizeDownloadsSafe(step.Args.GetValueOrDefault("path", step.Target), ct), ct),

            "create_folder" => await Task.Run(() =>
            {
                var res = _files.CreateFolder(step.Args.GetValueOrDefault("name", step.Target), step.Args.GetValueOrDefault("root", "Desktop"));
                return new AutonomyToolResult { Success = res.Ok, Output = res.Message };
            }, ct),

            "delete_folder" => await Task.Run(() =>
            {
                var res = _files.DeleteFolder(step.Args.GetValueOrDefault("name", step.Target), step.Args.GetValueOrDefault("root", "Desktop"));
                return new AutonomyToolResult { Success = res.Ok, Output = res.Message };
            }, ct),

            "close_app" => await Task.Run(() =>
            {
                var res = _apps.CloseApp(step.Args.GetValueOrDefault("app", step.Target));
                return new AutonomyToolResult { Success = res.Ok, Output = res.Message };
            }, ct),

            "media_control" => await ExecuteMediaStepAsync(step.Args.GetValueOrDefault("action", "play_pause")),

            _ => new AutonomyToolResult { Success = false, Output = $"Unsupported tool: {step.ToolName}", ErrorCode = "UNSUPPORTED_TOOL" },
        };
    }

    private async Task<AutonomyToolResult> ExecuteMediaStepAsync(string action)
    {
        bool ok = action.ToLowerInvariant() switch
        {
            "next" => await _media.NextAsync(),
            "previous" => await _media.PreviousAsync(),
            "stop" => await _media.StopAsync(),
            _ => await _media.PlayPauseAsync(),
        };
        return new AutonomyToolResult { Success = ok, Output = ok ? $"Executed media {action}." : $"Failed media {action}." };
    }

    private static async Task<(AutonomyVerificationStatus Status, string Note)> VerifyStepAsync(
        AutonomyPlanStep step,
        AutonomyToolResult result,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!result.Success) return (AutonomyVerificationStatus.Failed, result.Output);

        switch (step.VerificationStrategy)
        {
            case AutonomyVerificationStrategy.DirectoryExistsCheck:
            {
                var dir = step.Args.GetValueOrDefault("path", step.Target);
                bool exists = !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir);
                return exists
                    ? (AutonomyVerificationStatus.Verified, $"Verified directory exists: {dir}.")
                    : (AutonomyVerificationStatus.Failed, $"Directory verification failed: {dir} does not exist.");
            }

            case AutonomyVerificationStrategy.ProcessOrWindowCheck:
            {
                await Task.Delay(250, ct);
                var app = step.Args.GetValueOrDefault("app", step.Target).Trim().ToLowerInvariant();
                string[] candidates = app switch
                {
                    var s when s.Contains("code") => new[] { "Code" },
                    var s when s.Contains("chrome") => new[] { "chrome" },
                    var s when s.Contains("edge") => new[] { "msedge" },
                    var s when s.Contains("notepad") => new[] { "notepad" },
                    var s when s.Contains("terminal") => new[] { "WindowsTerminal" },
                    _ => string.IsNullOrWhiteSpace(app) ? Array.Empty<string>() : new[] { app.Replace(".exe", "", StringComparison.OrdinalIgnoreCase) }
                };

                if (candidates.Length == 0)
                {
                    return (AutonomyVerificationStatus.Unknown, "Process name could not be inferred.");
                }

                bool expectsClosed = step.ToolName.Equals("close_app", StringComparison.OrdinalIgnoreCase);
                foreach (var procName in candidates)
                {
                    var procs = Process.GetProcessesByName(procName);
                    try
                    {
                        if (expectsClosed)
                        {
                            if (procs.Length == 0) return (AutonomyVerificationStatus.Verified, $"Verified {procName}.exe is closed.");
                            return (AutonomyVerificationStatus.Failed, $"{procName}.exe is still running.");
                        }
                        if (procs.Length > 0)
                        {
                            return (AutonomyVerificationStatus.Verified, $"Verified running process {procName}.exe ({procs.Length} instance(s)).");
                        }
                    }
                    finally
                    {
                        foreach (var p in procs) p.Dispose();
                    }
                }
                return expectsClosed
                    ? (AutonomyVerificationStatus.Verified, "Verified application is closed.")
                    : (AutonomyVerificationStatus.Failed, $"Expected process ({string.Join("/", candidates)}) was not detected after launch.");
            }

            case AutonomyVerificationStrategy.FileMoveAuditCheck:
            {
                var dir = step.Args.GetValueOrDefault("path", step.Target);
                return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)
                    ? (AutonomyVerificationStatus.Verified, "Verified Downloads folder accessible after non-overwriting moves.")
                    : (AutonomyVerificationStatus.Failed, "Downloads folder unavailable after move.");
            }

            case AutonomyVerificationStrategy.TelemetrySnapshotCheck:
                return !string.IsNullOrWhiteSpace(result.Output)
                    ? (AutonomyVerificationStatus.Verified, "Telemetry snapshot verified.")
                    : (AutonomyVerificationStatus.Failed, "Telemetry returned empty output.");

            default:
                return (AutonomyVerificationStatus.NotRequired, "Verification not required.");
        }
    }

    private static AutonomyToolResult InspectDownloadsSafe(string downloadsDir)
    {
        if (string.IsNullOrWhiteSpace(downloadsDir) || !Directory.Exists(downloadsDir))
        {
            return new AutonomyToolResult { Success = false, Output = "Downloads folder not found.", ErrorCode = "DIR_MISSING" };
        }
        var files = Directory.EnumerateFiles(downloadsDir, "*", SearchOption.TopDirectoryOnly).ToList();
        var summary = files.GroupBy(f => ClassifyCategory(Path.GetExtension(f))).Select(g => $"{g.Key}: {g.Count()}");
        return new AutonomyToolResult
        {
            Success = true,
            Output = files.Count == 0 ? "No loose top-level files found in Downloads." : $"Found {files.Count} file(s) ({string.Join(", ", summary)}).",
        };
    }

    private static AutonomyToolResult OrganizeDownloadsSafe(string downloadsDir, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(downloadsDir) || !Directory.Exists(downloadsDir))
        {
            return new AutonomyToolResult { Success = false, Output = "Downloads folder not found.", ErrorCode = "DIR_MISSING" };
        }
        int moved = 0, skipped = 0;
        foreach (var file in Directory.EnumerateFiles(downloadsDir, "*", SearchOption.TopDirectoryOnly))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var attrs = File.GetAttributes(file);
                if ((attrs & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0)
                {
                    skipped++;
                    continue;
                }
                var destDir = Path.Combine(downloadsDir, ClassifyCategory(Path.GetExtension(file)));
                Directory.CreateDirectory(destDir);
                var destPath = GetNonOverwritingPath(Path.Combine(destDir, Path.GetFileName(file)));
                File.Move(file, destPath);
                moved++;
            }
            catch
            {
                skipped++;
            }
        }
        return new AutonomyToolResult { Success = true, Output = $"Moved {moved} file(s), skipped {skipped} locked/system item(s)." };
    }

    private static string GetNonOverwritingPath(string desiredPath)
    {
        if (!File.Exists(desiredPath)) return desiredPath;
        var dir = Path.GetDirectoryName(desiredPath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(desiredPath);
        var ext = Path.GetExtension(desiredPath);
        for (int n = 2; n < 1000; n++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({n}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem} ({DateTime.Now:HHmmss}){ext}");
    }

    private static string ClassifyCategory(string ext) => (ext ?? string.Empty).ToLowerInvariant() switch
    {
        ".pdf" or ".doc" or ".docx" or ".txt" or ".md" or ".xlsx" or ".pptx" or ".csv" => "Documents",
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" => "Images",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "Archives",
        ".exe" or ".msi" or ".msix" => "Installers",
        ".mp3" or ".wav" or ".flac" or ".mp4" or ".mkv" or ".mov" => "Media",
        _ => "Other",
    };

    private static string ResolveDefaultProjectsFolder()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new[]
        {
            Path.Combine(profile, "source", "repos"),
            Path.Combine(profile, "Projects"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        return candidates.FirstOrDefault(Directory.Exists) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    private static void TransitionStatus(AutonomyTaskRecord task, AutonomyTaskStatus next)
    {
        if (NovaPermissionPolicy.CanTransition(task.Status, next))
        {
            task.Status = next;
        }
    }

    private void PersistHistory()
    {
        List<AutonomyTaskRecord> snapshot;
        lock (_sync) snapshot = _history.ToList();
        _historyStore.Save(snapshot);
    }

    private void PersistAndNotify(AutonomyTaskRecord task)
    {
        PersistHistory();
        NotifyUpdate(task);
    }

    private void NotifyUpdate(AutonomyTaskRecord task) => TaskUpdated?.Invoke(task);
}
