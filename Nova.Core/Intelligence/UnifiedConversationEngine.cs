using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Memory;
using Nova.Core.Providers;
using Nova.Core.Security;

namespace Nova.Core.Intelligence;

/// <summary>
/// Options bounding memory footprint and duplicate-submission protection for <see cref="UnifiedConversationEngine"/>.
/// </summary>
public sealed record ConversationEngineOptions(
    int MaxConversations = 32,
    int MaxMessagesPerConversation = 64,
    int MaxAccumulatedStreamChars = 128_000,
    int MaxSeenRequestIdsPerConversation = 64);

/// <summary>
/// Single shared conversation engine connecting Milestone A contracts, Milestone B <see cref="IUnifiedProviderRouter"/>,
/// <see cref="ControlledContextManager"/>, and optional <see cref="IMemoryBridge"/>.
/// Never executes tools directly, never auto-saves messages to long-term memory, and never corrupts
/// conversation history on provider errors, cancellations, or incomplete streams.
/// </summary>
public sealed class UnifiedConversationEngine : IConversationEngine
{
    private sealed class ConversationState
    {
        public object Sync { get; } = new();
        public required string ConversationId { get; init; }
        public required IntelligenceChannel Channel { get; set; }
        public required PrivacyOperatingMode PrivacyMode { get; set; }
        public string? SystemInstruction { get; set; }
        public int MaxContextChars { get; set; } = 16000;
        public int MaxMessages { get; set; } = 24;
        public List<ConversationMessage> Messages { get; } = new();
        public List<ContextItem> ContextItems { get; } = new();
        public Queue<string> SeenRequestOrder { get; } = new();
        public HashSet<string> SeenRequestIds { get; } = new(StringComparer.Ordinal);
        public DateTimeOffset LastTouchedUtc { get; set; } = DateTimeOffset.UtcNow;
        public ContextAssemblyResult? LastAssembly { get; set; }
        public ConversationMessage? LastPartialResponse { get; set; }
    }

    private readonly IUnifiedProviderRouter _router;
    private readonly ControlledContextManager _contextManager;
    private readonly ConversationEngineOptions _options;
    private readonly ConcurrentDictionary<string, ConversationState> _conversations =
        new(StringComparer.Ordinal);

    public UnifiedConversationEngine(
        IUnifiedProviderRouter router,
        ControlledContextManager? contextManager = null,
        IMemoryBridge? memoryBridge = null,
        ConversationEngineOptions? options = null)
    {
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _contextManager = contextManager ?? new ControlledContextManager(memoryBridge);
        _options = options ?? new ConversationEngineOptions();
    }

    public IReadOnlyList<string> ListConversationIds() =>
        _conversations.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();

    public ContextAssemblyResult? GetLastAssemblyMetadata(string conversationId) =>
        _conversations.TryGetValue(conversationId, out var state) ? state.LastAssembly : null;

    public ConversationMessage? GetLastPartialResponse(string conversationId) =>
        _conversations.TryGetValue(conversationId, out var state) ? state.LastPartialResponse : null;

    public ConversationContext GetOrCreateConversation(
        string? conversationId,
        IntelligenceChannel channel,
        PrivacyOperatingMode privacyMode)
    {
        var id = string.IsNullOrWhiteSpace(conversationId)
            ? ConversationContext.GenerateId("conv")
            : conversationId.Trim();

        var state = _conversations.GetOrAdd(id, key => new ConversationState
        {
            ConversationId = key,
            Channel = channel,
            PrivacyMode = privacyMode,
            MaxMessages = Math.Clamp(_contextManager.Options.DefaultMaxMessages, 1, _options.MaxMessagesPerConversation),
            MaxContextChars = Math.Max(256, _contextManager.Options.DefaultMaxContextChars),
            LastTouchedUtc = DateTimeOffset.UtcNow,
        });

        EvictOldConversationsIfNeeded();

        lock (state.Sync)
        {
            state.LastTouchedUtc = DateTimeOffset.UtcNow;
            return SnapshotLocked(state);
        }
    }

    public ConversationContext AppendMessage(string conversationId, ConversationMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            throw new ArgumentException("ConversationId is required.", nameof(conversationId));
        }

        var state = _conversations.GetOrAdd(conversationId.Trim(), key => new ConversationState
        {
            ConversationId = key,
            Channel = IntelligenceChannel.DesktopChat,
            PrivacyMode = PrivacyOperatingMode.Private,
            LastTouchedUtc = DateTimeOffset.UtcNow,
        });

        EvictOldConversationsIfNeeded();

        lock (state.Sync)
        {
            AppendMessageLocked(state, message with { ConversationId = state.ConversationId });
            return SnapshotLocked(state);
        }
    }

    /// <summary>
    /// Non-destructive compatibility helper importing legacy turns (such as AiBrainService.ChatBubble)
    /// into the unified conversation engine while preserving order, timestamps, and redacting secrets.
    /// </summary>
    public ConversationContext ImportLegacyHistory(
        string conversationId,
        IntelligenceChannel channel,
        PrivacyOperatingMode privacyMode,
        IEnumerable<(string Role, string Content, DateTimeOffset TimestampUtc)> legacyTurns,
        string? systemInstruction = null)
    {
        ArgumentNullException.ThrowIfNull(legacyTurns);
        var state = GetOrCreateState(conversationId, channel, privacyMode, systemInstruction, null, null);

        lock (state.Sync)
        {
            foreach (var (roleRaw, content, timestamp) in legacyTurns)
            {
                var role = (roleRaw ?? string.Empty).Trim().ToLowerInvariant() switch
                {
                    "assistant" or "model" => ConversationRole.Assistant,
                    "system" => ConversationRole.System,
                    "tool" => ConversationRole.Tool,
                    _ => ConversationRole.User,
                };
                if (string.IsNullOrWhiteSpace(content)) continue;
                AppendMessageLocked(state, new ConversationMessage(
                    MessageId: ConversationContext.GenerateId("msg"),
                    ConversationId: state.ConversationId,
                    Role: role,
                    Content: content,
                    TimestampUtc: timestamp));
            }
            return SnapshotLocked(state);
        }
    }

    public void ClearConversation(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId)) return;
        _conversations.TryRemove(conversationId.Trim(), out _);
    }

    public async Task<IntelligenceResponse> SendAsync(
        IntelligenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = request.Validate();
        if (!validation.IsValid)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                request.Selection?.ProviderId ?? string.Empty,
                request.Selection?.ModelId ?? string.Empty,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "ValidationFailed",
                    string.Join(" ", validation.Errors),
                    retryable: false,
                    providerId: request.Selection?.ProviderId,
                    modelId: request.Selection?.ModelId,
                    requestId: request.RequestId),
                latencyMs: 0);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ProviderAdapterHelpers.CancelledResponse(
                request,
                request.Selection.ProviderId,
                request.Selection.ModelId,
                latencyMs: 0);
        }

        var state = GetOrCreateState(
            request.ConversationId,
            request.Context.Channel,
            request.Context.PrivacyMode,
            request.Context.SystemInstruction,
            request.Context.MaxContextChars,
            request.Context.MaxMessages);

        if (!TryReserveRequestId(state, request.RequestId))
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                request.Selection.ProviderId,
                request.Selection.ModelId,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "DuplicateRequest",
                    $"Request '{request.RequestId}' was already processed for this conversation.",
                    retryable: false,
                    providerId: request.Selection.ProviderId,
                    modelId: request.Selection.ModelId,
                    requestId: request.RequestId),
                latencyMs: 0);
        }

        var selection = _router.SelectProvider(request);
        var modelCaps = ResolveModelCapabilities(selection.ProviderId, selection.ModelId);
        var mergedContext = MergeContextSnapshot(state, request.Context);

        var now = request.CreatedAtUtc ?? DateTimeOffset.UtcNow;
        var assembly = await _contextManager.AssembleForModelAsync(
            mergedContext,
            request.UserPrompt,
            modelCaps,
            now,
            cancellationToken).ConfigureAwait(false);

        lock (state.Sync)
        {
            state.LastAssembly = assembly;
        }

        if (!assembly.Succeeded)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                selection.ProviderId,
                selection.ModelId,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "ContextBudgetExceeded",
                    assembly.BudgetError ?? "Context exceeded the allowed budget.",
                    retryable: false,
                    providerId: selection.ProviderId,
                    modelId: selection.ModelId,
                    requestId: request.RequestId),
                latencyMs: 0);
        }

        var boundedRequest = request with
        {
            Selection = selection,
            Stream = false,
            Context = new ConversationContext(
                ConversationId: request.ConversationId,
                Channel: request.Context.Channel,
                PrivacyMode: request.Context.PrivacyMode,
                Messages: assembly.View.Messages,
                ContextItems: assembly.View.AcceptedContextItems,
                SystemInstruction: assembly.View.SystemInstruction,
                MaxContextChars: assembly.EffectiveBudgetChars,
                MaxMessages: mergedContext.MaxMessages),
        };

        var response = await _router.RouteAsync(boundedRequest, cancellationToken).ConfigureAwait(false);

        if (response.Succeeded)
        {
            var completedAt = response.CompletedAtUtc ?? DateTimeOffset.UtcNow;
            lock (state.Sync)
            {
                state.LastPartialResponse = null;
                AppendMessageLocked(state, new ConversationMessage(
                    MessageId: ConversationContext.GenerateId("msg"),
                    ConversationId: state.ConversationId,
                    Role: ConversationRole.User,
                    Content: request.UserPrompt,
                    TimestampUtc: now,
                    RequestId: request.RequestId));

                if (!string.IsNullOrWhiteSpace(response.Content) || response.ToolCalls.Count > 0)
                {
                    AppendMessageLocked(state, new ConversationMessage(
                        MessageId: ConversationContext.GenerateId("msg"),
                        ConversationId: state.ConversationId,
                        Role: ConversationRole.Assistant,
                        Content: response.Content,
                        TimestampUtc: completedAt,
                        RequestId: request.RequestId,
                        ProviderId: response.ProviderId,
                        ModelId: response.ModelId,
                        IsPartial: false));
                }
            }
        }

        return response;
    }

    public async IAsyncEnumerable<StreamingEvent> StreamSendAsync(
        IntelligenceRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        long seq = 0;

        var validation = request.Validate();
        if (!validation.IsValid)
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "ValidationFailed",
                    string.Join(" ", validation.Errors),
                    retryable: false,
                    providerId: request.Selection?.ProviderId,
                    modelId: request.Selection?.ModelId,
                    requestId: request.RequestId),
                ProviderId: request.Selection?.ProviderId,
                ModelId: request.Selection?.ModelId);
            yield break;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            yield return new StreamingEvent(
                StreamingEventKind.Cancelled,
                request.RequestId,
                request.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.Cancelled,
                    "Cancelled",
                    "Conversation stream was cancelled before starting.",
                    retryable: false,
                    providerId: request.Selection.ProviderId,
                    modelId: request.Selection.ModelId,
                    requestId: request.RequestId),
                ProviderId: request.Selection.ProviderId,
                ModelId: request.Selection.ModelId);
            yield break;
        }

        var state = GetOrCreateState(
            request.ConversationId,
            request.Context.Channel,
            request.Context.PrivacyMode,
            request.Context.SystemInstruction,
            request.Context.MaxContextChars,
            request.Context.MaxMessages);

        if (!TryReserveRequestId(state, request.RequestId))
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "DuplicateRequest",
                    $"Request '{request.RequestId}' was already processed for this conversation.",
                    retryable: false,
                    providerId: request.Selection.ProviderId,
                    modelId: request.Selection.ModelId,
                    requestId: request.RequestId),
                ProviderId: request.Selection.ProviderId,
                ModelId: request.Selection.ModelId);
            yield break;
        }

        var selection = _router.SelectProvider(request);
        var modelCaps = ResolveModelCapabilities(selection.ProviderId, selection.ModelId);
        var mergedContext = MergeContextSnapshot(state, request.Context);
        var now = request.CreatedAtUtc ?? DateTimeOffset.UtcNow;

        var assembly = await _contextManager.AssembleForModelAsync(
            mergedContext,
            request.UserPrompt,
            modelCaps,
            now,
            cancellationToken).ConfigureAwait(false);

        lock (state.Sync)
        {
            state.LastAssembly = assembly;
        }

        if (!assembly.Succeeded)
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "ContextBudgetExceeded",
                    assembly.BudgetError ?? "Context exceeded the allowed budget.",
                    retryable: false,
                    providerId: selection.ProviderId,
                    modelId: selection.ModelId,
                    requestId: request.RequestId),
                ProviderId: selection.ProviderId,
                ModelId: selection.ModelId);
            yield break;
        }

        var boundedRequest = request with
        {
            Selection = selection,
            Stream = true,
            Context = new ConversationContext(
                ConversationId: request.ConversationId,
                Channel: request.Context.Channel,
                PrivacyMode: request.Context.PrivacyMode,
                Messages: assembly.View.Messages,
                ContextItems: assembly.View.AcceptedContextItems,
                SystemInstruction: assembly.View.SystemInstruction,
                MaxContextChars: assembly.EffectiveBudgetChars,
                MaxMessages: mergedContext.MaxMessages),
        };

        var accumulated = new StringBuilder();
        bool sawToolCall = false;
        bool sawCompleted = false;
        bool sawTerminalErrorOrCancel = false;
        string? activeProvider = selection.ProviderId;
        string? activeModel = selection.ModelId;
        IntelligenceError? caughtError = null;

        IAsyncEnumerator<StreamingEvent>? enumerator = null;
        try
        {
            enumerator = _router.StreamRouteAsync(boundedRequest, cancellationToken).GetAsyncEnumerator(cancellationToken);
            while (true)
            {
                var (moved, current, error) = await MoveNextSafeAsync(enumerator, request.RequestId, activeProvider, activeModel, cancellationToken)
                    .ConfigureAwait(false);
                if (error is not null)
                {
                    caughtError = error;
                    break;
                }
                if (!moved || current is null) break;

                activeProvider = current.ProviderId ?? activeProvider;
                activeModel = current.ModelId ?? activeModel;

                if (current.Kind == StreamingEventKind.TextDelta && !string.IsNullOrEmpty(current.TextDelta))
                {
                    int remaining = _options.MaxAccumulatedStreamChars - accumulated.Length;
                    if (remaining > 0)
                    {
                        accumulated.Append(current.TextDelta.Length <= remaining
                            ? current.TextDelta
                            : current.TextDelta[..remaining]);
                    }
                }
                else if (current.Kind == StreamingEventKind.ToolCallRequested)
                {
                    sawToolCall = true;
                }
                else if (current.Kind == StreamingEventKind.Completed)
                {
                    if (sawCompleted || sawTerminalErrorOrCancel) continue;
                    sawCompleted = true;
                }
                else if (current.Kind is StreamingEventKind.Cancelled or StreamingEventKind.Error)
                {
                    if (sawTerminalErrorOrCancel || sawCompleted) continue;
                    sawTerminalErrorOrCancel = true;
                }

                yield return current with
                {
                    SequenceNumber = seq++,
                    RequestId = request.RequestId,
                    ConversationId = request.ConversationId,
                    ProviderId = activeProvider,
                    ModelId = activeModel,
                };

                if (sawCompleted || sawTerminalErrorOrCancel) break;
            }
        }
        finally
        {
            if (enumerator is not null)
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }
        }

        if (caughtError is not null && !sawTerminalErrorOrCancel && !sawCompleted)
        {
            sawTerminalErrorOrCancel = true;
            var kind = caughtError.Kind == NovaProviderErrorKind.Cancelled
                ? StreamingEventKind.Cancelled
                : StreamingEventKind.Error;
            yield return new StreamingEvent(
                kind,
                request.RequestId,
                request.ConversationId,
                seq++,
                DateTimeOffset.UtcNow,
                Error: caughtError,
                ProviderId: activeProvider,
                ModelId: activeModel);
        }
        else if (!sawCompleted && !sawTerminalErrorOrCancel)
        {
            sawTerminalErrorOrCancel = true;
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                seq++,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.InvalidResponse,
                    "IncompleteStream",
                    "Conversation stream ended before completion.",
                    retryable: true,
                    providerId: activeProvider,
                    modelId: activeModel,
                    requestId: request.RequestId),
                ProviderId: activeProvider,
                ModelId: activeModel);
        }

        // Only commit to conversation transcript on clean completion; store partial output separately for diagnostics/recovery.
        if (sawCompleted && !sawTerminalErrorOrCancel)
        {
            var completedText = NovaSecretRedactor.Redact(accumulated.ToString()).Trim();
            lock (state.Sync)
            {
                state.LastPartialResponse = null;
                AppendMessageLocked(state, new ConversationMessage(
                    MessageId: ConversationContext.GenerateId("msg"),
                    ConversationId: state.ConversationId,
                    Role: ConversationRole.User,
                    Content: request.UserPrompt,
                    TimestampUtc: now,
                    RequestId: request.RequestId));

                if (!string.IsNullOrEmpty(completedText) || sawToolCall)
                {
                    AppendMessageLocked(state, new ConversationMessage(
                        MessageId: ConversationContext.GenerateId("msg"),
                        ConversationId: state.ConversationId,
                        Role: ConversationRole.Assistant,
                        Content: completedText,
                        TimestampUtc: DateTimeOffset.UtcNow,
                        RequestId: request.RequestId,
                        ProviderId: activeProvider,
                        ModelId: activeModel,
                        IsPartial: false));
                }
            }
        }
        else if (accumulated.Length > 0)
        {
            lock (state.Sync)
            {
                state.LastPartialResponse = new ConversationMessage(
                    MessageId: ConversationContext.GenerateId("msg"),
                    ConversationId: state.ConversationId,
                    Role: ConversationRole.Assistant,
                    Content: NovaSecretRedactor.Redact(accumulated.ToString()),
                    TimestampUtc: DateTimeOffset.UtcNow,
                    RequestId: request.RequestId,
                    ProviderId: activeProvider,
                    ModelId: activeModel,
                    IsPartial: true);
            }
        }
    }

    private static async Task<(bool Moved, StreamingEvent? Event, IntelligenceError? Error)> MoveNextSafeAsync(
        IAsyncEnumerator<StreamingEvent> enumerator,
        string requestId,
        string? providerId,
        string? modelId,
        CancellationToken cancellationToken)
    {
        try
        {
            bool moved = await enumerator.MoveNextAsync().ConfigureAwait(false);
            return (moved, moved ? enumerator.Current : null, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (false, null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.Cancelled,
                "Cancelled",
                "Conversation stream was cancelled by the caller.",
                retryable: false,
                providerId: providerId,
                modelId: modelId,
                requestId: requestId));
        }
        catch (Exception ex)
        {
            return (false, null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.NetworkUnavailable,
                "StreamException",
                NovaSecretRedactor.Redact(ex.Message),
                retryable: true,
                providerId: providerId,
                modelId: modelId,
                requestId: requestId));
        }
    }

    private ModelCapabilities ResolveModelCapabilities(string? providerId, string? modelId)
    {
        if (_router is UnifiedProviderRouter concrete)
        {
            return concrete.GetModelCapabilities(providerId, modelId);
        }
        return ProviderModelCatalog.Resolve(providerId, modelId);
    }

    private ConversationState GetOrCreateState(
        string conversationId,
        IntelligenceChannel channel,
        PrivacyOperatingMode privacyMode,
        string? systemInstruction,
        int? maxContextChars,
        int? maxMessages)
    {
        var id = string.IsNullOrWhiteSpace(conversationId)
            ? ConversationContext.GenerateId("conv")
            : conversationId.Trim();

        var state = _conversations.GetOrAdd(id, key => new ConversationState
        {
            ConversationId = key,
            Channel = channel,
            PrivacyMode = privacyMode,
            SystemInstruction = systemInstruction,
            MaxContextChars = maxContextChars ?? _contextManager.Options.DefaultMaxContextChars,
            MaxMessages = Math.Clamp(maxMessages ?? _contextManager.Options.DefaultMaxMessages, 1, _options.MaxMessagesPerConversation),
            LastTouchedUtc = DateTimeOffset.UtcNow,
        });

        EvictOldConversationsIfNeeded();
        return state;
    }

    private static ConversationContext MergeContextSnapshot(ConversationState state, ConversationContext incoming)
    {
        lock (state.Sync)
        {
            state.Channel = incoming.Channel;
            state.PrivacyMode = incoming.PrivacyMode;
            state.LastTouchedUtc = DateTimeOffset.UtcNow;

            var mergedMessages = new List<ConversationMessage>(state.Messages);
            var seenMsgIds = new HashSet<string>(mergedMessages.Select(m => m.MessageId), StringComparer.Ordinal);
            if (incoming.Messages is not null)
            {
                foreach (var msg in incoming.Messages)
                {
                    if (msg is null || !seenMsgIds.Add(msg.MessageId)) continue;
                    mergedMessages.Add(msg);
                }
            }

            var mergedItems = new List<ContextItem>(state.ContextItems);
            var seenItemIds = new HashSet<string>(mergedItems.Select(i => i.Id), StringComparer.Ordinal);
            if (incoming.ContextItems is not null)
            {
                foreach (var item in incoming.ContextItems)
                {
                    if (item is null || !seenItemIds.Add(item.Id)) continue;
                    mergedItems.Add(item);
                }
            }

            var systemInstruction = !string.IsNullOrWhiteSpace(incoming.SystemInstruction)
                ? incoming.SystemInstruction
                : state.SystemInstruction;

            return new ConversationContext(
                ConversationId: state.ConversationId,
                Channel: incoming.Channel,
                PrivacyMode: incoming.PrivacyMode,
                Messages: mergedMessages,
                ContextItems: mergedItems,
                SystemInstruction: systemInstruction,
                MaxContextChars: incoming.MaxContextChars > 0 ? incoming.MaxContextChars : state.MaxContextChars,
                MaxMessages: incoming.MaxMessages > 0 ? incoming.MaxMessages : state.MaxMessages);
        }
    }

    private void AppendMessageLocked(ConversationState state, ConversationMessage message)
    {
        var redacted = message with
        {
            MessageId = string.IsNullOrWhiteSpace(message.MessageId) ? ConversationContext.GenerateId("msg") : message.MessageId,
            Content = NovaSecretRedactor.Redact(message.Content),
        };
        state.Messages.Add(redacted);
        state.LastTouchedUtc = DateTimeOffset.UtcNow;
        int cap = Math.Max(1, _options.MaxMessagesPerConversation);
        while (state.Messages.Count > cap)
        {
            state.Messages.RemoveAt(0);
        }
    }

    private bool TryReserveRequestId(ConversationState state, string requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId)) return false;
        lock (state.Sync)
        {
            if (!state.SeenRequestIds.Add(requestId))
            {
                return false;
            }
            state.SeenRequestOrder.Enqueue(requestId);
            int cap = Math.Max(4, _options.MaxSeenRequestIdsPerConversation);
            while (state.SeenRequestOrder.Count > cap)
            {
                var evicted = state.SeenRequestOrder.Dequeue();
                state.SeenRequestIds.Remove(evicted);
            }
            return true;
        }
    }

    private static ConversationContext SnapshotLocked(ConversationState state) =>
        new(
            ConversationId: state.ConversationId,
            Channel: state.Channel,
            PrivacyMode: state.PrivacyMode,
            Messages: state.Messages.ToArray(),
            ContextItems: state.ContextItems.ToArray(),
            SystemInstruction: state.SystemInstruction,
            MaxContextChars: state.MaxContextChars,
            MaxMessages: state.MaxMessages);

    private void EvictOldConversationsIfNeeded()
    {
        int max = Math.Max(1, _options.MaxConversations);
        while (_conversations.Count > max)
        {
            var oldest = _conversations.Values
                .OrderBy(c => c.LastTouchedUtc)
                .FirstOrDefault();
            if (oldest is null) break;
            _conversations.TryRemove(oldest.ConversationId, out _);
        }
    }
}
