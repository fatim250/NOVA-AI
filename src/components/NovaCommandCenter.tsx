import React, { useState } from "react";
import {
  Activity,
  ArrowUpRight,
  Bot,
  Brain,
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
import type { AdaptiveWorkspaceRecommendation } from "../utils/novaCoreArchitecture";
import type { AutonomyTaskRecord } from "../utils/novaAutonomyEngine";
import type {
  AiProviderDescriptor,
  AiProviderId,
  PrivacyControlState,
  ProactiveSuggestion,
} from "../utils/novaPhase3Engine";
import type {
  ChatConversation,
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

interface NovaCommandCenterProps {
  appVersion: string;
  userMemory: UserMemoryProfile;
  settings: WindowsNotchSettings;
  privacyState: PrivacyControlState;
  adaptiveRecommendation: AdaptiveWorkspaceRecommendation;
  interactionState: "idle" | "listening" | "thinking" | "speaking";
  voiceActive: boolean;
  aiBusy: boolean;
  providers: AiProviderDescriptor[];
  activeProvider: AiProviderId;
  activeModel: string;
  activeTask: AutonomyTaskRecord | null;
  taskHistory: AutonomyTaskRecord[];
  proactiveSuggestions: ProactiveSuggestion[];
  conversations: ChatConversation[];
  activityJobs: TrackedActivityJob[];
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
}

function getGreeting(): string {
  const hour = new Date().getHours();
  if (hour < 12) return "Good morning";
  if (hour < 18) return "Good afternoon";
  return "Good evening";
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
  aiBusy,
  providers,
  activeProvider,
  activeModel,
  activeTask,
  taskHistory,
  proactiveSuggestions,
  conversations,
  activityJobs,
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
}) => {
  const [commandText, setCommandText] = useState("");

  const activeProviderMeta =
    providers.find((p) => p.id === activeProvider) ?? providers[0];
  const anyProviderConfigured = providers.some((p) => p.configured);
  const aiReady = Boolean(activeProviderMeta?.configured);

  const previewTask = activeTask ?? taskHistory[0] ?? null;
  const unreadThreads = conversations.filter((c) => c.unreadCount > 0);
  const latestConversation = unreadThreads[0] ?? conversations[0] ?? null;
  const latestMsg =
    latestConversation?.messages[latestConversation.messages.length - 1] ?? null;
  const activeJob =
    activityJobs.find((j) => j.status === "working") ?? activityJobs[0] ?? null;

  const workspaceShortcuts: Array<{
    tab: CommandCenterWorkspaceTab;
    label: string;
    icon: React.ReactNode;
  }> = [
    { tab: "dev_workspace", label: "Dev & Adaptive", icon: <Code2 className="w-3.5 h-3.5" /> },
    { tab: "messages", label: "Messages", icon: <MessageSquare className="w-3.5 h-3.5" /> },
    { tab: "tasks", label: "Autonomy & Schedule", icon: <Play className="w-3.5 h-3.5" /> },
    { tab: "memory", label: "Memory", icon: <Brain className="w-3.5 h-3.5" /> },
    { tab: "providers", label: "AI Providers", icon: <Cpu className="w-3.5 h-3.5" /> },
    { tab: "privacy", label: "Privacy", icon: <Shield className="w-3.5 h-3.5" /> },
    { tab: "updates", label: "Updates", icon: <Download className="w-3.5 h-3.5" /> },
    { tab: "settings", label: "Settings", icon: <Settings className="w-3.5 h-3.5" /> },
  ];

  const handleCommandSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const clean = commandText.trim();
    if (!clean || aiBusy) return;
    onSubmitPrompt(clean);
    setCommandText("");
  };

  return (
    <div className="p-5 md:p-7 space-y-5 nova-panel-enter">
      {/* Top Hero Row: Greeting, Live Status & AI Availability */}
      <div className="flex flex-col lg:flex-row lg:items-center lg:justify-between gap-4 pb-4 border-b border-white/[0.08]">
        <div className="space-y-1.5 min-w-0">
          <div className="flex flex-wrap items-center gap-2 text-[11px] text-slate-400 font-mono tabular-nums">
            <span className="text-sky-300 font-semibold">NOVA-AI</span>
            <span aria-hidden="true">·</span>
            <span>v{appVersion}</span>
            <span aria-hidden="true">·</span>
            <span>{adaptiveRecommendation.title}</span>
            <span aria-hidden="true">·</span>
            <span>{privacyState.mode} Mode</span>
          </div>
          <h1 className="text-2xl md:text-[28px] font-semibold tracking-tight text-white leading-tight">
            {getGreeting()}, {userMemory.name || "Operator"}.
          </h1>
          <p className="text-xs text-slate-300/90 max-w-2xl leading-relaxed">
            {adaptiveRecommendation.adaptationReason}
          </p>
        </div>

        {/* Unboxed Status & Readiness Readout */}
        <div className="flex flex-wrap items-center gap-3 shrink-0">
          <button
            type="button"
            onClick={() => onOpenWorkspaceTab("providers")}
            className="text-left rounded-xl bg-[#111520] hover:bg-[#171D2B] border border-white/[0.09] px-3.5 py-2 transition-colors cursor-pointer"
          >
            <div className="flex items-center gap-2 text-[11px] font-medium text-slate-200 whitespace-nowrap">
              <span
                className={`w-2 h-2 rounded-full ${
                  aiReady
                    ? "bg-emerald-400"
                    : anyProviderConfigured
                    ? "bg-amber-400"
                    : "bg-slate-500"
                }`}
              />
              <span>
                {activeProviderMeta?.label ?? activeProvider} ·{" "}
                <span className="font-mono text-sky-300">{activeModel}</span>
              </span>
            </div>
            <div className="text-[10.5px] text-slate-400 mt-0.5 whitespace-nowrap">
              {aiReady
                ? "AI online · Server-proxied"
                : "Offline fallback · Configure provider in Secrets"}
            </div>
          </button>

          <div className="rounded-xl bg-[#111520] border border-white/[0.09] px-3.5 py-2">
            <div className="flex items-center gap-2 text-[11px] font-medium text-slate-200 whitespace-nowrap">
              <span
                className={`w-2 h-2 rounded-full ${
                  interactionState === "thinking"
                    ? "bg-amber-400"
                    : interactionState === "speaking"
                    ? "bg-emerald-400"
                    : interactionState === "listening"
                    ? "bg-sky-400"
                    : "bg-violet-400"
                }`}
              />
              <span>NOVA {formatInteractionLabel(interactionState)}</span>
            </div>
            <div className="text-[10.5px] text-slate-400 mt-0.5 tabular-nums whitespace-nowrap">
              Voice {settings.geminiVoiceName} · {privacyState.captureActive ? "Window Capture On" : "Zero Disk Capture"}
            </div>
          </div>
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
          placeholder='Command NOVA — e.g. "Prepare my development environment", "Who last messaged me?", "Organize my Downloads"...'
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

      {/* Primary Workspace & Feature Navigation Strip */}
      <div className="flex items-center gap-1.5 overflow-x-auto pb-1">
        {workspaceShortcuts.map((item) => (
          <button
            key={item.tab}
            type="button"
            onClick={() => onOpenWorkspaceTab(item.tab)}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-[#111520]/80 hover:bg-[#171D2B] border border-white/[0.08] hover:border-sky-400/35 text-[11.5px] font-medium text-slate-300 hover:text-white transition-colors whitespace-nowrap shrink-0 cursor-pointer"
          >
            <span className="text-sky-300">{item.icon}</span>
            <span>{item.label}</span>
          </button>
        ))}
        <button
          type="button"
          onClick={onOpenNativeArchitecture}
          className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-[#111520]/80 hover:bg-[#171D2B] border border-white/[0.08] hover:border-violet-400/35 text-[11.5px] font-medium text-slate-300 hover:text-white transition-colors whitespace-nowrap shrink-0 cursor-pointer"
        >
          <Code2 className="w-3.5 h-3.5 text-violet-300" />
          <span>WPF C# Source</span>
        </button>
      </div>

      {/* Main Two-Column Environment */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        {/* Left Column: Quick Actions, Active Task Preview & Contextual Suggestions */}
        <div className="lg:col-span-7 space-y-5">
          {/* Quick Actions */}
          <div className="space-y-3">
            <NovaSectionHeader
              eyebrow="Command Deck"
              title="Quick Actions"
              subtitle="Direct access to NOVA workflows, notch controls, and system intelligence."
              action={
                <button
                  type="button"
                  onClick={() => onOpenWorkspaceTab("privacy")}
                  className="text-[11px] font-medium text-sky-300 hover:text-sky-200 inline-flex items-center gap-1 whitespace-nowrap cursor-pointer"
                >
                  <span>Open NOVA Workspace</span>
                  <ArrowUpRight className="w-3.5 h-3.5" />
                </button>
              }
            />
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
              <NovaActionTile
                icon={<PanelTop className="w-3.5 h-3.5" />}
                label="Expand Notch"
                description="Reveal all 9 signature controls: Media, Apps, Shelf, Chats, Activity, and To-do."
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
                icon={<Layers className="w-3.5 h-3.5" />}
                label="Adaptive Intelligence"
                description={`Currently in ${adaptiveRecommendation.title}. Inspect triggers or pin mode manually.`}
                onClick={() => onOpenWorkspaceTab("dev_workspace")}
              />
              <NovaActionTile
                icon={<SlidersHorizontal className="w-3.5 h-3.5" />}
                label="Settings & Personalization"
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
                  onClick={() => onOpenWorkspaceTab("tasks")}
                  className="text-[11px] font-medium text-slate-300 hover:text-white inline-flex items-center gap-1 whitespace-nowrap cursor-pointer"
                >
                  <span>Schedule &amp; History</span>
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
                        onClick={() => onInspectTask(previewTask)}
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
                  Suggested actions for <span className="text-slate-200 font-medium">{adaptiveRecommendation.title}</span>:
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

        {/* Right Column: Live Scratchpad + Recent Activity & Messages */}
        <div className="lg:col-span-5 space-y-5">
          {/* Interactive Writing Scratchpad for Ctrl+Shift+G & Undo */}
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
              <button
                type="button"
                onClick={onFixDraft}
                className="px-3 py-1 rounded-md bg-emerald-500/18 hover:bg-emerald-500/28 border border-emerald-400/35 text-[11px] font-medium text-emerald-100 transition-colors whitespace-nowrap cursor-pointer"
              >
                Polish Draft
              </button>
            </div>
          </NovaSurface>

          {/* Recent Activity & Conversations */}
          <NovaSurface className="p-4 space-y-3">
            <NovaSectionHeader
              eyebrow="Live Workspace Feed"
              title="Recent Activity & Messages"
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
              {/* Foreground Tool Activity */}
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

              {/* Latest Conversation Thread */}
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

              {/* Recent Memory / Exchange */}
              {userMemory.recentConversations.length > 0 && (
                <div className="rounded-lg bg-[#080A0F]/85 border border-white/[0.07] p-3">
                  <div className="text-[10.5px] font-medium text-slate-400 mb-1">
                    Last NOVA Exchange
                  </div>
                  <p className="text-[11px] text-slate-300 line-clamp-2 leading-relaxed">
                    {userMemory.recentConversations[userMemory.recentConversations.length - 1]?.text}
                  </p>
                </div>
              )}
            </div>
          </NovaSurface>
        </div>
      </div>
    </div>
  );
};
