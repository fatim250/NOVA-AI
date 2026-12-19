using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WindowsNotchPro.Services;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GlassFinish
{
    FrostedDark,
    CrystalAcrylic,
    ObsidianMatte,
    AuroraGlass
}

public sealed class NotchSettings
{
    public string AssistantName { get; set; } = "NOVA";
    public string AiProvider { get; set; } = "Gemini"; // Gemini | OpenAI | Anthropic | DeepSeek | OpenRouter | Ollama | None
    public string AiModel { get; set; } = "gemini-4-hydrogen";
    public string AiEndpoint { get; set; } = "https://generativelanguage.googleapis.com";
    public string FallbackAiProvider { get; set; } = "None";
    public string FallbackAiModel { get; set; } = "gpt-4o-mini";
    public string OllamaEndpoint { get; set; } = "http://127.0.0.1:11434";
    public string GeminiLiveModel { get; set; } = "gemini-4-live";
    public string GeminiVoice { get; set; } = "Kore";
    public string EncryptedApiKeyBase64 { get; set; } = string.Empty;
    public Dictionary<string, string> EncryptedProviderKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // v4.1.0 Phase 3 Privacy, Memory & Proactive settings
    public string PrivacyMode { get; set; } = "Private"; // Private | Context | Assistant
    public bool ScreenUnderstandingAuthorized { get; set; } = false;
    public bool NotificationPreviewsAuthorized { get; set; } = false;
    public bool AuthorizedMessagesEnabled { get; set; } = false;
    public int MemoryRetentionDays { get; set; } = 90;
    public int ProactiveMaxPerDay { get; set; } = 6;
    public bool FloatingAssistantEnabled { get; set; } = false;

    public GlassFinish GlassFinish { get; set; } = GlassFinish.FrostedDark;
    public bool AutoGlassFinish { get; set; } = true;
    public bool AutoAurora { get; set; } = true;
    public int ThemeIndex { get; set; } = 0;
    public int AuroraThemeIndex { get; set; } = 0;
    public bool NotificationsEnabled { get; set; } = true;
    public bool TtsMuted { get; set; } = false;

    public int MonitorIndex { get; set; } = 0;
    public string HotkeyCombo { get; set; } = "Alt+Space";
    public bool StartWithWindows { get; set; } = false;
    public int FocusMinutes { get; set; } = 25;
    public bool KeepAwakeUseMousePatrol { get; set; } = false;

    // v4.1.0 Built-in Intelligent Update System policies
    public string UpdateChannel { get; set; } = "stable"; // stable | prerelease
    public bool AutoUpdatesEnabled { get; set; } = true;
    public bool ManualUpdatesOnly { get; set; } = false;
    public bool NotifyOnUpdateAvailable { get; set; } = true;
    public bool AskBeforeDownloadUpdate { get; set; } = true;
    public bool AskBeforeInstallUpdate { get; set; } = true;
    public bool RequireSignedUpdates { get; set; } = false;
    public string LastUpdateCheckUtc { get; set; } = string.Empty;

    // v4.3.0 Adaptive Intelligence Workspace preferences (additive defaults preserve v4.x user settings)
    public bool AutoAdaptiveMode { get; set; } = true;
    public string? ManualAdaptiveMode { get; set; } = null;

    // v4.6.0 Unified Edition schema, module toggle registry & migration metadata
    public int SchemaVersion { get; set; } = 460;
    public Dictionary<string, bool> EnabledModules { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string MigrationSummary { get; set; } = string.Empty;
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly AuditLogger _audit;
    private readonly object _lock = new();
    private readonly string _settingsPath;

    public SettingsStore(AuditLogger audit)
    {
        _audit = audit;
        var dir = Nova.Core.Migration.NovaUnifiedPaths.UnifiedDataDir;
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
    }

    public NotchSettings Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_settingsPath))
            {
                return new NotchSettings();
            }

            try
            {
                var json = File.ReadAllText(_settingsPath, Encoding.UTF8);
                var parsed = JsonSerializer.Deserialize<NotchSettings>(json, JsonOptions);
                return Normalize(parsed);
            }
            catch (Exception ex)
            {
                _audit.Log("system", "settings_load_fallback", "warning", ex.Message);
                return new NotchSettings();
            }
        }
    }

    public void Save(NotchSettings settings)
    {
        lock (_lock)
        {
            try
            {
                var normalized = Normalize(settings);
                var json = JsonSerializer.Serialize(normalized, JsonOptions);
                var tmpPath = _settingsPath + ".tmp";
                File.WriteAllText(tmpPath, json, Encoding.UTF8);
                File.Move(tmpPath, _settingsPath, overwrite: true);
            }
            catch (Exception ex)
            {
                _audit.Log("system", "settings_save_warning", "warning", ex.Message);
            }
        }
    }

    public static NotchSettings Normalize(NotchSettings? raw)
    {
        if (raw is null) return new NotchSettings();

        int resolvedTheme = raw.ThemeIndex != 0 ? raw.ThemeIndex : raw.AuroraThemeIndex;
        int clampedTheme = Math.Clamp(resolvedTheme, 0, 3);

        var aiModel = string.IsNullOrWhiteSpace(raw.AiModel) ? "gemini-4-hydrogen" : raw.AiModel.Trim();
        if (AiBrainService.IsDeprecatedGeminiModel(aiModel) ||
            string.Equals(aiModel, "gemini-3.1-flash-lite", StringComparison.OrdinalIgnoreCase))
        {
            aiModel = "gemini-4-hydrogen";
        }

        var privacyMode = raw.PrivacyMode is "Private" or "Context" or "Assistant" ? raw.PrivacyMode : "Private";

        return new NotchSettings
        {
            AssistantName = string.IsNullOrWhiteSpace(raw.AssistantName)
                ? "NOVA"
                : raw.AssistantName.Trim()[..Math.Min(raw.AssistantName.Trim().Length, 24)],
            AiProvider = string.IsNullOrWhiteSpace(raw.AiProvider) || raw.AiProvider.Equals("None", StringComparison.OrdinalIgnoreCase)
                ? "Gemini"
                : raw.AiProvider.Trim(),
            AiModel = aiModel,
            AiEndpoint = string.IsNullOrWhiteSpace(raw.AiEndpoint)
                ? "https://generativelanguage.googleapis.com"
                : raw.AiEndpoint.Trim(),
            FallbackAiProvider = string.IsNullOrWhiteSpace(raw.FallbackAiProvider) ? "None" : raw.FallbackAiProvider.Trim(),
            FallbackAiModel = string.IsNullOrWhiteSpace(raw.FallbackAiModel) ? "gpt-4o-mini" : raw.FallbackAiModel.Trim(),
            OllamaEndpoint = string.IsNullOrWhiteSpace(raw.OllamaEndpoint) ? "http://127.0.0.1:11434" : raw.OllamaEndpoint.Trim(),
            GeminiLiveModel = Nova.Core.Providers.NovaProviderRegistry.NormalizeGeminiModel(raw.GeminiLiveModel, live: true),
            GeminiVoice = string.IsNullOrWhiteSpace(raw.GeminiVoice) ? "Kore" : raw.GeminiVoice.Trim(),
            EncryptedApiKeyBase64 = raw.EncryptedApiKeyBase64 ?? string.Empty,
            EncryptedProviderKeys = raw.EncryptedProviderKeys is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(raw.EncryptedProviderKeys, StringComparer.OrdinalIgnoreCase),
            PrivacyMode = privacyMode,
            ScreenUnderstandingAuthorized = privacyMode != "Private" && raw.ScreenUnderstandingAuthorized,
            NotificationPreviewsAuthorized = privacyMode == "Assistant" && raw.NotificationPreviewsAuthorized,
            AuthorizedMessagesEnabled = raw.AuthorizedMessagesEnabled,
            MemoryRetentionDays = Math.Clamp(raw.MemoryRetentionDays <= 0 ? 90 : raw.MemoryRetentionDays, 1, 365),
            ProactiveMaxPerDay = Math.Clamp(raw.ProactiveMaxPerDay, 0, 20),
            FloatingAssistantEnabled = raw.FloatingAssistantEnabled,
            GlassFinish = Enum.IsDefined(typeof(GlassFinish), raw.GlassFinish)
                ? raw.GlassFinish
                : GlassFinish.FrostedDark,
            AutoGlassFinish = raw.AutoGlassFinish,
            AutoAurora = raw.AutoAurora,
            ThemeIndex = clampedTheme,
            AuroraThemeIndex = clampedTheme,
            NotificationsEnabled = raw.NotificationsEnabled,
            TtsMuted = raw.TtsMuted,
            MonitorIndex = Math.Max(0, raw.MonitorIndex),
            HotkeyCombo = string.IsNullOrWhiteSpace(raw.HotkeyCombo) ? "Alt+Space" : raw.HotkeyCombo.Trim(),
            StartWithWindows = raw.StartWithWindows,
            FocusMinutes = Math.Clamp(raw.FocusMinutes <= 0 ? 25 : raw.FocusMinutes, 1, 180),
            KeepAwakeUseMousePatrol = raw.KeepAwakeUseMousePatrol,
            UpdateChannel = string.Equals(raw.UpdateChannel?.Trim(), "prerelease", StringComparison.OrdinalIgnoreCase)
                ? "prerelease"
                : "stable",
            AutoUpdatesEnabled = raw.AutoUpdatesEnabled,
            ManualUpdatesOnly = raw.ManualUpdatesOnly,
            NotifyOnUpdateAvailable = raw.NotifyOnUpdateAvailable,
            AskBeforeDownloadUpdate = raw.AskBeforeDownloadUpdate,
            AskBeforeInstallUpdate = raw.AskBeforeInstallUpdate,
            RequireSignedUpdates = raw.RequireSignedUpdates,
            LastUpdateCheckUtc = raw.LastUpdateCheckUtc ?? string.Empty,
            AutoAdaptiveMode = raw.AutoAdaptiveMode,
            ManualAdaptiveMode = string.IsNullOrWhiteSpace(raw.ManualAdaptiveMode) ? null : raw.ManualAdaptiveMode.Trim(),
            SchemaVersion = raw.SchemaVersion < 460 ? 460 : raw.SchemaVersion,
            EnabledModules = raw.EnabledModules is null
                ? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, bool>(raw.EnabledModules, StringComparer.OrdinalIgnoreCase),
            MigrationSummary = raw.MigrationSummary ?? string.Empty,
        };
    }
}
