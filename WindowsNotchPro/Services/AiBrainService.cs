using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotchPro.Services;

public sealed record ChatBubble(
    string Role, // "user" | "assistant" | "tool"
    string Text,
    DateTimeOffset Timestamp)
{
    public bool IsUser => Role == "user";
    public bool IsTool => Role == "tool";
    public string TimeLabel => Timestamp.ToString("HH:mm");
}

public sealed class AiBrainService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(35) };

    private readonly SettingsService _settings;
    private readonly List<ChatBubble> _history = new();
    private const int MaxHistory = 16;

    public IReadOnlyList<ChatBubble> History => _history;

    public AiBrainService(SettingsService settings)
    {
        _settings = settings;
    }

    public long LastLatencyMs { get; private set; }
    public string LastActiveProvider { get; private set; } = "None";

    public bool IsConfigured
    {
        get
        {
            var provider = _settings.Current.AiProvider;
            if (provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase)) return true;
            if (provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase) ||
                provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase) ||
                provider.Equals("Anthropic", StringComparison.OrdinalIgnoreCase) ||
                provider.Equals("DeepSeek", StringComparison.OrdinalIgnoreCase) ||
                provider.Equals("OpenRouter", StringComparison.OrdinalIgnoreCase))
            {
                return !string.IsNullOrWhiteSpace(_settings.GetApiKeyForProvider(provider));
            }
            return false;
        }
    }

    public string ProviderBadge
    {
        get
        {
            var p = _settings.Current.AiProvider;
            if (!IsConfigured) return "Local Mode";
            return $"{p} · {_settings.Current.AiModel}";
        }
    }

    public void ClearHistory() => _history.Clear();

    public void AppendExternalTurn(string userText, string assistantReply)
    {
        AddHistory("user", userText);
        AddHistory("assistant", assistantReply);
    }

    public async Task<(bool Ok, string Reply, string? ToolTrace)> AskAsync(
        string prompt,
        Func<string, JsonElement, Task<string>> executeTool,
        CancellationToken ct = default)
    {
        AddHistory("user", prompt);

        var primaryProvider = _settings.Current.AiProvider;
        var primaryModel = _settings.Current.AiModel;
        var sw = Stopwatch.StartNew();

        try
        {
            var (reply, trace) = await InvokeProviderAsync(primaryProvider, primaryModel, prompt, executeTool, ct);
            LastLatencyMs = sw.ElapsedMilliseconds;
            LastActiveProvider = primaryProvider;
            AddHistory("assistant", reply);
            return (true, reply, trace);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception primaryEx)
        {
            var fallbackProvider = _settings.Current.FallbackAiProvider;
            var fallbackModel = _settings.Current.FallbackAiModel;
            if (!string.IsNullOrWhiteSpace(fallbackProvider) &&
                !fallbackProvider.Equals("None", StringComparison.OrdinalIgnoreCase) &&
                !fallbackProvider.Equals(primaryProvider, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var fbSw = Stopwatch.StartNew();
                    var (fbReply, fbTrace) = await InvokeProviderAsync(fallbackProvider, fallbackModel, prompt, executeTool, ct);
                    LastLatencyMs = fbSw.ElapsedMilliseconds;
                    LastActiveProvider = fallbackProvider;
                    AuditLogger.Instance.Log("ai", "fallback_used", "allowed",
                        $"Primary {primaryProvider} failed; routed to fallback {fallbackProvider}.");
                    AddHistory("assistant", fbReply);
                    return (true, fbReply, fbTrace);
                }
                catch
                {
                    // Fall through to redacted error reporting
                }
            }

            var safeErr = NovaAuditRedactor.Redact($"AI request failed ({primaryProvider}): {primaryEx.Message}");
            AuditLogger.Instance.Log("ai", "request_failed", "warning", safeErr);
            AddHistory("assistant", safeErr);
            return (false, safeErr, null);
        }
    }

    public static IReadOnlyList<string> SupportedProviders { get; } = new[]
    {
        "Gemini",
        "OpenAI",
        "Anthropic",
        "DeepSeek",
        "OpenRouter",
        "Ollama",
    };

    private static readonly HashSet<string> DeprecatedGeminiModels = new(StringComparer.OrdinalIgnoreCase)
    {
        "gemini-1.5-flash",
        "gemini-1.5-pro",
        "gemini-pro",
        "gemini-2.0-flash",
        "gemini-2.0-pro",
        "gemini-2.0-flash-thinking",
    };

    private static readonly HashSet<string> Gemini4Models = new(StringComparer.OrdinalIgnoreCase)
    {
        "gemini-4-hydrogen",
        "gemini-4-neon",
        "gemini-4-argon",
        "gemini-4-carbon",
    };

    public static bool IsDeprecatedGeminiModel(string? model)
    {
        var m = (model ?? string.Empty).Trim();
        if (m.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) m = m[7..];
        if (string.IsNullOrEmpty(m)) return false;
        if (Nova.Core.Providers.NovaProviderRegistry.IsDeprecatedGeminiModel(m)) return true;
        if (DeprecatedGeminiModels.Contains(m)) return true;
        return m.StartsWith("gemini-1.0", StringComparison.OrdinalIgnoreCase) ||
               m.StartsWith("gemini-1.5-", StringComparison.OrdinalIgnoreCase) ||
               m.StartsWith("gemini-2.0-", StringComparison.OrdinalIgnoreCase) ||
               m.Equals("gemini-pro", StringComparison.OrdinalIgnoreCase) ||
               m.StartsWith("gemini-pro-", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> GetDefaultModelsForProvider(string provider) =>
        (provider ?? "Gemini").Trim().ToLowerInvariant() switch
        {
            "gemini" => new[] { "gemini-4-hydrogen", "gemini-3.5-flash-lite" },
            "openai" => new[] { "gpt-4o-mini", "gpt-4.1-mini", "gpt-4.1" },
            "anthropic" => new[] { "claude-3-5-haiku-latest", "claude-3-7-sonnet-latest" },
            "deepseek" => new[] { "deepseek-chat", "deepseek-reasoner" },
            "openrouter" => new[] { "google/gemini-2.5-flash", "anthropic/claude-3.5-haiku", "openai/gpt-4o-mini" },
            "ollama" => new[] { "llama3.2:3b", "qwen2.5:3b", "phi3:mini" },
            _ => new[] { "gemini-4-hydrogen", "gemini-3.5-flash-lite" },
        };

    public static string ClassifyHttpError(string providerLabel, int statusCode, string responseBody, string model)
    {
        var lower = (responseBody ?? string.Empty).ToLowerInvariant();
        if (statusCode is 401 or 403 || lower.Contains("api_key_invalid") || lower.Contains("api key not valid") || lower.Contains("permission_denied"))
        {
            return $"Invalid or unauthorized {providerLabel} API key (HTTP {statusCode}). Check your key and save again.";
        }
        if (statusCode == 404 || lower.Contains("not_found") || lower.Contains("model_not_found") || lower.Contains("is not found"))
        {
            return $"{providerLabel} model '{model}' is unavailable or unsupported (HTTP 404). Pick an active model such as gemini-4-hydrogen.";
        }
        if (statusCode == 429 || lower.Contains("resource_exhausted") || lower.Contains("quota") || lower.Contains("rate limit"))
        {
            return $"{providerLabel} quota or rate limit exceeded (HTTP 429). Wait briefly or switch to gemini-3.5-flash-lite.";
        }
        if (statusCode >= 500)
        {
            return $"{providerLabel} service temporarily unavailable (HTTP {statusCode}). Retry shortly.";
        }
        return NovaAuditRedactor.Redact($"{providerLabel} request failed (HTTP {statusCode}).");
    }

    public async Task<(bool Ok, List<string> Models, string Message)> ListGeminiModelsAsync(CancellationToken ct = default)
    {
        var defaults = new List<string> { "gemini-4-hydrogen", "gemini-3.5-flash-lite" };
        var apiKey = _settings.GetApiKeyForProvider("Gemini");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, defaults, "Google Gemini API key is not configured. Showing default models.");
        }

        try
        {
            const string url = "https://generativelanguage.googleapis.com/v1beta/models?pageSize=50";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
            using var resp = await Http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return (false, defaults, ClassifyHttpError("Google Gemini", (int)resp.StatusCode, body, string.Empty));
            }

            using var doc = JsonDocument.Parse(body);
            var merged = new List<string>(defaults);
            if (doc.RootElement.TryGetProperty("models", out var modelsEl) && modelsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in modelsEl.EnumerateArray())
                {
                    if (!item.TryGetProperty("name", out var nameEl)) continue;
                    var name = (nameEl.GetString() ?? string.Empty).Trim();
                    if (name.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) name = name[7..];
                    if (string.IsNullOrWhiteSpace(name) || !name.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsDeprecatedGeminiModel(name)) continue;
                    var lower = name.ToLowerInvariant();
                    if (lower.Contains("embedding") || lower.Contains("image") || lower.Contains("tts") ||
                        lower.Contains("transcribe") || lower.Contains("live") || lower.Contains("omni") ||
                        lower.Contains("vision") || lower.Contains("nano-banana") || lower.Contains("aqa"))
                    {
                        continue;
                    }
                    if (item.TryGetProperty("supportedGenerationMethods", out var methodsEl) && methodsEl.ValueKind == JsonValueKind.Array)
                    {
                        bool supportsGen = false;
                        foreach (var m in methodsEl.EnumerateArray())
                        {
                            if (string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase))
                            {
                                supportsGen = true;
                                break;
                            }
                        }
                        if (!supportsGen) continue;
                    }
                    if (!merged.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        merged.Add(name);
                    }
                    if (merged.Count >= 18) break;
                }
            }
            return (true, merged, $"Loaded {merged.Count} Google Gemini models.");
        }
        catch (TaskCanceledException)
        {
            return (false, defaults, "Network timeout while listing Google Gemini models. Showing defaults.");
        }
        catch (HttpRequestException)
        {
            return (false, defaults, "Network error reaching Google Gemini API. Check your internet connection.");
        }
        catch (Exception ex)
        {
            return (false, defaults, NovaAuditRedactor.Redact(ex.Message));
        }
    }

    public async Task<(bool Ok, long LatencyMs, string Message)> TestConnectionAsync(string provider, string model, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var (reply, _) = await InvokeProviderAsync(
                provider,
                model,
                "Reply with OK.",
                (_, _) => Task.FromResult("noop"),
                ct);
            sw.Stop();
            LastLatencyMs = sw.ElapsedMilliseconds;
            var preview = string.IsNullOrWhiteSpace(reply) ? "OK" : (reply.Length > 36 ? reply[..36] : reply);
            return (true, sw.ElapsedMilliseconds, $"Connected ({sw.ElapsedMilliseconds} ms · {preview})");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return (false, 0, $"{provider} connection test cancelled.");
        }
        catch (TaskCanceledException)
        {
            return (false, 0, $"Network timeout reaching {provider}. Check your internet connection.");
        }
        catch (HttpRequestException)
        {
            return (false, 0, $"Network error reaching {provider}. Check your connection or endpoint.");
        }
        catch (Exception ex)
        {
            return (false, 0, NovaAuditRedactor.Redact(ex.Message));
        }
    }

    private Task<(string Reply, string? ToolTrace)> InvokeProviderAsync(
        string provider,
        string model,
        string prompt,
        Func<string, JsonElement, Task<string>> executeTool,
        CancellationToken ct = default)
    {
        return (provider ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "gemini" => CallGeminiAsync(prompt, executeTool, model, ct),
            "openai" => CallOpenAiCompatibleAsync("OpenAI", "https://api.openai.com/v1/chat/completions", model, prompt, executeTool, ct),
            "deepseek" => CallOpenAiCompatibleAsync("DeepSeek", "https://api.deepseek.com/v1/chat/completions", string.IsNullOrWhiteSpace(model) ? "deepseek-chat" : model, prompt, executeTool, ct),
            "openrouter" => CallOpenAiCompatibleAsync("OpenRouter", "https://openrouter.ai/api/v1/chat/completions", string.IsNullOrWhiteSpace(model) ? "google/gemini-2.5-flash" : model, prompt, executeTool, ct),
            "anthropic" => CallAnthropicAsync(model, prompt, executeTool, ct),
            "ollama" => CallOllamaAsync(prompt, model, ct),
            _ => Task.FromResult(($"Unsupported AI provider '{provider}'. Configure Google Gemini, OpenAI, Anthropic, DeepSeek, OpenRouter, or Ollama in Settings.", (string?)null))
        };
    }

    private string BuildSystemPrompt() =>
        $"You are {_settings.Current.AssistantName}, an ultra-fast, concise native Windows Dynamic Island AI assistant. " +
        "Keep answers crisp (1-3 sentences unless asked for detail) because they appear in a compact top-screen notch. " +
        "When the user wants to control their PC (open/close apps, create/rename/delete folders, change volume, control media, check CPU/RAM/battery, set focus timer, toggle keep-awake, search the web, or lock PC), call the appropriate tool.";

    private async Task<(string Reply, string? ToolTrace)> CallGeminiAsync(
        string prompt,
        Func<string, JsonElement, Task<string>> executeTool,
        string? modelOverride = null,
        CancellationToken ct = default)
    {
        var apiKey = _settings.GetApiKeyForProvider("Gemini");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Gemini API key is missing.");
        }

        var rawModel = !string.IsNullOrWhiteSpace(modelOverride) ? modelOverride : _settings.Current.AiModel;
        var model = string.IsNullOrWhiteSpace(rawModel) ? "gemini-4-hydrogen" : rawModel.Trim();
        if (model.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) model = model[7..];
        if (IsDeprecatedGeminiModel(model))
        {
            throw new InvalidOperationException($"Google Gemini model '{model}' is deprecated or unsupported. Choose gemini-4-hydrogen or gemini-3.5-flash-lite.");
        }
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

        var contents = _history
            .Where(h => h.Role is "user" or "assistant")
            .TakeLast(10)
            .Select(h => new Dictionary<string, object>
            {
                ["role"] = h.Role == "user" ? "user" : "model",
                ["parts"] = new object[] { new Dictionary<string, object> { ["text"] = h.Text } }
            })
            .ToList();
        if (contents.Count == 0 || !string.Equals(contents[^1]["role"]?.ToString(), "user", StringComparison.Ordinal))
        {
            contents.Add(new Dictionary<string, object>
            {
                ["role"] = "user",
                ["parts"] = new object[] { new Dictionary<string, object> { ["text"] = prompt } }
            });
        }

        var tools = SystemControlService.BuildGeminiToolDeclarations();

        var payload = new Dictionary<string, object>
        {
            ["system_instruction"] = new { parts = new[] { new { text = BuildSystemPrompt() } } },
            ["contents"] = contents,
            ["tools"] = tools,
        };
        if (!Gemini4Models.Contains(model))
        {
            payload["generationConfig"] = new { maxOutputTokens = 360 };
        }

        using var doc = await PostJsonAsync(url, payload, bearerToken: null, providerLabel: "Google Gemini", model: model, apiKeyHeaderName: "x-goog-api-key", apiKeyHeaderValue: apiKey, ct: ct);
        var (text, fnName, fnArgs) = ParseGeminiResponse(doc.RootElement);

        if (!string.IsNullOrEmpty(fnName))
        {
            string toolResult = await executeTool(fnName, fnArgs);
            string trace = $"Tool: {fnName} -> {toolResult}";

            // Send function response back for a natural final answer
            contents.Add(new Dictionary<string, object>
            {
                ["role"] = "model",
                ["parts"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["functionCall"] = new Dictionary<string, object>
                        {
                            ["name"] = fnName,
                            ["args"] = JsonSerializer.Deserialize<object>(fnArgs.GetRawText()) ?? new { }
                        }
                    }
                }
            });
            contents.Add(new Dictionary<string, object>
            {
                ["role"] = "user",
                ["parts"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["functionResponse"] = new Dictionary<string, object>
                        {
                            ["name"] = fnName,
                            ["response"] = new Dictionary<string, object> { ["result"] = toolResult }
                        }
                    }
                }
            });

            var followUpPayload = new Dictionary<string, object>
            {
                ["system_instruction"] = new { parts = new[] { new { text = BuildSystemPrompt() } } },
                ["contents"] = contents,
            };
            if (!Gemini4Models.Contains(model))
            {
                followUpPayload["generationConfig"] = new { maxOutputTokens = 240 };
            }

            using var followDoc = await PostJsonAsync(url, followUpPayload, bearerToken: null, providerLabel: "Google Gemini", model: model, apiKeyHeaderName: "x-goog-api-key", apiKeyHeaderValue: apiKey, ct: ct);
            var (finalText, _, _) = ParseGeminiResponse(followDoc.RootElement);
            return (string.IsNullOrWhiteSpace(finalText) ? toolResult : finalText, trace);
        }

        return (string.IsNullOrWhiteSpace(text) ? "No response from Gemini." : text, null);
    }

    private async Task<(string Reply, string? ToolTrace)> CallOllamaAsync(string prompt, string? modelOverride = null, CancellationToken ct = default)
    {
        var baseUrl = string.IsNullOrWhiteSpace(_settings.Current.OllamaEndpoint)
            ? "http://127.0.0.1:11434"
            : _settings.Current.OllamaEndpoint.Trim().TrimEnd('/');
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            !(uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Ollama endpoint must be a local loopback URL (127.0.0.1 or localhost).");
        }
        var url = $"{uri.Scheme}://{uri.Authority}/api/chat";
        var rawModel = !string.IsNullOrWhiteSpace(modelOverride) ? modelOverride : _settings.Current.AiModel;
        var model = string.IsNullOrWhiteSpace(rawModel) ? "llama3.2:3b" : rawModel.Trim();

        var messages = new List<object>
        {
            new
            {
                role = "system",
                content = BuildSystemPrompt() + " Note: PC-control tool calling is not supported on Ollama in this build; do not claim you performed system actions."
            }
        };
        var recent = _history.Where(x => x.Role is "user" or "assistant").TakeLast(10).ToList();
        foreach (var h in recent)
        {
            messages.Add(new { role = h.Role, content = h.Text });
        }
        if (recent.Count == 0 || !string.Equals(recent[^1].Role, "user", StringComparison.Ordinal))
        {
            messages.Add(new { role = "user", content = prompt });
        }

        var payload = new
        {
            model,
            messages,
            stream = false
        };

        using var doc = await PostJsonAsync(url, payload, bearerToken: null, providerLabel: "Ollama", model: model, ct: ct);
        if (doc.RootElement.TryGetProperty("message", out var msg) &&
            msg.TryGetProperty("content", out var content))
        {
            return (content.GetString()?.Trim() ?? "Empty response from Ollama.", "Capability note: Ollama runs in text-only mode (tool calling unsupported).");
        }
        return ("No response from Ollama.", "Capability note: Ollama runs in text-only mode (tool calling unsupported).");
    }

    private async Task<(string Reply, string? ToolTrace)> CallOpenAiCompatibleAsync(
        string providerName,
        string endpointUrl,
        string model,
        string prompt,
        Func<string, JsonElement, Task<string>> executeTool,
        CancellationToken ct = default)
    {
        var apiKey = _settings.GetApiKeyForProvider(providerName);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException($"{providerName} API key is missing.");
        }

        if (!Nova.Core.Providers.NovaProviderRegistry.IsAllowedEndpointUrl(endpointUrl))
        {
            throw new InvalidOperationException($"{providerName} endpoint URL rejected by HTTPS security policy.");
        }

        var chosenModel = string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model.Trim();
        var messages = new List<object>
        {
            new { role = "system", content = BuildSystemPrompt() }
        };
        var recent = _history.Where(x => x.Role is "user" or "assistant").TakeLast(10).ToList();
        foreach (var h in recent)
        {
            messages.Add(new { role = h.Role, content = h.Text });
        }
        if (recent.Count == 0 || !string.Equals(recent[^1].Role, "user", StringComparison.Ordinal))
        {
            messages.Add(new { role = "user", content = prompt });
        }

        var tools = BuildOpenAiTools();
        var toolTraces = new List<string>();

        for (int round = 0; round < 2; round++)
        {
            var payload = new Dictionary<string, object>
            {
                ["model"] = chosenModel,
                ["messages"] = messages,
                ["tools"] = tools,
                ["tool_choice"] = "auto",
                ["temperature"] = 0.4,
                ["max_tokens"] = 360,
            };

            using var doc = await PostJsonAsync(endpointUrl, payload, bearerToken: apiKey, providerLabel: providerName, model: chosenModel, ct: ct);
            if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
            {
                return ($"No response from {providerName}.", toolTraces.Count > 0 ? string.Join(" | ", toolTraces) : null);
            }

            var msg = choices[0].GetProperty("message");
            if (msg.TryGetProperty("tool_calls", out var toolCalls) &&
                toolCalls.ValueKind == JsonValueKind.Array &&
                toolCalls.GetArrayLength() > 0)
            {
                var assistantCalls = new List<object>();
                var toolResults = new List<object>();

                foreach (var call in toolCalls.EnumerateArray())
                {
                    var callId = call.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                    if (!call.TryGetProperty("function", out var fn)) continue;
                    var fnName = fn.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                    var rawArgs = fn.TryGetProperty("arguments", out var aEl) ? aEl.GetString() ?? "{}" : "{}";
                    JsonElement parsedArgs;
                    try
                    {
                        using var argDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawArgs) ? "{}" : rawArgs);
                        parsedArgs = argDoc.RootElement.Clone();
                    }
                    catch
                    {
                        using var emptyDoc = JsonDocument.Parse("{}");
                        parsedArgs = emptyDoc.RootElement.Clone();
                    }

                    string toolResult = await executeTool(fnName, parsedArgs);
                    toolTraces.Add($"Tool: {fnName} -> {toolResult}");

                    assistantCalls.Add(new
                    {
                        id = callId,
                        type = "function",
                        function = new { name = fnName, arguments = rawArgs }
                    });
                    toolResults.Add(new
                    {
                        role = "tool",
                        tool_call_id = callId,
                        content = toolResult
                    });
                }

                if (assistantCalls.Count > 0)
                {
                    messages.Add(new
                    {
                        role = "assistant",
                        content = msg.TryGetProperty("content", out var cEl) && cEl.ValueKind == JsonValueKind.String ? cEl.GetString() : null,
                        tool_calls = assistantCalls
                    });
                    messages.AddRange(toolResults);
                    continue;
                }
            }

            if (msg.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
            {
                return (content.GetString()?.Trim() ?? "Done.", toolTraces.Count > 0 ? string.Join(" | ", toolTraces) : null);
            }
            return ($"Done.", toolTraces.Count > 0 ? string.Join(" | ", toolTraces) : null);
        }

        return (toolTraces.Count > 0 ? toolTraces[^1] : $"No final response from {providerName}.", toolTraces.Count > 0 ? string.Join(" | ", toolTraces) : null);
    }

    private async Task<(string Reply, string? ToolTrace)> CallAnthropicAsync(
        string model,
        string prompt,
        Func<string, JsonElement, Task<string>> executeTool,
        CancellationToken ct = default)
    {
        var apiKey = _settings.GetApiKeyForProvider("Anthropic");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Anthropic API key is missing.");
        }

        var chosenModel = string.IsNullOrWhiteSpace(model) ? "claude-3-5-haiku-latest" : model.Trim();
        var messages = new List<object>();
        var recent = _history.Where(x => x.Role is "user" or "assistant").TakeLast(10).ToList();
        foreach (var h in recent)
        {
            messages.Add(new { role = h.Role, content = h.Text });
        }
        if (recent.Count == 0 || !string.Equals(recent[^1].Role, "user", StringComparison.Ordinal))
        {
            messages.Add(new { role = "user", content = prompt });
        }

        var tools = BuildAnthropicTools();
        var toolTraces = new List<string>();

        for (int round = 0; round < 2; round++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
            req.Headers.Add("x-api-key", apiKey.Trim());
            req.Headers.Add("anthropic-version", "2023-06-01");
            req.Content = new StringContent(JsonSerializer.Serialize(new
            {
                model = chosenModel,
                max_tokens = 360,
                system = BuildSystemPrompt(),
                tools,
                messages,
            }), Encoding.UTF8, "application/json");

            using var resp = await Http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(ClassifyHttpError("Anthropic Claude", (int)resp.StatusCode, body, chosenModel));
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("content", out var blocks) || blocks.ValueKind != JsonValueKind.Array || blocks.GetArrayLength() == 0)
            {
                return ("No response from Anthropic.", toolTraces.Count > 0 ? string.Join(" | ", toolTraces) : null);
            }

            var assistantBlocks = new List<object>();
            var toolResultBlocks = new List<object>();
            var textSb = new StringBuilder();

            foreach (var block in blocks.EnumerateArray())
            {
                var blockType = block.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? string.Empty : string.Empty;
                if (blockType == "text" && block.TryGetProperty("text", out var txt))
                {
                    var s = txt.GetString() ?? string.Empty;
                    textSb.Append(s);
                    assistantBlocks.Add(new { type = "text", text = s });
                }
                else if (blockType == "tool_use")
                {
                    var id = block.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                    var fnName = block.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                    JsonElement fnArgs;
                    if (block.TryGetProperty("input", out var inEl))
                    {
                        fnArgs = inEl.Clone();
                    }
                    else
                    {
                        using var emptyDoc = JsonDocument.Parse("{}");
                        fnArgs = emptyDoc.RootElement.Clone();
                    }
                    assistantBlocks.Add(new
                    {
                        type = "tool_use",
                        id,
                        name = fnName,
                        input = JsonSerializer.Deserialize<object>(fnArgs.GetRawText()) ?? new { }
                    });

                    string toolResult = await executeTool(fnName, fnArgs);
                    toolTraces.Add($"Tool: {fnName} -> {toolResult}");
                    toolResultBlocks.Add(new
                    {
                        type = "tool_result",
                        tool_use_id = id,
                        content = toolResult
                    });
                }
            }

            if (toolResultBlocks.Count > 0)
            {
                messages.Add(new { role = "assistant", content = assistantBlocks });
                messages.Add(new { role = "user", content = toolResultBlocks });
                continue;
            }

            var replyText = textSb.ToString().Trim();
            return (string.IsNullOrWhiteSpace(replyText) ? "Done." : replyText, toolTraces.Count > 0 ? string.Join(" | ", toolTraces) : null);
        }

        return (toolTraces.Count > 0 ? toolTraces[^1] : "No final response from Anthropic.", toolTraces.Count > 0 ? string.Join(" | ", toolTraces) : null);
    }

    private static async Task<JsonDocument> PostJsonAsync(
        string url,
        object payload,
        string? bearerToken,
        string providerLabel,
        string model,
        string? apiKeyHeaderName = null,
        string? apiKeyHeaderValue = null,
        CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }
        if (!string.IsNullOrWhiteSpace(apiKeyHeaderName) && !string.IsNullOrWhiteSpace(apiKeyHeaderValue))
        {
            req.Headers.TryAddWithoutValidation(apiKeyHeaderName, apiKeyHeaderValue.Trim());
        }

        using var resp = await Http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(ClassifyHttpError(providerLabel, (int)resp.StatusCode, body, model));
        }
        return JsonDocument.Parse(body);
    }

    private static (string Text, string FnName, JsonElement FnArgs) ParseGeminiResponse(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
        {
            return (string.Empty, string.Empty, default);
        }

        var parts = candidates[0].GetProperty("content").GetProperty("parts");
        var textSb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("functionCall", out var fc))
            {
                var name = fc.GetProperty("name").GetString() ?? string.Empty;
                JsonElement args;
                if (fc.TryGetProperty("args", out var a))
                {
                    args = a.Clone();
                }
                else
                {
                    using var emptyDoc = JsonDocument.Parse("{}");
                    args = emptyDoc.RootElement.Clone();
                }
                return (textSb.ToString().Trim(), name, args);
            }
            if (part.TryGetProperty("text", out var t))
            {
                textSb.Append(t.GetString());
            }
        }
        return (textSb.ToString().Trim(), string.Empty, default);
    }

    private sealed record ToolSchemaSpec(string Name, string Description, object Parameters);

    private static IReadOnlyList<ToolSchemaSpec> CanonicalToolSchemas { get; } = new[]
    {
        new ToolSchemaSpec("open_app", "Open a Windows application by name", new { type = "object", properties = new { name = new { type = "string" } }, required = new[] { "name" } }),
        new ToolSchemaSpec("close_app", "Close a running non-critical application (requires Level-3 user approval)", new { type = "object", properties = new { name = new { type = "string" } }, required = new[] { "name" } }),
        new ToolSchemaSpec("focus_app", "Bring a running application window to the foreground by name", new { type = "object", properties = new { name = new { type = "string" } }, required = new[] { "name" } }),
        new ToolSchemaSpec("list_running_apps", "List currently open desktop applications and memory usage", new { type = "object", properties = new { } }),
        new ToolSchemaSpec("window_action", "Control windows: show_desktop, maximize, minimize, snap_left, snap_right, switch_window, task_view, close_active", new { type = "object", properties = new { action = new { type = "string" } }, required = new[] { "action" } }),
        new ToolSchemaSpec("set_volume", "Set master volume percentage (0-100)", new { type = "object", properties = new { percent = new { type = "integer" } }, required = new[] { "percent" } }),
        new ToolSchemaSpec("toggle_mute", "Mute or unmute Windows master audio", new { type = "object", properties = new { muted = new { type = "boolean" } }, required = new[] { "muted" } }),
        new ToolSchemaSpec("set_brightness", "Set display screen brightness percentage (5-100)", new { type = "object", properties = new { percent = new { type = "integer" } }, required = new[] { "percent" } }),
        new ToolSchemaSpec("media_control", "Control media: play_pause, next, previous, stop", new { type = "object", properties = new { action = new { type = "string" } }, required = new[] { "action" } }),
        new ToolSchemaSpec("open_settings", "Open a Windows Settings page", new { type = "object", properties = new { page = new { type = "string" } }, required = new[] { "page" } }),
        new ToolSchemaSpec("power_action", "System power: lock, sleep, shutdown, restart, cancel_shutdown, empty_recycle_bin (high-impact actions require Level-3 approval)", new { type = "object", properties = new { action = new { type = "string" } }, required = new[] { "action" } }),
        new ToolSchemaSpec("take_screenshot", "Capture a full-screen screenshot", new { type = "object", properties = new { } }),
        new ToolSchemaSpec("create_folder", "Create a folder in Desktop, Documents, or Downloads", new { type = "object", properties = new { name = new { type = "string" }, root = new { type = "string" } }, required = new[] { "name" } }),
        new ToolSchemaSpec("delete_folder", "Move a folder to Recycle Bin (requires Level-3 user approval)", new { type = "object", properties = new { name = new { type = "string" }, root = new { type = "string" } }, required = new[] { "name" } }),
        new ToolSchemaSpec("read_text_file", "Read a text file from Desktop, Documents, or Downloads", new { type = "object", properties = new { fileName = new { type = "string" }, root = new { type = "string" } }, required = new[] { "fileName" } }),
        new ToolSchemaSpec("write_text_file", "Create or overwrite a text file (requires Level-3 user approval)", new { type = "object", properties = new { fileName = new { type = "string" }, content = new { type = "string" }, root = new { type = "string" } }, required = new[] { "fileName", "content" } }),
        new ToolSchemaSpec("clipboard_action", "Read ('get') or write ('set' with text, Level-3 approval) the clipboard", new { type = "object", properties = new { action = new { type = "string" }, text = new { type = "string" } }, required = new[] { "action" } }),
        new ToolSchemaSpec("open_url", "Open an HTTP/HTTPS website URL in the default browser", new { type = "object", properties = new { url = new { type = "string" } }, required = new[] { "url" } }),
        new ToolSchemaSpec("web_search", "Open web search in browser", new { type = "object", properties = new { query = new { type = "string" } }, required = new[] { "query" } }),
        new ToolSchemaSpec("get_system_stats", "Read live CPU, RAM, and battery stats", new { type = "object", properties = new { } }),
        new ToolSchemaSpec("set_focus_timer", "Start focus timer in minutes", new { type = "object", properties = new { minutes = new { type = "integer" } }, required = new[] { "minutes" } }),
        new ToolSchemaSpec("set_keep_awake", "Toggle keep-awake", new { type = "object", properties = new { enabled = new { type = "boolean" } }, required = new[] { "enabled" } }),
        new ToolSchemaSpec("lock_pc", "Lock Windows workstation (requires Level-3 user approval)", new { type = "object", properties = new { } }),
    };

    private static object[] BuildOpenAiTools() =>
        CanonicalToolSchemas.Select(t => MakeOpenAiTool(t.Name, t.Description, t.Parameters)).ToArray();

    private static object[] BuildAnthropicTools() =>
        CanonicalToolSchemas.Select(t => (object)new { name = t.Name, description = t.Description, input_schema = t.Parameters }).ToArray();

    private static object MakeOpenAiTool(string name, string desc, object parameters) => new
    {
        type = "function",
        function = new { name, description = desc, parameters }
    };

    private void AddHistory(string role, string text)
    {
        _history.Add(new ChatBubble(role, text, DateTimeOffset.Now));
        while (_history.Count > MaxHistory)
        {
            _history.RemoveAt(0);
        }
    }
}
