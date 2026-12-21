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
    public int SchemaVersion { get; set; } = Nova.Core.Migration.NovaUnifiedPaths.CurrentSchemaVersion;
    public Dictionary<string, bool> EnabledModules { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string MigrationSummary { get; set; } = string.Empty;

    // v4.7.0 Preserved WindowsNotch credentials/preferences & explicit module permission grants
    public string EncryptedInstagramToken { get; set; } = string.Empty;
    public string EncryptedPhoneLinkKey { get; set; } = string.Empty;
    public string PairedPhoneName { get; set; } = string.Empty;
    public string DefaultChromeProfile { get; set; } = "Profile 1";
    public Dictionary<string, string> ChromeProfileAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["personal"] = "Profile 1",
        ["work"] = "Profile 2",
        ["default"] = "Default",
    };
    public string PreferredWritingTone { get; set; } = "Natural";
    public bool WeatherBackdropEnabled { get; set; } = true;
    public bool ChristmasSceneEnabled { get; set; } = true;
    public bool OrbTuckOnMaximize { get; set; } = true;
    public List<string> GrantedPermissions { get; set; } = new();
}

/// <summary>
/// Single authoritative thread-safe settings repository for unified NOVA.
/// Guarantees atomic writes, rolling backups, corrupt-file recovery, validation,
/// and live change notifications across all dependent services.
/// </summary>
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
    private readonly string _backupPath;
    private NotchSettings _current;

    public event Action<NotchSettings>? SettingsChanged;

    public string SettingsPath => _settingsPath;
    public string BackupPath => _backupPath;
    public NotchSettings Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    public SettingsStore(AuditLogger audit, string? dataDirectory = null)
    {
        _audit = audit;
        var dir = string.IsNullOrWhiteSpace(dataDirectory)
            ? Nova.Core.Migration.NovaUnifiedPaths.UnifiedDataDir
            : dataDirectory;
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
        _backupPath = _settingsPath + ".bak";
        _current = new NotchSettings();
    }

    public NotchSettings Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_settingsPath))
            {
                _current = TryRecoverFromBackupLocked() ?? new NotchSettings();
                return CloneSettings(_current);
            }

            try
            {
                var json = File.ReadAllText(_settingsPath, Encoding.UTF8);
                var parsed = JsonSerializer.Deserialize<NotchSettings>(json, JsonOptions);
                _current = Normalize(parsed);
                return CloneSettings(_current);
            }
            catch (Exception ex)
            {
                var recovered = TryRecoverFromBackupLocked();
                if (recovered is not null)
                {
                    _audit.Log("system", "settings_recovered_from_backup", "warning",
                        $"Primary settings.json could not be parsed ({ex.Message}); restored from backup.");
                    _current = recovered;
                    return CloneSettings(_current);
                }

                _audit.Log("system", "settings_load_fallback", "warning", ex.Message);
                _current = new NotchSettings();
                return CloneSettings(_current);
            }
        }
    }

    public void Save(NotchSettings settings)
    {
        NotchSettings? snapshot;
        lock (_lock)
        {
            snapshot = SaveLocked(settings);
        }

        if (snapshot is not null)
        {
            SettingsChanged?.Invoke(snapshot);
        }
    }

    public NotchSettings Update(Action<NotchSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        NotchSettings? snapshot;
        NotchSettings currentCopy;
        lock (_lock)
        {
            var draft = CloneSettings(_current);
            mutate(draft);
            snapshot = SaveLocked(draft);
            currentCopy = CloneSettings(_current);
        }

        if (snapshot is not null)
        {
            SettingsChanged?.Invoke(snapshot);
        }
        return currentCopy;
    }

    private NotchSettings? SaveLocked(NotchSettings settings)
    {
        try
        {
            var normalized = Normalize(settings);
            var json = JsonSerializer.Serialize(normalized, JsonOptions);
            // Validate serialized JSON round-trip before touching disk
            using (JsonDocument.Parse(json)) { }

            var tmpPath = _settingsPath + ".tmp";
            File.WriteAllText(tmpPath, json, Encoding.UTF8);

            // Back up previous valid settings before atomic swap
            if (File.Exists(_settingsPath))
            {
                try
                {
                    var existingJson = File.ReadAllText(_settingsPath, Encoding.UTF8);
                    using (JsonDocument.Parse(existingJson)) { }
                    File.Copy(_settingsPath, _backupPath, overwrite: true);
                }
                catch
                {
                    // Do not overwrite good backup with corrupted primary file
                }
            }

            File.Move(tmpPath, _settingsPath, overwrite: true);
            _current = normalized;
            return CloneSettings(normalized);
        }
        catch (Exception ex)
        {
            _audit.Log("system", "settings_save_warning", "warning", ex.Message);
            return null;
        }
    }

    private NotchSettings? TryRecoverFromBackupLocked()
    {
        try
        {
            if (!File.Exists(_backupPath)) return null;
            var backupJson = File.ReadAllText(_backupPath, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<NotchSettings>(backupJson, JsonOptions);
            return parsed is null ? null : Normalize(parsed);
        }
        catch
        {
            return null;
        }
    }

    private static NotchSettings CloneSettings(NotchSettings source)
    {
        var json = JsonSerializer.Serialize(source, JsonOptions);
        return JsonSerializer.Deserialize<NotchSettings>(json, JsonOptions) ?? Normalize(source);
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

        var aliases = raw.ChromeProfileAliases is null || raw.ChromeProfileAliases.Count == 0
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["personal"] = "Profile 1",
                ["work"] = "Profile 2",
                ["default"] = "Default",
            }
            : new Dictionary<string, string>(raw.ChromeProfileAliases, StringComparer.OrdinalIgnoreCase);

        var granted = new List<string>();
        if (raw.GrantedPermissions is not null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in raw.GrantedPermissions)
            {
                var clean = (p ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(clean) && seen.Add(clean))
                {
                    granted.Add(clean);
                }
            }
        }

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
            SchemaVersion = raw.SchemaVersion < Nova.Core.Migration.NovaUnifiedPaths.CurrentSchemaVersion
                ? Nova.Core.Migration.NovaUnifiedPaths.CurrentSchemaVersion
                : raw.SchemaVersion,
            EnabledModules = raw.EnabledModules is null
                ? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, bool>(raw.EnabledModules, StringComparer.OrdinalIgnoreCase),
            MigrationSummary = raw.MigrationSummary ?? string.Empty,
            EncryptedInstagramToken = raw.EncryptedInstagramToken ?? string.Empty,
            EncryptedPhoneLinkKey = raw.EncryptedPhoneLinkKey ?? string.Empty,
            PairedPhoneName = raw.PairedPhoneName ?? string.Empty,
            DefaultChromeProfile = string.IsNullOrWhiteSpace(raw.DefaultChromeProfile) ? "Profile 1" : raw.DefaultChromeProfile.Trim(),
            ChromeProfileAliases = aliases,
            PreferredWritingTone = string.IsNullOrWhiteSpace(raw.PreferredWritingTone) ? "Natural" : raw.PreferredWritingTone.Trim(),
            WeatherBackdropEnabled = raw.WeatherBackdropEnabled,
            ChristmasSceneEnabled = raw.ChristmasSceneEnabled,
            OrbTuckOnMaximize = raw.OrbTuckOnMaximize,
            GrantedPermissions = granted,
        };
    }
}
