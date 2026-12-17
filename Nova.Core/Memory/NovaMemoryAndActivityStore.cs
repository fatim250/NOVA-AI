using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nova.Core.Security;

namespace Nova.Core.Memory;

public enum PrivacyOperatingMode
{
    Private,
    Context,
    Assistant,
}

public enum StructuredMemoryCategory
{
    Preferences,
    Workflows,
    Projects,
    CompletedTasks,
    Reference,
    TempContext,
}

public sealed class StructuredMemoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public StructuredMemoryCategory Category { get; set; } = StructuredMemoryCategory.Preferences;
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string Source { get; set; } = "user_explicit";
    public bool ApprovedByUser { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAtUtc { get; set; }
    public double Confidence { get; set; } = 0.9;
    public int ReinforcementCount { get; set; } = 1;
}

public sealed record MemorySearchHit(
    StructuredMemoryEntry Entry,
    double Score,
    string MatchedReason);

public sealed record MemorySaveOutcome(
    bool Saved,
    bool MergedDuplicate,
    StructuredMemoryEntry? Entry,
    string Reason);

/// <summary>
/// Thread-safe, atomic, privacy-guarded searchable 6-category long-term memory store.
/// Supports duplicate merging, freshness/confidence scoring, TTL expiration, and redacted JSON export/import.
/// </summary>
public sealed class NovaStructuredMemoryStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _sync = new();
    private readonly List<StructuredMemoryEntry> _entries = new();
    private readonly string? _storagePath;
    private readonly int _maxEntries;

    public NovaStructuredMemoryStore(string? storagePath = null, int maxEntries = 150)
    {
        _storagePath = storagePath;
        _maxEntries = Math.Clamp(maxEntries, 20, 500);
        if (!string.IsNullOrWhiteSpace(_storagePath))
        {
            var dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            LoadFromDisk();
        }
    }

    public IReadOnlyList<StructuredMemoryEntry> ListAll(bool includeExpired = false)
    {
        lock (_sync)
        {
            if (!includeExpired) PruneExpiredUnlocked();
            return _entries.Select(Clone).ToList();
        }
    }

    public MemorySaveOutcome AddOrMerge(
        StructuredMemoryCategory category,
        string title,
        string content,
        string source = "user_explicit",
        bool approvedByUser = true,
        int retentionDays = 90)
    {
        var srcLower = (source ?? "user_explicit").Trim().ToLowerInvariant();
        if (!approvedByUser && (srcLower.Contains("screenshot") || srcLower.Contains("screen") || srcLower.Contains("private") || srcLower.Contains("message")))
        {
            return new MemorySaveOutcome(false, false, null, "Explicit user approval is required before storing captured context.");
        }

        var safeTitle = NovaSecretRedactor.Redact((title ?? string.Empty).Trim());
        var safeContent = NovaSecretRedactor.Redact((content ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(safeTitle) || string.IsNullOrWhiteSpace(safeContent))
        {
            return new MemorySaveOutcome(false, false, null, "Title and content are required.");
        }
        if (safeTitle.Length > 120) safeTitle = safeTitle[..120];
        if (safeContent.Length > 2000) safeContent = safeContent[..2000] + "…";

        var now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            PruneExpiredUnlocked();
            var existing = _entries.FirstOrDefault(e =>
                e.Category == category &&
                string.Equals(e.Title.Trim(), safeTitle, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                if (!existing.Content.Contains(safeContent, StringComparison.OrdinalIgnoreCase))
                {
                    existing.Content = safeContent.Length >= existing.Content.Length
                        ? safeContent
                        : $"{existing.Content}\n{safeContent}";
                    if (existing.Content.Length > 2000) existing.Content = existing.Content[..2000];
                }
                existing.UpdatedAtUtc = now;
                existing.ReinforcementCount += 1;
                existing.Confidence = Math.Min(1.0, existing.Confidence + 0.05);
                existing.ExpiresAtUtc = category == StructuredMemoryCategory.TempContext
                    ? now.AddHours(24)
                    : now.AddDays(Math.Clamp(retentionDays, 1, 365));
                SaveToDiskUnlocked();
                return new MemorySaveOutcome(true, true, Clone(existing), "Merged and reinforced existing memory entry.");
            }

            var created = new StructuredMemoryEntry
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                Category = category,
                Title = safeTitle,
                Content = safeContent,
                Source = srcLower,
                ApprovedByUser = approvedByUser,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ExpiresAtUtc = category == StructuredMemoryCategory.TempContext
                    ? now.AddHours(24)
                    : now.AddDays(Math.Clamp(retentionDays, 1, 365)),
                Confidence = approvedByUser ? 0.92 : 0.72,
                ReinforcementCount = 1,
            };

            _entries.Insert(0, created);
            if (_entries.Count > _maxEntries)
            {
                _entries.RemoveRange(_maxEntries, _entries.Count - _maxEntries);
            }
            SaveToDiskUnlocked();
            return new MemorySaveOutcome(true, false, Clone(created), "Stored in structured memory.");
        }
    }

    public bool DeleteById(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        lock (_sync)
        {
            int removed = _entries.RemoveAll(e => string.Equals(e.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
            if (removed > 0) SaveToDiskUnlocked();
            return removed > 0;
        }
    }

    public IReadOnlyList<MemorySearchHit> Search(
        string? query,
        StructuredMemoryCategory? categoryFilter = null,
        int limit = 8)
    {
        var terms = (query ?? string.Empty)
            .ToLowerInvariant()
            .Split(new[] { ' ', ',', '.', ':', ';', '/', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Distinct()
            .Take(12)
            .ToArray();

        var now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            PruneExpiredUnlocked();
            var candidates = _entries
                .Where(e => categoryFilter is null || e.Category == categoryFilter.Value);

            var scored = new List<MemorySearchHit>();
            foreach (var entry in candidates)
            {
                var titleLower = entry.Title.ToLowerInvariant();
                var contentLower = entry.Content.ToLowerInvariant();

                double keywordScore = 0;
                int matchedTerms = 0;
                if (terms.Length == 0)
                {
                    keywordScore = 1.0;
                }
                else
                {
                    foreach (var term in terms)
                    {
                        if (titleLower.Contains(term, StringComparison.Ordinal))
                        {
                            keywordScore += 2.5;
                            matchedTerms++;
                        }
                        else if (contentLower.Contains(term, StringComparison.Ordinal))
                        {
                            keywordScore += 1.25;
                            matchedTerms++;
                        }
                    }
                    if (matchedTerms == 0) continue;
                }

                double ageDays = Math.Max(0, (now - entry.UpdatedAtUtc).TotalDays);
                double freshnessWeight = Math.Max(0.25, 1.0 - (ageDays / 180.0));
                double score = Math.Round((keywordScore * entry.Confidence * freshnessWeight) + Math.Min(0.4, (entry.ReinforcementCount - 1) * 0.1), 3);

                scored.Add(new MemorySearchHit(
                    Clone(entry),
                    score,
                    terms.Length == 0
                        ? $"Recent {entry.Category} memory"
                        : $"Matched {matchedTerms}/{terms.Length} query term(s) in {entry.Category}"));
            }

            return scored
                .OrderByDescending(h => h.Score)
                .ThenByDescending(h => h.Entry.UpdatedAtUtc)
                .Take(Math.Clamp(limit, 1, 50))
                .ToList();
        }
    }

    public string ExportRedactedJson()
    {
        lock (_sync)
        {
            PruneExpiredUnlocked();
            var safe = _entries.Select(e => new StructuredMemoryEntry
            {
                Id = e.Id,
                Category = e.Category,
                Title = NovaSecretRedactor.Redact(e.Title),
                Content = NovaSecretRedactor.Redact(e.Content),
                Source = e.Source,
                ApprovedByUser = e.ApprovedByUser,
                CreatedAtUtc = e.CreatedAtUtc,
                UpdatedAtUtc = e.UpdatedAtUtc,
                ExpiresAtUtc = e.ExpiresAtUtc,
                Confidence = e.Confidence,
                ReinforcementCount = e.ReinforcementCount,
            }).ToList();
            return JsonSerializer.Serialize(safe, JsonOpts);
        }
    }

    public (int Imported, int Skipped) ImportRedactedJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (0, 0);
        List<StructuredMemoryEntry>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<List<StructuredMemoryEntry>>(json, JsonOpts);
        }
        catch
        {
            return (0, 0);
        }

        if (parsed is null || parsed.Count == 0) return (0, 0);
        int imported = 0;
        int skipped = 0;
        foreach (var item in parsed.Take(_maxEntries))
        {
            var outcome = AddOrMerge(
                item.Category,
                item.Title,
                item.Content,
                string.IsNullOrWhiteSpace(item.Source) ? "imported" : item.Source,
                approvedByUser: true);
            if (outcome.Saved) imported++;
            else skipped++;
        }
        return (imported, skipped);
    }

    private void PruneExpiredUnlocked()
    {
        var now = DateTimeOffset.UtcNow;
        int removed = _entries.RemoveAll(e => e.ExpiresAtUtc.HasValue && e.ExpiresAtUtc.Value <= now);
        if (removed > 0) SaveToDiskUnlocked();
    }

    private void LoadFromDisk()
    {
        if (string.IsNullOrWhiteSpace(_storagePath) || !File.Exists(_storagePath)) return;
        try
        {
            var raw = File.ReadAllText(_storagePath, Encoding.UTF8);
            var list = JsonSerializer.Deserialize<List<StructuredMemoryEntry>>(raw, JsonOpts);
            if (list is not null)
            {
                _entries.AddRange(list.Take(_maxEntries));
                PruneExpiredUnlocked();
            }
        }
        catch
        {
            // Keep resilient on corrupted disk cache
        }
    }

    private void SaveToDiskUnlocked()
    {
        if (string.IsNullOrWhiteSpace(_storagePath)) return;
        try
        {
            var tmp = _storagePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_entries, JsonOpts), Encoding.UTF8);
            File.Move(tmp, _storagePath, overwrite: true);
        }
        catch
        {
            // Ignore transient IO locks
        }
    }

    private static StructuredMemoryEntry Clone(StructuredMemoryEntry e) => new()
    {
        Id = e.Id,
        Category = e.Category,
        Title = e.Title,
        Content = e.Content,
        Source = e.Source,
        ApprovedByUser = e.ApprovedByUser,
        CreatedAtUtc = e.CreatedAtUtc,
        UpdatedAtUtc = e.UpdatedAtUtc,
        ExpiresAtUtc = e.ExpiresAtUtc,
        Confidence = e.Confidence,
        ReinforcementCount = e.ReinforcementCount,
    };
}

public sealed record VerifiedActivityEntry(
    string Id,
    DateTimeOffset TimestampUtc,
    string Category,
    string Action,
    string Outcome,
    string EvidenceSource,
    bool Verified,
    string Detail);

/// <summary>
/// Searchable, bounded, secret-redacted Verified Activity History ledger for NOVA desktop and tests.
/// </summary>
public sealed class NovaActivityHistoryStore
{
    private readonly object _sync = new();
    private readonly List<VerifiedActivityEntry> _entries = new();
    private readonly string? _jsonlPath;
    private readonly int _maxEntries;

    public NovaActivityHistoryStore(string? jsonlPath = null, int maxEntries = 200)
    {
        _jsonlPath = jsonlPath;
        _maxEntries = Math.Clamp(maxEntries, 20, 1000);
        if (!string.IsNullOrWhiteSpace(_jsonlPath))
        {
            var dir = Path.GetDirectoryName(_jsonlPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            LoadTail();
        }
    }

    public VerifiedActivityEntry Record(
        string category,
        string action,
        string outcome,
        string evidenceSource,
        bool verified,
        string detail)
    {
        var safeSource = (evidenceSource ?? "unverified").Trim();
        bool finalVerified = verified &&
            !string.Equals(safeSource, "model", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(safeSource, "llm", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(safeSource, "ai_claim", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(safeSource, "unverified", StringComparison.OrdinalIgnoreCase);

        var entry = new VerifiedActivityEntry(
            Guid.NewGuid().ToString("N")[..10],
            DateTimeOffset.UtcNow,
            NovaSecretRedactor.Redact(string.IsNullOrWhiteSpace(category) ? "general" : category.Trim()),
            NovaSecretRedactor.Redact(action ?? string.Empty),
            NovaSecretRedactor.Redact(outcome ?? string.Empty),
            safeSource,
            finalVerified,
            NovaSecretRedactor.Redact(detail ?? string.Empty));

        lock (_sync)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > _maxEntries)
            {
                _entries.RemoveRange(_maxEntries, _entries.Count - _maxEntries);
            }
            if (!string.IsNullOrWhiteSpace(_jsonlPath))
            {
                try
                {
                    File.AppendAllText(_jsonlPath, JsonSerializer.Serialize(entry) + Environment.NewLine, Encoding.UTF8);
                }
                catch { }
            }
        }
        return entry;
    }

    public IReadOnlyList<VerifiedActivityEntry> Search(string? query = null, string? category = null, int limit = 30)
    {
        var q = (query ?? string.Empty).Trim().ToLowerInvariant();
        var cat = (category ?? string.Empty).Trim();
        lock (_sync)
        {
            return _entries
                .Where(e => string.IsNullOrEmpty(cat) || string.Equals(e.Category, cat, StringComparison.OrdinalIgnoreCase))
                .Where(e => string.IsNullOrEmpty(q) ||
                            e.Action.ToLowerInvariant().Contains(q, StringComparison.Ordinal) ||
                            e.Detail.ToLowerInvariant().Contains(q, StringComparison.Ordinal) ||
                            e.Outcome.ToLowerInvariant().Contains(q, StringComparison.Ordinal) ||
                            e.Category.ToLowerInvariant().Contains(q, StringComparison.Ordinal))
                .Take(Math.Clamp(limit, 1, _maxEntries))
                .ToList();
        }
    }

    private void LoadTail()
    {
        if (string.IsNullOrWhiteSpace(_jsonlPath) || !File.Exists(_jsonlPath)) return;
        try
        {
            foreach (var line in File.ReadLines(_jsonlPath, Encoding.UTF8).TakeLast(100).Reverse())
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parsed = JsonSerializer.Deserialize<VerifiedActivityEntry>(line);
                if (parsed is not null) _entries.Add(parsed);
            }
        }
        catch { }
    }
}
