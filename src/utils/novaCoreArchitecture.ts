/**
 * NOVA — Independent Core Architecture (TypeScript)
 *
 * Modular responsibilities integrated cleanly alongside existing NOVA engines:
 *  1. NovaEventBus: Typed, bounded, secret-redacted event bus connecting all NOVA subsystems.
 *  2. DeveloperIntelligenceService: Read-only, bounded codebase & build/test analyzer with offline diagnostics.
 *  3. AdaptiveWorkspaceEngine: Context-aware workspace mode selector & Eco resource posture adviser.
 *  4. NovaCoreOrchestrator: Privacy-aware coordinator uniting Context, Memory, Tasks, Messaging, Dev & Adaptive UX.
 */

import { redactSensitiveSecrets } from "./novaNextGenOrchestrator";
import type { AutonomyTaskRecord } from "./novaAutonomyEngine";
import type { PrivacyOperatingMode } from "./novaPhase3Engine";

// ---------------------------------------------------------------------------
// 1. Typed Secret-Redacted NOVA Event Bus
// ---------------------------------------------------------------------------

export type NovaEventTopic =
  | "context.changed"
  | "memory.updated"
  | "task.progressed"
  | "messaging.received"
  | "dev.workspace_analyzed"
  | "workspace.adapted"
  | "security.blocked";

export interface NovaEventRecord<TPayload = Record<string, unknown>> {
  id: string;
  topic: NovaEventTopic;
  timestampIso: string;
  source: string;
  summary: string;
  payload: TPayload;
}

export type NovaEventListener = (event: NovaEventRecord) => void;

export class NovaEventBus {
  private readonly listeners = new Map<NovaEventTopic | "*", Set<NovaEventListener>>();
  private readonly history: NovaEventRecord[] = [];
  private readonly maxHistory: number;

  constructor(maxHistory = 120) {
    this.maxHistory = Math.max(10, Math.min(500, maxHistory));
  }

  subscribe(topic: NovaEventTopic | "*", listener: NovaEventListener): () => void {
    let set = this.listeners.get(topic);
    if (!set) {
      set = new Set<NovaEventListener>();
      this.listeners.set(topic, set);
    }
    set.add(listener);
    return () => {
      set?.delete(listener);
    };
  }

  emit<TPayload extends Record<string, unknown>>(
    topic: NovaEventTopic,
    source: string,
    summary: string,
    payload: TPayload
  ): NovaEventRecord<TPayload> {
    const safeSummary = redactSensitiveSecrets(summary).slice(0, 320);
    const safePayload = sanitizeEventPayload(payload) as TPayload;

    const record: NovaEventRecord<TPayload> = {
      id: `evt_${Date.now()}_${Math.random().toString(36).slice(2, 7)}`,
      topic,
      timestampIso: new Date().toISOString(),
      source: redactSensitiveSecrets(source).slice(0, 60),
      summary: safeSummary,
      payload: safePayload,
    };

    this.history.unshift(record);
    if (this.history.length > this.maxHistory) {
      this.history.length = this.maxHistory;
    }

    const topicListeners = this.listeners.get(topic);
    if (topicListeners) {
      for (const fn of topicListeners) {
        try {
          fn(record);
        } catch {
          // Never allow an observer failure to crash NOVA core orchestration
        }
      }
    }

    const wildcardListeners = this.listeners.get("*");
    if (wildcardListeners) {
      for (const fn of wildcardListeners) {
        try {
          fn(record);
        } catch {
          // Isolate listener errors
        }
      }
    }

    return record;
  }

  getRecentEvents(limit = 30, topic?: NovaEventTopic): NovaEventRecord[] {
    const filtered = topic ? this.history.filter((e) => e.topic === topic) : this.history;
    return filtered.slice(0, Math.max(1, limit));
  }

  clearHistory(): void {
    this.history.length = 0;
  }
}

function sanitizeEventPayload(input: unknown, depth = 0): unknown {
  if (depth > 4) return "[DEPTH_LIMIT]";
  if (typeof input === "string") return redactSensitiveSecrets(input).slice(0, 600);
  if (typeof input === "number" || typeof input === "boolean" || input === null) return input;
  if (Array.isArray(input)) {
    return input.slice(0, 20).map((item) => sanitizeEventPayload(item, depth + 1));
  }
  if (typeof input === "object") {
    const out: Record<string, unknown> = {};
    for (const [k, v] of Object.entries(input as Record<string, unknown>).slice(0, 25)) {
      if (/key|token|secret|password|credential/i.test(k)) {
        out[k] = "[REDACTED]";
      } else {
        out[k] = sanitizeEventPayload(v, depth + 1);
      }
    }
    return out;
  }
  return String(input);
}

// ---------------------------------------------------------------------------
// 2. Developer Intelligence Models & Deterministic Offline Analyzer
// ---------------------------------------------------------------------------

export interface DeveloperFileEntry {
  relativePath: string;
  extension: string;
  lineCount: number;
  bytes: number;
}

export interface DeveloperHotspot {
  relativePath: string;
  lineCount: number;
  severity: "info" | "warning" | "high";
  reason: string;
}

export interface DeveloperSuggestedCommand {
  label: string;
  command: string;
  category: "build" | "test" | "lint" | "run";
  requiresApproval: boolean;
}

export interface DeveloperWorkspaceReport {
  ok: boolean;
  workspaceName: string;
  rootPathDisplay: string;
  scannedAtIso: string;
  scanDurationMs: number;
  offlineCapable: boolean;
  truncatedByCap: boolean;
  totalFilesScanned: number;
  totalLinesMeasured: number;
  detectedStacks: string[];
  frameworksAndRuntimes: string[];
  projectManifests: string[];
  packageScripts: Record<string, string>;
  dotnetProjects: string[];
  topHotspots: DeveloperHotspot[];
  duplicationSignals: string[];
  suggestedCommands: DeveloperSuggestedCommand[];
  architectureRisks: string[];
  aiBrief?: string;
  modelUsed?: string;
  error?: string;
}

export const DEV_IGNORED_DIRECTORIES = new Set([
  ".git",
  "node_modules",
  "dist",
  "build",
  "bin",
  "obj",
  ".vs",
  ".idea",
  ".next",
  "coverage",
  "__pycache__",
  ".venv",
]);

export function analyzeDeveloperManifests(params: {
  workspaceName: string;
  rootPathDisplay: string;
  files: DeveloperFileEntry[];
  packageJsonContent?: string;
  truncatedByCap?: boolean;
  scanDurationMs?: number;
}): DeveloperWorkspaceReport {
  const startedMs = params.scanDurationMs ?? 0;
  const files = params.files;
  const manifests: string[] = [];
  const dotnetProjects: string[] = [];
  const stacks = new Set<string>();
  const frameworks = new Set<string>();
  const commands: DeveloperSuggestedCommand[] = [];
  let totalLines = 0;

  for (const f of files) {
    totalLines += Math.max(0, f.lineCount);
    const lower = f.relativePath.toLowerCase();
    const base = lower.split("/").pop() || lower;

    if (
      base === "package.json" ||
      base === "tsconfig.json" ||
      base === "cargo.toml" ||
      base === "pyproject.toml" ||
      base === "requirements.txt" ||
      base === "go.mod" ||
      base.endsWith(".sln")
    ) {
      manifests.push(f.relativePath);
    }

    if (lower.endsWith(".csproj")) {
      dotnetProjects.push(f.relativePath);
      manifests.push(f.relativePath);
      stacks.add(".NET / C#");
    }
    if (f.extension === ".ts" || f.extension === ".tsx") stacks.add("TypeScript");
    if (f.extension === ".js" || f.extension === ".jsx") stacks.add("JavaScript");
    if (f.extension === ".xaml") {
      stacks.add("WPF / XAML");
      frameworks.add("Windows Presentation Foundation (WPF)");
    }
    if (f.extension === ".py") stacks.add("Python");
    if (f.extension === ".rs") stacks.add("Rust");
    if (f.extension === ".go") stacks.add("Go");
  }

  // Parse package.json safely without exposing secrets
  const packageScripts: Record<string, string> = {};
  if (params.packageJsonContent) {
    try {
      const pkg = JSON.parse(params.packageJsonContent) as {
        scripts?: Record<string, unknown>;
        dependencies?: Record<string, unknown>;
        devDependencies?: Record<string, unknown>;
      };
      if (pkg.scripts && typeof pkg.scripts === "object") {
        for (const [k, v] of Object.entries(pkg.scripts)) {
          if (typeof v === "string") {
            packageScripts[k] = redactSensitiveSecrets(v).slice(0, 120);
          }
        }
      }
      const allDeps = {
        ...(pkg.dependencies ?? {}),
        ...(pkg.devDependencies ?? {}),
      };
      if ("react" in allDeps) frameworks.add("React");
      if ("vite" in allDeps) frameworks.add("Vite");
      if ("express" in allDeps) frameworks.add("Express");
      if ("tailwindcss" in allDeps) frameworks.add("Tailwind CSS");
      if ("@google/genai" in allDeps) frameworks.add("Google Gen AI SDK (@google/genai)");
      if ("typescript" in allDeps) frameworks.add("TypeScript");
    } catch {
      // Ignore malformed JSON gracefully
    }
  }

  if (dotnetProjects.length > 0) {
    frameworks.add(".NET 8 Windows Desktop SDK");
  }

  // Build actionable command suggestions
  if (packageScripts.test) {
    commands.push({
      label: "Run Automated Tests",
      command: "npm test",
      category: "test",
      requiresApproval: false,
    });
  }
  if (packageScripts.lint) {
    commands.push({
      label: "Run TypeScript Typecheck",
      command: "npm run lint",
      category: "lint",
      requiresApproval: false,
    });
  }
  if (packageScripts.build) {
    commands.push({
      label: "Build Web Production Bundle",
      command: "npm run build",
      category: "build",
      requiresApproval: false,
    });
  }
  for (const proj of dotnetProjects.slice(0, 3)) {
    commands.push({
      label: `Build ${proj.split("/").pop()} (Release)`,
      command: `dotnet build "${proj}" -c Release`,
      category: "build",
      requiresApproval: false,
    });
  }

  // Detect oversized module hotspots (> 800 lines)
  const topHotspots: DeveloperHotspot[] = files
    .filter((f) => f.lineCount >= 750 && !f.relativePath.includes(".test."))
    .sort((a, b) => b.lineCount - a.lineCount)
    .slice(0, 6)
    .map((f) => ({
      relativePath: f.relativePath,
      lineCount: f.lineCount,
      severity: f.lineCount >= 2000 ? "high" : f.lineCount >= 1200 ? "warning" : "info",
      reason:
        f.lineCount >= 2000
          ? "Large monolithic file (>2,000 lines); split new features into separate modules."
          : "Large module (>750 lines); candidate for incremental extraction.",
    }));

  // Detect duplicated filenames across sibling .NET projects (e.g., WindowsNotch vs WindowsNotchPro)
  const duplicationSignals: string[] = [];
  const byBasename = new Map<string, string[]>();
  for (const f of files) {
    if (!f.relativePath.endsWith(".cs") && !f.relativePath.endsWith(".ts")) continue;
    const base = f.relativePath.split("/").pop() || "";
    if (!base || base === "App.xaml.cs" || base === "MainWindow.xaml.cs") continue;
    const list = byBasename.get(base) ?? [];
    list.push(f.relativePath);
    byBasename.set(base, list);
  }
  for (const [base, paths] of byBasename.entries()) {
    if (paths.length > 1) {
      duplicationSignals.push(
        `Shared filename "${base}" appears in ${paths.length} targets (${paths.join(", ")}) — candidate for shared Nova.Core extraction.`
      );
    }
  }

  const architectureRisks: string[] = [];
  if (topHotspots.some((h) => h.severity === "high")) {
    architectureRisks.push(
      "One or more UI/server entry files exceed 2,000 lines; keep new business logic in dedicated service modules."
    );
  }
  if (duplicationSignals.length >= 2) {
    architectureRisks.push(
      `${duplicationSignals.length} service modules are mirrored across sibling targets; keep contracts synchronized or extract a shared class library.`
    );
  }
  if (params.truncatedByCap) {
    architectureRisks.push(
      "Scan stopped at bounded safety cap to protect CPU/RAM on modest hardware."
    );
  }

  return {
    ok: true,
    workspaceName: params.workspaceName,
    rootPathDisplay: params.rootPathDisplay,
    scannedAtIso: new Date().toISOString(),
    scanDurationMs: startedMs,
    offlineCapable: true,
    truncatedByCap: Boolean(params.truncatedByCap),
    totalFilesScanned: files.length,
    totalLinesMeasured: totalLines,
    detectedStacks: Array.from(stacks),
    frameworksAndRuntimes: Array.from(frameworks),
    projectManifests: manifests.slice(0, 20),
    packageScripts,
    dotnetProjects,
    topHotspots,
    duplicationSignals: duplicationSignals.slice(0, 8),
    suggestedCommands: commands,
    architectureRisks,
  };
}

// ---------------------------------------------------------------------------
// 3. Adaptive Workspace Engine
// ---------------------------------------------------------------------------

export type AdaptiveModeId =
  | "coding"
  | "communication"
  | "operations"
  | "focus"
  | "privacy_lockdown";

export type ResourcePosture = "eco_low_cpu" | "balanced" | "active_assistant";

export interface AdaptiveWorkspaceRecommendation {
  mode: AdaptiveModeId;
  title: string;
  recommendedWorkspaceTab:
    | "privacy"
    | "tasks"
    | "memory"
    | "messages"
    | "providers"
    | "proactive"
    | "nextgen"
    | "dev_workspace"
    | "updates"
    | "about";
  resourcePosture: ResourcePosture;
  backgroundPollingPaused: boolean;
  priorityActions: Array<{ id: string; label: string; targetTab: string; detail: string }>;
  adaptationReason: string;
  evaluatedAtIso: string;
}

export interface AdaptiveContextSignal {
  privacyMode: PrivacyOperatingMode;
  activeAppName?: string;
  activeWindowTitle?: string;
  unreadMessageCount?: number;
  hasActiveAutonomyTask?: boolean;
  isFocusOrBreakActive?: boolean;
  isOffline?: boolean;
  onBatteryPower?: boolean;
}

export class AdaptiveWorkspaceEngine {
  evaluate(signal: AdaptiveContextSignal): AdaptiveWorkspaceRecommendation {
    const appLower = `${signal.activeAppName ?? ""} ${signal.activeWindowTitle ?? ""}`.toLowerCase();
    const nowIso = new Date().toISOString();

    const resourcePosture: ResourcePosture =
      signal.privacyMode === "PRIVATE" || signal.onBatteryPower || signal.isFocusOrBreakActive
        ? "eco_low_cpu"
        : signal.privacyMode === "ASSISTANT"
        ? "active_assistant"
        : "balanced";

    // 1. Privacy Lockdown always overrides adaptation
    if (signal.privacyMode === "PRIVATE") {
      return {
        mode: "privacy_lockdown",
        title: "Privacy Lockdown Mode",
        recommendedWorkspaceTab: "privacy",
        resourcePosture: "eco_low_cpu",
        backgroundPollingPaused: true,
        priorityActions: [
          {
            id: "review-privacy",
            label: "Privacy & Scopes",
            targetTab: "privacy",
            detail: "Context capture, messaging reads, and repo scanning are paused.",
          },
          {
            id: "offline-memory",
            label: "Local Memory Vault",
            targetTab: "memory",
            detail: "Inspect or edit your saved local preferences without external calls.",
          },
        ],
        adaptationReason:
          "Adapted to Privacy Lockdown because Privacy Mode is set to PRIVATE.",
        evaluatedAtIso: nowIso,
      };
    }

    // 2. Focus / Healthy Break posture
    if (signal.isFocusOrBreakActive) {
      return {
        mode: "focus",
        title: "Focus & Low-Overhead Mode",
        recommendedWorkspaceTab: "tasks",
        resourcePosture: "eco_low_cpu",
        backgroundPollingPaused: true,
        priorityActions: [
          {
            id: "check-tasks",
            label: "Focus Timer & Tasks",
            targetTab: "tasks",
            detail: "Non-essential animations and proactive nudges are throttled.",
          },
        ],
        adaptationReason:
          "Adapted to Focus Mode to reduce interruptions and CPU overhead during deep work.",
        evaluatedAtIso: nowIso,
      };
    }

    // 3. Coding / Developer Environment detected
    if (
      /(vs\s*code|visual studio|rider|webstorm|pycharm|cursor|terminal|powershell|cmd|git|github|\.ts|\.cs|\.py)/i.test(
        appLower
      )
    ) {
      return {
        mode: "coding",
        title: "Developer & Engineering Workspace",
        recommendedWorkspaceTab: "dev_workspace",
        resourcePosture,
        backgroundPollingPaused: Boolean(signal.onBatteryPower),
        priorityActions: [
          {
            id: "scan-codebase",
            label: "Analyze Repository & Hotspots",
            targetTab: "dev_workspace",
            detail: "Inspect stacks, tests, build commands, and architectural hotspots.",
          },
          {
            id: "run-dev-autonomy",
            label: "Run Dev Autonomy Workflow",
            targetTab: "tasks",
            detail: "Coordinate VS Code, project workspace, and documentation checks.",
          },
          {
            id: "dev-memory",
            label: "Recall Project Memory",
            targetTab: "memory",
            detail: "Surface saved architecture notes and coding preferences.",
          },
        ],
        adaptationReason: `Adapted to Developer Workspace because "${signal.activeAppName || "a code editor/terminal"}" is active${signal.isOffline ? " (offline-ready diagnostics active)" : ""}.`,
        evaluatedAtIso: nowIso,
      };
    }

    // 4. Communication / Messaging context detected
    if (
      (signal.unreadMessageCount ?? 0) > 0 ||
      /(instagram|whatsapp|messenger|teams|slack|discord|outlook|mail)/i.test(appLower)
    ) {
      return {
        mode: "communication",
        title: "Communication & Reply Workspace",
        recommendedWorkspaceTab: "messages",
        resourcePosture,
        backgroundPollingPaused: false,
        priorityActions: [
          {
            id: "open-messaging-center",
            label: "Review Messages & Draft Replies",
            targetTab: "messages",
            detail: "Inspect facts vs. interpretations and stage an approved reply.",
          },
          {
            id: "check-nextgen-shield",
            label: "Prompt-Injection Guard Status",
            targetTab: "nextgen",
            detail: "Verify untrusted message isolation before AI analysis.",
          },
        ],
        adaptationReason:
          (signal.unreadMessageCount ?? 0) > 0
            ? `Adapted to Communication Workspace (${signal.unreadMessageCount} unread incoming message(s)).`
            : `Adapted to Communication Workspace for "${signal.activeAppName || "messaging app"}".`,
        evaluatedAtIso: nowIso,
      };
    }

    // 5. Default: Autonomous Operations Workspace
    return {
      mode: "operations",
      title: signal.hasActiveAutonomyTask
        ? "Active Autonomy Operations"
        : "General Assistant Workspace",
      recommendedWorkspaceTab: signal.hasActiveAutonomyTask ? "tasks" : "nextgen",
      resourcePosture,
      backgroundPollingPaused: Boolean(signal.onBatteryPower),
      priorityActions: [
        {
          id: "open-task-center",
          label: "Task Center & Schedules",
          targetTab: "tasks",
          detail: "Plan multi-step operations with L1/L2/L3 approval controls.",
        },
        {
          id: "open-dev-intel",
          label: "Developer Workspace Inspector",
          targetTab: "dev_workspace",
          detail: "Run read-only codebase diagnostics anytime.",
        },
      ],
      adaptationReason: signal.hasActiveAutonomyTask
        ? "Adapted to Active Autonomy Operations while a multi-step task is running."
        : "Adapted to balanced Assistant Workspace posture.",
      evaluatedAtIso: nowIso,
    };
  }
}

// ---------------------------------------------------------------------------
// 4. NovaCoreOrchestrator (Privacy-Gated Coordination)
// ---------------------------------------------------------------------------

export class NovaCoreOrchestrator {
  public readonly eventBus: NovaEventBus;
  public readonly adaptiveEngine: AdaptiveWorkspaceEngine;
  private lastAdaptation: AdaptiveWorkspaceRecommendation;
  private lastEvaluatedFingerprint = "";
  private activeTask: AutonomyTaskRecord | null = null;

  constructor(
    eventBus = new NovaEventBus(120),
    adaptiveEngine = new AdaptiveWorkspaceEngine()
  ) {
    this.eventBus = eventBus;
    this.adaptiveEngine = adaptiveEngine;
    this.lastAdaptation = adaptiveEngine.evaluate({ privacyMode: "CONTEXT" });
  }

  syncContext(signal: AdaptiveContextSignal): {
    changed: boolean;
    recommendation: AdaptiveWorkspaceRecommendation;
  } {
    const fingerprint = JSON.stringify({
      privacyMode: signal.privacyMode,
      activeAppName: signal.activeAppName ?? "",
      activeWindowTitle: signal.activeWindowTitle ?? "",
      unreadMessageCount: signal.unreadMessageCount ?? 0,
      hasActiveAutonomyTask: Boolean(signal.hasActiveAutonomyTask),
      isFocusOrBreakActive: Boolean(signal.isFocusOrBreakActive),
      isOffline: Boolean(signal.isOffline),
      onBatteryPower: Boolean(signal.onBatteryPower),
    });

    if (fingerprint === this.lastEvaluatedFingerprint) {
      return { changed: false, recommendation: this.lastAdaptation };
    }

    this.lastEvaluatedFingerprint = fingerprint;
    const prevMode = this.lastAdaptation.mode;
    const next = this.adaptiveEngine.evaluate(signal);
    this.lastAdaptation = next;

    this.eventBus.emit(
      signal.privacyMode === "PRIVATE" ? "security.blocked" : "workspace.adapted",
      "NovaCoreOrchestrator",
      prevMode === next.mode
        ? `Workspace posture refreshed: ${next.title}`
        : `Adaptive mode shifted: ${prevMode} -> ${next.mode}`,
      {
        mode: next.mode,
        recommendedTab: next.recommendedWorkspaceTab,
        resourcePosture: next.resourcePosture,
      }
    );

    return { changed: true, recommendation: next };
  }

  recordAutonomyTask(task: AutonomyTaskRecord): void {
    this.activeTask = task;
    this.eventBus.emit("task.progressed", "NovaAutonomyEngine", `${task.goal}: ${task.status}`, {
      taskId: task.taskId,
      status: task.status,
      stepCount: task.steps.length,
    });
  }

  recordDeveloperScan(report: DeveloperWorkspaceReport): void {
    this.eventBus.emit(
      "dev.workspace_analyzed",
      "DeveloperIntelligenceService",
      `Scanned ${report.totalFilesScanned} file(s) in ${report.workspaceName} (${report.detectedStacks.join(", ") || "general"})`,
      {
        totalFilesScanned: report.totalFilesScanned,
        hotspotCount: report.topHotspots.length,
        duplicationSignals: report.duplicationSignals.length,
      }
    );
  }

  getDiagnosticsSnapshot() {
    return {
      adaptation: this.lastAdaptation,
      activeTaskId: this.activeTask?.taskId ?? null,
      recentEvents: this.eventBus.getRecentEvents(20),
    };
  }
}
