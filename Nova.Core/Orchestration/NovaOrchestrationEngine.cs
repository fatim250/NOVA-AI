using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Security;

namespace Nova.Core.Orchestration;

public enum NovaEventTopic
{
    ContextChanged,
    MemoryUpdated,
    TaskProgressed,
    MessagingReceived,
    DeveloperWorkspaceAnalyzed,
    WorkspaceAdapted,
    SecurityBlocked,
    CompanionPaired,
    CompanionRevoked,
    ActivityRecorded,
}

public sealed record NovaEventRecord(
    string Id,
    NovaEventTopic Topic,
    DateTimeOffset TimestampUtc,
    string Source,
    string Summary);

/// <summary>
/// Bounded, thread-safe, secret-redacted event bus shared across NOVA desktop and headless core modules.
/// </summary>
public sealed class NovaEventBus
{
    private readonly object _lock = new();
    private readonly List<NovaEventRecord> _history = new();
    private readonly int _maxHistory;

    public event Action<NovaEventRecord>? EventPublished;

    public NovaEventBus(int maxHistory = 150)
    {
        _maxHistory = Math.Clamp(maxHistory, 16, 500);
    }

    public static string RedactSecrets(string? input) => NovaSecretRedactor.Redact(input);

    public NovaEventRecord Emit(NovaEventTopic topic, string source, string summary)
    {
        var record = new NovaEventRecord(
            Guid.NewGuid().ToString("N")[..10],
            topic,
            DateTimeOffset.UtcNow,
            NovaSecretRedactor.Redact(source),
            NovaSecretRedactor.Redact(summary));

        lock (_lock)
        {
            _history.Insert(0, record);
            if (_history.Count > _maxHistory)
            {
                _history.RemoveRange(_maxHistory, _history.Count - _maxHistory);
            }
        }

        try
        {
            EventPublished?.Invoke(record);
        }
        catch
        {
            // Keep core orchestration isolated from observer exceptions
        }

        return record;
    }

    public IReadOnlyList<NovaEventRecord> GetRecentEvents(int limit = 25)
    {
        lock (_lock)
        {
            return _history.Take(Math.Clamp(limit, 1, _maxHistory)).ToList();
        }
    }
}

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
    IReadOnlyList<DeveloperHotspot> TopHotspots,
    IReadOnlyList<string> DuplicationSignals,
    IReadOnlyList<DeveloperSuggestedCommand> SuggestedCommands,
    string ArchitectureBrief,
    long ScanDurationMs,
    bool OfflineCapable,
    string? ErrorMessage = null);

/// <summary>
/// Read-only, bounded codebase inspector tuned for modest hardware (Intel i5-6200U / 8 GB RAM).
/// Enforces max depth 4, max 450 files, skips build/dependency artifacts, and executes offline.
/// </summary>
public sealed class DeveloperIntelligenceService
{
    public const int MaxFilesToScan = 450;
    public const int MaxDirectoryDepth = 4;
    public const int MaxTextReadBytes = 256 * 1024;

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        "node_modules",
        "bin",
        "obj",
        "dist",
        "build",
        "out",
        ".vs",
        ".vscode",
        "__pycache__",
        "coverage",
        "TestResults",
    };

    private static readonly HashSet<string> LineCountExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".xaml", ".ts", ".tsx", ".js", ".jsx", ".py", ".json", ".csproj", ".yml", ".yaml", ".md"
    };

    public DeveloperWorkspaceReport AnalyzeWorkspace(string rootPath, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            return new DeveloperWorkspaceReport(
                false,
                "Invalid Workspace",
                string.Empty,
                false,
                0,
                0,
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<DeveloperHotspot>(),
                Array.Empty<string>(),
                Array.Empty<DeveloperSuggestedCommand>(),
                "Workspace directory does not exist.",
                sw.ElapsedMilliseconds,
                true,
                "Workspace directory does not exist.");
        }

        var fullRoot = Path.GetFullPath(rootPath);
        var stacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var frameworks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hotspots = new List<DeveloperHotspot>();
        var filenameCounts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var suggestedCommands = new List<DeveloperSuggestedCommand>();

        int filesScanned = 0;
        int totalLines = 0;
        bool truncated = false;
        string? pkgJsonText = null;

        void Walk(string dir, int depth)
        {
            if (ct.IsCancellationRequested || depth > MaxDirectoryDepth || filesScanned >= MaxFilesToScan)
            {
                if (filesScanned >= MaxFilesToScan) truncated = true;
                return;
            }

            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir); }
            catch { return; }

            foreach (var file in files)
            {
                if (ct.IsCancellationRequested || filesScanned >= MaxFilesToScan)
                {
                    truncated = filesScanned >= MaxFilesToScan;
                    return;
                }

                filesScanned++;
                var rel = Path.GetRelativePath(fullRoot, file).Replace('\\', '/');
                var ext = Path.GetExtension(file);
                var name = Path.GetFileName(file);

                if (ext is ".cs" or ".csproj" or ".xaml") stacks.Add(".NET / C#");
                if (ext is ".ts" or ".tsx") stacks.Add("TypeScript");
                if (ext is ".js" or ".jsx") stacks.Add("JavaScript");
                if (ext == ".py") stacks.Add("Python");
                if (rel.StartsWith(".github/workflows/", StringComparison.OrdinalIgnoreCase)) frameworks.Add("GitHub Actions CI");

                if (!filenameCounts.TryGetValue(name, out var relList))
                {
                    relList = new List<string>();
                    filenameCounts[name] = relList;
                }
                relList.Add(rel);

                if (LineCountExtensions.Contains(ext))
                {
                    try
                    {
                        var info = new FileInfo(file);
                        if (info.Length <= MaxTextReadBytes)
                        {
                            int lines = File.ReadLines(file).Count();
                            totalLines += lines;

                            if (lines >= 600)
                            {
                                hotspots.Add(new DeveloperHotspot(
                                    rel,
                                    lines,
                                    lines >= 1200 ? "high" : "medium",
                                    lines >= 1200
                                        ? "Large multi-responsibility module (>1,200 LOC); candidate for decomposition."
                                        : "Substantial file (>600 LOC); keep new features modular."));
                            }

                            if (string.Equals(rel, "package.json", StringComparison.OrdinalIgnoreCase))
                            {
                                pkgJsonText = File.ReadAllText(file);
                            }
                            else if (ext == ".csproj")
                            {
                                var csproj = File.ReadAllText(file);
                                if (csproj.Contains("<UseWPF>true</UseWPF>", StringComparison.OrdinalIgnoreCase))
                                {
                                    frameworks.Add("WPF (.NET 8 Desktop)");
                                }
                                suggestedCommands.Add(new DeveloperSuggestedCommand(
                                    $"Build {name}",
                                    $"dotnet build \"{rel}\"",
                                    "build",
                                    true));
                            }
                        }
                    }
                    catch
                    {
                        // Ignore locked files
                    }
                }
            }

            IEnumerable<string> subdirs;
            try { subdirs = Directory.EnumerateDirectories(dir); }
            catch { return; }

            foreach (var sub in subdirs)
            {
                var subName = Path.GetFileName(sub);
                if (IgnoredDirectories.Contains(subName)) continue;
                Walk(sub, depth + 1);
            }
        }

        Walk(fullRoot, 0);

        if (!string.IsNullOrWhiteSpace(pkgJsonText))
        {
            try
            {
                using var doc = JsonDocument.Parse(pkgJsonText);
                var root = doc.RootElement;
                if (root.TryGetProperty("scripts", out var scripts) && scripts.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in scripts.EnumerateObject())
                    {
                        var cmdName = prop.Name;
                        var cat = cmdName.Contains("test", StringComparison.OrdinalIgnoreCase) ? "test"
                            : cmdName.Contains("lint", StringComparison.OrdinalIgnoreCase) ? "lint"
                            : cmdName.Contains("build", StringComparison.OrdinalIgnoreCase) ? "build"
                            : "dev";
                        if (cat != "dev" || cmdName == "dev")
                        {
                            suggestedCommands.Add(new DeveloperSuggestedCommand(
                                $"npm run {cmdName}",
                                cmdName == "test" ? "npm test" : $"npm run {cmdName}",
                                cat,
                                true));
                        }
                    }
                }
                if (root.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Object)
                {
                    if (deps.TryGetProperty("react", out _)) frameworks.Add("React");
                    if (deps.TryGetProperty("express", out _)) frameworks.Add("Express API");
                    if (deps.TryGetProperty("@google/genai", out _)) frameworks.Add("Google Gen AI SDK (@google/genai)");
                }
            }
            catch
            {
                // Keep static scan resilient if package.json is incomplete
            }
        }

        var duplicationSignals = filenameCounts
            .Where(kv => kv.Value.Count > 1 && (kv.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || kv.Key.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase)))
            .Select(kv => $"Shared filename '{kv.Key}' appears {kv.Value.Count}x ({string.Join(", ", kv.Value.Take(3))}).")
            .Take(8)
            .ToList();

        var orderedHotspots = hotspots
            .OrderByDescending(h => h.LineCount)
            .Take(10)
            .ToList();

        var orderedCommands = suggestedCommands
            .GroupBy(c => c.Command, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(10)
            .ToList();

        var stackList = stacks.OrderBy(s => s).ToList();
        var fwList = frameworks.OrderBy(f => f).ToList();
        var topHotspotSummary = orderedHotspots.Count > 0
            ? $"Largest module: {orderedHotspots[0].RelativePath} ({orderedHotspots[0].LineCount} lines)."
            : "All scanned files are compact.";

        var brief = $"Workspace '{Path.GetFileName(fullRoot)}' scanned {filesScanned} files ({totalLines} lines) in {sw.ElapsedMilliseconds}ms{(truncated ? " (capped)" : string.Empty)}. " +
                    $"Stacks: {(stackList.Count > 0 ? string.Join(", ", stackList) : "General")}. " +
                    $"{topHotspotSummary} " +
                    $"{(duplicationSignals.Count > 0 ? $"Duplication signals: {duplicationSignals.Count}." : "No cross-target duplication detected.")}";

        return new DeveloperWorkspaceReport(
            true,
            Path.GetFileName(fullRoot),
            fullRoot,
            truncated,
            filesScanned,
            totalLines,
            stackList,
            fwList,
            orderedHotspots,
            duplicationSignals,
            orderedCommands,
            brief,
            sw.ElapsedMilliseconds,
            true);
    }
}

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

public enum AdaptiveResourcePosture
{
    Balanced,
    EcoLowCpu,
}

public sealed record AdaptivePriorityAction(
    string Id,
    string Label,
    string TargetTab,
    string Detail);

public sealed record AdaptiveWorkspaceInput(
    string PrivacyMode = "Context",
    string? ActiveAppName = null,
    string? ActiveWindowTitle = null,
    int UnreadMessageCount = 0,
    bool HasActiveAutonomyTask = false,
    bool IsFocusOrBreakActive = false,
    bool OnBatteryPower = false,
    bool ContextCollectionAuthorized = false,
    bool AutoAdaptationEnabled = true,
    string? ManualModeOverride = null,
    bool IsMediaPlaying = false,
    string? MediaTitle = null);

public sealed record AdaptiveWorkspaceRecommendation(
    AdaptiveWorkspaceMode Mode,
    string Label,
    string Title,
    string AccentHex,
    string RecommendedTab,
    AdaptiveResourcePosture ResourcePosture,
    bool BackgroundPollingPaused,
    bool ContinuousScreenPolling,
    bool ContextAuthorized,
    bool AutoAdaptationEnabled,
    bool IsManualOverride,
    IReadOnlyList<AdaptivePriorityAction> PriorityActions,
    string AdaptationReason,
    DateTimeOffset EvaluatedAtUtc);

public sealed record AdaptiveWorkspaceTransition(
    string Id,
    AdaptiveWorkspaceMode Mode,
    string Label,
    string Reason,
    bool IsManualOverride,
    DateTimeOffset TimestampUtc);

/// <summary>
/// Event-driven Adaptive Intelligence Workspace Engine supporting all 7 modes without continuous screen polling.
/// </summary>
public sealed class AdaptiveWorkspaceEngine
{
    private static readonly string[] CodingHints =
    {
        "code", "vscode", "visual studio", "rider", "terminal", "powershell", "cmd", "git", "github", "dotnet", "npm", "vite", ".cs", ".ts"
    };

    private static readonly string[] StudyHints =
    {
        "word", "onenote", "notion", "obsidian", "acrobat", "pdf", "wikipedia", "lecture", "study", "notes", "course", "docs", "homework", "research"
    };

    private static readonly string[] CommunicationHints =
    {
        "whatsapp", "messenger", "instagram", "discord", "slack", "teams", "outlook", "gmail", "telegram", "messages", "chat"
    };

    private static readonly string[] MediaHints =
    {
        "spotify", "youtube", "vlc", "music", "itunes", "netflix", "twitch", "apple music", "podcast"
    };

    public static bool TryParseMode(string? raw, out AdaptiveWorkspaceMode mode)
    {
        mode = AdaptiveWorkspaceMode.Productivity;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_"))
        {
            case "coding": mode = AdaptiveWorkspaceMode.Coding; return true;
            case "communication": mode = AdaptiveWorkspaceMode.Communication; return true;
            case "study": mode = AdaptiveWorkspaceMode.Study; return true;
            case "productivity": mode = AdaptiveWorkspaceMode.Productivity; return true;
            case "media": mode = AdaptiveWorkspaceMode.Media; return true;
            case "focus": mode = AdaptiveWorkspaceMode.Focus; return true;
            case "private":
            case "privacylockdown":
            case "privacy_lockdown":
                mode = AdaptiveWorkspaceMode.PrivacyLockdown;
                return true;
            default:
                return false;
        }
    }

    public static string ToDisplayLabel(AdaptiveWorkspaceMode mode) => mode switch
    {
        AdaptiveWorkspaceMode.Coding => "Coding",
        AdaptiveWorkspaceMode.Communication => "Communication",
        AdaptiveWorkspaceMode.Study => "Study",
        AdaptiveWorkspaceMode.Media => "Media",
        AdaptiveWorkspaceMode.Focus => "Focus",
        AdaptiveWorkspaceMode.PrivacyLockdown => "Private",
        _ => "Productivity",
    };

    public AdaptiveWorkspaceRecommendation Evaluate(AdaptiveWorkspaceInput input)
    {
        var posture = input.OnBatteryPower || input.IsFocusOrBreakActive
            ? AdaptiveResourcePosture.EcoLowCpu
            : AdaptiveResourcePosture.Balanced;

        bool isPrivate = string.Equals(input.PrivacyMode, "PRIVATE", StringComparison.OrdinalIgnoreCase);

        if (isPrivate)
        {
            return new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.PrivacyLockdown,
                "Private",
                "Private Lockdown",
                "#fb7185",
                "Privacy",
                AdaptiveResourcePosture.EcoLowCpu,
                BackgroundPollingPaused: true,
                ContinuousScreenPolling: false,
                ContextAuthorized: input.ContextCollectionAuthorized,
                AutoAdaptationEnabled: input.AutoAdaptationEnabled,
                IsManualOverride: false,
                new[]
                {
                    new AdaptivePriorityAction("switch-context", "Privacy Gate Active", "Control", "Context collection and screen sensors are disabled in Private Mode."),
                    new AdaptivePriorityAction("audit-view", "Inspect Audit Log", "Activity", "Review local audit records without external calls."),
                },
                "Private Mode is active — automatic context collection and background polling are halted.",
                DateTimeOffset.UtcNow);
        }

        if (TryParseMode(input.ManualModeOverride, out var manualMode))
        {
            return BuildRecommendationForMode(
                manualMode,
                posture,
                input,
                isManualOverride: true,
                $"Manually pinned to {ToDisplayLabel(manualMode)} mode{(input.AutoAdaptationEnabled ? "" : " (auto-adaptation disabled)")}.");
        }

        if (!input.AutoAdaptationEnabled)
        {
            return BuildRecommendationForMode(
                AdaptiveWorkspaceMode.Productivity,
                posture,
                input,
                isManualOverride: false,
                "Automatic adaptation is disabled — staying in Productivity baseline.");
        }

        if (!input.ContextCollectionAuthorized)
        {
            return new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.PrivacyLockdown,
                "Private",
                "Private (Context Off)",
                "#fb7185",
                "Control",
                AdaptiveResourcePosture.EcoLowCpu,
                BackgroundPollingPaused: true,
                ContinuousScreenPolling: false,
                ContextAuthorized: false,
                AutoAdaptationEnabled: input.AutoAdaptationEnabled,
                IsManualOverride: false,
                new[]
                {
                    new AdaptivePriorityAction("authorize-context", "Authorize Context Collection", "Control", "Grant explicit Context/Screen permission to enable adaptive modes."),
                },
                "Context collection is not authorized — foreground window inspection stayed off.",
                DateTimeOffset.UtcNow);
        }

        if (input.IsFocusOrBreakActive)
        {
            return BuildRecommendationForMode(
                AdaptiveWorkspaceMode.Focus,
                AdaptiveResourcePosture.EcoLowCpu,
                input,
                isManualOverride: false,
                "Focus timer or healthy break is active — non-essential polling paused.");
        }

        var ctx = $"{input.ActiveAppName ?? string.Empty} {input.ActiveWindowTitle ?? string.Empty}".ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(ctx) && CodingHints.Any(h => ctx.Contains(h, StringComparison.Ordinal)))
        {
            var target = !string.IsNullOrWhiteSpace(input.ActiveAppName) ? input.ActiveAppName : input.ActiveWindowTitle;
            return BuildRecommendationForMode(
                AdaptiveWorkspaceMode.Coding,
                posture,
                input,
                isManualOverride: false,
                $"Detected active developer tool ({target}).");
        }

        if (input.UnreadMessageCount > 0 || (!string.IsNullOrWhiteSpace(ctx) && CommunicationHints.Any(h => ctx.Contains(h, StringComparison.Ordinal))))
        {
            var reason = input.UnreadMessageCount > 0
                ? $"Detected {input.UnreadMessageCount} unread authorized message(s)."
                : $"Detected messaging window ({input.ActiveAppName ?? "Communication"}).";
            return BuildRecommendationForMode(AdaptiveWorkspaceMode.Communication, posture, input, isManualOverride: false, reason);
        }

        if (!string.IsNullOrWhiteSpace(ctx) && StudyHints.Any(h => ctx.Contains(h, StringComparison.Ordinal)))
        {
            return BuildRecommendationForMode(
                AdaptiveWorkspaceMode.Study,
                posture,
                input,
                isManualOverride: false,
                $"Detected study/document focus ({input.ActiveAppName ?? "Documents"}).");
        }

        if (input.IsMediaPlaying || (!string.IsNullOrWhiteSpace(ctx) && MediaHints.Any(h => ctx.Contains(h, StringComparison.Ordinal))))
        {
            var mediaReason = !string.IsNullOrWhiteSpace(input.MediaTitle)
                ? $"Media playback active ({input.MediaTitle})."
                : "Detected active media player.";
            return BuildRecommendationForMode(AdaptiveWorkspaceMode.Media, posture, input, isManualOverride: false, mediaReason);
        }

        return BuildRecommendationForMode(
            AdaptiveWorkspaceMode.Productivity,
            posture,
            input,
            isManualOverride: false,
            input.HasActiveAutonomyTask
                ? "Verified autonomy task in progress — balanced productivity workspace."
                : "Balanced productivity baseline with minimal idle resource overhead.");
    }

    private static AdaptiveWorkspaceRecommendation BuildRecommendationForMode(
        AdaptiveWorkspaceMode mode,
        AdaptiveResourcePosture posture,
        AdaptiveWorkspaceInput input,
        bool isManualOverride,
        string reason)
    {
        return mode switch
        {
            AdaptiveWorkspaceMode.Coding => new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.Coding,
                "Coding",
                "Developer & Coding Workspace",
                "#38bdf8",
                "Apps",
                posture,
                BackgroundPollingPaused: input.OnBatteryPower,
                ContinuousScreenPolling: false,
                input.ContextCollectionAuthorized,
                input.AutoAdaptationEnabled,
                isManualOverride,
                new[]
                {
                    new AdaptivePriorityAction("dev-analyze", "Analyze Codebase", "Control", "Inspect stack, hotspots, and build commands offline."),
                    new AdaptivePriorityAction("autonomy-view", "Autonomy Timeline", "Activity", "Review step plans and runtime verification."),
                },
                reason,
                DateTimeOffset.UtcNow),

            AdaptiveWorkspaceMode.Communication => new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.Communication,
                "Communication",
                "Messaging & Replies Workspace",
                "#34d399",
                "Chats",
                posture,
                BackgroundPollingPaused: false,
                ContinuousScreenPolling: false,
                input.ContextCollectionAuthorized,
                input.AutoAdaptationEnabled,
                isManualOverride,
                new[]
                {
                    new AdaptivePriorityAction("open-chats", "Authorized Inbox & Drafts", "Chats", "Inspect facts vs. interpretations and approve replies."),
                    new AdaptivePriorityAction("open-alerts", "Notification Stack", "Alerts", "Review pending desktop or Phone Link alerts."),
                },
                reason,
                DateTimeOffset.UtcNow),

            AdaptiveWorkspaceMode.Study => new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.Study,
                "Study",
                "Study & Research Workspace",
                "#c084fc",
                "Todo",
                posture,
                BackgroundPollingPaused: false,
                ContinuousScreenPolling: false,
                input.ContextCollectionAuthorized,
                input.AutoAdaptationEnabled,
                isManualOverride,
                new[]
                {
                    new AdaptivePriorityAction("writing-assist", "Writing Assistant", "Chats", "Proofread or summarize study material without fabrications."),
                    new AdaptivePriorityAction("study-todos", "Study To-do Queue", "Todo", "Track deadlines and study reminders locally."),
                },
                reason,
                DateTimeOffset.UtcNow),

            AdaptiveWorkspaceMode.Media => new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.Media,
                "Media",
                "Media & Audio Workspace",
                "#f472b6",
                "Media",
                posture,
                BackgroundPollingPaused: false,
                ContinuousScreenPolling: false,
                input.ContextCollectionAuthorized,
                input.AutoAdaptationEnabled,
                isManualOverride,
                new[]
                {
                    new AdaptivePriorityAction("media-controls", "Playback & Lyrics", "Media", "Control playback, seekbar, and synced karaoke lyrics."),
                    new AdaptivePriorityAction("media-search", "Queue Track", "Search", "Search tracks without opening heavy windows."),
                },
                reason,
                DateTimeOffset.UtcNow),

            AdaptiveWorkspaceMode.Focus => new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.Focus,
                "Focus",
                "Deep Focus Session",
                "#a78bfa",
                "Todo",
                AdaptiveResourcePosture.EcoLowCpu,
                BackgroundPollingPaused: true,
                ContinuousScreenPolling: false,
                input.ContextCollectionAuthorized,
                input.AutoAdaptationEnabled,
                isManualOverride,
                new[]
                {
                    new AdaptivePriorityAction("todo-focus", "Active Tasks", "Todo", "Keep focus timers uninterrupted; background polling paused."),
                },
                reason,
                DateTimeOffset.UtcNow),

            _ => new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.Productivity,
                "Productivity",
                "Productivity & Planning Workspace",
                "#60a5fa",
                "Activity",
                posture,
                BackgroundPollingPaused: input.OnBatteryPower,
                ContinuousScreenPolling: false,
                input.ContextCollectionAuthorized,
                input.AutoAdaptationEnabled,
                isManualOverride,
                new[]
                {
                    new AdaptivePriorityAction("open-activity", "Verified Autonomy Timeline", "Activity", "Inspect goal, plan, permissions, and verification evidence."),
                    new AdaptivePriorityAction("open-shelf", "File & Note Shelf", "Shelf", "Access pinned notes and sandboxed files."),
                },
                reason,
                DateTimeOffset.UtcNow),
        };
    }
}

public sealed record NovaDiagnosticsSnapshot(
    AdaptiveWorkspaceRecommendation Adaptation,
    IReadOnlyList<AdaptiveWorkspaceTransition> TransitionHistory,
    DeveloperWorkspaceReport? LastDeveloperReport,
    IReadOnlyList<NovaEventRecord> RecentEvents);

/// <summary>
/// Central privacy-aware NOVA Core Orchestrator coordinating the EventBus, AdaptiveWorkspaceEngine,
/// and DeveloperIntelligenceService with strict context deduplication.
/// </summary>
public sealed class NovaCoreOrchestrator
{
    public NovaEventBus EventBus { get; }
    public DeveloperIntelligenceService DeveloperIntelligence { get; }
    public AdaptiveWorkspaceEngine AdaptiveEngine { get; }

    private string _lastFingerprint = string.Empty;
    private bool _autoAdaptationEnabled = true;
    private string? _manualModeOverride;
    private readonly List<AdaptiveWorkspaceTransition> _transitions = new();

    public AdaptiveWorkspaceRecommendation CurrentRecommendation { get; private set; }
    public DeveloperWorkspaceReport? LastDeveloperReport { get; private set; }

    public NovaCoreOrchestrator()
    {
        EventBus = new NovaEventBus();
        DeveloperIntelligence = new DeveloperIntelligenceService();
        AdaptiveEngine = new AdaptiveWorkspaceEngine();
        CurrentRecommendation = AdaptiveEngine.Evaluate(new AdaptiveWorkspaceInput());
    }

    public void ConfigureAdaptation(bool autoEnabled, string? manualMode)
    {
        _autoAdaptationEnabled = autoEnabled;
        _manualModeOverride = string.IsNullOrWhiteSpace(manualMode) ? null : manualMode.Trim();
        _lastFingerprint = string.Empty;
    }

    public (bool Changed, AdaptiveWorkspaceRecommendation Recommendation) SyncContext(
        string privacyMode,
        string? activeAppName,
        string? activeWindowTitle,
        int unreadMessageCount,
        bool hasActiveTask,
        bool isFocusOrBreakActive,
        bool onBatteryPower,
        bool contextCollectionAuthorized = false,
        bool isMediaPlaying = false,
        string? mediaTitle = null)
    {
        var fingerprint = $"{privacyMode}|{activeAppName}|{activeWindowTitle}|{unreadMessageCount}|{hasActiveTask}|{isFocusOrBreakActive}|{onBatteryPower}|{contextCollectionAuthorized}|{_autoAdaptationEnabled}|{_manualModeOverride}|{isMediaPlaying}|{mediaTitle}";
        if (string.Equals(fingerprint, _lastFingerprint, StringComparison.Ordinal))
        {
            return (false, CurrentRecommendation);
        }

        _lastFingerprint = fingerprint;
        var prevMode = CurrentRecommendation.Mode;
        var next = AdaptiveEngine.Evaluate(new AdaptiveWorkspaceInput(
            privacyMode,
            activeAppName,
            activeWindowTitle,
            unreadMessageCount,
            hasActiveTask,
            isFocusOrBreakActive,
            onBatteryPower,
            contextCollectionAuthorized,
            _autoAdaptationEnabled,
            _manualModeOverride,
            isMediaPlaying,
            mediaTitle));

        CurrentRecommendation = next;
        EventBus.Emit(
            NovaEventTopic.ContextChanged,
            nameof(NovaCoreOrchestrator),
            $"Context updated: mode={privacyMode}, app={activeAppName ?? "none"}");

        if (prevMode != next.Mode || next.IsManualOverride)
        {
            _transitions.Insert(0, new AdaptiveWorkspaceTransition(
                Guid.NewGuid().ToString("N")[..8],
                next.Mode,
                next.Label,
                next.AdaptationReason,
                next.IsManualOverride,
                next.EvaluatedAtUtc));
            if (_transitions.Count > 25) _transitions.RemoveRange(25, _transitions.Count - 25);

            EventBus.Emit(
                NovaEventTopic.WorkspaceAdapted,
                nameof(AdaptiveWorkspaceEngine),
                $"Workspace adapted to {next.Label}: {next.AdaptationReason}");
        }

        return (true, next);
    }

    public DeveloperWorkspaceReport InspectWorkspace(string rootPath, CancellationToken ct = default)
    {
        var report = DeveloperIntelligence.AnalyzeWorkspace(rootPath, ct);
        LastDeveloperReport = report;
        EventBus.Emit(
            NovaEventTopic.DeveloperWorkspaceAnalyzed,
            nameof(DeveloperIntelligenceService),
            report.Ok
                ? $"Analyzed '{report.WorkspaceName}': {report.TotalFilesScanned} files, {report.TopHotspots.Count} hotspots."
                : $"Analysis failed: {report.ErrorMessage}");
        return report;
    }

    public NovaDiagnosticsSnapshot GetDiagnostics() => new(
        CurrentRecommendation,
        _transitions.ToList(),
        LastDeveloperReport,
        EventBus.GetRecentEvents(20));
}
