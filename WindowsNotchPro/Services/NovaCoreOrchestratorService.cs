using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CoreOrch = Nova.Core.Orchestration;
using CoreSec = Nova.Core.Security;

namespace WindowsNotchPro.Services;

// ---------------------------------------------------------------------------
// 1. Secret-Redacted Event Bus (backed by Nova.Core.Orchestration.NovaEventBus)
// ---------------------------------------------------------------------------

public enum NovaEventTopic
{
    ContextChanged,
    MemoryUpdated,
    TaskProgressed,
    MessagingReceived,
    DeveloperWorkspaceAnalyzed,
    WorkspaceAdapted,
    SecurityBlocked,
}

public sealed record NovaEventRecord(
    string Id,
    NovaEventTopic Topic,
    DateTimeOffset TimestampUtc,
    string Source,
    string Summary);

public sealed class NovaEventBus
{
    private readonly CoreOrch.NovaEventBus _core;
    public event Action<NovaEventRecord>? EventPublished;

    public NovaEventBus(int maxHistory = 120)
    {
        _core = new CoreOrch.NovaEventBus(maxHistory);
        _core.EventPublished += coreRecord =>
        {
            EventPublished?.Invoke(MapFromCore(coreRecord));
        };
    }

    public static string RedactSecrets(string? input) => CoreSec.NovaSecretRedactor.Redact(input);

    public NovaEventRecord Emit(NovaEventTopic topic, string source, string summary) =>
        MapFromCore(_core.Emit(MapTopic(topic), source, summary));

    public IReadOnlyList<NovaEventRecord> GetRecentEvents(int limit = 25) =>
        _core.GetRecentEvents(limit).Select(MapFromCore).ToList();

    private static CoreOrch.NovaEventTopic MapTopic(NovaEventTopic topic) => topic switch
    {
        NovaEventTopic.ContextChanged => CoreOrch.NovaEventTopic.ContextChanged,
        NovaEventTopic.MemoryUpdated => CoreOrch.NovaEventTopic.MemoryUpdated,
        NovaEventTopic.TaskProgressed => CoreOrch.NovaEventTopic.TaskProgressed,
        NovaEventTopic.MessagingReceived => CoreOrch.NovaEventTopic.MessagingReceived,
        NovaEventTopic.DeveloperWorkspaceAnalyzed => CoreOrch.NovaEventTopic.DeveloperWorkspaceAnalyzed,
        NovaEventTopic.WorkspaceAdapted => CoreOrch.NovaEventTopic.WorkspaceAdapted,
        NovaEventTopic.SecurityBlocked => CoreOrch.NovaEventTopic.SecurityBlocked,
        _ => CoreOrch.NovaEventTopic.ContextChanged,
    };

    private static NovaEventRecord MapFromCore(CoreOrch.NovaEventRecord r) => new(
        r.Id,
        r.Topic switch
        {
            CoreOrch.NovaEventTopic.ContextChanged => NovaEventTopic.ContextChanged,
            CoreOrch.NovaEventTopic.MemoryUpdated => NovaEventTopic.MemoryUpdated,
            CoreOrch.NovaEventTopic.TaskProgressed => NovaEventTopic.TaskProgressed,
            CoreOrch.NovaEventTopic.MessagingReceived => NovaEventTopic.MessagingReceived,
            CoreOrch.NovaEventTopic.DeveloperWorkspaceAnalyzed => NovaEventTopic.DeveloperWorkspaceAnalyzed,
            CoreOrch.NovaEventTopic.WorkspaceAdapted => NovaEventTopic.WorkspaceAdapted,
            CoreOrch.NovaEventTopic.SecurityBlocked => NovaEventTopic.SecurityBlocked,
            _ => NovaEventTopic.ContextChanged,
        },
        r.TimestampUtc,
        r.Source,
        r.Summary);
}

// ---------------------------------------------------------------------------
// 2. Developer Intelligence Service (backed by Nova.Core.Orchestration)
// ---------------------------------------------------------------------------

public sealed record DeveloperHotspot(
    string RelativePath,
    int LineCount,
    string Severity,
    string Reason);

public sealed record DeveloperSuggestedCommand(
    string Label,
    string Command,
    string Category,
    bool RequiresApproval);

public sealed record DeveloperWorkspaceReport(
    bool Ok,
    string WorkspaceName,
    string RootPathDisplay,
    bool TruncatedByCap,
    int TotalFilesScanned,
    int TotalLinesMeasured,
    IReadOnlyList<string> DetectedStacks,
    IReadOnlyList<string> FrameworksAndRuntimes,
    IReadOnlyList<string> DotnetProjects,
    IReadOnlyList<DeveloperHotspot> TopHotspots,
    IReadOnlyList<string> DuplicationSignals,
    IReadOnlyList<DeveloperSuggestedCommand> SuggestedCommands,
    string? ErrorMessage = null);

public sealed class DeveloperIntelligenceService
{
    private readonly CoreOrch.DeveloperIntelligenceService _core = new();

    public async Task<DeveloperWorkspaceReport> AnalyzeWorkspaceAsync(
        string rootDirectory,
        CancellationToken ct = default,
        int maxFiles = 450,
        int maxDepth = 4)
    {
        return await Task.Run(() =>
        {
            var r = _core.AnalyzeWorkspace(rootDirectory, ct);
            var dotnetProjects = r.SuggestedCommands
                .Where(c => c.Category == "build" && c.Command.StartsWith("dotnet build ", StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Command.Replace("dotnet build ", string.Empty, StringComparison.OrdinalIgnoreCase).Trim('"'))
                .ToList();

            return new DeveloperWorkspaceReport(
                r.Ok,
                r.WorkspaceName,
                r.RootPathDisplay,
                r.TruncatedByCap,
                r.TotalFilesScanned,
                r.TotalLinesMeasured,
                r.DetectedStacks,
                r.FrameworksAndRuntimes,
                dotnetProjects,
                r.TopHotspots.Select(h => new DeveloperHotspot(h.RelativePath, h.LineCount, h.Severity, h.Reason)).ToList(),
                r.DuplicationSignals,
                r.SuggestedCommands.Select(c => new DeveloperSuggestedCommand(c.Label, c.Command, c.Category, c.RequiresApproval)).ToList(),
                r.ErrorMessage);
        }, ct);
    }
}

// ---------------------------------------------------------------------------
// 3. Adaptive Workspace Engine (backed by Nova.Core.Orchestration)
// ---------------------------------------------------------------------------

public enum AdaptiveWorkspaceMode
{
    Coding,
    Communication,
    Study,
    Productivity,
    Media,
    Focus,
    PrivacyLockdown,
}

public sealed record AdaptiveModeTransition(
    AdaptiveWorkspaceMode FromMode,
    AdaptiveWorkspaceMode ToMode,
    string Reason,
    bool IsManualOverride,
    DateTimeOffset TimestampUtc);

public sealed record AdaptiveWorkspaceRecommendation(
    AdaptiveWorkspaceMode Mode,
    string Label,
    string Title,
    string ResourcePosture,
    bool BackgroundPollingPaused,
    bool ContinuousScreenPolling,
    bool ContextAuthorized,
    bool AutoAdaptationEnabled,
    bool IsManualOverride,
    string AdaptationReason,
    DateTimeOffset EvaluatedAtUtc);

public sealed class AdaptiveWorkspaceEngine
{
    private readonly CoreOrch.AdaptiveWorkspaceEngine _core = new();

    public static AdaptiveWorkspaceMode? ParseManualMode(string? input) =>
        CoreOrch.AdaptiveWorkspaceEngine.TryParseMode(input, out var parsed)
            ? MapMode(parsed)
            : null;

    public AdaptiveWorkspaceRecommendation Evaluate(
        PrivacyOperatingMode privacyMode,
        string? activeAppName,
        string? activeWindowTitle,
        int unreadMessageCount,
        bool hasActiveTask,
        bool isFocusOrBreakActive,
        bool onBatteryPower,
        bool contextCollectionAuthorized = true,
        bool isMediaPlaying = false,
        string? mediaTitle = null,
        bool autoAdaptationEnabled = true,
        string? manualModeOverride = null,
        AdaptiveWorkspaceMode previousMode = AdaptiveWorkspaceMode.Productivity)
    {
        var coreRec = _core.Evaluate(new CoreOrch.AdaptiveWorkspaceInput(
            PrivacyMode: privacyMode.ToString().ToUpperInvariant(),
            ActiveAppName: activeAppName,
            ActiveWindowTitle: activeWindowTitle,
            UnreadMessageCount: unreadMessageCount,
            HasActiveAutonomyTask: hasActiveTask,
            IsFocusOrBreakActive: isFocusOrBreakActive,
            OnBatteryPower: onBatteryPower,
            ContextCollectionAuthorized: contextCollectionAuthorized,
            AutoAdaptationEnabled: autoAdaptationEnabled,
            ManualModeOverride: manualModeOverride,
            IsMediaPlaying: isMediaPlaying,
            MediaTitle: mediaTitle));

        var mappedMode = MapMode(coreRec.Mode);
        if (!autoAdaptationEnabled && string.IsNullOrWhiteSpace(manualModeOverride) && privacyMode != PrivacyOperatingMode.Private)
        {
            mappedMode = previousMode == AdaptiveWorkspaceMode.PrivacyLockdown
                ? AdaptiveWorkspaceMode.Productivity
                : previousMode;
        }

        return new AdaptiveWorkspaceRecommendation(
            mappedMode,
            GetLabel(mappedMode),
            coreRec.Title,
            coreRec.ResourcePosture == CoreOrch.AdaptiveResourcePosture.EcoLowCpu ? "eco_low_cpu" : "balanced",
            coreRec.BackgroundPollingPaused,
            coreRec.ContinuousScreenPolling,
            coreRec.ContextAuthorized,
            coreRec.AutoAdaptationEnabled,
            coreRec.IsManualOverride,
            coreRec.AdaptationReason,
            coreRec.EvaluatedAtUtc);
    }

    public static string GetLabel(AdaptiveWorkspaceMode mode) => mode switch
    {
        AdaptiveWorkspaceMode.Coding => "Coding",
        AdaptiveWorkspaceMode.Communication => "Communication",
        AdaptiveWorkspaceMode.Study => "Study",
        AdaptiveWorkspaceMode.Productivity => "Productivity",
        AdaptiveWorkspaceMode.Media => "Media",
        AdaptiveWorkspaceMode.Focus => "Focus",
        AdaptiveWorkspaceMode.PrivacyLockdown => "Private",
        _ => "Productivity"
    };

    internal static AdaptiveWorkspaceMode MapMode(CoreOrch.AdaptiveWorkspaceMode m) => m switch
    {
        CoreOrch.AdaptiveWorkspaceMode.Coding => AdaptiveWorkspaceMode.Coding,
        CoreOrch.AdaptiveWorkspaceMode.Communication => AdaptiveWorkspaceMode.Communication,
        CoreOrch.AdaptiveWorkspaceMode.Study => AdaptiveWorkspaceMode.Study,
        CoreOrch.AdaptiveWorkspaceMode.Media => AdaptiveWorkspaceMode.Media,
        CoreOrch.AdaptiveWorkspaceMode.Focus => AdaptiveWorkspaceMode.Focus,
        CoreOrch.AdaptiveWorkspaceMode.PrivacyLockdown => AdaptiveWorkspaceMode.PrivacyLockdown,
        _ => AdaptiveWorkspaceMode.Productivity,
    };
}

// ---------------------------------------------------------------------------
// 4. Unified NovaCoreOrchestrator (Edition Adapter over Nova.Core)
// ---------------------------------------------------------------------------

public sealed class NovaCoreOrchestrator
{
    private readonly object _lock = new();
    private readonly List<AdaptiveModeTransition> _transitions = new();

    public NovaEventBus EventBus { get; } = new();
    public DeveloperIntelligenceService DeveloperIntelligence { get; } = new();
    public AdaptiveWorkspaceEngine AdaptiveEngine { get; } = new();
    public AdaptiveWorkspaceRecommendation CurrentRecommendation { get; private set; }
    public bool AutoAdaptationEnabled { get; private set; } = true;
    public string? ManualMode { get; private set; }

    private string _lastFingerprint = string.Empty;

    public NovaCoreOrchestrator()
    {
        CurrentRecommendation = AdaptiveEngine.Evaluate(PrivacyOperatingMode.Context, null, null, 0, false, false, false);
    }

    public void ConfigureAdaptation(bool autoAdaptationEnabled, string? manualMode)
    {
        AutoAdaptationEnabled = autoAdaptationEnabled;
        ManualMode = string.IsNullOrWhiteSpace(manualMode) ? null : manualMode.Trim();
        _lastFingerprint = string.Empty;
    }

    public IReadOnlyList<AdaptiveModeTransition> GetTransitionHistory(int limit = 12)
    {
        lock (_lock)
        {
            return _transitions.Take(Math.Clamp(limit, 1, 12)).ToList();
        }
    }

    public AdaptiveWorkspaceRecommendation SyncContext(
        PrivacyOperatingMode privacyMode,
        string? activeAppName,
        string? activeWindowTitle,
        int unreadMessageCount,
        bool hasActiveTask,
        bool isFocusOrBreakActive,
        bool onBatteryPower,
        bool contextCollectionAuthorized = true,
        bool isMediaPlaying = false,
        string? mediaTitle = null)
    {
        var fp = $"{privacyMode}|{contextCollectionAuthorized}|{AutoAdaptationEnabled}|{ManualMode}|{activeAppName}|{activeWindowTitle}|{unreadMessageCount}|{hasActiveTask}|{isFocusOrBreakActive}|{isMediaPlaying}|{mediaTitle}|{onBatteryPower}";
        if (string.Equals(fp, _lastFingerprint, StringComparison.Ordinal))
        {
            return CurrentRecommendation;
        }

        _lastFingerprint = fp;
        var prevMode = CurrentRecommendation.Mode;
        var next = AdaptiveEngine.Evaluate(
            privacyMode,
            activeAppName,
            activeWindowTitle,
            unreadMessageCount,
            hasActiveTask,
            isFocusOrBreakActive,
            onBatteryPower,
            contextCollectionAuthorized,
            isMediaPlaying,
            mediaTitle,
            AutoAdaptationEnabled,
            ManualMode,
            prevMode);

        CurrentRecommendation = next;
        if (prevMode != next.Mode)
        {
            lock (_lock)
            {
                _transitions.Insert(0, new AdaptiveModeTransition(prevMode, next.Mode, next.AdaptationReason, next.IsManualOverride, next.EvaluatedAtUtc));
                if (_transitions.Count > 12)
                {
                    _transitions.RemoveRange(12, _transitions.Count - 12);
                }
            }
        }

        EventBus.Emit(
            next.Mode == AdaptiveWorkspaceMode.PrivacyLockdown ? NovaEventTopic.SecurityBlocked : NovaEventTopic.WorkspaceAdapted,
            nameof(NovaCoreOrchestrator),
            $"Adaptive mode: {next.Label} — {next.AdaptationReason}");
        return next;
    }

    public async Task<DeveloperWorkspaceReport> RunDeveloperScanAsync(
        PrivacyOperatingMode privacyMode,
        string rootDirectory,
        CancellationToken ct = default)
    {
        if (privacyMode == PrivacyOperatingMode.Private)
        {
            EventBus.Emit(
                NovaEventTopic.SecurityBlocked,
                nameof(DeveloperIntelligenceService),
                "Blocked repository inspection while Privacy Mode is PRIVATE.");
            return new DeveloperWorkspaceReport(
                false,
                "Blocked",
                rootDirectory,
                false,
                0,
                0,
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<DeveloperHotspot>(),
                Array.Empty<string>(),
                Array.Empty<DeveloperSuggestedCommand>(),
                "Repository scanning is paused while Privacy Mode is PRIVATE.");
        }

        var report = await DeveloperIntelligence.AnalyzeWorkspaceAsync(rootDirectory, ct);
        if (report.Ok)
        {
            EventBus.Emit(
                NovaEventTopic.DeveloperWorkspaceAnalyzed,
                nameof(DeveloperIntelligenceService),
                $"Scanned {report.TotalFilesScanned} files in {report.WorkspaceName}");
        }
        return report;
    }
}
