using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Memory;
using Nova.Core.Security;

namespace Nova.Core.Intelligence;

/// <summary>
/// Explicit permission and privacy policy governing <see cref="StructuredMemoryBridge"/>.
/// Defaults follow least-privilege: Private mode blocks automatic memory retrieval and writes.
/// </summary>
public sealed record MemoryAccessPolicy(
    bool MemoryRetrievalEnabled = true,
    bool AllowRetrievalInPrivateMode = false,
    bool AllowSaveInPrivateMode = false,
    int DefaultRetentionDays = 90,
    int MaxRetrievedEntries = 5);

/// <summary>
/// Privacy-bounded, approval-aware <see cref="IMemoryBridge"/> wrapping the existing
/// <see cref="NovaStructuredMemoryStore"/> so Phase 2 never creates a second memory database.
/// </summary>
public sealed class StructuredMemoryBridge : IMemoryBridge
{
    private readonly NovaStructuredMemoryStore _store;
    private readonly MemoryAccessPolicy _policy;

    public StructuredMemoryBridge(
        NovaStructuredMemoryStore store,
        MemoryAccessPolicy? policy = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _policy = policy ?? new MemoryAccessPolicy();
    }

    public MemoryAccessPolicy Policy => _policy;

    public Task<IReadOnlyList<MemorySearchHit>> RetrieveRelevantAsync(
        string query,
        PrivacyOperatingMode privacyMode,
        int maxResults = 5,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_policy.MemoryRetrievalEnabled)
        {
            return Task.FromResult<IReadOnlyList<MemorySearchHit>>(Array.Empty<MemorySearchHit>());
        }

        if (privacyMode == PrivacyOperatingMode.Private && !_policy.AllowRetrievalInPrivateMode)
        {
            return Task.FromResult<IReadOnlyList<MemorySearchHit>>(Array.Empty<MemorySearchHit>());
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            // Never dump all user memory when no specific query is provided.
            return Task.FromResult<IReadOnlyList<MemorySearchHit>>(Array.Empty<MemorySearchHit>());
        }

        int boundedLimit = Math.Clamp(maxResults, 1, Math.Max(1, _policy.MaxRetrievedEntries));
        var now = DateTimeOffset.UtcNow;

        var rawHits = _store.Search(query.Trim(), categoryFilter: null, limit: Math.Min(50, boundedLimit * 3));
        var filtered = new List<MemorySearchHit>(boundedLimit);

        foreach (var hit in rawHits)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!hit.Entry.ApprovedByUser)
            {
                continue;
            }

            if (hit.Entry.ExpiresAtUtc.HasValue && hit.Entry.ExpiresAtUtc.Value <= now)
            {
                continue;
            }

            var safeTitle = NovaSecretRedactor.Redact(hit.Entry.Title);
            var safeContent = NovaSecretRedactor.Redact(hit.Entry.Content);
            if (string.IsNullOrWhiteSpace(safeTitle) || string.IsNullOrWhiteSpace(safeContent))
            {
                continue;
            }

            var safeEntry = new StructuredMemoryEntry
            {
                Id = hit.Entry.Id,
                Category = hit.Entry.Category,
                Title = safeTitle,
                Content = safeContent,
                Source = hit.Entry.Source,
                ApprovedByUser = true,
                CreatedAtUtc = hit.Entry.CreatedAtUtc,
                UpdatedAtUtc = hit.Entry.UpdatedAtUtc,
                ExpiresAtUtc = hit.Entry.ExpiresAtUtc,
                Confidence = hit.Entry.Confidence,
                ReinforcementCount = hit.Entry.ReinforcementCount,
            };

            filtered.Add(hit with { Entry = safeEntry });
            if (filtered.Count >= boundedLimit)
            {
                break;
            }
        }

        return Task.FromResult<IReadOnlyList<MemorySearchHit>>(filtered);
    }

    public Task<MemorySaveOutcome> SaveApprovedPreferenceAsync(
        StructuredMemoryCategory category,
        string title,
        string content,
        bool approvedByUser,
        PrivacyOperatingMode privacyMode,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!approvedByUser)
        {
            return Task.FromResult(new MemorySaveOutcome(
                Saved: false,
                MergedDuplicate: false,
                Entry: null,
                Reason: "Explicit user approval is required before storing long-term memory."));
        }

        if (privacyMode == PrivacyOperatingMode.Private && !_policy.AllowSaveInPrivateMode)
        {
            return Task.FromResult(new MemorySaveOutcome(
                Saved: false,
                MergedDuplicate: false,
                Entry: null,
                Reason: "Memory writes are disabled in Private mode unless explicitly allowed."));
        }

        var safeTitle = NovaSecretRedactor.Redact(title).Trim();
        var safeContent = NovaSecretRedactor.Redact(content).Trim();
        if (string.IsNullOrWhiteSpace(safeTitle) || string.IsNullOrWhiteSpace(safeContent))
        {
            return Task.FromResult(new MemorySaveOutcome(
                Saved: false,
                MergedDuplicate: false,
                Entry: null,
                Reason: "Memory title and content must be non-empty after secret redaction."));
        }

        var outcome = _store.AddOrMerge(
            category: category,
            title: safeTitle,
            content: safeContent,
            source: "user_explicit",
            approvedByUser: true,
            retentionDays: Math.Clamp(_policy.DefaultRetentionDays, 1, 365));

        return Task.FromResult(outcome);
    }
}
