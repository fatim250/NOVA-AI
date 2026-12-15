using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotch.Services;

// ---------------------------------------------------------------------------
// 1. Secret-Redacted Event Bus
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
    private static readonly Regex SecretRegex = new(
        @"(AIza[0-9A-Za-z\-_]{20,}|sk-[A-Za-z0-9\-_]{16,}|ghp_[A-Za-z0-9]{20,}|Bearer\s+[A-Za-z0-9\-._~+/]+=*)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly object _lock = new();
    private readonly List<NovaEventRecord> _history = new();
    private readonly int _maxHistory;

    public event Action<NovaEventRecord>? EventPublished;

    public NovaEventBus(int maxHistory = 120)
    {
        _maxHistory = Math.Clamp(maxHistory, 16, 500);
    }

    public static string RedactSecrets(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return SecretRegex.Replace(input, "[REDACTED]");
    }

    public NovaEventRecord Emit(NovaEventTopic topic, string source, string summary)
    {
        var record = new NovaEventRecord(
            Guid.NewGuid().ToString("N")[..10],
            topic,
            DateTimeOffset.UtcNow,
            RedactSecrets(source),
            RedactSecrets(summary));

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
            // Never propagate observer faults to caller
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

// ---------------------------------------------------------------------------
// 2. Developer Intelligence Service (Bounded, Read-Only, Offline-Capable)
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
    private static readonly HashSet<string> IgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "dist", "build", "bin", "obj", ".vs", ".idea", "coverage", "__pycache__", ".venv"
    };

    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".xaml", ".csproj", ".sln", ".ts", ".tsx", ".js", ".jsx", ".py", ".rs", ".go", ".json", ".yml", ".yaml", ".md"
    };

    public async Task<DeveloperWorkspaceReport> AnalyzeWorkspaceAsync(
        string rootDirectory,
        CancellationToken ct = default,
        int maxFiles = 450,
        int maxDepth = 4)
    {
        return await Task.Run(() => AnalyzeWorkspaceSync(rootDirectory, ct, maxFiles, maxDepth), ct);
    }

    private static DeveloperWorkspaceReport AnalyzeWorkspaceSync(
        string rootDirectory,
        CancellationToken ct,
        int maxFiles,
        int maxDepth)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
        {
            return new DeveloperWorkspaceReport(
                false,
                "Unknown",
                rootDirectory ?? string.Empty,
                false,
                0,
                0,
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<DeveloperHotspot>(),
                Array.Empty<string>(),
                Array.Empty<DeveloperSuggestedCommand>(),
                "Selected workspace folder does not exist.");
        }

        var rootFull = Path.GetFullPath(rootDirectory);
        var workspaceName = Path.GetFileName(rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var stacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var frameworks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dotnetProjects = new List<string>();
        var hotspots = new List<DeveloperHotspot>();
        var filesByBasename = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var commands = new List<DeveloperSuggestedCommand>();

        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootFull, 0));

        int filesScanned = 0;
        int totalLines = 0;
        bool truncated = false;
        string? rootPackageJsonPath = null;

        while (queue.Count > 0 && !truncated)
        {
            ct.ThrowIfCancellationRequested();
            var (currentDir, depth) = queue.Dequeue();

            string[] entries;
            try
            {
                entries = Directory.GetFileSystemEntries(currentDir);
            }
            catch
            {
                continue;
            }

            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(entry);

                if (Directory.Exists(entry))
                {
                    if (depth < maxDepth && !IgnoredDirs.Contains(name))
                    {
                        queue.Enqueue((entry, depth + 1));
                    }
                    continue;
                }

                var ext = Path.GetExtension(entry);
                if (!CodeExtensions.Contains(ext)) continue;

                filesScanned++;
                if (filesScanned > maxFiles)
                {
                    truncated = true;
                    break;
                }

                var relPath = Path.GetRelativePath(rootFull, entry).Replace('\\', '/');
                if (relPath.Equals("package.json", StringComparison.OrdinalIgnoreCase))
                {
                    rootPackageJsonPath = entry;
                }

                if (ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    dotnetProjects.Add(relPath);
                    stacks.Add(".NET / C#");
                    frameworks.Add(".NET 8 Windows Desktop SDK");
                }
                else if (ext.Equals(".xaml", StringComparison.OrdinalIgnoreCase))
                {
                    stacks.Add("WPF / XAML");
                    frameworks.Add("Windows Presentation Foundation");
                }
                else if (ext.Equals(".ts", StringComparison.OrdinalIgnoreCase) || ext.Equals(".tsx", StringComparison.OrdinalIgnoreCase))
                {
                    stacks.Add("TypeScript");
                }
                else if (ext.Equals(".py", StringComparison.OrdinalIgnoreCase))
                {
                    stacks.Add("Python");
                }

                int lines = CountLinesSafe(entry, maxBytes: 256 * 1024);
                totalLines += lines;

                if (lines >= 750 && !relPath.Contains(".test.", StringComparison.OrdinalIgnoreCase))
                {
                    hotspots.Add(new DeveloperHotspot(
                        relPath,
                        lines,
                        lines >= 2000 ? "high" : lines >= 1200 ? "warning" : "info",
                        lines >= 2000
                            ? "Large monolithic file (>2,000 lines); isolate new logic into modular services."
                            : "Large module (>750 lines); candidate for incremental splitting."));
                }

                if ((ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ts", StringComparison.OrdinalIgnoreCase)) &&
                    !name.Equals("App.xaml.cs", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("MainWindow.xaml.cs", StringComparison.OrdinalIgnoreCase))
                {
                    if (!filesByBasename.TryGetValue(name, out var list))
                    {
                        list = new List<string>();
                        filesByBasename[name] = list;
                    }
                    list.Add(relPath);
                }
            }
        }

        if (rootPackageJsonPath != null)
        {
            TryInspectPackageJson(rootPackageJsonPath, frameworks, commands);
        }

        foreach (var proj in dotnetProjects.Take(3))
        {
            commands.Add(new DeveloperSuggestedCommand(
                $"Build {Path.GetFileName(proj)} (Release)",
                $"dotnet build \"{proj}\" -c Release",
                "build",
                RequiresApproval: false));
        }

        var duplication = filesByBasename
            .Where(kv => kv.Value.Count > 1)
            .Select(kv => $"Shared module \"{kv.Key}\" appears in {kv.Value.Count} locations ({string.Join(", ", kv.Value.Take(3))}).")
            .Take(8)
            .ToList();

        return new DeveloperWorkspaceReport(
            Ok: true,
            WorkspaceName: string.IsNullOrWhiteSpace(workspaceName) ? rootFull : workspaceName,
            RootPathDisplay: rootFull,
            TruncatedByCap: truncated,
            TotalFilesScanned: filesScanned,
            TotalLinesMeasured: totalLines,
            DetectedStacks: stacks.ToList(),
            FrameworksAndRuntimes: frameworks.ToList(),
            DotnetProjects: dotnetProjects,
            TopHotspots: hotspots.OrderByDescending(h => h.LineCount).Take(6).ToList(),
            DuplicationSignals: duplication,
            SuggestedCommands: commands);
    }

    private static int CountLinesSafe(string path, int maxBytes)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > maxBytes) return 0;
            int count = 0;
            using var reader = new StreamReader(path);
            while (reader.ReadLine() != null)
            {
                count++;
            }
            return count;
        }
        catch
        {
            return 0;
        }
    }

    private static void TryInspectPackageJson(
        string packageJsonPath,
        HashSet<string> frameworks,
        List<DeveloperSuggestedCommand> commands)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(packageJsonPath));
            if (doc.RootElement.TryGetProperty("scripts", out var scripts))
            {
                if (scripts.TryGetProperty("test", out _))
                    commands.Add(new DeveloperSuggestedCommand("Run Automated Tests", "npm test", "test", false));
                if (scripts.TryGetProperty("lint", out _))
                    commands.Add(new DeveloperSuggestedCommand("Run TypeScript Lint", "npm run lint", "lint", false));
                if (scripts.TryGetProperty("build", out _))
                    commands.Add(new DeveloperSuggestedCommand("Build Web Production Bundle", "npm run build", "build", false));
            }

            foreach (var sectionName in new[] { "dependencies", "devDependencies" })
            {
                if (!doc.RootElement.TryGetProperty(sectionName, out var deps)) continue;
                if (deps.TryGetProperty("react", out _)) frameworks.Add("React");
                if (deps.TryGetProperty("vite", out _)) frameworks.Add("Vite");
                if (deps.TryGetProperty("express", out _)) frameworks.Add("Express");
                if (deps.TryGetProperty("@google/genai", out _)) frameworks.Add("Google Gen AI SDK");
            }
        }
        catch
        {
            // Ignore malformed package.json safely
        }
    }
}

// ---------------------------------------------------------------------------
// 3. Adaptive Workspace Engine & Core Orchestrator
// ---------------------------------------------------------------------------

public enum AdaptiveWorkspaceMode
{
    Coding,
    Communication,
    Operations,
    Focus,
    PrivacyLockdown,
}

public sealed record AdaptiveWorkspaceRecommendation(
    AdaptiveWorkspaceMode Mode,
    string Title,
    string ResourcePosture,
    bool BackgroundPollingPaused,
    string AdaptationReason,
    DateTimeOffset EvaluatedAtUtc);

public sealed class AdaptiveWorkspaceEngine
{
    public AdaptiveWorkspaceRecommendation Evaluate(
        string privacyMode,
        string? activeAppName,
        string? activeWindowTitle,
        int unreadMessageCount,
        bool hasActiveTask,
        bool isFocusOrBreakActive,
        bool onBatteryPower)
    {
        var posture = string.Equals(privacyMode, "PRIVATE", StringComparison.OrdinalIgnoreCase) || onBatteryPower || isFocusOrBreakActive
            ? "eco_low_cpu"
            : string.Equals(privacyMode, "ASSISTANT", StringComparison.OrdinalIgnoreCase)
            ? "active_assistant"
            : "balanced";

        if (string.Equals(privacyMode, "PRIVATE", StringComparison.OrdinalIgnoreCase))
        {
            return new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.PrivacyLockdown,
                "Privacy Lockdown Mode",
                "eco_low_cpu",
                BackgroundPollingPaused: true,
                "Context reading, developer indexing, and message reads are paused in PRIVATE mode.",
                DateTimeOffset.UtcNow);
        }

        if (isFocusOrBreakActive)
        {
            return new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.Focus,
                "Focus & Low-Overhead Mode",
                "eco_low_cpu",
                BackgroundPollingPaused: true,
                "Adapted to Focus Mode to reduce CPU usage and notifications during deep work.",
                DateTimeOffset.UtcNow);
        }

        var combined = $"{activeAppName} {activeWindowTitle}";
        if (Regex.IsMatch(combined, @"(code|visual studio|rider|powershell|terminal|git|github|\.cs|\.ts|\.py)", RegexOptions.IgnoreCase))
        {
            return new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.Coding,
                "Developer & Engineering Workspace",
                posture,
                BackgroundPollingPaused: onBatteryPower,
                $"Adapted to Developer Workspace because {activeAppName ?? "an IDE/terminal"} is active.",
                DateTimeOffset.UtcNow);
        }

        if (unreadMessageCount > 0 || Regex.IsMatch(combined, @"(instagram|whatsapp|messenger|teams|slack|discord|mail)", RegexOptions.IgnoreCase))
        {
            return new AdaptiveWorkspaceRecommendation(
                AdaptiveWorkspaceMode.Communication,
                "Communication & Reply Workspace",
                posture,
                BackgroundPollingPaused: false,
                unreadMessageCount > 0
                    ? $"Adapted to Communication Workspace ({unreadMessageCount} unread incoming message(s))."
                    : $"Adapted to Communication Workspace for {activeAppName ?? "messaging"}.",
                DateTimeOffset.UtcNow);
        }

        return new AdaptiveWorkspaceRecommendation(
            AdaptiveWorkspaceMode.Operations,
            hasActiveTask ? "Active Autonomy Operations" : "General Assistant Workspace",
            posture,
            BackgroundPollingPaused: onBatteryPower,
            hasActiveTask
                ? "Adapted to Active Autonomy Operations while a task is running."
                : "Adapted to balanced Assistant posture.",
            DateTimeOffset.UtcNow);
    }
}

public sealed class NovaCoreOrchestrator
{
    public NovaEventBus EventBus { get; } = new();
    public DeveloperIntelligenceService DeveloperIntelligence { get; } = new();
    public AdaptiveWorkspaceEngine AdaptiveEngine { get; } = new();
    public AdaptiveWorkspaceRecommendation CurrentRecommendation { get; private set; }

    private string _lastFingerprint = string.Empty;

    public NovaCoreOrchestrator()
    {
        CurrentRecommendation = AdaptiveEngine.Evaluate("CONTEXT", null, null, 0, false, false, false);
    }

    public AdaptiveWorkspaceRecommendation SyncContext(
        string privacyMode,
        string? activeAppName,
        string? activeWindowTitle,
        int unreadMessageCount,
        bool hasActiveTask,
        bool isFocusOrBreakActive,
        bool onBatteryPower)
    {
        var fp = $"{privacyMode}|{activeAppName}|{activeWindowTitle}|{unreadMessageCount}|{hasActiveTask}|{isFocusOrBreakActive}|{onBatteryPower}";
        if (string.Equals(fp, _lastFingerprint, StringComparison.Ordinal))
        {
            return CurrentRecommendation;
        }

        _lastFingerprint = fp;
        var next = AdaptiveEngine.Evaluate(
            privacyMode,
            activeAppName,
            activeWindowTitle,
            unreadMessageCount,
            hasActiveTask,
            isFocusOrBreakActive,
            onBatteryPower);

        CurrentRecommendation = next;
        EventBus.Emit(
            next.Mode == AdaptiveWorkspaceMode.PrivacyLockdown ? NovaEventTopic.SecurityBlocked : NovaEventTopic.WorkspaceAdapted,
            nameof(NovaCoreOrchestrator),
            $"Adaptive mode: {next.Title}");
        return next;
    }

    public async Task<DeveloperWorkspaceReport> RunDeveloperScanAsync(
        string privacyMode,
        string rootDirectory,
        CancellationToken ct = default)
    {
        if (string.Equals(privacyMode, "PRIVATE", StringComparison.OrdinalIgnoreCase))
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
