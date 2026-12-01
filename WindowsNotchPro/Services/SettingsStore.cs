using System;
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
    public string AiProvider { get; set; } = "None"; // None | Gemini | OpenAI | Ollama
    public string AiModel { get; set; } = "gemini-3.1-flash-lite";
    public string AiEndpoint { get; set; } = "https://generativelanguage.googleapis.com";
    public string GeminiLiveModel { get; set; } = "gemini-3.8-live";
    public string GeminiVoice { get; set; } = "Kore";
    public string EncryptedApiKeyBase64 { get; set; } = string.Empty;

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
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsNotchPro");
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

        var aiModel = string.IsNullOrWhiteSpace(raw.AiModel) ? "gemini-3.1-flash-lite" : raw.AiModel.Trim();
        if (string.Equals(aiModel, "gemini-2.5-flash", StringComparison.OrdinalIgnoreCase))
        {
            aiModel = "gemini-3.1-flash-lite";
        }

        return new NotchSettings
        {
            AssistantName = string.IsNullOrWhiteSpace(raw.AssistantName)
                ? "NOVA"
                : raw.AssistantName.Trim()[..Math.Min(raw.AssistantName.Trim().Length, 24)],
            AiProvider = string.IsNullOrWhiteSpace(raw.AiProvider) ? "None" : raw.AiProvider.Trim(),
            AiModel = aiModel,
            AiEndpoint = string.IsNullOrWhiteSpace(raw.AiEndpoint)
                ? "https://generativelanguage.googleapis.com"
                : raw.AiEndpoint.Trim(),
            GeminiLiveModel = string.IsNullOrWhiteSpace(raw.GeminiLiveModel)
                ? "gemini-3.8-live"
                : raw.GeminiLiveModel.Trim(),
            GeminiVoice = string.IsNullOrWhiteSpace(raw.GeminiVoice) ? "Kore" : raw.GeminiVoice.Trim(),
            EncryptedApiKeyBase64 = raw.EncryptedApiKeyBase64 ?? string.Empty,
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
        };
    }
}
