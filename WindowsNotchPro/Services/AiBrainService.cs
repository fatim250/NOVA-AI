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
            var url = $"https://generativelanguage.googleapis.com/v1beta/models?pageSize=50&key={Uri.EscapeDataString(apiKey)}";
            using var resp = await Http.GetAsync(url, ct);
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
            "anthropic" => CallAnthropicAsync(model, prompt, ct),
            "ollama" => CallOllamaAsync(prompt, model, ct),
            _ => Task.FromResult(("AI provider is not configured. Open AI Provider Manager to configure Google Gemini, OpenAI, Anthropic, DeepSeek, OpenRouter, or Ollama.", (string?)null))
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
            new { role = "system", content = BuildSystemPrompt() }
        };
        foreach (var h in _history.Where(x => x.Role is "user" or "assistant").TakeLast(8))
        {
            messages.Add(new { role = h.Role, content = h.Text });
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
            return (content.GetString()?.Trim() ?? "Empty response from Ollama.", null);
        }
        return ("No response from Ollama.", null);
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

        var chosenModel = string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model.Trim();
        var payload = new
        {
            model = chosenModel,
            messages = new object[]
            {
                new { role = "system", content = BuildSystemPrompt() },
                new { role = "user", content = prompt },
            },
            temperature = 0.4,
            max_tokens = 360,
        };

        using var doc = await PostJsonAsync(endpointUrl, payload, bearerToken: apiKey, providerLabel: providerName, model: chosenModel, ct: ct);
        if (doc.RootElement.TryGetProperty("choices", out var choices) &&
            choices.GetArrayLength() > 0 &&
            choices[0].TryGetProperty("message", out var msg) &&
            msg.TryGetProperty("content", out var content))
        {
            return (content.GetString()?.Trim() ?? "Done.", null);
        }
        return ($"No response from {providerName}.", null);
    }

    private async Task<(string Reply, string? ToolTrace)> CallAnthropicAsync(string model, string prompt, CancellationToken ct = default)
    {
        var apiKey = _settings.GetApiKeyForProvider("Anthropic");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Anthropic API key is missing.");
        }

        var chosenModel = string.IsNullOrWhiteSpace(model) ? "claude-3-5-haiku-latest" : model.Trim();
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Content = new StringContent(JsonSerializer.Serialize(new
        {
            model = chosenModel,
            max_tokens = 360,
            system = BuildSystemPrompt(),
            messages = new[] { new { role = "user", content = prompt } },
        }), Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(ClassifyHttpError("Anthropic Claude", (int)resp.StatusCode, body, chosenModel));
        }
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("content", out var blocks) &&
            blocks.GetArrayLength() > 0 &&
            blocks[0].TryGetProperty("text", out var txt))
        {
            return (txt.GetString()?.Trim() ?? "Done.", null);
        }
        return ("No response from Anthropic.", null);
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
                var args = fc.TryGetProperty("args", out var a) ? a.Clone() : JsonDocument.Parse("{}").RootElement;
                return (textSb.ToString().Trim(), name, args);
            }
            if (part.TryGetProperty("text", out var t))
            {
                textSb.Append(t.GetString());
            }
        }
        return (textSb.ToString().Trim(), string.Empty, default);
    }

    private static object[] BuildGeminiTools() => new object[]
    {
        new
        {
            functionDeclarations = new object[]
            {
                new { name = "open_app", description = "Open a Windows application by name", parameters = new { type = "OBJECT", properties = new { name = new { type = "STRING" } }, required = new[] { "name" } } },
                new { name = "close_app", description = "Close a running non-critical Windows application", parameters = new { type = "OBJECT", properties = new { name = new { type = "STRING" } }, required = new[] { "name" } } },
                new { name = "create_folder", description = "Create a folder in Desktop, Documents, or Downloads", parameters = new { type = "OBJECT", properties = new { name = new { type = "STRING" }, root = new { type = "STRING" } }, required = new[] { "name" } } },
                new { name = "set_volume", description = "Set master Windows volume percentage 0 to 100", parameters = new { type = "OBJECT", properties = new { percent = new { type = "INTEGER" } }, required = new[] { "percent" } } },
                new { name = "media_control", description = "Control media playback: play_pause, next, previous, stop", parameters = new { type = "OBJECT", properties = new { action = new { type = "STRING" } }, required = new[] { "action" } } },
                new { name = "get_system_stats", description = "Get current CPU, RAM, and battery telemetry", parameters = new { type = "OBJECT", properties = new { } } },
                new { name = "set_focus_timer", description = "Start a Pomodoro focus timer in minutes", parameters = new { type = "OBJECT", properties = new { minutes = new { type = "INTEGER" } }, required = new[] { "minutes" } } },
                new { name = "set_keep_awake", description = "Enable or disable keep-awake mode", parameters = new { type = "OBJECT", properties = new { enabled = new { type = "BOOLEAN" } }, required = new[] { "enabled" } } },
                new { name = "web_search", description = "Open a web search in the default browser", parameters = new { type = "OBJECT", properties = new { query = new { type = "STRING" } }, required = new[] { "query" } } },
                new { name = "lock_pc", description = "Lock the Windows workstation immediately", parameters = new { type = "OBJECT", properties = new { } } }
            }
        }
    };

    private static object[] BuildOpenAiTools() => new object[]
    {
        MakeOpenAiTool("open_app", "Open a Windows application by name", new { type = "object", properties = new { name = new { type = "string" } }, required = new[] { "name" } }),
        MakeOpenAiTool("close_app", "Close a running non-critical application", new { type = "object", properties = new { name = new { type = "string" } }, required = new[] { "name" } }),
        MakeOpenAiTool("create_folder", "Create a folder in Desktop, Documents, or Downloads", new { type = "object", properties = new { name = new { type = "string" }, root = new { type = "string" } }, required = new[] { "name" } }),
        MakeOpenAiTool("set_volume", "Set master volume percentage (0-100)", new { type = "object", properties = new { percent = new { type = "integer" } }, required = new[] { "percent" } }),
        MakeOpenAiTool("media_control", "Control media: play_pause, next, previous, stop", new { type = "object", properties = new { action = new { type = "string" } }, required = new[] { "action" } }),
        MakeOpenAiTool("get_system_stats", "Read live CPU, RAM, and battery stats", new { type = "object", properties = new { } }),
        MakeOpenAiTool("set_focus_timer", "Start focus timer in minutes", new { type = "object", properties = new { minutes = new { type = "integer" } }, required = new[] { "minutes" } }),
        MakeOpenAiTool("set_keep_awake", "Toggle keep-awake", new { type = "object", properties = new { enabled = new { type = "boolean" } }, required = new[] { "enabled" } }),
        MakeOpenAiTool("web_search", "Open web search in browser", new { type = "object", properties = new { query = new { type = "string" } }, required = new[] { "query" } }),
        MakeOpenAiTool("lock_pc", "Lock Windows workstation", new { type = "object", properties = new { } }),
    };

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
