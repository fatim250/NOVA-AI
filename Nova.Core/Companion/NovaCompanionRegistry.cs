using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Nova.Core.Security;

namespace Nova.Core.Companion;

[Flags]
public enum CompanionCapability
{
    None = 0,
    BatteryTelemetry = 1 << 0,
    NotificationsRead = 1 << 1,
    NotificationsReply = 1 << 2,
    FileShare = 1 << 3,
    LinkShare = 1 << 4,
    MediaControl = 1 << 5,
    VoiceBridge = 1 << 6,
    CameraHandoff = 1 << 7,
    FindPhone = 1 << 8,
    DefaultSafeSet = BatteryTelemetry | NotificationsRead | FileShare | LinkShare | FindPhone,
}

public sealed class PairedCompanionDevice
{
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = "Android Phone";
    public string Platform { get; set; } = "Android";
    public string SharedKeyHash { get; set; } = string.Empty;
    public CompanionCapability GrantedCapabilities { get; set; } = CompanionCapability.DefaultSafeSet;
    public DateTimeOffset PairedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public int ReconnectAttempts { get; set; }

    public bool IsActive => RevokedAtUtc is null;
}

public sealed record PairingAttemptOutcome(
    bool Succeeded,
    bool LockedOut,
    string? DeviceId,
    string? IssuedSharedKey,
    string Message);

/// <summary>
/// Phase 5 Android Companion Security & Device Lifecycle Registry.
/// Enforces CSPRNG 6-digit PIN generation, brute-force lockout (5 failures -> 120s cooldown),
/// per-device capability scopes, upload bounds, exponential reconnect backoff, and instant revocation.
/// </summary>
public sealed class NovaCompanionRegistry
{
    public const string ProtocolVersion = "nova-companion-v2";
    public const long MaxLanUploadBytes = 25L * 1024L * 1024L; // 25 MB upload limit
    public const int MaxFailedPairAttempts = 5;
    public static readonly TimeSpan PairLockoutDuration = TimeSpan.FromSeconds(120);

    private readonly object _sync = new();
    private readonly Dictionary<string, PairedCompanionDevice> _devices = new(StringComparer.OrdinalIgnoreCase);
    private string _activePairingCode = string.Empty;
    private int _failedPairAttempts;
    private DateTimeOffset _lockoutUntilUtc = DateTimeOffset.MinValue;

    public bool NativeAndroidAppImplemented => false; // Honest status: architectural foundation only until Android APK builds & passes tests

    public NovaCompanionRegistry()
    {
        RegeneratePairingCode();
    }

    public string CurrentPairingCode
    {
        get { lock (_sync) return _activePairingCode; }
    }

    public string RegeneratePairingCode()
    {
        lock (_sync)
        {
            _activePairingCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            return _activePairingCode;
        }
    }

    public bool IsLockedOut(DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (_sync)
        {
            return now < _lockoutUntilUtc;
        }
    }

    public PairingAttemptOutcome TryCompletePairing(
        string? suppliedCode,
        string? deviceName,
        string platform = "Android",
        CompanionCapability requestedCapabilities = CompanionCapability.DefaultSafeSet,
        DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (_sync)
        {
            if (now < _lockoutUntilUtc)
            {
                var remaining = Math.Ceiling((_lockoutUntilUtc - now).TotalSeconds);
                return new PairingAttemptOutcome(false, true, null, null, $"Too many invalid pairing attempts. Retry in {remaining:0}s.");
            }

            var code = (suppliedCode ?? string.Empty).Trim();
            if (!NovaPayloadIntegrity.FixedTimeEquals(code, _activePairingCode))
            {
                _failedPairAttempts++;
                if (_failedPairAttempts >= MaxFailedPairAttempts)
                {
                    _lockoutUntilUtc = now.Add(PairLockoutDuration);
                    _failedPairAttempts = 0;
                    _activePairingCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
                    return new PairingAttemptOutcome(false, true, null, null, "Invalid pairing code; pairing locked for 120 seconds and PIN rotated.");
                }
                return new PairingAttemptOutcome(false, false, null, null, "Invalid 6-digit pairing code.");
            }

            _failedPairAttempts = 0;
            _lockoutUntilUtc = DateTimeOffset.MinValue;
            _activePairingCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

            var rawKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var deviceId = "dev_" + Guid.NewGuid().ToString("N")[..10];
            var cleanName = string.IsNullOrWhiteSpace(deviceName) ? "Android Phone" : NovaSecretRedactor.Redact(deviceName.Trim());
            var record = new PairedCompanionDevice
            {
                DeviceId = deviceId,
                DeviceName = cleanName,
                Platform = string.IsNullOrWhiteSpace(platform) ? "Android" : platform.Trim(),
                SharedKeyHash = NovaPayloadIntegrity.ComputeSha256Hex(rawKey),
                GrantedCapabilities = requestedCapabilities,
                PairedAtUtc = now,
                LastSeenUtc = now,
            };
            _devices[deviceId] = record;

            return new PairingAttemptOutcome(true, false, deviceId, rawKey, $"Paired {cleanName} ({ProtocolVersion}).");
        }
    }

    public void RegisterPreExistingKey(string deviceName, string sharedKey, CompanionCapability capabilities = CompanionCapability.DefaultSafeSet)
    {
        if (string.IsNullOrWhiteSpace(sharedKey)) return;
        lock (_sync)
        {
            var id = "dev_saved";
            _devices[id] = new PairedCompanionDevice
            {
                DeviceId = id,
                DeviceName = string.IsNullOrWhiteSpace(deviceName) ? "Android Phone" : deviceName.Trim(),
                Platform = "Android",
                SharedKeyHash = NovaPayloadIntegrity.ComputeSha256Hex(sharedKey.Trim()),
                GrantedCapabilities = capabilities,
                PairedAtUtc = DateTimeOffset.UtcNow,
                LastSeenUtc = DateTimeOffset.UtcNow,
            };
        }
    }

    public PairedCompanionDevice? AuthorizeRequest(string? suppliedKey, CompanionCapability requiredCapability = CompanionCapability.None)
    {
        if (string.IsNullOrWhiteSpace(suppliedKey)) return null;
        var candidateHash = NovaPayloadIntegrity.ComputeSha256Hex(suppliedKey.Trim());
        lock (_sync)
        {
            foreach (var dev in _devices.Values)
            {
                if (!dev.IsActive) continue;
                if (NovaPayloadIntegrity.FixedTimeEquals(candidateHash, dev.SharedKeyHash))
                {
                    if (requiredCapability != CompanionCapability.None && (dev.GrantedCapabilities & requiredCapability) == 0)
                    {
                        return null;
                    }
                    dev.LastSeenUtc = DateTimeOffset.UtcNow;
                    dev.ReconnectAttempts = 0;
                    return dev;
                }
            }
            return null;
        }
    }

    public bool RevokeDevice(string deviceId)
    {
        lock (_sync)
        {
            if (_devices.TryGetValue(deviceId, out var dev) && dev.IsActive)
            {
                dev.RevokedAtUtc = DateTimeOffset.UtcNow;
                dev.SharedKeyHash = string.Empty;
                return true;
            }
            return false;
        }
    }

    public int RevokeAll()
    {
        lock (_sync)
        {
            int count = 0;
            foreach (var dev in _devices.Values)
            {
                if (dev.IsActive)
                {
                    dev.RevokedAtUtc = DateTimeOffset.UtcNow;
                    dev.SharedKeyHash = string.Empty;
                    count++;
                }
            }
            return count;
        }
    }

    public IReadOnlyList<PairedCompanionDevice> ListDevices()
    {
        lock (_sync)
        {
            return _devices.Values.ToList();
        }
    }

    public static TimeSpan ComputeReconnectBackoff(int attempt)
    {
        int clamped = Math.Clamp(attempt, 0, 10);
        int seconds = (int)Math.Min(60, Math.Pow(2, clamped));
        return TimeSpan.FromSeconds(seconds);
    }
}
