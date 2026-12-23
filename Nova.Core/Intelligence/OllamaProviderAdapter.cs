using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Providers;

namespace Nova.Core.Intelligence;

/// <summary>
/// Local loopback-only Ollama adapter implementing <see cref="IModelAwareProviderAdapter"/> and <see cref="IModelDiscoveryProvider"/>.
/// Never requires an API key, never pulls/downloads models automatically, strictly rejects non-loopback URLs,
/// and honestly reports unsupported capabilities (no tool calling, vision, audio, structured output, or live voice).
/// </summary>
public sealed class OllamaProviderAdapter : IModelAwareProviderAdapter, IModelDiscoveryProvider
{
    public const string DefaultEndpoint = "http://127.0.0.1:11434";

    private readonly HttpClient _http;
    private readonly IProviderEndpointResolver? _endpoints;
    private readonly ModelDiscoveryCache _modelCache;

    public string ProviderId => "Ollama";

    public OllamaProviderAdapter(
        HttpClient httpClient,
        IProviderEndpointResolver? endpointResolver = null,
        ModelDiscoveryCache? modelCache = null)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _endpoints = endpointResolver;
        _modelCache = modelCache ?? new ModelDiscoveryCache();
    }

    public ProviderCapabilities GetCapabilities() =>
        NovaProviderCapabilitiesCatalog.ForProvider(ProviderId)
        ?? new ProviderCapabilities("Ollama", "Ollama (Local)", true, false, false, false, false, false, true, 8000, "Local loopback Ollama text/streaming adapter.");

    public ModelCapabilities GetModelCapabilities(string? modelId) =>
        ProviderModelCatalog.Resolve(ProviderId, modelId);

    public void InvalidateModelCache() => _modelCache.Invalidate(ProviderId);

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        var baseUrl = ResolveLoopbackBase(overrideUrl: null);
        if (baseUrl is null) return false;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(2));

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/tags");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<ModelCapabilities>> DiscoverModelsAsync(CancellationToken cancellationToken = default)
    {
        if (_modelCache.TryGet(ProviderId, out var cached))
        {
            return cached;
        }

        var baseUrl = ResolveLoopbackBase(overrideUrl: null);
        if (baseUrl is null) return Array.Empty<ModelCapabilities>();

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/tags");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return Array.Empty<ModelCapabilities>();

            var (ok, body, _) = await ProviderAdapterHelpers.ReadBoundedStringAsync(resp.Content, cancellationToken).ConfigureAwait(false);
            if (!ok) return Array.Empty<ModelCapabilities>();

            using var doc = JsonDocument.Parse(body);
            var discovered = new List<ModelCapabilities>();
            if (doc.RootElement.TryGetProperty("models", out var modelsEl) && modelsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in modelsEl.EnumerateArray())
                {
                    if (!item.TryGetProperty("name", out var nameEl)) continue;
                    var name = (nameEl.GetString() ?? string.Empty).Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    discovered.Add(ProviderModelCatalog.Resolve(ProviderId, name));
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
            return Array.Empty<ModelCapabilities>();
        }
    }

    public async Task<IntelligenceResponse> InvokeAsync(IntelligenceRequest request, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var model = string.IsNullOrWhiteSpace(request.Selection.ModelId) ? "llama3.2:3b" : request.Selection.ModelId.Trim();

        var baseUrl = ResolveLoopbackBase(request.Selection.EndpointOverride);
        if (baseUrl is null)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "LoopbackOnly",
                    "Ollama endpoint must be a local loopback URL (127.0.0.1, localhost, or ::1) without query-string secrets.",
                    false, ProviderId, model, request.RequestId),
                sw.ElapsedMilliseconds);
        }

        var payload = BuildPayload(request, model, stream: false);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/chat");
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

            return ParseChatResponse(request, model, body, sw.ElapsedMilliseconds);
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
                    "OllamaUnavailable",
                    $"Local Ollama server could not be reached at {baseUrl}. Start Ollama manually if you want local inference ({ex.Message}).",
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
        var model = string.IsNullOrWhiteSpace(request.Selection.ModelId) ? "llama3.2:3b" : request.Selection.ModelId.Trim();
        long seq = 0;

        var baseUrl = ResolveLoopbackBase(request.Selection.EndpointOverride);
        if (baseUrl is null)
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                request.RequestId,
                request.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "LoopbackOnly",
                    "Ollama endpoint must be a local loopback URL (127.0.0.1, localhost, or ::1) without query-string secrets.",
                    false, ProviderId, model, request.RequestId),
                ProviderId: ProviderId,
                ModelId: model);
            yield break;
        }

        var payload = BuildPayload(request, model, stream: true);
        var (resp, sendError) = await SendStreamRequestAsync($"{baseUrl}/api/chat", payload, request, model, cancellationToken)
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
                if (string.IsNullOrWhiteSpace(line)) continue;

                var chunkEvents = ParseNdjsonLine(request, model, line, metadata, ref lastUsage, ref completed);
                foreach (var evt in chunkEvents)
                {
                    yield return evt with { SequenceNumber = seq++ };
                    if (evt.Kind == StreamingEventKind.Error)
                    {
                        yield break;
                    }
                }

                if (completed) break;
            }

            if (completed)
            {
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
                        "Ollama stream ended before reporting done=true.",
                        true, ProviderId, model, request.RequestId),
                    ProviderId: ProviderId,
                    ModelId: model);
            }
        }
    }

    private async Task<(HttpResponseMessage? Response, IntelligenceError? Error)> SendStreamRequestAsync(
        string url,
        Dictionary<string, object> payload,
        IntelligenceRequest request,
        string model,
        CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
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
                NovaProviderErrorKind.Cancelled, "Cancelled", "Ollama stream cancelled.", false, ProviderId, model, request.RequestId));
        }
        catch (HttpRequestException ex)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.NetworkUnavailable, "OllamaUnavailable", $"Local Ollama server could not be reached ({ex.Message}).", true, ProviderId, model, request.RequestId));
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
                NovaProviderErrorKind.Cancelled, "Cancelled", "Ollama stream cancelled.", false, ProviderId, model, request.RequestId), true);
        }
        catch (Exception ex)
        {
            return (null, IntelligenceError.CreateSafe(
                NovaProviderErrorKind.NetworkUnavailable, "StreamReadError", $"Ollama stream interrupted: {ex.Message}", true, ProviderId, model, request.RequestId), false);
        }
    }

    private List<StreamingEvent> ParseNdjsonLine(
        IntelligenceRequest request,
        string model,
        string line,
        Dictionary<string, string> metadata,
        ref TokenUsage? lastUsage,
        ref bool completed)
    {
        var events = new List<StreamingEvent>();
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var errEl) && errEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(errEl.GetString()))
            {
                events.Add(new StreamingEvent(
                    StreamingEventKind.Error,
                    request.RequestId,
                    request.ConversationId,
                    0,
                    DateTimeOffset.UtcNow,
                    Error: IntelligenceError.CreateSafe(
                        NovaProviderErrorKind.ServerError,
                        "OllamaError",
                        errEl.GetString()!,
                        false, ProviderId, model, request.RequestId),
                    ProviderId: ProviderId,
                    ModelId: model));
                return events;
            }

            if (root.TryGetProperty("message", out var msgEl) &&
                msgEl.ValueKind == JsonValueKind.Object &&
                msgEl.TryGetProperty("content", out var cEl) &&
                cEl.ValueKind == JsonValueKind.String)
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

            if (root.TryGetProperty("done", out var doneEl) && doneEl.ValueKind == JsonValueKind.True)
            {
                completed = true;
                lastUsage = ParseUsageAndMetadata(root, metadata);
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

    private IntelligenceResponse ParseChatResponse(
        IntelligenceRequest request,
        string model,
        string body,
        long latencyMs)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!root.TryGetProperty("message", out var msgEl) || msgEl.ValueKind != JsonValueKind.Object)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                ProviderId,
                model,
                ProviderAdapterHelpers.MalformedResponseError(ProviderId, model, request.RequestId, "Missing message object."),
                latencyMs);
        }

        var content = msgEl.TryGetProperty("content", out var cEl) && cEl.ValueKind == JsonValueKind.String
            ? cEl.GetString()?.Trim() ?? string.Empty
            : string.Empty;

        var finishReason = root.TryGetProperty("done_reason", out var drEl) && drEl.ValueKind == JsonValueKind.String
            ? drEl.GetString() ?? "stop"
            : "stop";

        var usage = ParseUsageAndMetadata(root, metadata);
        metadata["capability_note"] = "text_only_local_no_tools";

        return new IntelligenceResponse(
            RequestId: request.RequestId,
            ConversationId: request.ConversationId,
            Succeeded: true,
            Content: content,
            ProviderId: ProviderId,
            ModelId: model,
            FinishReason: finishReason,
            ToolCalls: Array.Empty<ToolCallRequest>(),
            Usage: usage,
            LatencyMs: latencyMs,
            Error: null,
            UsedFallback: false,
            OriginalProviderId: null,
            IsPartial: false,
            CompletedAtUtc: DateTimeOffset.UtcNow,
            ProviderMetadata: metadata.Count > 0 ? metadata : null);
    }

    private static TokenUsage? ParseUsageAndMetadata(JsonElement root, Dictionary<string, string> metadata)
    {
        int? input = root.TryGetProperty("prompt_eval_count", out var pEl) && pEl.TryGetInt32(out var p) ? p : null;
        int? output = root.TryGetProperty("eval_count", out var eEl) && eEl.TryGetInt32(out var e) ? e : null;
        if (root.TryGetProperty("done_reason", out var drEl) && drEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(drEl.GetString()))
        {
            metadata["done_reason"] = drEl.GetString()!;
        }
        if (root.TryGetProperty("eval_duration", out var durEl) && durEl.TryGetInt64(out var nanos) && nanos >= 0)
        {
            metadata["eval_duration_ms"] = (nanos / 1_000_000L).ToString();
        }
        if (!input.HasValue && !output.HasValue) return null;
        int? total = (input.HasValue && output.HasValue) ? input.Value + output.Value : null;
        return new TokenUsage(input, output, total, IsEstimated: false);
    }

    private static Dictionary<string, object> BuildPayload(IntelligenceRequest request, string model, bool stream)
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

        return new Dictionary<string, object>
        {
            ["model"] = model,
            ["messages"] = messages,
            ["stream"] = stream,
        };
    }

    private string? ResolveLoopbackBase(string? overrideUrl)
    {
        var candidate = !string.IsNullOrWhiteSpace(overrideUrl)
            ? overrideUrl.Trim().TrimEnd('/')
            : (!string.IsNullOrWhiteSpace(_endpoints?.ResolveEndpoint(ProviderId))
                ? _endpoints!.ResolveEndpoint(ProviderId)!.Trim().TrimEnd('/')
                : DefaultEndpoint);

        if (!NovaProviderRegistry.IsAllowedEndpointUrl(candidate, allowLoopbackHttp: true)) return null;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || !uri.IsLoopback) return null;
        return $"{uri.Scheme}://{uri.Authority}";
    }
}
