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
  FolderKanban,
  Loader2,
  MessageSquare,
  Mic,
  MicOff,
  Music2,
  Search,
  Send,
  SlidersHorizontal,
  Sun,
  Usb,
  Volume2,
  VolumeX,
  Wifi,
  WifiOff,
  X,
} from "lucide-react";
import { JangoCompanion } from "./JangoCompanion";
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
import type {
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
    }, 1000);
    return () => clearInterval(id);
  }, []);

  if (notchState === "hidden") {
    return null;
  }

  const isDroplet = notchState === "droplet";
  const isExpanded = notchState === "expanded";
  const isPeek = notchState === "peek";

  const activeWorkingJob = activityJobs.find((j) => j.status === "working") ?? null;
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
            ? { width: 36, height: 36, borderRadius: 999, y: 0, opacity: 1 }
            : isExpanded
            ? { width: "min(94vw, 760px)", height: "auto", borderRadius: 26, y: 0, opacity: 1 }
            : isPeek
            ? { width: "min(92vw, 520px)", height: 54, borderRadius: 27, y: 0, opacity: 1 }
            : { width: "min(90vw, 448px)", height: 46, borderRadius: 23, y: 0, opacity: 1 }
        }
        transition={{
          duration: 0.34,
          ease: [0.16, 1, 0.3, 1],
        }}
        className={`pointer-events-auto relative overflow-hidden bg-[#0A0D13]/92 backdrop-blur-2xl border shadow-[0_20px_54px_rgba(0,0,0,0.62)] transition-colors ${
          pillDragOver
            ? "border-sky-400/80 ring-2 ring-sky-400/30"
            : "border-white/14"
        }`}
      >
        {isDroplet ? (
          <div className="w-full h-full flex items-center justify-center">
            <div className="w-3 h-3 rounded-full bg-sky-400/80 animate-pulse" />
          </div>
        ) : (
          <div className="flex flex-col">
            {/* TOP COMPACT PILL ROW */}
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
              className={`flex items-center justify-between gap-2.5 px-3.5 cursor-pointer ${
                isExpanded ? "h-12 border-b border-white/8" : isPeek ? "h-[54px]" : "h-[46px]"
              }`}
            >
              {/* Left: Jango Companion + Media Art / Active Task */}
              <div className="flex items-center gap-2.5 min-w-0 flex-1">
                <div
                  onClick={(e) => e.stopPropagation()}
                  className="shrink-0 flex items-center"
                >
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

                {/* Compact Media Artwork + Animated Equalizer */}
                {isPlaying && (
                  <div className="flex items-center gap-2 shrink-0">
                    <div className="w-7 h-7 rounded-lg overflow-hidden bg-slate-900 border border-white/12 shrink-0">
                      {currentTrack.artworkUrl ? (
                        <img
                          src={currentTrack.artworkUrl}
                          alt={currentTrack.title}
                          referrerPolicy="no-referrer"
                          className="w-full h-full object-cover"
                        />
                      ) : null}
                    </div>
                    <div className="flex items-end gap-[2px] h-3.5" aria-hidden="true">
                      <span className="w-[2.5px] h-2 bg-sky-400 rounded-full animate-pulse" />
                      <span className="w-[2.5px] h-3.5 bg-cyan-300 rounded-full animate-bounce" />
                      <span className="w-[2.5px] h-2.5 bg-sky-300 rounded-full animate-pulse" />
                    </div>
                  </div>
                )}

                {/* Center Dynamic Headline (Countdown -> Voice -> Media Lyrics -> Coding Activity) */}
                <div className="min-w-0 flex-1">
                  {pillDragOver ? (
                    <p className="text-xs font-medium text-sky-300 truncate">
                      Drop to pin directly onto Shelf
                    </p>
                  ) : powerCountdown ? (
                    <p className="text-xs font-semibold text-amber-200 truncate font-mono tabular-nums">
                      {powerCountdown.action === "restart" ? "Restart" : "Shutdown"} in{" "}
                      {powerCountdown.secondsLeft}s · Click to cancel
                    </p>
                  ) : voiceStatus !== "disconnected" ? (
                    <div className="min-w-0">
                      <p className="text-xs font-medium text-sky-200 truncate">
                        {voiceStatus === "speaking"
                          ? `✨ ${liveAssistantCaption || `Notch (${settings.geminiVoiceName || "Kore"}) is speaking...`}`
                          : liveUserCaption
                          ? `🗣 ${liveUserCaption}`
                          : liveAssistantCaption
                          ? `✨ ${liveAssistantCaption}`
                          : `🎙 Listening (${settings.geminiVoiceName || "Kore"})...`}
                      </p>
                    </div>
                  ) : isPlaying ? (
                    <div className="min-w-0">
                      <p className="text-xs font-medium text-white truncate">
                        {currentTrack.title}
                        <span className="text-slate-400 font-normal">
                          {" "}
                          · {currentTrack.artist}
                        </span>
                      </p>
                      {(isPeek || isExpanded || settings.liveCaptionsEnabled) && (
                        <p className="text-[10px] text-sky-300/90 truncate">
                          {currentLyric || liveCaptionLine}
                        </p>
                      )}
                    </div>
                  ) : activeWorkingJob ? (
                    <div className="min-w-0">
                      <p className="text-xs font-medium text-white truncate">
                        {activeWorkingJob.app}
                        <span className="text-slate-400 font-normal">
                          {" "}
                          · {activeWorkingJob.title}
                        </span>
                      </p>
                      {isPeek && (
                        <p className="text-[10px] text-slate-400 truncate font-mono tabular-nums">
                          Working · {Math.floor(activeWorkingJob.elapsedSec / 60)}m{" "}
                          {String(activeWorkingJob.elapsedSec % 60).padStart(2, "0")}s
                        </p>
                      )}
                    </div>
                  ) : (
                    <p className="text-xs font-medium text-slate-200 truncate">
                      Windows Notch
                      <span className="text-slate-400 font-normal"> · Click to expand</span>
                    </p>
                  )}
                </div>
              </div>

              {/* Right: System Telemetry Icons + Battery + Clock */}
              <div className="flex items-center gap-2 shrink-0 text-slate-300">
                <div className="hidden sm:flex items-center gap-1.5 text-slate-400">
                  {settings.muted ? (
                    <VolumeX className="w-3.5 h-3.5 text-rose-300" />
                  ) : (
                    <Volume2 className="w-3.5 h-3.5" />
                  )}
                  <Sun className="w-3.5 h-3.5" />
                  {settings.wifiEnabled ? (
                    <Wifi className="w-3.5 h-3.5 text-sky-300/80" />
                  ) : (
                    <WifiOff className="w-3.5 h-3.5 text-slate-500" />
                  )}
                  {usbDeviceConnected && <Usb className="w-3.5 h-3.5 text-emerald-300/80" />}
                </div>

                <div className="flex items-center gap-1 text-[11px] font-mono tabular-nums">
                  {settings.batteryCharging ? (
                    <BatteryCharging className="w-3.5 h-3.5 text-emerald-400" />
                  ) : (
                    <Battery
                      className={`w-3.5 h-3.5 ${
                        settings.batteryPercent <= 20 ? "text-rose-400" : "text-slate-300"
                      }`}
                    />
                  )}
                  <span
                    className={
                      settings.batteryCharging
                        ? "text-emerald-300"
                        : settings.batteryPercent <= 20
                        ? "text-rose-300"
                        : "text-slate-200"
                    }
                  >
                    {settings.batteryPercent}%
                  </span>
                </div>

                <span className="text-xs font-mono tabular-nums font-semibold text-white">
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
                  className={`p-1 rounded-lg border transition-colors ${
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
                  <button
                    type="button"
                    onClick={(e) => {
                      e.stopPropagation();
                      onCollapse();
                    }}
                    aria-label="Collapse notch"
                    className="p-1 rounded-lg bg-white/[0.06] hover:bg-white/14 text-slate-300 transition-colors"
                  >
                    <ChevronUp className="w-3.5 h-3.5" />
                  </button>
                )}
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

                  {/* Voice & Jango Command Footer Bar */}
                  <div className="pt-2.5 border-t border-white/8 flex flex-wrap items-center gap-2">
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
                        placeholder='Ask Jango — e.g. "add call mom at 5pm", "reply to Maya", "start break"...'
                        className="flex-1 bg-black/40 border border-white/12 rounded-xl px-3 py-1.5 text-xs text-white placeholder:text-slate-500 focus:outline-none focus:border-sky-400/60"
                      />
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
                        Ask
                      </button>
                    </form>
                  </div>
                </motion.div>
              )}
            </AnimatePresence>
          </div>
        )}
      </motion.div>

      {/* Confirm-Before-Send Messaging Safety Card */}
      <AnimatePresence>
        {pendingChatConfirm && (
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
        {speechBubble && !pendingChatConfirm && (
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
