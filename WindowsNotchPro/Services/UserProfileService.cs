using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Nova.Core.Security;

namespace WindowsNotchPro.Services;

public sealed class NovaUserProfile
{
    public string DisplayName { get; set; } = string.Empty;
    public string PreferredTone { get; set; } = "Natural";
    public List<string> Notes { get; set; } = new();
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record TalkMemoryTurn(
    string Role,
    string Text,
    DateTimeOffset TimestampUtc);

/// <summary>
/// Migrated user profile &amp; 300-exchange talk memory service from WindowsNotch
/// into unified %LocalAppData%\NOVA. Complements NovaContextIntelligenceService without
/// duplicating StructuredMemoryCategory/StructuredMemoryEntry.
/// </summary>
public sealed class UserProfileService
{
    private const int MaxTalkTurns = 300;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly object _sync = new();
    private readonly string _profilePath;
    private readonly string _talkMemoryPath;

    public NovaUserProfile Profile { get; private set; }
    private readonly List<TalkMemoryTurn> _talkHistory;

    public UserProfileService(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _profilePath = Path.Combine(dataDirectory, "user-profile.json");
        _talkMemoryPath = Path.Combine(dataDirectory, "talk-memory.json");
        Profile = LoadJson(_profilePath, new NovaUserProfile());
        _talkHistory = LoadJson(_talkMemoryPath, new List<TalkMemoryTurn>());
    }

    public void UpdateDisplayName(string name)
    {
        lock (_sync)
        {
            Profile.DisplayName = NovaSecretRedactor.Redact((name ?? string.Empty).Trim());
            Profile.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveJson(_profilePath, Profile);
        }
    }

    public void AddProfileNote(string note)
    {
        var clean = NovaSecretRedactor.Redact((note ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(clean)) return;
        lock (_sync)
        {
            if (!Profile.Notes.Any(n => string.Equals(n, clean, StringComparison.OrdinalIgnoreCase)))
            {
                Profile.Notes.Insert(0, clean);
                if (Profile.Notes.Count > 100) Profile.Notes.RemoveRange(100, Profile.Notes.Count - 100);
                Profile.UpdatedAtUtc = DateTimeOffset.UtcNow;
                SaveJson(_profilePath, Profile);
            }
        }
    }

    public void RecordTurn(string role, string text)
    {
        var clean = NovaSecretRedactor.Redact((text ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(clean)) return;
        lock (_sync)
        {
            _talkHistory.Add(new TalkMemoryTurn(role, clean, DateTimeOffset.UtcNow));
            if (_talkHistory.Count > MaxTalkTurns)
            {
                _talkHistory.RemoveRange(0, _talkHistory.Count - MaxTalkTurns);
            }
            SaveJson(_talkMemoryPath, _talkHistory);
        }
    }

    public IReadOnlyList<TalkMemoryTurn> GetRecentTurns(int count = 20)
    {
        lock (_sync)
        {
            return _talkHistory.TakeLast(Math.Clamp(count, 1, MaxTalkTurns)).ToList();
        }
    }

    public IReadOnlyList<TalkMemoryTurn> SearchTalkMemory(string query, int limit = 10)
    {
        var q = (query ?? string.Empty).Trim();
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(q)) return GetRecentTurns(limit);
            return _talkHistory
                .Where(t => t.Text.Contains(q, StringComparison.OrdinalIgnoreCase))
                .TakeLast(Math.Clamp(limit, 1, 50))
                .ToList();
        }
    }

    private static T LoadJson<T>(string path, T fallback)
    {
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

    private static void SaveJson<T>(string path, T data)
    {
        try
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, JsonOpts), Encoding.UTF8);
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }
}
