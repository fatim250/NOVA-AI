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
  | "study"
  | "productivity"
  | "media"
  | "focus"
  | "privacy_lockdown";

export type ResourcePosture = "eco_low_cpu" | "balanced" | "active_assistant";

export interface AdaptiveModeDescriptor {
  id: AdaptiveModeId;
  label: string;
  shortLabel: string;
  accentHex: string;
  description: string;
}

export const ADAPTIVE_MODE_CATALOG: AdaptiveModeDescriptor[] = [
  {
    id: "coding",
    label: "Coding & Engineering",
    shortLabel: "Coding",
    accentHex: "#38bdf8",
    description: "Codebase analysis, terminal tools, and engineering autonomy.",
  },
  {
    id: "communication",
    label: "Communication & Replies",
    shortLabel: "Communication",
    accentHex: "#34d399",
    description: "Authorized message summaries, tone checks, and approved draft replies.",
  },
  {
    id: "study",
    label: "Study & Research",
    shortLabel: "Study",
    accentHex: "#a78bfa",
    description: "Notes, reading comprehension, citations, and quiet concentration.",
  },
  {
    id: "productivity",
    label: "Productivity & Tasks",
    shortLabel: "Productivity",
    accentHex: "#60a5fa",
    description: "Task schedules, documents, planning, and verified autonomy runs.",
  },
  {
    id: "media",
    label: "Media & Listening",
    shortLabel: "Media",
    accentHex: "#f59e0b",
    description: "Playback controls, smart audio ducking, and quiet assistant speech.",
  },
  {
    id: "focus",
    label: "Focus & Deep Work",
    shortLabel: "Focus",
    accentHex: "#2dd4bf",
    description: "Suppressed nudges, stopped idle motion, and eco low-CPU posture.",
  },
  {
    id: "privacy_lockdown",
    label: "Private Lockdown",
    shortLabel: "Private",
    accentHex: "#fb7185",
    description: "Zero context inspection, paused scans, and local-only protection.",
  },
];

export function normalizeAdaptiveModeId(input?: string | null): AdaptiveModeId | null {
  if (!input) return null;
  const clean = input.trim().toLowerCase().replace(/[\s-]+/g, "_");
  switch (clean) {
    case "coding":
    case "developer":
    case "dev":
      return "coding";
    case "communication":
    case "comms":
    case "messages":
      return "communication";
    case "study":
    case "research":
    case "learning":
      return "study";
    case "productivity":
    case "operations":
    case "tasks":
      return "productivity";
    case "media":
    case "music":
    case "playback":
      return "media";
    case "focus":
    case "break":
      return "focus";
    case "privacy_lockdown":
    case "privacylockdown":
    case "private":
    case "privacy":
      return "privacy_lockdown";
    default:
      return null;
  }
}

export interface AdaptiveWorkspaceRecommendation {
  mode: AdaptiveModeId;
  label: string;
  title: string;
  accentHex: string;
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
  continuousScreenPolling: false;
  contextAuthorized: boolean;
  autoAdaptationEnabled: boolean;
  isManualOverride: boolean;
  previousMode?: AdaptiveModeId;
  priorityActions: Array<{ id: string; label: string; targetTab: string; detail: string }>;
  adaptationReason: string;
  evaluatedAtIso: string;
}

export interface AdaptiveContextSignal {
  privacyMode: PrivacyOperatingMode;
  contextCollectionAuthorized?: boolean;
  screenCaptureAuthorized?: boolean;
  autoAdaptationEnabled?: boolean;
  manualMode?: AdaptiveModeId | string | null;
  previousMode?: AdaptiveModeId | null;
  activeAppName?: string;
  activeWindowTitle?: string;
  unreadMessageCount?: number;
  hasActiveAutonomyTask?: boolean;
  isFocusOrBreakActive?: boolean;
  isMediaPlaying?: boolean;
  mediaTitle?: string;
  isOffline?: boolean;
  onBatteryPower?: boolean;
}

export interface AdaptiveModeTransition {
  id: string;
  fromMode: AdaptiveModeId;
  toMode: AdaptiveModeId;
  reason: string;
  isManualOverride: boolean;
  timestampIso: string;
}

function buildRecommendationForMode(params: {
  mode: AdaptiveModeId;
  resourcePosture: ResourcePosture;
  backgroundPollingPaused: boolean;
  contextAuthorized: boolean;
  autoAdaptationEnabled: boolean;
  isManualOverride: boolean;
  previousMode?: AdaptiveModeId;
  adaptationReason: string;
  hasActiveAutonomyTask?: boolean;
  nowIso: string;
}): AdaptiveWorkspaceRecommendation {
  const {
    mode,
    resourcePosture,
    backgroundPollingPaused,
    contextAuthorized,
    autoAdaptationEnabled,
    isManualOverride,
    previousMode,
    adaptationReason,
    hasActiveAutonomyTask,
    nowIso,
  } = params;

  switch (mode) {
    case "privacy_lockdown":
      return {
        mode: "privacy_lockdown",
        label: "Private",
        title: "Private Mode (Privacy Lockdown)",
        accentHex: "#fb7185",
        recommendedWorkspaceTab: "privacy",
        resourcePosture: "eco_low_cpu",
        backgroundPollingPaused: true,
        continuousScreenPolling: false,
        contextAuthorized: false,
        autoAdaptationEnabled,
        isManualOverride,
        previousMode,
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
            detail: "Inspect or edit saved local preferences without external calls.",
          },
        ],
        adaptationReason,
        evaluatedAtIso: nowIso,
      };
    case "focus":
      return {
        mode: "focus",
        label: "Focus",
        title: "Focus & Low-Overhead Mode",
        accentHex: "#2dd4bf",
        recommendedWorkspaceTab: "tasks",
        resourcePosture: "eco_low_cpu",
        backgroundPollingPaused: true,
        continuousScreenPolling: false,
        contextAuthorized,
        autoAdaptationEnabled,
        isManualOverride,
        previousMode,
        priorityActions: [
          {
            id: "check-tasks",
            label: "Focus Timer & Tasks",
            targetTab: "tasks",
            detail: "Non-essential animations and proactive nudges are paused.",
          },
          {
            id: "open-privacy",
            label: "Context & Quiet Controls",
            targetTab: "privacy",
            detail: "Verify quiet hours and zero background polling.",
          },
        ],
        adaptationReason,
        evaluatedAtIso: nowIso,
      };
    case "coding":
      return {
        mode: "coding",
        label: "Coding",
        title: "Coding & Engineering Workspace",
        accentHex: "#38bdf8",
        recommendedWorkspaceTab: "dev_workspace",
        resourcePosture,
        backgroundPollingPaused,
        continuousScreenPolling: false,
        contextAuthorized,
        autoAdaptationEnabled,
        isManualOverride,
        previousMode,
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
            detail: "Plan engineering steps with verification and pause/resume controls.",
          },
          {
            id: "dev-memory",
            label: "Recall Project Memory",
            targetTab: "memory",
            detail: "Surface saved architecture notes and coding preferences.",
          },
        ],
        adaptationReason,
        evaluatedAtIso: nowIso,
      };
    case "communication":
      return {
        mode: "communication",
        label: "Communication",
        title: "Communication & Reply Workspace",
        accentHex: "#34d399",
        recommendedWorkspaceTab: "messages",
        resourcePosture,
        backgroundPollingPaused,
        continuousScreenPolling: false,
        contextAuthorized,
        autoAdaptationEnabled,
        isManualOverride,
        previousMode,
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
        adaptationReason,
        evaluatedAtIso: nowIso,
      };
    case "study":
      return {
        mode: "study",
        label: "Study",
        title: "Study & Research Workspace",
        accentHex: "#a78bfa",
        recommendedWorkspaceTab: "memory",
        resourcePosture,
        backgroundPollingPaused,
        continuousScreenPolling: false,
        contextAuthorized,
        autoAdaptationEnabled,
        isManualOverride,
        previousMode,
        priorityActions: [
          {
            id: "study-memory",
            label: "Study Notes & Reference Memory",
            targetTab: "memory",
            detail: "Save key study takeaways and inspect reference knowledge cleanly.",
          },
          {
            id: "study-summarize",
            label: "Summarize Reading Selection",
            targetTab: "messages",
            detail: "Run explicit summarize, translate, or clarification actions on your text.",
          },
          {
            id: "study-tasks",
            label: "Study Schedule & Milestones",
            targetTab: "tasks",
            detail: "Track chapter goals and focus blocks without clutter.",
          },
        ],
        adaptationReason,
        evaluatedAtIso: nowIso,
      };
    case "media":
      return {
        mode: "media",
        label: "Media",
        title: "Media & Listening Workspace",
        accentHex: "#f59e0b",
        recommendedWorkspaceTab: "proactive",
        resourcePosture: backgroundPollingPaused ? "eco_low_cpu" : resourcePosture,
        backgroundPollingPaused,
        continuousScreenPolling: false,
        contextAuthorized,
        autoAdaptationEnabled,
        isManualOverride,
        previousMode,
        priorityActions: [
          {
            id: "audio-ducking",
            label: "Voice & Audio Controls",
            targetTab: "proactive",
            detail: "Quiet voice cues during music playback and smart audio ducking.",
          },
          {
            id: "media-notes",
            label: "Capture Quick Listening Note",
            targetTab: "memory",
            detail: "Save podcast timestamps or study notes on demand.",
          },
        ],
        adaptationReason,
        evaluatedAtIso: nowIso,
      };
    case "productivity":
    default:
      return {
        mode: "productivity",
        label: "Productivity",
        title: hasActiveAutonomyTask
          ? "Productivity · Active Autonomy"
          : "Productivity & Planning Workspace",
        accentHex: "#60a5fa",
        recommendedWorkspaceTab: "tasks",
        resourcePosture,
        backgroundPollingPaused,
        continuousScreenPolling: false,
        contextAuthorized,
        autoAdaptationEnabled,
        isManualOverride,
        previousMode,
        priorityActions: [
          {
            id: "open-task-center",
            label: "Verified Autonomy Timeline",
            targetTab: "tasks",
            detail: "Track goal, plan, permissions, verification evidence, and pause/resume.",
          },
          {
            id: "open-dev-intel",
            label: "Adaptive & Dev Workspace",
            targetTab: "dev_workspace",
            detail: "Inspect event-driven transitions or run read-only repo checks.",
          },
        ],
        adaptationReason,
        evaluatedAtIso: nowIso,
      };
  }
}

export class AdaptiveWorkspaceEngine {
  evaluate(signal: AdaptiveContextSignal): AdaptiveWorkspaceRecommendation {
    const nowIso = new Date().toISOString();
    const autoAdaptationEnabled = signal.autoAdaptationEnabled !== false;
    const contextAuthorized =
      signal.privacyMode !== "PRIVATE" && signal.contextCollectionAuthorized !== false;
    const normalizedManual = normalizeAdaptiveModeId(signal.manualMode ?? null);
    const previousMode = signal.previousMode ?? undefined;

    const resourcePosture: ResourcePosture =
      signal.privacyMode === "PRIVATE" || signal.onBatteryPower || signal.isFocusOrBreakActive
        ? "eco_low_cpu"
        : signal.privacyMode === "ASSISTANT"
        ? "active_assistant"
        : "balanced";

    if (signal.privacyMode === "PRIVATE") {
      return buildRecommendationForMode({
        mode: "privacy_lockdown",
        resourcePosture: "eco_low_cpu",
        backgroundPollingPaused: true,
        contextAuthorized: false,
        autoAdaptationEnabled,
        isManualOverride: normalizedManual === "privacy_lockdown",
        previousMode,
        adaptationReason:
          "Private Mode is active — context inspection, automatic adaptation, and background polling are stopped.",
        hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
        nowIso,
      });
    }

    if (normalizedManual) {
      return buildRecommendationForMode({
        mode: normalizedManual,
        resourcePosture:
          normalizedManual === "focus" || normalizedManual === "privacy_lockdown"
            ? "eco_low_cpu"
            : resourcePosture,
        backgroundPollingPaused:
          normalizedManual === "focus" ||
          normalizedManual === "privacy_lockdown" ||
          Boolean(signal.onBatteryPower),
        contextAuthorized:
          normalizedManual === "privacy_lockdown" ? false : contextAuthorized,
        autoAdaptationEnabled,
        isManualOverride: true,
        previousMode,
        adaptationReason: autoAdaptationEnabled
          ? `Manually pinned to ${ADAPTIVE_MODE_CATALOG.find((m) => m.id === normalizedManual)?.shortLabel ?? normalizedManual} mode by user selection.`
          : `Auto-adaptation disabled; staying in user-selected ${ADAPTIVE_MODE_CATALOG.find((m) => m.id === normalizedManual)?.shortLabel ?? normalizedManual} mode.`,
        hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
        nowIso,
      });
    }

    if (!autoAdaptationEnabled) {
      const heldMode = previousMode && previousMode !== "privacy_lockdown" ? previousMode : "productivity";
      return buildRecommendationForMode({
        mode: heldMode,
        resourcePosture,
        backgroundPollingPaused: Boolean(signal.onBatteryPower),
        contextAuthorized,
        autoAdaptationEnabled: false,
        isManualOverride: false,
        previousMode,
        adaptationReason:
          "Automatic workspace adaptation is disabled; holding current workspace layout until you switch modes manually.",
        hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
        nowIso,
      });
    }

    if (!contextAuthorized) {
      return buildRecommendationForMode({
        mode: "privacy_lockdown",
        resourcePosture: "eco_low_cpu",
        backgroundPollingPaused: true,
        contextAuthorized: false,
        autoAdaptationEnabled: true,
        isManualOverride: false,
        previousMode,
        adaptationReason:
          "Active window inspection is not authorized; enable Context/Assistant authorization or choose a manual mode.",
        hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
        nowIso,
      });
    }

    const appLower = `${signal.activeAppName ?? ""} ${signal.activeWindowTitle ?? ""}`.toLowerCase();

    if (signal.isFocusOrBreakActive) {
      return buildRecommendationForMode({
        mode: "focus",
        resourcePosture: "eco_low_cpu",
        backgroundPollingPaused: true,
        contextAuthorized: true,
        autoAdaptationEnabled: true,
        isManualOverride: false,
        previousMode,
        adaptationReason:
          "Switched to Focus Mode because a focus block or healthy break is active (notifications and polling paused).",
        hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
        nowIso,
      });
    }

    if (
      /(vs\s*code|visual studio|rider|webstorm|pycharm|cursor|terminal|powershell|cmd|git|github|\.ts|\.cs|\.py)/i.test(
        appLower
      )
    ) {
      return buildRecommendationForMode({
        mode: "coding",
        resourcePosture,
        backgroundPollingPaused: Boolean(signal.onBatteryPower),
        contextAuthorized: true,
        autoAdaptationEnabled: true,
        isManualOverride: false,
        previousMode,
        adaptationReason: `Switched to Coding mode because authorized foreground app "${signal.activeAppName || "code editor/terminal"}" is active${signal.isOffline ? " (offline diagnostics ready)" : ""}.`,
        hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
        nowIso,
      });
    }

    if (
      (signal.unreadMessageCount ?? 0) > 0 ||
      /(instagram|whatsapp|messenger|teams|slack|discord|outlook|mail)/i.test(appLower)
    ) {
      return buildRecommendationForMode({
        mode: "communication",
        resourcePosture,
        backgroundPollingPaused: false,
        contextAuthorized: true,
        autoAdaptationEnabled: true,
        isManualOverride: false,
        previousMode,
        adaptationReason:
          (signal.unreadMessageCount ?? 0) > 0
            ? `Switched to Communication mode due to ${signal.unreadMessageCount} unread authorized message(s).`
            : `Switched to Communication mode because "${signal.activeAppName || "messaging app"}" is active.`,
        hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
        nowIso,
      });
    }

    if (
      /(notion|obsidian|anki|onenote|kindle|coursera|edx|canvas|zotero|mendeley|arxiv|wikipedia|khan|pdf|lecture|textbook|study|research)/i.test(
        appLower
      )
    ) {
      return buildRecommendationForMode({
        mode: "study",
        resourcePosture,
        backgroundPollingPaused: Boolean(signal.onBatteryPower),
        contextAuthorized: true,
        autoAdaptationEnabled: true,
        isManualOverride: false,
        previousMode,
        adaptationReason: `Switched to Study mode for reading/note workspace "${signal.activeAppName || signal.activeWindowTitle || "study document"}".`,
        hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
        nowIso,
      });
    }

    if (
      signal.isMediaPlaying ||
      /(spotify|vlc|netflix|apple music|itunes|foobar|musicbee|prime video|youtube)/i.test(
        appLower
      )
    ) {
      return buildRecommendationForMode({
        mode: "media",
        resourcePosture: signal.onBatteryPower ? "eco_low_cpu" : resourcePosture,
        backgroundPollingPaused: Boolean(signal.onBatteryPower),
        contextAuthorized: true,
        autoAdaptationEnabled: true,
        isManualOverride: false,
        previousMode,
        adaptationReason: signal.mediaTitle
          ? `Switched to Media mode for active playback (${signal.mediaTitle}).`
          : `Switched to Media mode for active media session "${signal.activeAppName || "media player"}".`,
        hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
        nowIso,
      });
    }

    return buildRecommendationForMode({
      mode: "productivity",
      resourcePosture,
      backgroundPollingPaused: Boolean(signal.onBatteryPower),
      contextAuthorized: true,
      autoAdaptationEnabled: true,
      isManualOverride: false,
      previousMode,
      adaptationReason: signal.hasActiveAutonomyTask
        ? "Switched to Productivity mode while an autonomous task timeline is active."
        : `Switched to Productivity mode${signal.activeAppName ? ` for "${signal.activeAppName}"` : " for balanced planning & tasks"}.`,
      hasActiveAutonomyTask: signal.hasActiveAutonomyTask,
      nowIso,
    });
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
  private autoAdaptationEnabled = true;
  private manualMode: AdaptiveModeId | null = null;
  private readonly transitionHistory: AdaptiveModeTransition[] = [];

  constructor(
    eventBus = new NovaEventBus(120),
    adaptiveEngine = new AdaptiveWorkspaceEngine()
  ) {
    this.eventBus = eventBus;
    this.adaptiveEngine = adaptiveEngine;
    this.lastAdaptation = adaptiveEngine.evaluate({
      privacyMode: "CONTEXT",
      autoAdaptationEnabled: true,
      manualMode: null,
    });
  }

  setAutoAdaptation(enabled: boolean): void {
    this.autoAdaptationEnabled = enabled;
    this.lastEvaluatedFingerprint = "";
  }

  setManualMode(mode: AdaptiveModeId | string | null): void {
    this.manualMode = normalizeAdaptiveModeId(mode);
    this.lastEvaluatedFingerprint = "";
  }

  getManualMode(): AdaptiveModeId | null {
    return this.manualMode;
  }

  isAutoAdaptationEnabled(): boolean {
    return this.autoAdaptationEnabled;
  }

  getTransitionHistory(limit = 12): AdaptiveModeTransition[] {
    return this.transitionHistory.slice(0, Math.max(1, limit));
  }

  syncContext(signal: AdaptiveContextSignal): {
    changed: boolean;
    recommendation: AdaptiveWorkspaceRecommendation;
  } {
    const effectiveAuto =
      signal.autoAdaptationEnabled !== undefined
        ? signal.autoAdaptationEnabled
        : this.autoAdaptationEnabled;
    const effectiveManual =
      signal.manualMode !== undefined
        ? normalizeAdaptiveModeId(signal.manualMode)
        : this.manualMode;

    const fingerprint = JSON.stringify({
      privacyMode: signal.privacyMode,
      contextCollectionAuthorized: signal.contextCollectionAuthorized !== false,
      screenCaptureAuthorized: Boolean(signal.screenCaptureAuthorized),
      autoAdaptationEnabled: effectiveAuto,
      manualMode: effectiveManual,
      activeAppName: signal.activeAppName ?? "",
      activeWindowTitle: signal.activeWindowTitle ?? "",
      unreadMessageCount: signal.unreadMessageCount ?? 0,
      hasActiveAutonomyTask: Boolean(signal.hasActiveAutonomyTask),
      isFocusOrBreakActive: Boolean(signal.isFocusOrBreakActive),
      isMediaPlaying: Boolean(signal.isMediaPlaying),
      mediaTitle: signal.mediaTitle ?? "",
      isOffline: Boolean(signal.isOffline),
      onBatteryPower: Boolean(signal.onBatteryPower),
    });

    if (fingerprint === this.lastEvaluatedFingerprint) {
      return { changed: false, recommendation: this.lastAdaptation };
    }

    this.lastEvaluatedFingerprint = fingerprint;
    const prevMode = this.lastAdaptation.mode;
    const next = this.adaptiveEngine.evaluate({
      ...signal,
      autoAdaptationEnabled: effectiveAuto,
      manualMode: effectiveManual,
      previousMode: prevMode,
    });
    this.lastAdaptation = next;

    if (prevMode !== next.mode) {
      this.transitionHistory.unshift({
        id: `tr_${Date.now()}_${Math.random().toString(36).slice(2, 6)}`,
        fromMode: prevMode,
        toMode: next.mode,
        reason: next.adaptationReason,
        isManualOverride: next.isManualOverride,
        timestampIso: next.evaluatedAtIso,
      });
      if (this.transitionHistory.length > 12) {
        this.transitionHistory.length = 12;
      }
    }

    this.eventBus.emit(
      next.mode === "privacy_lockdown" ? "security.blocked" : "workspace.adapted",
      "NovaCoreOrchestrator",
      prevMode === next.mode
        ? `Workspace posture refreshed: ${next.title}`
        : `Adaptive mode shifted: ${prevMode} -> ${next.mode} (${next.adaptationReason})`,
      {
        mode: next.mode,
        previousMode: prevMode,
        recommendedTab: next.recommendedWorkspaceTab,
        resourcePosture: next.resourcePosture,
        isManualOverride: next.isManualOverride,
        autoAdaptationEnabled: next.autoAdaptationEnabled,
        continuousScreenPolling: next.continuousScreenPolling,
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
      autoAdaptationEnabled: this.autoAdaptationEnabled,
      manualMode: this.manualMode,
      transitionHistory: this.getTransitionHistory(12),
      activeTaskId: this.activeTask?.taskId ?? null,
      recentEvents: this.eventBus.getRecentEvents(20),
    };
  }
}
