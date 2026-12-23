using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Providers;

namespace Nova.Core.Intelligence;

/// <summary>
/// Native Anthropic Messages API adapter implementing <see cref="IModelAwareProviderAdapter"/>.
/// Sends required <c>x-api-key</c> and <c>anthropic-version: 2023-06-01</c> headers, uses top-level <c>system</c>,
/// handles native <c>tool_use</c> blocks without executing tools, and parses native Anthropic SSE events.
/// </summary>
public sealed class AnthropicProviderAdapter : IModelAwareProviderAdapter
{
    public const string DefaultBaseUrl = "https://api.anthropic.com/v1";
    public const string DefaultApiVersion = "2023-06-01";
    public const int DefaultMaxTokens = 1024;

    private readonly HttpClient _http;
    private readonly IProviderCredentialResolver _credentials;
    private readonly string _baseUrl;
    private readonly string _apiVersion;

    public string ProviderId => "Anthropic";

    public AnthropicProviderAdapter(
        HttpClient httpClient,
        IProviderCredentialResolver credentials,
        string? baseUrlOverride = null,
        string? apiVersion = null)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        var candidate = string.IsNullOrWhiteSpace(baseUrlOverride) ? DefaultBaseUrl : baseUrlOverride.Trim().TrimEnd('/');
        if (!NovaProviderRegistry.IsAllowedEndpointUrl(candidate, allowLoopbackHttp: true))
        {
            throw new ArgumentException("Anthropic base URL must use HTTPS (or loopback HTTP for tests) without query-string secrets.", nameof(baseUrlOverride));
        }
        _baseUrl = candidate;
        _apiVersion = string.IsNullOrWhiteSpace(apiVersion) ? DefaultApiVersion : apiVersion.Trim();
    }

    public ProviderCapabilities GetCapabilities() =>
        NovaProviderCapabilitiesCatalog.ForProvider(ProviderId)
        ?? new ProviderCapabilities("Anthropic", "Anthropic Claude", true, true, true, false, false, true, false, 28000, "Native Anthropic Messages API adapter.");

    public ModelCapabilities GetModelCapabilities(string? modelId) =>
        ProviderModelCatalog.Resolve(ProviderId, modelId);

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_credentials.HasApiKey(ProviderId));

    public async Task<IntelligenceResponse> InvokeAsync(IntelligenceRequest request, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var model = string.IsNullOrWhiteSpace(request.Selection.ModelId) ? "claude-3-5-haiku-latest" : request.Selection.ModelId.Trim();

        var cred = _credentials.ResolveApiKey(ProviderId);
        if (!cred.Found)
        {
            return ProviderAdapterHelpers.MissingKeyResponse(
                request,
                ProviderId,
                model,
                cred.ErrorMessage ?? "Anthropic API key is not configured.");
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
                    "Anthropic endpoint rejected by HTTPS/query-string security policy.",
                    false, ProviderId, model, request.RequestId),
                sw.ElapsedMilliseconds);
        }

        var payload = BuildPayload(request, model, stream: false);

        try
        {
            using var req = CreateAnthropicRequest($"{endpointBase}/messages", cred.ApiKey, payload);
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

            return ParseMessagesResponse(request, model, body, sw.ElapsedMilliseconds);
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
                    $"Anthropic could not be reached: {ex.Message}",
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
        var model = string.IsNullOrWhiteSpace(request.Selection.ModelId) ? "claude-3-5-haiku-latest" : request.Selection.ModelId.Trim();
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
                    cred.ErrorMessage ?? "Anthropic API key is not configured.",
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
                    "Anthropic endpoint rejected by HTTPS/query-string security policy.",
                    false, ProviderId, model, request.RequestId),
                ProviderId: ProviderId,
                ModelId: model);
            yield break;
        }

        var payload = BuildPayload(request, model, stream: true);
        var (resp, sendError) = await SendStreamRequestAsync($"{endpointBase}/messages", cred.ApiKey, payload, request, model, cancellationToken)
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

            string currentEvent = string.Empty;
            bool stopped = false;
            int? inputTokens = null;
            int? outputTokens = null;
            var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var toolBuilders = new SortedDictionary<int, (string Id, string Name, StringBuilder Json)>();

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

                if (line.StartsWith("event:", StringComparison.OrdinalIgnoreCase))
                {
                    currentEvent = line[6..].Trim();
                    continue;
                }

                if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                var data = line[5..].Trim();
                if (string.IsNullOrEmpty(data)) continue;

                var chunkEvents = ParseAnthropicSseEvent(
                    request, model, currentEvent, data, toolBuilders, metadata, ref inputTokens, ref outputTokens, ref stopped);
                foreach (var evt in chunkEvents)
                {
                    yield return evt with { SequenceNumber = seq++ };
                    if (evt.Kind == StreamingEventKind.Error)
                    {
                        yield break;
                    }
                }

                if (stopped) break;
            }

            if (stopped)
            {
                if (inputTokens.HasValue || outputTokens.HasValue)
                {
                    int? total = (inputTokens.HasValue && outputTokens.HasValue)
                        ? inputTokens.Value + outputTokens.Value
                        : null;
                    yield return new StreamingEvent(
                        StreamingEventKind.UsageUpdated,
                        request.RequestId,
                        request.ConversationId,
                        seq++,
                        DateTimeOffset.UtcNow,
                        Usage: new TokenUsage(inputTokens, outputTokens, total, IsEstimated: false),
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
                        "Anthropic stream ended before message_stop.",
                        true, ProviderId, model, request.RequestId),
                    ProviderId: ProviderId,
                    ModelId: model);
            }
        }
    }

    private HttpRequestMessage CreateAnthropicRequest(string url, string apiKey, Dictionary<string, object> payload)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
        req.Headers.TryAddWithoutValidation("anthropic-version", _apiVersion);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        return req;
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
            using var req = CreateAnthropicRequest(url, apiKey, payload);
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
                NovaProviderErrorKind.Cancelled, "Cancelled", "Anthropic stream cancelled.", false, ProviderId, model, request.RequestId));
        }
        catch (HttpRequestException ex)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.NetworkUnavailable, "NetworkUnavailable", $"Anthropic could not be reached: {ex.Message}", true, ProviderId, model, request.RequestId));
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
                NovaProviderErrorKind.Cancelled, "Cancelled", "Anthropic stream cancelled.", false, ProviderId, model, request.RequestId), true);
        }
        catch (Exception ex)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.NetworkUnavailable, "StreamReadError", $"Anthropic stream interrupted: {ex.Message}", true, ProviderId, model, request.RequestId), false);
        }
    }

    private List<StreamingEvent> ParseAnthropicSseEvent(
        IntelligenceRequest request,
        string model,
        string eventType,
        string data,
        SortedDictionary<int, (string Id, string Name, StringBuilder Json)> toolBuilders,
        Dictionary<string, string> metadata,
        ref int? inputTokens,
        ref int? outputTokens,
        ref bool stopped)
    {
        var events = new List<StreamingEvent>();
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            var type = !string.IsNullOrWhiteSpace(eventType)
                ? eventType
                : (root.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? string.Empty : string.Empty);

            switch (type)
            {
                case "message_start":
                    if (root.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.Object)
                    {
                        if (msgEl.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString()))
                        {
                            metadata["message_id"] = idEl.GetString()!;
                        }
                        if (msgEl.TryGetProperty("usage", out var uEl) && uEl.ValueKind == JsonValueKind.Object)
                        {
                            if (uEl.TryGetProperty("input_tokens", out var inEl) && inEl.TryGetInt32(out var iv)) inputTokens = iv;
                            if (uEl.TryGetProperty("cache_read_input_tokens", out var crEl) && crEl.TryGetInt32(out var cr)) metadata["cache_read_input_tokens"] = cr.ToString();
                            if (uEl.TryGetProperty("cache_creation_input_tokens", out var ccEl) && ccEl.TryGetInt32(out var cc)) metadata["cache_creation_input_tokens"] = cc.ToString();
                        }
                    }
                    break;

                case "content_block_start":
                    if (root.TryGetProperty("content_block", out var cb) &&
                        cb.ValueKind == JsonValueKind.Object &&
                        cb.TryGetProperty("type", out var cbType) &&
                        string.Equals(cbType.GetString(), "tool_use", StringComparison.Ordinal))
                    {
                        int idx = root.TryGetProperty("index", out var iEl) && iEl.TryGetInt32(out var i) ? i : 0;
                        var id = cb.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? ConversationContext.GenerateId("call") : ConversationContext.GenerateId("call");
                        var name = cb.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                        toolBuilders[idx] = (id, name, new StringBuilder());
                    }
                    break;

                case "content_block_delta":
                    if (root.TryGetProperty("delta", out var dEl) && dEl.ValueKind == JsonValueKind.Object)
                    {
                        var deltaType = dEl.TryGetProperty("type", out var dtEl) ? dtEl.GetString() ?? string.Empty : string.Empty;
                        if (deltaType == "text_delta" && dEl.TryGetProperty("text", out var txtEl) && txtEl.ValueKind == JsonValueKind.String)
                        {
                            var text = txtEl.GetString();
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
                        else if (deltaType == "input_json_delta" && dEl.TryGetProperty("partial_json", out var pjEl) && pjEl.ValueKind == JsonValueKind.String)
                        {
                            int idx = root.TryGetProperty("index", out var iEl) && iEl.TryGetInt32(out var i) ? i : 0;
                            if (toolBuilders.TryGetValue(idx, out var builder))
                            {
                                builder.Json.Append(pjEl.GetString());
                            }
                        }
                    }
                    break;

                case "content_block_stop":
                    {
                        int idx = root.TryGetProperty("index", out var iEl) && iEl.TryGetInt32(out var i) ? i : -1;
                        if (idx >= 0 && toolBuilders.Remove(idx, out var finished) && !string.IsNullOrWhiteSpace(finished.Name))
                        {
                            events.Add(new StreamingEvent(
                                StreamingEventKind.ToolCallRequested,
                                request.RequestId,
                                request.ConversationId,
                                0,
                                DateTimeOffset.UtcNow,
                                ToolCall: new ToolCallRequest(
                                    CallId: finished.Id,
                                    RequestId: request.RequestId,
                                    ConversationId: request.ConversationId,
                                    ToolName: finished.Name.Trim(),
                                    Arguments: ProviderAdapterHelpers.ExtractToolArgumentsFromJson(finished.Json.ToString()),
                                    OriginatingModel: model,
                                    Channel: request.Context.Channel),
                                ProviderId: ProviderId,
                                ModelId: model));
                        }
                    }
                    break;

                case "message_delta":
                    if (root.TryGetProperty("usage", out var mdUsage) && mdUsage.ValueKind == JsonValueKind.Object &&
                        mdUsage.TryGetProperty("output_tokens", out var outEl) && outEl.TryGetInt32(out var ov))
                    {
                        outputTokens = ov;
                    }
                    if (root.TryGetProperty("delta", out var mdEl) && mdEl.ValueKind == JsonValueKind.Object)
                    {
                        if (mdEl.TryGetProperty("stop_reason", out var srEl) && srEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(srEl.GetString()))
                        {
                            metadata["stop_reason"] = srEl.GetString()!;
                        }
                        if (mdEl.TryGetProperty("stop_sequence", out var ssEl) && ssEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(ssEl.GetString()))
                        {
                            metadata["stop_sequence"] = ssEl.GetString()!;
                        }
                    }
                    break;

                case "message_stop":
                    stopped = true;
                    break;

                case "error":
                    {
                        var msg = root.TryGetProperty("error", out var errObj) &&
                                  errObj.ValueKind == JsonValueKind.Object &&
                                  errObj.TryGetProperty("message", out var errMsg)
                            ? errMsg.GetString() ?? "Anthropic streaming error."
                            : "Anthropic streaming error.";
                        events.Add(new StreamingEvent(
                            StreamingEventKind.Error,
                            request.RequestId,
                            request.ConversationId,
                            0,
                            DateTimeOffset.UtcNow,
                            Error: IntelligenceError.CreateSafe(
                                NovaProviderErrorKind.ServerError,
                                "AnthropicStreamError",
                                msg,
                                true, ProviderId, model, request.RequestId),
                            ProviderId: ProviderId,
                            ModelId: model));
                    }
                    break;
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

    private IntelligenceResponse ParseMessagesResponse(
        IntelligenceRequest request,
        string model,
        string body,
        long latencyMs)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString()))
        {
            metadata["message_id"] = idEl.GetString()!;
        }
        if (root.TryGetProperty("stop_sequence", out var ssEl) && ssEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(ssEl.GetString()))
        {
            metadata["stop_sequence"] = ssEl.GetString()!;
        }

        var finishReason = root.TryGetProperty("stop_reason", out var srEl) && srEl.ValueKind == JsonValueKind.String
            ? srEl.GetString() ?? "end_turn"
            : "end_turn";

        TokenUsage? usage = null;
        if (root.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object)
        {
            int? input = usageEl.TryGetProperty("input_tokens", out var inEl) && inEl.TryGetInt32(out var iv) ? iv : null;
            int? output = usageEl.TryGetProperty("output_tokens", out var outEl) && outEl.TryGetInt32(out var ov) ? ov : null;
            int? total = (input.HasValue && output.HasValue) ? input.Value + output.Value : null;
            if (usageEl.TryGetProperty("cache_read_input_tokens", out var crEl) && crEl.TryGetInt32(out var cr))
            {
                metadata["cache_read_input_tokens"] = cr.ToString();
            }
            if (usageEl.TryGetProperty("cache_creation_input_tokens", out var ccEl) && ccEl.TryGetInt32(out var cc))
            {
                metadata["cache_creation_input_tokens"] = cc.ToString();
            }
            usage = new TokenUsage(input, output, total, IsEstimated: false);
        }

        if (!root.TryGetProperty("content", out var blocks) ||
            blocks.ValueKind != JsonValueKind.Array ||
            blocks.GetArrayLength() == 0)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                ProviderAdapterHelpers.MalformedResponseError(ProviderId, model, request.RequestId, "No content blocks returned."),
                latencyMs);
        }

        var textSb = new StringBuilder();
        var toolCalls = new List<ToolCallRequest>();

        foreach (var block in blocks.EnumerateArray())
        {
            var blockType = block.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? string.Empty : string.Empty;
            if (blockType == "text" && block.TryGetProperty("text", out var txtEl) && txtEl.ValueKind == JsonValueKind.String)
            {
                textSb.Append(txtEl.GetString());
            }
            else if (blockType == "tool_use")
            {
                var fnName = block.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(fnName)) continue;
                var callId = block.TryGetProperty("id", out var cidEl) && !string.IsNullOrWhiteSpace(cidEl.GetString())
                    ? cidEl.GetString()!
                    : ConversationContext.GenerateId("call");
                var args = block.TryGetProperty("input", out var inObj)
                    ? ProviderAdapterHelpers.ExtractToolArguments(inObj)
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                toolCalls.Add(new ToolCallRequest(
                    CallId: callId,
                    RequestId: request.RequestId,
                    ConversationId: request.ConversationId,
                    ToolName: fnName.Trim(),
                    Arguments: args,
                    OriginatingModel: model,
                    Channel: request.Context.Channel));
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

    private Dictionary<string, object> BuildPayload(IntelligenceRequest request, string model, bool stream)
    {
        var view = request.Context.BuildBoundedView(request.CreatedAtUtc ?? DateTimeOffset.UtcNow);
        var messages = ProviderAdapterHelpers.BuildOrderedTurns(view, request.UserPrompt)
            .Select(turn => new { role = turn.Role == ConversationRole.User ? "user" : "assistant", content = turn.Content })
            .ToArray();

        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            ["max_tokens"] = DefaultMaxTokens,
            ["messages"] = messages,
            ["stream"] = stream,
        };

        var systemText = ProviderAdapterHelpers.BuildCombinedSystemInstruction(view);
        if (!string.IsNullOrWhiteSpace(systemText))
        {
            payload["system"] = systemText;
        }

        if (request.AvailableToolNames is { Count: > 0 })
        {
            payload["tools"] = request.AvailableToolNames
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(name => new
                {
                    name = name.Trim(),
                    description = $"Invoke host-gated tool '{name.Trim()}'.",
                    input_schema = new { type = "object", properties = new { } },
                })
                .ToArray();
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
