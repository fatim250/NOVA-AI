import React, { useEffect, useState } from "react";
import { AnimatePresence, motion } from "motion/react";
import {
  Activity,
  AppWindow,
  Battery,
  BatteryCharging,
  Bell,
  Check,
  CheckSquare,
  ChevronUp,
  Cloud,
  Copy,
  Edit3,
  FolderKanban,
  Globe,
  Loader2,
  MessageSquare,
  Mic,
  MicOff,
  Minimize2,
  Music2,
  Pause,
  Play,
  RefreshCw,
  Search,
  Send,
  SkipBack,
  SkipForward,
  SlidersHorizontal,
  Sparkles,
  Sun,
  Undo2,
  Usb,
  Volume2,
  VolumeX,
  Wifi,
  WifiOff,
  X,
} from "lucide-react";
import { JangoCompanion } from "./JangoCompanion";
import { NovaOrb } from "./nova-ui/NovaOrb";
import {
  AppsTabView,
  ControlTabView,
  MediaTabView,
  ShelfTabView,
} from "./WindowsNotchTabs";
import {
  ActivityTabView,
  AlertsTabView,
  ChatsTabView,
  SearchTabView,
  TodoTabView,
} from "./WindowsNotchTabsSecondary";
import {
  isDecemberMonth,
  type LocalWeatherSnapshot,
} from "../utils/weatherAndChristmas";
import {
  detectInlineTypos,
  getContextActionsForApp,
  type AuditLogEntry,
  type ContextQuickAction,
  type WritingTone,
} from "../utils/writingAndCopilot";
import type { AdaptiveModeId } from "../utils/novaCoreArchitecture";
import type {
  BrowserCopilotCardState,
  ChatConversation,
  DesktopWindowApp,
  DropletAlertItem,
  JangoMood,
  MediaTrackItem,
  NotchState,
  NotchTabId,
  PendingChatConfirmation,
  PowerCountdownState,
  ShelfEntry,
  TodoTaskItem,
  TrackedActivityJob,
  UserMemoryProfile,
  WindowsNotchSettings,
  WritingCorrectionCardState,
} from "../types/windowsNotch";

interface WindowsNotchIslandProps {
  notchState: NotchState;
  activeTab: NotchTabId;
  jangoMood: JangoMood;
  speechBubble: string;
  onDismissBubble: () => void;
  onSelectTab: (tab: NotchTabId) => void;
  onHoverEnter: () => void;
  onHoverLeave: () => void;
  onToggleExpand: () => void;
  onCollapse: () => void;
  onMinimizeToDroplet?: () => void;
  onPokeJango: () => void;
  onDoubleClickJango: () => void;
  onHoverJango: (hovering: boolean) => void;
  onDropFilesOntoPill: (entries: ShelfEntry[]) => void;

  // Media
  currentTrack: MediaTrackItem;
  allTracks: MediaTrackItem[];
  queue: MediaTrackItem[];
  isPlaying: boolean;
  progressSec: number;
  liveCaptionLine: string;
  onTogglePlay: () => void;
  onPrevTrack: () => void;
  onNextTrack: () => void;
  onSeekTrack: (sec: number) => void;
  onPlayTrack: (track: MediaTrackItem) => void;
  onAddToQueue: (track: MediaTrackItem) => void;
  onRemoveFromQueue: (id: string) => void;

  // Apps
  apps: DesktopWindowApp[];
  onFocusApp: (id: string) => void;
  onCloseApp: (id: string) => void;
  onRefreshApps: () => void;

  // Shelf
  shelfItems: ShelfEntry[];
  onAddShelfItems: (entries: ShelfEntry[]) => void;
  onOpenShelfItem: (item: ShelfEntry) => void;
  onRevealShelfItem: (item: ShelfEntry) => void;
  onRemoveShelfItem: (id: string) => void;

  // Control
  settings: WindowsNotchSettings;
  localWeather: LocalWeatherSnapshot;
  userMemory: UserMemoryProfile;
  powerCountdown: PowerCountdownState | null;
  clapLevel: number;
  clapListening: boolean;
  updateStatus: string;
  usbDeviceConnected: boolean;
  onUpdateSettings: (patch: Partial<WindowsNotchSettings>) => void;
  onLockPc: () => void;
  onSleepPc: () => void;
  onStartCountdown: (action: "restart" | "shutdown") => void;
  onCancelCountdown: () => void;
  onStartBreakNow: () => void;
  onOpenPrivacyScreen: () => void;
  onSimulateGesture: (gesture: "fist" | "palm" | "hold_cancel") => void;
  onSimulateClaps: (count: 2 | 3 | 4) => void;
  onCheckUpdates: () => void;
  onToggleWatchScreen: () => void;
  onFindMyPhone: () => void;
  onSendToPhone: (kind: "link" | "file", value: string) => void;
  onTogglePhoneLink: () => void;
  onRegeneratePhoneCode: () => void;
  onForgetConversations: () => void;
  onTriggerProactiveChat: () => void;

  // Chats
  conversations: ChatConversation[];
  pendingChatConfirm: PendingChatConfirmation | null;
  onConfirmPendingChat: () => void;
  onCancelPendingChat: () => void;
  onSendChatReply: (conversationId: string, text: string) => void;
  onMarkChatRead: (conversationId: string) => void;
  onOpenMessengerApp: (platform: string) => void;

  // Activity
  activityJobs: TrackedActivityJob[];
  onCompleteActivityJob: (id: string) => void;
  onOpenActivityApp: (appName: string) => void;
  onStartDemoJob: () => void;

  // Alerts
  alerts: DropletAlertItem[];
  onClearAllAlerts: () => void;
  onMarkAlertDone: (alert: DropletAlertItem) => void;
  onSnoozeAlert: (alert: DropletAlertItem) => void;
  onOpenAlertApp: (alert: DropletAlertItem) => void;
  onTriggerSystemEvent: (kind: "usb" | "battery" | "wifi" | "chat") => void;

  // Todos
  todos: TodoTaskItem[];
  onAddTodo: (rawInput: string, preset?: "15m" | "1h" | "tonight" | "tomorrow") => void;
  onToggleTodo: (id: string) => void;
  onDeleteTodo: (id: string) => void;
  onTriggerTodoReminder: (todo: TodoTaskItem) => void;
  onDiscussDueWithAi: () => void;

  // Voice & AI
  voiceStatus: "connecting" | "live" | "speaking" | "disconnected";
  liveUserCaption: string;
  liveAssistantCaption: string;
  aiBusy: boolean;
  onToggleVoiceLive: () => void;
  onSubmitAssistantPrompt: (prompt: string) => void;
  onCancelAiRequest?: () => void;

  // v4.3 Signature Interaction & Adaptive Workspace State
  novaInteractionState?: "idle" | "listening" | "thinking" | "speaking";
  adaptiveModeId?: AdaptiveModeId;
  adaptiveModeLabel?: string;
  adaptiveModeReason?: string;
  activeTaskSummary?: string | null;

  // v3.8.0: Writing Copilot, Browser & Chat Copilot, Context Bar & Smart Undo
  writingFixCard: WritingCorrectionCardState | null;
  onChangeWritingTone: (tone: WritingTone) => void;
  onAcceptWritingFix: () => void;
  onCopyWritingFix: () => void;
  onDismissWritingFix: () => void;

  browserCopilotCard: BrowserCopilotCardState | null;
  onSelectCopilotSuggestion: (text: string, style: string) => void;
  onEditCopilotDraft: (text: string) => void;
  onToggleCopilotEditing: () => void;
  onRegenerateCopilot: () => void;
  onApproveSendCopilot: () => void;
  onCancelCopilot: () => void;

  auditLog: AuditLogEntry[];
  latestUndoable: AuditLogEntry | null;
  onUndoLastAction: () => void;
  onRunContextAction: (action: ContextQuickAction) => void;
}

const TABS: Array<{ id: NotchTabId; label: string; icon: React.ComponentType<{ className?: string }> }> = [
  { id: "media", label: "Media", icon: Music2 },
  { id: "apps", label: "Apps", icon: AppWindow },
  { id: "shelf", label: "Shelf", icon: FolderKanban },
  { id: "control", label: "Control", icon: SlidersHorizontal },
  { id: "chats", label: "Chats", icon: MessageSquare },
  { id: "search", label: "Search", icon: Search },
  { id: "activity", label: "Activity", icon: Activity },
  { id: "alerts", label: "Alerts", icon: Bell },
  { id: "todo", label: "To-do", icon: CheckSquare },
];

export const WindowsNotchIsland: React.FC<WindowsNotchIslandProps> = (props) => {
  const {
    notchState,
    activeTab,
    jangoMood,
    speechBubble,
    onDismissBubble,
    onSelectTab,
    onHoverEnter,
    onHoverLeave,
    onToggleExpand,
    onCollapse,
    onPokeJango,
    onDoubleClickJango,
    onHoverJango,
    onDropFilesOntoPill,
    currentTrack,
    allTracks,
    queue,
    isPlaying,
    progressSec,
    liveCaptionLine,
    settings,
    powerCountdown,
    activityJobs,
    conversations,
    alerts,
    todos,
    voiceStatus,
    liveUserCaption,
    liveAssistantCaption,
    aiBusy,
    pendingChatConfirm,
    usbDeviceConnected,
  } = props;

  const [clockText, setClockText] = useState(() =>
    new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
  );
  const [commandInput, setCommandInput] = useState("");
  const [pillDragOver, setPillDragOver] = useState(false);

  useEffect(() => {
    const id = window.setInterval(() => {
      setClockText(
        new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
      );
    }, 15_000);
    return () => clearInterval(id);
  }, []);

  if (notchState === "hidden") {
    return null;
  }

  const isDroplet = notchState === "droplet";
  const isExpanded = notchState === "expanded";
  const isPeek = notchState === "peek";

  const interactionState: "idle" | "listening" | "thinking" | "speaking" =
    props.novaInteractionState ??
    (voiceStatus === "speaking"
      ? "speaking"
      : aiBusy
      ? "thinking"
      : voiceStatus !== "disconnected"
      ? "listening"
      : "idle");

  const adaptiveModeAccentBorder =
    interactionState === "speaking"
      ? "border-emerald-400/50"
      : interactionState === "listening"
      ? "border-sky-400/55"
      : interactionState === "thinking"
      ? "border-amber-400/50"
      : props.adaptiveModeId === "privacy_lockdown"
      ? "border-rose-400/40"
      : props.adaptiveModeId === "focus"
      ? "border-emerald-400/35"
      : props.adaptiveModeId === "coding"
      ? "border-sky-400/35"
      : props.adaptiveModeId === "communication"
      ? "border-violet-400/35"
      : props.adaptiveModeId === "study"
      ? "border-amber-400/35"
      : props.adaptiveModeId === "media"
      ? "border-cyan-400/35"
      : "border-white/14";

  const activeWorkingJob = activityJobs.find((j) => j.status === "working") ?? null;
  const focusedApp = props.apps.find((a) => a.isFocused) ?? props.apps[0] ?? null;
  const contextActions = getContextActionsForApp(
    focusedApp?.name ?? "Desktop",
    focusedApp?.windowTitle ?? ""
  );
  const inlineTypoResult = detectInlineTypos(commandInput);
  const unreadChats = conversations.reduce((sum, c) => sum + c.unreadCount, 0);
  const unreadAlerts = alerts.filter((a) => a.unread).length;
  const openTodos = todos.filter((t) => !t.completed).length;

  // Current karaoke lyric line for compact pill
  let currentLyric = currentTrack.lyrics[0]?.text ?? "";
  for (const line of currentTrack.lyrics) {
    if (progressSec >= line.timeSec) currentLyric = line.text;
  }

  const handlePillDrop = (e: React.DragEvent) => {
    e.preventDefault();
    setPillDragOver(false);
    const nowLabel = new Date().toLocaleTimeString([], {
      hour: "2-digit",
      minute: "2-digit",
    });
    const entries: ShelfEntry[] = [];
    if (e.dataTransfer.files && e.dataTransfer.files.length > 0) {
      Array.from(e.dataTransfer.files).forEach((file, idx) => {
        const kb = Math.max(1, Math.round(file.size / 1024));
        entries.push({
          id: `shelf-drop-${Date.now()}-${idx}`,
          kind: file.type === "" && file.size === 0 ? "folder" : "file",
          name: file.name,
          pathOrContent: `C:\\Users\\Demo\\Desktop\\${file.name}`,
          sizeLabel: kb >= 1024 ? `${(kb / 1024).toFixed(1)} MB` : `${kb} KB`,
          addedAt: `Today · ${nowLabel}`,
        });
      });
    } else {
      const text = e.dataTransfer.getData("text/plain").trim();
      if (text) {
        entries.push({
          id: `shelf-drop-${Date.now()}`,
          kind: "text",
          name: text.length > 26 ? `${text.slice(0, 26)}...` : text,
          pathOrContent: text,
          sizeLabel: `${text.length} chars`,
          addedAt: `Today · ${nowLabel}`,
        });
      }
    }
    if (entries.length > 0) {
      onDropFilesOntoPill(entries);
    }
  };

  return (
    <div className="flex flex-col items-center w-full pointer-events-none select-none z-40">
      {/* Main Liquid Droplet -> Smoked Frosted-Glass Pill -> Expanded Panel */}
      <motion.div
        layout
        onMouseEnter={onHoverEnter}
        onMouseLeave={onHoverLeave}
        onDragOver={(e) => {
          e.preventDefault();
          setPillDragOver(true);
        }}
        onDragLeave={() => setPillDragOver(false)}
        onDrop={handlePillDrop}
        initial={{ width: 34, height: 34, borderRadius: 999, y: -14, opacity: 0.7 }}
        animate={
          isDroplet
            ? { width: 38, height: 38, borderRadius: 999, y: 0, opacity: 1 }
            : isExpanded
            ? { width: "min(94vw, 760px)", height: "auto", borderRadius: 28, y: 0, opacity: 1 }
            : isPeek
            ? { width: "min(92vw, 548px)", height: 64, borderRadius: 32, y: 0, opacity: 1 }
            : { width: "min(92vw, 492px)", height: 58, borderRadius: 29, y: 0, opacity: 1 }
        }
        transition={{
          duration: 0.34,
          ease: [0.16, 1, 0.3, 1],
        }}
        className={`pointer-events-auto relative overflow-hidden nova-notch-aura backdrop-blur-2xl border transition-colors ${
          pillDragOver
            ? "border-sky-400/80 ring-2 ring-sky-400/30"
            : adaptiveModeAccentBorder
        }`}
      >
        {isDroplet ? (
          <div className="w-full h-full flex items-center justify-center">
            <NovaOrb state={interactionState} size="xs" />
          </div>
        ) : (
          <div className="flex flex-col">
            {/* TOP SIGNATURE PILL ROW: Left Jango Eyes | Center Lyric + Mirrored Waveform | Right NOVA Orb */}
            <div
              onClick={() => {
                if (!isExpanded) onToggleExpand();
              }}
              role="button"
              tabIndex={0}
              onKeyDown={(e) => {
                if (e.key === "Enter" || e.key === " ") {
                  e.preventDefault();
                  onToggleExpand();
                }
              }}
              className={`flex items-center justify-between gap-3 px-3.5 cursor-pointer ${
                isExpanded ? "h-[54px] border-b border-white/10" : isPeek ? "h-[64px]" : "h-[58px]"
              }`}
            >
              {/* Left: Luminous Jango Companion Eyes */}
              <div
                onClick={(e) => e.stopPropagation()}
                className="shrink-0 flex items-center gap-2"
              >
                <div className="rounded-2xl bg-[#05070B]/95 border border-white/[0.12] px-1.5 py-0.5 flex items-center justify-center shadow-[inset_0_1px_0_rgba(255,255,255,0.12)]">
                  <JangoCompanion
                    mood={jangoMood}
                    size={isPeek ? 36 : 32}
                    isPlayingMusic={isPlaying}
                    isSpeaking={voiceStatus === "speaking"}
                    gpuAccelerated={settings.gpuAcceleratedJango}
                    wearSantaHat={settings.christmasSceneEnabled && isDecemberMonth()}
                    onPoke={onPokeJango}
                    onDoubleClickLove={onDoubleClickJango}
                    onHoverChange={onHoverJango}
                  />
                </div>
              </div>

              {/* Center: Live Lyric / Status + Symmetrical Neon Waveform (Signature Notch Reference) */}
              <div className="min-w-0 flex-1 flex flex-col items-center justify-center text-center px-1">
                {pillDragOver ? (
                  <p className="text-xs font-medium text-sky-300 truncate max-w-full">
                    Drop to pin directly onto Shelf
                  </p>
                ) : powerCountdown ? (
                  <p className="text-xs font-semibold text-amber-200 truncate max-w-full font-mono tabular-nums">
                    {powerCountdown.action === "restart" ? "Restart" : "Shutdown"} in{" "}
                    {powerCountdown.secondsLeft}s · Click to cancel
                  </p>
                ) : interactionState === "thinking" ? (
                  <div className="flex items-center gap-1.5 min-w-0 max-w-full">
                    <Loader2 className="w-3.5 h-3.5 text-violet-300 animate-spin shrink-0" />
                    <p className="text-xs font-medium text-violet-200 truncate">
                      Thinking · Analyzing request...
                    </p>
                  </div>
                ) : interactionState === "speaking" || interactionState === "listening" ? (
                  <p className="text-xs font-medium text-sky-100 truncate max-w-full">
                    {interactionState === "speaking"
                      ? liveAssistantCaption || `NOVA (${settings.geminiVoiceName || "Kore"})`
                      : liveUserCaption || liveAssistantCaption || "Listening..."}
                  </p>
                ) : isPlaying ? (
                  <p className="text-[11.5px] font-medium text-slate-100 truncate max-w-full">
                    🎵 {currentLyric || `${currentTrack.title} · ${currentTrack.artist}`}
                  </p>
                ) : activeWorkingJob ? (
                  <p className="text-[11.5px] font-medium text-white truncate max-w-full">
                    {activeWorkingJob.app} · <span className="text-slate-300 font-normal">{activeWorkingJob.title}</span>
                  </p>
                ) : props.activeTaskSummary ? (
                  <p className="text-[11.5px] font-medium text-sky-200 truncate max-w-full" title={props.activeTaskSummary}>
                    Task · {props.activeTaskSummary}
                  </p>
                ) : (
                  <p className="text-[11.5px] font-medium text-slate-100 truncate max-w-full" title={props.adaptiveModeReason || "NOVA Adaptive Workspace"}>
                    🎵 {currentLyric || `${currentTrack.title} · NOVA ${props.adaptiveModeLabel || "Ready"}`}
                  </p>
                )}

                {/* Symmetrical Cyan-Indigo-Violet Mirrored Equalizer Waveform */}
                <div
                  className="flex items-center justify-center gap-[2.5px] h-3.5 mt-1"
                  aria-label={
                    interactionState === "speaking"
                      ? "NOVA speaking waveform"
                      : interactionState === "listening"
                      ? "NOVA listening waveform"
                      : "NOVA audio waveform"
                  }
                >
                  {[
                    { h: "h-1.5", wave: "nova-wave-1", color: "bg-sky-400" },
                    { h: "h-2.5", wave: "nova-wave-2", color: "bg-cyan-300" },
                    { h: "h-3.5", wave: "nova-wave-3", color: "bg-sky-300" },
                    { h: "h-2", wave: "nova-wave-4", color: "bg-indigo-300" },
                    { h: "h-3.5", wave: "nova-wave-2", color: "bg-sky-400" },
                    { h: "h-2.5", wave: "nova-wave-5", color: "bg-violet-300" },
                    { h: "h-3.5", wave: "nova-wave-3", color: "bg-cyan-300" },
                    { h: "h-2", wave: "nova-wave-1", color: "bg-indigo-400" },
                    { h: "h-3", wave: "nova-wave-4", color: "bg-violet-400" },
                    { h: "h-2", wave: "nova-wave-2", color: "bg-purple-300" },
                    { h: "h-1.5", wave: "nova-wave-5", color: "bg-violet-400" },
                  ].map((bar, idx) => {
                    const activeAnim =
                      isPlaying ||
                      interactionState === "listening" ||
                      interactionState === "speaking" ||
                      interactionState === "thinking";
                    return (
                      <span
                        key={idx}
                        className={`w-[2px] ${bar.h} rounded-full ${bar.color} ${
                          activeAnim ? bar.wave : "opacity-45"
                        }`}
                      />
                    );
                  })}
                </div>
              </div>

              {/* Right: Quick Controls + Right-Anchored Luminous NOVA AI Orb */}
              <div className="flex items-center gap-2 shrink-0 text-slate-300">
                <span className="hidden md:inline text-[11px] font-mono tabular-nums text-slate-300">
                  {clockText}
                </span>

                <button
                  type="button"
                  onClick={(e) => {
                    e.stopPropagation();
                    props.onToggleVoiceLive();
                  }}
                  title={
                    voiceStatus !== "disconnected"
                      ? "Stop Talk with the Notch (Ctrl+Alt+T or 4 claps)"
                      : "Talk with the Notch · Gemini Live (Ctrl+Alt+T or 4 claps)"
                  }
                  aria-label={voiceStatus !== "disconnected" ? "Stop Gemini Live" : "Talk with the Notch"}
                  className={`p-1.5 rounded-xl border transition-colors cursor-pointer ${
                    voiceStatus === "speaking"
                      ? "bg-emerald-500/25 border-emerald-400/50 text-emerald-200 animate-pulse"
                      : voiceStatus !== "disconnected"
                      ? "bg-rose-500/25 border-rose-400/50 text-rose-200"
                      : "bg-white/[0.06] hover:bg-white/14 border-white/10 text-sky-200"
                  }`}
                >
                  {voiceStatus !== "disconnected" ? (
                    <MicOff className="w-3.5 h-3.5" />
                  ) : (
                    <Mic className="w-3.5 h-3.5" />
                  )}
                </button>

                {isExpanded && (
                  <div className="flex items-center gap-1">
                    <button
                      type="button"
                      onClick={(e) => {
                        e.stopPropagation();
                        onCollapse();
                      }}
                      title="Minimize to compact bar"
                      aria-label="Minimize NOVA island"
                      className="p-1.5 rounded-xl bg-white/[0.06] hover:bg-white/14 text-slate-300 transition-colors cursor-pointer"
                    >
                      <Minimize2 className="w-3.5 h-3.5" />
                    </button>
                    {props.onMinimizeToDroplet && (
                      <button
                        type="button"
                        onClick={(e) => {
                          e.stopPropagation();
                          props.onMinimizeToDroplet?.();
                        }}
                        title="Close to ambient droplet"
                        aria-label="Close NOVA island to droplet"
                        className="p-1.5 rounded-xl bg-white/[0.06] hover:bg-rose-500/20 hover:text-rose-200 text-slate-300 transition-colors cursor-pointer"
                      >
                        <X className="w-3.5 h-3.5" />
                      </button>
                    )}
                  </div>
                )}

                {/* Right-anchored Frosted Housing + Glowing NOVA AI Orb */}
                <div
                  onClick={(e) => {
                    e.stopPropagation();
                    onToggleExpand();
                  }}
                  className="rounded-2xl bg-white/[0.06] border border-white/[0.14] p-1 flex items-center justify-center shadow-[0_0_18px_rgba(139,92,246,0.28)] cursor-pointer"
                >
                  <NovaOrb
                    state={interactionState}
                    size="sm"
                    onClick={onToggleExpand}
                    title={`NOVA · ${interactionState}`}
                  />
                </div>
              </div>
            </div>

            {/* EXPANDED CONTROL PANEL */}
            <AnimatePresence initial={false}>
              {isExpanded && (
                <motion.div
                  initial={{ opacity: 0 }}
                  animate={{ opacity: 1 }}
                  exit={{ opacity: 0 }}
                  transition={{ duration: 0.18 }}
                  className="px-4 pt-3 pb-4 space-y-3"
                >
                  {/* Signature Atmospheric Weather + Media Card (Desktop Monitor Reference) */}
                  <div className="rounded-2xl overflow-hidden nova-weather-sky-banner border border-white/[0.16] px-4 py-3 shadow-[inset_0_1px_0_rgba(255,255,255,0.28)] flex flex-col sm:flex-row sm:items-center justify-between gap-3">
                    {/* Left: Live Local Weather */}
                    <div className="flex items-center gap-2.5 shrink-0">
                      <div className="w-9 h-9 rounded-full bg-amber-300/20 border border-amber-200/35 flex items-center justify-center">
                        {props.localWeather.kind === "clear" ? (
                          <Sun className="w-5 h-5 text-amber-200" />
                        ) : (
                          <Cloud className="w-5 h-5 text-sky-100" />
                        )}
                      </div>
                      <div>
                        <div className="flex items-baseline gap-1.5">
                          <span className="text-xl font-semibold text-white tracking-tight font-mono tabular-nums">
                            {Math.round((props.localWeather.temperatureC * 9) / 5 + 32)}°
                          </span>
                          <span className="text-xs font-medium text-sky-100/90">
                            {props.localWeather.conditionLabel}
                          </span>
                        </div>
                        <div className="text-[10.5px] text-slate-200/75 truncate max-w-[140px]">
                          {props.localWeather.locationName} · {settings.batteryPercent}% Battery
                        </div>
                      </div>
                    </div>

                    {/* Center: Scrubbing Track Line + Crisp White Transport Controls */}
                    <div className="flex-1 min-w-0 flex flex-col items-center gap-1.5">
                      <div className="w-full max-w-[260px]">
                        <div className="h-[3px] w-full rounded-full bg-white/25 overflow-hidden relative">
                          <div
                            className="h-full rounded-full bg-white transition-all"
                            style={{
                              width: `${Math.min(
                                100,
                                Math.max(
                                  6,
                                  Math.round(
                                    (progressSec / Math.max(1, currentTrack.durationSec)) * 100
                                  )
                                )
                              )}%`,
                            }}
                          />
                        </div>
                      </div>
                      <div className="flex items-center gap-3">
                        <button
                          type="button"
                          onClick={props.onPrevTrack}
                          aria-label="Previous track"
                          className="p-1.5 rounded-lg text-white/85 hover:text-white hover:bg-white/15 transition-colors cursor-pointer"
                        >
                          <SkipBack className="w-4 h-4 fill-current" />
                        </button>
                        <button
                          type="button"
                          onClick={props.onTogglePlay}
                          aria-label={isPlaying ? "Pause" : "Play"}
                          className="p-2 rounded-full bg-white/18 hover:bg-white/28 border border-white/25 text-white transition-colors cursor-pointer"
                        >
                          {isPlaying ? (
                            <Pause className="w-4 h-4 fill-current" />
                          ) : (
                            <Play className="w-4 h-4 fill-current" />
                          )}
                        </button>
                        <button
                          type="button"
                          onClick={props.onNextTrack}
                          aria-label="Next track"
                          className="p-1.5 rounded-lg text-white/85 hover:text-white hover:bg-white/15 transition-colors cursor-pointer"
                        >
                          <SkipForward className="w-4 h-4 fill-current" />
                        </button>
                      </div>
                    </div>

                    {/* Right: Mirrored Symmetric Audio Waveform Bars */}
                    <div className="hidden sm:flex items-center justify-end gap-[2.5px] h-7 shrink-0 px-1" aria-hidden="true">
                      {[
                        "h-2 nova-wave-1",
                        "h-4 nova-wave-2",
                        "h-6 nova-wave-3",
                        "h-3 nova-wave-4",
                        "h-7 nova-wave-2",
                        "h-5 nova-wave-5",
                        "h-6 nova-wave-3",
                        "h-3 nova-wave-1",
                        "h-5 nova-wave-4",
                        "h-2.5 nova-wave-5",
                      ].map((cls, idx) => (
                        <span
                          key={idx}
                          className={`w-[2.5px] rounded-full bg-white/85 ${
                            isPlaying || interactionState !== "idle" ? cls : "h-2 opacity-45"
                          }`}
                        />
                      ))}
                    </div>
                  </div>
                  {/* NOVA Conversation & Task Preview Strip */}
                  {(speechBubble || liveAssistantCaption || liveUserCaption || props.activeTaskSummary) && (
                    <div className="rounded-xl bg-[#0D111A]/90 border border-white/[0.08] px-3 py-2 flex items-center justify-between gap-3 text-xs">
                      <div className="min-w-0 flex items-center gap-2">
                        <span className="font-mono text-[10px] uppercase tracking-wider text-sky-300 shrink-0">
                          {interactionState}
                        </span>
                        <span className="text-slate-200 truncate">
                          {liveAssistantCaption ||
                            liveUserCaption ||
                            speechBubble ||
                            props.activeTaskSummary}
                        </span>
                      </div>
                      {speechBubble && (
                        <button
                          type="button"
                          onClick={onDismissBubble}
                          className="text-[10.5px] text-slate-400 hover:text-white shrink-0 cursor-pointer"
                        >
                          Clear
                        </button>
                      )}
                    </div>
                  )}

                  {/* 9-Tab Single-Row Navigation */}
                  <div className="flex items-center gap-1 overflow-x-auto pb-0.5">
                    {TABS.map((tab) => {
                      const Icon = tab.icon;
                      const active = activeTab === tab.id;
                      const count =
                        tab.id === "chats"
                          ? unreadChats
                          : tab.id === "alerts"
                          ? unreadAlerts
                          : tab.id === "todo"
                          ? openTodos
                          : 0;
                      return (
                        <button
                          key={tab.id}
                          type="button"
                          onClick={() => onSelectTab(tab.id)}
                          className={`px-2.5 py-1.5 rounded-xl text-[11px] flex items-center gap-1.5 whitespace-nowrap shrink-0 transition-colors ${
                            active
                              ? "bg-sky-500/20 text-white font-semibold border border-sky-400/35"
                              : "text-slate-400 hover:text-slate-200 hover:bg-white/[0.06] border border-transparent"
                          }`}
                        >
                          <Icon className="w-3.5 h-3.5 shrink-0" />
                          <span>{tab.label}</span>
                          {count > 0 && (
                            <span className="font-mono tabular-nums text-[10px] text-sky-300">
                              {count}
                            </span>
                          )}
                        </button>
                      );
                    })}
                  </div>

                  {/* Active Tab Viewport */}
                  <div className="min-h-[218px]">
                    {activeTab === "media" && (
                      <MediaTabView
                        track={currentTrack}
                        isPlaying={isPlaying}
                        progressSec={progressSec}
                        liveCaptionsEnabled={settings.liveCaptionsEnabled}
                        captionLine={liveCaptionLine}
                        queueCount={queue.length}
                        onTogglePlay={props.onTogglePlay}
                        onPrev={props.onPrevTrack}
                        onNext={props.onNextTrack}
                        onSeek={props.onSeekTrack}
                        onToggleCaptions={() =>
                          props.onUpdateSettings({
                            liveCaptionsEnabled: !settings.liveCaptionsEnabled,
                          })
                        }
                        onOpenSearch={() => onSelectTab("search")}
                      />
                    )}

                    {activeTab === "apps" && (
                      <AppsTabView
                        apps={props.apps}
                        onFocusApp={props.onFocusApp}
                        onCloseApp={props.onCloseApp}
                        onRefreshApps={props.onRefreshApps}
                      />
                    )}

                    {activeTab === "shelf" && (
                      <ShelfTabView
                        items={props.shelfItems}
                        onAddItems={props.onAddShelfItems}
                        onOpenItem={props.onOpenShelfItem}
                        onRevealItem={props.onRevealShelfItem}
                        onRemoveItem={props.onRemoveShelfItem}
                      />
                    )}

                    {activeTab === "control" && (
                      <ControlTabView
                        settings={settings}
                        localWeather={props.localWeather}
                        userMemory={props.userMemory}
                        powerCountdown={powerCountdown}
                        clapLevel={props.clapLevel}
                        clapListening={props.clapListening}
                        updateStatus={props.updateStatus}
                        auditLog={props.auditLog}
                        onUndoLastAction={props.onUndoLastAction}
                        onUpdateSettings={props.onUpdateSettings}
                        onLockPc={props.onLockPc}
                        onSleepPc={props.onSleepPc}
                        onStartCountdown={props.onStartCountdown}
                        onCancelCountdown={props.onCancelCountdown}
                        onStartBreakNow={props.onStartBreakNow}
                        onOpenPrivacyScreen={props.onOpenPrivacyScreen}
                        onSimulateGesture={props.onSimulateGesture}
                        onSimulateClaps={props.onSimulateClaps}
                        onCheckUpdates={props.onCheckUpdates}
                        onToggleWatchScreen={props.onToggleWatchScreen}
                        onFindMyPhone={props.onFindMyPhone}
                        onSendToPhone={props.onSendToPhone}
                        onTogglePhoneLink={props.onTogglePhoneLink}
                        onRegeneratePhoneCode={props.onRegeneratePhoneCode}
                        onForgetConversations={props.onForgetConversations}
                        onTriggerProactiveChat={props.onTriggerProactiveChat}
                      />
                    )}

                    {activeTab === "chats" && (
                      <ChatsTabView
                        conversations={conversations}
                        onSendReply={props.onSendChatReply}
                        onMarkRead={props.onMarkChatRead}
                        onOpenMessengerApp={props.onOpenMessengerApp}
                      />
                    )}

                    {activeTab === "search" && (
                      <SearchTabView
                        initialTracks={allTracks}
                        queue={queue}
                        onPlayTrack={props.onPlayTrack}
                        onAddToQueue={props.onAddToQueue}
                        onRemoveFromQueue={props.onRemoveFromQueue}
                      />
                    )}

                    {activeTab === "activity" && (
                      <ActivityTabView
                        jobs={activityJobs}
                        onCompleteJob={props.onCompleteActivityJob}
                        onOpenApp={props.onOpenActivityApp}
                        onStartDemoJob={props.onStartDemoJob}
                      />
                    )}

                    {activeTab === "alerts" && (
                      <AlertsTabView
                        alerts={alerts}
                        onClearAll={props.onClearAllAlerts}
                        onMarkDone={props.onMarkAlertDone}
                        onSnooze={props.onSnoozeAlert}
                        onOpenApp={props.onOpenAlertApp}
                        onTriggerSystemEvent={props.onTriggerSystemEvent}
                      />
                    )}

                    {activeTab === "todo" && (
                      <TodoTabView
                        todos={todos}
                        onAddTodo={props.onAddTodo}
                        onToggleTodo={props.onToggleTodo}
                        onDeleteTodo={props.onDeleteTodo}
                        onTriggerReminder={props.onTriggerTodoReminder}
                        onDiscussDueWithAi={props.onDiscussDueWithAi}
                      />
                    )}
                  </div>

                  {/* Universal Context-Aware Action Bar + Smart Undo */}
                  <div className="pt-2 border-t border-white/8 flex flex-wrap items-center justify-between gap-2">
                    <div className="flex flex-wrap items-center gap-1.5 min-w-0">
                      <span className="text-[10px] font-medium text-slate-400 truncate max-w-[140px]">
                        {focusedApp?.name || "Desktop"}
                      </span>
                      {contextActions.map((act) => (
                        <button
                          key={act.id}
                          type="button"
                          onClick={() => props.onRunContextAction(act)}
                          className="px-2 py-1 rounded-lg bg-white/[0.05] hover:bg-white/12 border border-white/10 text-[10.5px] text-slate-200 flex items-center gap-1 transition-colors whitespace-nowrap shrink-0"
                        >
                          <Sparkles className="w-2.5 h-2.5 text-sky-300" />
                          {act.label}
                          {act.shortcut && (
                            <span className="text-[9.5px] font-mono text-slate-400 ml-0.5">
                              {act.shortcut}
                            </span>
                          )}
                        </button>
                      ))}
                    </div>

                    {props.latestUndoable && (
                      <button
                        type="button"
                        onClick={props.onUndoLastAction}
                        title={`Undo: ${props.latestUndoable.summary}`}
                        className="px-2.5 py-1 rounded-lg bg-amber-500/18 hover:bg-amber-500/28 border border-amber-400/35 text-[10.5px] font-medium text-amber-100 flex items-center gap-1 transition-colors whitespace-nowrap shrink-0"
                      >
                        <Undo2 className="w-3 h-3" />
                        Undo
                      </button>
                    )}
                  </div>

                  {/* Voice & Jango Command Footer Bar with Live Inline Typo Auto-Fix */}
                  <div className="pt-2 border-t border-white/8 space-y-1.5">
                    <div className="flex flex-wrap items-center gap-2">
                      <button
                        type="button"
                        onClick={props.onToggleVoiceLive}
                        disabled={!settings.voiceAssistantEnabled}
                        className={`px-3 py-1.5 rounded-xl text-xs font-medium flex items-center gap-1.5 transition-colors whitespace-nowrap shrink-0 ${
                          voiceStatus !== "disconnected"
                            ? "bg-sky-500/24 border border-sky-400/45 text-sky-100"
                            : "bg-white/[0.06] hover:bg-white/12 border border-white/10 text-slate-200 disabled:opacity-45"
                        }`}
                      >
                        {voiceStatus === "connecting" ? (
                          <Loader2 className="w-3.5 h-3.5 animate-spin" />
                        ) : voiceStatus !== "disconnected" ? (
                          <Mic className="w-3.5 h-3.5 text-sky-300" />
                        ) : (
                          <MicOff className="w-3.5 h-3.5 text-slate-400" />
                        )}
                        {voiceStatus === "disconnected"
                          ? "Voice Live"
                          : voiceStatus === "speaking"
                          ? "Jango Speaking"
                          : voiceStatus === "connecting"
                          ? "Connecting..."
                          : "Listening"}
                      </button>

                      <form
                        onSubmit={(e) => {
                          e.preventDefault();
                          const clean = commandInput.trim();
                          if (!clean || aiBusy) return;
                          props.onSubmitAssistantPrompt(clean);
                          setCommandInput("");
                        }}
                        className="flex-1 flex items-center gap-1.5 min-w-[200px]"
                      >
                        <input
                          type="text"
                          value={commandInput}
                          onChange={(e) => setCommandInput(e.target.value)}
                          onKeyDown={(e) => {
                            if (e.key === "Tab" && inlineTypoResult.hasTypos) {
                              e.preventDefault();
                              setCommandInput(inlineTypoResult.fixedText);
                            }
                          }}
                          placeholder='Ask Jango — e.g. "open chrome profile 1, check Instagram with Sara", "fix my text"...'
                          className={`flex-1 bg-black/40 border rounded-xl px-3 py-1.5 text-xs text-white placeholder:text-slate-500 focus:outline-none ${
                            inlineTypoResult.hasTypos
                              ? "border-amber-400/60 focus:border-amber-300"
                              : "border-white/12 focus:border-sky-400/60"
                          }`}
                        />
                        {inlineTypoResult.hasTypos && (
                          <button
                            type="button"
                            onClick={() => setCommandInput(inlineTypoResult.fixedText)}
                            title={`Fix ${inlineTypoResult.matches.length} typo(s) (or press Tab)`}
                            className="px-2.5 py-1.5 rounded-xl bg-amber-500/22 hover:bg-amber-500/32 border border-amber-400/40 text-[11px] font-medium text-amber-100 whitespace-nowrap shrink-0"
                          >
                            Fix (Tab)
                          </button>
                        )}
                        <button
                          type="submit"
                          disabled={aiBusy || !commandInput.trim()}
                          aria-label="Send command to Jango"
                          className="px-3 py-1.5 rounded-xl bg-sky-500/22 hover:bg-sky-500/32 border border-sky-400/35 text-xs text-sky-100 flex items-center gap-1 disabled:opacity-45 transition-colors whitespace-nowrap shrink-0"
                        >
                          {aiBusy ? (
                            <Loader2 className="w-3.5 h-3.5 animate-spin" />
                          ) : (
                            <Send className="w-3.5 h-3.5" />
                          )}
                          {aiBusy ? "Thinking" : "Ask"}
                        </button>
                        {aiBusy && props.onCancelAiRequest && (
                          <button
                            type="button"
                            onClick={props.onCancelAiRequest}
                            className="px-2.5 py-1.5 rounded-xl bg-rose-500/20 hover:bg-rose-500/30 border border-rose-400/35 text-xs text-rose-100 whitespace-nowrap shrink-0 cursor-pointer"
                            title="Cancel in-flight AI request"
                          >
                            Cancel
                          </button>
                        )}
                      </form>
                    </div>

                    {inlineTypoResult.hasTypos && (
                      <div className="flex items-center justify-between gap-2 px-1 text-[10.5px] text-amber-200/90">
                        <span className="truncate">
                          Typo check:{" "}
                          {inlineTypoResult.matches
                            .slice(0, 3)
                            .map((m) => `${m.original} → ${m.suggestion}`)
                            .join(" · ")}
                        </span>
                        <span className="text-slate-400 shrink-0">Press Tab to auto-fix</span>
                      </div>
                    )}
                  </div>
                </motion.div>
              )}
            </AnimatePresence>
          </div>
        )}
      </motion.div>

      {/* Notch Writing & Typo Correction Card (Ctrl+Shift+G or "Fix my text") */}
      <AnimatePresence>
        {props.writingFixCard && (
          <motion.div
            initial={{ opacity: 0, y: -12, scale: 0.95 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={{ opacity: 0, y: -10, scale: 0.95 }}
            transition={{ duration: 0.22, ease: [0.16, 1, 0.3, 1] }}
            className="pointer-events-auto mt-2.5 w-[min(94vw,470px)] rounded-2xl bg-[#0C111A]/95 backdrop-blur-2xl border border-sky-400/35 px-4 py-3.5 shadow-2xl space-y-2.5"
          >
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5 text-[11px] font-semibold text-sky-200">
                <Sparkles className="w-3.5 h-3.5 text-sky-300" />
                <span>Writing Copilot · Ctrl+Shift+G</span>
              </div>
              <div className="flex items-center gap-1">
                {(["Natural", "Professional", "Witty/Casual"] as WritingTone[]).map((tone) => {
                  const active = props.writingFixCard?.tone === tone;
                  return (
                    <button
                      key={tone}
                      type="button"
                      onClick={() => props.onChangeWritingTone(tone)}
                      className={`px-2 py-0.5 rounded-lg text-[10px] border transition-colors ${
                        active
                          ? "bg-sky-500/24 border-sky-400/50 text-white font-medium"
                          : "bg-white/[0.04] border-white/10 text-slate-400 hover:text-white"
                      }`}
                    >
                      {tone}
                    </button>
                  );
                })}
              </div>
            </div>

            {props.writingFixCard.loading ? (
              <div className="flex items-center gap-2 py-3 text-xs text-slate-300">
                <Loader2 className="w-4 h-4 animate-spin text-sky-300" />
                <span>Polishing spelling, grammar &amp; clarity ({props.writingFixCard.tone})...</span>
              </div>
            ) : props.writingFixCard.error ? (
              <div className="text-xs text-rose-200 bg-rose-500/12 border border-rose-400/30 rounded-xl px-3 py-2">
                {props.writingFixCard.error}
              </div>
            ) : (
              <>
                <div className="rounded-xl bg-black/45 border border-white/10 px-3 py-2.5 space-y-1.5">
                  <div className="text-[10px] text-slate-400 line-through truncate">
                    {props.writingFixCard.originalText}
                  </div>
                  <p className="text-xs text-white leading-relaxed font-medium">
                    {props.writingFixCard.correctedText}
                  </p>
                </div>
                <p className="text-[10.5px] text-slate-300">
                  {props.writingFixCard.changesSummary}
                </p>
              </>
            )}

            <div className="flex items-center justify-end gap-2 pt-0.5">
              <button
                type="button"
                onClick={props.onDismissWritingFix}
                className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 text-[11px] text-slate-300"
              >
                Dismiss
              </button>
              <button
                type="button"
                disabled={props.writingFixCard.loading || Boolean(props.writingFixCard.error)}
                onClick={props.onCopyWritingFix}
                className="px-2.5 py-1 rounded-lg bg-white/[0.08] hover:bg-white/14 border border-white/10 text-[11px] text-slate-100 flex items-center gap-1 disabled:opacity-45"
              >
                <Copy className="w-3 h-3" />
                Copy
              </button>
              <button
                type="button"
                disabled={props.writingFixCard.loading || Boolean(props.writingFixCard.error)}
                onClick={props.onAcceptWritingFix}
                className="px-3 py-1 rounded-lg bg-emerald-500/24 hover:bg-emerald-500/34 border border-emerald-400/40 text-[11px] font-medium text-emerald-100 flex items-center gap-1 disabled:opacity-45"
              >
                <Check className="w-3 h-3" />
                Accept &amp; Replace
              </button>
            </div>
          </motion.div>
        )}
      </AnimatePresence>

      {/* Profile-Aware Browser & Chat Copilot Card (Mandatory Human Approval Gate) */}
      <AnimatePresence>
        {props.browserCopilotCard && (
          <motion.div
            initial={{ opacity: 0, y: -12, scale: 0.95 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={{ opacity: 0, y: -10, scale: 0.95 }}
            transition={{ duration: 0.24, ease: [0.16, 1, 0.3, 1] }}
            className="pointer-events-auto mt-2.5 w-[min(94vw,490px)] rounded-2xl bg-[#0D1119]/96 backdrop-blur-2xl border border-emerald-400/35 px-4 py-3.5 shadow-2xl space-y-2.5"
          >
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-2 min-w-0">
                <Globe className="w-3.5 h-3.5 text-emerald-300 shrink-0" />
                <div className="min-w-0">
                  <div className="text-[11px] font-semibold text-white truncate">
                    {props.browserCopilotCard.platform} · {props.browserCopilotCard.contactName}
                  </div>
                  <div className="text-[10px] text-slate-400 truncate">
                    {props.browserCopilotCard.browser === "edge" ? "Edge" : "Chrome"} ({props.browserCopilotCard.profileName}) · Draft requires approval
                  </div>
                </div>
              </div>
              {props.browserCopilotCard.vibeTag && !props.browserCopilotCard.loading && (
                <span className="px-2 py-0.5 rounded-lg bg-emerald-500/18 border border-emerald-400/30 text-[10px] text-emerald-200 whitespace-nowrap shrink-0">
                  {props.browserCopilotCard.vibeTag}
                </span>
              )}
            </div>

            {props.browserCopilotCard.loading ? (
              <div className="flex items-center gap-2 py-3 text-xs text-slate-300">
                <Loader2 className="w-4 h-4 animate-spin text-emerald-300" />
                <span>
                  Reading visible {props.browserCopilotCard.platform} thread with{" "}
                  {props.browserCopilotCard.contactName} &amp; analyzing tone...
                </span>
              </div>
            ) : props.browserCopilotCard.error ? (
              <div className="text-xs text-rose-200 bg-rose-500/12 border border-rose-400/30 rounded-xl px-3 py-2">
                {props.browserCopilotCard.error}
              </div>
            ) : (
              <>
                <div className="rounded-xl bg-white/[0.04] border border-white/10 px-3 py-2 space-y-1">
                  <p className="text-[11px] text-slate-200 leading-relaxed">
                    {props.browserCopilotCard.moodSummary}
                  </p>
                  <p className="text-[10px] text-slate-400">
                    Style: {props.browserCopilotCard.responseStyle}
                    {props.browserCopilotCard.recentTopics.length > 0
                      ? ` · Topics: ${props.browserCopilotCard.recentTopics.join(", ")}`
                      : ""}
                  </p>
                </div>

                {/* 3 Tailored Reply Suggestions */}
                {props.browserCopilotCard.suggestions.length > 0 && (
                  <div className="space-y-1">
                    {props.browserCopilotCard.suggestions.map((s) => {
                      const selected = props.browserCopilotCard?.draftText === s.text;
                      return (
                        <button
                          key={s.style}
                          type="button"
                          onClick={() => props.onSelectCopilotSuggestion(s.text, s.style)}
                          className={`w-full text-left px-3 py-1.5 rounded-xl border text-[11px] transition-colors ${
                            selected
                              ? "bg-sky-500/18 border-sky-400/45 text-white"
                              : "bg-black/35 border-white/8 text-slate-300 hover:bg-white/[0.06]"
                          }`}
                        >
                          <span className="text-[10px] font-semibold text-sky-300 mr-1.5">
                            {s.style}:
                          </span>
                          <span>{s.text}</span>
                        </button>
                      );
                    })}
                  </div>
                )}

                {/* Draft Preview / Inline Editor */}
                <div className="rounded-xl bg-black/45 border border-white/12 p-2.5">
                  <div className="text-[10px] text-amber-200/90 mb-1">
                    Draft reply (not sent until you click Send or say “Yes, send it”)
                  </div>
                  {props.browserCopilotCard.isEditing ? (
                    <textarea
                      rows={2}
                      value={props.browserCopilotCard.draftText}
                      onChange={(e) => props.onEditCopilotDraft(e.target.value)}
                      className="w-full bg-black/50 border border-sky-400/40 rounded-lg px-2.5 py-1.5 text-xs text-white focus:outline-none resize-none"
                    />
                  ) : (
                    <p className="text-xs text-white leading-relaxed">
                      “{props.browserCopilotCard.draftText}”
                    </p>
                  )}
                </div>
              </>
            )}

            <div className="flex flex-wrap items-center justify-between gap-2 pt-0.5">
              <div className="flex items-center gap-1.5">
                <button
                  type="button"
                  disabled={props.browserCopilotCard.loading}
                  onClick={props.onRegenerateCopilot}
                  className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 text-[11px] text-slate-200 flex items-center gap-1 disabled:opacity-45"
                >
                  <RefreshCw className="w-3 h-3" />
                  Regenerate
                </button>
                <button
                  type="button"
                  disabled={props.browserCopilotCard.loading}
                  onClick={props.onToggleCopilotEditing}
                  className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 text-[11px] text-slate-200 flex items-center gap-1 disabled:opacity-45"
                >
                  <Edit3 className="w-3 h-3" />
                  {props.browserCopilotCard.isEditing ? "Done Edit" : "Edit"}
                </button>
              </div>
              <div className="flex items-center gap-1.5">
                <button
                  type="button"
                  onClick={props.onCancelCopilot}
                  className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 text-[11px] text-slate-300"
                >
                  Cancel
                </button>
                <button
                  type="button"
                  disabled={
                    props.browserCopilotCard.loading ||
                    Boolean(props.browserCopilotCard.error) ||
                    !props.browserCopilotCard.draftText.trim()
                  }
                  onClick={props.onApproveSendCopilot}
                  className="px-3 py-1 rounded-lg bg-emerald-500/26 hover:bg-emerald-500/36 border border-emerald-400/45 text-[11px] font-semibold text-emerald-100 flex items-center gap-1 disabled:opacity-45"
                >
                  <Send className="w-3 h-3" />
                  Send
                </button>
              </div>
            </div>
          </motion.div>
        )}
      </AnimatePresence>

      {/* Confirm-Before-Send Messaging Safety Card */}
      <AnimatePresence>
        {pendingChatConfirm && !props.browserCopilotCard && (
          <motion.div
            initial={{ opacity: 0, y: -12, scale: 0.94 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={{ opacity: 0, y: -10, scale: 0.94 }}
            transition={{ duration: 0.22, ease: [0.16, 1, 0.3, 1] }}
            className="pointer-events-auto mt-2.5 w-[min(92vw,420px)] rounded-2xl bg-[#0D1119]/95 backdrop-blur-xl border border-amber-400/35 px-4 py-3 shadow-2xl"
          >
            <div className="text-[11px] text-amber-200 font-medium">
              Confirm before sending · {pendingChatConfirm.platform} to{" "}
              {pendingChatConfirm.contactName}
            </div>
            <p className="text-xs text-white mt-1 leading-relaxed">
              “{pendingChatConfirm.draftText}”
            </p>
            <div className="flex items-center justify-end gap-2 mt-2.5">
              <button
                type="button"
                onClick={props.onCancelPendingChat}
                className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 text-[11px] text-slate-300"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={props.onConfirmPendingChat}
                className="px-3 py-1 rounded-lg bg-emerald-500/22 hover:bg-emerald-500/32 border border-emerald-400/35 text-[11px] font-medium text-emerald-100 flex items-center gap-1"
              >
                <Check className="w-3 h-3" />
                Confirm &amp; Send
              </button>
            </div>
          </motion.div>
        )}
      </AnimatePresence>

      {/* Jango Speech Bubble */}
      <AnimatePresence>
        {speechBubble && !pendingChatConfirm && !props.writingFixCard && !props.browserCopilotCard && (
          <motion.div
            initial={{ opacity: 0, y: -10, scale: 0.94 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={{ opacity: 0, y: -8, scale: 0.95 }}
            transition={{ duration: 0.2, ease: [0.16, 1, 0.3, 1] }}
            className="pointer-events-auto mt-2 max-w-[420px] rounded-2xl bg-[#0E131D]/92 backdrop-blur-xl border border-white/12 px-3.5 py-2 shadow-xl flex items-center gap-2.5"
          >
            <p className="text-xs text-slate-100 leading-relaxed">{speechBubble}</p>
            <button
              type="button"
              onClick={onDismissBubble}
              aria-label="Dismiss speech bubble"
              className="p-1 rounded-lg text-slate-400 hover:text-white shrink-0"
            >
              <X className="w-3 h-3" />
            </button>
          </motion.div>
        )}
      </AnimatePresence>
    </div>
  );
};
