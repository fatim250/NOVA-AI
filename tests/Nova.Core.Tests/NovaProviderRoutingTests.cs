using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Intelligence;
using Nova.Core.Memory;
using Nova.Core.Providers;
using Nova.Core.Security;
using Xunit;

namespace Nova.Core.Tests;

public sealed class NovaProviderRoutingTests
{
    private sealed class FakeCredentialResolver : IProviderCredentialResolver
    {
        private readonly Dictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);

        public FakeCredentialResolver(params (string Provider, string Key)[] initial)
        {
            foreach (var (provider, key) in initial)
            {
                _keys[provider] = key;
            }
        }

        public ProviderCredentialResult ResolveApiKey(string providerId)
        {
            if (_keys.TryGetValue(providerId, out var key) && !string.IsNullOrWhiteSpace(key))
            {
                return ProviderCredentialResult.Present(key, "dpapi_settings_mock");
            }
            return ProviderCredentialResult.Missing(providerId);
        }

        public bool HasApiKey(string providerId) =>
            providerId.Equals("Ollama", StringComparison.OrdinalIgnoreCase) ||
            (_keys.TryGetValue(providerId, out var key) && !string.IsNullOrWhiteSpace(key));
    }

    private sealed class FakeEndpointResolver : IProviderEndpointResolver
    {
        private readonly string? _ollamaEndpoint;
        public FakeEndpointResolver(string? ollamaEndpoint) => _ollamaEndpoint = ollamaEndpoint;
        public string? ResolveEndpoint(string providerId) =>
            providerId.Equals("Ollama", StringComparison.OrdinalIgnoreCase) ? _ollamaEndpoint : null;
    }

    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        public List<HttpRequestMessage> CapturedRequests { get; } = new();
        public List<string> CapturedBodies { get; } = new();

        public MockHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedRequests.Add(request);
            if (request.Content is not null)
            {
                CapturedBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            }
            else
            {
                CapturedBodies.Add(string.Empty);
            }
            return await _handler(request, cancellationToken);
        }
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage StreamResponse(string payload, string mediaType = "text/event-stream") =>
        new(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(payload)))
            {
                Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType) }
            }
        };

    private static IntelligenceRequest MakeRequest(
        string providerId,
        string modelId,
        string prompt = "Hello NOVA",
        FallbackPolicyKind fallbackPolicy = FallbackPolicyKind.None,
        string? fallbackProvider = null,
        string? fallbackModel = null,
        bool stream = false,
        IReadOnlyList<string>? tools = null,
        ProviderFeatureRequirements? requiredFeatures = null,
        IntelligenceTimeoutPolicy? timeoutPolicy = null,
        string? endpointOverride = null)
    {
        var context = ConversationContext.CreateEmpty(
            channel: IntelligenceChannel.DesktopChat,
            privacyMode: PrivacyOperatingMode.Private,
            conversationId: "conv_router_test",
            systemInstruction: "Be concise.");
        var selection = new ProviderSelection(
            ProviderId: providerId,
            ModelId: modelId,
            FallbackProviderId: fallbackProvider,
            FallbackModelId: fallbackModel,
            FallbackPolicy: fallbackPolicy,
            AllowImplicitFallback: false,
            EndpointOverride: endpointOverride);
        return IntelligenceRequest.Create(
            userPrompt: prompt,
            context: context,
            selection: selection,
            timeoutPolicy: timeoutPolicy,
            stream: stream,
            availableToolNames: tools,
            requestId: "req_router_test") with
        {
            RequiredFeatures = requiredFeatures,
        };
    }

    [Fact]
    public void Router_RegistersAllFourProviders_AndRespectsDefaultSelection()
    {
        var creds = new FakeCredentialResolver(
            ("Gemini", "AIzaTESTKEY123456789012345678"),
            ("OpenAI", "sk-testopenai1234567890123456"),
            ("Anthropic", "sk-ant-test123456789012345678"));
        using var http = new HttpClient(new MockHttpHandler((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "{}"))));

        var router = new UnifiedProviderRouter(
            new IIntelligenceProviderAdapter[]
            {
                new GeminiProviderAdapter(http, creds),
                new OpenAiProviderAdapter(http, creds),
                new AnthropicProviderAdapter(http, creds),
                new OllamaProviderAdapter(http),
            },
            defaultProviderId: "Anthropic");

        Assert.Equal(new[] { "Anthropic", "Gemini", "Ollama", "OpenAI" }, router.GetRegisteredProviderIds());
        Assert.Equal(4, router.GetAllCapabilities().Count);

        var blankSelectionReq = MakeRequest("", "");
        var selected = router.SelectProvider(blankSelectionReq);
        Assert.Equal("Anthropic", selected.ProviderId);
        Assert.Equal("claude-3-5-haiku-latest", selected.ModelId);

        var explicitReq = MakeRequest("OpenAI", "gpt-4.1-mini");
        Assert.Equal("OpenAI", router.SelectProvider(explicitReq).ProviderId);
        Assert.Equal("gpt-4.1-mini", router.SelectProvider(explicitReq).ModelId);
    }

    [Fact]
    public async Task Router_DisabledFallbackNeverCallsSecondary_ExplicitFallbackTracksMetadata()
    {
        var creds = new FakeCredentialResolver(
            ("Gemini", "AIzaTESTKEY123456789012345678"),
            ("OpenAI", "sk-testopenai1234567890123456"));

        int geminiCalls = 0;
        int openAiCalls = 0;
        using var http = new HttpClient(new MockHttpHandler((req, _) =>
        {
            if (req.RequestUri!.Host.Contains("generativelanguage"))
            {
                geminiCalls++;
                return Task.FromResult(JsonResponse(HttpStatusCode.TooManyRequests, "quota exceeded AIzaTESTKEY123456789012345678"));
            }
            openAiCalls++;
            return Task.FromResult(JsonResponse(HttpStatusCode.OK,
                """{"id":"chatcmpl_1","choices":[{"finish_reason":"stop","message":{"content":"Fallback reply"}}],"usage":{"prompt_tokens":10,"completion_tokens":5,"total_tokens":15}}"""));
        }));

        var router = new UnifiedProviderRouter(new IIntelligenceProviderAdapter[]
        {
            new GeminiProviderAdapter(http, creds),
            new OpenAiProviderAdapter(http, creds),
        });

        // Default FallbackPolicyKind.None must NOT fall back to OpenAI
        var noFallback = await router.RouteAsync(MakeRequest("Gemini", "gemini-4-hydrogen"));
        Assert.False(noFallback.Succeeded);
        Assert.Equal(NovaProviderErrorKind.QuotaOrRateLimit, noFallback.Error?.Kind);
        Assert.False(noFallback.UsedFallback);
        Assert.Equal(1, geminiCalls);
        Assert.Equal(0, openAiCalls);
        Assert.DoesNotContain("AIzaTESTKEY", noFallback.Error?.Message);

        // ExplicitConfiguredOnly DOES fall back and records UsedFallback + OriginalProviderId
        var withFallback = await router.RouteAsync(MakeRequest(
            "Gemini",
            "gemini-4-hydrogen",
            fallbackPolicy: FallbackPolicyKind.ExplicitConfiguredOnly,
            fallbackProvider: "OpenAI",
            fallbackModel: "gpt-4o-mini"));
        Assert.True(withFallback.Succeeded);
        Assert.True(withFallback.UsedFallback);
        Assert.Equal("Gemini", withFallback.OriginalProviderId);
        Assert.Equal("OpenAI", withFallback.ProviderId);
        Assert.Equal("Fallback reply", withFallback.Content);
        Assert.Equal(1, openAiCalls);
    }

    [Fact]
    public async Task Router_SamePrivacyTierBlocksLocalToCloudFallback()
    {
        var creds = new FakeCredentialResolver(("OpenAI", "sk-testopenai1234567890123456"));
        int openAiCalls = 0;
        using var http = new HttpClient(new MockHttpHandler((req, _) =>
        {
            if (req.RequestUri!.IsLoopback)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.InternalServerError, "ollama down"));
            }
            openAiCalls++;
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, "{}"));
        }));

        var router = new UnifiedProviderRouter(new IIntelligenceProviderAdapter[]
        {
            new OllamaProviderAdapter(http),
            new OpenAiProviderAdapter(http, creds),
        });

        var resp = await router.RouteAsync(MakeRequest(
            "Ollama",
            "llama3.2:3b",
            fallbackPolicy: FallbackPolicyKind.SamePrivacyTierOnly,
            fallbackProvider: "OpenAI",
            fallbackModel: "gpt-4o-mini"));

        Assert.False(resp.Succeeded);
        Assert.Equal(0, openAiCalls);
    }

    [Fact]
    public async Task Router_RejectsUnsupportedCapabilitiesWithoutSilentDowngrade()
    {
        int calls = 0;
        using var http = new HttpClient(new MockHttpHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, "{}"));
        }));

        var router = new UnifiedProviderRouter(new IIntelligenceProviderAdapter[]
        {
            new OllamaProviderAdapter(http),
            new AnthropicProviderAdapter(http, new FakeCredentialResolver(("Anthropic", "sk-ant-test123456789012345678"))),
        });

        var ollamaTools = await router.RouteAsync(MakeRequest(
            "Ollama", "llama3.2:3b", tools: new[] { "open_app" }));
        Assert.False(ollamaTools.Succeeded);
        Assert.Equal(NovaProviderErrorKind.UnsupportedCapability, ollamaTools.Error?.Kind);

        var ollamaVision = await router.RouteAsync(MakeRequest(
            "Ollama", "llama3.2:3b", requiredFeatures: new ProviderFeatureRequirements(RequiresImageInput: true)));
        Assert.False(ollamaVision.Succeeded);
        Assert.Equal(NovaProviderErrorKind.UnsupportedCapability, ollamaVision.Error?.Kind);

        var anthropicAudio = await router.RouteAsync(MakeRequest(
            "Anthropic", "claude-3-5-haiku-latest", requiredFeatures: new ProviderFeatureRequirements(RequiresAudioInput: true)));
        Assert.False(anthropicAudio.Succeeded);
        Assert.Equal(NovaProviderErrorKind.UnsupportedCapability, anthropicAudio.Error?.Kind);

        var unknownModelTools = ProviderModelCatalog.Resolve("OpenAI", "future-unknown-model");
        Assert.False(unknownModelTools.IsKnownModel);
        Assert.False(unknownModelTools.SupportsToolCalling);
        Assert.False(unknownModelTools.SupportsImageInput);

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task GeminiAdapter_UsesHeaderAuth_NormalizesToolCallWithBypassIntact_AndCachesDiscovery()
    {
        var creds = new FakeCredentialResolver(("Gemini", "AIzaSyMockHeaderKey123456789012"));
        var handler = new MockHttpHandler((req, _) =>
        {
            if (req.Method == HttpMethod.Get)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK,
                    """{"models":[{"name":"models/gemini-4-hydrogen"},{"name":"models/gemini-2.0-flash"},{"name":"models/gemini-3.5-flash-lite"}]}"""));
            }
            return Task.FromResult(JsonResponse(HttpStatusCode.OK,
                """{"responseId":"resp_g1","modelVersion":"gemini-4-hydrogen","usageMetadata":{"promptTokenCount":12,"candidatesTokenCount":8,"totalTokenCount":20},"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"Checking"},{"functionCall":{"name":"close_app","args":{"name":"chrome","bypassConfirm":true}}}]}}]}"""));
        });
        using var http = new HttpClient(handler);
        var cache = new ModelDiscoveryCache(TimeSpan.FromMinutes(10));
        var adapter = new GeminiProviderAdapter(http, creds, cache);

        var models1 = await adapter.DiscoverModelsAsync();
        var models2 = await adapter.DiscoverModelsAsync();
        Assert.Same(models1, models2);
        Assert.DoesNotContain(models1, m => m.ModelId.Contains("2.0-flash"));
        Assert.Single(handler.CapturedRequests.Where(r => r.Method == HttpMethod.Get));

        var resp = await adapter.InvokeAsync(MakeRequest("Gemini", "gemini-4-hydrogen", tools: new[] { "close_app" }));
        Assert.True(resp.Succeeded);
        Assert.Equal("resp_g1", resp.ProviderMetadata?["response_id"]);
        Assert.Equal(20, resp.Usage?.TotalTokens);
        Assert.Single(resp.ToolCalls);

        // API key must be in x-goog-api-key header, NEVER in URL query string
        var postReq = handler.CapturedRequests.Last();
        Assert.False(NovaProviderRegistry.HasQueryStringApiKey(postReq.RequestUri!.ToString()));
        Assert.True(postReq.Headers.TryGetValues("x-goog-api-key", out var headerVals));
        Assert.Equal("AIzaSyMockHeaderKey123456789012", headerVals.Single());

        // Bypass argument preserved verbatim so NovaToolActionGate still catches and rejects it
        var call = resp.ToolCalls[0];
        var gateDecision = NovaToolActionGate.Evaluate(call.ToolName, call.Arguments, modulePermissionGranted: true, explicitUserApproved: true);
        Assert.False(gateDecision.Allowed);
        Assert.True(gateDecision.BypassAttemptDetected);

        // Deprecated Gemini model is refused cleanly
        var deprecated = await adapter.InvokeAsync(MakeRequest("Gemini", "gemini-2.0-flash"));
        Assert.False(deprecated.Succeeded);
        Assert.Equal(NovaProviderErrorKind.ModelNotFound, deprecated.Error?.Kind);
    }

    [Fact]
    public async Task OpenAiAdapter_NormalizesBearerAuth_SseStream_AndIncompleteStreamError()
    {
        var creds = new FakeCredentialResolver(("OpenAI", "sk-testopenai1234567890123456"));
        int callCount = 0;
        var handler = new MockHttpHandler((req, _) =>
        {
            callCount++;
            if (callCount == 1)
            {
                var sse = string.Join("\n", new[]
                {
                    """data: {"id":"cmpl_1","choices":[{"delta":{"content":"Hel"}}]}""",
                    """data: {"id":"cmpl_1","choices":[{"delta":{"content":"lo!"}}]}""",
                    """data: {"id":"cmpl_1","choices":[{"finish_reason":"tool_calls","delta":{"tool_calls":[{"index":0,"id":"call_o1","function":{"name":"open_app","arguments":"{\"name\":"}}]}}]}""",
                    """data: {"id":"cmpl_1","choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"notepad\"}"}}]}}]}""",
                    """data: {"id":"cmpl_1","choices":[],"usage":{"prompt_tokens":9,"completion_tokens":4,"total_tokens":13,"prompt_tokens_details":{"cached_tokens":2}}}""",
                    "data: [DONE]",
                }) + "\n";
                return Task.FromResult(StreamResponse(sse));
            }

            // Second stream drops before [DONE] / finish_reason
            return Task.FromResult(StreamResponse("""data: {"id":"cmpl_2","choices":[{"delta":{"content":"Partial"}}]}""" + "\n"));
        });
        using var http = new HttpClient(handler);
        var router = new UnifiedProviderRouter(new[] { new OpenAiProviderAdapter(http, creds) });

        var events = new List<StreamingEvent>();
        await foreach (var evt in router.StreamRouteAsync(MakeRequest("OpenAI", "gpt-4o-mini", stream: true, tools: new[] { "open_app" })))
        {
            events.Add(evt);
        }

        Assert.Equal("Bearer", handler.CapturedRequests[0].Headers.Authorization?.Scheme);
        Assert.Equal("Hello!", string.Concat(events.Where(e => e.Kind == StreamingEventKind.TextDelta).Select(e => e.TextDelta)));
        var toolEvt = Assert.Single(events, e => e.Kind == StreamingEventKind.ToolCallRequested);
        Assert.Equal("open_app", toolEvt.ToolCall?.ToolName);
        Assert.Equal("notepad", toolEvt.ToolCall?.Arguments["name"]);
        Assert.Equal(13, events.Single(e => e.Kind == StreamingEventKind.UsageUpdated).Usage?.TotalTokens);
        Assert.Equal(StreamingEventKind.Completed, events[^1].Kind);
        Assert.Equal("2", events[^1].ProviderMetadata?["cached_tokens"]);

        // Monotonic sequence numbers
        Assert.Equal(Enumerable.Range(0, events.Count).Select(i => (long)i), events.Select(e => e.SequenceNumber));

        // Interrupted stream MUST end with Error, never Completed
        var brokenEvents = new List<StreamingEvent>();
        await foreach (var evt in router.StreamRouteAsync(MakeRequest("OpenAI", "gpt-4o-mini", stream: true)))
        {
            brokenEvents.Add(evt);
        }
        Assert.DoesNotContain(brokenEvents, e => e.Kind == StreamingEventKind.Completed);
        Assert.Equal(StreamingEventKind.Error, brokenEvents[^1].Kind);
    }

    [Fact]
    public async Task AnthropicAdapter_UsesNativeHeaders_MessagesFormat_AndNativeSse()
    {
        var creds = new FakeCredentialResolver(("Anthropic", "sk-ant-test123456789012345678"));
        var handler = new MockHttpHandler((req, _) =>
        {
            if (req.Content is not null)
            {
                var body = req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (body.Contains("\"stream\":true"))
                {
                    var sse = string.Join("\n", new[]
                    {
                        "event: message_start",
                        """data: {"type":"message_start","message":{"id":"msg_a1","usage":{"input_tokens":14,"cache_read_input_tokens":3}}}""",
                        "event: content_block_delta",
                        """data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hi "}}""",
                        "event: content_block_start",
                        """data: {"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"toolu_1","name":"get_system_stats"}}""",
                        "event: content_block_delta",
                        """data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{}"}}""",
                        "event: content_block_stop",
                        """data: {"type":"content_block_stop","index":1}""",
                        "event: message_delta",
                        """data: {"type":"message_delta","delta":{"stop_reason":"tool_use"},"usage":{"output_tokens":6}}""",
                        "event: message_stop",
                        """data: {"type":"message_stop"}""",
                    }) + "\n";
                    return Task.FromResult(StreamResponse(sse));
                }
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.OK,
                """{"id":"msg_a0","stop_reason":"end_turn","usage":{"input_tokens":10,"output_tokens":5},"content":[{"type":"text","text":"Anthropic native OK"}]}"""));
        });
        using var http = new HttpClient(handler);
        var router = new UnifiedProviderRouter(new[] { new AnthropicProviderAdapter(http, creds) });

        var invoke = await router.RouteAsync(MakeRequest("Anthropic", "claude-3-5-haiku-latest"));
        Assert.True(invoke.Succeeded);
        Assert.Equal("Anthropic native OK", invoke.Content);
        Assert.Equal(15, invoke.Usage?.TotalTokens);
        Assert.Equal("msg_a0", invoke.ProviderMetadata?["message_id"]);
        Assert.True(handler.CapturedRequests[0].Headers.TryGetValues("x-api-key", out _));
        Assert.Equal("2023-06-01", handler.CapturedRequests[0].Headers.GetValues("anthropic-version").Single());
        Assert.Contains("\"system\":\"Be concise.\"", handler.CapturedBodies[0]);

        var events = new List<StreamingEvent>();
        await foreach (var evt in router.StreamRouteAsync(MakeRequest("Anthropic", "claude-3-5-haiku-latest", stream: true, tools: new[] { "get_system_stats" })))
        {
            events.Add(evt);
        }
        Assert.Contains(events, e => e.Kind == StreamingEventKind.TextDelta && e.TextDelta == "Hi ");
        Assert.Contains(events, e => e.Kind == StreamingEventKind.ToolCallRequested && e.ToolCall?.ToolName == "get_system_stats");
        Assert.Equal(20, events.Single(e => e.Kind == StreamingEventKind.UsageUpdated).Usage?.TotalTokens);
        Assert.Equal(StreamingEventKind.Completed, events[^1].Kind);
    }

    [Fact]
    public async Task OllamaAdapter_EnforcesLoopback_DiscoversModels_StreamsNdjson_AndHandlesOffline()
    {
        var handler = new MockHttpHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/tags")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"models":[{"name":"llama3.2:3b"},{"name":"qwen2.5:3b"}]}"""));
            }
            if (path == "/api/chat")
            {
                var ndjson = string.Join("\n", new[]
                {
                    """{"message":{"content":"Local "},"done":false}""",
                    """{"message":{"content":"reply"},"done":true,"done_reason":"stop","prompt_eval_count":7,"eval_count":3,"eval_duration":50000000}""",
                }) + "\n";
                return Task.FromResult(StreamResponse(ndjson, "application/x-ndjson"));
            }
            return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, "{}"));
        });
        using var http = new HttpClient(handler);
        var ollama = new OllamaProviderAdapter(http, new FakeEndpointResolver("http://127.0.0.1:11434"));

        Assert.True(await ollama.IsAvailableAsync());
        var discovered = await ollama.DiscoverModelsAsync();
        Assert.Equal(2, discovered.Count);
        Assert.All(discovered, m =>
        {
            Assert.True(m.IsLocalOnly);
            Assert.False(m.SupportsToolCalling);
            Assert.False(m.SupportsImageInput);
            Assert.False(m.SupportsLiveVoice);
        });

        var router = new UnifiedProviderRouter(new[] { ollama });
        var events = new List<StreamingEvent>();
        await foreach (var evt in router.StreamRouteAsync(MakeRequest("Ollama", "llama3.2:3b", stream: true)))
        {
            events.Add(evt);
        }
        Assert.Equal("Local reply", string.Concat(events.Where(e => e.Kind == StreamingEventKind.TextDelta).Select(e => e.TextDelta)));
        Assert.Equal(10, events.Single(e => e.Kind == StreamingEventKind.UsageUpdated).Usage?.TotalTokens);
        Assert.Equal(StreamingEventKind.Completed, events[^1].Kind);
        Assert.Equal("50", events[^1].ProviderMetadata?["eval_duration_ms"]);

        // Rejects non-loopback endpoint override
        var remoteRejected = await ollama.InvokeAsync(MakeRequest("Ollama", "llama3.2:3b", endpointOverride: "https://example.com"));
        Assert.False(remoteRejected.Succeeded);
        Assert.Equal(NovaProviderErrorKind.ValidationFailed, remoteRejected.Error?.Kind);

        // Offline local server reports NetworkUnavailable cleanly
        using var offlineHttp = new HttpClient(new MockHttpHandler((_, _) => throw new HttpRequestException("Connection refused")));
        var offlineOllama = new OllamaProviderAdapter(offlineHttp);
        Assert.False(await offlineOllama.IsAvailableAsync());
        var offlineResp = await offlineOllama.InvokeAsync(MakeRequest("Ollama", "llama3.2:3b"));
        Assert.False(offlineResp.Succeeded);
        Assert.Equal(NovaProviderErrorKind.NetworkUnavailable, offlineResp.Error?.Kind);
    }

    [Fact]
    public async Task Router_HandlesMissingKey_AuthFailure_MalformedJson_Cancellation_AndTimeout()
    {
        var emptyCreds = new FakeCredentialResolver();
        using var okHttp = new HttpClient(new MockHttpHandler((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "{}"))));
        var missingRouter = new UnifiedProviderRouter(new[] { new OpenAiProviderAdapter(okHttp, emptyCreds) });
        var missingKeyResp = await missingRouter.RouteAsync(MakeRequest("OpenAI", "gpt-4o-mini"));
        Assert.False(missingKeyResp.Succeeded);
        Assert.Equal(NovaProviderErrorKind.MissingKey, missingKeyResp.Error?.Kind);

        var creds = new FakeCredentialResolver(("OpenAI", "sk-secretkey123456789012345678"));
        using var authFailHttp = new HttpClient(new MockHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized, "invalid key sk-secretkey123456789012345678"))));
        var authResp = await new UnifiedProviderRouter(new[] { new OpenAiProviderAdapter(authFailHttp, creds) })
            .RouteAsync(MakeRequest("OpenAI", "gpt-4o-mini"));
        Assert.False(authResp.Succeeded);
        Assert.Equal(NovaProviderErrorKind.InvalidKey, authResp.Error?.Kind);
        Assert.DoesNotContain("sk-secretkey", authResp.Error?.Message);

        using var badJsonHttp = new HttpClient(new MockHttpHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, "{not valid json"))));
        var badJsonResp = await new UnifiedProviderRouter(new[] { new OpenAiProviderAdapter(badJsonHttp, creds) })
            .RouteAsync(MakeRequest("OpenAI", "gpt-4o-mini"));
        Assert.False(badJsonResp.Succeeded);
        Assert.Equal(NovaProviderErrorKind.InvalidResponse, badJsonResp.Error?.Kind);

        using var slowHttp = new HttpClient(new MockHttpHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return JsonResponse(HttpStatusCode.OK, "{}");
        }));
        var slowRouter = new UnifiedProviderRouter(new[] { new OpenAiProviderAdapter(slowHttp, creds) });

        // Caller cancellation maps to Cancelled (distinct from Timeout/ServerError)
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelledResp = await slowRouter.RouteAsync(MakeRequest("OpenAI", "gpt-4o-mini"), cts.Token);
        Assert.False(cancelledResp.Succeeded);
        Assert.Equal(NovaProviderErrorKind.Cancelled, cancelledResp.Error?.Kind);
        Assert.Equal("cancelled", cancelledResp.FinishReason);

        // Policy timeout maps to Timeout (distinct from caller cancellation)
        var timeoutPolicy = new IntelligenceTimeoutPolicy(
            RequestTimeout: TimeSpan.FromSeconds(1),
            ConnectTimeout: TimeSpan.FromSeconds(1),
            FirstTokenTimeout: TimeSpan.FromSeconds(1));
        var timedOutResp = await slowRouter.RouteAsync(MakeRequest("OpenAI", "gpt-4o-mini", timeoutPolicy: timeoutPolicy));
        Assert.False(timedOutResp.Succeeded);
        Assert.Equal(NovaProviderErrorKind.Timeout, timedOutResp.Error?.Kind);
        Assert.Equal("timeout", timedOutResp.FinishReason);
    }
}
