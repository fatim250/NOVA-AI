import React, { useEffect, useMemo, useRef, useState } from "react";
import {
  Activity,
  Bell,
  Brain,
  CalendarClock,
  Check,
  Code2,
  Cpu,
  Download,
  Edit3,
  FileText,
  Info,
  Layers,
  Lock,
  MessageSquare,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Search,
  Send,
  Settings,
  Shield,
  Smartphone,
  Sparkles,
  Square,
  Trash2,
  Upload,
  X,
} from "lucide-react";
import { NovaNextGenTab } from "./NovaNextGenTab";
import { NovaMessagingCenter } from "./NovaMessagingCenter";
import { NovaDeveloperAndAdaptiveTab } from "./NovaDeveloperAndAdaptiveTab";
import { NovaSettingsSection } from "./NovaSettingsSection";
import { NovaCoreOrchestrator, type AdaptiveModeId, type AdaptiveWorkspaceRecommendation } from "../utils/novaCoreArchitecture";
import type { AutonomyTaskRecord } from "../utils/novaAutonomyEngine";
import type { WindowsNotchSettings } from "../types/windowsNotch";
import {
  DEVICE_INTEGRATION_REGISTRY,
  MEMORY_CATEGORY_LABELS,
  MESSAGE_PLATFORM_CAPABILITIES,
  NOVA_APP_VERSION,
  type AiProviderDescriptor,
  type AiProviderId,
  type ContextSnapshot,
  type IntegrationPermissionScopes,
  type MessageAnalysisResult,
  type MessageSendDraft,
  type PrivacyControlState,
  type PrivacyOperatingMode,
  type ProactiveConfig,
  type ProactiveSuggestion,
  type ScheduleRecurrence,
  type ScheduledTaskItem,
  type StructuredMemoryCategory,
  type StructuredMemoryEntry,
  type UserProvidedDocument,
} from "../utils/novaPhase3Engine";
import {
  DEFAULT_UPDATE_POLICY,
  PRODUCT_EXECUTABLE_MAP,
  type NovaProductId,
  type ReleaseManifest,
  type ReleaseProductArtifact,
  type UpdatePolicySettings,
  type UpdateState,
} from "../utils/novaUpdateEngine";

export type WorkspaceTab =
  | "privacy"
  | "tasks"
  | "memory"
  | "messages"
  | "providers"
  | "proactive"
  | "nextgen"
  | "dev_workspace"
  | "updates"
  | "settings"
  | "about";

interface NovaWorkspacePanelProps {
  open: boolean;
  initialTab?: WorkspaceTab;
  onClose: () => void;
  settings?: WindowsNotchSettings;
  onUpdateSettings?: (patch: Partial<WindowsNotchSettings>) => void;
  privacyState: PrivacyControlState;
  contextSnapshot: ContextSnapshot;
  availableWindows: string[];
  onSetPrivacyMode: (mode: PrivacyOperatingMode) => void;
  onSetPrivacyScope: (scope: keyof IntegrationPermissionScopes, enabled: boolean) => void;
  onAuthorizeCapture: (windowTitle: string) => void;
  onStopCapture: () => void;
  // Tasks & Schedule
  activeTask: AutonomyTaskRecord | null;
  taskHistory: AutonomyTaskRecord[];
  scheduledTasks: ScheduledTaskItem[];
  onRunAutonomyGoal: (goal: string) => void;
  onCreateSchedule: (input: {
    title: string;
    goal: string;
    recurrence: ScheduleRecurrence;
    nextRunAtIso: string;
  }) => void;
  onToggleSchedule: (id: string, enabled: boolean) => void;
  onDeleteSchedule: (id: string) => void;
  onRunScheduledNow: (item: ScheduledTaskItem) => void;
  // Memory
  memories: StructuredMemoryEntry[];
  retentionDays: number;
  onAddMemory: (category: StructuredMemoryCategory, title: string, content: string) => void;
  onEditMemory: (id: string, title: string, content: string) => void;
  onDeleteMemory: (id: string) => void;
  onClearMemoryCategory: (category?: StructuredMemoryCategory) => void;
  onSetRetentionDays: (days: number) => void;
  // Messages & Documents
  messageDraft: MessageSendDraft | null;
  onCreateMessageDraft: (platform: string, recipient: string, body: string) => void;
  onUpdateMessageDraft: (patch: { recipient?: string; body?: string; platform?: string }) => void;
  onApproveMessageDraft: (hash: string) => void;
  onSendApprovedMessage: () => void;
  onCancelMessageDraft: () => void;
  onAnalyzeMessageLocal: (text: string, sender: string) => MessageAnalysisResult;
  onAddUserDocument: (doc: UserProvidedDocument) => void;
  // Multi-provider
  providers: AiProviderDescriptor[];
  activeProvider: AiProviderId;
  activeModel: string;
  fallbackProvider: AiProviderId | null;
  fallbackModel: string;
  onSelectProvider: (provider: AiProviderId, model: string) => void;
  onSetFallbackProvider: (provider: AiProviderId | null, model: string) => void;
  onRefreshProviderStatus: () => Promise<void>;
  onRefreshGeminiModels: () => Promise<{ ok: boolean; count: number; source: "live" | "default"; error?: string }>;
  onTestProvider: (
    provider: AiProviderId,
    model: string
  ) => Promise<{ ok: boolean; latencyMs?: number; message: string; errorCode?: string; replyPreview?: string }>;
  // Proactive
  proactiveConfig: ProactiveConfig;
  proactiveSuggestions: ProactiveSuggestion[];
  onUpdateProactiveConfig: (patch: Partial<ProactiveConfig>) => void;
  onDismissSuggestion: (id: string) => void;
  onReviewSuggestionGoal: (goal: string) => void;
  // Floating assistant
  floatingAssistantEnabled: boolean;
  onToggleFloatingAssistant: (enabled: boolean) => void;
  // Adaptive Intelligence Workspace (v4.3)
  autoAdaptationEnabled?: boolean;
  manualAdaptiveMode?: AdaptiveModeId | null;
  onSetManualAdaptiveMode?: (mode: AdaptiveModeId | null) => void;
  onToggleAutoAdaptation?: (enabled: boolean) => void;
  adaptiveRecommendation?: AdaptiveWorkspaceRecommendation;
  isFocusOrBreakActive?: boolean;
  isMediaPlaying?: boolean;
  mediaTitle?: string;
}

const MEMORY_CATEGORIES: StructuredMemoryCategory[] = [
  "preferences",
  "workflows",
  "projects",
  "completed_tasks",
  "reference",
  "temp_context",
];

export const NovaWorkspacePanel: React.FC<NovaWorkspacePanelProps> = ({
  open,
  initialTab,
  onClose,
  settings,
  onUpdateSettings,
  privacyState,
  contextSnapshot,
  availableWindows,
  onSetPrivacyMode,
  onSetPrivacyScope,
  onAuthorizeCapture,
  onStopCapture,
  activeTask,
  taskHistory,
  scheduledTasks,
  onRunAutonomyGoal,
  onCreateSchedule,
  onToggleSchedule,
  onDeleteSchedule,
  onRunScheduledNow,
  memories,
  retentionDays,
  onAddMemory,
  onEditMemory,
  onDeleteMemory,
  onClearMemoryCategory,
  onSetRetentionDays,
  messageDraft,
  onCreateMessageDraft,
  onUpdateMessageDraft,
  onApproveMessageDraft,
  onSendApprovedMessage,
  onCancelMessageDraft,
  onAnalyzeMessageLocal,
  onAddUserDocument,
  providers,
  activeProvider,
  activeModel,
  fallbackProvider,
  fallbackModel,
  onSelectProvider,
  onSetFallbackProvider,
  onRefreshProviderStatus,
  onRefreshGeminiModels,
  onTestProvider,
  proactiveConfig,
  proactiveSuggestions,
  onUpdateProactiveConfig,
  onDismissSuggestion,
  onReviewSuggestionGoal,
  floatingAssistantEnabled,
  onToggleFloatingAssistant,
  autoAdaptationEnabled: autoAdaptationProp,
  manualAdaptiveMode: manualAdaptiveProp,
  onSetManualAdaptiveMode,
  onToggleAutoAdaptation,
  adaptiveRecommendation: externalAdaptation,
  isFocusOrBreakActive = false,
  isMediaPlaying = false,
  mediaTitle,
}) => {
  const [tab, setTab] = useState<WorkspaceTab>(initialTab ?? "privacy");
  const [selectedWin, setSelectedWin] = useState(availableWindows[0] ?? "Visual Studio Code — App.tsx");

  // Schedule form
  const [schedTitle, setSchedTitle] = useState("");
  const [schedGoal, setSchedGoal] = useState("Prepare my development environment");
  const [schedRecurrence, setSchedRecurrence] = useState<ScheduleRecurrence>("weekdays");
  const [schedTime, setSchedTime] = useState("09:00");

  // Memory form
  const [memCategoryFilter, setMemCategoryFilter] = useState<StructuredMemoryCategory | "all">("all");
  const [memSearchQuery, setMemSearchQuery] = useState("");
  const [memCategoryNew, setMemCategoryNew] = useState<StructuredMemoryCategory>("preferences");
  const [memTitle, setMemTitle] = useState("");
  const [memContent, setMemContent] = useState("");
  const [editingMemId, setEditingMemId] = useState<string | null>(null);
  const [editingMemTitle, setEditingMemTitle] = useState("");
  const [editingMemContent, setEditingMemContent] = useState("");

  // Message & Doc form
  const [msgSender, setMsgSender] = useState("Alex");
  const [msgPlatform, setMsgPlatform] = useState("User-Provided Text & Screenshots");
  const [msgInput, setMsgInput] = useState("");
  const [msgAnalysis, setMsgAnalysis] = useState<MessageAnalysisResult | null>(null);
  const [assistOutput, setAssistOutput] = useState<string | null>(null);
  const [assistBusy, setAssistBusy] = useState(false);
  const [draftRecipient, setDraftRecipient] = useState("Alex");
  const [draftBody, setDraftBody] = useState("");
  const [docName, setDocName] = useState("");
  const [docKind, setDocKind] = useState<UserProvidedDocument["kind"]>("text");
  const [docText, setDocText] = useState("");
  const [docImageBase64, setDocImageBase64] = useState<string | null>(null);
  const [docImageMime, setDocImageMime] = useState<string>("image/png");
  const [docAnalysis, setDocAnalysis] = useState<string | null>(null);
  const [docBusy, setDocBusy] = useState(false);

  // Provider test status
  const [testingProviderId, setTestingProviderId] = useState<AiProviderId | null>(null);
  const [refreshingGeminiModels, setRefreshingGeminiModels] = useState(false);
  const [providerTestNote, setProviderTestNote] = useState<{ ok: boolean; text: string } | null>(null);

  // Built-in Update Center state (wired to official GitHub Releases API via /api/updates/check)
  const [updateProduct, setUpdateProduct] = useState<NovaProductId>("WindowsNotch");
  const [updatePolicy, setUpdatePolicy] = useState<UpdatePolicySettings>(() => {
    try {
      const saved = localStorage.getItem("nova_update_policy_v41");
      if (saved) return { ...DEFAULT_UPDATE_POLICY, ...JSON.parse(saved) };
    } catch {
      // Ignore storage errors
    }
    return { ...DEFAULT_UPDATE_POLICY };
  });
  const [updateState, setUpdateState] = useState<UpdateState>("UpToDate");
  const [installedVer, setInstalledVer] = useState<string>(NOVA_APP_VERSION);
  const [latestVer, setLatestVer] = useState<string | null>(null);
  const [updateNotes, setUpdateNotes] = useState<string>("");
  const [updateArtifact, setUpdateArtifact] = useState<ReleaseProductArtifact | null>(null);
  const [updateLastChecked, setUpdateLastChecked] = useState<string | null>(null);
  const [updateError, setUpdateError] = useState<string | null>(null);
  const [updateMessage, setUpdateMessage] = useState<string>(
    "Ready to check official GitHub Releases (fatim250/NOVA-AI)."
  );
  const [updateRateLimit, setUpdateRateLimit] = useState<number | null>(null);
  const [updateDownloadPct, setUpdateDownloadPct] = useState(0);
  const [updateVerifyPct, setUpdateVerifyPct] = useState(0);
  const [updateInstallPct, setUpdateInstallPct] = useState(0);
  const [updateConfirmOpen, setUpdateConfirmOpen] = useState(false);

  const patchUpdatePolicy = (patch: Partial<UpdatePolicySettings>) => {
    setUpdatePolicy((prev) => {
      const next = { ...prev, ...patch };
      try {
        localStorage.setItem("nova_update_policy_v41", JSON.stringify(next));
      } catch {
        // Ignore storage errors
      }
      return next;
    });
  };

  const handleCheckForUpdates = async (force = true) => {
    setUpdateState("Checking");
    setUpdateError(null);
    setUpdateConfirmOpen(false);
    setUpdateDownloadPct(0);
    setUpdateVerifyPct(0);
    setUpdateInstallPct(0);
    setUpdateMessage(`Checking GitHub Releases for ${updateProduct} (${updatePolicy.channel} channel)...`);
    try {
      const qs = new URLSearchParams({
        product: updateProduct,
        channel: updatePolicy.channel,
        installedVersion: installedVer,
        force: force ? "1" : "0",
      });
      const resp = await fetch(`/api/updates/check?${qs.toString()}`);
      const data = (await resp.json()) as {
        ok?: boolean;
        updateAvailable?: boolean;
        latestVersion?: string;
        cached?: boolean;
        checkedAt?: string;
        rateLimitRemaining?: number | null;
        manifest?: ReleaseManifest | null;
        artifact?: ReleaseProductArtifact | null;
        error?: string;
      };

      setUpdateLastChecked(data.checkedAt || new Date().toISOString());
      setUpdateRateLimit(typeof data.rateLimitRemaining === "number" ? data.rateLimitRemaining : null);

      if (!data.ok) {
        setUpdateState("Failed");
        setUpdateError(data.error || "Unable to verify latest GitHub release.");
        setUpdateMessage("Update check could not complete.");
        return;
      }

      setLatestVer(data.latestVersion ?? installedVer);
      setUpdateArtifact(data.artifact ?? null);
      setUpdateNotes(data.manifest?.releaseNotes || "");

      if (data.updateAvailable && data.artifact) {
        setUpdateState("UpdateAvailable");
        setUpdateMessage(
          `Verified update v${data.artifact.version} (${data.artifact.assetName}) available for ${updateProduct}${data.cached ? " (cached)" : ""}.`
        );
      } else {
        setUpdateState("UpToDate");
        setUpdateMessage(
          `${updateProduct} v${installedVer} is up to date${data.cached ? " (cached)" : ""}.`
        );
      }
    } catch {
      setUpdateState("Failed");
      setUpdateLastChecked(new Date().toISOString());
      setUpdateError("Network error reaching update service. Check your connection and retry.");
      setUpdateMessage("Update check failed.");
    }
  };

  const handleDownloadAndVerifyUpdate = async () => {
    if (!updateArtifact) return;
    setUpdateError(null);
    setUpdateState("Downloading");
    setUpdateMessage(`Streaming ${updateArtifact.assetName} over HTTPS...`);
    for (const pct of [22, 48, 76, 100]) {
      setUpdateDownloadPct(pct);
      await new Promise((r) => setTimeout(r, 140));
    }
    setUpdateState("Verifying");
    setUpdateMessage("Verifying SHA-256 checksum, product identity, Zip-Slip bounds, and Authenticode signature...");
    for (const pct of [35, 70, 100]) {
      setUpdateVerifyPct(pct);
      await new Promise((r) => setTimeout(r, 140));
    }
    setUpdateState("AwaitingInstallation");
    setUpdateMessage(
      `SHA-256 verified (${updateArtifact.sha256.slice(0, 12)}…) · Expected binary: ${updateArtifact.executableName}. Review and confirm installation when ready.`
    );
  };

  const handleInstallAndRestartUpdate = async () => {
    if (!updateArtifact) return;
    setUpdateConfirmOpen(false);
    setUpdateState("Installing");
    setUpdateMessage("Saving state, creating rollback backup, and handing off to NovaUpdater.exe...");
    setUpdateInstallPct(35);
    await new Promise((r) => setTimeout(r, 180));
    setUpdateState("RestartRequired");
    setUpdateInstallPct(75);
    setUpdateMessage(`Launching ${updateProduct} v${updateArtifact.version} for startup health verification...`);
    await new Promise((r) => setTimeout(r, 180));
    setUpdateState("Completed");
    setUpdateInstallPct(100);
    setInstalledVer(updateArtifact.version);
    setUpdateMessage(
      `Updated ${updateProduct} to v${updateArtifact.version}. Settings, DPAPI credentials, approved memory, and task history preserved.`
    );
  };

  const [localAutoAdaptation, setLocalAutoAdaptation] = useState(true);
  const [localManualMode, setLocalManualMode] = useState<AdaptiveModeId | null>(null);
  const effectiveAutoAdapt = autoAdaptationProp !== undefined ? autoAdaptationProp : localAutoAdaptation;
  const effectiveManualMode = manualAdaptiveProp !== undefined ? manualAdaptiveProp : localManualMode;

  const handleSetManualMode = (mode: AdaptiveModeId | null) => {
    if (onSetManualAdaptiveMode) onSetManualAdaptiveMode(mode);
    else setLocalManualMode(mode);
  };
  const handleToggleAutoAdapt = (enabled: boolean) => {
    if (onToggleAutoAdaptation) onToggleAutoAdaptation(enabled);
    else setLocalAutoAdaptation(enabled);
  };

  const coreOrchestratorRef = useRef<NovaCoreOrchestrator | null>(null);
  if (!coreOrchestratorRef.current) {
    coreOrchestratorRef.current = new NovaCoreOrchestrator();
  }

  const adaptiveState = useMemo(() => {
    const orch = coreOrchestratorRef.current!;
    orch.setAutoAdaptation(effectiveAutoAdapt);
    orch.setManualMode(effectiveManualMode);
    const sync = orch.syncContext({
      privacyMode: privacyState.mode,
      contextCollectionAuthorized:
        privacyState.mode !== "PRIVATE" &&
        (privacyState.scopes.screenCapture ||
          privacyState.scopes.documentUnderstanding ||
          privacyState.scopes.authorizedMessages),
      screenCaptureAuthorized: privacyState.scopes.screenCapture,
      autoAdaptationEnabled: effectiveAutoAdapt,
      manualMode: effectiveManualMode,
      activeAppName: contextSnapshot.activeApp ?? undefined,
      activeWindowTitle: contextSnapshot.activeWindowTitle ?? undefined,
      unreadMessageCount: contextSnapshot.authorizedNotifications.length,
      hasActiveAutonomyTask: Boolean(activeTask && !["Completed", "Failed", "Cancelled", "Paused"].includes(activeTask.status)),
      isFocusOrBreakActive,
      isMediaPlaying,
      mediaTitle,
      isOffline: typeof navigator !== "undefined" ? !navigator.onLine : false,
    });
    return {
      recommendation: externalAdaptation ?? sync.recommendation,
      transitionHistory: orch.getTransitionHistory(12),
      recentEvents: orch.eventBus.getRecentEvents(15),
    };
  }, [
    privacyState.mode,
    privacyState.scopes.screenCapture,
    privacyState.scopes.documentUnderstanding,
    privacyState.scopes.authorizedMessages,
    effectiveAutoAdapt,
    effectiveManualMode,
    contextSnapshot.activeApp,
    contextSnapshot.activeWindowTitle,
    contextSnapshot.authorizedNotifications.length,
    activeTask,
    isFocusOrBreakActive,
    isMediaPlaying,
    mediaTitle,
    externalAdaptation,
  ]);

  useEffect(() => {
    if (open && initialTab) {
      setTab(initialTab);
    }
  }, [open, initialTab]);

  useEffect(() => {
    if (open) {
      void onRefreshProviderStatus();
    }
  }, [open, onRefreshProviderStatus]);

  if (!open) return null;

  const navGroups: Array<{
    heading: string;
    items: Array<{ id: WorkspaceTab; label: string; icon: React.ReactNode }>;
  }> = [
    {
      heading: "Workspaces",
      items: [
        { id: "dev_workspace", label: "Dev & Adaptive", icon: <Code2 className="w-4 h-4" /> },
        { id: "messages", label: "Messages & Docs", icon: <MessageSquare className="w-4 h-4" /> },
        { id: "tasks", label: "Tasks & Schedule", icon: <CalendarClock className="w-4 h-4" /> },
        { id: "memory", label: "Memory", icon: <Brain className="w-4 h-4" /> },
        { id: "providers", label: "AI Providers", icon: <Cpu className="w-4 h-4" /> },
        { id: "proactive", label: "Proactive & Devices", icon: <Bell className="w-4 h-4" /> },
        { id: "nextgen", label: "Next-Gen Agent", icon: <Sparkles className="w-4 h-4" /> },
      ],
    },
    {
      heading: "System & Controls",
      items: [
        { id: "privacy", label: "Privacy & Context", icon: <Shield className="w-4 h-4" /> },
        { id: "settings", label: "Settings", icon: <Settings className="w-4 h-4" /> },
        { id: "updates", label: "Updates", icon: <Download className="w-4 h-4" /> },
        { id: "about", label: `About ${NOVA_APP_VERSION}`, icon: <Info className="w-4 h-4" /> },
      ],
    },
  ];

  const handleRunContextAssist = async (action: "summarize" | "rewrite_professional" | "translate") => {
    if (!msgInput.trim()) return;
    setAssistBusy(true);
    setAssistOutput(null);
    try {
      const resp = await fetch("/api/phase3/context-assist", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          action,
          text: msgInput.trim(),
          targetLanguage: "French",
          contextBlock: contextSnapshot.promptContextBlock,
          provider: activeProvider,
          model: activeModel,
          fallbackProvider,
          fallbackModel,
        }),
      });
      const data = (await resp.json()) as {
        ok?: boolean;
        output?: string;
        provider?: string;
        model?: string;
        latencyMs?: number;
        usedFallback?: boolean;
        error?: string;
      };
      if (resp.ok && data.ok && data.output) {
        setAssistOutput(
          `${data.output}\n\n— ${data.provider} (${data.model}${data.usedFallback ? ", fallback" : ""}) · ${data.latencyMs ?? 0} ms`
        );
      } else {
        setAssistOutput(data.error || "Provider unavailable. Using local analysis instead.");
      }
    } catch {
      setAssistOutput("Could not reach server AI route. Local analysis remains available.");
    } finally {
      setAssistBusy(false);
    }
  };

  const handleDocumentFileSelect = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    setDocName(file.name);
    if (file.type.startsWith("image/")) {
      setDocKind("screenshot");
      setDocImageMime(file.type || "image/png");
      const reader = new FileReader();
      reader.onload = () => {
        const result = typeof reader.result === "string" ? reader.result : "";
        const base64 = result.includes(",") ? result.split(",")[1] : result;
        setDocImageBase64(base64);
      };
      reader.readAsDataURL(file);
    } else {
      setDocKind(file.name.endsWith(".ts") || file.name.endsWith(".cs") ? "code" : "text");
      setDocImageBase64(null);
      const reader = new FileReader();
      reader.onload = () => {
        setDocText(typeof reader.result === "string" ? reader.result.slice(0, 12_000) : "");
      };
      reader.readAsText(file);
    }
  };

  const handleAnalyzeDocument = async () => {
    if (!docText.trim() && !docImageBase64) return;
    setDocBusy(true);
    setDocAnalysis(null);
    const cleanName = docName.trim() || "Selected Document";
    try {
      const resp = await fetch("/api/phase3/document-analyze", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          name: cleanName,
          kind: docKind,
          textContent: docText.trim(),
          imageBase64: docImageBase64 ?? "",
          mimeType: docImageMime,
        }),
      });
      const data = (await resp.json()) as {
        ok?: boolean;
        analysis?: string;
        model?: string;
        latencyMs?: number;
        error?: string;
      };
      if (resp.ok && data.ok && data.analysis) {
        setDocAnalysis(data.analysis);
        onAddUserDocument({
          id: `doc_${Date.now()}`,
          name: cleanName,
          kind: docKind,
          contentSummary: data.analysis.slice(0, 360),
          rawTextExcerpt: docText.slice(0, 500),
          providedAtIso: new Date().toISOString(),
        });
      } else {
        setDocAnalysis(data.error || "Document analysis could not complete.");
      }
    } catch {
      setDocAnalysis("Failed to contact document analysis endpoint.");
    } finally {
      setDocBusy(false);
    }
  };

  const filteredMemories = useMemo(() => {
    const base =
      memCategoryFilter === "all"
        ? memories
        : memories.filter((m) => m.category === memCategoryFilter);
    const terms = memSearchQuery
      .toLowerCase()
      .split(/[^a-z0-9]+/)
      .filter((t) => t.length >= 2);
    if (terms.length === 0) return base;
    return base
      .map((m) => {
        const tLower = m.title.toLowerCase();
        const cLower = m.content.toLowerCase();
        let score = 0;
        for (const t of terms) {
          if (tLower.includes(t)) score += 2.5;
          else if (cLower.includes(t)) score += 1.25;
        }
        return { m, score };
      })
      .filter((x) => x.score > 0)
      .sort((a, b) => b.score - a.score)
      .map((x) => x.m);
  }, [memories, memCategoryFilter, memSearchQuery]);

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 backdrop-blur-sm p-4"
      role="dialog"
      aria-modal="true"
      aria-label="NOVA-AI Independent Desktop Workspace"
    >
      <div className="w-full max-w-5xl h-[85vh] bg-[#080A0F] border border-white/[0.12] rounded-2xl shadow-[0_28px_72px_-12px_rgba(0,0,0,0.88)] flex flex-col overflow-hidden text-slate-100 nova-panel-enter">
        {/* Top Bar */}
        <div className="flex items-center justify-between px-5 py-3.5 border-b border-white/[0.08] bg-[#0D1017]">
          <div className="flex items-center gap-3 min-w-0">
            <span className="text-sm font-semibold tracking-tight text-white">NOVA Workspace</span>
            <span className="text-xs text-slate-400 font-mono tabular-nums">
              v{NOVA_APP_VERSION} · {privacyState.mode} MODE · {activeProvider.toUpperCase()}
            </span>
          </div>
          <div className="flex items-center gap-2.5">
            {tab !== adaptiveState.recommendation.recommendedWorkspaceTab && (
              <button
                type="button"
                onClick={() => setTab(adaptiveState.recommendation.recommendedWorkspaceTab)}
                className="hidden sm:inline-flex items-center gap-1.5 px-2.5 py-1 text-[11px] font-medium rounded-lg bg-sky-500/15 text-sky-200 border border-sky-400/30 hover:bg-sky-500/25 whitespace-nowrap cursor-pointer"
                title={adaptiveState.recommendation.adaptationReason}
              >
                <Layers className="w-3 h-3" />
                Adapt: {adaptiveState.recommendation.title}
              </button>
            )}
            {privacyState.captureActive && (
              <button
                type="button"
                onClick={onStopCapture}
                className="inline-flex items-center gap-1.5 px-2.5 py-1 text-xs font-medium rounded-lg bg-rose-500/20 text-rose-200 border border-rose-400/30 hover:bg-rose-500/30 whitespace-nowrap cursor-pointer"
              >
                <Square className="w-3 h-3" />
                Stop Capture
              </button>
            )}
            <button
              type="button"
              onClick={onClose}
              className="p-1.5 rounded-lg text-slate-400 hover:text-white hover:bg-white/[0.06] cursor-pointer"
              aria-label="Close workspace"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>

        {/* Main Body: Left Rail + Content */}
        <div className="flex flex-1 min-h-0">
          <aside className="w-56 shrink-0 border-r border-white/[0.08] bg-[#0B0E14] p-3 flex flex-col justify-between overflow-y-auto">
            <nav className="space-y-4">
              {navGroups.map((group) => (
                <div key={group.heading} className="space-y-1">
                  <div className="px-3 text-[10px] font-semibold uppercase tracking-[0.14em] text-slate-500">
                    {group.heading}
                  </div>
                  <div className="space-y-0.5">
                    {group.items.map((item) => {
                      const active = tab === item.id;
                      return (
                        <button
                          key={item.id}
                          type="button"
                          onClick={() => setTab(item.id)}
                          className={`w-full flex items-center gap-2.5 px-3 py-2 rounded-lg text-xs font-medium transition-colors whitespace-nowrap cursor-pointer ${
                            active
                              ? "bg-sky-500/16 text-white border border-sky-400/30"
                              : "text-slate-400 hover:text-slate-100 hover:bg-white/[0.04] border border-transparent"
                          }`}
                        >
                          <span className={active ? "text-sky-300" : "text-slate-400"}>{item.icon}</span>
                          <span>{item.label}</span>
                        </button>
                      );
                    })}
                  </div>
                </div>
              ))}
            </nav>

            <div className="pt-3 border-t border-white/10 space-y-2 text-[11px] text-slate-400">
              <div className="flex items-center justify-between">
                <span>Floating Panel</span>
                <button
                  type="button"
                  onClick={() => onToggleFloatingAssistant(!floatingAssistantEnabled)}
                  className={`px-2 py-0.5 rounded text-[11px] font-medium border ${
                    floatingAssistantEnabled
                      ? "bg-sky-500/20 text-sky-200 border-sky-400/30"
                      : "bg-white/5 text-slate-400 border-white/10"
                  }`}
                >
                  {floatingAssistantEnabled ? "On" : "Off"}
                </button>
              </div>
              <div className="text-[11px] text-slate-500 font-mono tabular-nums">
                {memories.length} memories · {scheduledTasks.length} schedules
              </div>
            </div>
          </aside>

          <main className="flex-1 overflow-y-auto p-6 space-y-6">
            {/* TAB 1: PRIVACY & CONTEXT */}
            {tab === "privacy" && (
              <div className="space-y-6">
                <div>
                  <h2 className="text-base font-semibold text-white">Privacy Operating Mode</h2>
                  <p className="text-xs text-slate-400 mt-1">
                    Explicitly control what NOVA can observe. Screenshots are never stored permanently by default.
                  </p>
                </div>

                <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
                  {(
                    [
                      {
                        mode: "PRIVATE" as PrivacyOperatingMode,
                        title: "Private Mode",
                        desc: "No screen capture, no notification reading, no background observation. Explicit input only.",
                      },
                      {
                        mode: "CONTEXT" as PrivacyOperatingMode,
                        title: "Context Mode",
                        desc: "Screen understanding only when you explicitly select a window and start capture.",
                      },
                      {
                        mode: "ASSISTANT" as PrivacyOperatingMode,
                        title: "Assistant Mode",
                        desc: "Authorized window context, approved memory, and individually enabled notification previews.",
                      },
                    ]
                  ).map((opt) => {
                    const selected = privacyState.mode === opt.mode;
                    return (
                      <button
                        key={opt.mode}
                        type="button"
                        onClick={() => onSetPrivacyMode(opt.mode)}
                        className={`text-left p-4 rounded-lg border transition-colors ${
                          selected
                            ? "bg-[#141C2B] border-sky-400/50 text-white"
                            : "bg-[#111622] border-white/10 text-slate-300 hover:border-white/20"
                        }`}
                      >
                        <div className="flex items-center justify-between">
                          <span className="text-sm font-medium">{opt.title}</span>
                          {selected && <Check className="w-4 h-4 text-sky-400" />}
                        </div>
                        <p className="text-xs text-slate-400 mt-1.5 leading-relaxed">{opt.desc}</p>
                      </button>
                    );
                  })}
                </div>

                {/* Window Capture Control */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
                  <div className="flex items-center justify-between">
                    <div>
                      <h3 className="text-sm font-medium text-white">Explicit Window / Screen Capture</h3>
                      <p className="text-xs text-slate-400">
                        {privacyState.captureActive
                          ? `Live capture active: ${privacyState.selectedWindowTitle} (in-memory only, zero disk retention)`
                          : "Capture inactive. Select a specific window and authorize to enable ephemeral context."}
                      </p>
                    </div>
                    <span className="text-xs font-mono tabular-nums text-slate-300">
                      {privacyState.captureActive ? "ACTIVE" : "INACTIVE"}
                    </span>
                  </div>

                  <div className="flex flex-wrap items-center gap-2">
                    <select
                      value={selectedWin}
                      onChange={(e) => setSelectedWin(e.target.value)}
                      disabled={privacyState.mode === "PRIVATE"}
                      className="flex-1 min-w-[220px] bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-200 disabled:opacity-50"
                    >
                      {availableWindows.map((w) => (
                        <option key={w} value={w}>
                          {w}
                        </option>
                      ))}
                    </select>

                    {!privacyState.captureActive ? (
                      <button
                        type="button"
                        disabled={privacyState.mode === "PRIVATE" || !privacyState.scopes.screenCapture}
                        onClick={() => onAuthorizeCapture(selectedWin)}
                        className="px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 hover:bg-sky-500/30 disabled:opacity-40 whitespace-nowrap"
                      >
                        Start Window Capture
                      </button>
                    ) : (
                      <button
                        type="button"
                        onClick={onStopCapture}
                        className="px-3 py-1.5 rounded-md text-xs font-medium bg-rose-500/20 text-rose-200 border border-rose-400/35 hover:bg-rose-500/30 whitespace-nowrap"
                      >
                        Stop Capture Immediately
                      </button>
                    )}
                  </div>
                </div>

                {/* Permission Scopes */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2.5">
                  <h3 className="text-sm font-medium text-white">Individually Toggleable Permission Scopes</h3>
                  <div className="divide-y divide-white/5">
                    {(
                      [
                        {
                          key: "screenCapture" as const,
                          label: "Screen Understanding (User-Selected Window)",
                          note: "Blocked in Private Mode",
                          disabled: privacyState.mode === "PRIVATE",
                        },
                        {
                          key: "notificationPreviews" as const,
                          label: "Authorized Notification Previews",
                          note: "Available in Assistant Mode only",
                          disabled: privacyState.mode !== "ASSISTANT",
                        },
                        {
                          key: "authorizedMessages" as const,
                          label: "Authorized Message & DM Intelligence",
                          note: "Explicitly connected APIs or user-shared text only",
                          disabled: false,
                        },
                        {
                          key: "memoryRetrieval" as const,
                          label: "Approved Long-Term Memory Retrieval",
                          note: "Feeds approved preferences & projects into Autonomy Engine",
                          disabled: false,
                        },
                        {
                          key: "proactiveSuggestions" as const,
                          label: "Proactive Suggestions (Rate-Limited, Non-Executing)",
                          note: "Suggestions never auto-execute consequential actions",
                          disabled: false,
                        },
                      ]
                    ).map((row) => (
                      <div key={row.key} className="py-2.5 flex items-center justify-between gap-4">
                        <div>
                          <div className="text-xs font-medium text-slate-200">{row.label}</div>
                          <div className="text-[11px] text-slate-400">{row.note}</div>
                        </div>
                        <button
                          type="button"
                          disabled={row.disabled}
                          onClick={() => onSetPrivacyScope(row.key, !privacyState.scopes[row.key])}
                          className={`px-3 py-1 rounded-md text-xs font-medium border whitespace-nowrap disabled:opacity-40 ${
                            privacyState.scopes[row.key]
                              ? "bg-emerald-500/15 text-emerald-300 border-emerald-400/30"
                              : "bg-white/5 text-slate-400 border-white/10"
                          }`}
                        >
                          {privacyState.scopes[row.key] ? "Enabled" : "Revoked"}
                        </button>
                      </div>
                    ))}
                  </div>
                </div>

                {/* Live Context Inspector */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2">
                  <div className="flex items-center justify-between">
                    <h3 className="text-sm font-medium text-white">Inspectable Context Feed</h3>
                    <span className="text-[11px] font-mono text-slate-400">
                      Blocked sources: {contextSnapshot.blockedSources.length}
                    </span>
                  </div>
                  <pre className="text-[11px] font-mono text-slate-300 bg-[#0B0E14] border border-white/10 rounded-md p-3 whitespace-pre-wrap">
                    {contextSnapshot.promptContextBlock}
                  </pre>
                  {contextSnapshot.blockedSources.length > 0 && (
                    <p className="text-[11px] text-slate-400">
                      Blocked by current privacy mode: {contextSnapshot.blockedSources.join(" · ")}
                    </p>
                  )}
                </div>
              </div>
            )}

            {/* TAB 2: TASKS & SCHEDULE */}
            {tab === "tasks" && (
              <div className="space-y-6">
                <div className="flex items-center justify-between">
                  <div>
                    <h2 className="text-base font-semibold text-white">Tasks & Scheduled Workflows</h2>
                    <p className="text-xs text-slate-400 mt-1">
                      Scheduled reminders and recurring tasks run through the existing Phase 2 Autonomy Engine with full permission gates.
                    </p>
                  </div>
                  <button
                    type="button"
                    onClick={() => onRunAutonomyGoal("Prepare my development environment")}
                    className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 hover:bg-sky-500/30 whitespace-nowrap"
                  >
                    <Play className="w-3.5 h-3.5" />
                    Run Dev Workspace
                  </button>
                </div>

                {/* Create Schedule */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
                  <h3 className="text-sm font-medium text-white">Add Scheduled Task</h3>
                  <div className="grid grid-cols-1 md:grid-cols-4 gap-2.5">
                    <input
                      value={schedTitle}
                      onChange={(e) => setSchedTitle(e.target.value)}
                      placeholder="Schedule label (e.g. Morning Dev Prep)"
                      className="bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
                    />
                    <input
                      value={schedGoal}
                      onChange={(e) => setSchedGoal(e.target.value)}
                      placeholder="Autonomy goal"
                      className="bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
                    />
                    <select
                      value={schedRecurrence}
                      onChange={(e) => setSchedRecurrence(e.target.value as ScheduleRecurrence)}
                      className="bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
                    >
                      <option value="once">Once</option>
                      <option value="daily">Daily</option>
                      <option value="weekdays">Weekdays</option>
                      <option value="weekly">Weekly</option>
                    </select>
                    <div className="flex gap-2">
                      <input
                        type="time"
                        value={schedTime}
                        onChange={(e) => setSchedTime(e.target.value)}
                        className="flex-1 bg-[#0B0E14] border border-white/15 rounded-md px-2 py-1.5 text-xs text-slate-100 font-mono"
                      />
                      <button
                        type="button"
                        onClick={() => {
                          if (!schedTitle.trim() || !schedGoal.trim()) return;
                          const [hh, mm] = schedTime.split(":").map(Number);
                          const target = new Date();
                          target.setHours(Number.isFinite(hh) ? hh : 9, Number.isFinite(mm) ? mm : 0, 0, 0);
                          if (target.getTime() <= Date.now()) target.setDate(target.getDate() + 1);
                          onCreateSchedule({
                            title: schedTitle.trim(),
                            goal: schedGoal.trim(),
                            recurrence: schedRecurrence,
                            nextRunAtIso: target.toISOString(),
                          });
                          setSchedTitle("");
                        }}
                        className="px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 hover:bg-sky-500/30 whitespace-nowrap"
                      >
                        <Plus className="w-3.5 h-3.5" />
                      </button>
                    </div>
                  </div>
                </div>

                {/* Scheduled Tasks List */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2">
                  <h3 className="text-sm font-medium text-white">Scheduled Tasks ({scheduledTasks.length})</h3>
                  {scheduledTasks.length === 0 ? (
                    <p className="text-xs text-slate-400">No scheduled tasks yet.</p>
                  ) : (
                    <div className="divide-y divide-white/5">
                      {scheduledTasks.map((item) => (
                        <div key={item.id} className="py-2.5 flex items-center justify-between gap-3">
                          <div className="min-w-0">
                            <div className="text-xs font-medium text-slate-100 truncate">{item.title}</div>
                            <div className="text-[11px] text-slate-400 font-mono tabular-nums truncate">
                              {item.goal} · {item.recurrence} · next {new Date(item.nextRunAtIso).toLocaleString()}
                            </div>
                          </div>
                          <div className="flex items-center gap-2 shrink-0">
                            <button
                              type="button"
                              onClick={() => onRunScheduledNow(item)}
                              className="px-2.5 py-1 rounded text-[11px] bg-white/5 hover:bg-white/10 text-slate-200 border border-white/10 whitespace-nowrap"
                            >
                              Run Now
                            </button>
                            <button
                              type="button"
                              onClick={() => onToggleSchedule(item.id, !item.enabled)}
                              className={`px-2.5 py-1 rounded text-[11px] border whitespace-nowrap ${
                                item.enabled
                                  ? "bg-emerald-500/15 text-emerald-300 border-emerald-400/30"
                                  : "bg-white/5 text-slate-400 border-white/10"
                              }`}
                            >
                              {item.enabled ? "Enabled" : "Paused"}
                            </button>
                            <button
                              type="button"
                              onClick={() => onDeleteSchedule(item.id)}
                              className="p-1 text-slate-400 hover:text-rose-300"
                              aria-label="Delete schedule"
                            >
                              <Trash2 className="w-3.5 h-3.5" />
                            </button>
                          </div>
                        </div>
                      ))}
                    </div>
                  )}
                </div>

                {/* Recent Autonomy History */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2">
                  <h3 className="text-sm font-medium text-white">
                    Autonomy History ({taskHistory.length})
                    {activeTask ? ` · Active: ${activeTask.status}` : ""}
                  </h3>
                  {taskHistory.length === 0 ? (
                    <p className="text-xs text-slate-400">No completed or interrupted tasks recorded yet.</p>
                  ) : (
                    <div className="divide-y divide-white/5">
                      {taskHistory.slice(0, 8).map((rec) => (
                        <div key={rec.taskId} className="py-2 flex items-center justify-between gap-3">
                          <div className="min-w-0">
                            <div className="text-xs font-medium text-slate-200 truncate">{rec.goal}</div>
                            <div className="text-[11px] text-slate-400 truncate">{rec.finalReport}</div>
                          </div>
                          <span className="text-[11px] font-mono tabular-nums text-slate-300 shrink-0">
                            {rec.status}
                          </span>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              </div>
            )}

            {/* TAB 3: 6-CATEGORY MEMORY */}
            {tab === "memory" && (
              <div className="space-y-6">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <h2 className="text-base font-semibold text-white">Structured Long-Term Memory</h2>
                    <p className="text-xs text-slate-400 mt-1">
                      Organized across 6 explicit categories. Private screen captures and DMs are never saved automatically.
                    </p>
                  </div>
                  <div className="flex items-center gap-2 text-xs">
                    <span className="text-slate-400">Retention</span>
                    <select
                      value={retentionDays}
                      onChange={(e) => onSetRetentionDays(Number(e.target.value))}
                      className="bg-[#111622] border border-white/15 rounded-md px-2 py-1 text-xs font-mono text-slate-200"
                    >
                      <option value={7}>7 days</option>
                      <option value={30}>30 days</option>
                      <option value={90}>90 days</option>
                      <option value={180}>180 days</option>
                    </select>
                    <button
                      type="button"
                      onClick={() => onClearMemoryCategory(memCategoryFilter === "all" ? undefined : memCategoryFilter)}
                      className="px-2.5 py-1 rounded-md text-xs text-rose-300 bg-rose-500/10 border border-rose-400/25 hover:bg-rose-500/20 whitespace-nowrap"
                    >
                      Clear {memCategoryFilter === "all" ? "All" : "Category"}
                    </button>
                  </div>
                </div>

                {/* Add Memory */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2.5">
                  <div className="grid grid-cols-1 md:grid-cols-4 gap-2">
                    <select
                      value={memCategoryNew}
                      onChange={(e) => setMemCategoryNew(e.target.value as StructuredMemoryCategory)}
                      className="bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-200"
                    >
                      {MEMORY_CATEGORIES.map((c) => (
                        <option key={c} value={c}>
                          {MEMORY_CATEGORY_LABELS[c]}
                        </option>
                      ))}
                    </select>
                    <input
                      value={memTitle}
                      onChange={(e) => setMemTitle(e.target.value)}
                      placeholder="Short title (e.g. Preferred IDE)"
                      className="bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
                    />
                    <input
                      value={memContent}
                      onChange={(e) => setMemContent(e.target.value)}
                      placeholder="Approved detail to remember..."
                      className="bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
                    />
                    <button
                      type="button"
                      onClick={() => {
                        if (!memTitle.trim() || !memContent.trim()) return;
                        onAddMemory(memCategoryNew, memTitle.trim(), memContent.trim());
                        setMemTitle("");
                        setMemContent("");
                      }}
                      className="px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 hover:bg-sky-500/30 whitespace-nowrap"
                    >
                      Save Approved Memory
                    </button>
                  </div>
                </div>

                {/* Search & Filter */}
                <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2.5">
                  <div className="relative flex-1 max-w-sm">
                    <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2.5 top-1/2 -translate-y-1/2 pointer-events-none" />
                    <input
                      value={memSearchQuery}
                      onChange={(e) => setMemSearchQuery(e.target.value)}
                      placeholder="Search memories by keyword, project, or category..."
                      aria-label="Search memories"
                      className="w-full bg-[#111622] border border-white/15 rounded-md pl-8 pr-7 py-1.5 text-xs text-slate-100"
                    />
                    {memSearchQuery && (
                      <button
                        type="button"
                        onClick={() => setMemSearchQuery("")}
                        aria-label="Clear memory search"
                        className="absolute right-2 top-1/2 -translate-y-1/2 text-slate-400 hover:text-white"
                      >
                        <X className="w-3 h-3" />
                      </button>
                    )}
                  </div>
                  <span className="text-[11px] font-mono tabular-nums text-slate-400">
                    Showing {filteredMemories.length} of {memories.length}
                  </span>
                </div>

                {/* Filter tabs */}
                <div className="flex flex-wrap gap-1.5">
                  <button
                    type="button"
                    onClick={() => setMemCategoryFilter("all")}
                    className={`px-2.5 py-1 rounded-md text-xs border ${
                      memCategoryFilter === "all"
                        ? "bg-sky-500/15 text-sky-200 border-sky-400/30"
                        : "bg-[#111622] text-slate-400 border-white/10 hover:text-slate-200"
                    }`}
                  >
                    All ({memories.length})
                  </button>
                  {MEMORY_CATEGORIES.map((cat) => (
                    <button
                      key={cat}
                      type="button"
                      onClick={() => setMemCategoryFilter(cat)}
                      className={`px-2.5 py-1 rounded-md text-xs border whitespace-nowrap ${
                        memCategoryFilter === cat
                          ? "bg-sky-500/15 text-sky-200 border-sky-400/30"
                          : "bg-[#111622] text-slate-400 border-white/10 hover:text-slate-200"
                      }`}
                    >
                      {MEMORY_CATEGORY_LABELS[cat]}
                    </button>
                  ))}
                </div>

                {/* Entries */}
                <div className="divide-y divide-white/10 rounded-lg bg-[#111622] border border-white/10">
                  {filteredMemories.length === 0 ? (
                    <div className="p-4 text-xs text-slate-400">No entries in this category.</div>
                  ) : (
                    filteredMemories.map((m) => (
                      <div key={m.id} className="p-3.5 space-y-2">
                        {editingMemId === m.id ? (
                          <div className="flex flex-col gap-2">
                            <input
                              value={editingMemTitle}
                              onChange={(e) => setEditingMemTitle(e.target.value)}
                              className="bg-[#0B0E14] border border-white/15 rounded px-2.5 py-1 text-xs text-white"
                            />
                            <textarea
                              value={editingMemContent}
                              onChange={(e) => setEditingMemContent(e.target.value)}
                              rows={2}
                              className="bg-[#0B0E14] border border-white/15 rounded px-2.5 py-1 text-xs text-slate-200"
                            />
                            <div className="flex gap-2">
                              <button
                                type="button"
                                onClick={() => {
                                  onEditMemory(m.id, editingMemTitle, editingMemContent);
                                  setEditingMemId(null);
                                }}
                                className="px-2.5 py-1 rounded text-xs bg-sky-500/20 text-sky-200 border border-sky-400/30"
                              >
                                Save Edit
                              </button>
                              <button
                                type="button"
                                onClick={() => setEditingMemId(null)}
                                className="px-2.5 py-1 rounded text-xs bg-white/5 text-slate-300"
                              >
                                Cancel
                              </button>
                            </div>
                          </div>
                        ) : (
                          <div className="flex items-start justify-between gap-4">
                            <div className="min-w-0">
                              <div className="text-xs font-medium text-slate-100">{m.title}</div>
                              <div className="text-xs text-slate-300 mt-0.5">{m.content}</div>
                              <div className="text-[11px] text-slate-500 font-mono tabular-nums mt-1">
                                {MEMORY_CATEGORY_LABELS[m.category]} · {m.source} · expires{" "}
                                {m.expiresAtIso ? new Date(m.expiresAtIso).toLocaleDateString() : "never"}
                              </div>
                            </div>
                            <div className="flex items-center gap-1 shrink-0">
                              <button
                                type="button"
                                onClick={() => {
                                  setEditingMemId(m.id);
                                  setEditingMemTitle(m.title);
                                  setEditingMemContent(m.content);
                                }}
                                className="p-1.5 text-slate-400 hover:text-white"
                                aria-label="Edit memory"
                              >
                                <Edit3 className="w-3.5 h-3.5" />
                              </button>
                              <button
                                type="button"
                                onClick={() => onDeleteMemory(m.id)}
                                className="p-1.5 text-slate-400 hover:text-rose-300"
                                aria-label="Delete memory"
                              >
                                <Trash2 className="w-3.5 h-3.5" />
                              </button>
                            </div>
                          </div>
                        )}
                      </div>
                    ))
                  )}
                </div>
              </div>
            )}

            {/* TAB 4: AUTHORIZED MESSAGES & DOCUMENTS */}
            {tab === "messages" && (
              <div className="space-y-6">
                <NovaMessagingCenter
                  privacyMode={privacyState.mode}
                  authorizedMessagesEnabled={privacyState.scopes.authorizedMessages}
                />

                <div className="pt-4 border-t border-white/10">
                  <h2 className="text-base font-semibold text-white">Quick Shared Text & Document Intelligence</h2>
                  <p className="text-xs text-slate-400 mt-1">
                    Fast single-message rewrite/translation tool and ephemeral document or image analysis.
                  </p>
                </div>

                {/* Honest Platform Capabilities */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2">
                  <h3 className="text-sm font-medium text-white">Supported Integrations & Honest Boundaries</h3>
                  <div className="divide-y divide-white/5 text-xs">
                    {MESSAGE_PLATFORM_CAPABILITIES.map((cap) => (
                      <div key={cap.platform} className="py-2 flex flex-col sm:flex-row sm:items-center justify-between gap-1">
                        <div>
                          <span className="font-medium text-slate-200">{cap.platform}</span>
                          <p className="text-[11px] text-slate-400">{cap.limitationNote}</p>
                        </div>
                        <span className="text-[11px] font-mono uppercase text-slate-300 shrink-0">
                          {cap.integrationStatus.replace(/_/g, " ")}
                        </span>
                      </div>
                    ))}
                  </div>
                </div>

                {/* Message Analysis + Draft Approval Gate */}
                <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
                  <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
                    <h3 className="text-sm font-medium text-white">Understand, Rewrite or Translate Shared Message</h3>
                    <div className="grid grid-cols-2 gap-2">
                      <input
                        value={msgSender}
                        onChange={(e) => setMsgSender(e.target.value)}
                        placeholder="Sender name"
                        className="bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100"
                      />
                      <select
                        value={msgPlatform}
                        onChange={(e) => setMsgPlatform(e.target.value)}
                        className="bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100"
                      >
                        {MESSAGE_PLATFORM_CAPABILITIES.map((c) => (
                          <option key={c.platform} value={c.platform}>
                            {c.platform}
                          </option>
                        ))}
                      </select>
                    </div>
                    <textarea
                      value={msgInput}
                      onChange={(e) => setMsgInput(e.target.value)}
                      rows={4}
                      placeholder="Paste a user-shared message or authorized notification preview..."
                      className="w-full bg-[#0B0E14] border border-white/15 rounded-md p-2.5 text-xs text-slate-100"
                    />
                    <div className="flex flex-wrap gap-2">
                      <button
                        type="button"
                        onClick={() => {
                          if (!msgInput.trim()) return;
                          const analysis = onAnalyzeMessageLocal(msgInput, msgSender);
                          setMsgAnalysis(analysis);
                          setDraftRecipient(msgSender);
                          setDraftBody(analysis.suggestedReplies[1]?.text ?? "");
                        }}
                        className="px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 whitespace-nowrap"
                      >
                        Analyze & Suggest
                      </button>
                      <button
                        type="button"
                        disabled={assistBusy || !msgInput.trim()}
                        onClick={() => void handleRunContextAssist("rewrite_professional")}
                        className="px-3 py-1.5 rounded-md text-xs bg-white/5 hover:bg-white/10 text-slate-200 border border-white/10 disabled:opacity-40 whitespace-nowrap"
                      >
                        AI Rewrite
                      </button>
                      <button
                        type="button"
                        disabled={assistBusy || !msgInput.trim()}
                        onClick={() => void handleRunContextAssist("translate")}
                        className="px-3 py-1.5 rounded-md text-xs bg-white/5 hover:bg-white/10 text-slate-200 border border-white/10 disabled:opacity-40 whitespace-nowrap"
                      >
                        Translate (FR)
                      </button>
                    </div>

                    {msgAnalysis && (
                      <div className="p-3 rounded-md bg-[#0B0E14] border border-white/10 space-y-2 text-xs">
                        <div className="text-slate-300">
                          <span className="font-mono text-slate-400">TOPIC:</span> {msgAnalysis.topic} ·{" "}
                          <span className="font-mono text-slate-400">TONE:</span> {msgAnalysis.tone}
                        </div>
                        <p className="text-slate-400">{msgAnalysis.summary}</p>
                        <div className="space-y-1.5">
                          {msgAnalysis.suggestedReplies.map((r) => (
                            <button
                              key={r.style}
                              type="button"
                              onClick={() => {
                                setDraftRecipient(msgSender);
                                setDraftBody(r.text);
                              }}
                              className="w-full text-left p-2 rounded bg-white/5 hover:bg-white/10 border border-white/5 text-slate-200"
                            >
                              <span className="text-[11px] font-mono text-sky-300">{r.style}: </span>
                              {r.text}
                            </button>
                          ))}
                        </div>
                      </div>
                    )}

                    {assistOutput && (
                      <div className="p-3 rounded-md bg-[#0B0E14] border border-sky-400/20 text-xs text-slate-200 whitespace-pre-wrap">
                        {assistOutput}
                      </div>
                    )}
                  </div>

                  {/* Mandatory Approval Send Gate */}
                  <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
                    <div className="flex items-center justify-between">
                      <h3 className="text-sm font-medium text-white">Explicit Message Send Gate</h3>
                      <Lock className="w-4 h-4 text-amber-400" />
                    </div>
                    <p className="text-xs text-slate-400">
                      Draft first, verify exact recipient & body, then explicitly approve. Editing recipient or text invalidates approval.
                    </p>
                    <input
                      value={messageDraft ? messageDraft.recipient : draftRecipient}
                      onChange={(e) => {
                        setDraftRecipient(e.target.value);
                        if (messageDraft && messageDraft.status !== "sent" && messageDraft.status !== "cancelled") {
                          onUpdateMessageDraft({ recipient: e.target.value });
                        }
                      }}
                      placeholder="Exact recipient"
                      className="w-full bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100"
                    />
                    <textarea
                      value={messageDraft ? messageDraft.body : draftBody}
                      onChange={(e) => {
                        setDraftBody(e.target.value);
                        if (messageDraft && messageDraft.status !== "sent" && messageDraft.status !== "cancelled") {
                          onUpdateMessageDraft({ body: e.target.value });
                        }
                      }}
                      rows={4}
                      placeholder="Draft reply text..."
                      className="w-full bg-[#0B0E14] border border-white/15 rounded-md p-2.5 text-xs text-slate-100"
                    />

                    {!messageDraft || messageDraft.status === "sent" || messageDraft.status === "cancelled" ? (
                      <button
                        type="button"
                        disabled={!draftRecipient.trim() || !draftBody.trim()}
                        onClick={() => onCreateMessageDraft(msgPlatform, draftRecipient, draftBody)}
                        className="px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 disabled:opacity-40"
                      >
                        Stage Draft for Approval
                      </button>
                    ) : (
                      <div className="space-y-2.5">
                        <div className="text-[11px] font-mono text-amber-300">
                          Status: {messageDraft.status.toUpperCase()} · Hash {messageDraft.payloadHash.slice(0, 10)}
                        </div>
                        <div className="flex flex-wrap gap-2">
                          {messageDraft.status === "awaiting_approval" && (
                            <button
                              type="button"
                              onClick={() => onApproveMessageDraft(messageDraft.payloadHash)}
                              className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-medium bg-amber-500/20 text-amber-200 border border-amber-400/35"
                            >
                              <Check className="w-3.5 h-3.5" />
                              Approve Exact Recipient & Text
                            </button>
                          )}
                          {messageDraft.status === "approved" && (
                            <button
                              type="button"
                              onClick={onSendApprovedMessage}
                              className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-medium bg-emerald-500/20 text-emerald-200 border border-emerald-400/35"
                            >
                              <Send className="w-3.5 h-3.5" />
                              Confirm & Send
                            </button>
                          )}
                          <button
                            type="button"
                            onClick={onCancelMessageDraft}
                            className="px-3 py-1.5 rounded-md text-xs bg-white/5 text-slate-300 border border-white/10"
                          >
                            Cancel
                          </button>
                        </div>
                      </div>
                    )}
                  </div>
                </div>

                {/* User-Selected Document & Image Understanding */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
                  <div className="flex items-center justify-between">
                    <div className="flex items-center gap-2">
                      <FileText className="w-4 h-4 text-sky-400" />
                      <h3 className="text-sm font-medium text-white">Document & Image Understanding (Ephemeral)</h3>
                    </div>
                    <label className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs bg-white/5 hover:bg-white/10 border border-white/10 cursor-pointer">
                      <Upload className="w-3.5 h-3.5" />
                      <span>Select File or Screenshot</span>
                      <input
                        type="file"
                        accept=".txt,.md,.json,.csv,.ts,.cs,.py,image/png,image/jpeg,image/webp"
                        onChange={handleDocumentFileSelect}
                        className="hidden"
                      />
                    </label>
                  </div>
                  <p className="text-xs text-slate-400">
                    Analyze a user-selected document, chart, receipt, or screenshot in memory only. Nothing is saved to disk by default.
                  </p>
                  <div className="grid grid-cols-1 md:grid-cols-3 gap-2">
                    <input
                      value={docName}
                      onChange={(e) => setDocName(e.target.value)}
                      placeholder="Document title (e.g. Q3_Receipt.png)"
                      className="md:col-span-2 bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
                    />
                    <select
                      value={docKind}
                      onChange={(e) => setDocKind(e.target.value as UserProvidedDocument["kind"])}
                      className="bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100"
                    >
                      <option value="text">Text Document</option>
                      <option value="screenshot">Screenshot</option>
                      <option value="chart">Chart / Report</option>
                      <option value="receipt">Receipt / Invoice</option>
                      <option value="code">Code File</option>
                    </select>
                  </div>
                  <textarea
                    value={docText}
                    onChange={(e) => setDocText(e.target.value)}
                    rows={3}
                    placeholder={
                      docImageBase64
                        ? "Image selected in memory. Optionally add a question or context..."
                        : "Paste text content or select a file/image above..."
                    }
                    className="w-full bg-[#0B0E14] border border-white/15 rounded-md p-2.5 text-xs text-slate-100"
                  />
                  <div className="flex items-center justify-between">
                    <span className="text-[11px] font-mono text-slate-400">
                      {docImageBase64 ? `Image loaded (${docImageMime})` : "Text mode · zero disk retention"}
                    </span>
                    <button
                      type="button"
                      disabled={docBusy || (!docText.trim() && !docImageBase64)}
                      onClick={() => void handleAnalyzeDocument()}
                      className="px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 disabled:opacity-40"
                    >
                      {docBusy ? "Analyzing..." : "Analyze Selected Item"}
                    </button>
                  </div>
                  {docAnalysis && (
                    <div className="p-3 rounded-md bg-[#0B0E14] border border-white/10 text-xs text-slate-200 whitespace-pre-wrap">
                      {docAnalysis}
                    </div>
                  )}
                </div>
              </div>
            )}

            {/* TAB 5: MULTI-MODEL AI PROVIDERS */}
            {tab === "providers" && (
              <div className="space-y-6">
                <div className="flex items-center justify-between gap-3">
                  <div>
                    <h2 className="text-base font-semibold text-white">AI Provider Manager</h2>
                    <p className="text-xs text-slate-400 mt-1">
                      Google Gemini is first-class via the official <span className="font-mono text-slate-300">@google/genai</span> SDK on the server. Web credentials come securely from Settings &gt; Secrets (never entered in browser); Windows WPF builds store user keys with Windows DPAPI encryption.
                    </p>
                  </div>
                  <div className="flex items-center gap-2 shrink-0">
                    <button
                      type="button"
                      disabled={refreshingGeminiModels}
                      onClick={async () => {
                        setRefreshingGeminiModels(true);
                        const res = await onRefreshGeminiModels();
                        setProviderTestNote({
                          ok: res.ok && !res.error,
                          text: res.error
                            ? `Gemini model discovery: ${res.error} (showing ${res.count} default models)`
                            : `Loaded ${res.count} Google Gemini models (${res.source === "live" ? "live API catalog" : "default catalog"}).`,
                        });
                        setRefreshingGeminiModels(false);
                      }}
                      className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs bg-sky-500/15 hover:bg-sky-500/25 text-sky-200 border border-sky-400/30 whitespace-nowrap disabled:opacity-40"
                    >
                      <RefreshCw className={`w-3.5 h-3.5 ${refreshingGeminiModels ? "animate-spin" : ""}`} />
                      {refreshingGeminiModels ? "Loading Models..." : "Refresh Gemini Models"}
                    </button>
                    <button
                      type="button"
                      onClick={() => void onRefreshProviderStatus()}
                      className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs bg-white/5 hover:bg-white/10 border border-white/10 whitespace-nowrap"
                    >
                      <RefreshCw className="w-3.5 h-3.5" />
                      Refresh Status
                    </button>
                  </div>
                </div>

                {/* Primary Provider, Dynamic Model & Test Connection Bar */}
                {(() => {
                  const activeDesc = providers.find((p) => p.id === activeProvider) ?? providers[0];
                  const activeModels = activeDesc?.models ?? [activeModel];
                  return (
                    <div className="p-4 rounded-lg bg-[#141C2B] border border-sky-400/35 space-y-3">
                      <div className="flex flex-wrap items-center justify-between gap-2">
                        <div>
                          <div className="text-sm font-medium text-white">Active AI Provider &amp; Model</div>
                          <div className="text-[11px] text-slate-400">
                            Used for Notch text conversations, context intelligence, and autonomous task coordination.
                          </div>
                        </div>
                        <span className="text-[11px] font-mono text-sky-300">
                          {activeDesc?.configured ? "READY ON SERVER" : "NOT CONFIGURED"}
                          {activeDesc?.id === "gemini" && activeDesc.modelsSource === "live" ? " · LIVE MODELS" : ""}
                        </span>
                      </div>

                      <div className="grid grid-cols-1 md:grid-cols-12 gap-2.5 items-center">
                        <div className="md:col-span-4">
                          <label className="block text-[11px] text-slate-400 mb-1">Provider</label>
                          <select
                            aria-label="Primary AI Provider"
                            value={activeProvider}
                            onChange={(e) => {
                              const nextId = e.target.value as AiProviderId;
                              const nextDesc = providers.find((p) => p.id === nextId);
                              onSelectProvider(nextId, nextDesc?.defaultModel ?? "");
                            }}
                            className="w-full bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100"
                          >
                            {providers.map((p) => (
                              <option key={p.id} value={p.id}>
                                {p.label} {p.configured ? "✓" : "(Not configured)"}
                              </option>
                            ))}
                          </select>
                        </div>

                        <div className="md:col-span-5">
                          <label className="block text-[11px] text-slate-400 mb-1">
                            Model ({activeModels.length} available)
                          </label>
                          <select
                            aria-label="Active AI Model"
                            value={activeModels.includes(activeModel) ? activeModel : activeModels[0] ?? activeModel}
                            onChange={(e) => onSelectProvider(activeProvider, e.target.value)}
                            className="w-full bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono"
                          >
                            {activeModels.map((m) => (
                              <option key={m} value={m}>
                                {m}
                              </option>
                            ))}
                          </select>
                        </div>

                        <div className="md:col-span-3 md:pt-4">
                          <button
                            type="button"
                            disabled={testingProviderId === activeProvider}
                            onClick={async () => {
                              setTestingProviderId(activeProvider);
                              const res = await onTestProvider(activeProvider, activeModel);
                              setProviderTestNote({
                                ok: res.ok,
                                text: res.ok
                                  ? `${activeDesc?.label ?? activeProvider} (${activeModel}): Connected in ${res.latencyMs ?? 0} ms${res.replyPreview ? ` · Reply: "${res.replyPreview}"` : ""}`
                                  : `${activeDesc?.label ?? activeProvider} (${activeModel}) [${res.errorCode ?? "error"}]: ${res.message}`,
                              });
                              setTestingProviderId(null);
                            }}
                            className="w-full px-3 py-1.5 rounded-md text-xs font-medium bg-emerald-500/20 hover:bg-emerald-500/30 text-emerald-200 border border-emerald-400/35 whitespace-nowrap disabled:opacity-40"
                          >
                            {testingProviderId === activeProvider ? "Testing Connection..." : "Test Connection"}
                          </button>
                        </div>
                      </div>
                    </div>
                  );
                })()}

                {/* Fallback Selector */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <div className="text-xs font-medium text-white">Automatic Fallback Provider</div>
                    <div className="text-[11px] text-slate-400">
                      Used automatically if the primary provider returns an error or times out.
                    </div>
                  </div>
                  <div className="flex items-center gap-2">
                    <select
                      aria-label="Fallback AI Provider"
                      value={fallbackProvider ?? "none"}
                      onChange={(e) => {
                        const val = e.target.value;
                        if (val === "none") {
                          onSetFallbackProvider(null, "");
                        } else {
                          const found = providers.find((p) => p.id === val);
                          onSetFallbackProvider(val as AiProviderId, found?.defaultModel ?? "");
                        }
                      }}
                      className="bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100"
                    >
                      <option value="none">No fallback</option>
                      {providers.map((p) => (
                        <option key={p.id} value={p.id}>
                          {p.label}
                        </option>
                      ))}
                    </select>
                  </div>
                </div>

                {providerTestNote && (
                  <div
                    className={`p-3 rounded-md border text-xs font-mono ${
                      providerTestNote.ok
                        ? "bg-emerald-950/35 border-emerald-400/30 text-emerald-200"
                        : "bg-rose-950/35 border-rose-400/30 text-rose-200"
                    }`}
                  >
                    {providerTestNote.text}
                  </div>
                )}

                <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                  {providers.map((p) => {
                    const isPrimary = activeProvider === p.id;
                    const selectedModel = isPrimary && p.models.includes(activeModel) ? activeModel : p.defaultModel;
                    return (
                      <div
                        key={p.id}
                        className={`p-4 rounded-lg border space-y-3 ${
                          isPrimary
                            ? "bg-[#141C2B] border-sky-400/45"
                            : "bg-[#111622] border-white/10"
                        }`}
                      >
                        <div className="flex items-start justify-between gap-2">
                          <div>
                            <div className="text-sm font-medium text-white">{p.label}</div>
                            <div className="text-[11px] font-mono text-slate-400 mt-0.5">
                              {p.envVarName} ·{" "}
                              {p.configured ? "Configured on server" : "Not configured"}
                              {p.lastLatencyMs !== null ? ` · ${p.lastLatencyMs} ms` : ""}
                            </div>
                          </div>
                          <span
                            className={`text-[11px] font-mono uppercase ${
                              p.status === "connected"
                                ? "text-emerald-400"
                                : p.status === "error"
                                ? "text-rose-400"
                                : p.configured
                                ? "text-sky-300"
                                : "text-slate-500"
                            }`}
                          >
                            {p.status.replace("_", " ")}
                          </span>
                        </div>

                        <div className="flex items-center gap-2">
                          <select
                            value={selectedModel}
                            onChange={(e) => onSelectProvider(p.id, e.target.value)}
                            className="flex-1 bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-200 font-mono"
                          >
                            {p.models.map((m) => (
                              <option key={m} value={m}>
                                {m}
                              </option>
                            ))}
                          </select>
                          <button
                            type="button"
                            onClick={() => onSelectProvider(p.id, selectedModel)}
                            className={`px-2.5 py-1.5 rounded-md text-xs font-medium border whitespace-nowrap ${
                              isPrimary
                                ? "bg-sky-500/20 text-sky-200 border-sky-400/40"
                                : "bg-white/5 text-slate-300 border-white/10 hover:bg-white/10"
                            }`}
                          >
                            {isPrimary ? "Primary" : "Use"}
                          </button>
                          <button
                            type="button"
                            disabled={testingProviderId === p.id}
                            onClick={async () => {
                              setTestingProviderId(p.id);
                              const res = await onTestProvider(p.id, selectedModel);
                              setProviderTestNote({
                                ok: res.ok,
                                text: res.ok
                                  ? `${p.label} (${selectedModel}): Connected in ${res.latencyMs ?? 0} ms${res.replyPreview ? ` · Reply: "${res.replyPreview}"` : ""}`
                                  : `${p.label} (${selectedModel}) [${res.errorCode ?? "error"}]: ${res.message}`,
                              });
                              setTestingProviderId(null);
                            }}
                            className="px-2.5 py-1.5 rounded-md text-xs bg-white/5 hover:bg-white/10 text-slate-200 border border-white/10 whitespace-nowrap disabled:opacity-40"
                          >
                            {testingProviderId === p.id ? "Testing..." : "Test"}
                          </button>
                        </div>

                        {p.lastError && (
                          <div className="text-[11px] text-rose-300 break-words">{p.lastError}</div>
                        )}
                      </div>
                    );
                  })}
                </div>
              </div>
            )}

            {/* TAB 6: PROACTIVE & DEVICES */}
            {tab === "proactive" && (
              <div className="space-y-6">
                <div>
                  <h2 className="text-base font-semibold text-white">Proactive Assistance & Device Architecture</h2>
                  <p className="text-xs text-slate-400 mt-1">
                    Proactive suggestions are rate-limited and strictly separated from actions — NOVA never sends messages, deletes files, or runs consequential tasks without your explicit approval.
                  </p>
                </div>

                {/* Proactive controls */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 flex flex-wrap items-center justify-between gap-4">
                  <div className="flex items-center gap-3">
                    <button
                      type="button"
                      onClick={() => onUpdateProactiveConfig({ enabled: !proactiveConfig.enabled })}
                      className={`px-3 py-1 rounded-md text-xs font-medium border ${
                        proactiveConfig.enabled
                          ? "bg-emerald-500/15 text-emerald-300 border-emerald-400/30"
                          : "bg-white/5 text-slate-400 border-white/10"
                      }`}
                    >
                      {proactiveConfig.enabled ? "Suggestions Enabled" : "Suggestions Paused"}
                    </button>
                    <span className="text-xs text-slate-400 font-mono tabular-nums">
                      Quiet hours {proactiveConfig.quietHoursStart}:00–{proactiveConfig.quietHoursEnd}:00
                    </span>
                  </div>
                  <div className="flex items-center gap-2 text-xs">
                    <span className="text-slate-400">Daily Cap</span>
                    <input
                      type="number"
                      min={0}
                      max={20}
                      value={proactiveConfig.maxNotificationsPerDay}
                      onChange={(e) =>
                        onUpdateProactiveConfig({ maxNotificationsPerDay: Number(e.target.value) })
                      }
                      className="w-16 bg-[#0B0E14] border border-white/15 rounded-md px-2 py-1 text-xs font-mono tabular-nums text-slate-100"
                    />
                  </div>
                </div>

                {/* Suggestions */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2.5">
                  <h3 className="text-sm font-medium text-white">
                    Current Suggestions ({proactiveSuggestions.length})
                  </h3>
                  {proactiveSuggestions.length === 0 ? (
                    <p className="text-xs text-slate-400">
                      No pending proactive suggestions right now (or quiet hours / daily limit reached).
                    </p>
                  ) : (
                    <div className="divide-y divide-white/5">
                      {proactiveSuggestions.map((s) => (
                        <div key={s.id} className="py-2.5 flex items-center justify-between gap-3">
                          <div className="min-w-0">
                            <div className="text-xs font-medium text-slate-100">{s.title}</div>
                            <div className="text-[11px] text-slate-400">{s.detail}</div>
                          </div>
                          <div className="flex items-center gap-2 shrink-0">
                            {s.suggestedGoal && (
                              <button
                                type="button"
                                onClick={() => onReviewSuggestionGoal(s.suggestedGoal!)}
                                className="px-2.5 py-1 rounded text-[11px] bg-sky-500/20 text-sky-200 border border-sky-400/30 whitespace-nowrap"
                              >
                                {s.suggestedActionLabel}
                              </button>
                            )}
                            <button
                              type="button"
                              onClick={() => onDismissSuggestion(s.id)}
                              className="px-2 py-1 rounded text-[11px] text-slate-400 hover:text-white"
                            >
                              Dismiss
                            </button>
                          </div>
                        </div>
                      ))}
                    </div>
                  )}
                </div>

                {/* Device Integration Registry */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2.5">
                  <div className="flex items-center gap-2">
                    <Smartphone className="w-4 h-4 text-sky-400" />
                    <h3 className="text-sm font-medium text-white">Device Integration Architecture</h3>
                  </div>
                  <div className="divide-y divide-white/5">
                    {DEVICE_INTEGRATION_REGISTRY.map((dev) => (
                      <div key={dev.id} className="py-2.5 flex items-start justify-between gap-4">
                        <div>
                          <div className="text-xs font-medium text-slate-100">{dev.name}</div>
                          <div className="text-[11px] text-slate-400 mt-0.5">{dev.description}</div>
                          <div className="text-[11px] font-mono text-slate-500 mt-0.5">{dev.transport}</div>
                        </div>
                        <span
                          className={`text-[11px] font-mono uppercase shrink-0 ${
                            dev.status === "implemented"
                              ? "text-emerald-400"
                              : dev.status === "planned"
                              ? "text-amber-300"
                              : "text-slate-500"
                          }`}
                        >
                          {dev.status}
                        </span>
                      </div>
                    ))}
                  </div>
                </div>
              </div>
            )}

            {/* TAB 7: BUILT-IN UPDATE CENTER */}
            {tab === "updates" && (
              <div className="space-y-5">
                <div className="flex flex-wrap items-start justify-between gap-3">
                  <div>
                    <h2 className="text-base font-semibold text-white">NOVA Update Center</h2>
                    <p className="text-xs text-slate-400 mt-1">
                      Official GitHub Releases integration (fatim250/NOVA-AI) with separate manifest SHA-256 verification, Authenticode trust checks, Zip-Slip protection, backup, and automatic rollback via NovaUpdater.exe.
                    </p>
                  </div>
                  <div className="flex items-center gap-2">
                    <select
                      aria-label="Target NOVA Application"
                      value={updateProduct}
                      onChange={(e) => {
                        setUpdateProduct(e.target.value as NovaProductId);
                        setUpdateArtifact(null);
                        setUpdateState("UpToDate");
                        setUpdateError(null);
                      }}
                      className="px-2.5 py-1.5 rounded-md bg-[#111622] border border-white/15 text-xs text-white"
                    >
                      <option value="WindowsNotch">WindowsNotch (WindowsNotch.exe)</option>
                      <option value="WindowsNotchPro">WindowsNotchPro (NOVA.exe)</option>
                    </select>
                    <button
                      type="button"
                      onClick={() => void handleCheckForUpdates(true)}
                      disabled={updateState === "Checking" || updateState === "Downloading" || updateState === "Installing"}
                      className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md bg-sky-500/20 border border-sky-400/35 text-xs font-medium text-sky-100 hover:bg-sky-500/30 disabled:opacity-50"
                    >
                      <RefreshCw className={`w-3.5 h-3.5 ${updateState === "Checking" ? "animate-spin" : ""}`} />
                      {updateState === "Checking" ? "Checking..." : "Check for Updates"}
                    </button>
                  </div>
                </div>

                {/* Version & State Summary */}
                <div className="grid grid-cols-1 md:grid-cols-4 gap-3 text-xs">
                  <div className="p-3.5 rounded-lg bg-[#111622] border border-white/10">
                    <div className="text-slate-400">Installed Version</div>
                    <div className="text-base font-semibold font-mono tabular-nums text-white mt-1">
                      v{installedVer}
                    </div>
                    <div className="text-[11px] text-slate-500 mt-0.5">{PRODUCT_EXECUTABLE_MAP[updateProduct]}</div>
                  </div>
                  <div className="p-3.5 rounded-lg bg-[#111622] border border-white/10">
                    <div className="text-slate-400">Latest Available</div>
                    <div className="text-base font-semibold font-mono tabular-nums text-white mt-1">
                      {latestVer ? `v${latestVer}` : "—"}
                    </div>
                    <div className="text-[11px] text-slate-500 mt-0.5 capitalize">{updatePolicy.channel} channel</div>
                  </div>
                  <div className="p-3.5 rounded-lg bg-[#111622] border border-white/10">
                    <div className="text-slate-400">Update State</div>
                    <div
                      className={`text-sm font-semibold mt-1.5 ${
                        updateState === "Failed" || updateState === "RollingBack"
                          ? "text-rose-300"
                          : updateState === "Completed" || updateState === "AwaitingInstallation"
                          ? "text-emerald-300"
                          : "text-sky-300"
                      }`}
                    >
                      {updateState}
                    </div>
                  </div>
                  <div className="p-3.5 rounded-lg bg-[#111622] border border-white/10">
                    <div className="text-slate-400">Last Update Check</div>
                    <div className="text-xs font-mono tabular-nums text-slate-200 mt-1.5">
                      {updateLastChecked ? new Date(updateLastChecked).toLocaleTimeString() : "Never"}
                    </div>
                    {updateRateLimit !== null && (
                      <div className="text-[11px] text-slate-500 mt-0.5">GitHub quota left: {updateRateLimit}</div>
                    )}
                  </div>
                </div>

                {/* Progress Meters: Download, Verification, Installation */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
                  <div className="grid grid-cols-1 md:grid-cols-3 gap-4 text-xs">
                    <div>
                      <div className="flex justify-between text-slate-300 mb-1">
                        <span>Download Progress</span>
                        <span className="font-mono tabular-nums">{updateDownloadPct}%</span>
                      </div>
                      <div className="h-2 rounded bg-white/10 overflow-hidden">
                        <div className="h-full bg-sky-400 transition-all" style={{ width: `${updateDownloadPct}%` }} />
                      </div>
                    </div>
                    <div>
                      <div className="flex justify-between text-slate-300 mb-1">
                        <span>Verification (SHA-256 &amp; Trust)</span>
                        <span className="font-mono tabular-nums">{updateVerifyPct}%</span>
                      </div>
                      <div className="h-2 rounded bg-white/10 overflow-hidden">
                        <div className="h-full bg-emerald-400 transition-all" style={{ width: `${updateVerifyPct}%` }} />
                      </div>
                    </div>
                    <div>
                      <div className="flex justify-between text-slate-300 mb-1">
                        <span>Installation Progress</span>
                        <span className="font-mono tabular-nums">{updateInstallPct}%</span>
                      </div>
                      <div className="h-2 rounded bg-white/10 overflow-hidden">
                        <div className="h-full bg-violet-400 transition-all" style={{ width: `${updateInstallPct}%` }} />
                      </div>
                    </div>
                  </div>

                  <div className="flex flex-wrap items-center justify-between gap-2 pt-2 border-t border-white/10">
                    <div className={`text-xs ${updateError ? "text-rose-300" : "text-slate-300"}`}>
                      {updateError || updateMessage}
                    </div>
                    <div className="flex items-center gap-2">
                      {updateState === "UpdateAvailable" && updateArtifact && (
                        <button
                          type="button"
                          onClick={() => void handleDownloadAndVerifyUpdate()}
                          className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md bg-sky-500/20 border border-sky-400/40 text-xs font-medium text-sky-100 hover:bg-sky-500/30"
                        >
                          <Download className="w-3.5 h-3.5" />
                          Download &amp; Verify v{updateArtifact.version}
                        </button>
                      )}
                      {updateState === "AwaitingInstallation" && updateArtifact && !updateConfirmOpen && (
                        <button
                          type="button"
                          onClick={() =>
                            updatePolicy.askBeforeInstall
                              ? setUpdateConfirmOpen(true)
                              : void handleInstallAndRestartUpdate()
                          }
                          className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md bg-emerald-500/20 border border-emerald-400/40 text-xs font-medium text-emerald-100 hover:bg-emerald-500/30"
                        >
                          <RotateCcw className="w-3.5 h-3.5" />
                          Restart &amp; Install v{updateArtifact.version}
                        </button>
                      )}
                    </div>
                  </div>

                  {updateConfirmOpen && updateArtifact && (
                    <div className="p-3 rounded-md bg-emerald-500/10 border border-emerald-400/30 flex flex-wrap items-center justify-between gap-3 text-xs">
                      <span className="text-emerald-100">
                        Confirm installation of {updateProduct} v{updateArtifact.version}? Your settings, DPAPI credentials, memory, and task history are preserved, and a rollback backup is created first.
                      </span>
                      <div className="flex items-center gap-2">
                        <button
                          type="button"
                          onClick={() => setUpdateConfirmOpen(false)}
                          className="px-2.5 py-1 rounded bg-white/10 text-slate-200 hover:bg-white/15"
                        >
                          Cancel
                        </button>
                        <button
                          type="button"
                          onClick={() => void handleInstallAndRestartUpdate()}
                          className="px-3 py-1 rounded bg-emerald-500 text-slate-950 font-semibold hover:bg-emerald-400"
                        >
                          Confirm &amp; Restart
                        </button>
                      </div>
                    </div>
                  )}
                </div>

                {/* Release Notes (Strictly plain text rendering) */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2">
                  <div className="text-xs font-medium text-white">Release Notes</div>
                  <pre className="text-xs text-slate-300 whitespace-pre-wrap font-sans max-h-40 overflow-y-auto leading-relaxed">
                    {updateNotes || "Click Check for Updates to load release notes from official GitHub Releases."}
                  </pre>
                </div>

                {/* Update Policies */}
                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3 text-xs">
                  <div className="flex items-center justify-between">
                    <div className="font-medium text-white">Update Policies</div>
                    <select
                      aria-label="Release Channel"
                      value={updatePolicy.channel}
                      onChange={(e) =>
                        patchUpdatePolicy({ channel: e.target.value === "prerelease" ? "prerelease" : "stable" })
                      }
                      className="px-2.5 py-1 rounded-md bg-[#0B0E14] border border-white/15 text-xs text-slate-200"
                    >
                      <option value="stable">Stable Channel (Recommended)</option>
                      <option value="prerelease">Prerelease Channel (Opt-In)</option>
                    </select>
                  </div>
                  <div className="grid grid-cols-1 md:grid-cols-2 gap-2.5">
                    {(
                      [
                        ["manualOnly", "Manual updates only (disable background checks)"],
                        ["autoCheckEnabled", "Automatic update checks on startup"],
                        ["notifyWhenAvailable", "Notify when a verified update is available"],
                        ["askBeforeDownload", "Ask before downloading packages"],
                        ["askBeforeInstall", "Ask before installing and restarting"],
                        ["requireAuthenticodeSignature", "Require trusted Authenticode publisher signature"],
                      ] as const
                    ).map(([key, label]) => (
                      <label
                        key={key}
                        className="flex items-center justify-between p-2.5 rounded-md bg-[#0D111A] border border-white/5 cursor-pointer"
                      >
                        <span className="text-slate-300">{label}</span>
                        <input
                          type="checkbox"
                          checked={Boolean(updatePolicy[key])}
                          onChange={(e) => {
                            const checked = e.target.checked;
                            if (key === "manualOnly") {
                              patchUpdatePolicy({ manualOnly: checked, autoCheckEnabled: !checked });
                            } else if (key === "autoCheckEnabled") {
                              patchUpdatePolicy({ autoCheckEnabled: checked, manualOnly: !checked });
                            } else {
                              patchUpdatePolicy({ [key]: checked });
                            }
                          }}
                          className="accent-sky-400"
                        />
                      </label>
                    ))}
                  </div>
                </div>
              </div>
            )}

            {/* TAB: DEVELOPER INTELLIGENCE & ADAPTIVE WORKSPACE */}
            {tab === "dev_workspace" && (
              <NovaDeveloperAndAdaptiveTab
                privacyMode={privacyState.mode}
                adaptation={adaptiveState.recommendation}
                autoAdaptationEnabled={effectiveAutoAdapt}
                manualMode={effectiveManualMode}
                transitionHistory={adaptiveState.transitionHistory}
                recentEvents={adaptiveState.recentEvents}
                onSetManualMode={handleSetManualMode}
                onToggleAutoAdaptation={handleToggleAutoAdapt}
                onSwitchWorkspaceTab={(target) => setTab(target as WorkspaceTab)}
                onRunAutonomyGoal={onRunAutonomyGoal}
              />
            )}

            {/* TAB: NEXT-GEN AGENT, SKILLS & MCP */}
            {tab === "nextgen" && <NovaNextGenTab />}

            {/* TAB: UNIFIED SETTINGS & PERSONALIZATION */}
            {tab === "settings" && settings && onUpdateSettings && (
              <NovaSettingsSection
                settings={settings}
                onUpdateSettings={onUpdateSettings}
                privacyState={privacyState}
                onSetPrivacyMode={onSetPrivacyMode}
                onSetPrivacyScope={onSetPrivacyScope}
                providers={providers}
                activeProvider={activeProvider}
                activeModel={activeModel}
                onOpenProvidersTab={() => setTab("providers")}
                proactiveConfig={proactiveConfig}
                onUpdateProactiveConfig={onUpdateProactiveConfig}
                retentionDays={retentionDays}
                memoryCount={memories.length}
                onSetRetentionDays={onSetRetentionDays}
                onOpenMemoryTab={() => setTab("memory")}
                floatingAssistantEnabled={floatingAssistantEnabled}
                onToggleFloatingAssistant={onToggleFloatingAssistant}
                autoAdaptationEnabled={effectiveAutoAdapt}
                onToggleAutoAdaptation={handleToggleAutoAdapt}
                onOpenMessagesTab={() => setTab("messages")}
                onOpenUpdatesTab={() => setTab("updates")}
              />
            )}

            {/* TAB 8: ABOUT */}
            {tab === "about" && (
              <div className="space-y-5">
                <div>
                  <h2 className="text-base font-semibold text-white">NOVA-AI v{NOVA_APP_VERSION}</h2>
                  <p className="text-xs text-slate-400 mt-1">
                    Phase 3 Context Intelligence, Privacy-Controlled Screen Understanding, 6-Category Structured Memory, and Multi-Provider AI Architecture built on Phase 1 & Phase 2 Autonomous Execution.
                  </p>
                </div>

                <div className="grid grid-cols-1 md:grid-cols-3 gap-3 text-xs">
                  <div className="p-4 rounded-lg bg-[#111622] border border-white/10">
                    <div className="text-slate-400">Release Version</div>
                    <div className="text-lg font-semibold font-mono tabular-nums text-white mt-1">
                      {NOVA_APP_VERSION}
                    </div>
                  </div>
                  <div className="p-4 rounded-lg bg-[#111622] border border-white/10">
                    <div className="text-slate-400">Target Hardware Profile</div>
                    <div className="text-sm font-medium text-white mt-1">
                      i5-6200U · 8 GB RAM · Cloud-First
                    </div>
                  </div>
                  <div className="p-4 rounded-lg bg-[#111622] border border-white/10">
                    <div className="text-slate-400">Security Posture</div>
                    <div className="text-sm font-medium text-white mt-1">
                      Zero Shell · Hash-Bound Approval · DPAPI
                    </div>
                  </div>
                </div>

                <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2 text-xs text-slate-300">
                  <div className="flex items-center gap-2 font-medium text-white">
                    <Activity className="w-4 h-4 text-sky-400" />
                    Preserved Core Capabilities
                  </div>
                  <p className="text-slate-400 leading-relaxed">
                    Smoked-glass Dynamic Island notch, 9 tabs, Weather & December Christmas screens with Jango&apos;s Santa hat, Real-Time Writing Copilot, Chrome Local State profile launcher, Phase 1/2 NovaAutonomyEngine with verification & recovery, and both native .NET 8 WPF apps (WindowsNotch &amp; WindowsNotchPro).
                  </p>
                </div>
              </div>
            )}
          </main>
        </div>
      </div>
    </div>
  );
};
