using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WindowsNotch.Services;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GlassFinish
{
    FrostedDark,
    CrystalAcrylic,
    ObsidianMatte,
    AuroraGlass,
}

public sealed class AppSettings
{
    public bool StartWithWindows { get; set; } = false;
    public bool HideInFullscreen { get; set; } = true;
    public bool HandGesturesEnabled { get; set; } = false;
    public bool ClapControlsEnabled { get; set; } = true;
    public bool HealthyBreaksEnabled { get; set; } = true;
    public int BreakIntervalMinutes { get; set; } = 45;
    public int BreakDurationSeconds { get; set; } = 180;
    public bool VoiceAssistantEnabled { get; set; } = true;
    public bool TtsVoiceEnabled { get; set; } = true;
    public bool LiveCaptionsEnabled { get; set; } = true;
    public bool QuietVoiceDuringMusic { get; set; } = true;
    public bool DuckMediaDuringSpeech { get; set; } = true;
    public bool StandbyPrivacyEnabled { get; set; } = true;
    public int StandbyIdleSeconds { get; set; } = 300;
    public bool AutoUpdatesEnabled { get; set; } = true;
    public bool GpuAcceleratedJango { get; set; } = true;
    public int Volume { get; set; } = 62;
    public bool Muted { get; set; } = false;
    public int Brightness { get; set; } = 84;
    public bool WifiEnabled { get; set; } = true;
    public bool BluetoothEnabled { get; set; } = true;
    public string LastWifiName { get; set; } = "Home Wi-Fi";

    // v3.5.0: Glass Finish & Floating / Roaming 3D Robot Companion persistence
    public GlassFinish GlassFinish { get; set; } = GlassFinish.FrostedDark;
    public bool CompanionRoaming { get; set; } = false;
    public double? CompanionLeft { get; set; }
    public double? CompanionTop { get; set; }

    // Talk with the Notch (Gemini Live) local-only encrypted setup
    public string GeminiVoiceName { get; set; } = "Kore";
    public string EncryptedGeminiApiKey { get; set; } = string.Empty;

    // v3.6.0: Wake word, proactive check-ins, talking to-do reminders, Phone Link & Instagram Business API
    public bool WakeWordEnabled { get; set; } = true;
    public bool ProactiveChatsEnabled { get; set; } = true;
    public bool TalkOnDueTodoEnabled { get; set; } = true;
    public string EncryptedInstagramToken { get; set; } = string.Empty;
    public string PairedPhoneName { get; set; } = string.Empty;
    public string EncryptedPhoneLinkKey { get; set; } = string.Empty;

    // v3.7.0: Weather & December Christmas scenes on Privacy, Standby Clock & Break screens + Jango Santa hat
    public bool WeatherBackdropEnabled { get; set; } = true;
    public bool ChristmasSceneEnabled { get; set; } = true;

    // v3.8.0: Writing Copilot & Profile-Aware Browser Copilot local preferences
    public string PreferredWritingTone { get; set; } = "Natural";
    public string DefaultChromeProfile { get; set; } = "Profile 1";
    public Dictionary<string, string> ChromeProfileAliases { get; set; } = new()
    {
        ["personal"] = "Profile 1",
        ["work"] = "Profile 2",
        ["default"] = "Default",
    };

    // v4.1.0 Phase 3: Privacy modes, multi-provider AI routing, structured memory & proactive controls
    public string PrivacyMode { get; set; } = "Private"; // Private | Context | Assistant
    public bool ScreenUnderstandingAuthorized { get; set; } = false;
    public bool NotificationPreviewsAuthorized { get; set; } = false;
    public bool AuthorizedMessagesEnabled { get; set; } = false;
    public string AiProvider { get; set; } = "Gemini"; // Gemini | OpenAI | Anthropic | DeepSeek | OpenRouter | Ollama
    public string AiModel { get; set; } = "gemini-4-hydrogen";
    public string FallbackAiProvider { get; set; } = "OpenAI";
    public string FallbackAiModel { get; set; } = "gpt-4o-mini";
    public string OllamaEndpoint { get; set; } = "http://127.0.0.1:11434";
    public int MemoryRetentionDays { get; set; } = 90;
    public int ProactiveMaxPerDay { get; set; } = 6;
    public bool FloatingAssistantEnabled { get; set; } = false;
    public Dictionary<string, string> EncryptedProviderKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // v4.1.0 Built-in Intelligent Update System policies
    public string UpdateChannel { get; set; } = "stable"; // stable | prerelease
    public bool ManualUpdatesOnly { get; set; } = false;
    public bool NotifyOnUpdateAvailable { get; set; } = true;
    public bool AskBeforeDownloadUpdate { get; set; } = true;
    public bool AskBeforeInstallUpdate { get; set; } = true;
    public bool RequireSignedUpdates { get; set; } = false;
    public string LastUpdateCheckUtc { get; set; } = string.Empty;

    // v4.3.0 Adaptive Intelligence Workspace preferences (additive defaults preserve v4.x user settings)
    public bool AutoAdaptiveMode { get; set; } = true;
    public string? ManualAdaptiveMode { get; set; } = null;
}

public sealed class ShelfEntryRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "file"; // file | folder | text
    public string Name { get; set; } = string.Empty;
    public string PathOrContent { get; set; } = string.Empty;
    public string AddedAt { get; set; } = DateTime.Now.ToString("HH:mm");
}

public sealed class TodoItemRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset? DueAt { get; set; }
    public string DueLabel { get; set; } = "Anytime";
    public bool Completed { get; set; }
    public bool Reminded { get; set; }
}

/// <summary>
/// Persists settings (including GlassFinish, CompanionRoaming, and last robot coordinates),
/// shelf items, and to-dos atomically under %APPDATA%\WindowsNotch.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string DataDirectory { get; }
    public AppSettings Current { get; private set; }
    public List<ShelfEntryRecord> Shelf { get; private set; }
    public List<TodoItemRecord> Todos { get; private set; }

    public SettingsStore()
    {
        DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WindowsNotch");
        Directory.CreateDirectory(DataDirectory);
        Current = Sanitize(LoadJson("settings.json", new AppSettings()));
        Shelf = LoadJson("shelf.json", new List<ShelfEntryRecord>());
        Todos = LoadJson("todos.json", CreateStarterTodos());
    }

    private static AppSettings Sanitize(AppSettings? loaded)
    {
        var cfg = loaded ?? new AppSettings();
        if (!Enum.IsDefined(typeof(GlassFinish), cfg.GlassFinish))
        {
            cfg.GlassFinish = GlassFinish.FrostedDark;
        }
        cfg.Volume = Math.Clamp(cfg.Volume, 0, 100);
        cfg.Brightness = Math.Clamp(cfg.Brightness, 10, 100);
        if (string.IsNullOrWhiteSpace(cfg.LastWifiName))
        {
            cfg.LastWifiName = "Home Wi-Fi";
        }
        if (cfg.CompanionLeft.HasValue && (double.IsNaN(cfg.CompanionLeft.Value) || double.IsInfinity(cfg.CompanionLeft.Value)))
        {
            cfg.CompanionLeft = null;
        }
        if (cfg.CompanionTop.HasValue && (double.IsNaN(cfg.CompanionTop.Value) || double.IsInfinity(cfg.CompanionTop.Value)))
        {
            cfg.CompanionTop = null;
        }
        if (string.IsNullOrWhiteSpace(cfg.GeminiVoiceName))
        {
            cfg.GeminiVoiceName = "Kore";
        }
        if (string.IsNullOrWhiteSpace(cfg.PreferredWritingTone))
        {
            cfg.PreferredWritingTone = "Natural";
        }
        cfg.DefaultChromeProfile = BrowserChatCopilot.SanitizeProfileDirectory(cfg.DefaultChromeProfile) ?? "Profile 1";
        cfg.ChromeProfileAliases ??= new Dictionary<string, string>
        {
            ["personal"] = "Profile 1",
            ["work"] = "Profile 2",
            ["default"] = "Default",
        };
        if (cfg.PrivacyMode is not ("Private" or "Context" or "Assistant"))
        {
            cfg.PrivacyMode = "Private";
        }
        if (string.IsNullOrWhiteSpace(cfg.AiProvider)) cfg.AiProvider = "Gemini";
        if (string.IsNullOrWhiteSpace(cfg.AiModel)) cfg.AiModel = "gemini-4-hydrogen";
        cfg.MemoryRetentionDays = Math.Clamp(cfg.MemoryRetentionDays, 1, 365);
        cfg.ProactiveMaxPerDay = Math.Clamp(cfg.ProactiveMaxPerDay, 0, 20);
        cfg.EncryptedProviderKeys ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        cfg.ManualAdaptiveMode = string.IsNullOrWhiteSpace(cfg.ManualAdaptiveMode)
            ? null
            : cfg.ManualAdaptiveMode.Trim();
        return cfg;
    }

    private string? _cachedGeminiKey;
    private string? _cachedInstagramToken;
    private string? _cachedPhoneLinkKey;

    public bool HasGeminiApiKey => !string.IsNullOrWhiteSpace(GetDecryptedGeminiApiKey());

    public string GetDecryptedGeminiApiKey()
    {
        if (_cachedGeminiKey is not null) return _cachedGeminiKey;
        if (string.IsNullOrWhiteSpace(Current.EncryptedGeminiApiKey))
        {
            _cachedGeminiKey = string.Empty;
            return string.Empty;
        }
        _cachedGeminiKey = LocalDpapiSecretStore.UnprotectString(Current.EncryptedGeminiApiKey);
        return _cachedGeminiKey;
    }

    public void SetGeminiApiKey(string plainKey)
    {
        var clean = string.IsNullOrWhiteSpace(plainKey) ? string.Empty : plainKey.Trim();
        _cachedGeminiKey = clean;
        Current.EncryptedGeminiApiKey = string.IsNullOrEmpty(clean)
            ? string.Empty
            : LocalDpapiSecretStore.ProtectString(clean);
        Save();
    }

    public bool HasInstagramToken => !string.IsNullOrWhiteSpace(GetDecryptedInstagramToken());

    public string GetDecryptedInstagramToken()
    {
        if (_cachedInstagramToken is not null) return _cachedInstagramToken;
        if (string.IsNullOrWhiteSpace(Current.EncryptedInstagramToken))
        {
            _cachedInstagramToken = string.Empty;
            return string.Empty;
        }
        _cachedInstagramToken = LocalDpapiSecretStore.UnprotectString(Current.EncryptedInstagramToken);
        return _cachedInstagramToken;
    }

    public void SetInstagramToken(string plainToken)
    {
        var clean = string.IsNullOrWhiteSpace(plainToken) ? string.Empty : plainToken.Trim();
        _cachedInstagramToken = clean;
        Current.EncryptedInstagramToken = string.IsNullOrEmpty(clean)
            ? string.Empty
            : LocalDpapiSecretStore.ProtectString(clean);
        Save();
    }

    public string GetDecryptedPhoneLinkKey()
    {
        if (_cachedPhoneLinkKey is not null) return _cachedPhoneLinkKey;
        if (string.IsNullOrWhiteSpace(Current.EncryptedPhoneLinkKey))
        {
            _cachedPhoneLinkKey = string.Empty;
            return string.Empty;
        }
        _cachedPhoneLinkKey = LocalDpapiSecretStore.UnprotectString(Current.EncryptedPhoneLinkKey);
        return _cachedPhoneLinkKey;
    }

    public void SetPhoneLinkPairing(string deviceName, string plainKey)
    {
        Current.PairedPhoneName = string.IsNullOrWhiteSpace(deviceName) ? string.Empty : deviceName.Trim();
        var clean = string.IsNullOrWhiteSpace(plainKey) ? string.Empty : plainKey.Trim();
        _cachedPhoneLinkKey = clean;
        Current.EncryptedPhoneLinkKey = string.IsNullOrEmpty(clean)
            ? string.Empty
            : LocalDpapiSecretStore.ProtectString(clean);
        Save();
    }

    private readonly Dictionary<string, string> _cachedProviderKeys = new(StringComparer.OrdinalIgnoreCase);

    public string GetDecryptedProviderKey(string provider)
    {
        if (string.IsNullOrWhiteSpace(provider)) return string.Empty;
        if (provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            return GetDecryptedGeminiApiKey();
        }
        if (_cachedProviderKeys.TryGetValue(provider, out var cached)) return cached;
        if (Current.EncryptedProviderKeys.TryGetValue(provider, out var enc) && !string.IsNullOrWhiteSpace(enc))
        {
            var plain = LocalDpapiSecretStore.UnprotectString(enc);
            _cachedProviderKeys[provider] = plain;
            return plain;
        }
        _cachedProviderKeys[provider] = string.Empty;
        return string.Empty;
    }

    public void SetProviderKey(string provider, string plainKey)
    {
        if (string.IsNullOrWhiteSpace(provider)) return;
        if (provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            SetGeminiApiKey(plainKey);
            return;
        }
        var clean = string.IsNullOrWhiteSpace(plainKey) ? string.Empty : plainKey.Trim();
        _cachedProviderKeys[provider] = clean;
        if (string.IsNullOrEmpty(clean))
        {
            Current.EncryptedProviderKeys.Remove(provider);
        }
        else
        {
            Current.EncryptedProviderKeys[provider] = LocalDpapiSecretStore.ProtectString(clean);
        }
        Save();
    }

    private static List<TodoItemRecord> CreateStarterTodos() => new()
    {
        new TodoItemRecord
        {
            Title = "Call mom",
            DueAt = DateTimeOffset.Now.AddHours(1),
            DueLabel = "In 1 hr",
            Completed = false,
        },
        new TodoItemRecord
        {
            Title = "Explore Windows Notch tabs & drag a file onto Shelf",
            DueAt = DateTimeOffset.Now.AddHours(2),
            DueLabel = "In 2 hr",
            Completed = false,
        },
    };

    private T LoadJson<T>(string fileName, T fallback)
    {
        var path = Path.Combine(DataDirectory, fileName);
        if (!File.Exists(path)) return fallback;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8), JsonOpts) ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private void SaveJson<T>(string fileName, T data)
    {
        try
        {
            var path = Path.Combine(DataDirectory, fileName);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, JsonOpts), Encoding.UTF8);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Safe atomic persistence fallback
        }
    }

    public void Save() => SaveJson("settings.json", Current);
    public void SaveShelf() => SaveJson("shelf.json", Shelf);
    public void SaveTodos() => SaveJson("todos.json", Todos);
}
