using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WindowsNotchPro.Services;

public sealed class AuditLogger
{
    public static AuditLogger Instance { get; } = new();

    private readonly object _writeLock = new();
    private readonly string _logPath;
    private string _prevHash = "0000000000000000";

    private AuditLogger()
    {
        var dir = Nova.Core.Migration.NovaUnifiedPaths.UnifiedDataDir;
        Directory.CreateDirectory(dir);
        _logPath = Path.Combine(dir, "audit.jsonl");
        _prevHash = LoadLastEntryHash(_logPath);
    }

    public void Log(string category, string eventName, string status, string detail, string actor = "nova")
    {
        var safeDetail = NovaAuditRedactor.Redact(detail);
        lock (_writeLock)
        {
            var timestamp = DateTimeOffset.UtcNow.ToString("O");
            var hashInput = $"{_prevHash}|{timestamp}|{category}|{eventName}|{status}|{safeDetail}|{actor}";
            var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(hashInput));
            var entryHash = Convert.ToHexString(hashBytes)[..16].ToLowerInvariant();

            var payload = new
            {
                timestamp,
                category,
                @event = eventName,
                status,
                detail = safeDetail,
                actor,
                prevHash = _prevHash,
                entryHash
            };

            var line = JsonSerializer.Serialize(payload);
            File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8);
            _prevHash = entryHash;
        }
    }

    public void LogSecurityDecision(string action, string decision, string detail, string actor = "nova")
    {
        var normalized = (decision ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "denied" => "denied",
            "approved" => "approved",
            "executed" => "executed",
            "approval_required" => "approval_required",
            _ => "allowed",
        };
        Log("security", action, normalized, detail, actor);
    }

    private static string LoadLastEntryHash(string logPath)
    {
        try
        {
            if (!File.Exists(logPath)) return "0000000000000000";
            string? lastLine = null;
            foreach (var line in File.ReadLines(logPath, Encoding.UTF8))
            {
                if (!string.IsNullOrWhiteSpace(line)) lastLine = line;
            }
            if (string.IsNullOrWhiteSpace(lastLine)) return "0000000000000000";
            using var doc = JsonDocument.Parse(lastLine);
            if (doc.RootElement.TryGetProperty("entryHash", out var hashEl))
            {
                var h = hashEl.GetString();
                if (!string.IsNullOrWhiteSpace(h)) return h;
            }
        }
        catch
        {
            // Keep genesis hash if existing file cannot be parsed
        }
        return "0000000000000000";
    }
}
