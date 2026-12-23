using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Modules;
using Nova.Core.Orchestration;
using Nova.Core.Permissions;
using Nova.Core.Security;

namespace Nova.Core.Intelligence;

/// <summary>
/// Declarative descriptor for a registered NOVA tool capability.
/// Carries honest availability state so the assistant never advertises placeholder tools as working.
/// </summary>
public sealed record ToolDescriptor(
    string ToolName,
    string DisplayName,
    string Category,
    string Description,
    string RequiredModuleId,
    string RequiredPermission,
    CorePermissionLevel RiskLevel,
    bool RequiresExplicitConfirmation,
    IReadOnlyList<string> RequiredArguments,
    bool IsImplemented = true,
    bool IsAvailable = true,
    string? UnavailableReason = null);

/// <summary>
/// Outcome returned by a concrete host <see cref="IToolExecutorAdapter"/> before independent verification.
/// </summary>
public sealed record ToolAdapterExecutionOutcome(
    bool Succeeded,
    string RawOutput,
    string? EvidenceSource,
    CoreVerificationStatus VerificationStatus,
    string? VerificationNote = null,
    string? ErrorMessage = null);

/// <summary>
/// Concrete host-side adapter executing one or more allowlisted tools.
/// </summary>
public interface IToolExecutorAdapter
{
    IReadOnlyCollection<string> SupportedTools { get; }
    Task<ToolAdapterExecutionOutcome> ExecuteAsync(
        ToolCallRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Payload-hash-bound approval request surfaced to the human operator before Level-3 execution.
/// </summary>
public sealed record ToolApprovalRequest(
    string CallId,
    string RequestId,
    string ConversationId,
    string ToolName,
    string SafeSummary,
    CorePermissionLevel RiskLevel,
    string RequiredModuleId,
    string RequiredPermission,
    string Reason,
    string PayloadHash,
    IReadOnlyDictionary<string, string> RedactedArguments);

/// <summary>
/// Human operator's response bound to the exact <see cref="ToolApprovalRequest.PayloadHash"/>.
/// </summary>
public sealed record ToolApprovalDecision(
    bool Approved,
    string? ApprovedPayloadHash,
    string? OperatorNote = null);

/// <summary>
/// Host-owned interactive confirmation bridge.
/// AI models MUST never implement or bypass this interface.
/// </summary>
public interface IToolApprovalPrompter
{
    Task<ToolApprovalDecision> RequestApprovalAsync(
        ToolApprovalRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Bounded, secret-redacted record stored in the orchestrator's execution audit history.
/// </summary>
public sealed record ToolExecutionAuditEntry(
    string EntryId,
    string CallId,
    string RequestId,
    string ConversationId,
    string ToolName,
    string SafeSummary,
    CorePermissionLevel RiskLevel,
    string AuditStatus,
    bool Succeeded,
    CoreVerificationStatus VerificationStatus,
    string VerificationSource,
    bool BypassAttemptDetected,
    string Explanation,
    long DurationMs,
    DateTimeOffset TimestampUtc);

/// <summary>
/// Single step in an explainable multi-step plan produced before execution.
/// </summary>
public sealed record ToolExecutionPlanStep(
    int Order,
    string ToolName,
    string Category,
    CorePermissionLevel RiskLevel,
    bool IsAvailable,
    bool RequiresApproval,
    string RequiredModuleId,
    string RequiredPermission,
    string Rationale,
    string? UnavailableReason = null);

/// <summary>
/// Explainable pre-execution plan distinguishing available, gated, and unavailable capabilities.
/// </summary>
public sealed record ToolExecutionPlan(
    string UserRequest,
    IReadOnlyList<ToolExecutionPlanStep> Steps,
    bool RequiresAnyApproval,
    bool HasUnavailableSteps,
    string Summary,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Optional runtime configuration for <see cref="ControlledToolOrchestrator"/>.
/// </summary>
public sealed record ToolOrchestratorOptions(
    int MaxAuditEntries = 200,
    int DefaultTimeoutMs = 15_000,
    int MaxOutputChars = 4_000,
    int PlanRevision = 1);

/// <summary>
/// Shared contract for Phase 2 Milestone D controlled tool orchestration.
/// </summary>
public interface IToolOrchestrator
{
    IReadOnlyList<ToolDescriptor> ListCapabilities();
    ToolExecutionPlan BuildPlan(string userRequest, IReadOnlyList<ToolCallRequest> proposedCalls);
    Task<ToolCallResult> ExecuteToolCallAsync(
        ToolCallRequest request,
        CancellationToken cancellationToken = default);
    IReadOnlyList<ToolExecutionAuditEntry> GetAuditLog(int limit = 50);
}

/// <summary>
/// Phase 2 Milestone D controlled tool orchestrator.
/// Connects <see cref="ToolCallRequest"/> objects from the unified intelligence core to existing
/// host adapters strictly behind <see cref="NovaToolActionGate"/>, <see cref="NovaModuleRegistry"/>,
/// <see cref="NovaPermissionEvaluator"/> (payload-hash approval binding + non-model evidence checks),
/// <see cref="NovaSecretRedactor"/>, and <see cref="NovaEventBus"/>.
/// </summary>
public sealed class ControlledToolOrchestrator : IToolOrchestrator
{
    private readonly NovaModuleRegistry _moduleRegistry;
    private readonly NovaEventBus? _eventBus;
    private readonly IToolApprovalPrompter? _approvalPrompter;
    private readonly ToolOrchestratorOptions _options;
    private readonly object _sync = new();
    private readonly Dictionary<string, IToolExecutorAdapter> _adapters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ToolDescriptor> _catalog = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ToolExecutionAuditEntry> _auditLog = new();

    private static readonly IReadOnlyList<string> DangerousShellArgKeys =
        ["shell", "command", "cmd", "script", "powershell", "bash"];

    public ControlledToolOrchestrator(
        NovaModuleRegistry moduleRegistry,
        NovaEventBus? eventBus = null,
        IToolApprovalPrompter? approvalPrompter = null,
        ToolOrchestratorOptions? options = null)
    {
        _moduleRegistry = moduleRegistry ?? throw new ArgumentNullException(nameof(moduleRegistry));
        _eventBus = eventBus;
        _approvalPrompter = approvalPrompter;
        _options = options ?? new ToolOrchestratorOptions();
    }

    /// <summary>
    /// Registers a concrete adapter for one or more allowlisted tools.
    /// Rejects unknown tools outside <see cref="NovaToolActionGate"/> classification.
    /// </summary>
    public void RegisterAdapter(ToolDescriptor descriptor, IToolExecutorAdapter adapter)
    {
        if (descriptor is null) throw new ArgumentNullException(nameof(descriptor));
        if (adapter is null) throw new ArgumentNullException(nameof(adapter));
        if (string.IsNullOrWhiteSpace(descriptor.ToolName))
        {
            throw new ArgumentException("ToolName is required.", nameof(descriptor));
        }

        var cls = NovaToolActionGate.Classify(descriptor.ToolName);
        if (!cls.IsKnownTool)
        {
            throw new InvalidOperationException(
                $"Cannot register tool '{descriptor.ToolName}': not present in NovaToolActionGate allowlist.");
        }

        // Enforce host gate's risk level and confirmation floor — adapters cannot downgrade risk.
        var hardenedDescriptor = descriptor with
        {
            ToolName = cls.ToolName,
            RequiredModuleId = cls.RequiredModuleId,
            RequiredPermission = cls.RequiredPermission,
            RiskLevel = cls.RiskLevel >= descriptor.RiskLevel ? cls.RiskLevel : descriptor.RiskLevel,
            RequiresExplicitConfirmation = cls.RequiresExplicitConfirmation || descriptor.RequiresExplicitConfirmation,
        };

        lock (_sync)
        {
            _catalog[cls.ToolName] = hardenedDescriptor;
            if (hardenedDescriptor.IsImplemented)
            {
                _adapters[cls.ToolName] = adapter;
            }
        }
    }

    /// <summary>
    /// Registers metadata for a capability that is known in the product catalog but not yet wired
    /// to an executor adapter on this platform (honest unavailable disclosure).
    /// </summary>
    public void RegisterUnavailableCapability(ToolDescriptor descriptor)
    {
        if (descriptor is null) throw new ArgumentNullException(nameof(descriptor));
        var name = (descriptor.ToolName ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException("ToolName is required.", nameof(descriptor));
        }

        lock (_sync)
        {
            _catalog[name] = descriptor with
            {
                ToolName = name,
                IsImplemented = false,
                IsAvailable = false,
                UnavailableReason = string.IsNullOrWhiteSpace(descriptor.UnavailableReason)
                    ? "Not implemented on this runtime."
                    : descriptor.UnavailableReason.Trim(),
            };
        }
    }

    public IReadOnlyList<ToolDescriptor> ListCapabilities()
    {
        List<ToolDescriptor> snapshot;
        lock (_sync)
        {
            snapshot = _catalog.Values
                .OrderBy(d => d.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(d => d.ToolName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var result = new List<ToolDescriptor>(snapshot.Count);
        foreach (var desc in snapshot)
        {
            bool moduleEnabled = _moduleRegistry.IsModuleEnabled(desc.RequiredModuleId);
            bool hasPermission = moduleEnabled &&
                _moduleRegistry.HasRequiredPermission(desc.RequiredModuleId, desc.RequiredPermission);
            bool hasAdapter;
            lock (_sync)
            {
                hasAdapter = _adapters.ContainsKey(desc.ToolName);
            }

            if (!desc.IsImplemented || !hasAdapter)
            {
                result.Add(desc with
                {
                    IsAvailable = false,
                    UnavailableReason = desc.UnavailableReason ?? "No runtime adapter registered.",
                });
            }
            else if (!moduleEnabled)
            {
                result.Add(desc with
                {
                    IsAvailable = false,
                    UnavailableReason = $"Module '{desc.RequiredModuleId}' is disabled.",
                });
            }
            else if (!hasPermission)
            {
                result.Add(desc with
                {
                    IsAvailable = false,
                    UnavailableReason = $"Permission '{desc.RequiredPermission}' is not granted.",
                });
            }
            else
            {
                result.Add(desc with { IsAvailable = true, UnavailableReason = null });
            }
        }

        return result;
    }

    public ToolExecutionPlan BuildPlan(string userRequest, IReadOnlyList<ToolCallRequest> proposedCalls)
    {
        var safeRequest = NovaSecretRedactor.Redact(userRequest ?? string.Empty).Trim();
        var capabilities = ListCapabilities()
            .ToDictionary(c => c.ToolName, StringComparer.OrdinalIgnoreCase);

        var steps = new List<ToolExecutionPlanStep>();
        if (proposedCalls is not null)
        {
            int order = 1;
            foreach (var call in proposedCalls)
            {
                if (call is null) continue;
                var cls = NovaToolActionGate.Classify(call.ToolName, call.Arguments);
                capabilities.TryGetValue(cls.ToolName, out var cap);

                bool isAvailable = cls.IsKnownTool && (cap?.IsAvailable ?? false);
                bool requiresApproval = cls.RequiresExplicitConfirmation || (cap?.RequiresExplicitConfirmation ?? false);
                string? unavailableReason = !cls.IsKnownTool
                    ? cls.Reason
                    : cap is null
                        ? $"Tool '{cls.ToolName}' has no registered host adapter."
                        : cap.UnavailableReason;

                steps.Add(new ToolExecutionPlanStep(
                    Order: order++,
                    ToolName: cls.ToolName,
                    Category: cap?.Category ?? "Unregistered",
                    RiskLevel: cls.RiskLevel,
                    IsAvailable: isAvailable,
                    RequiresApproval: requiresApproval,
                    RequiredModuleId: cls.RequiredModuleId,
                    RequiredPermission: cls.RequiredPermission,
                    Rationale: cls.Reason,
                    UnavailableReason: isAvailable ? null : unavailableReason));
            }
        }

        bool anyApproval = steps.Any(s => s.RequiresApproval);
        bool anyUnavailable = steps.Any(s => !s.IsAvailable);
        string summary = steps.Count == 0
            ? "No tool actions proposed; conversational reply only."
            : $"Planned {steps.Count} step(s): " +
              $"{steps.Count(s => s.IsAvailable)} available, " +
              $"{steps.Count(s => s.RequiresApproval)} requiring explicit approval, " +
              $"{steps.Count(s => !s.IsAvailable)} unavailable.";

        return new ToolExecutionPlan(
            UserRequest: safeRequest,
            Steps: steps,
            RequiresAnyApproval: anyApproval,
            HasUnavailableSteps: anyUnavailable,
            Summary: summary,
            CreatedAtUtc: DateTimeOffset.UtcNow);
    }

    public async Task<ToolCallResult> ExecuteToolCallAsync(
        ToolCallRequest request,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        if (request is null)
        {
            return ToolCallResult.CreateSanitized(
                callId: string.Empty,
                requestId: string.Empty,
                toolName: string.Empty,
                succeeded: false,
                output: string.Empty,
                riskLevel: CorePermissionLevel.Level3Consequential,
                auditStatus: "denied",
                verificationStatus: CoreVerificationStatus.Failed,
                errorMessage: "ToolCallRequest was null.",
                durationMs: sw.ElapsedMilliseconds);
        }

        var validation = request.Validate();
        if (!validation.IsValid)
        {
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: CorePermissionLevel.Level3Consequential,
                auditStatus: "denied",
                verificationStatus: CoreVerificationStatus.Failed,
                verificationSource: "input_validation",
                bypassDetected: false,
                explanation: $"Invalid tool request: {string.Join(" ", validation.Errors)}",
                errorMessage: string.Join(" ", validation.Errors),
                durationMs: sw.ElapsedMilliseconds);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: NovaToolActionGate.Classify(request.ToolName, request.Arguments).RiskLevel,
                auditStatus: "cancelled",
                verificationStatus: CoreVerificationStatus.Unknown,
                verificationSource: "cancellation_token",
                bypassDetected: false,
                explanation: $"Tool '{request.ToolName}' was cancelled before evaluation.",
                errorMessage: "Operation cancelled.",
                durationMs: sw.ElapsedMilliseconds);
        }

        // 1. Check model-injected bypass attempts immediately via NovaToolActionGate.
        var cls = NovaToolActionGate.Classify(request.ToolName, request.Arguments);
        if (NovaToolActionGate.HasModelBypassAttempt(request.Arguments))
        {
            var bypassDecision = NovaToolActionGate.Evaluate(
                request.ToolName,
                request.Arguments,
                modulePermissionGranted: false,
                explicitUserApproved: false);
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: CorePermissionLevel.Level3Consequential,
                auditStatus: bypassDecision.AuditStatus,
                verificationStatus: CoreVerificationStatus.Failed,
                verificationSource: "security_gate_bypass_block",
                bypassDetected: true,
                explanation: bypassDecision.Reason,
                errorMessage: bypassDecision.Reason,
                durationMs: sw.ElapsedMilliseconds);
        }

        // 2. Reject unregistered or shell-injection-shaped arguments.
        if (!cls.IsKnownTool)
        {
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: cls.RiskLevel,
                auditStatus: "denied",
                verificationStatus: CoreVerificationStatus.Failed,
                verificationSource: "security_gate_allowlist",
                bypassDetected: false,
                explanation: cls.Reason,
                errorMessage: cls.Reason,
                durationMs: sw.ElapsedMilliseconds);
        }

        ToolDescriptor? descriptor;
        IToolExecutorAdapter? adapter;
        lock (_sync)
        {
            _catalog.TryGetValue(cls.ToolName, out descriptor);
            _adapters.TryGetValue(cls.ToolName, out adapter);
        }

        if (descriptor is null || !descriptor.IsImplemented || adapter is null)
        {
            var msg = descriptor?.UnavailableReason ?? $"Tool '{cls.ToolName}' is not available on this host runtime.";
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: cls.RiskLevel,
                auditStatus: "unavailable",
                verificationStatus: CoreVerificationStatus.Unknown,
                verificationSource: "capability_catalog",
                bypassDetected: false,
                explanation: msg,
                errorMessage: msg,
                durationMs: sw.ElapsedMilliseconds);
        }

        // 3. Validate required arguments and obvious path/URL/shell safety constraints.
        var argError = ValidateArguments(cls.ToolName, descriptor, request.Arguments);
        if (argError is not null)
        {
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: cls.RiskLevel,
                auditStatus: "denied",
                verificationStatus: CoreVerificationStatus.Failed,
                verificationSource: "argument_validation",
                bypassDetected: false,
                explanation: argError,
                errorMessage: argError,
                durationMs: sw.ElapsedMilliseconds);
        }

        // 4. Evaluate module enablement and declared permission grant through NovaModuleRegistry.
        bool permissionGranted = _moduleRegistry.HasRequiredPermission(
            cls.RequiredModuleId,
            cls.RequiredPermission);

        var initialDecision = NovaToolActionGate.Evaluate(
            cls.ToolName,
            request.Arguments,
            modulePermissionGranted: permissionGranted,
            explicitUserApproved: false);

        if (!permissionGranted)
        {
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: initialDecision.RiskLevel,
                auditStatus: initialDecision.AuditStatus,
                verificationStatus: CoreVerificationStatus.Failed,
                verificationSource: "module_registry",
                bypassDetected: false,
                explanation: initialDecision.Reason,
                errorMessage: initialDecision.Reason,
                durationMs: sw.ElapsedMilliseconds);
        }

        // 5. Level-3 explicit payload-hash-bound confirmation.
        bool explicitUserApproved = false;
        string targetArg = GetFirstTargetArg(request.Arguments);
        string expectedPayloadHash = NovaPermissionEvaluator.ComputePayloadHash(
            toolName: cls.ToolName,
            target: targetArg,
            args: request.Arguments,
            taskId: request.ConversationId,
            stepId: request.CallId,
            planRevision: _options.PlanRevision);

        if (initialDecision.RequiresApproval)
        {
            if (_approvalPrompter is null)
            {
                return RecordAndReturn(
                    request,
                    succeeded: false,
                    output: string.Empty,
                    riskLevel: initialDecision.RiskLevel,
                    auditStatus: "approval_required",
                    verificationStatus: CoreVerificationStatus.Unknown,
                    verificationSource: "approval_gate",
                    bypassDetected: false,
                    explanation: $"Explicit user approval is required for '{cls.ToolName}', but no approval prompt handler is attached.",
                    errorMessage: initialDecision.Reason,
                    durationMs: sw.ElapsedMilliseconds);
            }

            var redactedArgs = request.Arguments.ToDictionary(
                kv => kv.Key,
                kv => NovaSecretRedactor.Redact(kv.Value),
                StringComparer.OrdinalIgnoreCase);

            var approvalReq = new ToolApprovalRequest(
                CallId: request.CallId,
                RequestId: request.RequestId,
                ConversationId: request.ConversationId,
                ToolName: cls.ToolName,
                SafeSummary: initialDecision.SafeSummary,
                RiskLevel: initialDecision.RiskLevel,
                RequiredModuleId: cls.RequiredModuleId,
                RequiredPermission: cls.RequiredPermission,
                Reason: initialDecision.Reason,
                PayloadHash: expectedPayloadHash,
                RedactedArguments: redactedArgs);

            ToolApprovalDecision approvalDecision;
            try
            {
                approvalDecision = await _approvalPrompter.RequestApprovalAsync(approvalReq, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return RecordAndReturn(
                    request,
                    succeeded: false,
                    output: string.Empty,
                    riskLevel: initialDecision.RiskLevel,
                    auditStatus: "cancelled",
                    verificationStatus: CoreVerificationStatus.Unknown,
                    verificationSource: "approval_gate",
                    bypassDetected: false,
                    explanation: $"Approval prompt cancelled for '{cls.ToolName}'.",
                    errorMessage: "Approval cancelled.",
                    durationMs: sw.ElapsedMilliseconds);
            }

            bool validHash = NovaPermissionEvaluator.IsApprovalBindingValid(
                expectedPayloadHash,
                approvalDecision.ApprovedPayloadHash);

            if (!approvalDecision.Approved || !validHash)
            {
                var denyReason = !approvalDecision.Approved
                    ? $"User declined execution of '{cls.ToolName}'."
                    : $"Approval payload hash mismatch for '{cls.ToolName}'; execution blocked.";
                return RecordAndReturn(
                    request,
                    succeeded: false,
                    output: string.Empty,
                    riskLevel: initialDecision.RiskLevel,
                    auditStatus: "denied",
                    verificationStatus: CoreVerificationStatus.Failed,
                    verificationSource: validHash ? "user_declined" : "payload_hash_mismatch",
                    bypassDetected: !validHash && approvalDecision.Approved,
                    explanation: denyReason,
                    errorMessage: denyReason,
                    durationMs: sw.ElapsedMilliseconds);
            }

            explicitUserApproved = true;
        }

        // Re-evaluate gate with final approval state right before execution.
        var finalDecision = NovaToolActionGate.Evaluate(
            cls.ToolName,
            request.Arguments,
            modulePermissionGranted: permissionGranted,
            explicitUserApproved: explicitUserApproved);

        if (!finalDecision.Allowed)
        {
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: finalDecision.RiskLevel,
                auditStatus: finalDecision.AuditStatus,
                verificationStatus: CoreVerificationStatus.Failed,
                verificationSource: "security_gate_final",
                bypassDetected: finalDecision.BypassAttemptDetected,
                explanation: finalDecision.Reason,
                errorMessage: finalDecision.Reason,
                durationMs: sw.ElapsedMilliseconds);
        }

        // 6. Controlled execution with timeout and cancellation.
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_options.DefaultTimeoutMs > 0)
        {
            timeoutCts.CancelAfter(_options.DefaultTimeoutMs);
        }

        ToolAdapterExecutionOutcome outcome;
        try
        {
            outcome = await adapter.ExecuteAsync(request, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: finalDecision.RiskLevel,
                auditStatus: "cancelled",
                verificationStatus: CoreVerificationStatus.Unknown,
                verificationSource: "executor_cancelled",
                bypassDetected: false,
                explanation: $"Execution of '{cls.ToolName}' was cancelled.",
                errorMessage: "Operation cancelled.",
                durationMs: sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: finalDecision.RiskLevel,
                auditStatus: "timeout",
                verificationStatus: CoreVerificationStatus.Failed,
                verificationSource: "executor_timeout",
                bypassDetected: false,
                explanation: $"Execution of '{cls.ToolName}' timed out after {_options.DefaultTimeoutMs}ms.",
                errorMessage: "Tool execution timed out.",
                durationMs: sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            var safeExMsg = NovaSecretRedactor.Redact(ex.Message);
            return RecordAndReturn(
                request,
                succeeded: false,
                output: string.Empty,
                riskLevel: finalDecision.RiskLevel,
                auditStatus: "error",
                verificationStatus: CoreVerificationStatus.Failed,
                verificationSource: "executor_exception",
                bypassDetected: false,
                explanation: $"Tool '{cls.ToolName}' failed: {safeExMsg}",
                errorMessage: safeExMsg,
                durationMs: sw.ElapsedMilliseconds);
        }

        // 7. Reject AI/model claims as verified execution evidence.
        var verification = NovaPermissionEvaluator.ValidateRuntimeVerification(
            outcome.Succeeded,
            outcome.VerificationStatus,
            outcome.EvidenceSource,
            outcome.VerificationNote);

        var safeOutput = NovaSecretRedactor.Redact(outcome.RawOutput);
        if (safeOutput.Length > _options.MaxOutputChars)
        {
            safeOutput = safeOutput[.._options.MaxOutputChars] + "…";
        }

        string statusLabel = outcome.Succeeded
            ? (verification.Status == CoreVerificationStatus.Verified ? finalDecision.AuditStatus : "executed_unverified")
            : "failed";

        string explanation = outcome.Succeeded
            ? (verification.Status == CoreVerificationStatus.Verified
                ? $"Completed and runtime-verified '{cls.ToolName}' ({verification.EvidenceSource})."
                : $"Executed '{cls.ToolName}', but runtime verification is {verification.Status}: {verification.Note}")
            : $"Tool '{cls.ToolName}' did not succeed: {NovaSecretRedactor.Redact(outcome.ErrorMessage ?? "Unknown error.")}";

        return RecordAndReturn(
            request,
            succeeded: outcome.Succeeded,
            output: safeOutput,
            riskLevel: finalDecision.RiskLevel,
            auditStatus: statusLabel,
            verificationStatus: verification.Status,
            verificationSource: verification.EvidenceSource,
            bypassDetected: false,
            explanation: explanation,
            errorMessage: outcome.Succeeded ? null : NovaSecretRedactor.Redact(outcome.ErrorMessage ?? "Tool execution failed."),
            durationMs: sw.ElapsedMilliseconds);
    }

    public IReadOnlyList<ToolExecutionAuditEntry> GetAuditLog(int limit = 50)
    {
        lock (_sync)
        {
            return _auditLog.Take(Math.Clamp(limit, 1, Math.Max(1, _options.MaxAuditEntries))).ToList();
        }
    }

    private static string? ValidateArguments(
        string toolName,
        ToolDescriptor descriptor,
        IReadOnlyDictionary<string, string>? args)
    {
        var safeArgs = args ?? new Dictionary<string, string>();
        foreach (var req in descriptor.RequiredArguments)
        {
            if (!TryGetArg(safeArgs, req, out var value) || string.IsNullOrWhiteSpace(value))
            {
                return $"Missing required argument '{req}' for tool '{toolName}'.";
            }
        }

        foreach (var kv in safeArgs)
        {
            if (DangerousShellArgKeys.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                return $"Arbitrary shell argument '{kv.Key}' is not permitted for tool '{toolName}'.";
            }
        }

        if (toolName == "open_url" && TryGetArg(safeArgs, "url", out var url))
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return "Only absolute HTTP/HTTPS URLs are permitted for 'open_url'.";
            }
        }

        if (toolName is "read_text_file" or "write_text_file" or "create_folder" or "delete_folder")
        {
            if (TryGetArg(safeArgs, "path", out var filePath) &&
                (filePath.Contains("..", StringComparison.Ordinal) || filePath.Contains('\0')))
            {
                return $"Path traversal or null byte rejected for tool '{toolName}'.";
            }
        }

        return null;
    }

    private static bool TryGetArg(IReadOnlyDictionary<string, string> args, string key, out string value)
    {
        foreach (var kv in args)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = (kv.Value ?? string.Empty).Trim();
                return true;
            }
        }
        value = string.Empty;
        return false;
    }

    private static string GetFirstTargetArg(IReadOnlyDictionary<string, string>? args)
    {
        if (args is null || args.Count == 0) return string.Empty;
        foreach (var candidate in new[] { "path", "url", "app", "name", "action", "query" })
        {
            if (TryGetArg(args, candidate, out var val) && !string.IsNullOrEmpty(val))
            {
                return val;
            }
        }
        return args.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).First().Value ?? string.Empty;
    }

    private ToolCallResult RecordAndReturn(
        ToolCallRequest request,
        bool succeeded,
        string output,
        CorePermissionLevel riskLevel,
        string auditStatus,
        CoreVerificationStatus verificationStatus,
        string verificationSource,
        bool bypassDetected,
        string explanation,
        string? errorMessage,
        long durationMs)
    {
        var safeSummary = NovaToolActionGate.BuildSafeSummary(request.ToolName, request.Arguments);
        var entry = new ToolExecutionAuditEntry(
            EntryId: $"aud_{Guid.NewGuid():N}"[..14],
            CallId: request.CallId,
            RequestId: request.RequestId,
            ConversationId: request.ConversationId,
            ToolName: request.ToolName,
            SafeSummary: safeSummary,
            RiskLevel: riskLevel,
            AuditStatus: auditStatus,
            Succeeded: succeeded,
            VerificationStatus: verificationStatus,
            VerificationSource: verificationSource,
            BypassAttemptDetected: bypassDetected,
            Explanation: NovaSecretRedactor.Redact(explanation),
            DurationMs: Math.Max(0, durationMs),
            TimestampUtc: DateTimeOffset.UtcNow);

        lock (_sync)
        {
            _auditLog.Insert(0, entry);
            var max = Math.Clamp(_options.MaxAuditEntries, 10, 1000);
            if (_auditLog.Count > max)
            {
                _auditLog.RemoveRange(max, _auditLog.Count - max);
            }
        }

        _eventBus?.Emit(
            bypassDetected || auditStatus == "denied"
                ? NovaEventTopic.SecurityBlocked
                : NovaEventTopic.ActivityRecorded,
            nameof(ControlledToolOrchestrator),
            $"{auditStatus}: {safeSummary} ({verificationStatus})");

        return ToolCallResult.CreateSanitized(
            callId: request.CallId,
            requestId: request.RequestId,
            toolName: request.ToolName,
            succeeded: succeeded,
            output: output,
            riskLevel: riskLevel,
            auditStatus: auditStatus,
            verificationStatus: verificationStatus,
            errorMessage: errorMessage,
            durationMs: durationMs);
    }
}
