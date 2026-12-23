using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Providers;
using Nova.Core.Security;

namespace Nova.Core.Intelligence;

/// <summary>
/// Google Gemini REST/SSE adapter implementing <see cref="IModelAwareProviderAdapter"/> and <see cref="IModelDiscoveryProvider"/>.
/// Uses <c>x-goog-api-key</c> header authentication (never URL query strings), rejects deprecated models,
/// caches model discovery, and never executes tools directly.
/// Gemini Live Voice (BidiGenerateContent WebSocket) remains a separate transport in WindowsNotchPro/Services/GeminiLiveVoiceService.cs.
/// </summary>
public sealed class GeminiProviderAdapter : IModelAwareProviderAdapter, IModelDiscoveryProvider
{
    public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com";

    private readonly HttpClient _http;
    private readonly IProviderCredentialResolver _credentials;
    private readonly ModelDiscoveryCache _modelCache;
    private readonly string _baseUrl;

    public string ProviderId => "Gemini";

    public GeminiProviderAdapter(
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
            throw new ArgumentException("Gemini base URL must use HTTPS (or loopback HTTP for tests) without query-string secrets.", nameof(baseUrlOverride));
        }
        _baseUrl = candidate;
    }

    public ProviderCapabilities GetCapabilities() =>
        NovaProviderCapabilitiesCatalog.ForProvider(ProviderId)
        ?? new ProviderCapabilities("Gemini", "Google Gemini", true, true, true, true, true, true, false, 32000, "Gemini REST adapter.");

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
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/v1beta/models?pageSize=50");
            req.Headers.TryAddWithoutValidation("x-goog-api-key", cred.ApiKey);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return defaults;
            }

            var (ok, body, _) = await ProviderAdapterHelpers.ReadBoundedStringAsync(resp.Content, cancellationToken).ConfigureAwait(false);
            if (!ok) return defaults;

            using var doc = JsonDocument.Parse(body);
            var discovered = new List<ModelCapabilities>(defaults);
            var seen = new HashSet<string>(discovered.Select(d => d.ModelId), StringComparer.OrdinalIgnoreCase);

            if (doc.RootElement.TryGetProperty("models", out var modelsEl) && modelsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in modelsEl.EnumerateArray())
                {
                    if (!item.TryGetProperty("name", out var nameEl)) continue;
                    var rawName = (nameEl.GetString() ?? string.Empty).Trim();
                    if (rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
                    {
                        rawName = rawName[7..];
                    }
                    if (string.IsNullOrWhiteSpace(rawName) || !rawName.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase)) continue;
                    if (NovaProviderRegistry.IsDeprecatedGeminiModel(rawName)) continue;

                    var lower = rawName.ToLowerInvariant();
                    if (lower.Contains("embedding", StringComparison.Ordinal) ||
                        lower.Contains("tts", StringComparison.Ordinal) ||
                        lower.Contains("transcribe", StringComparison.Ordinal) ||
                        lower.Contains("aqa", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!seen.Add(rawName)) continue;
                    discovered.Add(ProviderModelCatalog.Resolve(ProviderId, rawName));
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
        var model = NormalizeModel(request.Selection.ModelId);

        if (NovaProviderRegistry.IsDeprecatedGeminiModel(model))
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ModelNotFound,
                    "DeprecatedModel",
                    $"Google Gemini model '{model}' is deprecated. Select {NovaProviderRegistry.DefaultGeminiModel} or another active model.",
                    retryable: false,
                    providerId: ProviderId,
                    modelId: model,
                    requestId: request.RequestId),
                sw.ElapsedMilliseconds);
        }

        var cred = _credentials.ResolveApiKey(ProviderId);
        if (!cred.Found)
        {
            return ProviderAdapterHelpers.MissingKeyResponse(
                request,
                ProviderId,
                model,
                cred.ErrorMessage ?? "Google Gemini API key is not configured.");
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
                    "Gemini endpoint rejected by HTTPS/query-string security policy.",
                    retryable: false,
                    providerId: ProviderId,
                    modelId: model,
                    requestId: request.RequestId),
                sw.ElapsedMilliseconds);
        }

        var payload = BuildPayload(request);
        var url = $"{endpointBase}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.TryAddWithoutValidation("x-goog-api-key", cred.ApiKey);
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

            return ParseGenerateContentResponse(request, model, body, sw.ElapsedMilliseconds);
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
                    $"Google Gemini could not be reached: {ex.Message}",
                    retryable: true,
                    providerId: ProviderId,
                    modelId: model,
                    requestId: request.RequestId),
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
        var model = NormalizeModel(request.Selection.ModelId);
        long seq = 0;

        if (NovaProviderRegistry.IsDeprecatedGeminiModel(model))
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ModelNotFound,
                    "DeprecatedModel",
                    $"Google Gemini model '{model}' is deprecated.",
                    retryable: false,
                    providerId: ProviderId,
                    modelId: model,
                    requestId: request.RequestId),
                ProviderId: ProviderId,
                ModelId: model);
            yield break;
        }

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
                    cred.ErrorMessage ?? "Google Gemini API key is not configured.",
                    retryable: false,
                    providerId: ProviderId,
                    modelId: model,
                    requestId: request.RequestId),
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
                    "Gemini endpoint rejected by HTTPS/query-string security policy.",
                    retryable: false,
                    providerId: ProviderId,
                    modelId: model,
                    requestId: request.RequestId),
                ProviderId: ProviderId,
                ModelId: model);
            yield break;
        }

        var url = $"{endpointBase}/v1beta/models/{Uri.EscapeDataString(model)}:streamGenerateContent?alt=sse";
        var (resp, sendError) = await SendStreamRequestAsync(url, cred.ApiKey, BuildPayload(request), request, model, cancellationToken)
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
                if (string.IsNullOrEmpty(data) || data == "[DONE]")
                {
                    if (data == "[DONE]") completed = true;
                    continue;
                }

                var chunkEvents = ParseGeminiSseChunk(request, model, data, ref lastUsage, metadata, ref completed);
                foreach (var evt in chunkEvents)
                {
                    yield return evt with { SequenceNumber = seq++ };
                }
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

            if (completed)
            {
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
                        "Google Gemini stream ended without a finishReason.",
                        retryable: true,
                        providerId: ProviderId,
                        modelId: model,
                        requestId: request.RequestId),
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
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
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
                NovaProviderErrorKind.Cancelled, "Cancelled", "Google Gemini stream cancelled.", false, ProviderId, model, request.RequestId));
        }
        catch (HttpRequestException ex)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.NetworkUnavailable, "NetworkUnavailable", $"Google Gemini could not be reached: {ex.Message}", true, ProviderId, model, request.RequestId));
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
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            return (line, null, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.Cancelled, "Cancelled", "Google Gemini stream cancelled.", false, ProviderId, model, request.RequestId), true);
        }
        catch (Exception ex)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.NetworkUnavailable, "StreamReadError", $"Google Gemini stream interrupted: {ex.Message}", true, ProviderId, model, request.RequestId), false);
        }
    }

    private List<StreamingEvent> ParseGeminiSseChunk(
        IntelligenceRequest request,
        string model,
        string json,
        ref TokenUsage? lastUsage,
        Dictionary<string, string> metadata,
        ref bool completed)
    {
        var events = new List<StreamingEvent>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            CollectGeminiMetadata(root, metadata);

            if (root.TryGetProperty("usageMetadata", out var usageEl))
            {
                lastUsage = ParseUsage(usageEl);
            }

            if (root.TryGetProperty("candidates", out var candidates) && candidates.ValueKind == JsonValueKind.Array && candidates.GetArrayLength() > 0)
            {
                var first = candidates[0];
                if (first.TryGetProperty("finishReason", out var frEl) && !string.IsNullOrWhiteSpace(frEl.GetString()))
                {
                    completed = true;
                }

                if (first.TryGetProperty("content", out var contentEl) &&
                    contentEl.TryGetProperty("parts", out var parts) &&
                    parts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String)
                        {
                            var delta = tEl.GetString();
                            if (!string.IsNullOrEmpty(delta))
                            {
                                events.Add(new StreamingEvent(
                                    StreamingEventKind.TextDelta,
                                    request.RequestId,
                                    request.ConversationId,
                                    0,
                                    DateTimeOffset.UtcNow,
                                    TextDelta: delta,
                                    ProviderId: ProviderId,
                                    ModelId: model));
                            }
                        }
                        else if (part.TryGetProperty("functionCall", out var fc))
                        {
                            var call = ParseFunctionCall(request, model, fc);
                            if (call is not null)
                            {
                                events.Add(new StreamingEvent(
                                    StreamingEventKind.ToolCallRequested,
                                    request.RequestId,
                                    request.ConversationId,
                                    0,
                                    DateTimeOffset.UtcNow,
                                    ToolCall: call,
                                    ProviderId: ProviderId,
                                    ModelId: model));
                            }
                        }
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

    private IntelligenceResponse ParseGenerateContentResponse(
        IntelligenceRequest request,
        string model,
        string body,
        long latencyMs)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CollectGeminiMetadata(root, metadata);

        TokenUsage? usage = root.TryGetProperty("usageMetadata", out var usageEl) ? ParseUsage(usageEl) : null;

        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
        {
            var blockReason = metadata.TryGetValue("block_reason", out var br) ? br : "no_candidates";
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                ProviderAdapterHelpers.MalformedResponseError(ProviderId, model, request.RequestId, $"No candidates returned ({blockReason})."),
                latencyMs);
        }

        var first = candidates[0];
        var finishReason = first.TryGetProperty("finishReason", out var frEl)
            ? frEl.GetString() ?? "STOP"
            : "STOP";

        if (first.TryGetProperty("safetyRatings", out var srEl) && srEl.ValueKind == JsonValueKind.Array)
        {
            metadata["safety_ratings_count"] = srEl.GetArrayLength().ToString();
        }

        var textSb = new StringBuilder();
        var toolCalls = new List<ToolCallRequest>();

        if (first.TryGetProperty("content", out var contentEl) &&
            contentEl.TryGetProperty("parts", out var parts) &&
            parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                {
                    textSb.Append(textEl.GetString());
                }
                else if (part.TryGetProperty("functionCall", out var fc))
                {
                    var call = ParseFunctionCall(request, model, fc);
                    if (call is not null)
                    {
                        toolCalls.Add(call);
                    }
                }
            }
        }

        return new IntelligenceResponse(
            RequestId: request.RequestId,
            ConversationId: request.ConversationId,
            Succeeded: true,
            Content: textSb.ToString().Trim(),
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

    private static ToolCallRequest? ParseFunctionCall(IntelligenceRequest request, string model, JsonElement fc)
    {
        var name = fc.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
        if (string.IsNullOrWhiteSpace(name)) return null;

        var callId = fc.TryGetProperty("id", out var idEl) && !string.IsNullOrWhiteSpace(idEl.GetString())
            ? idEl.GetString()!
            : ConversationContext.GenerateId("call");

        var args = fc.TryGetProperty("args", out var aEl)
            ? ProviderAdapterHelpers.ExtractToolArguments(aEl)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        return new ToolCallRequest(
            CallId: callId,
            RequestId: request.RequestId,
            ConversationId: request.ConversationId,
            ToolName: name.Trim(),
            Arguments: args,
            OriginatingModel: model,
            Channel: request.Context.Channel);
    }

    private static TokenUsage ParseUsage(JsonElement usageEl)
    {
        int? input = usageEl.TryGetProperty("promptTokenCount", out var pEl) && pEl.TryGetInt32(out var p) ? p : null;
        int? output = usageEl.TryGetProperty("candidatesTokenCount", out var cEl) && cEl.TryGetInt32(out var c) ? c : null;
        int? total = usageEl.TryGetProperty("totalTokenCount", out var tEl) && tEl.TryGetInt32(out var t) ? t : null;
        return new TokenUsage(input, output, total, IsEstimated: false);
    }

    private static void CollectGeminiMetadata(JsonElement root, Dictionary<string, string> metadata)
    {
        if (root.TryGetProperty("responseId", out var rId) && rId.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(rId.GetString()))
        {
            metadata["response_id"] = rId.GetString()!;
        }
        if (root.TryGetProperty("modelVersion", out var mv) && mv.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(mv.GetString()))
        {
            metadata["model_version"] = mv.GetString()!;
        }
        if (root.TryGetProperty("promptFeedback", out var pf) &&
            pf.TryGetProperty("blockReason", out var br) &&
            br.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(br.GetString()))
        {
            metadata["block_reason"] = br.GetString()!;
        }
    }

    private Dictionary<string, object> BuildPayload(IntelligenceRequest request)
    {
        var view = request.Context.BuildBoundedView(request.CreatedAtUtc ?? DateTimeOffset.UtcNow);
        var contents = ProviderAdapterHelpers.BuildOrderedTurns(view, request.UserPrompt)
            .Select(turn => new Dictionary<string, object>
            {
                ["role"] = turn.Role == ConversationRole.User ? "user" : "model",
                ["parts"] = new object[] { new Dictionary<string, object> { ["text"] = turn.Content } },
            })
            .ToList();

        var payload = new Dictionary<string, object>
        {
            ["contents"] = contents,
        };

        var systemText = ProviderAdapterHelpers.BuildCombinedSystemInstruction(view);
        if (!string.IsNullOrWhiteSpace(systemText))
        {
            payload["system_instruction"] = new { parts = new[] { new { text = systemText } } };
        }

        if (request.AvailableToolNames is { Count: > 0 })
        {
            payload["tools"] = new[]
            {
                new
                {
                    functionDeclarations = request.AvailableToolNames
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .Select(name => new
                        {
                            name = name.Trim(),
                            description = $"Invoke host-gated tool '{name.Trim()}'.",
                            parameters = new { type = "object", properties = new { } },
                        })
                        .ToArray(),
                },
            };
        }

        return payload;
    }

    private string? ResolveEndpointBase(string? overrideUrl)
    {
        if (string.IsNullOrWhiteSpace(overrideUrl)) return _baseUrl;
        if (!NovaProviderRegistry.IsAllowedEndpointUrl(overrideUrl, allowLoopbackHttp: true)) return null;
        return overrideUrl.Trim().TrimEnd('/');
    }

    private static string NormalizeModel(string? modelId)
    {
        var raw = string.IsNullOrWhiteSpace(modelId) ? NovaProviderRegistry.DefaultGeminiModel : modelId.Trim();
        return raw.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? raw[7..] : raw;
    }
}
