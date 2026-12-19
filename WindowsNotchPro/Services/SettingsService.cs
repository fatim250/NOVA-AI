using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace WindowsNotchPro.Services;

// NotchSettings is canonically defined in SettingsStore.cs and shared across SettingsService and SettingsStore.

public sealed class SettingsService
{
    private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = Nova.Core.Migration.NovaUnifiedPaths.StartupRegistryValueName;

    private readonly SettingsStore _store;
    private readonly object _lock = new();

    public SettingsStore Store => _store;
    public Nova.Core.Migration.MigrationResult LastMigrationResult { get; private set; }
    public NotchSettings Current { get; private set; }

    public SettingsService() : this(new SettingsStore(AuditLogger.Instance))
    {
    }

    public SettingsService(SettingsStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        var dir = Path.GetDirectoryName(_store.SettingsPath) ?? Nova.Core.Migration.NovaUnifiedPaths.UnifiedDataDir;
        Directory.CreateDirectory(dir);

        var migrator = new Nova.Core.Migration.NovaLegacyMigrationService();
        LastMigrationResult = migrator.RunIfNeeded(dir);
        if (LastMigrationResult.Executed)
        {
            AuditLogger.Instance.Log(
                "migration",
                LastMigrationResult.Succeeded ? "legacy_migrated" : "legacy_migration_failed",
                LastMigrationResult.Succeeded ? "allowed" : "warning",
                LastMigrationResult.Summary);
        }

        Current = LoadInitial();
        _store.SettingsChanged += OnStoreSettingsChanged;

        if (LastMigrationResult.Executed && LastMigrationResult.Succeeded)
        {
            Current.MigrationSummary = LastMigrationResult.Summary;
            Save();
        }
    }

    private void OnStoreSettingsChanged(NotchSettings updated)
    {
        lock (_lock)
        {
            Current = updated;
        }
    }

    private NotchSettings LoadInitial()
    {
        var loaded = _store.Load();
        if (File.Exists(_store.SettingsPath) || File.Exists(_store.BackupPath))
        {
            return loaded;
        }

        // Auto-bootstrap Gemini or OpenAI key from environment for brand-new profiles
        var envGemini = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        var envOpenAi = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (!string.IsNullOrWhiteSpace(envGemini))
        {
            loaded.AiProvider = "Gemini";
            loaded.AiModel = "gemini-4-hydrogen";
            var sealedKey = SealApiKey(envGemini.Trim());
            loaded.EncryptedApiKeyBase64 = sealedKey;
            loaded.EncryptedProviderKeys["Gemini"] = sealedKey;
        }
        else if (!string.IsNullOrWhiteSpace(envOpenAi))
        {
            loaded.AiProvider = "OpenAI";
            loaded.AiModel = "gpt-4o-mini";
            loaded.AiEndpoint = "https://api.openai.com/v1";
            var sealedKey = SealApiKey(envOpenAi.Trim());
            loaded.EncryptedApiKeyBase64 = sealedKey;
            loaded.EncryptedProviderKeys["OpenAI"] = sealedKey;
        }

        return loaded;
    }

    public void Save()
    {
        lock (_lock)
        {
            _store.Save(Current);
        }
    }

    public void ReloadFromStore()
    {
        lock (_lock)
        {
            Current = _store.Load();
        }
    }

    public void SetApiKey(string plainApiKey)
    {
        if (string.IsNullOrWhiteSpace(plainApiKey))
        {
            Current.EncryptedApiKeyBase64 = string.Empty;
        }
        else
        {
            Current.EncryptedApiKeyBase64 = SealApiKey(plainApiKey.Trim());
        }
        Save();
    }

    public string GetApiKey()
    {
        if (string.IsNullOrWhiteSpace(Current.EncryptedApiKeyBase64))
        {
            return Current.AiProvider switch
            {
                "Gemini" => Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? string.Empty,
                "OpenAI" => Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? string.Empty,
                _ => string.Empty
            };
        }

        try
        {
            var cipher = Convert.FromBase64String(Current.EncryptedApiKeyBase64);
            var plain = NativeInterop.UnprotectBytes(cipher);
            try
            {
                return Encoding.UTF8.GetString(plain);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch
        {
            return string.Empty;
        }
    }

    public bool HasApiKey => !string.IsNullOrWhiteSpace(GetApiKeyForProvider(Current.AiProvider));

    public void SetApiKeyForProvider(string provider, string plainApiKey)
    {
        if (string.IsNullOrWhiteSpace(provider)) return;
        Current.EncryptedProviderKeys ??= new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(plainApiKey))
        {
            Current.EncryptedProviderKeys.Remove(provider);
            if (provider.Equals(Current.AiProvider, StringComparison.OrdinalIgnoreCase))
            {
                Current.EncryptedApiKeyBase64 = string.Empty;
            }
        }
        else
        {
            var sealedKey = SealApiKey(plainApiKey.Trim());
            Current.EncryptedProviderKeys[provider] = sealedKey;
            if (provider.Equals(Current.AiProvider, StringComparison.OrdinalIgnoreCase))
            {
                Current.EncryptedApiKeyBase64 = sealedKey;
            }
        }
        Save();
    }

    public string GetApiKeyForProvider(string provider)
    {
        var norm = (provider ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(norm)) return string.Empty;

        if (Current.EncryptedProviderKeys is not null &&
            Current.EncryptedProviderKeys.TryGetValue(norm, out var perProviderEnc) &&
            !string.IsNullOrWhiteSpace(perProviderEnc))
        {
            return UnsealApiKey(perProviderEnc);
        }

        if (norm.Equals(Current.AiProvider, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(Current.EncryptedApiKeyBase64))
        {
            return UnsealApiKey(Current.EncryptedApiKeyBase64);
        }

        return norm.ToLowerInvariant() switch
        {
            "gemini" => Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? string.Empty,
            "openai" => Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? string.Empty,
            "anthropic" => Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") ?? string.Empty,
            "deepseek" => Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY") ?? string.Empty,
            "openrouter" => Environment.GetEnvironmentVariable("OPENROUTER_API_KEY") ?? string.Empty,
            _ => string.Empty,
        };
    }

    private static string UnsealApiKey(string base64Cipher)
    {
        try
        {
            var cipher = Convert.FromBase64String(base64Cipher);
            var plain = NativeInterop.UnprotectBytes(cipher);
            try
            {
                return Encoding.UTF8.GetString(plain);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch
        {
            return string.Empty;
        }
    }

    public bool SetStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, writable: true);
            if (key is null) return false;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(RunValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }

            Current.StartWithWindows = enabled;
            Save();
            AuditLogger.Instance.Log("settings", "startup_toggle", "allowed", $"StartWithWindows={enabled}");
            return true;
        }
        catch (Exception ex)
        {
            AuditLogger.Instance.Log("settings", "startup_toggle", "warning", ex.Message);
            return false;
        }
    }

    private static string SealApiKey(string plain)
    {
        var bytes = Encoding.UTF8.GetBytes(plain);
        try
        {
            var cipher = NativeInterop.ProtectBytes(bytes);
            return Convert.ToBase64String(cipher);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
