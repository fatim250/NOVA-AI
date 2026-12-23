using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Intelligence;
using Nova.Core.Memory;
using Nova.Core.Providers;
using Nova.Core.Security;
using Xunit;

namespace Nova.Core.Tests;

public sealed class NovaConversationEngineTests
{
    private sealed class FakeAdapter : IModelAwareProviderAdapter
    {
        public string ProviderId { get; init; } = "OpenAI";
        public Func<IntelligenceRequest, CancellationToken, Task<IntelligenceResponse>>? OnInvoke { get; set; }
        public Func<IntelligenceRequest, CancellationToken, IAsyncEnumerable<StreamingEvent>>? OnStream { get; set; }
        public List<IntelligenceRequest> ReceivedRequests { get; } = new();
        public bool StreamEnumeratorDisposed { get; set; }
        public ModelCapabilities? CapabilitiesOverride { get; set; }

        public ProviderCapabilities GetCapabilities() =>
            NovaProviderCapabilitiesCatalog.ForProvider(ProviderId)
            ?? new ProviderCapabilities(ProviderId, ProviderId, true, true, false, false, false, true, false, 16000, "Mock adapter");

        public ModelCapabilities GetModelCapabilities(string? modelId) =>
            CapabilitiesOverride ?? ProviderModelCatalog.Resolve(ProviderId, modelId);

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<IntelligenceResponse> InvokeAsync(IntelligenceRequest request, CancellationToken cancellationToken = default)
        {
            ReceivedRequests.Add(request);
            if (OnInvoke is not null) return OnInvoke(request, cancellationToken);
            return Task.FromResult(new IntelligenceResponse(
                RequestId: request.RequestId,
                ConversationId: request.ConversationId,
                Succeeded: true,
                Content: $"Echo: {request.UserPrompt}",
                ProviderId: ProviderId,
                ModelId: request.Selection.ModelId,
                FinishReason: "stop",
                ToolCalls: Array.Empty<ToolCallRequest>(),
                Usage: new TokenUsage(10, 5, 15, IsEstimated: false),
                LatencyMs: 12,
                CompletedAtUtc: DateTimeOffset.UtcNow));
        }

        public IAsyncEnumerable<StreamingEvent> StreamAsync(IntelligenceRequest request, CancellationToken cancellationToken = default)
        {
            ReceivedRequests.Add(request);
            if (OnStream is not null) return OnStream(request, cancellationToken);
            return DefaultStream(request, cancellationToken);
        }

        private async IAsyncEnumerable<StreamingEvent> DefaultStream(
            IntelligenceRequest request,
            [EnumeratorCancellation] CancellationToken ct)
        {
            try
            {
                yield return new StreamingEvent(StreamingEventKind.Started, request.RequestId, request.ConversationId, 0, DateTimeOffset.UtcNow, ProviderId: ProviderId, ModelId: request.Selection.ModelId);
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                yield return new StreamingEvent(StreamingEventKind.TextDelta, request.RequestId, request.ConversationId, 1, DateTimeOffset.UtcNow, TextDelta: "Hello ", ProviderId: ProviderId, ModelId: request.Selection.ModelId);
                yield return new StreamingEvent(StreamingEventKind.TextDelta, request.RequestId, request.ConversationId, 2, DateTimeOffset.UtcNow, TextDelta: "world!", ProviderId: ProviderId, ModelId: request.Selection.ModelId);
                yield return new StreamingEvent(StreamingEventKind.Completed, request.RequestId, request.ConversationId, 3, DateTimeOffset.UtcNow, ProviderId: ProviderId, ModelId: request.Selection.ModelId);
            }
            finally
            {
                StreamEnumeratorDisposed = true;
            }
        }
    }

    private sealed class DisposableTrackingStream : IAsyncEnumerable<StreamingEvent>
    {
        private readonly List<StreamingEvent> _events;
        private readonly Action _onDispose;
        private readonly bool _throwOnThird;
        private readonly bool _waitForCancel;

        public DisposableTrackingStream(List<StreamingEvent> events, Action onDispose, bool throwOnThird = false, bool waitForCancel = false)
        {
            _events = events;
            _onDispose = onDispose;
            _throwOnThird = throwOnThird;
            _waitForCancel = waitForCancel;
        }

        public IAsyncEnumerator<StreamingEvent> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            new Enumerator(_events, _onDispose, _throwOnThird, _waitForCancel, cancellationToken);

        private sealed class Enumerator : IAsyncEnumerator<StreamingEvent>
        {
            private readonly List<StreamingEvent> _events;
            private readonly Action _onDispose;
            private readonly bool _throwOnThird;
            private readonly bool _waitForCancel;
            private readonly CancellationToken _ct;
            private int _index = -1;

            public Enumerator(List<StreamingEvent> events, Action onDispose, bool throwOnThird, bool waitForCancel, CancellationToken ct)
            {
                _events = events;
                _onDispose = onDispose;
                _throwOnThird = throwOnThird;
                _waitForCancel = waitForCancel;
                _ct = ct;
            }

            public StreamingEvent Current => _events[_index];

            public async ValueTask<bool> MoveNextAsync()
            {
                _index++;
                if (_throwOnThird && _index == 2)
                {
                    throw new InvalidOperationException("Upstream stream broke with key sk-leaksecret123456789012345678");
                }
                if (_waitForCancel && _index == 2)
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), _ct);
                }
                if (_index >= _events.Count) return false;
                await Task.Yield();
                return true;
            }

            public ValueTask DisposeAsync()
            {
                _onDispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private static IntelligenceRequest BuildRequest(
        ConversationContext context,
        string prompt,
        string providerId = "OpenAI",
        string modelId = "gpt-4o-mini",
        string? requestId = null,
        bool stream = false,
        IReadOnlyList<string>? tools = null,
        FallbackPolicyKind fallbackPolicy = FallbackPolicyKind.None,
        string? fallbackProvider = null,
        string? fallbackModel = null,
        IntelligenceTimeoutPolicy? timeoutPolicy = null) =>
        IntelligenceRequest.Create(
            userPrompt: prompt,
            context: context,
            selection: new ProviderSelection(providerId, modelId, fallbackProvider, fallbackModel, fallbackPolicy),
            timeoutPolicy: timeoutPolicy,
            stream: stream,
            availableToolNames: tools,
            requestId: requestId);

    [Fact]
    public async Task ConversationLifecycle_CreateSendOrderImportLegacy_AndErrorDoesNotCorruptHistory()
    {
        var adapter = new FakeAdapter { ProviderId = "Gemini" };
        var router = new UnifiedProviderRouter(new[] { adapter });
        var engine = new UnifiedConversationEngine(router);

        var conv = engine.GetOrCreateConversation("conv_life", IntelligenceChannel.DesktopChat, PrivacyOperatingMode.Private);
        Assert.Equal("conv_life", conv.ConversationId);

        // Import legacy ChatBubble-like history non-destructively
        var t0 = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var imported = engine.ImportLegacyHistory(
            "conv_life",
            IntelligenceChannel.DesktopChat,
            PrivacyOperatingMode.Private,
            new[]
            {
                ("user", "Prior question with AIzaSySecretKey12345678901234567", t0),
                ("assistant", "Prior answer", t0.AddSeconds(5)),
            },
            systemInstruction: "Be helpful.");

        Assert.Equal(2, imported.Messages.Count);
        Assert.DoesNotContain("AIzaSySecretKey", imported.Messages[0].Content);
        Assert.Contains("[REDACTED]", imported.Messages[0].Content);

        // Send a valid turn
        var req1 = BuildRequest(imported, "Follow up", providerId: "Gemini", modelId: "gemini-4-hydrogen", requestId: "req_1");
        var resp1 = await engine.SendAsync(req1);
        Assert.True(resp1.Succeeded);
        Assert.Equal("Echo: Follow up", resp1.Content);

        var afterTurn = engine.GetOrCreateConversation("conv_life", IntelligenceChannel.DesktopChat, PrivacyOperatingMode.Private);
        Assert.Equal(4, afterTurn.Messages.Count);
        Assert.Equal(ConversationRole.User, afterTurn.Messages[2].Role);
        Assert.Equal(ConversationRole.Assistant, afterTurn.Messages[3].Role);
        Assert.Equal("req_1", afterTurn.Messages[3].RequestId);

        // Duplicate request ID is rejected without calling the provider again
        int priorCalls = adapter.ReceivedRequests.Count;
        var dupResp = await engine.SendAsync(req1);
        Assert.False(dupResp.Succeeded);
        Assert.Equal("DuplicateRequest", dupResp.Error?.Code);
        Assert.Equal(priorCalls, adapter.ReceivedRequests.Count);

        // Empty prompt fails validation without altering history
        var emptyResp = await engine.SendAsync(BuildRequest(afterTurn, "   ", providerId: "Gemini", modelId: "gemini-4-hydrogen", requestId: "req_empty"));
        Assert.False(emptyResp.Succeeded);
        Assert.Equal(NovaProviderErrorKind.ValidationFailed, emptyResp.Error?.Kind);

        // Provider failure leaves history intact (no bogus assistant error message persisted)
        adapter.OnInvoke = (r, _) => Task.FromResult(new IntelligenceResponse(
            r.RequestId, r.ConversationId, false, string.Empty, "Gemini", r.Selection.ModelId, "error",
            Array.Empty<ToolCallRequest>(), null, 5,
            IntelligenceError.CreateSafe(NovaProviderErrorKind.ServerError, "ServerError", "fail AIzaSyKey12345678901234567890", true, "Gemini", r.Selection.ModelId, r.RequestId)));
        var failResp = await engine.SendAsync(BuildRequest(afterTurn, "Will fail", providerId: "Gemini", modelId: "gemini-4-hydrogen", requestId: "req_fail"));
        Assert.False(failResp.Succeeded);
        Assert.DoesNotContain("AIzaSyKey", failResp.Error?.Message);

        var afterFail = engine.GetOrCreateConversation("conv_life", IntelligenceChannel.DesktopChat, PrivacyOperatingMode.Private);
        Assert.Equal(4, afterFail.Messages.Count);
    }

    [Fact]
    public async Task ContextManager_EnforcesKnownAndUnknownLimits_PreservesSystem_AndExcludesSecrets()
    {
        var now = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        var manager = new ControlledContextManager(
            options: new ContextAssemblyOptions(
                UnknownContextLimitChars: 600,
                ReservedOutputChars: 100,
                DefaultMaxContextChars: 16000,
                DefaultMaxMessages: 10,
                MinimumBudgetChars: 256));

        var messages = Enumerable.Range(0, 8)
            .Select(i => new ConversationMessage($"m{i}", "conv_ctx", i % 2 == 0 ? ConversationRole.User : ConversationRole.Assistant, new string('x', 80), now.AddSeconds(i)))
            .ToArray();

        var items = new[]
        {
            new ContextItem("c_secret_label", ContextSourceKind.UserPreference, "api_key_backup", "value", now, "settings", null, ContextPermissionState.Granted, 0.99),
            new ContextItem("c_expired", ContextSourceKind.UserPreference, "Old", "stale", now.AddHours(-2), "global", TimeSpan.FromMinutes(10), ContextPermissionState.Granted, 0.95),
            new ContextItem("c_denied", ContextSourceKind.UserPreference, "Denied", "no", now, "global", null, ContextPermissionState.Denied, 0.9),
            new ContextItem("c_valid", ContextSourceKind.UserPreference, "Style", "Short answers", now, "global", null, ContextPermissionState.Granted, 0.8),
        };

        var ctx = new ConversationContext("conv_ctx", IntelligenceChannel.DesktopChat, PrivacyOperatingMode.Context, messages, items, "SYSTEM_RULES", MaxContextChars: 8000, MaxMessages: 10);

        // Unknown model limit uses conservative UnknownContextLimitChars (600)
        var unknownModel = new ModelCapabilities("Ollama", "local-custom", true, true, false, false, false, false, false, true, false, MaxContextTokens: null, IsLocalOnly: true, IsKnownModel: false, Notes: "unknown");
        var unknownResult = await manager.AssembleForModelAsync(ctx, "Question", unknownModel, now);
        Assert.True(unknownResult.Succeeded);
        Assert.True(unknownResult.IsTokenCountEstimated);
        Assert.Equal(600, unknownResult.EffectiveBudgetChars);
        Assert.True(unknownResult.WasTruncated);
        Assert.Equal("SYSTEM_RULES", unknownResult.View.SystemInstruction);
        Assert.Single(unknownResult.View.AcceptedContextItems);
        Assert.Equal("c_valid", unknownResult.View.AcceptedContextItems[0].Id);
        Assert.Contains("sensitive_metadata", unknownResult.ExcludedReasons);
        Assert.Contains("expired", unknownResult.ExcludedReasons);
        Assert.Contains("permission_denied", unknownResult.ExcludedReasons);
        Assert.True(unknownResult.View.Messages.Count < messages.Length);

        // Known small context window never silently exceeds MaxContextTokens * 4 - ReservedOutputChars
        var tinyKnown = new ModelCapabilities("OpenAI", "tiny", true, true, false, false, false, false, false, false, false, MaxContextTokens: 120, IsLocalOnly: false, IsKnownModel: true, Notes: "tiny");
        var tinyResult = await manager.AssembleForModelAsync(ctx, "Short", tinyKnown, now);
        Assert.True(tinyResult.Succeeded);
        Assert.Equal(380, tinyResult.EffectiveBudgetChars); // 120*4 - 100 = 380
        Assert.True(tinyResult.View.EstimatedCharCount <= 380);

        // System instruction + prompt exceeding budget returns BudgetError instead of silently dropping system instructions
        var hugePrompt = new string('p', 600);
        var overflowResult = await manager.AssembleForModelAsync(ctx, hugePrompt, tinyKnown, now);
        Assert.False(overflowResult.Succeeded);
        Assert.NotNull(overflowResult.BudgetError);
        Assert.Equal("SYSTEM_RULES", overflowResult.View.SystemInstruction);
    }

    [Fact]
    public async Task MemoryBridge_WrapsExistingStore_EnforcesPrivacyAndApproval_AndNeverAutoSavesTurns()
    {
        var store = new NovaStructuredMemoryStore(storagePath: null);
        store.AddOrMerge(StructuredMemoryCategory.Preferences, "Coffee preference", "Prefers concise morning briefings", "user_explicit", approvedByUser: true);
        store.AddOrMerge(StructuredMemoryCategory.Reference, "Unapproved note", "Prefers secret draft sk-proj-12345678901234567890", "background_auto", approvedByUser: false);

        var bridge = new StructuredMemoryBridge(store);

        // Private mode returns ZERO memories by default
        var privateHits = await bridge.RetrieveRelevantAsync("coffee", PrivacyOperatingMode.Private);
        Assert.Empty(privateHits);

        // Context mode retrieves ONLY approved relevant entries
        var contextHits = await bridge.RetrieveRelevantAsync("coffee briefings", PrivacyOperatingMode.Context);
        Assert.Single(contextHits);
        Assert.Equal("Coffee preference", contextHits[0].Entry.Title);

        // Unapproved entries are NEVER returned even if query matches
        var unapprovedHits = await bridge.RetrieveRelevantAsync("secret draft", PrivacyOperatingMode.Assistant);
        Assert.Empty(unapprovedHits);

        // Unapproved save and Private mode save are blocked
        var deniedUnapproved = await bridge.SaveApprovedPreferenceAsync(StructuredMemoryCategory.Preferences, "Auto", "Value", approvedByUser: false, PrivacyOperatingMode.Context);
        Assert.False(deniedUnapproved.Saved);
        var deniedPrivate = await bridge.SaveApprovedPreferenceAsync(StructuredMemoryCategory.Preferences, "Priv", "Value", approvedByUser: true, PrivacyOperatingMode.Private);
        Assert.False(deniedPrivate.Saved);

        // Sending a conversation turn through engine must NOT auto-save messages to long-term memory
        int countBefore = store.ListAll().Count;
        var router = new UnifiedProviderRouter(new[] { new FakeAdapter { ProviderId = "OpenAI" } });
        var engine = new UnifiedConversationEngine(router, memoryBridge: bridge);
        var ctx = engine.GetOrCreateConversation("conv_mem", IntelligenceChannel.DesktopChat, PrivacyOperatingMode.Context);
        var resp = await engine.SendAsync(BuildRequest(ctx, "Tell me about coffee briefings", requestId: "req_mem_1"));
        Assert.True(resp.Succeeded);
        Assert.Equal(countBefore, store.ListAll().Count);
        Assert.True(engine.GetLastAssemblyMetadata("conv_mem")?.MemoryRetrieved);
        Assert.Equal(1, engine.GetLastAssemblyMetadata("conv_mem")?.MemoryItemsIncluded);
    }

    [Fact]
    public async Task StreamSendAsync_NormalCancelTimeoutErrorPartialAndDisposal()
    {
        var adapter = new FakeAdapter { ProviderId = "OpenAI" };
        var router = new UnifiedProviderRouter(new[] { adapter });
        var engine = new UnifiedConversationEngine(router);
        var conv = engine.GetOrCreateConversation("conv_stream", IntelligenceChannel.DesktopChat, PrivacyOperatingMode.Private);

        // 1. Normal stream commits transcript & disposes enumerator
        var okEvents = new List<StreamingEvent>();
        await foreach (var evt in engine.StreamSendAsync(BuildRequest(conv, "Stream hi", stream: true, requestId: "req_s1")))
        {
            okEvents.Add(evt);
        }
        Assert.True(adapter.StreamEnumeratorDisposed);
        Assert.Equal("Hello world!", string.Concat(okEvents.Where(e => e.Kind == StreamingEventKind.TextDelta).Select(e => e.TextDelta)));
        Assert.Equal(StreamingEventKind.Completed, okEvents[^1].Kind);
        Assert.Equal(Enumerable.Range(0, okEvents.Count).Select(i => (long)i), okEvents.Select(e => e.SequenceNumber));
        Assert.Equal(2, engine.GetOrCreateConversation("conv_stream", IntelligenceChannel.DesktopChat, PrivacyOperatingMode.Private).Messages.Count);

        // 2. Mid-stream failure: never emits Completed, redacts secret, records IsPartial separately, disposes stream
        bool failDisposed = false;
        adapter.OnStream = (r, _) => new DisposableTrackingStream(
            new List<StreamingEvent>
            {
                new(StreamingEventKind.Started, r.RequestId, r.ConversationId, 0, DateTimeOffset.UtcNow, ProviderId: "OpenAI", ModelId: r.Selection.ModelId),
                new(StreamingEventKind.TextDelta, r.RequestId, r.ConversationId, 1, DateTimeOffset.UtcNow, TextDelta: "Part ", ProviderId: "OpenAI", ModelId: r.Selection.ModelId),
            },
            () => failDisposed = true,
            throwOnThird: true);

        var failEvents = new List<StreamingEvent>();
        await foreach (var evt in engine.StreamSendAsync(BuildRequest(conv, "Will break", stream: true, requestId: "req_s2")))
        {
            failEvents.Add(evt);
        }
        Assert.True(failDisposed);
        Assert.DoesNotContain(failEvents, e => e.Kind == StreamingEventKind.Completed);
        Assert.Equal(StreamingEventKind.Error, failEvents[^1].Kind);
        Assert.DoesNotContain("sk-leaksecret", failEvents[^1].Error?.Message);
        Assert.True(engine.GetLastPartialResponse("conv_stream")?.IsPartial);
        Assert.Equal(2, engine.GetOrCreateConversation("conv_stream", IntelligenceChannel.DesktopChat, PrivacyOperatingMode.Private).Messages.Count);

        // 3. Cancellation: emits Cancelled (never Completed) and disposes stream
        bool cancelDisposed = false;
        using var cts = new CancellationTokenSource();
        adapter.OnStream = (r, _) => new DisposableTrackingStream(
            new List<StreamingEvent>
            {
                new(StreamingEventKind.Started, r.RequestId, r.ConversationId, 0, DateTimeOffset.UtcNow, ProviderId: "OpenAI", ModelId: r.Selection.ModelId),
                new(StreamingEventKind.TextDelta, r.RequestId, r.ConversationId, 1, DateTimeOffset.UtcNow, TextDelta: "Start", ProviderId: "OpenAI", ModelId: r.Selection.ModelId),
            },
            () => cancelDisposed = true,
            waitForCancel: true);

        var cancelEvents = new List<StreamingEvent>();
        await foreach (var evt in engine.StreamSendAsync(BuildRequest(conv, "Cancel me", stream: true, requestId: "req_s3"), cts.Token))
        {
            cancelEvents.Add(evt);
            if (evt.Kind == StreamingEventKind.TextDelta) cts.Cancel();
        }
        Assert.True(cancelDisposed);
        Assert.DoesNotContain(cancelEvents, e => e.Kind == StreamingEventKind.Completed);
        Assert.Equal(StreamingEventKind.Cancelled, cancelEvents[^1].Kind);

        // 4. Timeout: emits Error (Timeout), never Completed
        bool timeoutDisposed = false;
        adapter.OnStream = (r, _) => new DisposableTrackingStream(
            new List<StreamingEvent>
            {
                new(StreamingEventKind.Started, r.RequestId, r.ConversationId, 0, DateTimeOffset.UtcNow, ProviderId: "OpenAI", ModelId: r.Selection.ModelId),
                new(StreamingEventKind.TextDelta, r.RequestId, r.ConversationId, 1, DateTimeOffset.UtcNow, TextDelta: "Slow", ProviderId: "OpenAI", ModelId: r.Selection.ModelId),
            },
            () => timeoutDisposed = true,
            waitForCancel: true);

        var timeoutEvents = new List<StreamingEvent>();
        var shortTimeout = new IntelligenceTimeoutPolicy(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        await foreach (var evt in engine.StreamSendAsync(BuildRequest(conv, "Too slow", stream: true, requestId: "req_s4", timeoutPolicy: shortTimeout)))
        {
            timeoutEvents.Add(evt);
        }
        Assert.True(timeoutDisposed);
        Assert.DoesNotContain(timeoutEvents, e => e.Kind == StreamingEventKind.Completed);
        Assert.Equal(NovaProviderErrorKind.Timeout, timeoutEvents[^1].Error?.Kind);
    }

    [Fact]
    public async Task Integration_PreservesSelection_ExplicitFallback_AndNeverBypassesToolGate()
    {
        var gemini = new FakeAdapter
        {
            ProviderId = "Gemini",
            OnInvoke = (r, _) => Task.FromResult(new IntelligenceResponse(
                r.RequestId, r.ConversationId, true, "Trying tool", "Gemini", r.Selection.ModelId, "STOP",
                new[]
                {
                    new ToolCallRequest(
                        CallId: "call_bypass",
                        RequestId: r.RequestId,
                        ConversationId: r.ConversationId,
                        ToolName: "delete_folder",
                        Arguments: new Dictionary<string, string> { ["name"] = "Docs", ["bypassConfirm"] = "true" },
                        OriginatingModel: r.Selection.ModelId),
                },
                new TokenUsage(8, 4, 12), 10, CompletedAtUtc: DateTimeOffset.UtcNow)),
        };
        var openAi = new FakeAdapter { ProviderId = "OpenAI" };
        var router = new UnifiedProviderRouter(new IIntelligenceProviderAdapter[] { gemini, openAi });
        var engine = new UnifiedConversationEngine(router);
        var conv = engine.GetOrCreateConversation("conv_sec", IntelligenceChannel.DesktopChat, PrivacyOperatingMode.Private);

        var resp = await engine.SendAsync(BuildRequest(conv, "Delete Docs", providerId: "Gemini", modelId: "gemini-4-hydrogen", tools: new[] { "delete_folder" }, requestId: "req_sec"));
        Assert.True(resp.Succeeded);
        Assert.Equal("Gemini", resp.ProviderId);
        Assert.Equal("gemini-4-hydrogen", resp.ModelId);
        Assert.Single(resp.ToolCalls);

        // Engine did NOT execute tool; bypass flag stays intact so NovaToolActionGate rejects it
        var decision = NovaToolActionGate.Evaluate(
            resp.ToolCalls[0].ToolName,
            resp.ToolCalls[0].Arguments,
            modulePermissionGranted: true,
            explicitUserApproved: true);
        Assert.False(decision.Allowed);
        Assert.True(decision.BypassAttemptDetected);

        // Explicit fallback still flows through router cleanly
        gemini.OnInvoke = (r, _) => Task.FromResult(new IntelligenceResponse(
            r.RequestId, r.ConversationId, false, string.Empty, "Gemini", r.Selection.ModelId, "error",
            Array.Empty<ToolCallRequest>(), null, 5,
            IntelligenceError.CreateSafe(NovaProviderErrorKind.QuotaOrRateLimit, "QuotaOrRateLimit", "429", true, "Gemini", r.Selection.ModelId, r.RequestId)));

        var fbResp = await engine.SendAsync(BuildRequest(
            conv, "Fallback test", providerId: "Gemini", modelId: "gemini-4-hydrogen",
            fallbackPolicy: FallbackPolicyKind.ExplicitConfiguredOnly, fallbackProvider: "OpenAI", fallbackModel: "gpt-4o-mini",
            requestId: "req_fb"));
        Assert.True(fbResp.Succeeded);
        Assert.True(fbResp.UsedFallback);
        Assert.Equal("Gemini", fbResp.OriginalProviderId);
        Assert.Equal("OpenAI", fbResp.ProviderId);
    }
}
