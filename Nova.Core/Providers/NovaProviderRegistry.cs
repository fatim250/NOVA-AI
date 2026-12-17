using System;
using System.Collections.Generic;
using System.Net;
using Nova.Core.Security;

namespace Nova.Core.Providers;

public enum NovaProviderErrorKind
{
    None,
    MissingKey,
    InvalidKey,
    ModelNotFound,
    QuotaOrRateLimit,
    Timeout,
    NetworkUnavailable,
    ServerError,
}

public sealed record NovaProviderPreset(
    string Id,
    string DisplayName,
    string DefaultModel,
    string DefaultEndpoint,
    bool RequiresApiKey,
    bool SupportsLiveVoice);

/// <summary>
/// Canonical AI provider catalog, model hygiene, HTTPS endpoint validation, and redacted error classifier.
/// </summary>
public static class NovaProviderRegistry
{
    public const string DefaultGeminiModel = "gemini-4-hydrogen";
    public const string DefaultGeminiLiveModel = "gemini-4-live";

    public static IReadOnlyList<NovaProviderPreset> Presets { get; } = new[]
    {
        new NovaProviderPreset("Gemini", "Google Gemini", "gemini-4-hydrogen", "https://generativelanguage.googleapis.com", true, true),
        new NovaProviderPreset("OpenAI", "OpenAI", "gpt-4o-mini", "https://api.openai.com/v1", true, false),
        new NovaProviderPreset("Anthropic", "Anthropic Claude", "claude-3-5-haiku-latest", "https://api.anthropic.com/v1", true, false),
        new NovaProviderPreset("DeepSeek", "DeepSeek", "deepseek-chat", "https://api.deepseek.com/v1", true, false),
        new NovaProviderPreset("OpenRouter", "OpenRouter", "google/gemini-2.5-flash", "https://openrouter.ai/api/v1", true, false),
        new NovaProviderPreset("Ollama", "Ollama (Local)", "llama3.2:1b", "http://127.0.0.1:11434", false, false),
    };

    private static readonly HashSet<string> DeprecatedGeminiModels = new(StringComparer.OrdinalIgnoreCase)
    {
        "gemini-1.5-flash",
        "gemini-1.5-pro",
        "gemini-pro",
        "gemini-2.0-flash",
        "gemini-2.0-pro",
        "gemini-2.0-flash-thinking",
        "gemini-3.1-flash-lite",
        "gemini-3.8-live",
    };

    public static bool IsDeprecatedGeminiModel(string? modelName) =>
        !string.IsNullOrWhiteSpace(modelName) && DeprecatedGeminiModels.Contains(modelName.Trim());

    public static string NormalizeGeminiModel(string? modelName, bool live = false)
    {
        if (string.IsNullOrWhiteSpace(modelName) || IsDeprecatedGeminiModel(modelName))
        {
            return live ? DefaultGeminiLiveModel : DefaultGeminiModel;
        }
        return modelName.Trim();
    }

    public static bool IsAllowedEndpointUrl(string? url, bool allowLoopbackHttp = true)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme == Uri.UriSchemeHttps) return true;
        if (allowLoopbackHttp && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback) return true;
        return false;
    }

    public static (NovaProviderErrorKind Kind, string UserMessage) ClassifyHttpError(
        string provider,
        HttpStatusCode? statusCode,
        string? rawDetail)
    {
        var safeDetail = NovaSecretRedactor.Redact(rawDetail ?? string.Empty);
        if (statusCode is null)
        {
            return (NovaProviderErrorKind.NetworkUnavailable, $"{provider} could not be reached. Check internet connection or switch to local/offline mode.");
        }

        return statusCode.Value switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                (NovaProviderErrorKind.InvalidKey, $"{provider} rejected the API key ({(int)statusCode.Value}). Re-save a valid key in Settings."),
            HttpStatusCode.NotFound =>
                (NovaProviderErrorKind.ModelNotFound, $"{provider} model or endpoint was not found (404). Refresh the model list."),
            HttpStatusCode.TooManyRequests =>
                (NovaProviderErrorKind.QuotaOrRateLimit, $"{provider} rate limit reached (429). NOVA can fall back or retry shortly."),
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout =>
                (NovaProviderErrorKind.Timeout, $"{provider} timed out waiting for a response."),
            _ when (int)statusCode.Value >= 500 =>
                (NovaProviderErrorKind.ServerError, $"{provider} returned server error {(int)statusCode.Value}. {safeDetail}".Trim()),
            _ =>
                (NovaProviderErrorKind.ServerError, $"{provider} returned HTTP {(int)statusCode.Value}. {safeDetail}".Trim()),
        };
    }
}
