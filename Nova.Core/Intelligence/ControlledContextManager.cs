using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Memory;
using Nova.Core.Security;

namespace Nova.Core.Intelligence;

/// <summary>
/// Conservative character-to-token estimator used when an exact provider tokenizer is unavailable.
/// Always reports <c>IsEstimated = true</c> and never claims exact token counts.
/// </summary>
public static class ContextBudgetEstimator
{
    public const int ConservativeCharsPerToken = 4;
    public const int MessageOverheadChars = 16;

    public static int EstimateTokens(int characterCount)
    {
        if (characterCount <= 0) return 0;
        return (int)Math.Ceiling(characterCount / (double)ConservativeCharsPerToken);
    }

    public static int EstimateMessageChars(ConversationMessage message) =>
        (message.Content?.Length ?? 0) + MessageOverheadChars;

    public static TokenUsage EstimateInputUsage(int characterCount)
    {
        int est = EstimateTokens(characterCount);
        return new TokenUsage(InputTokens: est, OutputTokens: null, TotalTokens: est, IsEstimated: true);
    }
}

/// <summary>
/// Deterministic bounds and privacy options for <see cref="ControlledContextManager"/>.
/// </summary>
public sealed record ContextAssemblyOptions(
    int UnknownContextLimitChars = 12000,
    int ReservedOutputChars = 2000,
    bool EnableMemoryRetrieval = true,
    int MaxMemoryItems = 4,
    int DefaultMaxContextChars = 16000,
    int DefaultMaxMessages = 24,
    int MinimumBudgetChars = 256);

/// <summary>
/// Detailed outcome of assembling bounded request context, including conservative token estimation,
/// truncation state, memory retrieval counts, and explicit exclusion reasons without leaking private content.
/// </summary>
public sealed record ContextAssemblyResult(
    BoundedConversationView View,
    int EffectiveBudgetChars,
    int EstimatedInputTokens,
    bool IsTokenCountEstimated,
    bool WasTruncated,
    bool MemoryRetrieved,
    int MemoryItemsIncluded,
    string? BudgetError,
    IReadOnlyList<string> ExcludedReasons)
{
    public bool Succeeded => string.IsNullOrWhiteSpace(BudgetError);
}

/// <summary>
/// Bounded, privacy-aware, deterministic context manager implementing <see cref="IControlledContextManager"/>.
/// Preserves system instructions, never silently exceeds known provider limits, enforces conservative
/// defaults for unknown limits, excludes credential-shaped context items, redacts secrets, and retrieves
/// only approved relevant memory via <see cref="IMemoryBridge"/>.
/// </summary>
public sealed class ControlledContextManager : IControlledContextManager
{
    private static readonly string[] SensitiveLabelKeywords =
    {
        "api_key", "apikey", "api key", "secret", "password", "passphrase",
        "credential", "vault.bin", "encryptedapikey", "private_key", "private key",
        "access_token", "refresh_token", "bearer", "client_secret",
    };

    private readonly IMemoryBridge? _memoryBridge;
    private readonly ContextAssemblyOptions _options;

    public ControlledContextManager(
        IMemoryBridge? memoryBridge = null,
        ContextAssemblyOptions? options = null)
    {
        _memoryBridge = memoryBridge;
        _options = options ?? new ContextAssemblyOptions();
    }

    public ContextAssemblyOptions Options => _options;

    public static bool IsSensitiveMetadata(string? label, string? scope)
    {
        var combined = $"{label} {scope}".ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(combined)) return false;
        return SensitiveLabelKeywords.Any(k => combined.Contains(k, StringComparison.Ordinal));
    }

    public IntelligenceValidationResult ValidateContextItem(
        ContextItem item,
        PrivacyOperatingMode privacyMode,
        DateTimeOffset nowUtc)
    {
        if (item is null)
        {
            return IntelligenceValidationResult.Invalid("Context item is null.");
        }

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(item.Id))
        {
            errors.Add("ContextItem.Id is required.");
        }
        if (string.IsNullOrWhiteSpace(item.Content))
        {
            errors.Add("ContextItem.Content is required.");
        }
        if (item.IsExpired(nowUtc))
        {
            errors.Add("Context item has expired.");
        }
        if (IsSensitiveMetadata(item.Label, item.Scope))
        {
            errors.Add("Context item references sensitive credential metadata and is excluded.");
        }
        if (!item.IsAllowedInPrivacyMode(privacyMode))
        {
            errors.Add($"Context item ({item.Source}) is not permitted under {privacyMode} privacy mode or permission state {item.PermissionState}.");
        }

        return IntelligenceValidationResult.FromErrors(errors);
    }

    public async Task<BoundedConversationView> AssembleContextAsync(
        ConversationContext context,
        string userPrompt,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var result = await AssembleForModelAsync(
            context,
            userPrompt,
            modelCapabilities: null,
            nowUtc,
            cancellationToken).ConfigureAwait(false);
        return result.View;
    }

    public async Task<ContextAssemblyResult> AssembleForModelAsync(
        ConversationContext context,
        string userPrompt,
        ModelCapabilities? modelCapabilities,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        int effectiveBudget = ComputeEffectiveBudgetChars(context, modelCapabilities);
        int maxMessages = Math.Max(1, Math.Min(context.MaxMessages, _options.DefaultMaxMessages));
        var excludedReasons = new List<string>();

        var safeSystem = string.IsNullOrWhiteSpace(context.SystemInstruction)
            ? null
            : NovaSecretRedactor.Redact(context.SystemInstruction.Trim());
        var safePrompt = NovaSecretRedactor.Redact(userPrompt ?? string.Empty).Trim();

        int fixedChars = (safeSystem?.Length ?? 0) + safePrompt.Length + ContextBudgetEstimator.MessageOverheadChars;
        if (fixedChars > effectiveBudget)
        {
            var emptyView = new BoundedConversationView(
                ConversationId: context.ConversationId,
                PrivacyMode: context.PrivacyMode,
                SystemInstruction: safeSystem,
                Messages: Array.Empty<ConversationMessage>(),
                AcceptedContextItems: Array.Empty<ContextItem>(),
                FormattedUntrustedBlocks: Array.Empty<string>(),
                DroppedContextCount: context.ContextItems?.Count ?? 0,
                DroppedMessageCount: context.Messages?.Count ?? 0,
                EstimatedCharCount: fixedChars);

            return new ContextAssemblyResult(
                View: emptyView,
                EffectiveBudgetChars: effectiveBudget,
                EstimatedInputTokens: ContextBudgetEstimator.EstimateTokens(fixedChars),
                IsTokenCountEstimated: true,
                WasTruncated: true,
                MemoryRetrieved: false,
                MemoryItemsIncluded: 0,
                BudgetError: $"System instruction and prompt ({fixedChars} chars) exceed the effective context budget ({effectiveBudget} chars). Shorten the prompt or choose a model with a larger context window.",
                ExcludedReasons: new[] { "budget_exceeded_fixed_overhead" });
        }

        int usedChars = fixedChars;

        // Collect existing context items
        var candidateItems = new List<ContextItem>();
        if (context.ContextItems is not null)
        {
            candidateItems.AddRange(context.ContextItems.Where(i => i is not null));
        }

        // Pull explicitly relevant, approved memory through IMemoryBridge when permitted
        bool memoryRetrieved = false;
        int memoryItemsIncluded = 0;
        if (_memoryBridge is not null &&
            _options.EnableMemoryRetrieval &&
            !string.IsNullOrWhiteSpace(safePrompt))
        {
            var hits = await _memoryBridge.RetrieveRelevantAsync(
                safePrompt,
                context.PrivacyMode,
                Math.Max(1, _options.MaxMemoryItems),
                cancellationToken).ConfigureAwait(false);

            memoryRetrieved = hits.Count > 0;
            foreach (var hit in hits)
            {
                candidateItems.Add(new ContextItem(
                    Id: $"mem_{hit.Entry.Id}",
                    Source: ContextSourceKind.RetrievedMemory,
                    Label: hit.Entry.Title,
                    Content: hit.Entry.Content,
                    TimestampUtc: hit.Entry.UpdatedAtUtc,
                    Scope: hit.Entry.Category.ToString(),
                    TimeToLive: TimeSpan.FromMinutes(15),
                    PermissionState: ContextPermissionState.Granted,
                    RelevanceScore: hit.Score,
                    IsUntrusted: false));
            }
        }

        // Prioritize context items by relevance, then recency
        var acceptedContext = new List<ContextItem>();
        var untrustedBlocks = new List<string>();
        int droppedContext = 0;

        foreach (var item in candidateItems
            .OrderByDescending(i => i.RelevanceScore)
            .ThenByDescending(i => i.TimestampUtc))
        {
            var validation = ValidateContextItem(item, context.PrivacyMode, nowUtc);
            if (!validation.IsValid)
            {
                droppedContext++;
                excludedReasons.Add(ClassifyExclusionReason(item, context.PrivacyMode, nowUtc));
                continue;
            }

            int remaining = effectiveBudget - usedChars;
            if (remaining < 64)
            {
                droppedContext++;
                excludedReasons.Add("budget_exceeded");
                continue;
            }

            var safeContent = item.FormatSafeContent(Math.Min(remaining, 1800));
            if (safeContent.Length > remaining)
            {
                droppedContext++;
                excludedReasons.Add("budget_exceeded");
                continue;
            }

            usedChars += safeContent.Length;
            acceptedContext.Add(item with { Content = safeContent });
            if (item.Source == ContextSourceKind.RetrievedMemory)
            {
                memoryItemsIncluded++;
            }
            if (item.IsUntrusted)
            {
                untrustedBlocks.Add(safeContent);
            }
        }

        // Keep most recent messages fitting within MaxMessages and remaining character budget
        var allMessages = (context.Messages ?? Array.Empty<ConversationMessage>())
            .Where(m => m is not null)
            .ToArray();

        int droppedMessages = 0;
        var keptMessages = new List<ConversationMessage>();
        var candidateMessages = allMessages.Length > maxMessages
            ? allMessages[^maxMessages..]
            : allMessages;
        droppedMessages += allMessages.Length - candidateMessages.Length;

        for (int i = candidateMessages.Length - 1; i >= 0; i--)
        {
            var msg = candidateMessages[i];
            var redacted = NovaSecretRedactor.Redact(msg.Content);
            int msgCost = redacted.Length + ContextBudgetEstimator.MessageOverheadChars;

            if (usedChars + msgCost > effectiveBudget)
            {
                droppedMessages += i + 1;
                excludedReasons.Add("history_truncated_for_budget");
                break;
            }

            usedChars += msgCost;
            keptMessages.Add(msg with { Content = redacted });
        }

        keptMessages.Reverse();

        var view = new BoundedConversationView(
            ConversationId: context.ConversationId,
            PrivacyMode: context.PrivacyMode,
            SystemInstruction: safeSystem,
            Messages: keptMessages,
            AcceptedContextItems: acceptedContext,
            FormattedUntrustedBlocks: untrustedBlocks,
            DroppedContextCount: droppedContext,
            DroppedMessageCount: droppedMessages,
            EstimatedCharCount: usedChars);

        return new ContextAssemblyResult(
            View: view,
            EffectiveBudgetChars: effectiveBudget,
            EstimatedInputTokens: ContextBudgetEstimator.EstimateTokens(usedChars),
            IsTokenCountEstimated: true,
            WasTruncated: droppedContext > 0 || droppedMessages > 0,
            MemoryRetrieved: memoryRetrieved,
            MemoryItemsIncluded: memoryItemsIncluded,
            BudgetError: null,
            ExcludedReasons: excludedReasons.Distinct(StringComparer.Ordinal).ToArray());
    }

    private int ComputeEffectiveBudgetChars(ConversationContext context, ModelCapabilities? modelCapabilities)
    {
        int requestedCap = Math.Max(_options.MinimumBudgetChars, Math.Min(context.MaxContextChars, _options.DefaultMaxContextChars));

        if (modelCapabilities?.MaxContextTokens is > 0)
        {
            long knownChars = (long)modelCapabilities.MaxContextTokens.Value * ContextBudgetEstimator.ConservativeCharsPerToken;
            long usableKnownChars = Math.Max(_options.MinimumBudgetChars, knownChars - _options.ReservedOutputChars);
            return (int)Math.Min(requestedCap, usableKnownChars);
        }

        // Never assume an unbounded unknown context limit
        return Math.Min(requestedCap, Math.Max(_options.MinimumBudgetChars, _options.UnknownContextLimitChars));
    }

    private static string ClassifyExclusionReason(ContextItem item, PrivacyOperatingMode mode, DateTimeOffset nowUtc)
    {
        if (item.IsExpired(nowUtc)) return "expired";
        if (IsSensitiveMetadata(item.Label, item.Scope)) return "sensitive_metadata";
        if (item.PermissionState is ContextPermissionState.Denied or ContextPermissionState.RequiresApproval) return "permission_denied";
        if (!item.IsAllowedInPrivacyMode(mode)) return $"privacy_{mode.ToString().ToLowerInvariant()}";
        return "invalid_item";
    }
}
