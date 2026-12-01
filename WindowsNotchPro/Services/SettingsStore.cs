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
    public GlassFinish GlassFinish { get; set; } = GlassFinish.FrostedDark;
    public bool AutoGlassFinish { get; set; } = true;
    public bool AutoAurora { get; set; } = true;
    public int ThemeIndex { get; set; } = 0;
    public bool NotificationsEnabled { get; set; } = true;
    public bool TtsMuted { get; set; } = false;
    public string AssistantName { get; set; } = "NOVA";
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
        return new NotchSettings
        {
            GlassFinish = Enum.IsDefined(typeof(GlassFinish), raw.GlassFinish)
                ? raw.GlassFinish
                : GlassFinish.FrostedDark,
            AutoGlassFinish = raw.AutoGlassFinish,
            AutoAurora = raw.AutoAurora,
            ThemeIndex = Math.Clamp(raw.ThemeIndex, 0, 3),
            NotificationsEnabled = raw.NotificationsEnabled,
            TtsMuted = raw.TtsMuted,
            AssistantName = string.IsNullOrWhiteSpace(raw.AssistantName)
                ? "NOVA"
                : raw.AssistantName.Trim()[..Math.Min(raw.AssistantName.Trim().Length, 24)],
        };
    }
}
