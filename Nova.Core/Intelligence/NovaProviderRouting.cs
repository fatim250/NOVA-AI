using System;
using System.Collections.Concurrent;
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
using Nova.Core.Memory;
using Nova.Core.Providers;
using Nova.Core.Security;

namespace Nova.Core.Intelligence;

/// <summary>
/// Model-aware capability descriptor so routing never assumes every model on a provider supports every feature.
/// Unknown models conservatively report optional capabilities as unsupported (<c>false</c>).
/// </summary>
public sealed record ModelCapabilities(
    string ProviderId,
    string ModelId,
    bool SupportsTextGeneration,
    bool SupportsStreaming,
    bool SupportsToolCalling,
    bool SupportsImageInput,
    bool SupportsAudioInput,
    bool SupportsAudioOutput,
    bool SupportsStructuredOutput,
    bool SupportsModelDiscovery,
    bool SupportsLiveVoice,
    int? MaxContextTokens,
    bool IsLocalOnly,
    bool IsKnownModel,
    string Notes);

/// <summary>
/// Optional interface implemented by adapters that can provide a model-aware capability descriptor for a specific model ID.
/// </summary>
public interface IModelAwareProviderAdapter : IIntelligenceProviderAdapter
{
    ModelCapabilities GetModelCapabilities(string? modelId);
}

/// <summary>
/// Optional interface implemented by adapters supporting cached model discovery.
/// </summary>
public interface IModelDiscoveryProvider
{
    Task<IReadOnlyList<ModelCapabilities>> DiscoverModelsAsync(CancellationToken cancellationToken = default);
    void InvalidateModelCache();
}

/// <summary>
/// Result of resolving an encrypted/environment provider credential through the host.
/// Never logs or exposes plaintext keys in error text.
/// </summary>
public sealed record ProviderCredentialResult(
    bool Found,
    string ApiKey,
    string SourceLabel,
    string? ErrorMessage = null)
{
    public static ProviderCredentialResult Missing(string providerId, string? reason = null) =>
        new(false, string.Empty, "missing",
            NovaSecretRedactor.Redact(reason ?? $"{providerId} API key is not configured. Save a valid key in AI Settings."));

    public static ProviderCredentialResult Present(string apiKey, string sourceLabel = "encrypted_settings") =>
        new(!string.IsNullOrWhiteSpace(apiKey), apiKey?.Trim() ?? string.Empty, sourceLabel);
}

/// <summary>
/// Zero-NuGet boundary allowing <see cref="Nova.Core.Intelligence"/> adapters to reuse existing host-side
/// DPAPI-encrypted credentials without depending on WPF, Win32, or SettingsService.
/// </summary>
public interface IProviderCredentialResolver
{
    ProviderCredentialResult ResolveApiKey(string providerId);
    bool HasApiKey(string providerId);
}

/// <summary>
/// Optional host-supplied endpoint resolver (primarily for local loopback Ollama endpoint configuration).
/// </summary>
public interface IProviderEndpointResolver
{
    string? ResolveEndpoint(string providerId);
}

/// <summary>
/// Deterministic, honest model-aware capability catalog for Gemini, OpenAI, Anthropic, and Ollama.
/// Unknown models default conservatively so requested features are never silently downgraded.
/// </summary>
public static class ProviderModelCatalog
{
    public static ModelCapabilities Resolve(string? providerId, string? modelId)
    {
        var provider = (providerId ?? string.Empty).Trim();
        var model = (modelId ?? string.Empty).Trim();
        if (provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            if (model.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
            {
                model = model[7..];
            }
            return ResolveGemini(model);
        }

        if (provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveOpenAi(model);
        }

        if (provider.Equals("Anthropic", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveAnthropic(model);
        }

        if (provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveOllama(model);
        }

        return new ModelCapabilities(
            ProviderId: provider,
            ModelId: model,
            SupportsTextGeneration: false,
            SupportsStreaming: false,
            SupportsToolCalling: false,
            SupportsImageInput: false,
            SupportsAudioInput: false,
            SupportsAudioOutput: false,
            SupportsStructuredOutput: false,
            SupportsModelDiscovery: false,
            SupportsLiveVoice: false,
            MaxContextTokens: null,
            IsLocalOnly: false,
            IsKnownModel: false,
            Notes: "Unregistered provider; capabilities treated as unsupported.");
    }

    public static IReadOnlyList<ModelCapabilities> GetDefaultModels(string? providerId) =>
        (providerId ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "gemini" => new[]
            {
                ResolveGemini(NovaProviderRegistry.DefaultGeminiModel),
                ResolveGemini("gemini-3.5-flash-lite"),
                ResolveGemini("gemini-2.5-flash"),
                ResolveGemini(NovaProviderRegistry.DefaultGeminiLiveModel),
            },
            "openai" => new[]
            {
                ResolveOpenAi("gpt-4o-mini"),
                ResolveOpenAi("gpt-4.1-mini"),
                ResolveOpenAi("gpt-4.1"),
            },
            "anthropic" => new[]
            {
                ResolveAnthropic("claude-3-5-haiku-latest"),
                ResolveAnthropic("claude-3-7-sonnet-latest"),
                ResolveAnthropic("claude-sonnet-4-20250514"),
            },
            "ollama" => new[]
            {
                ResolveOllama("llama3.2:3b"),
                ResolveOllama("qwen2.5:3b"),
                ResolveOllama("phi3:mini"),
            },
            _ => Array.Empty<ModelCapabilities>(),
        };

    public static IntelligenceError? ValidateRequirements(
        ModelCapabilities capabilities,
        ProviderFeatureRequirements? requirements,
        bool streamRequested,
        IReadOnlyList<string>? availableToolNames,
        string? requestId = null)
    {
        var req = requirements ?? new ProviderFeatureRequirements();
        var missing = new List<string>();

        if (req.RequiresTextGeneration && !capabilities.SupportsTextGeneration)
        {
            missing.Add("text_generation");
        }
        if ((req.RequiresStreaming || streamRequested) && !capabilities.SupportsStreaming)
        {
            missing.Add("streaming");
        }
        if ((req.RequiresToolCalling || (availableToolNames is { Count: > 0 })) && !capabilities.SupportsToolCalling)
        {
            missing.Add("tool_calling");
        }
        if (req.RequiresImageInput && !capabilities.SupportsImageInput)
        {
            missing.Add("image_input");
        }
        if (req.RequiresAudioInput && !capabilities.SupportsAudioInput)
        {
            missing.Add("audio_input");
        }
        if (req.RequiresAudioOutput && !capabilities.SupportsAudioOutput)
        {
            missing.Add("audio_output");
        }
        if (req.RequiresStructuredOutput && !capabilities.SupportsStructuredOutput)
        {
            missing.Add("structured_output");
        }
        if (req.RequiresLiveVoice && !capabilities.SupportsLiveVoice)
        {
            missing.Add("live_voice");
        }

        if (missing.Count == 0) return null;

        var label = string.IsNullOrWhiteSpace(capabilities.ModelId)
            ? capabilities.ProviderId
            : $"{capabilities.ProviderId}/{capabilities.ModelId}";
        return IntelligenceError.CreateSafe(
            kind: NovaProviderErrorKind.UnsupportedCapability,
            code: "UnsupportedCapability",
            rawMessage: $"{label} does not support requested capabilities: {string.Join(", ", missing)}.",
            retryable: false,
            providerId: capabilities.ProviderId,
            modelId: capabilities.ModelId,
            requestId: requestId);
    }

    private static ModelCapabilities ResolveGemini(string model)
    {
        var m = string.IsNullOrWhiteSpace(model) ? NovaProviderRegistry.DefaultGeminiModel : model.Trim();
        var lower = m.ToLowerInvariant();
        if (NovaProviderRegistry.IsDeprecatedGeminiModel(m))
        {
            return new ModelCapabilities("Gemini", m, false, false, false, false, false, false, false, true, false, null, false, false,
                "Deprecated Gemini model rejected by NovaProviderRegistry.");
        }

        bool isLive = lower.Contains("live", StringComparison.Ordinal) || lower.Contains("native-audio", StringComparison.Ordinal);
        bool isKnown = lower is "gemini-4-hydrogen" or "gemini-4-neon" or "gemini-4-argon" or "gemini-4-carbon"
            or "gemini-3.5-flash-lite" or "gemini-2.5-flash" or "gemini-2.5-pro" or "gemini-4-live"
            || lower.StartsWith("gemini-2.5-flash-native-audio", StringComparison.Ordinal);

        if (isLive)
        {
            return new ModelCapabilities(
                ProviderId: "Gemini",
                ModelId: m,
                SupportsTextGeneration: false,
                SupportsStreaming: true,
                SupportsToolCalling: true,
                SupportsImageInput: true,
                SupportsAudioInput: true,
                SupportsAudioOutput: true,
                SupportsStructuredOutput: false,
                SupportsModelDiscovery: true,
                SupportsLiveVoice: true,
                MaxContextTokens: null,
                IsLocalOnly: false,
                IsKnownModel: isKnown,
                Notes: "Real-time Live Voice transport runs separately over BidiGenerateContent WebSocket in GeminiLiveVoiceService.");
        }

        if (!isKnown)
        {
            return new ModelCapabilities(
                ProviderId: "Gemini",
                ModelId: m,
                SupportsTextGeneration: true,
                SupportsStreaming: true,
                SupportsToolCalling: false,
                SupportsImageInput: false,
                SupportsAudioInput: false,
                SupportsAudioOutput: false,
                SupportsStructuredOutput: false,
                SupportsModelDiscovery: true,
                SupportsLiveVoice: false,
                MaxContextTokens: null,
                IsLocalOnly: false,
                IsKnownModel: false,
                Notes: "Unknown Gemini model ID; optional capabilities conservatively disabled.");
        }

        int? maxTokens = lower.StartsWith("gemini-2.5", StringComparison.Ordinal) ? 1_048_576 : null;
        return new ModelCapabilities(
            ProviderId: "Gemini",
            ModelId: m,
            SupportsTextGeneration: true,
            SupportsStreaming: true,
            SupportsToolCalling: true,
            SupportsImageInput: true,
            SupportsAudioInput: true,
            SupportsAudioOutput: false,
            SupportsStructuredOutput: true,
            SupportsModelDiscovery: true,
            SupportsLiveVoice: false,
            MaxContextTokens: maxTokens,
            IsLocalOnly: false,
            IsKnownModel: true,
            Notes: "REST generateContent/streamGenerateContent via x-goog-api-key header. Live Voice remains separate.");
    }

    private static ModelCapabilities ResolveOpenAi(string model)
    {
        var m = string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model.Trim();
        var lower = m.ToLowerInvariant();
        bool isGpt4Family = lower.StartsWith("gpt-4o", StringComparison.Ordinal) || lower.StartsWith("gpt-4.1", StringComparison.Ordinal);
        bool isReasoning = lower.StartsWith("o1", StringComparison.Ordinal) || lower.StartsWith("o3", StringComparison.Ordinal) || lower.StartsWith("o4", StringComparison.Ordinal);

        if (isGpt4Family)
        {
            int maxTokens = lower.StartsWith("gpt-4.1", StringComparison.Ordinal) ? 1_047_576 : 128_000;
            return new ModelCapabilities(
                ProviderId: "OpenAI",
                ModelId: m,
                SupportsTextGeneration: true,
                SupportsStreaming: true,
                SupportsToolCalling: true,
                SupportsImageInput: true,
                SupportsAudioInput: false,
                SupportsAudioOutput: false,
                SupportsStructuredOutput: true,
                SupportsModelDiscovery: true,
                SupportsLiveVoice: false,
                MaxContextTokens: maxTokens,
                IsLocalOnly: false,
                IsKnownModel: true,
                Notes: "Chat Completions REST/SSE adapter via Authorization: Bearer header.");
        }

        if (isReasoning)
        {
            bool supportsTools = !lower.Equals("o1-mini", StringComparison.Ordinal) && !lower.Equals("o1-preview", StringComparison.Ordinal);
            return new ModelCapabilities(
                ProviderId: "OpenAI",
                ModelId: m,
                SupportsTextGeneration: true,
                SupportsStreaming: true,
                SupportsToolCalling: supportsTools,
                SupportsImageInput: false,
                SupportsAudioInput: false,
                SupportsAudioOutput: false,
                SupportsStructuredOutput: supportsTools,
                SupportsModelDiscovery: true,
                SupportsLiveVoice: false,
                MaxContextTokens: 128_000,
                IsLocalOnly: false,
                IsKnownModel: true,
                Notes: "Reasoning model; image/audio input conservatively disabled.");
        }

        return new ModelCapabilities(
            ProviderId: "OpenAI",
            ModelId: m,
            SupportsTextGeneration: true,
            SupportsStreaming: true,
            SupportsToolCalling: false,
            SupportsImageInput: false,
            SupportsAudioInput: false,
            SupportsAudioOutput: false,
            SupportsStructuredOutput: false,
            SupportsModelDiscovery: true,
            SupportsLiveVoice: false,
            MaxContextTokens: null,
            IsLocalOnly: false,
            IsKnownModel: false,
            Notes: "Unknown OpenAI model ID; optional capabilities conservatively disabled.");
    }

    private static ModelCapabilities ResolveAnthropic(string model)
    {
        var m = string.IsNullOrWhiteSpace(model) ? "claude-3-5-haiku-latest" : model.Trim();
        var lower = m.ToLowerInvariant();
        bool isKnown = lower.StartsWith("claude-3-5-", StringComparison.Ordinal)
            || lower.StartsWith("claude-3-7-", StringComparison.Ordinal)
            || lower.StartsWith("claude-sonnet-4", StringComparison.Ordinal)
            || lower.StartsWith("claude-opus-4", StringComparison.Ordinal)
            || lower.StartsWith("claude-haiku-4", StringComparison.Ordinal)
            || lower.StartsWith("claude-3-haiku-", StringComparison.Ordinal)
            || lower.StartsWith("claude-3-sonnet-", StringComparison.Ordinal)
            || lower.StartsWith("claude-3-opus-", StringComparison.Ordinal);

        if (!isKnown)
        {
            return new ModelCapabilities(
                ProviderId: "Anthropic",
                ModelId: m,
                SupportsTextGeneration: true,
                SupportsStreaming: true,
                SupportsToolCalling: false,
                SupportsImageInput: false,
                SupportsAudioInput: false,
                SupportsAudioOutput: false,
                SupportsStructuredOutput: false,
                SupportsModelDiscovery: false,
                SupportsLiveVoice: false,
                MaxContextTokens: null,
                IsLocalOnly: false,
                IsKnownModel: false,
                Notes: "Unknown Anthropic model ID; optional capabilities conservatively disabled.");
        }

        return new ModelCapabilities(
            ProviderId: "Anthropic",
            ModelId: m,
            SupportsTextGeneration: true,
            SupportsStreaming: true,
            SupportsToolCalling: true,
            SupportsImageInput: true,
            SupportsAudioInput: false,
            SupportsAudioOutput: false,
            SupportsStructuredOutput: false,
            SupportsModelDiscovery: false,
            SupportsLiveVoice: false,
            MaxContextTokens: 200_000,
            IsLocalOnly: false,
            IsKnownModel: true,
            Notes: "Native Anthropic Messages API via x-api-key and anthropic-version headers; no audio input or live voice.");
    }

    private static ModelCapabilities ResolveOllama(string model)
    {
        var m = string.IsNullOrWhiteSpace(model) ? "llama3.2:3b" : model.Trim();
        return new ModelCapabilities(
            ProviderId: "Ollama",
            ModelId: m,
            SupportsTextGeneration: true,
            SupportsStreaming: true,
            SupportsToolCalling: false,
            SupportsImageInput: false,
            SupportsAudioInput: false,
            SupportsAudioOutput: false,
            SupportsStructuredOutput: false,
            SupportsModelDiscovery: true,
            SupportsLiveVoice: false,
            MaxContextTokens: null,
            IsLocalOnly: true,
            IsKnownModel: false,
            Notes: "Local loopback only; tool calling, vision, audio, structured output, and live voice are not enabled in this adapter. No automatic model download.");
    }
}

/// <summary>
/// Thread-safe TTL cache for model discovery responses to avoid hitting listing endpoints on every request.
/// </summary>
public sealed class ModelDiscoveryCache
{
    private readonly TimeSpan _ttl;
    private readonly Func<DateTimeOffset> _clock;
    private readonly ConcurrentDictionary<string, (DateTimeOffset ExpiresAtUtc, IReadOnlyList<ModelCapabilities> Models)> _entries =
        new(StringComparer.OrdinalIgnoreCase);

    public ModelDiscoveryCache(TimeSpan? ttl = null, Func<DateTimeOffset>? clock = null)
    {
        _ttl = ttl ?? TimeSpan.FromMinutes(10);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public bool TryGet(string providerId, out IReadOnlyList<ModelCapabilities> models)
    {
        if (_entries.TryGetValue(providerId, out var entry) && entry.ExpiresAtUtc > _clock())
        {
            models = entry.Models;
            return true;
        }
        models = Array.Empty<ModelCapabilities>();
        return false;
    }

    public void Set(string providerId, IReadOnlyList<ModelCapabilities> models)
    {
        _entries[providerId] = (_clock() + _ttl, models);
    }

    public void Invalidate(string? providerId = null)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            _entries.Clear();
            return;
        }
        _entries.TryRemove(providerId.Trim(), out _);
    }
}

/// <summary>
/// Shared bounded HTTP, SSE, tool-argument normalization, and error helpers used strictly inside provider adapters.
/// Never executes tools and always redacts secrets from errors.
/// </summary>
internal static class ProviderAdapterHelpers
{
    public const int MaxBufferedResponseBytes = 4 * 1024 * 1024; // 4 MiB safety cap for modest hardware

    public static async Task<(bool Ok, string Body, string? LimitError)> ReadBoundedStringAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        long total = 0;

        while (true)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read <= 0) break;
            total += read;
            if (total > MaxBufferedResponseBytes)
            {
                return (false, string.Empty, "Provider response exceeded the 4 MiB safety buffer limit.");
            }
            ms.Write(buffer, 0, read);
        }

        return (true, Encoding.UTF8.GetString(ms.ToArray()), null);
    }

    /// <summary>
    /// Converts a JSON tool-arguments object into a flat string dictionary without stripping bypass flags
    /// so host-side <see cref="NovaToolActionGate"/> can still detect and reject model bypass attempts.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ExtractToolArguments(JsonElement element)
    {
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in element.EnumerateObject())
            {
                args[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Null => string.Empty,
                    _ => prop.Value.GetRawText(),
                };
            }
        }
        return args;
    }

    public static IReadOnlyDictionary<string, string> ExtractToolArgumentsFromJson(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            return ExtractToolArguments(doc.RootElement);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static string? BuildCombinedSystemInstruction(BoundedConversationView view)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(view.SystemInstruction))
        {
            sb.Append(view.SystemInstruction.Trim());
        }

        foreach (var item in view.AcceptedContextItems)
        {
            if (sb.Length > 0) sb.Append("\n\n");
            if (item.IsUntrusted)
            {
                sb.Append(item.Content);
            }
            else
            {
                sb.Append('[').Append(item.Source).Append(": ").Append(item.Label).Append("] ").Append(item.Content);
            }
        }

        return sb.Length == 0 ? null : sb.ToString();
    }

    public static IReadOnlyList<(ConversationRole Role, string Content)> BuildOrderedTurns(
        BoundedConversationView view,
        string userPrompt)
    {
        var turns = new List<(ConversationRole Role, string Content)>();
        foreach (var msg in view.Messages)
        {
            if (msg.Role is ConversationRole.User or ConversationRole.Assistant && !string.IsNullOrWhiteSpace(msg.Content))
            {
                turns.Add((msg.Role, msg.Content));
            }
        }

        var safePrompt = NovaSecretRedactor.Redact(userPrompt).Trim();
        if (!string.IsNullOrEmpty(safePrompt) &&
            (turns.Count == 0 || turns[^1].Role != ConversationRole.User || !string.Equals(turns[^1].Content.Trim(), safePrompt, StringComparison.Ordinal)))
        {
            turns.Add((ConversationRole.User, safePrompt));
        }

        return turns;
    }

    public static IntelligenceResponse ErrorResponse(
        IntelligenceRequest request,
        string providerId,
        string modelId,
        IntelligenceError error,
        long latencyMs,
        bool isPartial = false,
        string? finishReason = null) =>
        new(
            RequestId: request.RequestId,
            ConversationId: request.ConversationId,
            Succeeded: false,
            Content: string.Empty,
            ProviderId: providerId,
            ModelId: modelId,
            FinishReason: finishReason ?? (error.Kind == NovaProviderErrorKind.Cancelled ? "cancelled" : "error"),
            ToolCalls: Array.Empty<ToolCallRequest>(),
            Usage: null,
            LatencyMs: Math.Max(0, latencyMs),
            Error: error,
            UsedFallback: false,
            OriginalProviderId: null,
            IsPartial: isPartial,
            CompletedAtUtc: DateTimeOffset.UtcNow);

    public static IntelligenceResponse CancelledResponse(
        IntelligenceRequest request,
        string providerId,
        string modelId,
        long latencyMs,
        bool isPartial = false) =>
        ErrorResponse(
            request,
            providerId,
            modelId,
            IntelligenceError.CreateSafe(
                NovaProviderErrorKind.Cancelled,
                "Cancelled",
                $"{providerId} request was cancelled by the caller.",
                retryable: false,
                providerId: providerId,
                modelId: modelId,
                requestId: request.RequestId),
            latencyMs,
            isPartial: isPartial,
            finishReason: "cancelled");

    public static IntelligenceResponse TimeoutResponse(
        IntelligenceRequest request,
        string providerId,
        string modelId,
        long latencyMs,
        bool isPartial = false) =>
        ErrorResponse(
            request,
            providerId,
            modelId,
            IntelligenceError.CreateSafe(
                NovaProviderErrorKind.Timeout,
                "Timeout",
                $"{providerId} timed out waiting for a response.",
                retryable: true,
                providerId: providerId,
                modelId: modelId,
                requestId: request.RequestId),
            latencyMs,
            isPartial: isPartial,
            finishReason: "timeout");

    public static IntelligenceResponse MissingKeyResponse(
        IntelligenceRequest request,
        string providerId,
        string modelId,
        string message) =>
        ErrorResponse(
            request,
            providerId,
            modelId,
            IntelligenceError.CreateSafe(
                NovaProviderErrorKind.MissingKey,
                "MissingKey",
                message,
                retryable: false,
                providerId: providerId,
                modelId: modelId,
                requestId: request.RequestId),
            latencyMs: 0);

    public static IntelligenceError MalformedResponseError(
        string providerId,
        string modelId,
        string requestId,
        string detail) =>
        IntelligenceError.CreateSafe(
            NovaProviderErrorKind.InvalidResponse,
            "InvalidResponse",
            $"{providerId} returned a malformed response: {detail}",
            retryable: false,
            providerId: providerId,
            modelId: modelId,
            requestId: requestId);

    public static HttpClient CreateDefaultHttpClient() =>
        new() { Timeout = Timeout.InfiniteTimeSpan };
}

/// <summary>
/// Single canonical provider router implementing <see cref="IUnifiedProviderRouter"/>.
/// Contains zero provider-specific HTTP logic, never executes tools, enforces explicit fallback only,
/// validates model-aware capabilities without silent downgrade, and distinguishes cancellation from failure.
/// </summary>
public sealed class UnifiedProviderRouter : IUnifiedProviderRouter
{
    private readonly ConcurrentDictionary<string, IIntelligenceProviderAdapter> _adapters =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly string? _defaultProviderId;

    public UnifiedProviderRouter(
        IEnumerable<IIntelligenceProviderAdapter>? adapters = null,
        string? defaultProviderId = null)
    {
        _defaultProviderId = string.IsNullOrWhiteSpace(defaultProviderId) ? null : defaultProviderId.Trim();
        if (adapters is not null)
        {
            foreach (var adapter in adapters)
            {
                RegisterAdapter(adapter);
            }
        }
    }

    public void RegisterAdapter(IIntelligenceProviderAdapter adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        if (string.IsNullOrWhiteSpace(adapter.ProviderId))
        {
            throw new ArgumentException("Provider adapter must declare a non-empty ProviderId.", nameof(adapter));
        }
        _adapters[adapter.ProviderId.Trim()] = adapter;
    }

    public bool TryGetAdapter(string? providerId, out IIntelligenceProviderAdapter adapter)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            adapter = null!;
            return false;
        }
        return _adapters.TryGetValue(providerId.Trim(), out adapter!);
    }

    public IReadOnlyList<string> GetRegisteredProviderIds() =>
        _adapters.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();

    public IReadOnlyList<ProviderCapabilities> GetAllCapabilities() =>
        _adapters.Values
            .Select(a => a.GetCapabilities())
            .OrderBy(c => c.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public ModelCapabilities GetModelCapabilities(string? providerId, string? modelId)
    {
        if (TryGetAdapter(providerId, out var adapter) && adapter is IModelAwareProviderAdapter modelAware)
        {
            return modelAware.GetModelCapabilities(modelId);
        }
        return ProviderModelCatalog.Resolve(providerId, modelId);
    }

    public async Task<bool> IsProviderAvailableAsync(string providerId, CancellationToken cancellationToken = default)
    {
        if (!TryGetAdapter(providerId, out var adapter)) return false;
        return await adapter.IsAvailableAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ModelCapabilities>> DiscoverModelsAsync(
        string providerId,
        CancellationToken cancellationToken = default)
    {
        if (TryGetAdapter(providerId, out var adapter) && adapter is IModelDiscoveryProvider discoverable)
        {
            return await discoverable.DiscoverModelsAsync(cancellationToken).ConfigureAwait(false);
        }
        return ProviderModelCatalog.GetDefaultModels(providerId);
    }

    public ProviderSelection SelectProvider(IntelligenceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Selection is not null && !string.IsNullOrWhiteSpace(request.Selection.ProviderId))
        {
            return request.Selection;
        }

        if (!string.IsNullOrWhiteSpace(_defaultProviderId))
        {
            var preset = NovaProviderRegistry.Presets.FirstOrDefault(p =>
                string.Equals(p.Id, _defaultProviderId, StringComparison.OrdinalIgnoreCase));
            var defaultModel = preset?.DefaultModel ?? NovaProviderRegistry.DefaultGeminiModel;
            return new ProviderSelection(_defaultProviderId, defaultModel);
        }

        return request.Selection ?? new ProviderSelection(string.Empty, string.Empty);
    }

    public async Task<IntelligenceResponse> RouteAsync(
        IntelligenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var selection = SelectProvider(request);
        var effectiveRequest = request with { Selection = selection };

        var validation = effectiveRequest.Validate();
        if (!validation.IsValid)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                effectiveRequest,
                selection.ProviderId,
                selection.ModelId,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "ValidationFailed",
                    string.Join(" ", validation.Errors),
                    retryable: false,
                    providerId: selection.ProviderId,
                    modelId: selection.ModelId,
                    requestId: effectiveRequest.RequestId),
                latencyMs: 0);
        }

        if (!TryGetAdapter(selection.ProviderId, out var primaryAdapter))
        {
            return ProviderAdapterHelpers.ErrorResponse(
                effectiveRequest,
                selection.ProviderId,
                selection.ModelId,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ModelNotFound,
                    "ProviderNotRegistered",
                    $"Provider '{selection.ProviderId}' is not registered in the unified router.",
                    retryable: false,
                    providerId: selection.ProviderId,
                    modelId: selection.ModelId,
                    requestId: effectiveRequest.RequestId),
                latencyMs: 0);
        }

        var primaryCaps = GetModelCapabilities(selection.ProviderId, selection.ModelId);
        var capError = ProviderModelCatalog.ValidateRequirements(
            primaryCaps,
            effectiveRequest.RequiredFeatures,
            effectiveRequest.Stream,
            effectiveRequest.AvailableToolNames,
            effectiveRequest.RequestId);
        if (capError is not null)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                effectiveRequest,
                selection.ProviderId,
                selection.ModelId,
                capError,
                latencyMs: 0);
        }

        var primaryResult = await InvokeSingleAsync(primaryAdapter, effectiveRequest, cancellationToken).ConfigureAwait(false);
        if (primaryResult.Succeeded || primaryResult.Error?.Kind == NovaProviderErrorKind.Cancelled || cancellationToken.IsCancellationRequested)
        {
            return primaryResult;
        }

        var fallbackSelection = ResolveExplicitFallback(selection, primaryCaps);
        if (fallbackSelection is null)
        {
            return primaryResult;
        }

        if (!TryGetAdapter(fallbackSelection.ProviderId, out var fallbackAdapter))
        {
            return primaryResult;
        }

        var fallbackCaps = GetModelCapabilities(fallbackSelection.ProviderId, fallbackSelection.ModelId);
        if (selection.FallbackPolicy == FallbackPolicyKind.SamePrivacyTierOnly &&
            fallbackCaps.IsLocalOnly != primaryCaps.IsLocalOnly)
        {
            return primaryResult;
        }

        var fallbackCapError = ProviderModelCatalog.ValidateRequirements(
            fallbackCaps,
            effectiveRequest.RequiredFeatures,
            effectiveRequest.Stream,
            effectiveRequest.AvailableToolNames,
            effectiveRequest.RequestId);
        if (fallbackCapError is not null)
        {
            return primaryResult;
        }

        var fallbackRequest = effectiveRequest with { Selection = fallbackSelection };
        var fallbackResult = await InvokeSingleAsync(fallbackAdapter, fallbackRequest, cancellationToken).ConfigureAwait(false);
        if (fallbackResult.Error?.Kind == NovaProviderErrorKind.Cancelled)
        {
            return fallbackResult;
        }

        if (fallbackResult.Succeeded)
        {
            return fallbackResult with
            {
                UsedFallback = true,
                OriginalProviderId = selection.ProviderId,
            };
        }

        return primaryResult;
    }

    public async IAsyncEnumerable<StreamingEvent> StreamRouteAsync(
        IntelligenceRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var selection = SelectProvider(request);
        var effectiveRequest = request with { Selection = selection, Stream = true };
        long seq = 0;

        var validation = effectiveRequest.Validate();
        if (!validation.IsValid)
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                effectiveRequest.RequestId,
                effectiveRequest.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ValidationFailed,
                    "ValidationFailed",
                    string.Join(" ", validation.Errors),
                    retryable: false,
                    providerId: selection.ProviderId,
                    modelId: selection.ModelId,
                    requestId: effectiveRequest.RequestId),
                ProviderId: selection.ProviderId,
                ModelId: selection.ModelId);
            yield break;
        }

        if (!TryGetAdapter(selection.ProviderId, out var primaryAdapter))
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                effectiveRequest.RequestId,
                effectiveRequest.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ModelNotFound,
                    "ProviderNotRegistered",
                    $"Provider '{selection.ProviderId}' is not registered in the unified router.",
                    retryable: false,
                    providerId: selection.ProviderId,
                    modelId: selection.ModelId,
                    requestId: effectiveRequest.RequestId),
                ProviderId: selection.ProviderId,
                ModelId: selection.ModelId);
            yield break;
        }

        var primaryCaps = GetModelCapabilities(selection.ProviderId, selection.ModelId);
        var capError = ProviderModelCatalog.ValidateRequirements(
            primaryCaps,
            effectiveRequest.RequiredFeatures,
            streamRequested: true,
            effectiveRequest.AvailableToolNames,
            effectiveRequest.RequestId);
        if (capError is not null)
        {
            yield return new StreamingEvent(
                StreamingEventKind.Error,
                effectiveRequest.RequestId,
                effectiveRequest.ConversationId,
                seq,
                DateTimeOffset.UtcNow,
                Error: capError,
                ProviderId: selection.ProviderId,
                ModelId: selection.ModelId);
            yield break;
        }

        bool emittedContent = false;
        bool sawTerminal = false;
        IntelligenceError? deferredError = null;
        var candidates = new List<(IIntelligenceProviderAdapter Adapter, ProviderSelection Selection)>
        {
            (primaryAdapter, selection),
        };

        var fallbackSelection = ResolveExplicitFallback(selection, primaryCaps);
        if (fallbackSelection is not null && TryGetAdapter(fallbackSelection.ProviderId, out var fallbackAdapter))
        {
            var fbCaps = GetModelCapabilities(fallbackSelection.ProviderId, fallbackSelection.ModelId);
            bool privacyOk = selection.FallbackPolicy != FallbackPolicyKind.SamePrivacyTierOnly ||
                             fbCaps.IsLocalOnly == primaryCaps.IsLocalOnly;
            if (privacyOk &&
                ProviderModelCatalog.ValidateRequirements(fbCaps, effectiveRequest.RequiredFeatures, true, effectiveRequest.AvailableToolNames, effectiveRequest.RequestId) is null)
            {
                candidates.Add((fallbackAdapter, fallbackSelection));
            }
        }

        for (int idx = 0; idx < candidates.Count; idx++)
        {
            var (adapter, activeSelection) = candidates[idx];
            var candidateRequest = effectiveRequest with { Selection = activeSelection };
            bool isLastCandidate = idx == candidates.Count - 1;
            using var timeoutCts = candidateRequest.EffectiveTimeoutPolicy.CreateLinkedTimeoutSource(cancellationToken);

            IAsyncEnumerator<StreamingEvent>? enumerator = null;
            bool failedBeforeContent = false;

            try
            {
                enumerator = adapter.StreamAsync(candidateRequest, timeoutCts.Token).GetAsyncEnumerator(timeoutCts.Token);
                while (true)
                {
                    bool moved;
                    StreamingEvent? current = null;
                    try
                    {
                        moved = await enumerator.MoveNextAsync().ConfigureAwait(false);
                        if (moved) current = enumerator.Current;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        if (!sawTerminal)
                        {
                            sawTerminal = true;
                            deferredError = IntelligenceError.CreateSafe(
                                NovaProviderErrorKind.Cancelled,
                                "Cancelled",
                                $"{activeSelection.ProviderId} stream was cancelled by the caller.",
                                retryable: false,
                                providerId: activeSelection.ProviderId,
                                modelId: activeSelection.ModelId,
                                requestId: candidateRequest.RequestId);
                        }
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        deferredError = IntelligenceError.CreateSafe(
                            NovaProviderErrorKind.Timeout,
                            "Timeout",
                            $"{activeSelection.ProviderId} stream timed out.",
                            retryable: true,
                            providerId: activeSelection.ProviderId,
                            modelId: activeSelection.ModelId,
                            requestId: candidateRequest.RequestId);
                        if (!emittedContent && !isLastCandidate)
                        {
                            failedBeforeContent = true;
                        }
                        break;
                    }
                    catch (Exception ex)
                    {
                        deferredError = IntelligenceError.CreateSafe(
                            NovaProviderErrorKind.NetworkUnavailable,
                            "StreamError",
                            NovaSecretRedactor.Redact(ex.Message),
                            retryable: true,
                            providerId: activeSelection.ProviderId,
                            modelId: activeSelection.ModelId,
                            requestId: candidateRequest.RequestId);
                        if (!emittedContent && !isLastCandidate)
                        {
                            failedBeforeContent = true;
                        }
                        break;
                    }

                    if (!moved || current is null) break;

                    if (current.Kind is StreamingEventKind.TextDelta or StreamingEventKind.ToolCallRequested)
                    {
                        emittedContent = true;
                    }

                    if (current.Kind == StreamingEventKind.Error)
                    {
                        if (!emittedContent && !isLastCandidate && current.Error?.Kind != NovaProviderErrorKind.Cancelled)
                        {
                            failedBeforeContent = true;
                            break;
                        }
                        if (sawTerminal) continue;
                        sawTerminal = true;
                    }
                    else if (current.Kind is StreamingEventKind.Completed or StreamingEventKind.Cancelled)
                    {
                        if (sawTerminal) continue;
                        sawTerminal = true;
                    }

                    yield return current with
                    {
                        SequenceNumber = seq++,
                        ProviderId = current.ProviderId ?? activeSelection.ProviderId,
                        ModelId = current.ModelId ?? activeSelection.ModelId,
                    };

                    if (sawTerminal) break;
                }
            }
            finally
            {
                if (enumerator is not null)
                {
                    await enumerator.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (failedBeforeContent)
            {
                deferredError = null;
                continue;
            }

            if (deferredError is not null && !sawTerminal)
            {
                sawTerminal = true;
                var terminalKind = deferredError.Kind == NovaProviderErrorKind.Cancelled
                    ? StreamingEventKind.Cancelled
                    : StreamingEventKind.Error;
                yield return new StreamingEvent(
                    terminalKind,
                    effectiveRequest.RequestId,
                    effectiveRequest.ConversationId,
                    seq++,
                    DateTimeOffset.UtcNow,
                    Error: deferredError,
                    ProviderId: activeSelection.ProviderId,
                    ModelId: activeSelection.ModelId);
            }
            else if (!sawTerminal)
            {
                // Stream ended without an explicit Completed/Cancelled/Error terminal event — never mark as Completed.
                yield return new StreamingEvent(
                    StreamingEventKind.Error,
                    effectiveRequest.RequestId,
                    effectiveRequest.ConversationId,
                    seq++,
                    DateTimeOffset.UtcNow,
                    Error: IntelligenceError.CreateSafe(
                        NovaProviderErrorKind.InvalidResponse,
                        "IncompleteStream",
                        $"{activeSelection.ProviderId} stream ended before completion.",
                        retryable: true,
                        providerId: activeSelection.ProviderId,
                        modelId: activeSelection.ModelId,
                        requestId: effectiveRequest.RequestId),
                    ProviderId: activeSelection.ProviderId,
                    ModelId: activeSelection.ModelId);
            }

            yield break;
        }
    }

    private static ProviderSelection? ResolveExplicitFallback(ProviderSelection primary, ModelCapabilities primaryCaps)
    {
        if (primary.FallbackPolicy == FallbackPolicyKind.None)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(primary.FallbackProviderId) || string.IsNullOrWhiteSpace(primary.FallbackModelId))
        {
            return null;
        }

        if (string.Equals(primary.FallbackProviderId.Trim(), primary.ProviderId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Never silently jump from a local-only provider to a cloud provider unless policy is ExplicitConfiguredOnly
        if (primary.FallbackPolicy == FallbackPolicyKind.SamePrivacyTierOnly && primaryCaps.IsLocalOnly)
        {
            var fbCaps = ProviderModelCatalog.Resolve(primary.FallbackProviderId, primary.FallbackModelId);
            if (!fbCaps.IsLocalOnly) return null;
        }

        return new ProviderSelection(
            ProviderId: primary.FallbackProviderId.Trim(),
            ModelId: primary.FallbackModelId.Trim(),
            FallbackPolicy: FallbackPolicyKind.None,
            AllowImplicitFallback: false);
    }

    private static async Task<IntelligenceResponse> InvokeSingleAsync(
        IIntelligenceProviderAdapter adapter,
        IntelligenceRequest request,
        CancellationToken externalCancellationToken)
    {
        var sw = Stopwatch.StartNew();
        using var timeoutCts = request.EffectiveTimeoutPolicy.CreateLinkedTimeoutSource(externalCancellationToken);
        try
        {
            return await adapter.InvokeAsync(request, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (externalCancellationToken.IsCancellationRequested)
        {
            return ProviderAdapterHelpers.CancelledResponse(request, adapter.ProviderId, request.Selection.ModelId, sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            return ProviderAdapterHelpers.TimeoutResponse(request, adapter.ProviderId, request.Selection.ModelId, sw.ElapsedMilliseconds);
        }
        catch (HttpRequestException ex)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                adapter.ProviderId,
                request.Selection.ModelId,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.NetworkUnavailable,
                    "NetworkUnavailable",
                    $"{adapter.ProviderId} could not be reached: {ex.Message}",
                    retryable: true,
                    providerId: adapter.ProviderId,
                    modelId: request.Selection.ModelId,
                    requestId: request.RequestId),
                sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            return ProviderAdapterHelpers.ErrorResponse(
                request,
                adapter.ProviderId,
                request.Selection.ModelId,
                IntelligenceError.CreateSafe(
                    NovaProviderErrorKind.ServerError,
                    "AdapterException",
                    $"{adapter.ProviderId} request failed: {ex.Message}",
                    retryable: false,
                    providerId: adapter.ProviderId,
                    modelId: request.Selection.ModelId,
                    requestId: request.RequestId),
                sw.ElapsedMilliseconds);
        }
    }
}
