using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotch.Services;

public sealed record Phase3ContextSnapshot(
    PrivacyOperatingMode Mode,
    string? ActiveApp,
    string? ActiveWindowTitle,
    string? AuthorizedScreenSummary,
    List<string> AuthorizedNotifications,
    List<string> MemoryHints,
    List<string> BlockedSources,
    string PromptContextBlock);

public sealed record ProviderTestOutcome(
    bool Ok,
    string Provider,
    string Model,
    long LatencyMs,
    string Message);

public sealed class AuthorizedMessageDraftRecord
{
    public string DraftId { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Platform { get; set; } = "Authorized Channel";
    public string Recipient { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public string? ApprovedHash { get; set; }
    public string Status { get; set; } = "AwaitingApproval";
}

public sealed record ProactiveSuggestionItem(
    string Id,
    string Kind,
    string Title,
    string Detail,
    string SuggestedActionLabel,
    bool AutoExecutable);

public sealed class ScheduledAutonomyTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = string.Empty;
    public string Goal { get; set; } = string.Empty;
    public string Recurrence { get; set; } = "once"; // once | daily | weekdays | weekly
    public DateTimeOffset NextRunUtc { get; set; } = DateTimeOffset.UtcNow.AddHours(1);
    public bool Enabled { get; set; } = true;
    public bool RequiresApproval { get; set; } = true;
    public DateTimeOffset? LastRunUtc { get; set; }
    public string LastOutcome { get; set; } = string.Empty;
}

public sealed record DeviceIntegrationEntry(
    string Id,
    string Name,
    string Status, // Implemented | Planned | Unsupported
    string Transport,
    string Description);

/// <summary>
/// NOVA-AI 4.1.0 Phase 3 Intelligence Service for WindowsNotch.
/// Integrates Privacy-Controlled Context Intelligence, Provider-Independent Authorized Messaging,
/// Multi-Provider AI Routing (Gemini, OpenAI, Anthropic, DeepSeek, OpenRouter, Ollama + Fallback),
/// Rate-Limited Proactive Suggestions (strictly separated from actions), Scheduled Tasks,
/// and Honest Device Integration capabilities without duplicating Phase 1/2 Autonomy or Memory stores.
/// </summary>
public sealed class NovaPhase3IntelligenceService : IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(18) };
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly SettingsStore _settings;
    private readonly ProfileAndMemoryService _memory;
    private readonly ScreenWatcherService _screenWatcher;
    private readonly AuditAndUndoService _audit;
    private readonly string _schedulesPath;
    private readonly object _sync = new();

    private AuthorizedMessageDraftRecord? _activeDraft;
    private readonly List<ScheduledAutonomyTask> _scheduledTasks;
    private string _proactiveDayKey = string.Empty;
    private int _proactiveCountToday;

    public static IReadOnlyList<DeviceIntegrationEntry> DeviceCapabilities { get; } = new[]
    {
        new DeviceIntegrationEntry(
            "phone_link_lan",
            "Android LAN Phone Link (QR Pairing)",
            "Implemented",
            "Local Wi-Fi HTTP + 6-digit PIN",
            "Transfer files, links, and notifications between Windows and Android over your private LAN."),
        new DeviceIntegrationEntry(
            "android_companion_relay",
            "Android Companion Notification & Quick-Reply Bridge",
            "Planned",
            "Encrypted Local Companion App (Planned)",
            "Reserved integration point extending PhoneLinkService; requires native Android companion APK."),
        new DeviceIntegrationEntry(
            "wearable_iot",
            "Wearable & Smart Home Control",
            "Unsupported",
            "None",
            "Not implemented in v4.1.0; NOVA never fakes hardware connectivity."),
    };

    public NovaPhase3IntelligenceService(
        SettingsStore settings,
        ProfileAndMemoryService memory,
        ScreenWatcherService screenWatcher,
        AuditAndUndoService audit)
    {
        _settings = settings;
        _memory = memory;
        _screenWatcher = screenWatcher;
        _audit = audit;
        _schedulesPath = Path.Combine(settings.DataDirectory, "scheduled-tasks.json");
        _scheduledTasks = LoadSchedules();

        SyncPrivacyModeFromSettings();
    }

    public PrivacyOperatingMode CurrentPrivacyMode =>
        Enum.TryParse<PrivacyOperatingMode>(_settings.Current.PrivacyMode, true, out var parsed)
            ? parsed
            : PrivacyOperatingMode.Private;

    public void SetPrivacyMode(PrivacyOperatingMode mode)
    {
        _settings.Current.PrivacyMode = mode.ToString();
        if (mode == PrivacyOperatingMode.Private)
        {
            _settings.Current.ScreenUnderstandingAuthorized = false;
            _settings.Current.NotificationPreviewsAuthorized = false;
        }
        else if (mode == PrivacyOperatingMode.Context)
        {
            _settings.Current.NotificationPreviewsAuthorized = false;
        }
        _settings.Save();
        _screenWatcher.SetPrivacyMode(mode);
        _audit.Record("phase3_privacy", $"Privacy mode switched to {mode}.");
    }

    public void SyncPrivacyModeFromSettings()
    {
        _screenWatcher.SetPrivacyMode(CurrentPrivacyMode);
    }

    public Phase3ContextSnapshot BuildContextSnapshot(
        string? activeApp,
        string? activeWindowTitle,
        string? screenSummary,
        IEnumerable<string>? notificationPreviews,
        string memoryQuery = "")
    {
        var mode = CurrentPrivacyMode;
        var blocked = new List<string>();
        bool allowMeta = mode != PrivacyOperatingMode.Private;

        string? safeApp = allowMeta && !string.IsNullOrWhiteSpace(activeApp) ? NovaAuditRedactor.Redact(activeApp) : null;
        string? safeTitle = allowMeta && !string.IsNullOrWhiteSpace(activeWindowTitle) ? NovaAuditRedactor.Redact(activeWindowTitle) : null;
        if (!allowMeta && (!string.IsNullOrWhiteSpace(activeApp) || !string.IsNullOrWhiteSpace(activeWindowTitle)))
        {
            blocked.Add("active_window (Private Mode)");
        }

        string? safeScreen = null;
        if (!string.IsNullOrWhiteSpace(screenSummary))
        {
            if (mode != PrivacyOperatingMode.Private && _settings.Current.ScreenUnderstandingAuthorized && _screenWatcher.IsWatching)
            {
                safeScreen = NovaAuditRedactor.Redact(screenSummary);
            }
            else
            {
                blocked.Add("screen_capture (requires Context/Assistant mode + active capture)");
            }
        }

        var safeNotifs = new List<string>();
        if (notificationPreviews is not null)
        {
            var list = notificationPreviews.Where(n => !string.IsNullOrWhiteSpace(n)).Take(8).ToList();
            if (list.Count > 0)
            {
                if (mode == PrivacyOperatingMode.Assistant && _settings.Current.NotificationPreviewsAuthorized)
                {
                    safeNotifs.AddRange(list.Select(NovaAuditRedactor.Redact));
                }
                else
                {
                    blocked.Add("notifications (requires Assistant mode + permission)");
                }
            }
        }

        var hints = _memory.BuildAuthorizedMemoryHints(
            string.IsNullOrWhiteSpace(memoryQuery) ? (safeApp ?? safeTitle ?? string.Empty) : memoryQuery,
            5);

        var sb = new StringBuilder();
        sb.AppendLine($"Privacy Mode: {mode}");
        if (!string.IsNullOrWhiteSpace(safeApp)) sb.AppendLine($"Active App: {safeApp} — {safeTitle}");
        if (!string.IsNullOrWhiteSpace(safeScreen)) sb.AppendLine($"Authorized Screen: {safeScreen}");
        if (safeNotifs.Count > 0) sb.AppendLine($"Authorized Notifications: {string.Join(" | ", safeNotifs)}");
        if (hints.Count > 0) sb.AppendLine($"Approved Memory: {string.Join(" ; ", hints)}");

        return new Phase3ContextSnapshot(
            mode,
            safeApp,
            safeTitle,
            safeScreen,
            safeNotifs,
            hints,
            blocked,
            sb.ToString().Trim());
    }

    // ── Authorized Message Draft Gate (bound to Recipient + Platform + Body hash) ──
    public AuthorizedMessageDraftRecord CreateOrUpdateMessageDraft(string platform, string recipient, string body)
    {
        var cleanPlatform = string.IsNullOrWhiteSpace(platform) ? "Authorized Channel" : platform.Trim();
        var cleanRecipient = (recipient ?? string.Empty).Trim();
        var cleanBody = (body ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleanRecipient) || string.IsNullOrEmpty(cleanBody))
        {
            throw new ArgumentException("Recipient and message body are required.");
        }

        var args = new Dictionary<string, string>
        {
            ["platform"] = cleanPlatform,
            ["recipient"] = cleanRecipient,
            ["body"] = cleanBody,
        };
        var hash = NovaPermissionPolicy.ComputePayloadHash("send_authorized_message", cleanRecipient, args);

        lock (_sync)
        {
            _activeDraft = new AuthorizedMessageDraftRecord
            {
                Platform = cleanPlatform,
                Recipient = cleanRecipient,
                Body = cleanBody,
                PayloadHash = hash,
                ApprovedHash = null, // Always requires fresh approval whenever created/edited
                Status = "AwaitingApproval",
            };
            return _activeDraft;
        }
    }

    public bool ApproveActiveMessageDraft(string expectedPayloadHash)
    {
        lock (_sync)
        {
            if (_activeDraft is null || _activeDraft.Status is "Sent" or "Cancelled") return false;
            var freshHash = NovaPermissionPolicy.ComputePayloadHash("send_authorized_message", _activeDraft.Recipient,
                new Dictionary<string, string>
                {
                    ["platform"] = _activeDraft.Platform,
                    ["recipient"] = _activeDraft.Recipient,
                    ["body"] = _activeDraft.Body,
                });
            if (!string.Equals(expectedPayloadHash, freshHash, StringComparison.Ordinal)) return false;
            _activeDraft.ApprovedHash = freshHash;
            _activeDraft.Status = "Approved";
            return true;
        }
    }

    public bool TryConsumeApprovedMessageDraft(out AuthorizedMessageDraftRecord? approvedDraft)
    {
        lock (_sync)
        {
            approvedDraft = null;
            if (_activeDraft is null || _activeDraft.Status != "Approved" || string.IsNullOrEmpty(_activeDraft.ApprovedHash))
            {
                return false;
            }
            var freshHash = NovaPermissionPolicy.ComputePayloadHash("send_authorized_message", _activeDraft.Recipient,
                new Dictionary<string, string>
                {
                    ["platform"] = _activeDraft.Platform,
                    ["recipient"] = _activeDraft.Recipient,
                    ["body"] = _activeDraft.Body,
                });
            if (!string.Equals(_activeDraft.ApprovedHash, freshHash, StringComparison.Ordinal))
            {
                _activeDraft.ApprovedHash = null;
                _activeDraft.Status = "AwaitingApproval";
                return false;
            }
            approvedDraft = _activeDraft;
            _activeDraft.Status = "Sent";
            _activeDraft.ApprovedHash = null;
            _audit.Record("phase3_message_sent", $"Approved send to {approvedDraft.Recipient} ({approvedDraft.Platform}).");
            return true;
        }
    }

    // ── Multi-Provider AI Router (Google Gemini First-Class + OpenAI, Anthropic, DeepSeek, OpenRouter, Ollama) ──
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

    public async Task<(bool Ok, List<string> Models, string Message)> ListGeminiModelsAsync(CancellationToken ct = default)
    {
        var defaults = new List<string> { "gemini-4-hydrogen", "gemini-3.5-flash-lite" };
        var key = _settings.GetDecryptedProviderKey("Gemini");
        if (string.IsNullOrWhiteSpace(key))
        {
            return (false, defaults, "Gemini API key is not configured. Showing default models.");
        }

        try
        {
            var url = $"https://generativelanguage.googleapis.com/v1beta/models?pageSize=50&key={Uri.EscapeDataString(key)}";
            using var resp = await Http.GetAsync(url, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return (false, defaults, ClassifyProviderHttpError("Google Gemini", (int)resp.StatusCode, body, string.Empty));
            }

            var root = JsonNode.Parse(body);
            var modelsArray = root?["models"]?.AsArray();
            var merged = new List<string>(defaults);
            if (modelsArray is not null)
            {
                foreach (var node in modelsArray)
                {
                    var name = (node?["name"]?.GetValue<string>() ?? string.Empty).Trim();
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
                    var methods = node?["supportedGenerationMethods"]?.AsArray();
                    if (methods is not null && !methods.Any(m => string.Equals(m?.GetValue<string>(), "generateContent", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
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

    public static string ClassifyProviderHttpError(string providerLabel, int statusCode, string responseBody, string model)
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

    public async Task<(bool Ok, string Output, string ProviderUsed, string ModelUsed, bool UsedFallback, long LatencyMs)>
        AskMultiProviderAsync(string systemInstruction, string userPrompt, CancellationToken ct = default)
    {
        var primary = _settings.Current.AiProvider;
        var primaryModel = _settings.Current.AiModel;
        try
        {
            var res = await InvokeSingleProviderAsync(primary, primaryModel, systemInstruction, userPrompt, ct);
            return (true, res.Text, primary, res.ModelUsed, false, res.LatencyMs);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception primaryEx)
        {
            var fb = _settings.Current.FallbackAiProvider;
            var fbModel = _settings.Current.FallbackAiModel;
            if (!string.IsNullOrWhiteSpace(fb) && !fb.Equals(primary, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var fbRes = await InvokeSingleProviderAsync(fb, fbModel, systemInstruction, userPrompt, ct);
                    _audit.Record("phase3_provider_fallback", $"Primary {primary} failed; routed to fallback {fb}.");
                    return (true, fbRes.Text, fb, fbRes.ModelUsed, true, fbRes.LatencyMs);
                }
                catch
                {
                    // Fall through to redacted primary error
                }
            }
            return (false, NovaAuditRedactor.Redact(primaryEx.Message), primary, primaryModel, false, 0);
        }
    }

    public async Task<ProviderTestOutcome> TestProviderConnectionAsync(string provider, string model, CancellationToken ct = default)
    {
        try
        {
            var res = await InvokeSingleProviderAsync(provider, model, "Reply with OK.", "Connection test ping.", ct);
            return new ProviderTestOutcome(true, provider, res.ModelUsed, res.LatencyMs, $"Connected ({res.LatencyMs} ms)");
        }
        catch (TaskCanceledException)
        {
            return new ProviderTestOutcome(false, provider, model, 0, $"Network timeout reaching {provider}. Check your internet connection.");
        }
        catch (HttpRequestException)
        {
            return new ProviderTestOutcome(false, provider, model, 0, $"Network error reaching {provider}. Check your connection or endpoint.");
        }
        catch (Exception ex)
        {
            return new ProviderTestOutcome(false, provider, model, 0, NovaAuditRedactor.Redact(ex.Message));
        }
    }

    private async Task<(string Text, string ModelUsed, long LatencyMs)> InvokeSingleProviderAsync(
        string provider,
        string model,
        string systemInstruction,
        string userPrompt,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var norm = (provider ?? "Gemini").Trim();

        if (norm.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            var key = _settings.GetDecryptedProviderKey("Gemini");
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new InvalidOperationException("Google Gemini API key is not configured. Enter and save your encrypted key first.");
            }
            var chosen = string.IsNullOrWhiteSpace(model) ? "gemini-4-hydrogen" : model.Trim();
            if (chosen.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) chosen = chosen[7..];
            if (IsDeprecatedGeminiModel(chosen))
            {
                throw new InvalidOperationException($"Google Gemini model '{chosen}' is deprecated or unsupported. Choose gemini-4-hydrogen or gemini-3.5-flash-lite.");
            }
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(chosen)}:generateContent";
            object payload = Gemini4Models.Contains(chosen)
                ? new
                {
                    system_instruction = new { parts = new[] { new { text = systemInstruction } } },
                    contents = new[] { new { role = "user", parts = new[] { new { text = userPrompt } } } },
                }
                : new
                {
                    system_instruction = new { parts = new[] { new { text = systemInstruction } } },
                    contents = new[] { new { role = "user", parts = new[] { new { text = userPrompt } } } },
                    generationConfig = new { maxOutputTokens = 700 },
                };
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("x-goog-api-key", key.Trim());
            using var resp = await Http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(ClassifyProviderHttpError("Google Gemini", (int)resp.StatusCode, body, chosen));
            }
            var root = JsonNode.Parse(body);
            var txt = root?["candidates"]?[0]?["content"]?["parts"]?[0]?["text"]?.GetValue<string>()?.Trim() ?? string.Empty;
            return (txt, chosen, sw.ElapsedMilliseconds);
        }

        if (norm.Equals("OpenAI", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("DeepSeek", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("OpenRouter", StringComparison.OrdinalIgnoreCase))
        {
            var key = _settings.GetDecryptedProviderKey(norm);
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException($"{norm} API key is not configured.");
            var (url, defaultModel) = norm.ToLowerInvariant() switch
            {
                "deepseek" => ("https://api.deepseek.com/v1/chat/completions", "deepseek-chat"),
                "openrouter" => ("https://openrouter.ai/api/v1/chat/completions", "google/gemini-2.5-flash"),
                _ => ("https://api.openai.com/v1/chat/completions", "gpt-4o-mini"),
            };
            var chosen = string.IsNullOrWhiteSpace(model) ? defaultModel : model.Trim();
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            req.Content = new StringContent(JsonSerializer.Serialize(new
            {
                model = chosen,
                messages = new[]
                {
                    new { role = "system", content = systemInstruction },
                    new { role = "user", content = userPrompt },
                },
                temperature = 0.35,
                max_tokens = 700,
            }), Encoding.UTF8, "application/json");

            using var resp = await Http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(ClassifyProviderHttpError(norm, (int)resp.StatusCode, body, chosen));
            }
            var root = JsonNode.Parse(body);
            var txt = root?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()?.Trim() ?? string.Empty;
            return (txt, chosen, sw.ElapsedMilliseconds);
        }

        if (norm.Equals("Anthropic", StringComparison.OrdinalIgnoreCase))
        {
            var key = _settings.GetDecryptedProviderKey("Anthropic");
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Anthropic API key is not configured.");
            var chosen = string.IsNullOrWhiteSpace(model) ? "claude-3-5-haiku-latest" : model.Trim();
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
            req.Headers.Add("x-api-key", key);
            req.Headers.Add("anthropic-version", "2023-06-01");
            req.Content = new StringContent(JsonSerializer.Serialize(new
            {
                model = chosen,
                max_tokens = 700,
                system = systemInstruction,
                messages = new[] { new { role = "user", content = userPrompt } },
            }), Encoding.UTF8, "application/json");

            using var resp = await Http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(ClassifyProviderHttpError("Anthropic Claude", (int)resp.StatusCode, body, chosen));
            }
            var root = JsonNode.Parse(body);
            var txt = root?["content"]?[0]?["text"]?.GetValue<string>()?.Trim() ?? string.Empty;
            return (txt, chosen, sw.ElapsedMilliseconds);
        }

        if (norm.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
        {
            var rawBase = _settings.Current.OllamaEndpoint;
            if (!Uri.TryCreate(rawBase, UriKind.Absolute, out var uri) ||
                !(uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("Ollama endpoint must be a local loopback URL (127.0.0.1 or localhost).");
            }
            var chosen = string.IsNullOrWhiteSpace(model) ? "llama3.2:3b" : model.Trim();
            var url = $"{uri.Scheme}://{uri.Authority}/api/generate";
            using var content = new StringContent(JsonSerializer.Serialize(new
            {
                model = chosen,
                system = systemInstruction,
                prompt = userPrompt,
                stream = false,
            }), Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(url, content, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(ClassifyProviderHttpError("Ollama", (int)resp.StatusCode, body, chosen));
            }
            var root = JsonNode.Parse(body);
            var txt = root?["response"]?.GetValue<string>()?.Trim() ?? string.Empty;
            return (txt, chosen, sw.ElapsedMilliseconds);
        }

        throw new InvalidOperationException($"Unsupported AI provider '{provider}'.");
    }

    // ── Rate-Limited Proactive Suggestions (Strictly Suggestions Only) ──
    public List<ProactiveSuggestionItem> EvaluateProactiveSuggestions(
        IEnumerable<TodoItemRecord> todos,
        IEnumerable<AutonomyTaskRecord> taskHistory,
        DateTime localNow)
    {
        if (!_settings.Current.ProactiveChatsEnabled) return new List<ProactiveSuggestionItem>();
        if (localNow.Hour >= 22 || localNow.Hour < 7) return new List<ProactiveSuggestionItem>();

        var dayKey = localNow.ToString("yyyy-MM-dd");
        lock (_sync)
        {
            if (_proactiveDayKey != dayKey)
            {
                _proactiveDayKey = dayKey;
                _proactiveCountToday = 0;
            }
            int remaining = Math.Max(0, _settings.Current.ProactiveMaxPerDay - _proactiveCountToday);
            if (remaining == 0) return new List<ProactiveSuggestionItem>();

            var suggestions = new List<ProactiveSuggestionItem>();
            foreach (var todo in todos.Where(t => !t.Completed && t.DueAt.HasValue && t.DueAt.Value <= DateTimeOffset.Now))
            {
                suggestions.Add(new ProactiveSuggestionItem(
                    $"overdue_{todo.Id}",
                    "overdue_task",
                    $"Overdue: {todo.Title}",
                    "Review or reschedule when convenient.",
                    "Open Todo",
                    AutoExecutable: false));
            }

            foreach (var task in taskHistory.Where(t => t.Resumable))
            {
                suggestions.Add(new ProactiveSuggestionItem(
                    $"resume_{task.TaskId}",
                    "resume_workflow",
                    "Resume interrupted workflow",
                    $"\"{task.Goal}\" stopped with status {task.Status}.",
                    "Review & Resume",
                    AutoExecutable: false));
            }

            var granted = suggestions.Take(remaining).ToList();
            _proactiveCountToday += granted.Count;
            return granted;
        }
    }

    // ── Scheduled Tasks Integrated with NovaAutonomyEngine ──
    public IReadOnlyList<ScheduledAutonomyTask> ListScheduledTasks()
    {
        lock (_sync) return _scheduledTasks.ToList();
    }

    public ScheduledAutonomyTask AddScheduledTask(string title, string goal, string recurrence, DateTimeOffset nextRunUtc, bool requiresApproval = true)
    {
        var item = new ScheduledAutonomyTask
        {
            Title = NovaAuditRedactor.Redact(title.Trim()),
            Goal = NovaAuditRedactor.Redact(goal.Trim()),
            Recurrence = recurrence is "daily" or "weekdays" or "weekly" ? recurrence : "once",
            NextRunUtc = nextRunUtc,
            Enabled = true,
            RequiresApproval = requiresApproval,
        };
        lock (_sync)
        {
            _scheduledTasks.Insert(0, item);
            if (_scheduledTasks.Count > 40) _scheduledTasks.RemoveRange(40, _scheduledTasks.Count - 40);
            SaveSchedules();
        }
        return item;
    }

    public List<ScheduledAutonomyTask> GetDueScheduledTasks(DateTimeOffset nowUtc)
    {
        lock (_sync)
        {
            return _scheduledTasks.Where(t => t.Enabled && t.NextRunUtc <= nowUtc).ToList();
        }
    }

    public void MarkScheduledTaskExecuted(string id, string outcome, DateTimeOffset nowUtc)
    {
        lock (_sync)
        {
            var found = _scheduledTasks.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (found is null) return;
            found.LastRunUtc = nowUtc;
            found.LastOutcome = NovaAuditRedactor.Redact(outcome);
            if (found.Recurrence == "once")
            {
                found.Enabled = false;
            }
            else if (found.Recurrence == "daily")
            {
                found.NextRunUtc = nowUtc.AddDays(1);
            }
            else if (found.Recurrence == "weekly")
            {
                found.NextRunUtc = nowUtc.AddDays(7);
            }
            else if (found.Recurrence == "weekdays")
            {
                var next = nowUtc.AddDays(1);
                while (next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) next = next.AddDays(1);
                found.NextRunUtc = next;
            }
            SaveSchedules();
        }
    }

    private List<ScheduledAutonomyTask> LoadSchedules()
    {
        if (!File.Exists(_schedulesPath)) return new List<ScheduledAutonomyTask>();
        try
        {
            return JsonSerializer.Deserialize<List<ScheduledAutonomyTask>>(File.ReadAllText(_schedulesPath, Encoding.UTF8), JsonOpts)
                ?? new List<ScheduledAutonomyTask>();
        }
        catch
        {
            return new List<ScheduledAutonomyTask>();
        }
    }

    private void SaveSchedules()
    {
        try
        {
            var tmp = _schedulesPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_scheduledTasks, JsonOpts), Encoding.UTF8);
            File.Move(tmp, _schedulesPath, overwrite: true);
        }
        catch
        {
            // Safe atomic write fallback
        }
    }

    public void Dispose()
    {
        // Shared static HttpClient stays alive cleanly; nothing unmanaged to release.
    }
}
