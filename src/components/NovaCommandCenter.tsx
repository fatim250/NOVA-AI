import React, { useState } from "react";
import {
  Activity,
  ArrowUpRight,
  BookOpen,
  Bot,
  Brain,
  CalendarClock,
  CheckCircle2,
  Code2,
  Cpu,
  Download,
  Layers,
  Loader2,
  MessageSquare,
  Mic,
  MicOff,
  PanelTop,
  Play,
  Send,
  Settings,
  Shield,
  SlidersHorizontal,
  Smartphone,
  Sparkles,
  Square,
  Wand2,
} from "lucide-react";
import {
  NovaActionTile,
  NovaEmptyState,
  NovaSectionHeader,
  NovaSurface,
} from "./nova-ui/NovaPrimitives";
import { NovaOrb } from "./nova-ui/NovaOrb";
import { NovaEyes, type NovaEyeState } from "./nova-ui/NovaEyes";
import { NovaAiWorkspaceView, type NovaWorkspaceMessage } from "./NovaAiWorkspaceView";
import { NovaTaskCenterView } from "./NovaTaskCenterView";
import { NovaMobileExperience } from "./NovaMobileExperience";
import {
  ADAPTIVE_MODE_CATALOG,
  type AdaptiveModeId,
  type AdaptiveWorkspaceRecommendation,
} from "../utils/novaCoreArchitecture";
import type { AutonomyTaskRecord } from "../utils/novaAutonomyEngine";
import type {
  AiProviderDescriptor,
  AiProviderId,
  IntegrationPermissionScopes,
  PrivacyControlState,
  ProactiveSuggestion,
  ScheduledTaskItem,
  UserProvidedDocument,
} from "../utils/novaPhase3Engine";
import type {
  ChatConversation,
  DropletAlertItem,
  TrackedActivityJob,
  UserMemoryProfile,
  WindowsNotchSettings,
} from "../types/windowsNotch";

export type CommandCenterWorkspaceTab =
  | "privacy"
  | "dev_workspace"
  | "tasks"
  | "memory"
  | "messages"
  | "providers"
  | "proactive"
  | "nextgen"
  | "updates"
  | "settings"
  | "about";

export type DesktopStageView = "command" | "workspace" | "tasks" | "mobile";

interface NovaCommandCenterProps {
  appVersion: string;
  userMemory: UserMemoryProfile;
  settings: WindowsNotchSettings;
  privacyState: PrivacyControlState;
  adaptiveRecommendation: AdaptiveWorkspaceRecommendation;
  interactionState: "idle" | "listening" | "thinking" | "speaking";
  voiceActive: boolean;
  liveUserCaption?: string;
  liveAssistantCaption?: string;
  aiBusy: boolean;
  providers: AiProviderDescriptor[];
  activeProvider: AiProviderId;
  activeModel: string;
  activeTask: AutonomyTaskRecord | null;
  taskHistory: AutonomyTaskRecord[];
  scheduledTasks?: ScheduledTaskItem[];
  proactiveSuggestions: ProactiveSuggestion[];
  conversations: ChatConversation[];
  activityJobs: TrackedActivityJob[];
  alerts?: DropletAlertItem[];
  userDocuments?: UserProvidedDocument[];
  workspaceDraft: string;
  onChangeWorkspaceDraft: (val: string) => void;
  onSubmitPrompt: (prompt: string) => void;
  onCancelPrompt: () => void;
  onToggleVoice: () => void;
  onExpandNotch: () => void;
  onOpenWorkspaceTab: (tab: CommandCenterWorkspaceTab) => void;
  onRunAutonomyGoal: (goal: string) => void;
  onFixDraft: () => void;
  onLaunchCopilot: () => void;
  onOpenNativeArchitecture: () => void;
  onDismissSuggestion: (id: string) => void;
  onResumeTask?: (taskId: string) => void;
  onInspectTask?: (task: AutonomyTaskRecord) => void;
  onPauseTask?: () => void;
  onApproveTask?: (payloadHash: string) => void;
  onDeclineTask?: (payloadHash: string) => void;
  onCancelOrDismissTask?: () => void;
  onDiscardTask?: (taskId: string) => void;
  onToggleSchedule?: (id: string, enabled: boolean) => void;
  onRunScheduledNow?: (item: ScheduledTaskItem) => void;
  onAddUserDocument?: (doc: UserProvidedDocument) => void;
  onRemoveUserDocument?: (id: string) => void;
  onSetManualAdaptiveMode?: (mode: AdaptiveModeId | null) => void;
  onTogglePhoneLink?: () => void;
  onFindMyPhone?: () => void;
  onRegeneratePhoneCode?: () => void;
  onSetPrivacyScope?: (scope: keyof IntegrationPermissionScopes, enabled: boolean) => void;
  onMarkAlertDone?: (alert: DropletAlertItem) => void;
}

function getGreeting(): string {
  const hour = new Date().getHours();
  if (hour < 12) return "Good morning";
  if (hour < 18) return "Good afternoon";
  return "Good evening";
}

function deriveRealEyeState(
  interactionState: "idle" | "listening" | "thinking" | "speaking",
  activeTask: AutonomyTaskRecord | null,
  privacyMode: string
): NovaEyeState {
  if (activeTask) {
    if (activeTask.status === "Failed") return "error";
    if (activeTask.status === "Awaiting Approval" || activeTask.status === "PartiallyCompleted") return "warning";
    if (activeTask.status === "Paused") return "paused";
    if (
      activeTask.status === "Running" ||
      activeTask.status === "Executing" ||
      activeTask.status === "Verifying" ||
      activeTask.status === "Planning" ||
      activeTask.status === "Understanding" ||
      activeTask.status === "Validating" ||
      activeTask.status === "Recovering"
    ) {
      return "executing";
    }
    if (activeTask.status === "Completed") return "success";
  }
  if (interactionState === "speaking") return "responding";
  if (interactionState === "thinking") return "thinking";
  if (interactionState === "listening") return "listening";
  if (privacyMode === "Private") return "paused";
  return "idle";
}

function formatInteractionLabel(
  state: "idle" | "listening" | "thinking" | "speaking"
): string {
  switch (state) {
    case "listening":
      return "Listening";
    case "thinking":
      return "Thinking";
    case "speaking":
      return "Speaking";
    default:
      return "Ready";
  }
}

export const NovaCommandCenter: React.FC<NovaCommandCenterProps> = ({
  appVersion,
  userMemory,
  settings,
  privacyState,
  adaptiveRecommendation,
  interactionState,
  voiceActive,
  liveUserCaption = "",
  liveAssistantCaption = "",
  aiBusy,
  providers,
  activeProvider,
  activeModel,
  activeTask,
  taskHistory,
  scheduledTasks = [],
  proactiveSuggestions,
  conversations,
  activityJobs,
  alerts = [],
  userDocuments = [],
  workspaceDraft,
  onChangeWorkspaceDraft,
  onSubmitPrompt,
  onCancelPrompt,
  onToggleVoice,
  onExpandNotch,
  onOpenWorkspaceTab,
  onRunAutonomyGoal,
  onFixDraft,
  onLaunchCopilot,
  onOpenNativeArchitecture,
  onDismissSuggestion,
  onResumeTask,
  onInspectTask,
  onPauseTask,
  onApproveTask,
  onDeclineTask,
  onCancelOrDismissTask,
  onDiscardTask,
  onToggleSchedule,
  onRunScheduledNow,
  onAddUserDocument,
  onRemoveUserDocument,
  onSetManualAdaptiveMode,
  onTogglePhoneLink,
  onFindMyPhone,
  onRegeneratePhoneCode,
  onSetPrivacyScope,
  onMarkAlertDone,
}) => {
  const [stageView, setStageView] = useState<DesktopStageView>("command");
  const [commandText, setCommandText] = useState("");
  const [reducedMotion, setReducedMotion] = useState<boolean>(() => {
    try {
      const saved = window.localStorage.getItem("nova_reduced_motion_v501");
      if (saved !== null) return saved === "true";
      return window.matchMedia?.("(prefers-reduced-motion: reduce)").matches ?? false;
    } catch {
      return false;
    }
  });

  const toggleReducedMotion = () => {
    setReducedMotion((prev) => {
      const next = !prev;
      try {
        window.localStorage.setItem("nova_reduced_motion_v501", String(next));
      } catch {
        // Ignore storage errors
      }
      return next;
    });
  };

  const liveEyeState = deriveRealEyeState(
    interactionState,
    activeTask,
    privacyState.mode
  );

  const activeProviderMeta =
    providers.find((p) => p.id === activeProvider) ?? providers[0];
  const anyProviderConfigured = providers.some((p) => p.configured);
  const aiReady = Boolean(activeProviderMeta?.configured);
  const isBrowserOnline =
    typeof navigator !== "undefined" ? navigator.onLine : true;

  const previewTask = activeTask ?? taskHistory[0] ?? null;
  const unreadThreads = conversations.filter((c) => c.unreadCount > 0);
  const latestConversation = unreadThreads[0] ?? conversations[0] ?? null;
  const latestMsg =
    latestConversation?.messages[latestConversation.messages.length - 1] ?? null;
  const activeJob =
    activityJobs.find((j) => j.status === "working") ?? activityJobs[0] ?? null;

  const workspaceMessages: NovaWorkspaceMessage[] = userMemory.recentConversations.map(
    (entry, idx) => ({
      id: `mem-turn-${idx}-${entry.timestamp}`,
      role: entry.role,
      text: entry.text,
      timestamp: entry.timestamp,
      providerLabel: activeProviderMeta?.label ?? activeProvider,
      model: activeModel,
    })
  );

  const intelligencePanels: Array<{
    id: string;
    label: string;
    detail: string;
    icon: React.ReactNode;
    onSelect: () => void;
  }> = [
    {
      id: "dev",
      label: "Developer Intelligence",
      detail: "Code analysis & workspace diagnostics",
      icon: <Code2 className="w-3.5 h-3.5 text-sky-300" />,
      onSelect: () => onOpenWorkspaceTab("dev_workspace"),
    },
    {
      id: "messaging",
      label: "Messaging Intelligence",
      detail: "Official connectors & reply gate",
      icon: <MessageSquare className="w-3.5 h-3.5 text-violet-300" />,
      onSelect: () => onOpenWorkspaceTab("messages"),
    },
    {
      id: "memory",
      label: "Memory",
      detail: "6-category inspectable memory",
      icon: <Brain className="w-3.5 h-3.5 text-sky-300" />,
      onSelect: () => onOpenWorkspaceTab("memory"),
    },
    {
      id: "autonomy",
      label: "Autonomy",
      detail: "Verified workflows & approvals",
      icon: <Play className="w-3.5 h-3.5 text-emerald-300" />,
      onSelect: () => setStageView("tasks"),
    },
    {
      id: "productivity",
      label: "Productivity",
      detail: "Switch workspace to planning focus",
      icon: <CalendarClock className="w-3.5 h-3.5 text-sky-300" />,
      onSelect: () => {
        onSetManualAdaptiveMode?.("productivity");
        onOpenWorkspaceTab("tasks");
      },
    },
    {
      id: "study",
      label: "Study",
      detail: "Switch workspace to Study mode",
      icon: <BookOpen className="w-3.5 h-3.5 text-amber-300" />,
      onSelect: () => {
        onSetManualAdaptiveMode?.("study");
        setStageView("workspace");
      },
    },
    {
      id: "privacy",
      label: "Privacy",
      detail: "Capture scopes & lockdown policy",
      icon: <Shield className="w-3.5 h-3.5 text-emerald-300" />,
      onSelect: () => onOpenWorkspaceTab("privacy"),
    },
    {
      id: "settings",
      label: "Settings",
      detail: "Appearance, Voice, Providers & Updates",
      icon: <Settings className="w-3.5 h-3.5 text-slate-300" />,
      onSelect: () => onOpenWorkspaceTab("settings"),
    },
  ];

  const handleCommandSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const clean = commandText.trim();
    if (!clean || aiBusy) return;
    onSubmitPrompt(clean);
    setCommandText("");
  };

  return (
    <div className="p-4 sm:p-6 md:p-7 space-y-5 nova-panel-enter">
      {/* Three-Zone Top Experience Bar: Brand + Orb | View Switcher | Primary Panels Action */}
      <div className="flex flex-col md:flex-row md:items-center justify-between gap-4 pb-4 border-b border-white/[0.08]">
        <div className="flex items-center gap-3 min-w-0">
          <NovaOrb
            state={interactionState}
            size="sm"
            onClick={onExpandNotch}
            title="Expand NOVA Signature Island"
          />
          <div className="min-w-0">
            <div className="flex items-center gap-2 text-xs font-semibold tracking-tight text-white whitespace-nowrap">
              <span>NOVA</span>
              <span className="text-slate-500 font-normal">·</span>
              <span className="font-mono text-[11px] font-normal text-slate-400 tabular-nums">
                v{appVersion}
              </span>
            </div>
            <div className="text-[11px] text-slate-400 truncate">
              {adaptiveRecommendation.title} · {privacyState.mode}
            </div>
          </div>
        </div>

        {/* Clean 8-Section Primary Navigation + Mobile Companion */}
        <nav
          aria-label="NOVA primary views"
          className="flex items-center gap-1 overflow-x-auto bg-[#080A0F]/80 border border-white/[0.08] rounded-xl p-1"
        >
          {(
            [
              { id: "home", label: "Home", active: stageView === "command", onClick: () => setStageView("command") },
              { id: "chat", label: "Chat", active: stageView === "workspace", onClick: () => setStageView("workspace") },
              { id: "tasks", label: "Tasks", active: stageView === "tasks", onClick: () => setStageView("tasks") },
              { id: "memory", label: "Memory", active: false, onClick: () => onOpenWorkspaceTab("memory") },
              { id: "skills", label: "Skills", active: false, onClick: () => onOpenWorkspaceTab("nextgen") },
              { id: "voice", label: "Voice", active: voiceActive, onClick: onToggleVoice },
              { id: "system", label: "System", active: false, onClick: () => onOpenWorkspaceTab("dev_workspace") },
              { id: "settings", label: "Settings", active: false, onClick: () => onOpenWorkspaceTab("settings") },
              { id: "mobile", label: "Mobile", active: stageView === "mobile", onClick: () => setStageView("mobile") },
            ] as const
          ).map((item) => (
            <button
              key={item.id}
              type="button"
              onClick={item.onClick}
              className={`px-2.5 py-1.5 rounded-lg text-xs font-medium whitespace-nowrap shrink-0 transition-colors cursor-pointer ${
                item.active
                  ? "bg-[#171D2B] text-white border border-sky-400/35"
                  : "text-slate-400 hover:text-slate-100 border border-transparent"
              }`}
            >
              {item.label}
            </button>
          ))}
        </nav>

        {/* Single Primary CTA */}
        <div className="flex items-center gap-2 shrink-0">
          <button
            type="button"
            onClick={() => onOpenWorkspaceTab("updates")}
            className="px-3.5 py-2 rounded-xl bg-sky-500/20 hover:bg-sky-500/30 border border-sky-400/35 text-xs font-medium text-white whitespace-nowrap shrink-0 transition-colors cursor-pointer"
          >
            Updates
          </button>
        </div>
      </div>

      {/* VIEW 1: DESKTOP COMMAND CENTER */}
      {stageView === "command" && (
        <div className="space-y-5">
          {/* Hero Signature Eyes + Greeting + Readiness Strip */}
          <div className="flex flex-col lg:flex-row lg:items-center lg:justify-between gap-5">
            <div className="flex flex-col sm:flex-row sm:items-center gap-4 min-w-0">
              <div className="flex flex-col items-start gap-1.5 shrink-0">
                <NovaEyes
                  state={liveEyeState}
                  size="lg"
                  reducedMotion={reducedMotion}
                />
                <button
                  type="button"
                  onClick={toggleReducedMotion}
                  className="text-[10.5px] text-slate-400 hover:text-slate-200 transition-colors cursor-pointer whitespace-nowrap"
                >
                  {reducedMotion ? "Motion: Reduced" : "Motion: Standard"}
                </button>
              </div>
              <div className="space-y-1.5 min-w-0">
                <div className="text-[11px] font-mono tracking-wide text-sky-300/90">
                  NOVA — See. Talk. Call. Connect. · v{appVersion}
                </div>
                <h1 className="text-2xl md:text-[30px] font-semibold tracking-tight text-white leading-tight [text-wrap:balance]">
                  {getGreeting()}, {userMemory.name || "Operator"}.
                </h1>
                <p className="text-xs text-slate-300/90 max-w-2xl leading-relaxed">
                  {adaptiveRecommendation.adaptationReason}
                </p>
              </div>
            </div>

            <div className="flex flex-wrap items-center gap-3 shrink-0">
              <button
                type="button"
                onClick={() => onOpenWorkspaceTab("providers")}
                className="text-left rounded-xl bg-[#111520] hover:bg-[#171D2B] border border-white/[0.09] px-3.5 py-2 transition-colors cursor-pointer"
              >
                <div className="flex items-center gap-2 text-[11px] font-medium text-slate-200 whitespace-nowrap">
                  <Cpu className={`w-3.5 h-3.5 ${aiReady ? "text-emerald-400" : anyProviderConfigured ? "text-amber-400" : "text-slate-400"}`} />
                  <span>
                    {activeProviderMeta?.label ?? activeProvider} ·{" "}
                    <span className="font-mono text-sky-300">{activeModel}</span>
                  </span>
                </div>
                <div className="text-[10.5px] text-slate-400 mt-0.5 whitespace-nowrap">
                  {aiReady
                    ? "AI readiness · Online (server-proxied)"
                    : "Offline fallback · Configure provider"}
                </div>
              </button>

              <button
                type="button"
                onClick={() => setStageView("workspace")}
                className="text-left rounded-xl bg-[#111520] hover:bg-[#171D2B] border border-white/[0.09] px-3.5 py-2 transition-colors cursor-pointer"
              >
                <div className="flex items-center gap-2 text-[11px] font-medium text-slate-200 whitespace-nowrap">
                  <NovaOrb state={interactionState} size="xs" />
                  <span>NOVA {formatInteractionLabel(interactionState)}</span>
                </div>
                <div className="text-[10.5px] text-slate-400 mt-0.5 tabular-nums whitespace-nowrap">
                  Voice {settings.geminiVoiceName} ·{" "}
                  {privacyState.captureActive ? "Window Capture On" : "Zero Disk Capture"}
                </div>
              </button>
            </div>
          </div>

          {/* Unified Command Input Bar */}
          <form
            onSubmit={handleCommandSubmit}
            className="flex flex-wrap sm:flex-nowrap items-center gap-2 rounded-xl bg-[#080A0F]/95 border border-white/[0.12] focus-within:border-sky-400/55 px-3 py-2 transition-colors"
          >
            <Bot className="w-4 h-4 text-sky-400 shrink-0 ml-0.5" />
            <input
              type="text"
              value={commandText}
              onChange={(e) => setCommandText(e.target.value)}
              placeholder='Command NOVA — e.g. "Prepare my development environment", "Who last messaged me?", "Open AI Workspace"...'
              aria-label="Command NOVA"
              className="flex-1 min-w-[200px] bg-transparent text-xs text-slate-100 placeholder:text-slate-500 focus:outline-none"
            />
            <div className="flex items-center gap-1.5 shrink-0">
              <button
                type="button"
                onClick={onToggleVoice}
                disabled={!settings.voiceAssistantEnabled}
                className={`px-2.5 py-1.5 rounded-lg text-[11px] font-medium border flex items-center gap-1.5 transition-colors whitespace-nowrap cursor-pointer disabled:opacity-40 ${
                  voiceActive
                    ? "bg-sky-500/20 border-sky-400/45 text-sky-200"
                    : "bg-white/[0.04] hover:bg-white/[0.09] border-white/[0.08] text-slate-300"
                }`}
              >
                {voiceActive ? <Mic className="w-3.5 h-3.5 text-sky-300" /> : <MicOff className="w-3.5 h-3.5" />}
                <span>{voiceActive ? "Live" : "Voice"}</span>
              </button>

              {aiBusy && (
                <button
                  type="button"
                  onClick={onCancelPrompt}
                  className="px-2.5 py-1.5 rounded-lg bg-rose-500/20 hover:bg-rose-500/30 border border-rose-400/35 text-[11px] font-medium text-rose-100 flex items-center gap-1 whitespace-nowrap cursor-pointer"
                >
                  <Square className="w-3 h-3" />
                  <span>Stop</span>
                </button>
              )}

              <button
                type="submit"
                disabled={aiBusy || !commandText.trim()}
                className="px-3.5 py-1.5 rounded-lg bg-sky-500/22 hover:bg-sky-500/32 border border-sky-400/40 text-xs font-medium text-white flex items-center gap-1.5 transition-colors whitespace-nowrap cursor-pointer disabled:opacity-40"
              >
                {aiBusy ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Send className="w-3.5 h-3.5" />}
                <span>{aiBusy ? "Running" : "Run"}</span>
              </button>
            </div>
          </form>

          {/* Intelligence Panels Strip */}
          <div className="grid grid-cols-2 sm:grid-cols-4 lg:grid-cols-8 gap-2">
            {intelligencePanels.map((panel) => (
              <button
                key={panel.id}
                type="button"
                onClick={panel.onSelect}
                title={panel.detail}
                className="rounded-xl bg-[#0E121B]/90 hover:bg-[#161C2A] border border-white/[0.08] hover:border-sky-400/35 px-3 py-2.5 text-left transition-colors cursor-pointer space-y-1"
              >
                <div>{panel.icon}</div>
                <div className="text-[11px] font-medium text-slate-100 truncate">
                  {panel.label}
                </div>
              </button>
            ))}
          </div>

          {/* Main Two-Column Environment */}
          <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
            {/* Left Column: Quick Actions, Active Task Preview & Contextual Suggestions */}
            <div className="lg:col-span-7 space-y-5">
              <div className="space-y-3">
                <NovaSectionHeader
                  eyebrow="Command Deck"
                  title="Quick Actions"
                  subtitle="Launch NOVA workflows, expand the floating island, or jump into AI Workspace."
                  action={
                    <button
                      type="button"
                      onClick={() => setStageView("workspace")}
                      className="text-[11px] font-medium text-sky-300 hover:text-sky-200 inline-flex items-center gap-1 whitespace-nowrap cursor-pointer"
                    >
                      <span>Open AI Workspace</span>
                      <ArrowUpRight className="w-3.5 h-3.5" />
                    </button>
                  }
                />
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
                  <NovaActionTile
                    icon={<PanelTop className="w-3.5 h-3.5" />}
                    label="Expand Signature Notch"
                    description="Reveal Media, Apps, Shelf, Chats, Activity, Search, Alerts, and Control."
                    accent="cyan"
                    onClick={onExpandNotch}
                  />
                  <NovaActionTile
                    icon={<Play className="w-3.5 h-3.5" />}
                    label="Run Autonomy Goal"
                    description="Start a verified Dev Workspace setup with L1–L3 permission gates."
                    accent="violet"
                    onClick={() => onRunAutonomyGoal("Prepare my development environment")}
                  />
                  <NovaActionTile
                    icon={<Wand2 className="w-3.5 h-3.5" />}
                    label="Fix Draft"
                    description="Polish spelling, clarity, and tone inside the scratchpad or clipboard."
                    shortcut="Ctrl+Shift+G"
                    accent="emerald"
                    onClick={onFixDraft}
                  />
                  <NovaActionTile
                    icon={<MessageSquare className="w-3.5 h-3.5" />}
                    label="Try Chat Copilot"
                    description="Analyze conversation context and draft payload-bound approved replies."
                    onClick={onLaunchCopilot}
                  />
                  <NovaActionTile
                    icon={<Smartphone className="w-3.5 h-3.5" />}
                    label="Mobile & Cross-Device"
                    description="Preview NOVA Mobile Companion, Phone Link pairing, and camera context."
                    onClick={() => setStageView("mobile")}
                  />
                  <NovaActionTile
                    icon={<SlidersHorizontal className="w-3.5 h-3.5" />}
                    label="Settings & Updates"
                    description="Configure Appearance, AI Providers, Voice, Privacy, Memory, and Updates."
                    onClick={() => onOpenWorkspaceTab("settings")}
                  />
                </div>
              </div>

              {/* Active Autonomy Task Preview */}
              <NovaSurface className="p-4 space-y-3">
                <NovaSectionHeader
                  eyebrow="Verified Execution"
                  title="Active Task & Autonomy Timeline"
                  action={
                    <button
                      type="button"
                      onClick={() => setStageView("tasks")}
                      className="text-[11px] font-medium text-slate-300 hover:text-white inline-flex items-center gap-1 whitespace-nowrap cursor-pointer"
                    >
                      <span>Open Task Center</span>
                      <ArrowUpRight className="w-3 h-3" />
                    </button>
                  }
                />

                {previewTask ? (
                  <div className="rounded-lg bg-[#080A0F]/85 border border-white/[0.08] p-3.5 space-y-2.5">
                    <div className="flex items-start justify-between gap-3">
                      <div className="min-w-0">
                        <div className="text-xs font-semibold text-white truncate">
                          {previewTask.userRequest || previewTask.goal}
                        </div>
                        <div className="text-[11px] text-slate-400 mt-0.5">
                          {previewTask.interpretedIntent?.objective || "Autonomous execution plan"}
                        </div>
                      </div>
                      <span className="text-[11px] font-mono tabular-nums text-sky-300 shrink-0">
                        {previewTask.status}
                      </span>
                    </div>

                    <div className="flex flex-wrap items-center justify-between gap-2 text-[11px] text-slate-400 tabular-nums">
                      <span>
                        {previewTask.steps.filter((s) => s.state === "Completed").length}/
                        {previewTask.steps.length} steps completed ·{" "}
                        {previewTask.steps.filter((s) => s.verificationStatus === "Verified").length}{" "}
                        runtime-verified
                      </span>
                      <div className="flex items-center gap-2">
                        {previewTask.status === "Paused" && previewTask.resumable && onResumeTask && (
                          <button
                            type="button"
                            onClick={() => onResumeTask(previewTask.taskId)}
                            className="px-2.5 py-1 rounded-md bg-sky-500/20 border border-sky-400/35 text-[11px] font-medium text-sky-100 hover:bg-sky-500/30 cursor-pointer"
                          >
                            Resume
                          </button>
                        )}
                        {onInspectTask && (
                          <button
                            type="button"
                            onClick={() => {
                              onInspectTask(previewTask);
                              setStageView("tasks");
                            }}
                            className="px-2.5 py-1 rounded-md bg-white/[0.06] hover:bg-white/[0.12] border border-white/10 text-[11px] text-slate-200 cursor-pointer"
                          >
                            Inspect Timeline
                          </button>
                        )}
                      </div>
                    </div>
                  </div>
                ) : (
                  <NovaEmptyState
                    icon={<CheckCircle2 className="w-4 h-4 text-sky-400" />}
                    title="No autonomous task running"
                    description="Launch a sandboxed workflow with transparent step verification and Level 3 human approval gates."
                    actionLabel="Run Dev Environment Plan"
                    onAction={() => onRunAutonomyGoal("Prepare my development environment")}
                  />
                )}
              </NovaSurface>

              {/* Contextual Suggestions */}
              <NovaSurface className="p-4 space-y-3">
                <NovaSectionHeader
                  eyebrow="Adaptive Recommendations"
                  title="Contextual Suggestions"
                />
                {proactiveSuggestions.length > 0 ? (
                  <div className="divide-y divide-white/[0.06]">
                    {proactiveSuggestions.slice(0, 3).map((s) => (
                      <div key={s.id} className="py-2.5 first:pt-0 last:pb-0 flex items-center justify-between gap-3">
                        <div className="min-w-0">
                          <div className="text-xs font-medium text-slate-100">{s.title}</div>
                          <div className="text-[11px] text-slate-400 mt-0.5">{s.detail}</div>
                        </div>
                        <div className="flex items-center gap-1.5 shrink-0">
                          {s.suggestedGoal && (
                            <button
                              type="button"
                              onClick={() => onRunAutonomyGoal(s.suggestedGoal!)}
                              className="px-2.5 py-1 rounded-md bg-sky-500/18 hover:bg-sky-500/28 border border-sky-400/35 text-[11px] font-medium text-sky-100 whitespace-nowrap cursor-pointer"
                            >
                              {s.suggestedActionLabel}
                            </button>
                          )}
                          <button
                            type="button"
                            onClick={() => onDismissSuggestion(s.id)}
                            className="px-2 py-1 rounded-md text-[11px] text-slate-400 hover:text-slate-200 cursor-pointer"
                          >
                            Dismiss
                          </button>
                        </div>
                      </div>
                    ))}
                  </div>
                ) : (
                  <div className="space-y-2">
                    <div className="text-[11px] text-slate-400">
                      Workspace quick switch ({ADAPTIVE_MODE_CATALOG.length} adaptive modes available):
                    </div>
                    <div className="flex flex-wrap gap-1.5">
                      {adaptiveRecommendation.priorityActions.map((act) => (
                        <button
                          key={act.id}
                          type="button"
                          title={act.detail}
                          onClick={() => onOpenWorkspaceTab(act.targetTab as CommandCenterWorkspaceTab)}
                          className="inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg bg-[#111520] hover:bg-[#171D2B] border border-white/[0.08] text-[11px] text-slate-200 transition-colors cursor-pointer"
                        >
                          <Sparkles className="w-3 h-3 text-violet-300" />
                          <span>{act.label}</span>
                        </button>
                      ))}
                    </div>
                  </div>
                )}
              </NovaSurface>
            </div>

            {/* Right Column: Writing Scratchpad, Recent Conversations & Activity */}
            <div className="lg:col-span-5 space-y-5">
              <NovaSurface elevated className="p-4 space-y-2.5">
                <div className="flex items-center justify-between text-[11px] font-mono text-slate-400 pb-2 border-b border-white/[0.08]">
                  <span className="font-semibold text-slate-200 font-sans">Writing Scratchpad</span>
                  <span className="text-sky-300">Ctrl+Shift+G</span>
                </div>
                <textarea
                  rows={5}
                  value={workspaceDraft}
                  onChange={(e) => onChangeWorkspaceDraft(e.target.value)}
                  aria-label="Writing scratchpad for Ctrl+Shift+G typo correction"
                  className="w-full bg-[#080A0F]/80 border border-white/[0.07] rounded-lg p-3 text-xs text-slate-100 leading-relaxed focus:outline-none focus:border-sky-400/50 resize-none"
                />
                <div className="flex items-center justify-between gap-2 pt-1 text-[11px]">
                  <span className="text-slate-400">
                    Tone: <span className="text-slate-200">{settings.preferredWritingTone || "Natural"}</span>
                  </span>
                  <div className="flex items-center gap-2">
                    <button
                      type="button"
                      onClick={onOpenNativeArchitecture}
                      className="px-2.5 py-1 rounded-md bg-white/[0.05] hover:bg-white/[0.1] border border-white/10 text-[11px] text-slate-300 cursor-pointer"
                    >
                      WPF Source
                    </button>
                    <button
                      type="button"
                      onClick={onFixDraft}
                      className="px-3 py-1 rounded-md bg-emerald-500/18 hover:bg-emerald-500/28 border border-emerald-400/35 text-[11px] font-medium text-emerald-100 transition-colors whitespace-nowrap cursor-pointer"
                    >
                      Polish Draft
                    </button>
                  </div>
                </div>
              </NovaSurface>

              <NovaSurface className="p-4 space-y-3">
                <NovaSectionHeader
                  eyebrow="Live Workspace Feed"
                  title="Recent Conversations & Activity"
                  action={
                    <button
                      type="button"
                      onClick={() => onOpenWorkspaceTab("messages")}
                      className="text-[11px] font-medium text-sky-300 hover:text-sky-200 inline-flex items-center gap-1 whitespace-nowrap cursor-pointer"
                    >
                      <span>Messaging Center</span>
                      <ArrowUpRight className="w-3 h-3" />
                    </button>
                  }
                />

                <div className="space-y-2.5">
                  <div className="rounded-lg bg-[#080A0F]/85 border border-white/[0.07] p-3">
                    <div className="flex items-center justify-between gap-2 text-[11px] text-slate-400 mb-1">
                      <span className="inline-flex items-center gap-1.5 font-medium text-slate-200">
                        <Activity className="w-3.5 h-3.5 text-sky-400" />
                        <span>Tracked Tool Activity</span>
                      </span>
                      <span className="font-mono tabular-nums uppercase text-[10px] text-sky-300">
                        {activeJob ? activeJob.status : "Idle"}
                      </span>
                    </div>
                    {activeJob ? (
                      <p className="text-xs text-slate-300 leading-snug">
                        <span className="font-medium text-white">{activeJob.app}</span> — {activeJob.title}
                      </p>
                    ) : (
                      <p className="text-[11px] text-slate-400">No active background tool runs.</p>
                    )}
                  </div>

                  <div className="rounded-lg bg-[#080A0F]/85 border border-white/[0.07] p-3">
                    <div className="flex items-center justify-between gap-2 text-[11px] text-slate-400 mb-1">
                      <span className="inline-flex items-center gap-1.5 font-medium text-slate-200">
                        <MessageSquare className="w-3.5 h-3.5 text-violet-400" />
                        <span>
                          {latestConversation
                            ? `${latestConversation.contactName} · ${latestConversation.platform}`
                            : "Recent Message"}
                        </span>
                      </span>
                      {unreadThreads.length > 0 && (
                        <span className="font-mono tabular-nums text-[10px] text-amber-300">
                          {unreadThreads.length} unread
                        </span>
                      )}
                    </div>
                    {latestMsg ? (
                      <p className="text-xs text-slate-300 leading-snug line-clamp-2">
                        <span className="text-slate-400">{latestMsg.sender}: </span>
                        {latestMsg.text}
                      </p>
                    ) : (
                      <p className="text-[11px] text-slate-400">
                        No authorized conversation messages loaded yet.
                      </p>
                    )}
                  </div>

                  {userMemory.recentConversations.length > 0 && (
                    <div className="rounded-lg bg-[#080A0F]/85 border border-white/[0.07] p-3 flex items-center justify-between gap-3">
                      <div className="min-w-0">
                        <div className="text-[10.5px] font-medium text-slate-400 mb-0.5">
                          Recent NOVA Exchanges ({userMemory.recentConversations.length})
                        </div>
                        <p className="text-[11px] text-slate-300 line-clamp-2 leading-relaxed">
                          {userMemory.recentConversations[userMemory.recentConversations.length - 1]?.text}
                        </p>
                      </div>
                      <button
                        type="button"
                        onClick={() => setStageView("workspace")}
                        className="px-2.5 py-1 rounded-md bg-white/[0.06] hover:bg-white/[0.12] border border-white/10 text-[11px] text-slate-200 shrink-0 cursor-pointer"
                      >
                        Chat
                      </button>
                    </div>
                  )}
                </div>
              </NovaSurface>

              {/* Updates & Honest Runtime System Status */}
              <div className="flex flex-wrap items-center justify-between gap-2 px-1 text-[11px] text-slate-400 tabular-nums">
                <span className="inline-flex items-center gap-1.5">
                  <Layers className="w-3.5 h-3.5 text-sky-400" />
                  <span>
                    v{appVersion} · {isBrowserOnline ? "Network online" : "Offline"} ·{" "}
                    {privacyState.mode} mode · {userMemory.recentConversations.length} exchanges
                  </span>
                </span>
                <button
                  type="button"
                  onClick={() => onOpenWorkspaceTab("updates")}
                  className="inline-flex items-center gap-1 text-sky-300 hover:text-sky-200 cursor-pointer"
                >
                  <Download className="w-3 h-3" />
                  <span>Check Updates</span>
                </button>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* VIEW 2: AI WORKSPACE */}
      {stageView === "workspace" && (
        <NovaAiWorkspaceView
          messages={workspaceMessages}
          interactionState={interactionState}
          eyeState={liveEyeState}
          reducedMotion={reducedMotion}
          voiceActive={voiceActive}
          liveUserCaption={liveUserCaption}
          liveAssistantCaption={liveAssistantCaption}
          aiBusy={aiBusy}
          activeProvider={activeProvider}
          activeModel={activeModel}
          providers={providers}
          privacyState={privacyState}
          adaptiveRecommendation={adaptiveRecommendation}
          userDocuments={userDocuments}
          onSubmitPrompt={onSubmitPrompt}
          onCancelPrompt={onCancelPrompt}
          onToggleVoice={onToggleVoice}
          onAddDocument={(doc) => onAddUserDocument?.(doc)}
          onRemoveDocument={onRemoveUserDocument}
          onOpenProviders={() => onOpenWorkspaceTab("providers")}
        />
      )}

      {/* VIEW 3: TASK CENTER */}
      {stageView === "tasks" && (
        <NovaTaskCenterView
          activeTask={activeTask}
          history={taskHistory}
          scheduledTasks={scheduledTasks}
          onApprove={(hash) => onApproveTask?.(hash)}
          onDecline={(hash) => onDeclineTask?.(hash)}
          onPauseTask={() => onPauseTask?.()}
          onResumeTask={(taskId) => onResumeTask?.(taskId)}
          onCancelOrDismiss={() => onCancelOrDismissTask?.()}
          onDiscardTask={(taskId) => onDiscardTask?.(taskId)}
          onSelectHistoryTask={(rec) => onInspectTask?.(rec)}
          onRunGoal={onRunAutonomyGoal}
          onToggleSchedule={(id, enabled) => onToggleSchedule?.(id, enabled)}
          onRunScheduledNow={(item) => onRunScheduledNow?.(item)}
          onOpenScheduleManager={() => onOpenWorkspaceTab("tasks")}
        />
      )}

      {/* VIEW 4: MOBILE & CROSS-DEVICE EXPERIENCE */}
      {stageView === "mobile" && (
        <NovaMobileExperience
          interactionState={interactionState}
          voiceActive={voiceActive}
          aiBusy={aiBusy}
          liveUserCaption={liveUserCaption}
          liveAssistantCaption={liveAssistantCaption}
          messages={workspaceMessages}
          alerts={alerts}
          activityJobs={activityJobs}
          settings={settings}
          privacyState={privacyState}
          embeddedPreview={true}
          onSubmitPrompt={onSubmitPrompt}
          onCancelPrompt={onCancelPrompt}
          onToggleVoice={onToggleVoice}
          onTogglePhoneLink={() => onTogglePhoneLink?.()}
          onFindMyPhone={() => onFindMyPhone?.()}
          onRegeneratePhoneCode={() => onRegeneratePhoneCode?.()}
          onSetPrivacyScope={(scope, enabled) => onSetPrivacyScope?.(scope, enabled)}
          onMarkAlertDone={(alert) => onMarkAlertDone?.(alert)}
        />
      )}
    </div>
  );
};
