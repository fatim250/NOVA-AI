using System;
using Nova.Core.Intelligence;

namespace WindowsNotchPro.Services;

/// <summary>
/// Thin host-side bridge exposing existing DPAPI-encrypted provider credentials and configured local endpoints
/// from <see cref="SettingsService"/> to <see cref="Nova.Core.Intelligence"/> adapters without duplicating storage
/// or writing plaintext keys.
/// </summary>
public sealed class SettingsCredentialResolver : IProviderCredentialResolver, IProviderEndpointResolver
{
    private readonly SettingsService _settings;

    public SettingsCredentialResolver(SettingsService settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public ProviderCredentialResult ResolveApiKey(string providerId)
    {
        var norm = (providerId ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(norm))
        {
            return ProviderCredentialResult.Missing("Provider", "Provider name is required.");
        }

        var key = _settings.GetApiKeyForProvider(norm);
        if (string.IsNullOrWhiteSpace(key))
        {
            return ProviderCredentialResult.Missing(norm);
        }

        bool fromEncryptedStore =
            (_settings.Current.EncryptedProviderKeys is not null &&
             _settings.Current.EncryptedProviderKeys.TryGetValue(norm, out var cipher) &&
             !string.IsNullOrWhiteSpace(cipher)) ||
            (norm.Equals(_settings.Current.AiProvider, StringComparison.OrdinalIgnoreCase) &&
             !string.IsNullOrWhiteSpace(_settings.Current.EncryptedApiKeyBase64));

        return ProviderCredentialResult.Present(
            key,
            sourceLabel: fromEncryptedStore ? "dpapi_settings" : "environment");
    }

    public bool HasApiKey(string providerId)
    {
        var norm = (providerId ?? string.Empty).Trim();
        if (norm.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return !string.IsNullOrWhiteSpace(_settings.GetApiKeyForProvider(norm));
    }

    public string? ResolveEndpoint(string providerId)
    {
        var norm = (providerId ?? string.Empty).Trim();
        if (norm.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrWhiteSpace(_settings.Current.OllamaEndpoint)
                ? OllamaProviderAdapter.DefaultEndpoint
                : _settings.Current.OllamaEndpoint.Trim();
        }
        return null;
    }
}
