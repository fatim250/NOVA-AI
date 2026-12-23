using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Memory;
using Nova.Core.Permissions;
using Nova.Core.Providers;
using Nova.Core.Security;

namespace Nova.Core.Intelligence;

/// <summary>
/// Origin channel invoking NOVA's unified intelligence core.
/// </summary>
public enum IntelligenceChannel
{
    DesktopChat,
    VoiceLive,
    WebSimulator,
    AutonomousTask,
    SkillApi,
}

/// <summary>
/// Canonical speaker role within a shared conversation transcript.
/// </summary>
public enum ConversationRole
{
    System,
    User,
    Assistant,
    Tool,
}

/// <summary>
/// Source category for context items attached to an intelligence request.
/// </summary>
public enum ContextSourceKind
{
    Conversation,
    UserPreference,
    ActiveTask,
    ApplicationContext,
    RetrievedMemory,
    ExplicitScreenContext,
    ExplicitBrowserContext,
}

/// <summary>
/// Permission state governing whether a context item may be included in a model request.
/// </summary>
public enum ContextPermissionState
{
    Granted,
    ExplicitlyProvided,
    Denied,
    RequiresApproval,
}

/// <summary>
/// Canonical event kinds emitted by streaming intelligence calls.
/// </summary>
public enum StreamingEventKind
{
    Started,
    TextDelta,
    ToolCallRequested,
    ToolCallCompleted,
    UsageUpdated,
    Completed,
    Cancelled,
    Error,
}

/// <summary>
/// Explicit fallback policy for provider routing. Implicit silent fallback is disabled by default.
/// </summary>
public enum FallbackPolicyKind
{
    None,
    ExplicitConfiguredOnly,
    SamePrivacyTierOnly,
}

/// <summary>
/// Structured validation result returned by Milestone A contract validators.
/// </summary>
public sealed record IntelligenceValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors)
{
    public static IntelligenceValidationResult Valid { get; } =
        new(true, Array.Empty<string>());

    public static IntelligenceValidationResult Invalid(params string[] errors) =>
        new(false, errors.Where(e => !string.IsNullOrWhiteSpace(e)).ToArray());

    public static IntelligenceValidationResult FromErrors(IEnumerable<string> errors)
    {
        var list = errors.Where(e => !string.IsNullOrWhiteSpace(e)).ToArray();
        return list.Length == 0 ? Valid : new IntelligenceValidationResult(false, list);
    }
}

/// <summary>
/// Explicit timeout and tool-loop bounds for intelligence invocations.
/// Designed so modest Windows hardware never hangs on stalled network requests or runaway tool loops.
/// </summary>
public sealed record IntelligenceTimeoutPolicy(
    TimeSpan RequestTimeout,
    TimeSpan ConnectTimeout,
    TimeSpan FirstTokenTimeout,
    int MaxToolCallRounds = 4)
{
    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaxRequestTimeout = TimeSpan.FromMinutes(5);
    public static readonly int MaxAllowedToolCallRounds = 12;

    public static IntelligenceTimeoutPolicy Default { get; } = new(
        RequestTimeout: TimeSpan.FromSeconds(35),
        ConnectTimeout: TimeSpan.FromSeconds(10),
        FirstTokenTimeout: TimeSpan.FromSeconds(20),
        MaxToolCallRounds: 4);

    public static IntelligenceTimeoutPolicy LocalModelDefault { get; } = new(
        RequestTimeout: TimeSpan.FromSeconds(90),
        ConnectTimeout: TimeSpan.FromSeconds(5),
        FirstTokenTimeout: TimeSpan.FromSeconds(45),
        MaxToolCallRounds: 0);

    public IntelligenceValidationResult Validate()
    {
        var errors = new List<string>();
        if (RequestTimeout < MinTimeout || RequestTimeout > MaxRequestTimeout)
        {
            errors.Add($"RequestTimeout must be between {MinTimeout.TotalSeconds}s and {MaxRequestTimeout.TotalSeconds}s.");
        }
        if (ConnectTimeout < MinTimeout || ConnectTimeout > RequestTimeout)
        {
            errors.Add("ConnectTimeout must be at least 1s and not exceed RequestTimeout.");
        }
        if (FirstTokenTimeout < MinTimeout || FirstTokenTimeout > RequestTimeout)
        {
            errors.Add("FirstTokenTimeout must be at least 1s and not exceed RequestTimeout.");
        }
        if (MaxToolCallRounds < 0 || MaxToolCallRounds > MaxAllowedToolCallRounds)
        {
            errors.Add($"MaxToolCallRounds must be between 0 and {MaxAllowedToolCallRounds}.");
        }
        return IntelligenceValidationResult.FromErrors(errors);
    }

    public CancellationTokenSource CreateLinkedTimeoutSource(CancellationToken externalToken)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        var safeTimeout = RequestTimeout < MinTimeout
            ? MinTimeout
            : (RequestTimeout > MaxRequestTimeout ? MaxRequestTimeout : RequestTimeout);
        cts.CancelAfter(safeTimeout);
        return cts;
    }
}

/// <summary>
/// Honest capability description for an intelligence provider.
/// Derived directly from <see cref="NovaProviderRegistry.Presets"/> without duplicating the catalog.
/// </summary>
public sealed record ProviderCapabilities(
    string ProviderId,
    string DisplayName,
    bool SupportsStreaming,
    bool SupportsToolCalling,
    bool SupportsImageInput,
    bool SupportsAudioInput,
    bool SupportsLiveVoice,
    bool RequiresApiKey,
    bool IsLocalOnly,
    int MaxRecommendedContextChars,
    string LimitationsSummary);

/// <summary>
/// Canonical capability lookup layered over <see cref="NovaProviderRegistry"/>.
/// Explicitly surfaces provider limitations (for example, Ollama local-only execution and lack of tool calling/live voice).
/// </summary>
public static class NovaProviderCapabilitiesCatalog
{
    public static IReadOnlyList<ProviderCapabilities> All { get; } =
        NovaProviderRegistry.Presets.Select(MapPreset).ToArray();

    public static ProviderCapabilities? ForProvider(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId)) return null;
        var normalized = providerId.Trim();
        return All.FirstOrDefault(p =>
            string.Equals(p.ProviderId, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsLocalOnlyProvider(string? providerId) =>
        ForProvider(providerId)?.IsLocalOnly ?? false;

    private static ProviderCapabilities MapPreset(NovaProviderPreset preset) =>
        preset.Id switch
        {
            "Gemini" => new ProviderCapabilities(
                ProviderId: preset.Id,
                DisplayName: preset.DisplayName,
                SupportsStreaming: true,
                SupportsToolCalling: preset.SupportsToolCalling,
                SupportsImageInput: true,
                SupportsAudioInput: true,
                SupportsLiveVoice: preset.SupportsLiveVoice,
                RequiresApiKey: preset.RequiresApiKey,
                IsLocalOnly: false,
                MaxRecommendedContextChars: 32000,
                LimitationsSummary: "Requires a valid Gemini API key; deprecated model IDs are normalized via NovaProviderRegistry."),

            "OpenAI" => new ProviderCapabilities(
                ProviderId: preset.Id,
                DisplayName: preset.DisplayName,
                SupportsStreaming: true,
                SupportsToolCalling: preset.SupportsToolCalling,
                SupportsImageInput: true,
                SupportsAudioInput: false,
                SupportsLiveVoice: preset.SupportsLiveVoice,
                RequiresApiKey: preset.RequiresApiKey,
                IsLocalOnly: false,
                MaxRecommendedContextChars: 24000,
                LimitationsSummary: "No live bidirectional voice adapter wired; requires an OpenAI API key."),

            "Anthropic" => new ProviderCapabilities(
                ProviderId: preset.Id,
                DisplayName: preset.DisplayName,
                SupportsStreaming: true,
                SupportsToolCalling: preset.SupportsToolCalling,
                SupportsImageInput: true,
                SupportsAudioInput: false,
                SupportsLiveVoice: preset.SupportsLiveVoice,
                RequiresApiKey: preset.RequiresApiKey,
                IsLocalOnly: false,
                MaxRecommendedContextChars: 28000,
                LimitationsSummary: "No live bidirectional voice or audio input adapter wired; requires an Anthropic API key."),

            "DeepSeek" => new ProviderCapabilities(
                ProviderId: preset.Id,
                DisplayName: preset.DisplayName,
                SupportsStreaming: true,
                SupportsToolCalling: preset.SupportsToolCalling,
                SupportsImageInput: false,
                SupportsAudioInput: false,
                SupportsLiveVoice: preset.SupportsLiveVoice,
                RequiresApiKey: preset.RequiresApiKey,
                IsLocalOnly: false,
                MaxRecommendedContextChars: 20000,
                LimitationsSummary: "Text-only adapter; no image input, audio input, or live voice."),

            "OpenRouter" => new ProviderCapabilities(
                ProviderId: preset.Id,
                DisplayName: preset.DisplayName,
                SupportsStreaming: true,
                SupportsToolCalling: preset.SupportsToolCalling,
                SupportsImageInput: false,
                SupportsAudioInput: false,
                SupportsLiveVoice: preset.SupportsLiveVoice,
                RequiresApiKey: preset.RequiresApiKey,
                IsLocalOnly: false,
                MaxRecommendedContextChars: 20000,
                LimitationsSummary: "Model capabilities vary by upstream route; treated conservatively as text/tools without native live voice."),

            "Ollama" => new ProviderCapabilities(
                ProviderId: preset.Id,
                DisplayName: preset.DisplayName,
                SupportsStreaming: true,
                SupportsToolCalling: preset.SupportsToolCalling,
                SupportsImageInput: false,
                SupportsAudioInput: false,
                SupportsLiveVoice: preset.SupportsLiveVoice,
                RequiresApiKey: preset.RequiresApiKey,
                IsLocalOnly: true,
                MaxRecommendedContextChars: 8000,
                LimitationsSummary: "Local loopback only (no cloud key required); no tool calling, no live voice, no image/audio input in the shared contract, and smaller recommended context window for modest hardware."),

            _ => new ProviderCapabilities(
                ProviderId: preset.Id,
                DisplayName: preset.DisplayName,
                SupportsStreaming: false,
                SupportsToolCalling: preset.SupportsToolCalling,
                SupportsImageInput: false,
                SupportsAudioInput: false,
                SupportsLiveVoice: preset.SupportsLiveVoice,
                RequiresApiKey: preset.RequiresApiKey,
                IsLocalOnly: !preset.RequiresApiKey,
                MaxRecommendedContextChars: 12000,
                LimitationsSummary: "Unknown provider capabilities; defaulted conservatively."),
        };
}

/// <summary>
/// Explicit provider/model choice and fallback policy for a single intelligence request.
/// Silent implicit fallback is disabled by default so users and privacy tiers are never surprised.
/// </summary>
public sealed record ProviderSelection(
    string ProviderId,
    string ModelId,
    string? FallbackProviderId = null,
    string? FallbackModelId = null,
    FallbackPolicyKind FallbackPolicy = FallbackPolicyKind.None,
    bool AllowImplicitFallback = false,
    string? EndpointOverride = null)
{
    public IntelligenceValidationResult Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ProviderId))
        {
            errors.Add("ProviderId is required.");
        }
        else if (NovaProviderCapabilitiesCatalog.ForProvider(ProviderId) is null)
        {
            errors.Add($"ProviderId '{ProviderId.Trim()}' is not registered in NovaProviderRegistry.");
        }

        if (string.IsNullOrWhiteSpace(ModelId))
        {
            errors.Add("ModelId is required.");
        }

        if (!string.IsNullOrWhiteSpace(EndpointOverride))
        {
            if (NovaProviderRegistry.HasQueryStringApiKey(EndpointOverride))
            {
                errors.Add("EndpointOverride must not include API keys or tokens in the query string.");
            }
            else if (!NovaProviderRegistry.IsAllowedEndpointUrl(EndpointOverride, allowLoopbackHttp: true))
            {
                errors.Add("EndpointOverride must use HTTPS (or loopback HTTP for local models).");
            }
        }

        if (FallbackPolicy == FallbackPolicyKind.ExplicitConfiguredOnly)
        {
            if (string.IsNullOrWhiteSpace(FallbackProviderId) || string.IsNullOrWhiteSpace(FallbackModelId))
            {
                errors.Add("ExplicitConfiguredOnly fallback requires both FallbackProviderId and FallbackModelId.");
            }
            else if (NovaProviderCapabilitiesCatalog.ForProvider(FallbackProviderId) is null)
            {
                errors.Add($"FallbackProviderId '{FallbackProviderId.Trim()}' is not registered in NovaProviderRegistry.");
            }
        }

        if (AllowImplicitFallback && FallbackPolicy == FallbackPolicyKind.None)
        {
            errors.Add("AllowImplicitFallback cannot be true when FallbackPolicy is None.");
        }

        return IntelligenceValidationResult.FromErrors(errors);
    }
}

/// <summary>
/// Token usage metadata reported by a provider (or clearly marked as estimated when unavailable).
/// </summary>
public sealed record TokenUsage(
    int? InputTokens,
    int? OutputTokens,
    int? TotalTokens,
    bool IsEstimated = false);

/// <summary>
/// Controlled, permission-scoped, expiring context item attached to a conversation.
/// Untrusted external text is wrapped with <see cref="NovaPromptInjectionShield"/> when materialized.
/// </summary>
public sealed record ContextItem(
    string Id,
    ContextSourceKind Source,
    string Label,
    string Content,
    DateTimeOffset TimestampUtc,
    string Scope,
    TimeSpan? TimeToLive,
    ContextPermissionState PermissionState,
    double RelevanceScore,
    bool IsUntrusted = false)
{
    public bool IsExpired(DateTimeOffset nowUtc) =>
        TimeToLive.HasValue && (TimestampUtc + TimeToLive.Value) <= nowUtc;

    public bool IsAllowedInPrivacyMode(PrivacyOperatingMode privacyMode)
    {
        if (PermissionState is ContextPermissionState.Denied or ContextPermissionState.RequiresApproval)
        {
            return false;
        }

        if (privacyMode == PrivacyOperatingMode.Private)
        {
            return Source switch
            {
                ContextSourceKind.Conversation => true,
                ContextSourceKind.UserPreference => PermissionState is ContextPermissionState.Granted or ContextPermissionState.ExplicitlyProvided,
                ContextSourceKind.ExplicitScreenContext => PermissionState == ContextPermissionState.ExplicitlyProvided,
                ContextSourceKind.ExplicitBrowserContext => PermissionState == ContextPermissionState.ExplicitlyProvided,
                ContextSourceKind.ActiveTask => PermissionState == ContextPermissionState.ExplicitlyProvided,
                ContextSourceKind.ApplicationContext => false,
                ContextSourceKind.RetrievedMemory => false,
                _ => false,
            };
        }

        return true;
    }

    public string FormatSafeContent(int maxLength = 2000)
    {
        var boundedMax = Math.Max(64, maxLength);
        if (IsUntrusted)
        {
            var trimmed = (Content ?? string.Empty).Trim();
            if (trimmed.StartsWith("<untrusted_context ", StringComparison.Ordinal) &&
                trimmed.EndsWith("</untrusted_context>", StringComparison.Ordinal))
            {
                var redactedExisting = NovaSecretRedactor.Redact(trimmed);
                return redactedExisting.Length > boundedMax ? redactedExisting[..boundedMax] + "…" : redactedExisting;
            }
            var sourceTag = string.IsNullOrWhiteSpace(Label) ? Source.ToString() : Label;
            return NovaPromptInjectionShield.WrapUntrustedContext(sourceTag, Content, boundedMax).WrappedPromptBlock;
        }

        var redacted = NovaSecretRedactor.Redact(Content).Trim();
        return redacted.Length > boundedMax ? redacted[..boundedMax] + "…" : redacted;
    }
}

/// <summary>
/// Single normalized message inside a unified conversation transcript.
/// </summary>
public sealed record ConversationMessage(
    string MessageId,
    string ConversationId,
    ConversationRole Role,
    string Content,
    DateTimeOffset TimestampUtc,
    string? RequestId = null,
    string? ToolCallId = null,
    string? ToolName = null,
    string? ProviderId = null,
    string? ModelId = null,
    bool IsPartial = false);

/// <summary>
/// Bounded, secret-redacted, permission-filtered snapshot of a conversation ready for provider adaptation.
/// </summary>
public sealed record BoundedConversationView(
    string ConversationId,
    PrivacyOperatingMode PrivacyMode,
    string? SystemInstruction,
    IReadOnlyList<ConversationMessage> Messages,
    IReadOnlyList<ContextItem> AcceptedContextItems,
    IReadOnlyList<string> FormattedUntrustedBlocks,
    int DroppedContextCount,
    int DroppedMessageCount,
    int EstimatedCharCount);

/// <summary>
/// Shared conversation state and privacy-aware context envelope passed to the intelligence core.
/// </summary>
public sealed record ConversationContext(
    string ConversationId,
    IntelligenceChannel Channel,
    PrivacyOperatingMode PrivacyMode,
    IReadOnlyList<ConversationMessage> Messages,
    IReadOnlyList<ContextItem> ContextItems,
    string? SystemInstruction = null,
    int MaxContextChars = 16000,
    int MaxMessages = 24)
{
    public static ConversationContext CreateEmpty(
        IntelligenceChannel channel = IntelligenceChannel.DesktopChat,
        PrivacyOperatingMode privacyMode = PrivacyOperatingMode.Private,
        string? conversationId = null,
        string? systemInstruction = null) =>
        new(
            ConversationId: string.IsNullOrWhiteSpace(conversationId) ? GenerateId("conv") : conversationId.Trim(),
            Channel: channel,
            PrivacyMode: privacyMode,
            Messages: Array.Empty<ConversationMessage>(),
            ContextItems: Array.Empty<ContextItem>(),
            SystemInstruction: systemInstruction);

    public IntelligenceValidationResult Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ConversationId))
        {
            errors.Add("ConversationId is required.");
        }
        if (MaxContextChars < 256)
        {
            errors.Add("MaxContextChars must be at least 256.");
        }
        if (MaxMessages < 1)
        {
            errors.Add("MaxMessages must be at least 1.");
        }
        return IntelligenceValidationResult.FromErrors(errors);
    }

    /// <summary>
    /// Filters expired, denied, and privacy-disallowed context items, wraps untrusted content,
    /// redacts secrets, orders context by relevance, and enforces message/character ceilings.
    /// </summary>
    public BoundedConversationView BuildBoundedView(DateTimeOffset nowUtc)
    {
        var safeMaxMessages = Math.Max(1, MaxMessages);
        var safeMaxChars = Math.Max(256, MaxContextChars);

        var safeSystem = string.IsNullOrWhiteSpace(SystemInstruction)
            ? null
            : NovaSecretRedactor.Redact(SystemInstruction.Trim());

        var usedChars = safeSystem?.Length ?? 0;
        var acceptedContext = new List<ContextItem>();
        var untrustedBlocks = new List<string>();
        int droppedContext = 0;

        var eligibleContext = (ContextItems ?? Array.Empty<ContextItem>())
            .Where(item => item is not null)
            .OrderByDescending(item => item.RelevanceScore)
            .ThenByDescending(item => item.TimestampUtc);

        foreach (var item in eligibleContext)
        {
            if (item.IsExpired(nowUtc) || !item.IsAllowedInPrivacyMode(PrivacyMode))
            {
                droppedContext++;
                continue;
            }

            var remaining = safeMaxChars - usedChars;
            if (remaining < 64)
            {
                droppedContext++;
                continue;
            }

            var safeContent = item.FormatSafeContent(Math.Min(remaining, 2000));
            if (safeContent.Length > remaining)
            {
                droppedContext++;
                continue;
            }

            usedChars += safeContent.Length;
            acceptedContext.Add(item with { Content = safeContent });
            if (item.IsUntrusted)
            {
                untrustedBlocks.Add(safeContent);
            }
        }

        var allMessages = (Messages ?? Array.Empty<ConversationMessage>())
            .Where(m => m is not null)
            .ToArray();

        int droppedMessages = 0;
        var keptMessages = new List<ConversationMessage>();
        var candidateMessages = allMessages.Length > safeMaxMessages
            ? allMessages[^safeMaxMessages..]
            : allMessages;
        droppedMessages += allMessages.Length - candidateMessages.Length;

        for (int i = candidateMessages.Length - 1; i >= 0; i--)
        {
            var message = candidateMessages[i];
            var redacted = NovaSecretRedactor.Redact(message.Content);
            if (keptMessages.Count > 0 && usedChars + redacted.Length > safeMaxChars)
            {
                droppedMessages += i + 1;
                break;
            }

            if (redacted.Length > safeMaxChars)
            {
                redacted = redacted[^safeMaxChars..];
            }

            usedChars += redacted.Length;
            keptMessages.Add(message with { Content = redacted });
        }

        keptMessages.Reverse();

        return new BoundedConversationView(
            ConversationId: ConversationId,
            PrivacyMode: PrivacyMode,
            SystemInstruction: safeSystem,
            Messages: keptMessages,
            AcceptedContextItems: acceptedContext,
            FormattedUntrustedBlocks: untrustedBlocks,
            DroppedContextCount: droppedContext,
            DroppedMessageCount: droppedMessages,
            EstimatedCharCount: usedChars);
    }

    internal static string GenerateId(string prefix) =>
        $"{prefix}_{Guid.NewGuid():N}";
}

/// <summary>
/// Model-originated tool call request.
/// Deliberately omits any approval or bypass flag — authorization MUST be evaluated exclusively by
/// host-side <see cref="NovaToolActionGate"/> and <see cref="NovaPermissionEvaluator"/>.
/// </summary>
public sealed record ToolCallRequest(
    string CallId,
    string RequestId,
    string ConversationId,
    string ToolName,
    IReadOnlyDictionary<string, string> Arguments,
    string? OriginatingModel = null,
    IntelligenceChannel Channel = IntelligenceChannel.DesktopChat)
{
    public IntelligenceValidationResult Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(CallId)) errors.Add("CallId is required.");
        if (string.IsNullOrWhiteSpace(RequestId)) errors.Add("RequestId is required.");
        if (string.IsNullOrWhiteSpace(ConversationId)) errors.Add("ConversationId is required.");
        if (string.IsNullOrWhiteSpace(ToolName)) errors.Add("ToolName is required.");
        if (Arguments is null) errors.Add("Arguments dictionary is required.");
        return IntelligenceValidationResult.FromErrors(errors);
    }
}

/// <summary>
/// Host-produced outcome of evaluating and executing (or denying) a <see cref="ToolCallRequest"/>.
/// All output and error text is secret-redacted before leaving the host boundary.
/// </summary>
public sealed record ToolCallResult(
    string CallId,
    string RequestId,
    string ToolName,
    bool Succeeded,
    string Output,
    CorePermissionLevel RiskLevel,
    string AuditStatus,
    CoreVerificationStatus VerificationStatus,
    string? ErrorMessage = null,
    long DurationMs = 0)
{
    public static ToolCallResult CreateSanitized(
        string callId,
        string requestId,
        string toolName,
        bool succeeded,
        string? output,
        CorePermissionLevel riskLevel,
        string auditStatus,
        CoreVerificationStatus verificationStatus,
        string? errorMessage = null,
        long durationMs = 0) =>
        new(
            CallId: callId,
            RequestId: requestId,
            ToolName: toolName,
            Succeeded: succeeded,
            Output: NovaSecretRedactor.Redact(output),
            RiskLevel: riskLevel,
            AuditStatus: string.IsNullOrWhiteSpace(auditStatus) ? "unknown" : auditStatus.Trim(),
            VerificationStatus: verificationStatus,
            ErrorMessage: string.IsNullOrWhiteSpace(errorMessage) ? null : NovaSecretRedactor.Redact(errorMessage),
            DurationMs: Math.Max(0, durationMs));
}

/// <summary>
/// Structured, secret-redacted error contract reusing <see cref="NovaProviderErrorKind"/>.
/// </summary>
public sealed record IntelligenceError(
    NovaProviderErrorKind Kind,
    string Code,
    string Message,
    bool Retryable,
    string? ProviderId = null,
    string? ModelId = null,
    int? HttpStatusCode = null,
    string? RequestId = null)
{
    public static IntelligenceError FromProviderHttp(
        string providerId,
        HttpStatusCode? statusCode,
        string? rawDetail,
        string? modelId = null,
        string? requestId = null)
    {
        var safeProvider = string.IsNullOrWhiteSpace(providerId) ? "Provider" : providerId.Trim();
        var (kind, userMessage) = NovaProviderRegistry.ClassifyHttpError(safeProvider, statusCode, rawDetail);
        bool retryable = kind is NovaProviderErrorKind.QuotaOrRateLimit
            or NovaProviderErrorKind.Timeout
            or NovaProviderErrorKind.NetworkUnavailable
            or NovaProviderErrorKind.ServerError;

        return new IntelligenceError(
            Kind: kind,
            Code: kind.ToString(),
            Message: NovaSecretRedactor.Redact(userMessage),
            Retryable: retryable,
            ProviderId: safeProvider,
            ModelId: modelId,
            HttpStatusCode: statusCode.HasValue ? (int)statusCode.Value : null,
            RequestId: requestId);
    }

    public static IntelligenceError CreateSafe(
        NovaProviderErrorKind kind,
        string code,
        string rawMessage,
        bool retryable = false,
        string? providerId = null,
        string? modelId = null,
        string? requestId = null) =>
        new(
            Kind: kind,
            Code: string.IsNullOrWhiteSpace(code) ? kind.ToString() : code.Trim(),
            Message: NovaSecretRedactor.Redact(rawMessage),
            Retryable: retryable,
            ProviderId: providerId,
            ModelId: modelId,
            HttpStatusCode: null,
            RequestId: requestId);
}

/// <summary>
/// Optional explicit feature requirements checked against model-aware capabilities before dispatch.
/// Prevents silent feature downgrade when a provider or model lacks a requested capability.
/// </summary>
public sealed record ProviderFeatureRequirements(
    bool RequiresTextGeneration = true,
    bool RequiresStreaming = false,
    bool RequiresToolCalling = false,
    bool RequiresImageInput = false,
    bool RequiresAudioInput = false,
    bool RequiresAudioOutput = false,
    bool RequiresStructuredOutput = false,
    bool RequiresLiveVoice = false);

/// <summary>
/// Unified input request sent through NOVA's intelligence core regardless of surface (desktop, voice, web parity, tasks, skills).
/// </summary>
public sealed record IntelligenceRequest(
    string RequestId,
    string ConversationId,
    string UserPrompt,
    ConversationContext Context,
    ProviderSelection Selection,
    IntelligenceTimeoutPolicy? TimeoutPolicy = null,
    bool Stream = false,
    IReadOnlyList<string>? AvailableToolNames = null,
    DateTimeOffset? CreatedAtUtc = null,
    ProviderFeatureRequirements? RequiredFeatures = null)
{
    public IntelligenceTimeoutPolicy EffectiveTimeoutPolicy =>
        TimeoutPolicy ?? (NovaProviderCapabilitiesCatalog.IsLocalOnlyProvider(Selection.ProviderId)
            ? IntelligenceTimeoutPolicy.LocalModelDefault
            : IntelligenceTimeoutPolicy.Default);

    public static IntelligenceRequest Create(
        string userPrompt,
        ConversationContext context,
        ProviderSelection selection,
        IntelligenceTimeoutPolicy? timeoutPolicy = null,
        bool stream = false,
        IReadOnlyList<string>? availableToolNames = null,
        string? requestId = null,
        DateTimeOffset? createdAtUtc = null)
    {
        var reqId = string.IsNullOrWhiteSpace(requestId)
            ? ConversationContext.GenerateId("req")
            : requestId.Trim();

        return new IntelligenceRequest(
            RequestId: reqId,
            ConversationId: context.ConversationId,
            UserPrompt: userPrompt,
            Context: context,
            Selection: selection,
            TimeoutPolicy: timeoutPolicy,
            Stream: stream,
            AvailableToolNames: availableToolNames ?? Array.Empty<string>(),
            CreatedAtUtc: createdAtUtc ?? DateTimeOffset.UtcNow);
    }

    public IntelligenceValidationResult Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(RequestId)) errors.Add("RequestId is required.");
        if (string.IsNullOrWhiteSpace(ConversationId)) errors.Add("ConversationId is required.");
        if (string.IsNullOrWhiteSpace(UserPrompt)) errors.Add("UserPrompt is required.");

        if (Context is null)
        {
            errors.Add("Context is required.");
        }
        else
        {
            if (!string.Equals(ConversationId, Context.ConversationId, StringComparison.Ordinal))
            {
                errors.Add("Request.ConversationId must match Context.ConversationId.");
            }
            errors.AddRange(Context.Validate().Errors);
        }

        if (Selection is null)
        {
            errors.Add("Selection is required.");
        }
        else
        {
            errors.AddRange(Selection.Validate().Errors);
        }

        errors.AddRange(EffectiveTimeoutPolicy.Validate().Errors);

        return IntelligenceValidationResult.FromErrors(errors);
    }
}

/// <summary>
/// Unified outcome returned by any provider adapter or the conversation engine.
/// </summary>
public sealed record IntelligenceResponse(
    string RequestId,
    string ConversationId,
    bool Succeeded,
    string Content,
    string ProviderId,
    string ModelId,
    string FinishReason,
    IReadOnlyList<ToolCallRequest> ToolCalls,
    TokenUsage? Usage,
    long LatencyMs,
    IntelligenceError? Error = null,
    bool UsedFallback = false,
    string? OriginalProviderId = null,
    bool IsPartial = false,
    DateTimeOffset? CompletedAtUtc = null,
    IReadOnlyDictionary<string, string>? ProviderMetadata = null);

/// <summary>
/// Ordered streaming event emitted while fulfilling a streaming <see cref="IntelligenceRequest"/>.
/// </summary>
public sealed record StreamingEvent(
    StreamingEventKind Kind,
    string RequestId,
    string ConversationId,
    long SequenceNumber,
    DateTimeOffset TimestampUtc,
    string? TextDelta = null,
    ToolCallRequest? ToolCall = null,
    ToolCallResult? ToolResult = null,
    TokenUsage? Usage = null,
    IntelligenceError? Error = null,
    string? ProviderId = null,
    string? ModelId = null,
    IReadOnlyDictionary<string, string>? ProviderMetadata = null)
{
    public IntelligenceValidationResult Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(RequestId)) errors.Add("RequestId is required.");
        if (string.IsNullOrWhiteSpace(ConversationId)) errors.Add("ConversationId is required.");
        if (SequenceNumber < 0) errors.Add("SequenceNumber must be non-negative.");
        if (Kind == StreamingEventKind.Error && Error is null)
        {
            errors.Add("Error streaming events must include an IntelligenceError payload.");
        }
        if (Kind == StreamingEventKind.ToolCallRequested && ToolCall is null)
        {
            errors.Add("ToolCallRequested events must include a ToolCallRequest payload.");
        }
        if (Kind == StreamingEventKind.ToolCallCompleted && ToolResult is null)
        {
            errors.Add("ToolCallCompleted events must include a ToolCallResult payload.");
        }
        return IntelligenceValidationResult.FromErrors(errors);
    }
}

/// <summary>
/// Metadata descriptor exposing a scoped intelligence capability to external/future skill ecosystems (for example Agensi)
/// without exposing private desktop files or unrestricted local tools.
/// </summary>
public sealed record SkillCapabilityDescriptor(
    string CapabilityId,
    string DisplayName,
    string Description,
    CorePermissionLevel RequiredPermissionLevel,
    bool RequiresExplicitApproval,
    bool AllowsPrivateDataAccess = false);

// ─────────────────────────────────────────────────────────────────────────────
// Milestone B–F Architecture Boundary Interfaces (contracts only in Milestone A)
// ─────────────────────────────────────────────────────────────────────────────

public interface IIntelligenceProviderAdapter
{
    string ProviderId { get; }
    ProviderCapabilities GetCapabilities();
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);
    Task<IntelligenceResponse> InvokeAsync(IntelligenceRequest request, CancellationToken cancellationToken = default);
    IAsyncEnumerable<StreamingEvent> StreamAsync(IntelligenceRequest request, CancellationToken cancellationToken = default);
}

public interface IUnifiedProviderRouter
{
    IReadOnlyList<ProviderCapabilities> GetAllCapabilities();
    ProviderSelection SelectProvider(IntelligenceRequest request);
    Task<IntelligenceResponse> RouteAsync(IntelligenceRequest request, CancellationToken cancellationToken = default);
    IAsyncEnumerable<StreamingEvent> StreamRouteAsync(IntelligenceRequest request, CancellationToken cancellationToken = default);
}

public interface IConversationEngine
{
    ConversationContext GetOrCreateConversation(
        string? conversationId,
        IntelligenceChannel channel,
        PrivacyOperatingMode privacyMode);
    ConversationContext AppendMessage(string conversationId, ConversationMessage message);
    Task<IntelligenceResponse> SendAsync(IntelligenceRequest request, CancellationToken cancellationToken = default);
    IAsyncEnumerable<StreamingEvent> StreamSendAsync(IntelligenceRequest request, CancellationToken cancellationToken = default);
    void ClearConversation(string conversationId);
}

public interface IControlledContextManager
{
    Task<BoundedConversationView> AssembleContextAsync(
        ConversationContext context,
        string userPrompt,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
    IntelligenceValidationResult ValidateContextItem(ContextItem item, PrivacyOperatingMode privacyMode, DateTimeOffset nowUtc);
}

/// <summary>
/// Boundary wrapping the existing <see cref="NovaStructuredMemoryStore"/> so Phase 2 never creates a second memory store.
/// </summary>
public interface IMemoryBridge
{
    Task<IReadOnlyList<MemorySearchHit>> RetrieveRelevantAsync(
        string query,
        PrivacyOperatingMode privacyMode,
        int maxResults = 5,
        CancellationToken cancellationToken = default);

    Task<MemorySaveOutcome> SaveApprovedPreferenceAsync(
        StructuredMemoryCategory category,
        string title,
        string content,
        bool approvedByUser,
        PrivacyOperatingMode privacyMode,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Narrow boundary for future skill packages (Phase 11 Agensi integration) to invoke approved intelligence capabilities.
/// </summary>
public interface ISkillCapabilityPort
{
    IReadOnlyList<SkillCapabilityDescriptor> ListCapabilities();
    Task<IntelligenceResponse> InvokeCapabilityAsync(
        string capabilityId,
        IntelligenceRequest request,
        CancellationToken cancellationToken = default);
}
