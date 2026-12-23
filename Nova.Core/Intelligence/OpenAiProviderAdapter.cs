using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Providers;

namespace Nova.Core.Intelligence;

/// <summary>
/// OpenAI Chat Completions REST/SSE adapter implementing <see cref="IModelAwareProviderAdapter"/> and <see cref="IModelDiscoveryProvider"/>.
/// Uses <c>Authorization: Bearer</c> header auth, respects model-aware capabilities, caches model discovery,
/// normalizes tool calls without executing them, and handles SSE streaming/cancellation safely.
/// </summary>
public sealed class OpenAiProviderAdapter : IModelAwareProviderAdapter, IModelDiscoveryProvider
{
    public const string DefaultBaseUrl = "https://api.openai.com/v1";

    private readonly HttpClient _http;
    private readonly IProviderCredentialResolver _credentials;
    private readonly ModelDiscoveryCache _modelCache;
    private readonly string _baseUrl;

    public string ProviderId => "OpenAI";

    public OpenAiProviderAdapter(
        HttpClient httpClient,
        IProviderCredentialResolver credentials,
        ModelDiscoveryCache? modelCache = null,
        string? baseUrlOverride = null)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _modelCache = modelCache ?? new ModelDiscoveryCache();
        var candidate = string.IsNullOrWhiteSpace(baseUrlOverride) ? DefaultBaseUrl : baseUrlOverride.Trim().TrimEnd('/');
        if (!NovaProviderRegistry.IsAllowedEndpointUrl(candidate, allowLoopbackHttp: true))
        {
            throw new ArgumentException("OpenAI base URL must use HTTPS (or loopback HTTP for tests) without query-string secrets.", nameof(baseUrlOverride));
        }
        _baseUrl = candidate;
    }

    public ProviderCapabilities GetCapabilities() =>
        NovaProviderCapabilitiesCatalog.ForProvider(ProviderId)
        ?? new ProviderCapabilities("OpenAI", "OpenAI", true, true, true, false, false, true, false, 24000, "OpenAI Chat Completions adapter.");

    public ModelCapabilities GetModelCapabilities(string? modelId) =>
        ProviderModelCatalog.Resolve(ProviderId, modelId);

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_credentials.HasApiKey(ProviderId));

    public void InvalidateModelCache() => _modelCache.Invalidate(ProviderId);

    public async Task<IReadOnlyList<ModelCapabilities>> DiscoverModelsAsync(CancellationToken cancellationToken = default)
    {
        if (_modelCache.TryGet(ProviderId, out var cached))
        {
            return cached;
        }

        var defaults = ProviderModelCatalog.GetDefaultModels(ProviderId);
        var cred = _credentials.ResolveApiKey(ProviderId);
        if (!cred.Found)
        {
            return defaults;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/models");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cred.ApiKey);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return defaults;

            var (ok, body, _) = await ProviderAdapterHelpers.ReadBoundedStringAsync(resp.Content, cancellationToken).ConfigureAwait(false);
            if (!ok) return defaults;

            using var doc = JsonDocument.Parse(body);
            var discovered = new List<ModelCapabilities>(defaults);
            var seen = new HashSet<string>(discovered.Select(d => d.ModelId), StringComparer.OrdinalIgnoreCase);

            if (doc.RootElement.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in dataEl.EnumerateArray())
                {
                    if (!item.TryGetProperty("id", out var idEl)) continue;
                    var id = (idEl.GetString() ?? string.Empty).Trim();
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    var lower = id.ToLowerInvariant();
                    if (!(lower.StartsWith("gpt-4o", StringComparison.Ordinal) ||
                          lower.StartsWith("gpt-4.1", StringComparison.Ordinal) ||
                          lower.StartsWith("o3", StringComparison.Ordinal) ||
                          lower.StartsWith("o4", StringComparison.Ordinal)))
                    {
                        continue;
                    }
                    if (!seen.Add(id)) continue;
                    discovered.Add(ProviderModelCatalog.Resolve(ProviderId, id));
                    if (discovered.Count >= 24) break;
                }
            }

            _modelCache.Set(ProviderId, discovered);
            return discovered;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return defaults;
        }
    }

    public async Task<IntelligenceResponse> InvokeAsync(IntelligenceRequest request, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var model = string.IsNullOrWhiteSpace(request.Selection.ModelId) ? "gpt-4o-mini" : request.Selection.ModelId.Trim();

        var cred = _credentials.ResolveApiKey(ProviderId);
        if (!cred.Found)
        {
            return ProviderAdapterHelpers.MissingKeyResponse(
                request,
                ProviderId,
                model,
                cred.ErrorMessage ?? "OpenAI API key is not configured.");
        }

        var endpointBase = ResolveEndpointBase(request.Selection.EndpointOverride);
        if (endpointBase is null)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "InvalidEndpoint",
                    "OpenAI endpoint rejected by HTTPS/query-string security policy.",
                    false, ProviderId, model, request.RequestId),
                sw.ElapsedMilliseconds);
        }

        var payload = BuildPayload(request, model, stream: false);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{endpointBase}/chat/completions");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cred.ApiKey);
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var (ok, body, limitErr) = await ProviderAdapterHelpers.ReadBoundedStringAsync(resp.Content, cancellationToken).ConfigureAwait(false);
            if (!ok)
            {
                return ProviderAdapterHelpers.ErrorResponse(
                    request,
                    ProviderId,
                    model,
                    ProviderAdapterHelpers.MalformedResponseError(ProviderId, model, request.RequestId, limitErr ?? "response too large"),
                    sw.ElapsedMilliseconds);
            }

            if (!resp.IsSuccessStatusCode)
            {
                return ProviderAdapterHelpers.ErrorResponse(
                    request,
                    ProviderId,
                    model,
                    IntelligenceError.FromProviderHttp(ProviderId, resp.StatusCode, body, model, request.RequestId),
                    sw.ElapsedMilliseconds);
            }

            return ParseResponse(request, model, body, sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.NetworkUnavailable,
                    "NetworkUnavailable",
                    $"OpenAI could not be reached: {ex.Message}",
                    true, ProviderId, model, request.RequestId),
                sw.ElapsedMilliseconds);
        }
        catch (JsonException ex)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                ProviderAdapterHelpers.MalformedResponseError(ProviderId, model, request.RequestId, ex.Message),
                sw.ElapsedMilliseconds);
        }
    }

    public async IAsyncEnumerable<StreamingEvent> StreamAsync(
        IntelligenceRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var model = string.IsNullOrWhiteSpace(request.Selection.ModelId) ? "gpt-4o-mini" : request.Selection.ModelId.Trim();
        long seq = 0;

        var cred = _credentials.ResolveApiKey(ProviderId);
        if (!cred.Found)
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.MissingKey,
                    "MissingKey",
                    cred.ErrorMessage ?? "OpenAI API key is not configured.",
                    false, ProviderId, model, request.RequestId),
                ProviderId: ProviderId,
                ModelId: model);
            yield break;
        }

        var endpointBase = ResolveEndpointBase(request.Selection.EndpointOverride);
        if (endpointBase is null)
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "InvalidEndpoint",
                    "OpenAI endpoint rejected by HTTPS/query-string security policy.",
                    false, ProviderId, model, request.RequestId),
                ProviderId: ProviderId,
                ModelId: model);
            yield break;
        }

        var payload = BuildPayload(request, model, stream: true);
        var (resp, sendError) = await SendStreamRequestAsync($"{endpointBase}/chat/completions", cred.ApiKey, payload, request, model, cancellationToken)
            .ConfigureAwait(false);

        if (sendError is not null || resp is null)
        {
            yield return new StreamingEvent(
                sendError?.Kind == NovaProviderErrorKind.Cancelled ? StreamingEventKind.Cancelled : StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: sendError,
                ProviderId: ProviderId,
                ModelId: model);
            yield break;
        }

        using (resp)
        {
            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            yield return new StreamingEvent(
                StreamingEventKind.Started,
                request.RequestId,
                request.ConversationId,
                seq++,
                DateTimeOffset.UtcNow,
                ProviderId: ProviderId,
                ModelId: model);

            bool completed = false;
            TokenUsage? lastUsage = null;
            var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var toolBuilders = new SortedDictionary<int, (string Id, string Name, StringBuilder Args)>();

            while (true)
            {
                var (line, readError, cancelled) = await ReadLineSafeAsync(reader, request, model, cancellationToken).ConfigureAwait(false);
                if (cancelled)
                {
                    yield return new StreamingEvent(
                        StreamingEventKind.Cancelled,
                        request.RequestId,
                        request.ConversationId,
                        seq++,
                        DateTimeOffset.UtcNow,
                        Error: readError,
                        ProviderId: ProviderId,
                        ModelId: model);
                    yield break;
                }
                if (readError is not null)
                {
                    yield return new StreamingEvent(
                        StreamingEventKind.Error,
                        request.RequestId,
                        request.ConversationId,
                        seq++,
                        DateTimeOffset.UtcNow,
                        Error: readError,
                        ProviderId: ProviderId,
                        ModelId: model);
                    yield break;
                }

                if (line is null) break;
                if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;

                var data = line[5..].Trim();
                if (string.IsNullOrEmpty(data)) continue;
                if (data == "[DONE]")
                {
                    completed = true;
                    break;
                }

                var chunkEvents = ParseSseChunk(request, model, data, toolBuilders, ref lastUsage, metadata, ref completed);
                foreach (var evt in chunkEvents)
                {
                    yield return evt with { SequenceNumber = seq++ };
                }
            }

            if (completed)
            {
                foreach (var entry in toolBuilders.Values)
                {
                    if (string.IsNullOrWhiteSpace(entry.Name)) continue;
                    var call = new ToolCallRequest(
                        CallId: string.IsNullOrWhiteSpace(entry.Id) ? ConversationContext.GenerateId("call") : entry.Id,
                        RequestId: request.RequestId,
                        ConversationId: request.ConversationId,
                        ToolName: entry.Name.Trim(),
                        Arguments: ProviderAdapterHelpers.ExtractToolArgumentsFromJson(entry.Args.ToString()),
                        OriginatingModel: model,
                        Channel: request.Context.Channel);
                    yield return new StreamingEvent(
                        StreamingEventKind.ToolCallRequested,
                        request.RequestId,
                        request.ConversationId,
                        seq++,
                        DateTimeOffset.UtcNow,
                        ToolCall: call,
                        ProviderId: ProviderId,
                        ModelId: model);
                }

                if (lastUsage is not null)
                {
                    yield return new StreamingEvent(
                        StreamingEventKind.UsageUpdated,
                        request.RequestId,
                        request.ConversationId,
                        seq++,
                        DateTimeOffset.UtcNow,
                        Usage: lastUsage,
                        ProviderId: ProviderId,
                        ModelId: model);
                }

                yield return new StreamingEvent(
                    StreamingEventKind.Completed,
                    request.RequestId,
                    request.ConversationId,
                    seq++,
                    DateTimeOffset.UtcNow,
                    ProviderId: ProviderId,
                    ModelId: model,
                    ProviderMetadata: metadata.Count > 0 ? metadata : null);
            }
            else
            {
                yield return new StreamingEvent(
                    StreamingEventKind.Error,
                    request.RequestId,
                    request.ConversationId,
                    seq++,
                    DateTimeOffset.UtcNow,
                    Error: IntelligenceError.CreateSafe(
                        NovaProviderErrorKind.InvalidResponse,
                        "IncompleteStream",
                        "OpenAI stream ended without a terminal completion marker.",
                        true, ProviderId, model, request.RequestId),
                    ProviderId: ProviderId,
                    ModelId: model);
            }
        }
    }

    private async Task<(HttpResponseMessage? Response, IntelligenceError? Error)> SendStreamRequestAsync(
        string url,
        string apiKey,
        Dictionary<string, object> payload,
        IntelligenceRequest request,
        string model,
        CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var (_, errBody, _) = await ProviderAdapterHelpers.ReadBoundedStringAsync(resp.Content, ct).ConfigureAwait(false);
                var status = resp.StatusCode;
                resp.Dispose();
                return (null, IntelligenceError.FromProviderHttp(ProviderId, status, errBody, model, request.RequestId));
            }
            return (resp, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.Cancelled, "Cancelled", "OpenAI stream cancelled.", false, ProviderId, model, request.RequestId));
        }
        catch (HttpRequestException ex)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.NetworkUnavailable, "NetworkUnavailable", $"OpenAI could not be reached: {ex.Message}", true, ProviderId, model, request.RequestId));
        }
    }

    private async Task<(string? Line, IntelligenceError? Error, bool Cancelled)> ReadLineSafeAsync(
        StreamReader reader,
        IntelligenceRequest request,
        string model,
        CancellationToken ct)
    {
        try
        {
            return (await reader.ReadLineAsync(ct).ConfigureAwait(false), null, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.Cancelled, "Cancelled", "OpenAI stream cancelled.", false, ProviderId, model, request.RequestId), true);
        }
        catch (Exception ex)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.NetworkUnavailable, "StreamReadError", $"OpenAI stream interrupted: {ex.Message}", true, ProviderId, model, request.RequestId), false);
        }
    }

    private List<StreamingEvent> ParseSseChunk(
        IntelligenceRequest request,
        string model,
        string data,
        SortedDictionary<int, (string Id, string Name, StringBuilder Args)> toolBuilders,
        ref TokenUsage? lastUsage,
        Dictionary<string, string> metadata,
        ref bool completed)
    {
        var events = new List<StreamingEvent>();
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            CollectMetadata(root, metadata);

            if (root.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object)
            {
                lastUsage = ParseUsage(usageEl, metadata);
            }

            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            {
                return events;
            }

            var choice = choices[0];
            if (choice.TryGetProperty("finish_reason", out var frEl) &&
                frEl.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(frEl.GetString()))
            {
                completed = true;
            }

            if (choice.TryGetProperty("delta", out var deltaEl) && deltaEl.ValueKind == JsonValueKind.Object)
            {
                if (deltaEl.TryGetProperty("content", out var cEl) && cEl.ValueKind == JsonValueKind.String)
                {
                    var text = cEl.GetString();
                    if (!string.IsNullOrEmpty(text))
                    {
                        events.Add(new StreamingEvent(
                            StreamingEventKind.TextDelta,
                            request.RequestId,
                            request.ConversationId,
                            0,
                            DateTimeOffset.UtcNow,
                            TextDelta: text,
                            ProviderId: ProviderId,
                            ModelId: model));
                    }
                }

                if (deltaEl.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var tc in tcs.EnumerateArray())
                    {
                        int idx = tc.TryGetProperty("index", out var iEl) && iEl.TryGetInt32(out var i) ? i : 0;
                        if (!toolBuilders.TryGetValue(idx, out var builder))
                        {
                            builder = (string.Empty, string.Empty, new StringBuilder());
                        }
                        if (tc.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString()))
                        {
                            builder.Id = idEl.GetString()!;
                        }
                        if (tc.TryGetProperty("function", out var fnEl) && fnEl.ValueKind == JsonValueKind.Object)
                        {
                            if (fnEl.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(nEl.GetString()))
                            {
                                builder.Name += nEl.GetString();
                            }
                            if (fnEl.TryGetProperty("arguments", out var aEl) && aEl.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(aEl.GetString()))
                            {
                                builder.Args.Append(aEl.GetString());
                            }
                        }
                        toolBuilders[idx] = builder;
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            events.Add(new StreamingEvent(
                StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                0,
                DateTimeOffset.UtcNow,
                Error: ProviderAdapterHelpers.MalformedResponseError(ProviderId, model, request.RequestId, ex.Message),
                ProviderId: ProviderId,
                ModelId: model));
        }

        return events;
    }

    private IntelligenceResponse ParseResponse(
        IntelligenceRequest request,
        string model,
        string body,
        long latencyMs)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CollectMetadata(root, metadata);

        TokenUsage? usage = root.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object
            ? ParseUsage(usageEl, metadata)
            : null;

        if (!root.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                ProviderAdapterHelpers.MalformedResponseError(ProviderId, model, request.RequestId, "No choices array returned."),
                latencyMs);
        }

        var first = choices[0];
        var finishReason = first.TryGetProperty("finish_reason", out var frEl) && frEl.ValueKind == JsonValueKind.String
            ? frEl.GetString() ?? "stop"
            : "stop";

        if (!first.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                ProviderAdapterHelpers.MalformedResponseError(ProviderId, model, request.RequestId, "Missing choice message object."),
                latencyMs);
        }

        var content = msg.TryGetProperty("content", out var cEl) && cEl.ValueKind == JsonValueKind.String
            ? cEl.GetString()?.Trim() ?? string.Empty
            : string.Empty;

        var toolCalls = new List<ToolCallRequest>();
        if (msg.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
        {
            foreach (var tc in tcs.EnumerateArray())
            {
                if (!tc.TryGetProperty("function", out var fnEl) || fnEl.ValueKind != JsonValueKind.Object) continue;
                var fnName = fnEl.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(fnName)) continue;
                var callId = tc.TryGetProperty("id", out var idEl) && !string.IsNullOrWhiteSpace(idEl.GetString())
                    ? idEl.GetString()!
                    : ConversationContext.GenerateId("call");
                var rawArgs = fnEl.TryGetProperty("arguments", out var aEl) ? aEl.GetString() : "{}";
                toolCalls.Add(new ToolCallRequest(
                    CallId: callId,
                    RequestId: request.RequestId,
                    ConversationId: request.ConversationId,
                    ToolName: fnName.Trim(),
                    Arguments: ProviderAdapterHelpers.ExtractToolArgumentsFromJson(rawArgs),
                    OriginatingModel: model,
                    Channel: request.Context.Channel));
            }
        }

        return new IntelligenceResponse(
            RequestId: request.RequestId,
            ConversationId: request.ConversationId,
            Succeeded: true,
            Content: content,
            ProviderId: ProviderId,
            ModelId: model,
            FinishReason: finishReason,
            ToolCalls: toolCalls,
            Usage: usage,
            LatencyMs: latencyMs,
            Error: null,
            UsedFallback: false,
            OriginalProviderId: null,
            IsPartial: false,
            CompletedAtUtc: DateTimeOffset.UtcNow,
            ProviderMetadata: metadata.Count > 0 ? metadata : null);
    }

    private static TokenUsage ParseUsage(JsonElement usageEl, Dictionary<string, string> metadata)
    {
        int? input = usageEl.TryGetProperty("prompt_tokens", out var pEl) && pEl.TryGetInt32(out var p) ? p : null;
        int? output = usageEl.TryGetProperty("completion_tokens", out var cEl) && cEl.TryGetInt32(out var c) ? c : null;
        int? total = usageEl.TryGetProperty("total_tokens", out var tEl) && tEl.TryGetInt32(out var t) ? t : null;
        if (usageEl.TryGetProperty("prompt_tokens_details", out var details) &&
            details.ValueKind == JsonValueKind.Object &&
            details.TryGetProperty("cached_tokens", out var cachedEl) &&
            cachedEl.TryGetInt32(out var cached))
        {
            metadata["cached_tokens"] = cached.ToString();
        }
        return new TokenUsage(input, output, total, IsEstimated: false);
    }

    private static void CollectMetadata(JsonElement root, Dictionary<string, string> metadata)
    {
        if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString()))
        {
            metadata["response_id"] = idEl.GetString()!;
        }
        if (root.TryGetProperty("system_fingerprint", out var fpEl) && fpEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(fpEl.GetString()))
        {
            metadata["system_fingerprint"] = fpEl.GetString()!;
        }
    }

    private Dictionary<string, object> BuildPayload(IntelligenceRequest request, string model, bool stream)
    {
        var view = request.Context.BuildBoundedView(request.CreatedAtUtc ?? DateTimeOffset.UtcNow);
        var messages = new List<object>();

        var systemText = ProviderAdapterHelpers.BuildCombinedSystemInstruction(view);
        if (!string.IsNullOrWhiteSpace(systemText))
        {
            messages.Add(new { role = "system", content = systemText });
        }

        foreach (var (role, content) in ProviderAdapterHelpers.BuildOrderedTurns(view, request.UserPrompt))
        {
            messages.Add(new { role = role == ConversationRole.User ? "user" : "assistant", content });
        }

        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            ["messages"] = messages,
            ["stream"] = stream,
        };

        if (stream)
        {
            payload["stream_options"] = new { include_usage = true };
        }

        if (request.AvailableToolNames is { Count: > 0 })
        {
            payload["tools"] = request.AvailableToolNames
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(name => new
                {
                    type = "function",
                    function = new
                    {
                        name = name.Trim(),
                        description = $"Invoke host-gated tool '{name.Trim()}'.",
                        parameters = new { type = "object", properties = new { } },
                    },
                })
                .ToArray();
            payload["tool_choice"] = "auto";
        }

        return payload;
    }

    private string? ResolveEndpointBase(string? overrideUrl)
    {
        if (string.IsNullOrWhiteSpace(overrideUrl)) return _baseUrl;
        if (!NovaProviderRegistry.IsAllowedEndpointUrl(overrideUrl, allowLoopbackHttp: true)) return null;
        return overrideUrl.Trim().TrimEnd('/');
    }
}
