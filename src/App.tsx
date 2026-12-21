import React, { useCallback, useEffect, useRef, useState } from "react";
import { AnimatePresence, motion } from "motion/react";
import {
  Code2,
  Coffee,
  EyeOff,
  FileCode2,
  FolderOpen,
  Globe,
  LayoutGrid,
  Lock,
  Maximize2,
  Minimize2,
  Music2,
  Shield,
  Sparkles,
  Terminal,
  Unlock,
} from "lucide-react";
import { WindowsNotchIsland } from "./components/WindowsNotchIsland";
import { DropletNotifications } from "./components/DropletNotifications";
import { HealthyBreakOverlay } from "./components/HealthyBreakOverlay";
import { PrivacyStandbyOverlay } from "./components/PrivacyStandbyOverlay";
import { NativeArchitectureDrawer } from "./components/NativeArchitectureDrawer";
import { AutonomyTaskCard } from "./components/AutonomyTaskCard";
import { NovaWorkspacePanel, type WorkspaceTab } from "./components/NovaWorkspacePanel";
import { NovaCommandCenter } from "./components/NovaCommandCenter";
import { FloatingAssistantPanel } from "./components/FloatingAssistantPanel";
import {
  AuthorizedMessageEngine,
  ContextIntelligenceEngine,
  MultiProviderManager,
  NOVA_APP_VERSION,
  PrivacyModeController,
  ProactiveAssistanceEngine,
  ScheduledTaskManager,
  StructuredMemoryManager,
  type AiProviderDescriptor,
  type AiProviderId,
  type IntegrationPermissionScopes,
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
} from "./utils/novaPhase3Engine";
import {
  canPlanAutonomousWorkflow,
  isTerminalTaskStatus,
  LocalStorageTaskStore,
  NovaAutonomyEngine,
  type AutonomyTaskRecord,
} from "./utils/novaAutonomyEngine";
import {
  ADAPTIVE_MODE_CATALOG,
  NovaCoreOrchestrator,
  type AdaptiveModeId,
  type AdaptiveWorkspaceRecommendation,
} from "./utils/novaCoreArchitecture";
import { LiveVoiceSession, mergeTranscriptSegment } from "./utils/liveVoiceClient";
import { LocalMicrophoneClapMonitor } from "./utils/clapDetector";
import { buildQuickScheduleMs, parseNaturalLanguageTodo } from "./utils/todoParser";
import { createAndDownloadSafeDocument } from "./utils/documentWriter";
import {
  createFallbackWeather,
  fetchLocalWeather,
  type LocalWeatherSnapshot,
} from "./utils/weatherAndChristmas";
import {
  appendAuditEntry,
  buildSafeBrowserLaunchArgs,
  ChatSendGateMachine,
  findLatestUndoableEntry,
  markAuditEntryUndone,
  parseCopilotCommand,
  type AuditLogEntry,
  type ContextQuickAction,
  type WritingTone,
} from "./utils/writingAndCopilot";
import {
  createInitialTodos,
  DEFAULT_WINDOWS_NOTCH_SETTINGS,
  INITIAL_ACTIVITY_JOBS,
  INITIAL_ALERTS,
  INITIAL_CHATS,
  INITIAL_MEDIA_TRACKS,
  INITIAL_OPEN_APPS,
  INITIAL_SHELF_ITEMS,
  INITIAL_USER_MEMORY,
  loadLocalSection,
  saveLocalSection,
} from "./utils/windowsNotchStore";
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
} from "./types/windowsNotch";

function nowClock(): string {
  return new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
}

export default function App() {
  // Core Notch State Machine: droplet -> collapsed -> peek -> expanded -> hidden
  const [notchState, setNotchState] = useState<NotchState>("collapsed");
  const [activeTab, setActiveTab] = useState<NotchTabId>("media");
  const [jangoMood, setJangoMood] = useState<JangoMood>("happy");
  const [speechBubble, setSpeechBubble] = useState("");
  const [drawerOpen, setDrawerOpen] = useState(false);

  // Desktop environment state
  const [desktopLocked, setDesktopLocked] = useState(false);
  const [fullscreenAppActive, setFullscreenAppActive] = useState(false);
  const [privacyOpen, setPrivacyOpen] = useState(false);
  const [usbDeviceConnected, setUsbDeviceConnected] = useState(true);
  const [updateStatus, setUpdateStatus] = useState(
    `Release ${NOVA_APP_VERSION} · Up to date (SHA-256 verified)`
  );

  // Phase 3 Intelligence Controllers (v4.1.0+)
  const [workspaceOpen, setWorkspaceOpen] = useState(false);
  const [workspaceInitialTab, setWorkspaceInitialTab] = useState<WorkspaceTab>("privacy");
  const openWorkspaceTo = useCallback((targetTab: WorkspaceTab = "privacy") => {
    setWorkspaceInitialTab(targetTab);
    setWorkspaceOpen(true);
  }, []);
  const [floatingAssistantEnabled, setFloatingAssistantEnabled] = useState(false);
  const privacyControllerRef = useRef<PrivacyModeController | null>(null);
  if (!privacyControllerRef.current) {
    privacyControllerRef.current = new PrivacyModeController();
  }
  const memoryManagerRef = useRef<StructuredMemoryManager | null>(null);
  if (!memoryManagerRef.current) {
    memoryManagerRef.current = new StructuredMemoryManager({
      storageKey: "nova_phase3_memory_v410",
      retentionDays: 90,
    });
    if (memoryManagerRef.current.list().length === 0) {
      memoryManagerRef.current.addEntry({
        category: "preferences",
        title: "Preferred Writing Style",
        content: "Concise, clear responses with zero filler.",
        source: "user_explicit",
        approvedByUser: true,
      });
      memoryManagerRef.current.addEntry({
        category: "projects",
        title: "NOVA-AI v5.0.1 Hotfix",
        content: "NOVA 5.0.1 desktop application (NOVA.exe) with native Gemini Live Voice (replacing Win+H), honest WinMM mic diagnostics, secure voice tool auditing, DPI clipping fix, compact smoked-glass pill, Aurora Voice Orb tuck, Unified Workspace window, Nova.Core (.NET 8), legacy migration, and verified unified updater.",
        source: "user_explicit",
        approvedByUser: true,
      });
    }
  }
  const contextEngineRef = useRef<ContextIntelligenceEngine | null>(null);
  if (!contextEngineRef.current) {
    contextEngineRef.current = new ContextIntelligenceEngine(
      privacyControllerRef.current,
      memoryManagerRef.current
    );
  }
  const messageEngineRef = useRef<AuthorizedMessageEngine | null>(null);
  if (!messageEngineRef.current) {
    messageEngineRef.current = new AuthorizedMessageEngine();
  }
  const providerManagerRef = useRef<MultiProviderManager | null>(null);
  if (!providerManagerRef.current) {
    providerManagerRef.current = new MultiProviderManager();
  }
  const proactiveEngineRef = useRef<ProactiveAssistanceEngine | null>(null);
  if (!proactiveEngineRef.current) {
    proactiveEngineRef.current = new ProactiveAssistanceEngine();
  }
  const scheduleManagerRef = useRef<ScheduledTaskManager | null>(null);
  if (!scheduleManagerRef.current) {
    scheduleManagerRef.current = new ScheduledTaskManager({
      storageKey: "nova_phase3_schedules_v410",
    });
  }
  const adaptiveOrchestratorRef = useRef<NovaCoreOrchestrator | null>(null);
  if (!adaptiveOrchestratorRef.current) {
    adaptiveOrchestratorRef.current = new NovaCoreOrchestrator();
  }

  const [autoAdaptationEnabled, setAutoAdaptationEnabled] = useState<boolean>(() => {
    try {
      const saved = window.localStorage.getItem("nova_adaptive_auto_v43");
      return saved === null ? true : saved === "true";
    } catch {
      return true;
    }
  });
  const [manualAdaptiveMode, setManualAdaptiveMode] = useState<AdaptiveModeId | null>(() => {
    try {
      const saved = window.localStorage.getItem("nova_adaptive_manual_v43");
      return saved && saved !== "null" ? (saved as AdaptiveModeId) : null;
    } catch {
      return null;
    }
  });

  const [privacyState, setPrivacyState] = useState<PrivacyControlState>(() =>
    privacyControllerRef.current!.getState()
  );
  const [structuredMemories, setStructuredMemories] = useState<StructuredMemoryEntry[]>(() =>
    memoryManagerRef.current!.list()
  );
  const [memoryRetentionDays, setMemoryRetentionDays] = useState<number>(() =>
    memoryManagerRef.current!.getRetentionDays()
  );
  const [messageDraft, setMessageDraft] = useState<MessageSendDraft | null>(null);
  const [userDocuments, setUserDocuments] = useState<UserProvidedDocument[]>([]);
  const [providersList, setProvidersList] = useState<AiProviderDescriptor[]>(() =>
    providerManagerRef.current!.listProviders()
  );
  const [providerConfig, setProviderConfig] = useState(() =>
    providerManagerRef.current!.getActiveConfig()
  );
  const [proactiveConfig, setProactiveConfig] = useState<ProactiveConfig>(() =>
    proactiveEngineRef.current!.getConfig()
  );
  const [proactiveSuggestions, setProactiveSuggestions] = useState<ProactiveSuggestion[]>([]);
  const [scheduledTasks, setScheduledTasks] = useState<ScheduledTaskItem[]>(() =>
    scheduleManagerRef.current!.list()
  );
  const [localWeather, setLocalWeather] = useState<LocalWeatherSnapshot>(() =>
    createFallbackWeather()
  );

  useEffect(() => {
    let active = true;
    const loadWeather = async () => {
      const snap = await fetchLocalWeather();
      if (active) setLocalWeather(snap);
    };
    void loadWeather();
    const id = window.setInterval(() => void loadWeather(), 20 * 60 * 1000);
    return () => {
      active = false;
      clearInterval(id);
    };
  }, []);

  // Persisted local sections (mirroring %APPDATA%\WindowsNotch)
  const [settings, setSettings] = useState<WindowsNotchSettings>(() =>
    loadLocalSection("settings", DEFAULT_WINDOWS_NOTCH_SETTINGS)
  );
  const [shelfItems, setShelfItems] = useState<ShelfEntry[]>(() =>
    loadLocalSection("shelf", INITIAL_SHELF_ITEMS)
  );
  const [todos, setTodos] = useState<TodoTaskItem[]>(() =>
    loadLocalSection("todos", createInitialTodos())
  );
  const [userMemory, setUserMemory] = useState<UserMemoryProfile>(() =>
    loadLocalSection("memory", INITIAL_USER_MEMORY)
  );
  const [auditLog, setAuditLog] = useState<AuditLogEntry[]>(() =>
    loadLocalSection("audit_log", [])
  );
  const [writingFixCard, setWritingFixCard] = useState<WritingCorrectionCardState | null>(null);
  const [browserCopilotCard, setBrowserCopilotCard] = useState<BrowserCopilotCardState | null>(null);
  const [workspaceDraft, setWorkspaceDraft] = useState(
    "Hey Sara, teh sunset photos from tommorow's trip look amazing! Im definately down for coffee this week."
  );
  const sendGateRef = useRef(new ChatSendGateMachine());
  const [activeAutonomyTask, setActiveAutonomyTask] = useState<AutonomyTaskRecord | null>(null);
  const [autonomyHistory, setAutonomyHistory] = useState<AutonomyTaskRecord[]>([]);
  const autonomyEngineRef = useRef<NovaAutonomyEngine | null>(null);

  // Live desktop collections
  const [apps, setApps] = useState<DesktopWindowApp[]>(INITIAL_OPEN_APPS);
  const [conversations, setConversations] = useState<ChatConversation[]>(INITIAL_CHATS);
  const [activityJobs, setActivityJobs] = useState<TrackedActivityJob[]>(INITIAL_ACTIVITY_JOBS);
  const [alerts, setAlerts] = useState<DropletAlertItem[]>(INITIAL_ALERTS);
  const [activeBanners, setActiveBanners] = useState<DropletAlertItem[]>([]);

  // Media state + HTML5 audio engine
  const [tracks, setTracks] = useState<MediaTrackItem[]>(INITIAL_MEDIA_TRACKS);
  const [currentTrackIndex, setCurrentTrackIndex] = useState(0);
  const [queue, setQueue] = useState<MediaTrackItem[]>([]);
  const [isPlaying, setIsPlaying] = useState(false);
  const [progressSec, setProgressSec] = useState(14);
  const audioRef = useRef<HTMLAudioElement | null>(null);

  // Power countdown, Healthy Breaks & One-Time Postpone
  const [powerCountdown, setPowerCountdown] = useState<PowerCountdownState | null>(null);
  const [breakActive, setBreakActive] = useState(false);
  const [breakSecondsLeft, setBreakSecondsLeft] = useState(180);
  const [breakWarningVisible, setBreakWarningVisible] = useState(false);
  const [breakWarningSeconds, setBreakWarningSeconds] = useState(60);
  const [breakPostponedOnce, setBreakPostponedOnce] = useState(false);

  // Clap detector
  const [clapLevel, setClapLevel] = useState(0);
  const [clapListening, setClapListening] = useState(false);
  const clapMonitorRef = useRef<LocalMicrophoneClapMonitor | null>(null);

  // Voice AI & Confirm-Before-Send
  const [voiceStatus, setVoiceStatus] = useState<
    "connecting" | "live" | "speaking" | "disconnected"
  >("disconnected");
  const [liveUserCaption, setLiveUserCaption] = useState("");
  const [liveAssistantCaption, setLiveAssistantCaption] = useState("");
  const [aiBusy, setAiBusy] = useState(false);
  const assistantAbortRef = useRef<AbortController | null>(null);
  const [pendingChatConfirm, setPendingChatConfirm] =
    useState<PendingChatConfirmation | null>(null);
  const liveSessionRef = useRef<LiveVoiceSession | null>(null);
  const pendingChatRef = useRef<PendingChatConfirmation | null>(null);
  const isPlayingRef = useRef(false);
  const liveUserBufRef = useRef("");
  const liveAssistantBufRef = useRef("");

  // Watch & Help screen watcher refs
  const watchStreamRef = useRef<MediaStream | null>(null);
  const watchVideoRef = useRef<HTMLVideoElement | null>(null);
  const watchIntervalRef = useRef<number | null>(null);
  const watchAutoStopRef = useRef<number | null>(null);
  const watchPrevLumaRef = useRef<Uint8Array | null>(null);
  const watchFingerprintsRef = useRef<string[]>([]);

  // Activity / idle tracking refs
  const lastInteractionRef = useRef<number>(Date.now());
  const bubbleTimerRef = useRef<number | null>(null);

  const currentTrack = tracks[currentTrackIndex] ?? INITIAL_MEDIA_TRACKS[0];

  useEffect(() => {
    pendingChatRef.current = pendingChatConfirm;
  }, [pendingChatConfirm]);

  useEffect(() => {
    isPlayingRef.current = isPlaying;
  }, [isPlaying]);

  // Persist local sections
  useEffect(() => saveLocalSection("settings", settings), [settings]);
  useEffect(() => saveLocalSection("shelf", shelfItems), [shelfItems]);
  useEffect(() => saveLocalSection("todos", todos), [todos]);
  useEffect(() => saveLocalSection("memory", userMemory), [userMemory]);
  useEffect(() => saveLocalSection("audit_log", auditLog), [auditLog]);

  // Helper: speak text + show Jango speech bubble
  const sayAsJango = useCallback(
    (text: string, mood?: JangoMood, durationMs = 5600) => {
      if (mood) setJangoMood(mood);
      setSpeechBubble(text);
      if (bubbleTimerRef.current) window.clearTimeout(bubbleTimerRef.current);
      bubbleTimerRef.current = window.setTimeout(() => setSpeechBubble(""), durationMs);

      if (
        settings.ttsEnabled &&
        !desktopLocked &&
        !(isPlaying && settings.quietVoiceDuringMusic) &&
        typeof window !== "undefined" &&
        "speechSynthesis" in window
      ) {
        try {
          window.speechSynthesis.cancel();
          const utter = new SpeechSynthesisUtterance(text);
          utter.rate = 1.03;
          utter.pitch = 1.04;
          window.speechSynthesis.speak(utter);
        } catch {
          // Ignore unavailable speech synth
        }
      }
    },
    [settings.ttsEnabled, settings.quietVoiceDuringMusic, isPlaying, desktopLocked]
  );

  // Helper: enqueue liquid droplet alert
  const pushDropletAlert = useCallback((alert: DropletAlertItem) => {
    setAlerts((prev) => [alert, ...prev].slice(0, 30));
    setActiveBanners((prev) => [alert, ...prev.filter((b) => b.id !== alert.id)].slice(0, 4));
    window.setTimeout(() => {
      setActiveBanners((prev) => prev.filter((b) => b.id !== alert.id));
    }, 6500);
  }, []);

  // Boot sequence: liquid droplet -> frosted smoked-glass pill
  useEffect(() => {
    const morphTimer = window.setTimeout(() => {
      setNotchState("collapsed");
      const hour = new Date().getHours();
      const greeting =
        hour < 12
          ? `Good morning, ${userMemory.name}. Ready when you are.`
          : hour < 18
          ? `Good afternoon, ${userMemory.name}. Jango is running on GPU transforms.`
          : `Good evening, ${userMemory.name}. Quiet focus mode is ready.`;
      setSpeechBubble(greeting);
      bubbleTimerRef.current = window.setTimeout(() => setSpeechBubble(""), 5000);
    }, 460);
    return () => window.clearTimeout(morphTimer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Fullscreen hide synchronization
  useEffect(() => {
    if (desktopLocked) {
      setNotchState("hidden");
      return;
    }
    if (fullscreenAppActive && settings.hideInFullscreen) {
      setNotchState("hidden");
    } else if (notchState === "hidden") {
      setNotchState("collapsed");
    }
  }, [fullscreenAppActive, settings.hideInFullscreen, desktopLocked, notchState]);

  // Inactivity tracking -> Jango gets sleepy + optional privacy standby
  useEffect(() => {
    const touch = () => {
      lastInteractionRef.current = Date.now();
      setJangoMood((m) => (m === "sleepy" ? "neutral" : m));
    };
    window.addEventListener("pointermove", touch, { passive: true });
    window.addEventListener("keydown", touch);

    const idleCheck = window.setInterval(() => {
      if (desktopLocked || breakActive || privacyOpen || fullscreenAppActive) return;
      const idleSec = (Date.now() - lastInteractionRef.current) / 1000;
      if (idleSec >= 65 && !isPlaying) {
        setJangoMood("sleepy");
      }
      if (
        settings.standbyPrivacyEnabled &&
        idleSec >= settings.standbyIdleSeconds &&
        !isPlaying
      ) {
        setPrivacyOpen(true);
      }
    }, 5000);

    return () => {
      window.removeEventListener("pointermove", touch);
      window.removeEventListener("keydown", touch);
      window.clearInterval(idleCheck);
    };
  }, [
    desktopLocked,
    breakActive,
    privacyOpen,
    fullscreenAppActive,
    isPlaying,
    settings.standbyPrivacyEnabled,
    settings.standbyIdleSeconds,
  ]);

  // Global keyboard shortcuts: Ctrl+Alt+P (Privacy Standby), Ctrl+Alt+T (Talk), Ctrl+Shift+G (Writing Fix)
  const toggleVoiceLiveRef = useRef<() => void>(() => {});
  const triggerWritingFixRef = useRef<(customText?: string, tone?: WritingTone) => void>(() => {});
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.ctrlKey && e.altKey && e.key.toLowerCase() === "p") {
        e.preventDefault();
        if (!desktopLocked && !fullscreenAppActive) {
          setPrivacyOpen((v) => !v);
        }
      } else if (e.ctrlKey && e.altKey && e.key.toLowerCase() === "t") {
        e.preventDefault();
        if (!desktopLocked) {
          toggleVoiceLiveRef.current();
        }
      } else if (e.ctrlKey && e.shiftKey && e.key.toLowerCase() === "g") {
        e.preventDefault();
        if (!desktopLocked) {
          triggerWritingFixRef.current();
        }
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [desktopLocked, fullscreenAppActive]);

  // Real HTML5 audio playback + volume ducking during voice AI speech
  useEffect(() => {
    const audio = audioRef.current;
    if (!audio) return;
    const baseVolume = settings.muted ? 0 : settings.volume / 100;
    const duckFactor =
      settings.duckMediaDuringSpeech && voiceStatus === "speaking" ? 0.22 : 1;
    audio.volume = Math.max(0, Math.min(1, baseVolume * duckFactor));
  }, [settings.volume, settings.muted, settings.duckMediaDuringSpeech, voiceStatus]);

  useEffect(() => {
    const audio = audioRef.current;
    if (!audio) return;
    if (currentTrack.previewUrl) {
      if (audio.src !== currentTrack.previewUrl) {
        audio.src = currentTrack.previewUrl;
      }
      if (isPlaying) {
        audio.play().catch(() => {});
      } else {
        audio.pause();
      }
    } else {
      audio.pause();
    }
  }, [currentTrack.previewUrl, isPlaying]);

  // Smooth progress timer for synchronized karaoke lyrics & Up-Next queue advancement
  useEffect(() => {
    if (!isPlaying) return;
    const id = window.setInterval(() => {
      setProgressSec((prev) => {
        if (prev + 1 >= currentTrack.durationSec) {
          if (queue.length > 0) {
            const [nextQueued, ...rest] = queue;
            setQueue(rest);
            setTracks((list) => {
              const existingIdx = list.findIndex((t) => t.id === nextQueued.id);
              if (existingIdx >= 0) {
                setCurrentTrackIndex(existingIdx);
                return list;
              }
              setCurrentTrackIndex(list.length);
              return [...list, nextQueued];
            });
          } else {
            setCurrentTrackIndex((idx) => (idx + 1) % tracks.length);
          }
          return 0;
        }
        return prev + 1;
      });
    }, 1000);
    return () => window.clearInterval(id);
  }, [isPlaying, currentTrack.durationSec, queue, tracks.length]);

  // Activity job elapsed timer
  useEffect(() => {
    const id = window.setInterval(() => {
      setActivityJobs((prev) =>
        prev.map((job) =>
          job.status === "working" ? { ...job, elapsedSec: job.elapsedSec + 1 } : job
        )
      );
    }, 1000);
    return () => window.clearInterval(id);
  }, []);

  // Power countdown timer
  useEffect(() => {
    if (!powerCountdown) return;
    const id = window.setInterval(() => {
      setPowerCountdown((curr) => {
        if (!curr) return null;
        if (curr.secondsLeft <= 1) {
          if (curr.action === "restart") {
            sayAsJango("Restart countdown completed. Locking workspace session.", "surprised");
            setDesktopLocked(true);
          } else {
            sayAsJango("Shutdown countdown completed. Entering standby.", "sleepy");
            setDesktopLocked(true);
          }
          return null;
        }
        return { ...curr, secondsLeft: curr.secondsLeft - 1 };
      });
    }, 1000);
    return () => window.clearInterval(id);
  }, [powerCountdown, sayAsJango]);

  // Break warning 1-minute countdown -> launches break overlay
  useEffect(() => {
    if (!breakWarningVisible) return;
    const id = window.setInterval(() => {
      setBreakWarningSeconds((s) => {
        if (s <= 1) {
          setBreakWarningVisible(false);
          setBreakSecondsLeft(settings.breakDurationSeconds);
          setBreakActive(true);
          setBreakPostponedOnce(false);
          return 60;
        }
        return s - 1;
      });
    }, 1000);
    return () => window.clearInterval(id);
  }, [breakWarningVisible, settings.breakDurationSeconds]);

  // Active Healthy Break countdown
  useEffect(() => {
    if (!breakActive) return;
    const id = window.setInterval(() => {
      setBreakSecondsLeft((s) => {
        if (s <= 1) {
          setBreakActive(false);
          sayAsJango("Break complete! Great job resting your eyes and shoulders.", "happy");
          return settings.breakDurationSeconds;
        }
        return s - 1;
      });
    }, 1000);
    return () => window.clearInterval(id);
  }, [breakActive, settings.breakDurationSeconds, sayAsJango]);

  // Stop Watch & Help cleanly
  const stopWatchScreen = useCallback((quiet = false) => {
    if (watchIntervalRef.current !== null) {
      window.clearInterval(watchIntervalRef.current);
      watchIntervalRef.current = null;
    }
    if (watchAutoStopRef.current !== null) {
      window.clearTimeout(watchAutoStopRef.current);
      watchAutoStopRef.current = null;
    }
    if (watchStreamRef.current) {
      watchStreamRef.current.getTracks().forEach((t) => t.stop());
      watchStreamRef.current = null;
    }
    watchVideoRef.current = null;
    watchPrevLumaRef.current = null;
    setSettings((s) => (s.watchScreenActive ? { ...s, watchScreenActive: false } : s));
    if (!quiet) {
      sayAsJango("Stopped watching your screen.", "neutral", 3200);
    }
  }, [sayAsJango]);

  // Start Watch & Help (captures changed frames every ~5s, auto-stops after durationMinutes)
  const startWatchScreen = useCallback(
    async (durationMinutes = 60, focusContext = "coding or homework") => {
      stopWatchScreen(true);
      if (!navigator.mediaDevices?.getDisplayMedia) {
        sayAsJango("Screen sharing is unavailable in this browser context.", "sad", 4000);
        return false;
      }
      try {
        const stream = await navigator.mediaDevices.getDisplayMedia({
          video: { frameRate: 2 },
          audio: false,
        });
        watchStreamRef.current = stream;
        watchFingerprintsRef.current = [];
        watchPrevLumaRef.current = null;

        const video = document.createElement("video");
        video.srcObject = stream;
        video.muted = true;
        await video.play().catch(() => {});
        watchVideoRef.current = video;

        stream.getVideoTracks()[0]?.addEventListener("ended", () => {
          stopWatchScreen(true);
        });

        setSettings((s) => ({ ...s, watchScreenActive: true }));
        const mins = Math.max(1, Math.min(180, Math.round(durationMinutes)));
        sayAsJango(
          `Watching your screen for clear mistakes (${mins}m max). Say "stop watching" anytime.`,
          "happy",
          4200
        );

        watchAutoStopRef.current = window.setTimeout(() => {
          stopWatchScreen(false);
        }, mins * 60_000);

        const lumaCanvas = document.createElement("canvas");
        lumaCanvas.width = 16;
        lumaCanvas.height = 16;
        const lumaCtx = lumaCanvas.getContext("2d", { willReadFrequently: true });

        const captureCanvas = document.createElement("canvas");
        const captureCtx = captureCanvas.getContext("2d");

        watchIntervalRef.current = window.setInterval(async () => {
          const v = watchVideoRef.current;
          if (!v || v.readyState < 2 || !lumaCtx || !captureCtx) return;

          // 16x16 luminance change check so unchanged screens are never uploaded
          lumaCtx.drawImage(v, 0, 0, 16, 16);
          const pixels = lumaCtx.getImageData(0, 0, 16, 16).data;
          const nextLuma = new Uint8Array(256);
          let diffSum = 0;
          const prev = watchPrevLumaRef.current;
          for (let i = 0; i < 256; i++) {
            const p = i * 4;
            const y = Math.round(0.299 * pixels[p] + 0.587 * pixels[p + 1] + 0.114 * pixels[p + 2]);
            nextLuma[i] = y;
            if (prev) diffSum += Math.abs(y - prev[i]);
          }
          watchPrevLumaRef.current = nextLuma;
          if (prev && diffSum / 256 < 4.5) return;

          const scale = Math.min(1, 1024 / Math.max(1, v.videoWidth));
          captureCanvas.width = Math.max(160, Math.round(v.videoWidth * scale));
          captureCanvas.height = Math.max(90, Math.round(v.videoHeight * scale));
          captureCtx.drawImage(v, 0, 0, captureCanvas.width, captureCanvas.height);
          const dataUrl = captureCanvas.toDataURL("image/jpeg", 0.68);
          const base64 = dataUrl.split(",")[1] || "";
          if (!base64) return;

          try {
            const resp = await fetch("/api/watch/analyze", {
              method: "POST",
              headers: { "Content-Type": "application/json" },
              body: JSON.stringify({
                imageBase64: base64,
                mimeType: "image/jpeg",
                focusContext,
                previousFingerprints: watchFingerprintsRef.current,
              }),
            });
            if (!resp.ok) return;
            const data = (await resp.json()) as {
              hasClearIssue?: boolean;
              category?: string;
              message?: string;
              fingerprint?: string;
            };
            if (!data.hasClearIssue || !data.message) return;
            const fp = (data.fingerprint || data.message).toLowerCase().slice(0, 120);
            if (watchFingerprintsRef.current.includes(fp)) return;
            watchFingerprintsRef.current = [...watchFingerprintsRef.current.slice(-14), fp];

            if (liveSessionRef.current?.injectPrompt(`Watch & Help noticed a clear mistake on screen: ${data.message}. Speak up briefly to help the user.`)) {
              setJangoMood("surprised");
            } else {
              sayAsJango(data.message, "surprised", 7500);
              pushDropletAlert({
                id: `alrt-watch-${Date.now()}`,
                title: `Watch & Help · ${data.category || "Spot Check"}`,
                body: data.message,
                source: "Watch & Help",
                category: "activity",
                timestamp: nowClock(),
                unread: true,
              });
            }
          } catch {
            // Skip transient frame check error
          }
        }, 5500);

        return true;
      } catch {
        sayAsJango("Screen watch cancelled.", "neutral", 2600);
        return false;
      }
    },
    [stopWatchScreen, sayAsJango, pushDropletAlert]
  );

  // Lock screen isolation: stop mic, voice live, screen watcher, claps, break, privacy cleanly
  const handleLockPc = useCallback(() => {
    stopWatchScreen(true);
    liveSessionRef.current?.stop();
    liveSessionRef.current = null;
    clapMonitorRef.current?.stop();
    setClapListening(false);
    setPowerCountdown(null);
    setBreakActive(false);
    setBreakWarningVisible(false);
    setPrivacyOpen(false);
    setDesktopLocked(true);
  }, [stopWatchScreen]);

  // Clap sequence handler (2 claps = lock/cancel, 3 claps = restart, 4 claps = start/stop Gemini Live)
  const handleClapAction = useCallback(
    (action: "lock_or_cancel" | "restart_countdown" | "toggle_talk") => {
      if (desktopLocked || voiceStatus === "speaking") return;
      if (action === "toggle_talk") {
        toggleVoiceLiveRef.current();
      } else if (action === "lock_or_cancel") {
        if (powerCountdown) {
          setPowerCountdown(null);
          sayAsJango("Double clap detected — power countdown cancelled.", "happy");
        } else {
          sayAsJango("Double clap detected — locking desktop.", "surprised");
          window.setTimeout(() => handleLockPc(), 450);
        }
      } else {
        setPowerCountdown({ action: "restart", secondsLeft: 10 });
        sayAsJango("Triple clap detected — restart countdown started (10s).", "surprised");
      }
    },
    [desktopLocked, voiceStatus, powerCountdown, sayAsJango, handleLockPc]
  );

  // Sync optional local Web Audio clap monitor cleanly (suppressed while talking or playing)
  useEffect(() => {
    if (!settings.clapControlsEnabled || desktopLocked || isPlaying || voiceStatus !== "disconnected") {
      clapMonitorRef.current?.stop();
      setClapListening(false);
      setClapLevel(0);
      return;
    }
    const monitor = new LocalMicrophoneClapMonitor();
    clapMonitorRef.current = monitor;
    let active = true;
    monitor
      .start({
        isSuppressed: () => desktopLocked || isPlaying || voiceStatus !== "disconnected",
        onLevel: (lvl) => setClapLevel(lvl),
        onAction: (action) =>
          handleClapAction(
            action === "double_clap"
              ? "lock_or_cancel"
              : action === "triple_clap"
              ? "restart_countdown"
              : "toggle_talk"
          ),
      })
      .then((ok) => {
        if (active) setClapListening(ok);
      })
      .catch(() => {
        if (active) setClapListening(false);
      });

    return () => {
      active = false;
      monitor.stop();
    };
  }, [settings.clapControlsEnabled, desktopLocked, isPlaying, voiceStatus, handleClapAction]);

  // Actions
  const handleFocusApp = useCallback(
    (id: string) => {
      setApps((prev) =>
        prev.map((a) => ({
          ...a,
          isFocused: a.id === id,
        }))
      );
      const found = apps.find((a) => a.id === id);
      if (found) {
        sayAsJango(`Switched to ${found.name}.`, "neutral", 3200);
      }
    },
    [apps, sayAsJango]
  );

  const handleCloseApp = useCallback(
    (id: string) => {
      const target = apps.find((a) => a.id === id);
      setApps((prev) => {
        const remaining = prev.filter((a) => a.id !== id);
        if (remaining.length > 0 && !remaining.some((r) => r.isFocused)) {
          remaining[0] = { ...remaining[0], isFocused: true };
        }
        return remaining;
      });
      if (target) {
        sayAsJango(`Closed ${target.name}.`, "neutral", 3000);
      }
    },
    [apps, sayAsJango]
  );

  const handlePlayTrack = useCallback((track: MediaTrackItem) => {
    setTracks((prev) => {
      const idx = prev.findIndex((t) => t.id === track.id);
      if (idx >= 0) {
        setCurrentTrackIndex(idx);
        return prev;
      }
      setCurrentTrackIndex(prev.length);
      return [...prev, track];
    });
    setProgressSec(0);
    setIsPlaying(true);
    setActiveTab("media");
  }, []);

  const handleSendChatReply = useCallback(
    (conversationId: string, text: string) => {
      const clean = text.trim();
      if (!clean) return;
      setConversations((prev) =>
        prev.map((c) =>
          c.id === conversationId
            ? {
                ...c,
                unreadCount: 0,
                messages: [
                  ...c.messages,
                  {
                    id: `out-${Date.now()}`,
                    sender: "You",
                    text: clean,
                    timestamp: nowClock(),
                    outgoing: true,
                  },
                ],
              }
            : c
        )
      );
    },
    []
  );

  const handleAddTodo = useCallback(
    (rawInput: string, preset?: "15m" | "1h" | "tonight" | "tomorrow") => {
      const parsed = parseNaturalLanguageTodo(rawInput);
      const quick = preset ? buildQuickScheduleMs(preset) : null;
      const newTodo: TodoTaskItem = {
        id: `todo-${Date.now()}`,
        title: parsed.title,
        rawInput,
        dueAtMs: quick ? quick.dueAtMs : parsed.dueAtMs,
        dueLabel: quick ? quick.dueLabel : parsed.dueLabel,
        completed: false,
        createdAtMs: Date.now(),
      };
      setTodos((prev) => [newTodo, ...prev]);
      sayAsJango(`Added reminder: ${newTodo.title} (${newTodo.dueLabel}).`, "happy");
    },
    [sayAsJango]
  );

  // Phone Link actions (private local Wi-Fi pairing, Find My Phone, Send to Phone)
  const handleFindMyPhone = useCallback(() => {
    if (!settings.phoneLinked) {
      sayAsJango(
        `Pair your phone first in Control → Phone with code ${settings.phonePairingCode}.`,
        "neutral",
        4200
      );
      return;
    }
    sayAsJango(`Ringing ${settings.phoneName} loudly and vibrating for 30 seconds.`, "surprised", 4200);
    pushDropletAlert({
      id: `alrt-findphone-${Date.now()}`,
      title: `Find My Phone · ${settings.phoneName}`,
      body: "Ringing at full volume (even on silent) and vibrating for 30 seconds.",
      source: "Phone Link",
      category: "device",
      timestamp: nowClock(),
      unread: true,
    });
  }, [settings.phoneLinked, settings.phoneName, settings.phonePairingCode, sayAsJango, pushDropletAlert]);

  const handleSendToPhone = useCallback(
    (kind: "link" | "file", value: string) => {
      if (!settings.phoneLinked) {
        sayAsJango(
          `Pair your phone on the same Wi-Fi first (code ${settings.phonePairingCode}).`,
          "neutral",
          4000
        );
        return;
      }
      sayAsJango(
        kind === "link"
          ? `Sent link to ${settings.phoneName} over local Wi-Fi.`
          : `Sent "${value}" to ${settings.phoneName} (Download/Notch).`,
        "happy",
        3800
      );
      pushDropletAlert({
        id: `alrt-sendphone-${Date.now()}`,
        title: `Sent to ${settings.phoneName}`,
        body: kind === "link" ? value : `Saved to Download/Notch/${value}`,
        source: "Phone Link",
        category: "device",
        timestamp: nowClock(),
        unread: true,
      });
    },
    [settings.phoneLinked, settings.phoneName, settings.phonePairingCode, sayAsJango, pushDropletAlert]
  );

  const handleForgetConversations = useCallback(() => {
    setUserMemory((prev) => ({
      ...prev,
      longTermNotes: [],
      recentConversations: [],
    }));
    sayAsJango("Cleared all saved conversations and long-term notes.", "neutral", 3600);
  }, [sayAsJango]);

  // Voice Live Session launcher (supports custom initial prompts for due to-dos / proactive check-ins)
  const startVoiceLiveSession = useCallback(
    (customInitialPrompt?: string) => {
      if (liveSessionRef.current) {
        if (customInitialPrompt) {
          liveSessionRef.current.injectPrompt(customInitialPrompt);
        }
        return;
      }

      liveUserBufRef.current = "";
      liveAssistantBufRef.current = "";

      const session = new LiveVoiceSession({
        isMusicPlaying: () => isPlayingRef.current,
        onStatusChange: (st) => {
          setVoiceStatus(st);
          if (st === "speaking") setJangoMood("happy");
        },
        onInputTranscript: (delta) => {
          setLiveAssistantCaption("");
          setLiveUserCaption((prev) => {
            const merged = mergeTranscriptSegment(prev, delta);
            liveUserBufRef.current = merged;
            return merged;
          });
        },
        onOutputTranscript: (delta) => {
          setLiveUserCaption("");
          setLiveAssistantCaption((prev) => {
            const merged = mergeTranscriptSegment(prev, delta);
            liveAssistantBufRef.current = merged;
            return merged;
          });
        },
        onTurnComplete: () => {
          const uText = liveUserBufRef.current.trim();
          const aText = liveAssistantBufRef.current.trim();
          liveUserBufRef.current = "";
          liveAssistantBufRef.current = "";
          if (uText || aText) {
            setUserMemory((prev) => {
              const next = [...prev.recentConversations];
              if (uText) next.push({ role: "user", text: uText, timestamp: nowClock() });
              if (aText) next.push({ role: "assistant", text: aText, timestamp: nowClock() });
              return {
                ...prev,
                introduced: true,
                recentConversations: next.slice(-300),
              };
            });
          }
        },
        onToolCall: async (call) => {
          const args = call.args ?? {};
          switch (call.name) {
            case "set_volume": {
              const mute = typeof args.mute === "boolean" ? args.mute : undefined;
              const lvl =
                typeof args.level === "number"
                  ? Math.max(0, Math.min(100, Math.round(args.level)))
                  : undefined;
              setSettings((s) => ({
                ...s,
                ...(lvl !== undefined ? { volume: lvl, muted: lvl === 0 } : {}),
                ...(mute !== undefined ? { muted: mute } : {}),
              }));
              return mute ? "Volume muted." : `Volume set to ${lvl ?? settings.volume}%.`;
            }
            case "set_brightness": {
              const lvl =
                typeof args.level === "number"
                  ? Math.max(10, Math.min(100, Math.round(args.level)))
                  : 80;
              setSettings((s) => ({ ...s, brightness: lvl }));
              return `Screen brightness set to ${lvl}%.`;
            }
            case "play_music": {
              const query = String(args.query ?? "").trim();
              if (!query) {
                setIsPlaying(true);
                return "Resumed playback while keeping our voice chat open.";
              }
              try {
                const resp = await fetch(`/api/search/youtube?q=${encodeURIComponent(query)}`);
                if (resp.ok) {
                  const data = (await resp.json()) as { results?: MediaTrackItem[] };
                  if (data.results && data.results.length > 0) {
                    handlePlayTrack(data.results[0]);
                    return `Playing ${data.results[0].title} by ${data.results[0].artist}. Live chat stays open — say 'stop it' or 'next song' anytime.`;
                  }
                }
              } catch {
                // Fall back to local track
              }
              setIsPlaying(true);
              return `Started music playback for "${query}". Live chat stays open.`;
            }
            case "control_media": {
              const act = String(args.action ?? "play_pause").toLowerCase();
              if (act.includes("next")) {
                setCurrentTrackIndex((i) => (i + 1) % tracks.length);
                setProgressSec(0);
                setIsPlaying(true);
              } else if (act.includes("prev")) {
                setCurrentTrackIndex((i) => (i - 1 + tracks.length) % tracks.length);
                setProgressSec(0);
                setIsPlaying(true);
              } else if (act.includes("stop") || act.includes("pause")) {
                setIsPlaying(false);
              } else {
                setIsPlaying((p) => !p);
              }
              return `Executed media action: ${act}.`;
            }
            case "add_todo": {
              const title = String(args.title ?? "New reminder");
              handleAddTodo(title);
              return `Added reminder: ${title}.`;
            }
            case "open_app": {
              const target = String(args.name ?? "").toLowerCase();
              const match = apps.find((a) => a.name.toLowerCase().includes(target));
              if (match) handleFocusApp(match.id);
              return `Focused ${match ? match.name : args.name}.`;
            }
            case "switch_tab": {
              const tab = String(args.tab ?? "media").toLowerCase() as NotchTabId;
              setNotchState("expanded");
              setActiveTab(tab);
              return `Opened ${tab} tab.`;
            }
            case "control_power": {
              const act = String(args.action ?? "").toLowerCase();
              if (act === "restart" || act === "shutdown") {
                return "Restart and shut down are not voice actions for safety — please use the Control tab buttons or hand/clap gestures.";
              }
              if (act === "lock") {
                handleLockPc();
                return "Locking desktop.";
              }
              if (act === "cancel") {
                setPowerCountdown(null);
                return "Cancelled countdown.";
              }
              setPrivacyOpen(true);
              return "Entered standby.";
            }
            case "toggle_roaming": {
              const roam = Boolean(args.roam);
              setSettings((s) => ({ ...s, companionRoaming: roam }));
              return roam
                ? "3D robot companion is now roaming."
                : "Docked companion back to Notch.";
            }
            case "start_break": {
              setBreakSecondsLeft(settings.breakDurationSeconds);
              setBreakActive(true);
              return "Started healthy break overlay.";
            }
            case "open_privacy_standby": {
              setPrivacyOpen((v) => !v);
              return "Toggled Privacy Standby screen.";
            }
            case "watch_screen": {
              const enabled = Boolean(args.enabled);
              if (!enabled) {
                stopWatchScreen(false);
                return "Stopped watching the screen.";
              }
              const mins =
                typeof args.durationMinutes === "number" ? args.durationMinutes : 60;
              const ctx = typeof args.context === "string" ? args.context : "coding or homework";
              const ok = await startWatchScreen(mins, ctx);
              return ok
                ? `Watching your screen for ${mins} minutes for clear mistakes.`
                : "Could not start screen sharing.";
            }
            case "find_my_phone": {
              handleFindMyPhone();
              return settings.phoneLinked
                ? `Ringing ${settings.phoneName} loudly and vibrating for 30 seconds.`
                : `Phone is not linked yet. Pair in Control → Phone with code ${settings.phonePairingCode}.`;
            }
            case "send_to_phone": {
              const kind = String(args.kind ?? "link").toLowerCase() === "file" ? "file" : "link";
              const val = String(args.value ?? "").trim();
              handleSendToPhone(kind, val);
              return settings.phoneLinked
                ? `Sent ${kind} "${val}" to ${settings.phoneName}.`
                : `Phone is not linked yet.`;
            }
            case "save_contact_nickname": {
              const nickname = String(args.nickname ?? "").trim();
              const realName = String(args.realName ?? "").trim();
              const rawPlatform = String(args.platform ?? "WhatsApp").trim();
              const platform = (["WhatsApp", "Instagram", "Telegram", "Messenger"].find(
                (p) => p.toLowerCase() === rawPlatform.toLowerCase()
              ) || "WhatsApp") as ChatConversation["platform"];
              const handleOrPhone =
                typeof args.handleOrPhone === "string" ? args.handleOrPhone.trim() : undefined;
              if (!nickname || !realName) return "Need both a nickname and name.";
              setUserMemory((prev) => ({
                ...prev,
                contacts: [
                  ...(prev.contacts ?? []).filter(
                    (c) => c.nickname.toLowerCase() !== nickname.toLowerCase()
                  ),
                  { nickname, realName, platform, handleOrPhone },
                ],
              }));
              return `Saved nickname: ${nickname} is ${realName} on ${platform}.`;
            }
            case "draft_message": {
              const recipientRaw = String(args.recipient ?? "").trim();
              const text = String(args.text ?? "").trim();
              if (!recipientRaw || !text) return "Need a recipient and message text.";
              const contactMatch = (userMemory.contacts ?? []).find(
                (c) =>
                  c.nickname.toLowerCase() === recipientRaw.toLowerCase() ||
                  c.realName.toLowerCase().includes(recipientRaw.toLowerCase())
              );
              const targetName = contactMatch ? contactMatch.realName : recipientRaw;
              const targetPlatform =
                contactMatch?.platform ||
                ((["WhatsApp", "Instagram", "Telegram", "Messenger"].find(
                  (p) => p.toLowerCase() === String(args.platform ?? "").toLowerCase()
                ) || "WhatsApp") as ChatConversation["platform"]);
              const conv = conversations.find(
                (c) =>
                  c.contactName.toLowerCase().includes(targetName.toLowerCase()) ||
                  targetName.toLowerCase().includes(c.contactName.toLowerCase())
              );
              const staged: PendingChatConfirmation = {
                conversationId: conv?.id || `chat-nick-${Date.now()}`,
                contactName: contactMatch ? `${contactMatch.nickname} (${contactMatch.realName})` : targetName,
                platform: conv?.platform || targetPlatform,
                draftText: text,
              };
              setPendingChatConfirm(staged);
              pendingChatRef.current = staged;
              return `Staged draft (NOT sent yet). Read this back verbatim and ask 'Send it?': To ${staged.contactName} on ${staged.platform}: "${staged.draftText}"`;
            }
            case "update_message_draft": {
              const newText = String(args.text ?? "").trim();
              const current = pendingChatRef.current;
              if (!current) return "No message draft is currently staged.";
              const updated = { ...current, draftText: newText };
              setPendingChatConfirm(updated);
              pendingChatRef.current = updated;
              return `Updated draft (NOT sent yet). Read this back verbatim and ask 'Send it?': To ${updated.contactName} on ${updated.platform}: "${updated.draftText}"`;
            }
            case "confirm_send_message": {
              const current = pendingChatRef.current;
              if (!current) return "There is no pending message draft to send.";
              if (!args.confirmed) {
                setPendingChatConfirm(null);
                pendingChatRef.current = null;
                return "Cancelled the staged message draft.";
              }
              const exists = conversations.some((c) => c.id === current.conversationId);
              if (exists) {
                handleSendChatReply(current.conversationId, current.draftText);
              } else {
                setConversations((prev) => [
                  {
                    id: current.conversationId,
                    platform: current.platform,
                    contactName: current.contactName,
                    supportsDirectReply: true,
                    unreadCount: 0,
                    messages: [
                      {
                        id: `out-${Date.now()}`,
                        sender: "You",
                        text: current.draftText,
                        timestamp: nowClock(),
                        outgoing: true,
                      },
                    ],
                  },
                  ...prev,
                ]);
              }
              setPendingChatConfirm(null);
              pendingChatRef.current = null;
              return `Sent message to ${current.contactName} on ${current.platform}.`;
            }
            case "read_latest_messages": {
              const q = String(args.contact ?? "").trim().toLowerCase();
              const contactMatch = (userMemory.contacts ?? []).find(
                (c) => c.nickname.toLowerCase() === q
              );
              const lookup = (contactMatch?.realName || q).toLowerCase();
              const matches = lookup
                ? conversations.filter((c) => c.contactName.toLowerCase().includes(lookup))
                : conversations.slice(0, 4);
              if (matches.length === 0) {
                return lookup
                  ? `No recent messages found from ${args.contact}.`
                  : "No recent messages.";
              }
              return matches
                .map((c) => {
                  const last = c.messages[c.messages.length - 1];
                  return `${c.contactName} on ${c.platform}: "${last?.text || "(empty)"}"`;
                })
                .join(" | ");
            }
            case "write_document": {
              const res = await createAndDownloadSafeDocument({
                title: String(args.title ?? "Document"),
                folder: typeof args.folder === "string" ? args.folder : "Documents",
                format: typeof args.format === "string" ? args.format : "docx",
                content: String(args.content ?? ""),
                overwrite: Boolean(args.overwrite),
                existingNames: shelfItems.map((s) => s.name),
              });
              if (res.ok) {
                setShelfItems((prev) => [
                  {
                    id: `shelf-doc-${Date.now()}`,
                    kind: "file",
                    name: res.fileName,
                    pathOrContent: res.virtualPath,
                    sizeLabel: res.sizeLabel,
                    addedAt: `Today · ${nowClock()}`,
                  },
                  ...prev,
                ]);
              }
              return res.message;
            }
            case "update_user_profile": {
              setUserMemory((prev) => ({
                ...prev,
                ...(typeof args.userName === "string" && args.userName.trim()
                  ? { name: args.userName.trim() }
                  : {}),
                ...(typeof args.assistantName === "string" && args.assistantName.trim()
                  ? { assistantName: args.assistantName.trim() }
                  : {}),
                ...(typeof args.hobby === "string" &&
                args.hobby.trim() &&
                !prev.hobbies.some((h) => h.toLowerCase() === String(args.hobby).trim().toLowerCase())
                  ? { hobbies: [...prev.hobbies, String(args.hobby).trim()] }
                  : {}),
              }));
              return "Updated your local profile.";
            }
            case "save_long_term_note": {
              const note = String(args.note ?? "").trim();
              if (!note) return "No note provided.";
              setUserMemory((prev) => ({
                ...prev,
                longTermNotes: [...prev.longTermNotes, note],
              }));
              return `Saved long-term goal/note: ${note}`;
            }
            case "complete_long_term_note": {
              const q = String(args.query ?? "").trim().toLowerCase();
              setUserMemory((prev) => ({
                ...prev,
                longTermNotes: prev.longTermNotes.filter((n) => !n.toLowerCase().includes(q)),
              }));
              return `Marked matching goal/note as completed and removed it.`;
            }
            case "search_past_chats": {
              const q = String(args.query ?? "").trim().toLowerCase();
              const hits = userMemory.recentConversations
                .filter((m) => m.text.toLowerCase().includes(q))
                .slice(-6);
              return hits.length > 0
                ? hits.map((h) => `[${h.timestamp}] ${h.role}: ${h.text}`).join(" | ")
                : `No past conversation turns matched "${args.query}".`;
            }
            case "forget_conversations": {
              handleForgetConversations();
              return "Forgot all saved conversations and long-term notes.";
            }
            default:
              return `Completed ${call.name}.`;
          }
        },
        onAutoEnded: (reason) => {
          sayAsJango(reason, "neutral", 4500);
          setVoiceStatus("disconnected");
          setLiveUserCaption("");
          setLiveAssistantCaption("");
        },
        onError: (msg) => {
          sayAsJango(msg, "sad", 6000);
          setVoiceStatus("disconnected");
        },
      });
      liveSessionRef.current = session;
      const recentExchanges = userMemory.recentConversations
        .slice(-6)
        .map((c) => `${c.role}: ${c.text}`)
        .join(" | ");
      const contactsSummary = (userMemory.contacts ?? [])
        .map((c) => `${c.nickname}=${c.realName} (${c.platform})`)
        .join(", ");
      const contextNote = `Assistant name: ${userMemory.assistantName || "Notch"}. User: ${
        userMemory.name
      }. Hobbies: ${userMemory.hobbies.join(", ")}. Nicknames: ${
        contactsSummary || "none"
      }. Long-term goals: ${userMemory.longTermNotes.join("; ") || "none"}. Recent memory: ${
        recentExchanges || "first conversation"
      }. Active todos: ${todos
        .filter((t) => !t.completed)
        .map((t) => `${t.title} (${t.dueLabel})`)
        .join("; ")}.`;
      void session.start(
        contextNote,
        settings.geminiVoiceName || "Kore",
        customInitialPrompt
      );
    },
    [
      userMemory,
      apps,
      todos,
      tracks.length,
      conversations,
      shelfItems,
      settings.volume,
      settings.breakDurationSeconds,
      settings.geminiVoiceName,
      settings.phoneLinked,
      settings.phoneName,
      settings.phonePairingCode,
      sayAsJango,
      handleAddTodo,
      handleFocusApp,
      handleLockPc,
      handlePlayTrack,
      handleSendChatReply,
      handleFindMyPhone,
      handleSendToPhone,
      handleForgetConversations,
      startWatchScreen,
      stopWatchScreen,
    ]
  );

  // Voice Live Session toggle (Talk with the Notch · Gemini 3.8 Live)
  const handleToggleVoiceLive = useCallback(() => {
    if (voiceStatus !== "disconnected") {
      liveSessionRef.current?.stop();
      liveSessionRef.current = null;
      setVoiceStatus("disconnected");
      setLiveUserCaption("");
      setLiveAssistantCaption("");
      return;
    }
    startVoiceLiveSession();
  }, [voiceStatus, startVoiceLiveSession]);

  // Proactive check-in starter (<= 3/day, tries Google Search grounding first on server)
  const handleTriggerProactiveChat = useCallback(async () => {
    const todayKey = new Date().toISOString().slice(0, 10);
    const usedToday =
      userMemory.proactiveDateKey === todayKey ? userMemory.proactiveCountToday ?? 0 : 0;
    if (usedToday >= 3) {
      sayAsJango("Daily limit reached (3 proactive check-ins per day).", "neutral", 3500);
      return;
    }
    try {
      const resp = await fetch("/api/proactive-starter", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          userName: userMemory.name,
          assistantName: userMemory.assistantName || "Notch",
          hobbies: userMemory.hobbies,
          longTermNotes: userMemory.longTermNotes,
        }),
      });
      const data = (await resp.json()) as { starter?: string };
      const starter =
        data.starter || `Hey ${userMemory.name}! Want to catch up on your goals or hobbies?`;
      setUserMemory((prev) => ({
        ...prev,
        proactiveDateKey: todayKey,
        proactiveCountToday: usedToday + 1,
      }));
      sayAsJango(starter, "happy", 7000);
      if (liveSessionRef.current) {
        liveSessionRef.current.injectPrompt(`Start a friendly check-in using this idea: ${starter}`);
      }
    } catch {
      sayAsJango(`Hey ${userMemory.name}! How's your day going?`, "happy", 4500);
    }
  }, [userMemory, sayAsJango]);

  useEffect(() => {
    toggleVoiceLiveRef.current = handleToggleVoiceLive;
  }, [handleToggleVoiceLive]);

  // ============================================================================
  // v3.8.0: Real-Time Writing Copilot (Ctrl+Shift+G / "Fix my text")
  // ============================================================================
  const runWritingFix = useCallback(
    async (explicitText?: string, explicitTone?: WritingTone) => {
      const selected =
        typeof window !== "undefined" ? window.getSelection()?.toString().trim() ?? "" : "";
      const sourceText = (explicitText || selected || workspaceDraft).trim();
      const tone: WritingTone = explicitTone || settings.preferredWritingTone || "Natural";

      if (!sourceText) {
        sayAsJango("Select or type some text first, then press Ctrl+Shift+G.", "neutral", 3400);
        return;
      }

      setBrowserCopilotCard(null);
      setJangoMood("surprised");
      setWritingFixCard({
        originalText: sourceText,
        correctedText: "",
        changesSummary: "",
        corrections: [],
        tone,
        loading: true,
      });

      try {
        const resp = await fetch("/api/writing/fix", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ text: sourceText, tone, mode: "selection" }),
        });
        const data = (await resp.json()) as {
          correctedText?: string;
          changesSummary?: string;
          corrections?: Array<{ original: string; fixed: string; reason: string }>;
          error?: string;
        };
        if (!resp.ok || data.error || !data.correctedText) {
          setWritingFixCard((prev) =>
            prev
              ? {
                  ...prev,
                  loading: false,
                  error: data.error || "Writing Copilot could not polish this text right now.",
                }
              : null
          );
          setJangoMood("sad");
          return;
        }
        setWritingFixCard({
          originalText: sourceText,
          correctedText: data.correctedText,
          changesSummary: data.changesSummary || "Polished spelling, grammar, and clarity.",
          corrections: data.corrections || [],
          tone,
          loading: false,
        });
        setJangoMood("happy");
      } catch {
        setWritingFixCard((prev) =>
          prev
            ? {
                ...prev,
                loading: false,
                error: "Unable to reach the Writing Copilot service. Check your connection and retry.",
              }
            : null
        );
        setJangoMood("sad");
      }
    },
    [workspaceDraft, settings.preferredWritingTone, sayAsJango]
  );

  useEffect(() => {
    triggerWritingFixRef.current = (txt, tone) => {
      void runWritingFix(txt, tone);
    };
  }, [runWritingFix]);

  const handleAcceptWritingFix = useCallback(() => {
    if (!writingFixCard || !writingFixCard.correctedText) return;
    const prevDraft = workspaceDraft;
    const nextDraft = prevDraft.includes(writingFixCard.originalText)
      ? prevDraft.replace(writingFixCard.originalText, writingFixCard.correctedText)
      : writingFixCard.correctedText;
    setWorkspaceDraft(nextDraft);
    setAuditLog((prev) =>
      appendAuditEntry(prev, {
        category: "writing_fix",
        summary: `Replaced text (${writingFixCard.tone})`,
        undoable: true,
        undoPayload: {
          kind: "text_replace",
          previousValue: prevDraft,
          nextValue: nextDraft,
        },
      })
    );
    setWritingFixCard(null);
    sayAsJango("Replaced text cleanly. Click Undo anytime to revert.", "happy", 3400);
  }, [writingFixCard, workspaceDraft, sayAsJango]);

  // ============================================================================
  // v3.8.0: Profile-Aware Browser & Chat Copilot (Mandatory Human Approval Gate)
  // ============================================================================
  const runBrowserChatCopilot = useCallback(
    async (opts: {
      browser?: "chrome" | "edge";
      profileName?: string;
      platform?: "Instagram" | "WhatsApp" | "Telegram" | "Messenger";
      targetUrl?: string;
      contactName?: string;
      goal?: string;
    }) => {
      const browser = opts.browser ?? "chrome";
      const profileName = opts.profileName || settings.defaultChromeProfile || "Profile 1";
      const platform = opts.platform ?? "Instagram";
      const targetUrl =
        opts.targetUrl ||
        (platform === "WhatsApp"
          ? "https://web.whatsapp.com/"
          : "https://www.instagram.com/direct/inbox/");
      const contactName = opts.contactName || "Sara K.";
      const goal = opts.goal || "reply naturally";

      // Validate safe non-shell browser launch args first
      let launchSpec;
      try {
        launchSpec = buildSafeBrowserLaunchArgs(browser, profileName, targetUrl);
      } catch (err) {
        sayAsJango(
          err instanceof Error ? err.message : "Blocked unsafe browser profile launch.",
          "angry",
          4800
        );
        return;
      }

      // Find matching conversation messages (or thread context)
      const matchedConv =
        conversations.find(
          (c) =>
            c.contactName.toLowerCase().includes(contactName.toLowerCase()) ||
            contactName.toLowerCase().includes(c.contactName.toLowerCase())
        ) ?? conversations.find((c) => c.platform === platform);

      const threadMessages = matchedConv?.messages?.length
        ? matchedConv.messages
        : [
            {
              id: "ctx-1",
              sender: contactName,
              text: "Hey! Saw your story earlier — that dark desk setup looks super clean.",
              timestamp: "10:22",
            },
            {
              id: "ctx-2",
              sender: contactName,
              text: "Are you free to catch up later this week?",
              timestamp: "10:24",
            },
          ];

      setWritingFixCard(null);
      setJangoMood("surprised");
      sendGateRef.current.beginAnalysis(contactName, platform, launchSpec.profileDirectory);

      setAuditLog((prev) =>
        appendAuditEntry(prev, {
          category: "browser_launch",
          summary: `Opened ${launchSpec.executable} (${launchSpec.profileDirectory}) → ${platform}`,
          undoable: false,
        })
      );

      setBrowserCopilotCard({
        browser,
        profileName: launchSpec.profileDirectory,
        platform,
        targetUrl: launchSpec.url,
        contactName,
        goal,
        loading: true,
        moodSummary: "",
        vibeTag: "",
        recentTopics: [],
        responseStyle: "",
        suggestions: [],
        draftText: "",
        isEditing: false,
        awaitingApproval: false,
        conversationId: matchedConv?.id,
      });

      try {
        const resp = await fetch("/api/chat-copilot/analyze", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            contactName,
            platform,
            profileName: launchSpec.profileDirectory,
            goal,
            messages: threadMessages,
          }),
        });
        const data = (await resp.json()) as {
          moodSummary?: string;
          vibeTag?: string;
          recentTopics?: string[];
          responseStyle?: string;
          suggestions?: Array<{
            style: "Playful/Flirty" | "Warm & Genuine" | "Short & Witty";
            text: string;
          }>;
          recommendedMood?: "love" | "happy" | "neutral" | "surprised";
          error?: string;
        };

        if (!resp.ok || data.error) {
          setBrowserCopilotCard((prev) =>
            prev
              ? {
                  ...prev,
                  loading: false,
                  error: data.error || "Could not analyze the conversation right now.",
                }
              : null
          );
          setJangoMood("sad");
          return;
        }

        const suggestions = data.suggestions ?? [];
        const initialDraft = suggestions[0]?.text ?? "";
        if (initialDraft) {
          sendGateRef.current.stageDraft(initialDraft);
        }
        const wantsFlirty = /flirt|playful/i.test(goal);
        setJangoMood(wantsFlirty || data.recommendedMood === "love" ? "love" : "happy");

        setAuditLog((prev) =>
          appendAuditEntry(prev, {
            category: "chat_draft",
            summary: `Drafted ${platform} reply for ${contactName} (awaiting approval)`,
            undoable: false,
          })
        );

        setBrowserCopilotCard({
          browser,
          profileName: launchSpec.profileDirectory,
          platform,
          targetUrl: launchSpec.url,
          contactName,
          goal,
          loading: false,
          moodSummary: data.moodSummary || "Warm and friendly conversation.",
          vibeTag: data.vibeTag || "Warm Vibe",
          recentTopics: data.recentTopics || [],
          responseStyle: data.responseStyle || "Casual",
          suggestions,
          draftText: initialDraft,
          isEditing: false,
          awaitingApproval: true,
          conversationId: matchedConv?.id,
        });
      } catch {
        setBrowserCopilotCard((prev) =>
          prev
            ? {
                ...prev,
                loading: false,
                error: "Unable to reach Browser & Chat Copilot right now.",
              }
            : null
        );
        setJangoMood("sad");
      }
    },
    [conversations, settings.defaultChromeProfile, sayAsJango]
  );

  const handleApproveSendCopilot = useCallback(() => {
    if (!browserCopilotCard || !browserCopilotCard.draftText.trim()) return;
    try {
      const snap = sendGateRef.current.getSnapshot();
      if (snap.state !== "awaiting_approval" || snap.draftText !== browserCopilotCard.draftText.trim()) {
        sendGateRef.current.stageDraft(browserCopilotCard.draftText);
      }
      sendGateRef.current.approveExplicitly();
      sendGateRef.current.executeSend((approvedText) => {
        if (browserCopilotCard.conversationId) {
          handleSendChatReply(browserCopilotCard.conversationId, approvedText);
        } else {
          setConversations((prev) => [
            {
              id: `chat-copilot-${Date.now()}`,
              platform: browserCopilotCard.platform,
              contactName: browserCopilotCard.contactName,
              supportsDirectReply: true,
              unreadCount: 0,
              messages: [
                {
                  id: `out-${Date.now()}`,
                  sender: "You",
                  text: approvedText,
                  timestamp: nowClock(),
                  outgoing: true,
                },
              ],
            },
            ...prev,
          ]);
        }
      });

      setAuditLog((prev) =>
        appendAuditEntry(prev, {
          category: "chat_sent",
          summary: `Sent approved ${browserCopilotCard.platform} reply to ${browserCopilotCard.contactName}`,
          undoable: false,
        })
      );
      sayAsJango(
        `Sent your approved ${browserCopilotCard.platform} reply to ${browserCopilotCard.contactName}.`,
        "happy",
        3800
      );
      setBrowserCopilotCard(null);
      sendGateRef.current.reset();
    } catch (err) {
      sayAsJango(
        err instanceof Error ? err.message : "Send blocked until explicitly approved.",
        "sad",
        3600
      );
    }
  }, [browserCopilotCard, handleSendChatReply, sayAsJango]);

  const handleUndoLastAction = useCallback(() => {
    const latest = findLatestUndoableEntry(auditLog);
    if (!latest || !latest.undoPayload) {
      sayAsJango("Nothing recent to undo.", "neutral", 2400);
      return;
    }
    if (latest.undoPayload.kind === "text_replace") {
      setWorkspaceDraft(latest.undoPayload.previousValue);
    }
    setAuditLog((prev) => markAuditEntryUndone(prev, latest.id));
    sayAsJango(`Undid: ${latest.summary}.`, "happy", 3000);
  }, [auditLog, sayAsJango]);

  const ensureAutonomyEngine = useCallback(() => {
    if (!autonomyEngineRef.current) {
      autonomyEngineRef.current = new NovaAutonomyEngine({
        storage: new LocalStorageTaskStore(),
        onTaskUpdated: (snapshot) => {
          setActiveAutonomyTask(snapshot);
          if (autonomyEngineRef.current) {
            setAutonomyHistory(autonomyEngineRef.current.getHistory());
          }
        },
        onAudit: (category, summary) => {
          setAuditLog((prev) =>
            appendAuditEntry(prev, {
              category: "app_action",
              summary: `[${category}] ${summary}`,
              undoable: false,
            })
          );
        },
        executor: async (step, signal) => {
          await new Promise((r) => setTimeout(r, 220));
          if (signal.aborted) {
            return { success: false, output: "Cancelled." };
          }
          if (step.toolName === "list_running_apps") {
            const names = apps.map((a) => a.name).join(", ");
            return {
              success: true,
              output: `Detected ${apps.length} open app(s): ${names || "None"}.`,
            };
          }
          if (step.toolName === "check_project_folder") {
            return {
              success: true,
              output: `Verified ${step.target} (12 project folders ready).`,
            };
          }
          if (step.toolName === "launch_app") {
            setApps((prev) =>
              prev.map((a) => ({
                ...a,
                isFocused: a.name.toLowerCase().includes("code"),
              }))
            );
            return { success: true, output: `Focused ${step.target}.` };
          }
          if (step.toolName === "launch_browser_profile") {
            return {
              success: true,
              output: `Opened ${step.args.browser ?? "Chrome"} (${step.args.profile ?? "Profile 1"}) → ${step.target}.`,
            };
          }
          if (step.toolName === "start_focus_timer") {
            const mins = Number(step.args.minutes ?? 25) || 25;
            const label = step.args.label || "Focus check-in";
            const nowMs = Date.now();
            setTodos((prev) => [
              {
                id: `todo_${nowMs}`,
                title: label,
                rawInput: `${label} in ${mins}m`,
                dueLabel: `In ${mins} min`,
                dueAtMs: nowMs + mins * 60_000,
                completed: false,
                reminded: false,
                createdAtMs: nowMs,
              },
              ...prev,
            ]);
            return { success: true, output: `Scheduled ${mins}-minute focus check-in.` };
          }
          if (step.toolName === "inspect_downloads") {
            return {
              success: true,
              output:
                "Found 7 loose files in Downloads (Documents: 3, Images: 2, Archives: 1, Installers: 1).",
            };
          }
          if (step.toolName === "organize_downloads_move") {
            return {
              success: true,
              output:
                "Moved 7 files into Documents, Images, Archives, and Installers (0 overwritten, 0 failed).",
            };
          }
          return {
            success: true,
            output: `System check verified: ${apps.length} active windows, local assistant ready.`,
          };
        },
      });
      setAutonomyHistory(autonomyEngineRef.current.getHistory());
    }
    return autonomyEngineRef.current;
  }, [apps]);

  const refreshProviderStatus = useCallback(async () => {
    try {
      const resp = await fetch("/api/providers/status");
      if (!resp.ok) return;
      const data = (await resp.json()) as {
        providers?: Array<Partial<AiProviderDescriptor> & { id: AiProviderId }>;
      };
      if (Array.isArray(data.providers) && providerManagerRef.current) {
        providerManagerRef.current.updateProviderStatuses(data.providers);
        setProvidersList(providerManagerRef.current.listProviders());
      }
    } catch {
      // Ignore offline fetch
    }
  }, []);

  const handleRefreshGeminiModels = useCallback(async () => {
    try {
      const resp = await fetch("/api/providers/gemini/models?refresh=1");
      const data = (await resp.json()) as {
        ok?: boolean;
        models?: string[];
        source?: "live" | "default";
        error?: string | null;
      };
      const models = Array.isArray(data.models) && data.models.length > 0 ? data.models : ["gemini-4-hydrogen", "gemini-3.5-flash-lite"];
      const source: "live" | "default" = data.source === "live" ? "live" : "default";
      providerManagerRef.current?.updateProviderStatuses([
        { id: "gemini", models, modelsSource: source },
      ]);
      setProvidersList(providerManagerRef.current?.listProviders() ?? []);
      return { ok: Boolean(data.ok), count: models.length, source, error: data.error ?? undefined };
    } catch {
      return { ok: false, count: 2, source: "default" as const, error: "Server unreachable." };
    }
  }, []);

  const handleTestProvider = useCallback(
    async (provider: AiProviderId, model: string) => {
      try {
        const resp = await fetch("/api/providers/test", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ provider, model }),
        });
        const data = (await resp.json()) as {
          ok?: boolean;
          latencyMs?: number;
          replyPreview?: string;
          error?: string;
          errorCode?: string;
        };
        if (resp.ok && data.ok) {
          providerManagerRef.current?.updateProviderStatuses([
            {
              id: provider,
              status: "connected",
              lastLatencyMs: data.latencyMs ?? 0,
              lastError: null,
              lastErrorCode: null,
            },
          ]);
          setProvidersList(providerManagerRef.current?.listProviders() ?? []);
          return {
            ok: true,
            latencyMs: data.latencyMs ?? 0,
            message: "Connected",
            replyPreview: data.replyPreview,
          };
        }
        const err = data.error || "Connection test failed.";
        providerManagerRef.current?.updateProviderStatuses([
          { id: provider, status: "error", lastError: err },
        ]);
        setProvidersList(providerManagerRef.current?.listProviders() ?? []);
        return { ok: false, message: err, errorCode: data.errorCode };
      } catch {
        return { ok: false, message: "Server unreachable.", errorCode: "network_error" };
      }
    },
    []
  );

  const runAutonomousWorkflow = useCallback(
    async (goal: string) => {
      const engine = ensureAutonomyEngine();
      const focusedApp = apps.find((a) => a.isFocused) ?? apps[0];
      const ctxSnap = contextEngineRef.current?.buildContext(
        {
          activeApp: focusedApp?.name,
          activeWindowTitle: focusedApp?.windowTitle,
          selectedScreenSummary: privacyState.captureActive
            ? `Authorized window: ${privacyState.selectedWindowTitle}`
            : undefined,
          userDocuments,
          activeTask: activeAutonomyTask,
        },
        goal
      );

      setWritingFixCard(null);
      setBrowserCopilotCard(null);
      const result = await engine.runGoal(
        goal,
        settings.defaultChromeProfile || "Profile 1",
        ctxSnap
          ? { contextSummary: ctxSnap.promptContextBlock, memoryHints: ctxSnap.memoryHints }
          : undefined
      );
      setAutonomyHistory(engine.getHistory());
      if (result.status === "Completed" && memoryManagerRef.current) {
        memoryManagerRef.current.addEntry({
          category: "completed_tasks",
          title: result.goal,
          content: result.finalReport,
          source: "autonomy_completed_task",
          approvedByUser: true,
        });
        setStructuredMemories(memoryManagerRef.current.list());
      }
      if (result.finalReport) {
        sayAsJango(
          result.finalReport,
          result.status === "Completed" ? "happy" : result.status === "Failed" ? "sad" : "neutral",
          4200
        );
      }
      return result;
    },
    [
      activeAutonomyTask,
      apps,
      ensureAutonomyEngine,
      privacyState.captureActive,
      privacyState.selectedWindowTitle,
      sayAsJango,
      settings.defaultChromeProfile,
      userDocuments,
    ]
  );

  useEffect(() => {
    if (!proactiveEngineRef.current || !memoryManagerRef.current) return;
    const overdue = todos
      .filter((t) => !t.completed && t.dueAtMs !== null && t.dueAtMs <= Date.now())
      .map((t) => ({ id: t.id, title: t.title, dueLabel: t.dueLabel }));
    const projectMemories = memoryManagerRef.current.list("projects");
    const suggestions = proactiveEngineRef.current.evaluate({
      overdueTodos: overdue,
      resumableTasks: autonomyHistory.filter((t) => t.resumable),
      completedTasks: autonomyHistory.filter((t) => t.status === "Completed"),
      selectedDocuments: userDocuments,
      activeProjectNotes: projectMemories,
    });
    if (suggestions.length > 0) {
      setProactiveSuggestions((prev) => {
        const seen = new Set(prev.map((s) => s.id));
        const merged = [...prev];
        for (const s of suggestions) {
          if (!seen.has(s.id)) merged.unshift(s);
        }
        return merged.slice(0, 12);
      });
    }
  }, [autonomyHistory, todos, userDocuments]);

  // Structured Assistant Command Execution (/api/notch/assistant + v3.8.0 Copilot Routing + Phase 1 Autonomy Engine)
  const handleSubmitAssistantPrompt = useCallback(
    async (prompt: string) => {
      if (canPlanAutonomousWorkflow(prompt)) {
        await runAutonomousWorkflow(prompt);
        return;
      }

      const copilotIntent = parseCopilotCommand(
        prompt,
        settings.defaultChromeProfile || "Profile 1"
      );

      if (copilotIntent.kind === "confirm_send" && browserCopilotCard?.awaitingApproval) {
        handleApproveSendCopilot();
        return;
      }
      if (copilotIntent.kind === "cancel_send" && browserCopilotCard) {
        sendGateRef.current.cancel();
        setBrowserCopilotCard(null);
        sayAsJango("Cancelled drafted reply. Nothing was sent.", "neutral", 3000);
        return;
      }
      if (copilotIntent.kind === "undo_last") {
        handleUndoLastAction();
        return;
      }
      if (copilotIntent.kind === "writing_fix") {
        await runWritingFix(copilotIntent.rawTextToFix, copilotIntent.tone);
        return;
      }
      if (copilotIntent.kind === "browser_chat_copilot") {
        await runBrowserChatCopilot({
          browser: copilotIntent.browser,
          profileName: copilotIntent.profileName,
          platform: copilotIntent.platform,
          targetUrl: copilotIntent.targetUrl,
          contactName: copilotIntent.contactName,
          goal: copilotIntent.goal,
        });
        return;
      }

      assistantAbortRef.current?.abort();
      const abortController = new AbortController();
      assistantAbortRef.current = abortController;
      setAiBusy(true);
      try {
        const res = await fetch("/api/notch/assistant", {
          method: "POST",
          signal: abortController.signal,
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            prompt,
            memory: userMemory,
            provider: providerConfig.activeProvider,
            model: providerConfig.activeModel,
            fallbackProvider: providerConfig.fallbackProvider,
            fallbackModel: providerConfig.fallbackModel,
            context: {
              openApps: apps.map((a) => ({ name: a.name, focused: a.isFocused })),
              currentTrack: {
                title: currentTrack.title,
                artist: currentTrack.artist,
                isPlaying,
              },
              todos: todos.map((t) => ({
                title: t.title,
                dueLabel: t.dueLabel,
                completed: t.completed,
              })),
              chats: conversations.map((c) => ({
                id: c.id,
                contactName: c.contactName,
                platform: c.platform,
                unread: c.unreadCount,
              })),
              activityJobs: activityJobs.map((j) => ({
                app: j.app,
                title: j.title,
                status: j.status,
              })),
              settings: {
                volume: settings.volume,
                brightness: settings.brightness,
                wifiEnabled: settings.wifiEnabled,
                bluetoothEnabled: settings.bluetoothEnabled,
                darkMode: settings.darkMode,
              },
              attachedDocuments: userDocuments.map((d) => ({
                name: d.name,
                kind: d.kind,
                preview: (d.rawTextExcerpt || d.contentSummary).slice(0, 1500),
              })),
            },
          }),
        });

        const data = (await res.json()) as {
          action?: string;
          target?: string;
          value?: number;
          contactName?: string;
          draftText?: string;
          mood?: JangoMood;
          spokenReply?: string;
          searchedTrack?: MediaTrackItem | null;
          error?: string;
        };

        if (!res.ok || data.error) {
          sayAsJango(data.error || "Could not reach assistant right now.", "sad");
          return;
        }

        const mood = data.mood ?? "happy";
        const reply = data.spokenReply ?? "Done.";

        // Save to local memory history
        setUserMemory((prev) => ({
          ...prev,
          recentConversations: [
            ...prev.recentConversations.slice(-8),
            { role: "user", text: prompt, timestamp: nowClock() },
            { role: "assistant", text: reply, timestamp: nowClock() },
          ],
        }));

        switch (data.action) {
          case "open_app":
          case "focus_app": {
            const q = (data.target ?? "").toLowerCase();
            const match = apps.find((a) => a.name.toLowerCase().includes(q));
            if (match) handleFocusApp(match.id);
            break;
          }
          case "close_app": {
            const q = (data.target ?? "").toLowerCase();
            const match = apps.find((a) => a.name.toLowerCase().includes(q));
            if (match) handleCloseApp(match.id);
            break;
          }
          case "play_music": {
            if (data.searchedTrack) {
              handlePlayTrack(data.searchedTrack);
            } else {
              setIsPlaying(true);
            }
            break;
          }
          case "pause_music":
            setIsPlaying(false);
            break;
          case "next_track":
            setCurrentTrackIndex((i) => (i + 1) % tracks.length);
            setProgressSec(0);
            setIsPlaying(true);
            break;
          case "add_todo":
            if (data.target) handleAddTodo(data.target);
            break;
          case "complete_todo": {
            const q = (data.target ?? "").toLowerCase();
            setTodos((prev) =>
              prev.map((t) =>
                t.title.toLowerCase().includes(q) ? { ...t, completed: true } : t
              )
            );
            break;
          }
          case "list_todos":
            setActiveTab("todo");
            break;
          case "lock_pc":
            sayAsJango(reply, mood);
            window.setTimeout(() => handleLockPc(), 600);
            return;
          case "start_break":
            setBreakSecondsLeft(settings.breakDurationSeconds);
            setBreakActive(true);
            break;
          case "set_break_duration":
            if (typeof data.value === "number") {
              const clamped = Math.max(60, Math.min(900, Math.round(data.value)));
              setSettings((s) => ({ ...s, breakDurationSeconds: clamped }));
              if (breakActive) setBreakSecondsLeft(clamped);
            }
            break;
          case "set_volume":
            if (typeof data.value === "number") {
              setSettings((s) => ({
                ...s,
                muted: false,
                volume: Math.max(0, Math.min(100, Math.round(data.value!))),
              }));
            }
            break;
          case "set_brightness":
            if (typeof data.value === "number") {
              setSettings((s) => ({
                ...s,
                brightness: Math.max(10, Math.min(100, Math.round(data.value!))),
              }));
            }
            break;
          case "toggle_wifi":
            setSettings((s) => ({ ...s, wifiEnabled: !s.wifiEnabled }));
            break;
          case "toggle_bluetooth":
            setSettings((s) => ({ ...s, bluetoothEnabled: !s.bluetoothEnabled }));
            break;
          case "toggle_dark_mode":
            setSettings((s) => ({ ...s, darkMode: !s.darkMode }));
            break;
          case "open_privacy":
            setPrivacyOpen(true);
            break;
          case "query_activity":
            setActiveTab("activity");
            break;
          case "remember_note":
            if (data.target) {
              setUserMemory((prev) => ({
                ...prev,
                longTermNotes: [...prev.longTermNotes, data.target!],
              }));
            }
            break;
          case "take_screenshot":
            pushDropletAlert({
              id: `alrt-shot-${Date.now()}`,
              title: "Workspace Screenshot Saved",
              body: "Captured desktop frame to Pictures\\WindowsNotch-Captures.",
              source: "Windows Notch",
              category: "system",
              timestamp: nowClock(),
              unread: true,
            });
            break;
          case "draft_chat_reply": {
            const q = (data.contactName ?? "").toLowerCase();
            const conv =
              conversations.find((c) => c.contactName.toLowerCase().includes(q)) ??
              conversations[0];
            if (conv && data.draftText) {
              setPendingChatConfirm({
                conversationId: conv.id,
                contactName: conv.contactName,
                platform: conv.platform,
                draftText: data.draftText,
              });
              sayAsJango(
                `I drafted a ${conv.platform} message to ${conv.contactName}: "${data.draftText}". Please confirm before I send it.`,
                "neutral",
                7000
              );
              return;
            }
            break;
          }
          default:
            break;
        }

        sayAsJango(reply, mood);
      } catch (err) {
        if ((err as { name?: string })?.name === "AbortError") {
          return;
        }
        sayAsJango("Unable to reach the assistant right now.", "sad");
      } finally {
        if (assistantAbortRef.current === abortController) {
          assistantAbortRef.current = null;
          setAiBusy(false);
        }
      }
    },
    [
      userMemory,
      apps,
      currentTrack,
      isPlaying,
      todos,
      conversations,
      activityJobs,
      settings,
      breakActive,
      tracks.length,
      handleFocusApp,
      handleCloseApp,
      handlePlayTrack,
      handleAddTodo,
      handleLockPc,
      pushDropletAlert,
      sayAsJango,
      browserCopilotCard,
      handleApproveSendCopilot,
      handleUndoLastAction,
      runWritingFix,
      runBrowserChatCopilot,
    ]
  );

  // Check SHA-256 updates
  const handleCheckUpdates = async () => {
    setUpdateStatus("Checking GitHub releases...");
    try {
      const res = await fetch("/api/notch/updates");
      if (res.ok) {
        const data = (await res.json()) as {
          latestVersion: string;
          sha256Verified: boolean;
        };
        setUpdateStatus(
          `Release ${data.latestVersion} · Up to date (${
            data.sha256Verified ? "SHA-256 verified" : "pending"
          })`
        );
        pushDropletAlert({
          id: `alrt-upd-${Date.now()}`,
          title: "Windows Notch is Up to Date",
          body: `Release ${data.latestVersion} verified with SHA-256 checksum.`,
          source: "Updater",
          category: "system",
          timestamp: nowClock(),
          unread: true,
        });
      }
    } catch {
      setUpdateStatus("Release 1.20.1 · Offline check skipped");
    }
  };

  // System event simulator for droplet reactions
  const handleTriggerSystemEvent = (kind: "usb" | "battery" | "wifi" | "chat") => {
    if (kind === "usb") {
      setUsbDeviceConnected((v) => !v);
      pushDropletAlert({
        id: `alrt-usb-${Date.now()}`,
        title: usbDeviceConnected ? "USB-C Dock Disconnected" : "USB-C Audio Interface Connected",
        body: usbDeviceConnected
          ? "Switched audio output to built-in speakers."
          : "Focusrite Scarlett 2i2 ready (48 kHz).",
        source: "Windows Devices",
        category: "device",
        timestamp: nowClock(),
        unread: true,
      });
    } else if (kind === "battery") {
      setSettings((s) => ({ ...s, batteryCharging: false, batteryPercent: 18 }));
      pushDropletAlert({
        id: `alrt-bat-${Date.now()}`,
        title: "Battery Saver Recommended",
        body: "Battery reached 18%. Connect USB-C power adapter.",
        source: "Power",
        category: "power",
        timestamp: nowClock(),
        unread: true,
      });
    } else if (kind === "wifi") {
      setSettings((s) => ({
        ...s,
        wifiEnabled: true,
        wifiName: s.wifiName === "Studio-5G" ? "Home-Mesh-6E" : "Studio-5G",
      }));
      pushDropletAlert({
        id: `alrt-wifi-${Date.now()}`,
        title: "Wi-Fi Network Connected",
        body: "Low-latency 6 GHz link active (1.2 Gbps).",
        source: "Network",
        category: "system",
        timestamp: nowClock(),
        unread: true,
      });
    } else {
      const incoming = {
        id: `msg-${Date.now()}`,
        sender: "Maya Chen",
        text: "Just tested Release 1.20.1 — Jango tracks the cursor so smoothly now!",
        timestamp: nowClock(),
      };
      setConversations((prev) =>
        prev.map((c) =>
          c.id === "chat-whatsapp-maya"
            ? { ...c, unreadCount: c.unreadCount + 1, messages: [...c.messages, incoming] }
            : c
        )
      );
      pushDropletAlert({
        id: `alrt-chat-${Date.now()}`,
        title: "Maya Chen · WhatsApp",
        body: incoming.text,
        source: "WhatsApp",
        category: "chat",
        timestamp: nowClock(),
        unread: true,
        conversationId: "chat-whatsapp-maya",
        canReply: true,
      });
    }
  };

  const cancelActiveAssistantRequest = useCallback(() => {
    if (assistantAbortRef.current) {
      assistantAbortRef.current.abort();
      assistantAbortRef.current = null;
      setAiBusy(false);
      sayAsJango("Cancelled AI request.", "neutral", 2400);
    }
  }, [sayAsJango]);

  useEffect(() => {
    if (desktopLocked || privacyState.mode === "PRIVATE") {
      assistantAbortRef.current?.abort();
      assistantAbortRef.current = null;
      setAiBusy(false);
    }
  }, [desktopLocked, privacyState.mode]);

  const focusedApp = apps.find((a) => a.isFocused) ?? apps[0] ?? null;
  const orchestrator = adaptiveOrchestratorRef.current!;
  orchestrator.setAutoAdaptation(autoAdaptationEnabled);
  orchestrator.setManualMode(manualAdaptiveMode);
  const contextAuthorized =
    privacyState.mode !== "PRIVATE" &&
    Boolean(
      privacyState.scopes.screenCapture ||
        privacyState.scopes.documentUnderstanding ||
        privacyState.scopes.authorizedMessages
    );
  const { recommendation: adaptiveRecommendation } = orchestrator.syncContext({
    privacyMode: privacyState.mode,
    activeAppName: focusedApp?.name,
    activeWindowTitle: focusedApp?.windowTitle,
    unreadMessageCount: alerts.filter((a) => a.unread).length,
    hasActiveAutonomyTask:
      Boolean(activeAutonomyTask) &&
      !isTerminalTaskStatus(activeAutonomyTask!.status) &&
      activeAutonomyTask!.status !== "Paused",
    isFocusOrBreakActive: breakActive,
    isMediaPlaying: isPlaying,
    mediaTitle: currentTrack?.title,
    contextCollectionAuthorized: contextAuthorized,
    screenCaptureAuthorized: privacyState.scopes.screenCapture,
    manualMode: manualAdaptiveMode,
    autoAdaptationEnabled,
  });

  const novaInteractionState: "idle" | "listening" | "thinking" | "speaking" =
    voiceStatus === "speaking"
      ? "speaking"
      : aiBusy
      ? "thinking"
      : voiceStatus === "connecting" || voiceStatus === "live"
      ? "listening"
      : "idle";

  const activeAdaptiveDescriptor = ADAPTIVE_MODE_CATALOG.find(
    (descriptor) => descriptor.id === adaptiveRecommendation.mode
  );

  // Brightness dimmer veil (simulates real display brightness slider!)
  const brightnessDimOpacity = Math.max(0, Math.min(0.65, (100 - settings.brightness) / 145));

  return (
    <div
      className="relative min-h-screen w-full overflow-hidden bg-[#06080D] text-slate-100 select-none"
      style={{ fontFamily: "'Plus Jakarta Sans', 'Public Sans', system-ui, sans-serif" }}
    >
      {/* Hidden audio element for real preview playback */}
      <audio ref={audioRef} preload="none" />

      {/* Generated Smoked Obsidian Desktop Wallpaper */}
      <div
        className="fixed inset-0 bg-cover bg-center transition-transform duration-700"
        style={{
          backgroundImage: `url('/src/assets/images/wallpaper_smoked_obsidian_1796130039147.jpg')`,
        }}
      />
      <div
        className={`fixed inset-0 transition-colors duration-500 ${
          settings.darkMode
            ? "bg-gradient-to-b from-black/55 via-black/35 to-black/72"
            : "bg-gradient-to-b from-slate-900/30 via-slate-800/20 to-slate-950/50"
        }`}
      />
      {/* NOVA 4.4 Atmospheric Cyan & Violet Ambient Stage */}
      <div className="fixed inset-0 pointer-events-none nova-ambient-stage" />
      {/* Live Display Brightness Veil */}
      <div
        className="fixed inset-0 bg-black pointer-events-none transition-opacity duration-200 z-30"
        style={{ opacity: brightnessDimOpacity }}
      />

      {/* TOP-CENTER FLOATING WINDOWS NOTCH DYNAMIC ISLAND + LIQUID DROPLET BANNERS */}
      <header className="fixed top-0 left-0 right-0 pt-3 px-3 flex flex-col items-center z-40 pointer-events-none">
        <WindowsNotchIsland
          notchState={notchState}
          activeTab={activeTab}
          jangoMood={jangoMood}
          speechBubble={speechBubble}
          onDismissBubble={() => setSpeechBubble("")}
          onSelectTab={setActiveTab}
          onHoverEnter={() => {
            if (notchState === "collapsed") setNotchState("peek");
          }}
          onHoverLeave={() => {
            if (notchState === "peek") setNotchState("collapsed");
          }}
          onToggleExpand={() => {
            setNotchState((s) => (s === "expanded" ? "collapsed" : "expanded"));
          }}
          onCollapse={() => setNotchState("collapsed")}
          onMinimizeToDroplet={() => setNotchState("droplet")}
          onPokeJango={() => {
            const lines = [
              "Hey! That tickles.",
              "Need a reminder or a song?",
              "All GPU transforms humming smoothly.",
            ];
            sayAsJango(lines[Math.floor(Math.random() * lines.length)], "surprised", 3400);
          }}
          onDoubleClickJango={() => {
            sayAsJango("Aww, appreciate you! Let's have a great session.", "love", 3800);
          }}
          onHoverJango={(h) => {
            if (h && jangoMood === "sleepy") setJangoMood("neutral");
          }}
          onDropFilesOntoPill={(entries) => {
            setShelfItems((prev) => [...entries, ...prev]);
            setActiveTab("shelf");
            setNotchState("expanded");
            sayAsJango(`Pinned ${entries.length} item(s) to your Shelf.`, "happy", 3400);
          }}
          currentTrack={currentTrack}
          allTracks={tracks}
          queue={queue}
          isPlaying={isPlaying}
          progressSec={progressSec}
          liveCaptionLine={
            voiceStatus !== "disconnected"
              ? liveAssistantCaption || liveUserCaption || "Listening..."
              : currentTrack.lyrics[0]?.text || "System captions active"
          }
          onTogglePlay={() => setIsPlaying((p) => !p)}
          onPrevTrack={() => {
            setCurrentTrackIndex((i) => (i - 1 + tracks.length) % tracks.length);
            setProgressSec(0);
          }}
          onNextTrack={() => {
            setCurrentTrackIndex((i) => (i + 1) % tracks.length);
            setProgressSec(0);
          }}
          onSeekTrack={(sec) => {
            setProgressSec(sec);
            if (audioRef.current && Number.isFinite(audioRef.current.duration)) {
              audioRef.current.currentTime = Math.min(sec, audioRef.current.duration);
            }
          }}
          onPlayTrack={handlePlayTrack}
          onAddToQueue={(t) => {
            setQueue((q) => [...q, { ...t, id: `${t.id}-q-${Date.now()}` }]);
            sayAsJango(`Added ${t.title} to Up Next.`, "happy", 2800);
          }}
          onRemoveFromQueue={(id) => setQueue((q) => q.filter((x) => x.id !== id))}
          apps={apps}
          onFocusApp={handleFocusApp}
          onCloseApp={handleCloseApp}
          onRefreshApps={() => {
            setApps(INITIAL_OPEN_APPS);
            sayAsJango("Refreshed open desktop windows.", "neutral", 2600);
          }}
          shelfItems={shelfItems}
          onAddShelfItems={(entries) => {
            setShelfItems((prev) => [...entries, ...prev]);
            sayAsJango(`Saved ${entries.length} item(s) to local Shelf.`, "happy", 2800);
          }}
          onOpenShelfItem={(item) => {
            sayAsJango(`Opened "${item.name}" from Shelf.`, "neutral", 3000);
          }}
          onRevealShelfItem={(item) => {
            pushDropletAlert({
              id: `alrt-reveal-${Date.now()}`,
              title: "File Explorer · Revealed Item",
              body: item.pathOrContent,
              source: "Shelf",
              category: "system",
              timestamp: nowClock(),
              unread: true,
            });
          }}
          onRemoveShelfItem={(id) => setShelfItems((prev) => prev.filter((x) => x.id !== id))}
          settings={settings}
          localWeather={localWeather}
          userMemory={userMemory}
          powerCountdown={powerCountdown}
          clapLevel={clapLevel}
          clapListening={clapListening}
          updateStatus={updateStatus}
          usbDeviceConnected={usbDeviceConnected}
          onUpdateSettings={(patch) => setSettings((s) => ({ ...s, ...patch }))}
          onLockPc={handleLockPc}
          onSleepPc={() => {
            setPrivacyOpen(true);
            sayAsJango("Entering low-power standby.", "sleepy", 2600);
          }}
          onStartCountdown={(action) => {
            setPowerCountdown({ action, secondsLeft: 10 });
            sayAsJango(
              `${action === "restart" ? "Restart" : "Shutdown"} scheduled in 10 seconds. Cancel anytime.`,
              "surprised"
            );
          }}
          onCancelCountdown={() => {
            setPowerCountdown(null);
            sayAsJango("Power countdown cancelled.", "happy", 2600);
          }}
          onStartBreakNow={() => {
            setBreakSecondsLeft(settings.breakDurationSeconds);
            setBreakActive(true);
          }}
          onOpenPrivacyScreen={() => setPrivacyOpen(true)}
          onSimulateGesture={(gesture) => {
            if (gesture === "fist") {
              sayAsJango("Closed fist detected locally — locking screen.", "surprised");
              window.setTimeout(() => handleLockPc(), 450);
            } else if (gesture === "palm") {
              setPowerCountdown({ action: "restart", secondsLeft: 10 });
              sayAsJango("Open palm detected locally — restart countdown started.", "surprised");
            } else {
              setPowerCountdown(null);
              sayAsJango("Hold gesture detected — action cancelled.", "happy");
            }
          }}
          onSimulateClaps={(count) =>
            handleClapAction(
              count === 2
                ? "lock_or_cancel"
                : count === 3
                ? "restart_countdown"
                : "toggle_talk"
            )
          }
          onCheckUpdates={handleCheckUpdates}
          onToggleWatchScreen={() => {
            if (settings.watchScreenActive) {
              stopWatchScreen(false);
            } else {
              void startWatchScreen(60, "coding or homework");
            }
          }}
          onFindMyPhone={handleFindMyPhone}
          onSendToPhone={handleSendToPhone}
          onTogglePhoneLink={() => {
            setSettings((s) => {
              const nextLinked = !s.phoneLinked;
              sayAsJango(
                nextLinked
                  ? `Linked ${s.phoneName} over private local Wi-Fi (${s.phoneBatteryPercent}% battery).`
                  : "Unlinked phone.",
                nextLinked ? "happy" : "neutral",
                3800
              );
              return { ...s, phoneLinked: nextLinked };
            });
          }}
          onRegeneratePhoneCode={() => {
            const nextCode = String(Math.floor(100000 + Math.random() * 900000));
            setSettings((s) => ({ ...s, phonePairingCode: nextCode }));
            sayAsJango(`Generated new 6-digit Phone Link pairing code: ${nextCode}.`, "neutral", 3200);
          }}
          onForgetConversations={handleForgetConversations}
          onTriggerProactiveChat={() => void handleTriggerProactiveChat()}
          conversations={conversations}
          pendingChatConfirm={pendingChatConfirm}
          onConfirmPendingChat={() => {
            if (!pendingChatConfirm) return;
            handleSendChatReply(
              pendingChatConfirm.conversationId,
              pendingChatConfirm.draftText
            );
            sayAsJango(
              `Sent message to ${pendingChatConfirm.contactName} on ${pendingChatConfirm.platform}.`,
              "happy",
              3600
            );
            setPendingChatConfirm(null);
          }}
          onCancelPendingChat={() => {
            setPendingChatConfirm(null);
            sayAsJango("Cancelled message draft.", "neutral", 2600);
          }}
          onSendChatReply={handleSendChatReply}
          onMarkChatRead={(convId) =>
            setConversations((prev) =>
              prev.map((c) => (c.id === convId ? { ...c, unreadCount: 0 } : c))
            )
          }
          onOpenMessengerApp={(platform) => {
            sayAsJango(`Brought ${platform} window to front.`, "neutral", 2800);
          }}
          activityJobs={activityJobs}
          onCompleteActivityJob={(id) => {
            const target = activityJobs.find((j) => j.id === id);
            setActivityJobs((prev) =>
              prev.map((j) => (j.id === id ? { ...j, status: "completed" } : j))
            );
            if (target) {
              pushDropletAlert({
                id: `alrt-job-${Date.now()}`,
                title: `${target.app} · Completed`,
                body: target.title,
                source: target.app,
                category: "activity",
                timestamp: nowClock(),
                unread: true,
                appTarget: target.app,
              });
              sayAsJango(`${target.app} finished: ${target.title}.`, "happy", 4000);
            }
          }}
          onOpenActivityApp={(appName) => {
            const match = apps.find((a) =>
              a.name.toLowerCase().includes(appName.toLowerCase().split(" ")[0])
            );
            if (match) handleFocusApp(match.id);
          }}
          onStartDemoJob={() => {
            const newJob: TrackedActivityJob = {
              id: `job-${Date.now()}`,
              app: "Claude Code",
              title: "Verify WPF BitmapCache frame timings",
              detail: "Running GPU compositor benchmark across 7 Jango expressions",
              status: "working",
              startedAtMs: Date.now(),
              elapsedSec: 1,
            };
            setActivityJobs((prev) => [newJob, ...prev]);
          }}
          alerts={alerts}
          onClearAllAlerts={() => {
            setAlerts([]);
            setActiveBanners([]);
          }}
          onMarkAlertDone={(alert) => {
            setAlerts((prev) =>
              prev.map((a) => (a.id === alert.id ? { ...a, unread: false } : a))
            );
            setActiveBanners((prev) => prev.filter((a) => a.id !== alert.id));
            if (alert.todoId) {
              setTodos((prev) =>
                prev.map((t) => (t.id === alert.todoId ? { ...t, completed: true } : t))
              );
            }
          }}
          onSnoozeAlert={(alert) => {
            setActiveBanners((prev) => prev.filter((a) => a.id !== alert.id));
            sayAsJango(`Snoozed "${alert.title}" for 10 minutes.`, "neutral", 3200);
          }}
          onOpenAlertApp={(alert) => {
            setActiveBanners((prev) => prev.filter((a) => a.id !== alert.id));
            if (alert.conversationId) {
              setActiveTab("chats");
              setNotchState("expanded");
            } else if (alert.appTarget) {
              const m = apps.find((a) =>
                a.name.toLowerCase().includes(alert.appTarget!.toLowerCase().split(" ")[0])
              );
              if (m) handleFocusApp(m.id);
            }
          }}
          onTriggerSystemEvent={handleTriggerSystemEvent}
          todos={todos}
          onAddTodo={handleAddTodo}
          onToggleTodo={(id) =>
            setTodos((prev) =>
              prev.map((t) => (t.id === id ? { ...t, completed: !t.completed } : t))
            )
          }
          onDeleteTodo={(id) => setTodos((prev) => prev.filter((t) => t.id !== id))}
          onTriggerTodoReminder={(todo) => {
            pushDropletAlert({
              id: `alrt-todo-${Date.now()}`,
              title: `Reminder Due · ${todo.title}`,
              body: `Scheduled for ${todo.dueLabel}`,
              source: "To-do",
              category: "todo",
              timestamp: nowClock(),
              unread: true,
              todoId: todo.id,
            });
            if (settings.talkOnDueTodoEnabled && !desktopLocked) {
              startVoiceLiveSession(
                `The user's to-do "${todo.title}" is due right now! Briefly remind them, suggest 2-3 simple first steps to get started, and offer to help (for example writing a document or message for it).`
              );
            }
          }}
          onDiscussDueWithAi={() => {
            const openList = todos
              .filter((t) => !t.completed)
              .map((t) => `${t.title} (${t.dueLabel})`)
              .join(", ");
            void handleSubmitAssistantPrompt(
              `Review my upcoming tasks and suggest what to tackle first: ${openList || "none"}`
            );
          }}
          voiceStatus={voiceStatus}
          liveUserCaption={liveUserCaption}
          liveAssistantCaption={liveAssistantCaption}
          aiBusy={aiBusy}
          onToggleVoiceLive={handleToggleVoiceLive}
          onSubmitAssistantPrompt={handleSubmitAssistantPrompt}
          onCancelAiRequest={cancelActiveAssistantRequest}
          novaInteractionState={novaInteractionState}
          adaptiveModeId={adaptiveRecommendation.mode}
          adaptiveModeLabel={activeAdaptiveDescriptor?.label}
          adaptiveModeReason={adaptiveRecommendation.adaptationReason}
          activeTaskSummary={
            activeAutonomyTask &&
            (!isTerminalTaskStatus(activeAutonomyTask.status) || activeAutonomyTask.status === "Paused")
              ? `${activeAutonomyTask.status}: ${activeAutonomyTask.userRequest || activeAutonomyTask.goal}`
              : null
          }
          writingFixCard={writingFixCard}
          onChangeWritingTone={(tone) => {
            setSettings((s) => ({ ...s, preferredWritingTone: tone }));
            if (writingFixCard) {
              void runWritingFix(writingFixCard.originalText, tone);
            }
          }}
          onAcceptWritingFix={handleAcceptWritingFix}
          onCopyWritingFix={() => {
            if (!writingFixCard?.correctedText) return;
            navigator.clipboard?.writeText(writingFixCard.correctedText).catch(() => {});
            sayAsJango("Copied polished text to clipboard.", "happy", 2600);
          }}
          onDismissWritingFix={() => setWritingFixCard(null)}
          browserCopilotCard={browserCopilotCard}
          onSelectCopilotSuggestion={(text, style) => {
            sendGateRef.current.stageDraft(text);
            if (/flirt|playful/i.test(style)) setJangoMood("love");
            setBrowserCopilotCard((prev) =>
              prev ? { ...prev, draftText: text, isEditing: false, awaitingApproval: true } : null
            );
          }}
          onEditCopilotDraft={(text) => {
            if (text.trim()) {
              sendGateRef.current.editDraft(text);
            }
            setBrowserCopilotCard((prev) =>
              prev ? { ...prev, draftText: text, awaitingApproval: true } : null
            );
          }}
          onToggleCopilotEditing={() =>
            setBrowserCopilotCard((prev) => (prev ? { ...prev, isEditing: !prev.isEditing } : null))
          }
          onRegenerateCopilot={() => {
            if (!browserCopilotCard) return;
            void runBrowserChatCopilot({
              browser: browserCopilotCard.browser,
              profileName: browserCopilotCard.profileName,
              platform: browserCopilotCard.platform,
              targetUrl: browserCopilotCard.targetUrl,
              contactName: browserCopilotCard.contactName,
              goal: browserCopilotCard.goal,
            });
          }}
          onApproveSendCopilot={handleApproveSendCopilot}
          onCancelCopilot={() => {
            sendGateRef.current.cancel();
            setBrowserCopilotCard(null);
            sayAsJango("Cancelled drafted message.", "neutral", 2600);
          }}
          auditLog={auditLog}
          latestUndoable={findLatestUndoableEntry(auditLog)}
          onUndoLastAction={handleUndoLastAction}
          onRunContextAction={(act: ContextQuickAction) => {
            if (act.promptOrAction.kind === "writing_fix") {
              void runWritingFix();
            } else if (act.promptOrAction.kind === "browser_copilot") {
              void runBrowserChatCopilot({
                platform: act.promptOrAction.platform ?? "Instagram",
                contactName: act.promptOrAction.contactName ?? "Sara K.",
                goal: "reply naturally",
              });
            } else if (act.promptOrAction.kind === "open_tab") {
              setActiveTab(act.promptOrAction.tab);
              setNotchState("expanded");
            } else {
              void handleSubmitAssistantPrompt(act.promptOrAction.prompt);
            }
          }}
        />

        {/* Phase 2 NOVA Task Center — Active Task, Plan, Approval & History */}
        {activeAutonomyTask && !desktopLocked && (
          <AutonomyTaskCard
            task={activeAutonomyTask}
            history={autonomyHistory}
            onApprove={(hash) =>
              autonomyEngineRef.current?.respondToPendingApproval(true, hash)
            }
            onDecline={(hash) =>
              autonomyEngineRef.current?.respondToPendingApproval(false, hash)
            }
            onPauseTask={() => {
              const paused = autonomyEngineRef.current?.pauseActiveTask();
              if (paused && autonomyEngineRef.current) {
                setAutonomyHistory(autonomyEngineRef.current.getHistory());
              }
            }}
            onResumeTask={(taskId) => {
              const engine = ensureAutonomyEngine();
              void engine.resumeTask(taskId).then(() => {
                setAutonomyHistory(engine.getHistory());
              });
            }}
            onDiscardTask={(taskId) => {
              const engine = ensureAutonomyEngine();
              engine.discardTaskFromHistory(taskId);
              const nextHistory = engine.getHistory();
              setAutonomyHistory(nextHistory);
              if (activeAutonomyTask.taskId === taskId) {
                setActiveAutonomyTask(nextHistory[0] ?? null);
              }
            }}
            onSelectHistoryTask={(rec) => setActiveAutonomyTask(rec)}
            onCancelOrDismiss={() => {
              if (
                isTerminalTaskStatus(activeAutonomyTask.status) &&
                activeAutonomyTask.status !== "Paused"
              ) {
                setActiveAutonomyTask(null);
              } else {
                autonomyEngineRef.current?.cancelActiveTask();
              }
            }}
          />
        )}

        {/* 1-Minute Healthy Break Warning Droplet (One-Time 5m Postpone) */}
        <AnimatePresence>
          {breakWarningVisible && !breakActive && !desktopLocked && (
            <motion.div
              initial={{ opacity: 0, y: -16, scaleX: 0.35 }}
              animate={{ opacity: 1, y: 0, scaleX: 1 }}
              exit={{ opacity: 0, y: -14, scaleX: 0.35 }}
              transition={{ duration: 0.26, ease: [0.16, 1, 0.3, 1] }}
              className="pointer-events-auto mt-2.5 w-[min(92vw,420px)] rounded-2xl bg-[#0D121B]/95 backdrop-blur-xl border border-emerald-400/35 px-4 py-3 shadow-2xl flex items-center justify-between gap-3"
            >
              <div className="min-w-0">
                <div className="text-xs font-semibold text-emerald-200 font-mono tabular-nums">
                  Healthy Break in {breakWarningSeconds}s
                </div>
                <p className="text-[11px] text-slate-300 mt-0.5">
                  Save your line of code — eye rest &amp; stretch begins shortly.
                </p>
              </div>
              <div className="flex items-center gap-1.5 shrink-0">
                {!breakPostponedOnce && (
                  <button
                    type="button"
                    onClick={() => {
                      setBreakWarningVisible(false);
                      setBreakPostponedOnce(true);
                      sayAsJango("Postponed break by 5 minutes (one-time).", "neutral", 3600);
                    }}
                    className="px-2.5 py-1 rounded-lg bg-white/10 hover:bg-white/16 text-[11px] text-white whitespace-nowrap"
                  >
                    +5m once
                  </button>
                )}
                <button
                  type="button"
                  onClick={() => {
                    setBreakWarningVisible(false);
                    setBreakSecondsLeft(settings.breakDurationSeconds);
                    setBreakActive(true);
                  }}
                  className="px-2.5 py-1 rounded-lg bg-emerald-500/24 hover:bg-emerald-500/34 border border-emerald-400/35 text-[11px] text-emerald-100 whitespace-nowrap"
                >
                  Start Now
                </button>
              </div>
            </motion.div>
          )}
        </AnimatePresence>

        {/* Liquid Droplet Notifications dropping beneath the pill */}
        <DropletNotifications
          activeBanners={activeBanners}
          onDismiss={(id) => setActiveBanners((prev) => prev.filter((b) => b.id !== id))}
          onDone={(alert) => {
            setAlerts((prev) =>
              prev.map((a) => (a.id === alert.id ? { ...a, unread: false } : a))
            );
            setActiveBanners((prev) => prev.filter((b) => b.id !== alert.id));
            if (alert.todoId) {
              setTodos((prev) =>
                prev.map((t) => (t.id === alert.todoId ? { ...t, completed: true } : t))
              );
            }
          }}
          onSnooze={(alert) => {
            setActiveBanners((prev) => prev.filter((b) => b.id !== alert.id));
            sayAsJango(`Snoozed "${alert.title}" for 10 minutes.`, "neutral", 3000);
          }}
          onOpenApp={(alert) => {
            setActiveBanners((prev) => prev.filter((b) => b.id !== alert.id));
            if (alert.conversationId) {
              setActiveTab("chats");
              setNotchState("expanded");
            }
          }}
          onQuickReply={(alert, text) => {
            if (alert.conversationId) {
              handleSendChatReply(alert.conversationId, text);
              setActiveBanners((prev) => prev.filter((b) => b.id !== alert.id));
              sayAsJango("Reply sent directly from droplet banner.", "happy", 2800);
            }
          }}
          onViewAll={() => {
            setActiveTab("alerts");
            setNotchState("expanded");
          }}
        />
      </header>

      {/* ACTIVE WINDOWS DESKTOP WORKSPACE WINDOW (Synced with Apps Tab & Fullscreen Hide) */}
      <main
        className={`relative z-10 min-h-screen flex flex-col items-center justify-center transition-all duration-300 ${
          fullscreenAppActive ? "p-0" : "px-3 sm:px-6 pt-20 sm:pt-24 pb-24"
        }`}
      >
        {focusedApp && (
          <motion.section
            layout
            className={`w-full overflow-hidden bg-[#080A0F]/86 backdrop-blur-2xl border border-white/[0.11] shadow-[0_28px_84px_rgba(0,0,0,0.68)] flex flex-col transition-all duration-300 ${
              fullscreenAppActive
                ? "min-h-screen rounded-none border-0"
                : "max-w-5xl rounded-2xl"
            }`}
          >
            {/* Clean Desktop Window Titlebar */}
            <div className="px-4 py-2.5 border-b border-white/8 bg-white/[0.02] flex items-center justify-between gap-4">
              <div className="flex items-center gap-2.5 min-w-0">
                <div className="w-2.5 h-2.5 rounded-full bg-sky-400/80 shrink-0" />
                <span className="text-xs font-semibold text-white truncate">
                  {focusedApp.name}
                </span>
                <span className="text-xs text-slate-400 truncate hidden sm:inline">
                  · {focusedApp.windowTitle}
                </span>
              </div>
              <div className="flex items-center gap-2 shrink-0">
                <button
                  type="button"
                  onClick={() => setFullscreenAppActive((f) => !f)}
                  className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 border border-white/10 text-[11px] text-slate-200 flex items-center gap-1.5 transition-colors whitespace-nowrap"
                >
                  {fullscreenAppActive ? (
                    <>
                      <Minimize2 className="w-3 h-3" />
                      Exit Fullscreen
                    </>
                  ) : (
                    <>
                      <Maximize2 className="w-3 h-3" />
                      Fullscreen
                    </>
                  )}
                </button>
              </div>
            </div>

            {/* NOVA 4.4 Command Center & Cross-Platform Stage */}
            <NovaCommandCenter
              appVersion={NOVA_APP_VERSION}
              userMemory={userMemory}
              settings={settings}
              privacyState={privacyState}
              adaptiveRecommendation={adaptiveRecommendation}
              interactionState={novaInteractionState}
              voiceActive={voiceStatus !== "disconnected"}
              liveUserCaption={liveUserCaption}
              liveAssistantCaption={liveAssistantCaption}
              aiBusy={aiBusy}
              providers={providersList}
              activeProvider={providerConfig.activeProvider}
              activeModel={providerConfig.activeModel}
              activeTask={activeAutonomyTask}
              taskHistory={autonomyHistory}
              scheduledTasks={scheduledTasks}
              proactiveSuggestions={proactiveSuggestions}
              conversations={conversations}
              activityJobs={activityJobs}
              alerts={alerts}
              userDocuments={userDocuments}
              workspaceDraft={workspaceDraft}
              onChangeWorkspaceDraft={setWorkspaceDraft}
              onSubmitPrompt={(p) => void handleSubmitAssistantPrompt(p)}
              onCancelPrompt={cancelActiveAssistantRequest}
              onToggleVoice={handleToggleVoiceLive}
              onExpandNotch={() => {
                setActiveTab("media");
                setNotchState("expanded");
              }}
              onOpenWorkspaceTab={(t) => openWorkspaceTo(t as WorkspaceTab)}
              onRunAutonomyGoal={(goal) => void runAutonomousWorkflow(goal)}
              onFixDraft={() => void runWritingFix()}
              onLaunchCopilot={() =>
                void runBrowserChatCopilot({
                  browser: "chrome",
                  profileName: settings.defaultChromeProfile || "Profile 1",
                  platform: "Instagram",
                  contactName: "Sara K.",
                  goal: "flirt naturally",
                })
              }
              onOpenNativeArchitecture={() => setDrawerOpen(true)}
              onDismissSuggestion={(id) => {
                proactiveEngineRef.current!.dismiss(id);
                setProactiveSuggestions((prev) => prev.filter((s) => s.id !== id));
              }}
              onResumeTask={(taskId) => {
                const engine = ensureAutonomyEngine();
                void engine.resumeTask(taskId).then(() => {
                  setAutonomyHistory(engine.getHistory());
                });
              }}
              onInspectTask={(rec) => setActiveAutonomyTask(rec)}
              onPauseTask={() => {
                const paused = autonomyEngineRef.current?.pauseActiveTask();
                if (paused && autonomyEngineRef.current) {
                  setAutonomyHistory(autonomyEngineRef.current.getHistory());
                }
              }}
              onApproveTask={(hash) =>
                autonomyEngineRef.current?.respondToPendingApproval(true, hash)
              }
              onDeclineTask={(hash) =>
                autonomyEngineRef.current?.respondToPendingApproval(false, hash)
              }
              onCancelOrDismissTask={() => {
                if (
                  activeAutonomyTask &&
                  isTerminalTaskStatus(activeAutonomyTask.status) &&
                  activeAutonomyTask.status !== "Paused"
                ) {
                  setActiveAutonomyTask(null);
                } else {
                  autonomyEngineRef.current?.cancelActiveTask();
                }
              }}
              onDiscardTask={(taskId) => {
                const engine = ensureAutonomyEngine();
                engine.discardTaskFromHistory(taskId);
                const nextHistory = engine.getHistory();
                setAutonomyHistory(nextHistory);
                if (activeAutonomyTask?.taskId === taskId) {
                  setActiveAutonomyTask(nextHistory[0] ?? null);
                }
              }}
              onToggleSchedule={(id, enabled) => {
                scheduleManagerRef.current!.toggle(id, enabled);
                setScheduledTasks(scheduleManagerRef.current!.list());
              }}
              onRunScheduledNow={(item) => {
                void runAutonomousWorkflow(item.goal).then((res) => {
                  scheduleManagerRef.current!.recordRun(
                    item.id,
                    res.status === "Completed"
                      ? "Completed"
                      : res.status === "PartiallyCompleted"
                      ? "PartiallyCompleted"
                      : res.status === "Cancelled"
                      ? "Cancelled"
                      : "Failed",
                    res.finalReport
                  );
                  setScheduledTasks(scheduleManagerRef.current!.list());
                });
              }}
              onAddUserDocument={(doc) => {
                setUserDocuments((prev) => [doc, ...prev].slice(0, 6));
              }}
              onRemoveUserDocument={(id) => {
                setUserDocuments((prev) => prev.filter((d) => d.id !== id));
              }}
              onSetManualAdaptiveMode={(mode) => {
                setManualAdaptiveMode(mode);
                try {
                  window.localStorage.setItem("nova_adaptive_manual_v43", mode ?? "null");
                } catch {
                  // ignore storage errors
                }
              }}
              onTogglePhoneLink={() => {
                setSettings((s) => {
                  const nextLinked = !s.phoneLinked;
                  sayAsJango(
                    nextLinked
                      ? `Linked ${s.phoneName} over private local Wi-Fi (${s.phoneBatteryPercent}% battery).`
                      : "Unlinked phone.",
                    nextLinked ? "happy" : "neutral",
                    3800
                  );
                  return { ...s, phoneLinked: nextLinked };
                });
              }}
              onFindMyPhone={handleFindMyPhone}
              onRegeneratePhoneCode={() => {
                const nextCode = String(Math.floor(100000 + Math.random() * 900000));
                setSettings((s) => ({ ...s, phonePairingCode: nextCode }));
                sayAsJango(`Generated new 6-digit Phone Link pairing code: ${nextCode}.`, "neutral", 3200);
              }}
              onSetPrivacyScope={(scope, enabled) => {
                const next = privacyControllerRef.current!.setScope(scope, enabled);
                setPrivacyState(next);
              }}
              onMarkAlertDone={(alert) => {
                setAlerts((prev) =>
                  prev.map((a) => (a.id === alert.id ? { ...a, unread: false } : a))
                );
                setActiveBanners((prev) => prev.filter((b) => b.id !== alert.id));
                if (alert.todoId) {
                  setTodos((prev) =>
                    prev.map((t) => (t.id === alert.todoId ? { ...t, completed: true } : t))
                  );
                }
              }}
            />
          </motion.section>
        )}
      </main>

      {/* QUIET WINDOWS TASKBAR / FLOATING QUICK DOCK */}
      {!fullscreenAppActive && !desktopLocked && (
        <nav
          aria-label="Desktop quick actions"
          className="fixed bottom-4 left-1/2 -translate-x-1/2 z-30 flex items-center gap-1.5 px-3 py-2 rounded-2xl bg-[#0B0F17]/88 backdrop-blur-xl border border-white/12 shadow-2xl max-w-[95vw] overflow-x-auto"
        >
          {apps.slice(0, 4).map((app) => {
            const Icon =
              app.category === "editor"
                ? FileCode2
                : app.category === "terminal"
                ? Terminal
                : app.category === "media"
                ? Music2
                : app.category === "browser"
                ? Globe
                : FolderOpen;
            return (
              <button
                key={app.id}
                type="button"
                onClick={() => handleFocusApp(app.id)}
                title={app.name}
                className={`p-2 rounded-xl transition-colors shrink-0 ${
                  app.isFocused
                    ? "bg-sky-500/20 text-sky-200 border border-sky-400/30"
                    : "text-slate-400 hover:text-white hover:bg-white/[0.07]"
                }`}
              >
                <Icon className="w-4 h-4" />
              </button>
            );
          })}

          <div className="w-px h-5 bg-white/10 mx-1 shrink-0" />

          <button
            type="button"
            onClick={() => {
              setBreakWarningSeconds(60);
              setBreakWarningVisible(true);
            }}
            className="px-2.5 py-1.5 rounded-xl hover:bg-white/[0.08] text-[11px] text-slate-300 hover:text-white flex items-center gap-1.5 whitespace-nowrap shrink-0 transition-colors"
          >
            <Coffee className="w-3.5 h-3.5 text-emerald-300" />
            Break 1m
          </button>

          <button
            type="button"
            onClick={() => setPrivacyOpen(true)}
            className="px-2.5 py-1.5 rounded-xl hover:bg-white/[0.08] text-[11px] text-slate-300 hover:text-white flex items-center gap-1.5 whitespace-nowrap shrink-0 transition-colors"
          >
            <EyeOff className="w-3.5 h-3.5 text-sky-300" />
            Privacy
          </button>

          <button
            type="button"
            onClick={handleLockPc}
            className="px-2.5 py-1.5 rounded-xl hover:bg-white/[0.08] text-[11px] text-slate-300 hover:text-white flex items-center gap-1.5 whitespace-nowrap shrink-0 transition-colors"
          >
            <Lock className="w-3.5 h-3.5 text-amber-300" />
            Lock PC
          </button>

          <button
            type="button"
            onClick={() => setWorkspaceOpen(true)}
            className="px-2.5 py-1.5 rounded-xl hover:bg-white/[0.08] text-[11px] text-sky-200 hover:text-white flex items-center gap-1.5 whitespace-nowrap shrink-0 transition-colors"
          >
            <LayoutGrid className="w-3.5 h-3.5 text-sky-300" />
            Workspace
          </button>

          <button
            type="button"
            onClick={() => setFloatingAssistantEnabled((v) => !v)}
            className={`px-2.5 py-1.5 rounded-xl text-[11px] flex items-center gap-1.5 whitespace-nowrap shrink-0 transition-colors ${
              floatingAssistantEnabled
                ? "bg-sky-500/20 text-sky-200"
                : "hover:bg-white/[0.08] text-slate-300 hover:text-white"
            }`}
          >
            <Shield className="w-3.5 h-3.5 text-sky-300" />
            Floating
          </button>

          <button
            type="button"
            onClick={() => setDrawerOpen(true)}
            className="px-2.5 py-1.5 rounded-xl bg-white/[0.06] hover:bg-white/12 text-[11px] text-white flex items-center gap-1.5 whitespace-nowrap shrink-0 transition-colors"
          >
            <Sparkles className="w-3.5 h-3.5 text-sky-300" />
            WPF &amp; Docs
          </button>
        </nav>
      )}

      {/* HEALTHY BREAK FULLSCREEN OVERLAY */}
      <AnimatePresence>
        {breakActive && !desktopLocked && (
          <HealthyBreakOverlay
            secondsRemaining={breakSecondsLeft}
            totalSeconds={settings.breakDurationSeconds}
            jangoMood={jangoMood}
            assistantReply={speechBubble}
            onAskAssistant={(p) => void handleSubmitAssistantPrompt(p)}
            onToggleVoice={handleToggleVoiceLive}
            isVoiceActive={voiceStatus !== "disconnected"}
            onEmergencyDismiss={() => {
              setBreakActive(false);
              sayAsJango("Break dismissed via emergency hold.", "neutral", 3200);
            }}
            weather={localWeather}
            weatherEnabled={settings.weatherBackdropEnabled ?? true}
            christmasEnabled={settings.christmasSceneEnabled ?? true}
            weatherPreviewOverride={settings.weatherPreviewOverride ?? "auto"}
          />
        )}
      </AnimatePresence>

      {/* PRIVACY & STANDBY SCREEN OVERLAY */}
      <AnimatePresence>
        {privacyOpen && !desktopLocked && !fullscreenAppActive && (
          <PrivacyStandbyOverlay
            onWake={() => setPrivacyOpen(false)}
            weather={localWeather}
            weatherEnabled={settings.weatherBackdropEnabled ?? true}
            christmasEnabled={settings.christmasSceneEnabled ?? true}
            weatherPreviewOverride={settings.weatherPreviewOverride ?? "auto"}
          />
        )}
      </AnimatePresence>

      {/* WINDOWS LOCK SCREEN ISOLATION OVERLAY */}
      <AnimatePresence>
        {desktopLocked && (
          <motion.div
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{ opacity: 0 }}
            className="fixed inset-0 z-50 bg-[#05070C]/92 backdrop-blur-2xl flex flex-col items-center justify-center p-6 text-center"
          >
            <div className="text-7xl font-mono tabular-nums font-light text-white tracking-tight">
              {nowClock()}
            </div>
            <p className="text-sm text-slate-400 mt-3 max-w-md">
              Windows Lock Screen active. Camera gestures, clap microphone, voice AI, healthy
              breaks, and privacy overlays are strictly paused for security.
            </p>
            <button
              type="button"
              onClick={() => {
                setDesktopLocked(false);
                setNotchState("collapsed");
                sayAsJango(`Welcome back, ${userMemory.name}!`, "happy", 3600);
              }}
              className="mt-8 px-5 py-2.5 rounded-xl bg-sky-500/24 hover:bg-sky-500/34 border border-sky-400/40 text-sm font-medium text-white flex items-center gap-2 transition-colors"
            >
              <Unlock className="w-4 h-4" />
              Sign In &amp; Resume Windows Notch
            </button>
          </motion.div>
        )}
      </AnimatePresence>

      {/* NATIVE WPF ARCHITECTURE & CROSS-PLATFORM INSPECTOR DRAWER */}
      <NativeArchitectureDrawer open={drawerOpen} onClose={() => setDrawerOpen(false)} />

      {/* NOVA-AI 4.3 UNIFIED WORKSPACE */}
      <NovaWorkspacePanel
        open={workspaceOpen}
        initialTab={workspaceInitialTab}
        onClose={() => setWorkspaceOpen(false)}
        settings={settings}
        onUpdateSettings={(patch) => setSettings((s) => ({ ...s, ...patch }))}
        privacyState={privacyState}
        contextSnapshot={contextEngineRef.current!.buildContext({
          activeApp: apps.find((a) => a.isFocused)?.name ?? apps[0]?.name,
          activeWindowTitle: apps.find((a) => a.isFocused)?.windowTitle ?? apps[0]?.windowTitle,
          selectedScreenSummary: privacyState.captureActive
            ? `Active window target: ${privacyState.selectedWindowTitle}`
            : undefined,
          notifications: alerts.slice(0, 4).map((al) => ({
            id: al.id,
            app: al.source,
            sender: al.title,
            preview: al.body,
            receivedAtIso: new Date().toISOString(),
          })),
          userDocuments,
          connectedServices: ["Local Autonomy Engine", ...(settings.phoneLinked ? ["Android LAN Phone Link"] : [])],
          activeTask: activeAutonomyTask,
        })}
        availableWindows={apps.map((a) => `${a.name} — ${a.windowTitle}`)}
        onSetPrivacyMode={(mode: PrivacyOperatingMode) => {
          const next = privacyControllerRef.current!.setMode(mode);
          setPrivacyState(next);
          sayAsJango(`Switched to ${mode} Mode.`, "neutral", 2600);
        }}
        onSetPrivacyScope={(scope: keyof IntegrationPermissionScopes, enabled: boolean) => {
          const next = privacyControllerRef.current!.setScope(scope, enabled);
          setPrivacyState(next);
        }}
        onAuthorizeCapture={(windowTitle: string) => {
          const res = privacyControllerRef.current!.authorizeWindowCapture(windowTitle);
          setPrivacyState(res.state);
          sayAsJango(res.reason, res.allowed ? "happy" : "neutral", 3200);
        }}
        onStopCapture={() => {
          const next = privacyControllerRef.current!.stopCapture();
          setPrivacyState(next);
          sayAsJango("Stopped window capture immediately.", "neutral", 2600);
        }}
        activeTask={activeAutonomyTask}
        taskHistory={autonomyHistory}
        scheduledTasks={scheduledTasks}
        onRunAutonomyGoal={(goal: string) => {
          setWorkspaceOpen(false);
          void runAutonomousWorkflow(goal);
        }}
        onCreateSchedule={(input) => {
          scheduleManagerRef.current!.create(input);
          setScheduledTasks(scheduleManagerRef.current!.list());
        }}
        onToggleSchedule={(id, enabled) => {
          scheduleManagerRef.current!.toggle(id, enabled);
          setScheduledTasks(scheduleManagerRef.current!.list());
        }}
        onDeleteSchedule={(id) => {
          scheduleManagerRef.current!.remove(id);
          setScheduledTasks(scheduleManagerRef.current!.list());
        }}
        onRunScheduledNow={(item) => {
          setWorkspaceOpen(false);
          void runAutonomousWorkflow(item.goal).then((res) => {
            scheduleManagerRef.current!.recordRun(
              item.id,
              res.status === "Completed"
                ? "Completed"
                : res.status === "PartiallyCompleted"
                ? "PartiallyCompleted"
                : res.status === "Cancelled"
                ? "Cancelled"
                : "Failed",
              res.finalReport
            );
            setScheduledTasks(scheduleManagerRef.current!.list());
          });
        }}
        memories={structuredMemories}
        retentionDays={memoryRetentionDays}
        onAddMemory={(category: StructuredMemoryCategory, title: string, content: string) => {
          memoryManagerRef.current!.addEntry({
            category,
            title,
            content,
            source: "user_explicit",
            approvedByUser: true,
          });
          setStructuredMemories(memoryManagerRef.current!.list());
        }}
        onEditMemory={(id, title, content) => {
          memoryManagerRef.current!.updateEntry(id, { title, content });
          setStructuredMemories(memoryManagerRef.current!.list());
        }}
        onDeleteMemory={(id) => {
          memoryManagerRef.current!.deleteEntry(id);
          setStructuredMemories(memoryManagerRef.current!.list());
        }}
        onClearMemoryCategory={(category) => {
          memoryManagerRef.current!.clearCategory(category);
          setStructuredMemories(memoryManagerRef.current!.list());
        }}
        onSetRetentionDays={(days) => {
          memoryManagerRef.current!.setRetentionDays(days);
          setMemoryRetentionDays(memoryManagerRef.current!.getRetentionDays());
        }}
        messageDraft={messageDraft}
        onCreateMessageDraft={(platform, recipient, body) => {
          setMessageDraft(messageEngineRef.current!.createDraft(platform, recipient, body));
        }}
        onUpdateMessageDraft={(patch) => {
          setMessageDraft(messageEngineRef.current!.updateDraft(patch));
        }}
        onApproveMessageDraft={(hash) => {
          setMessageDraft(messageEngineRef.current!.approveDraft(hash));
        }}
        onSendApprovedMessage={() => {
          const sent = messageEngineRef.current!.executeApprovedSend((d) => {
            setAuditLog((prev) =>
              appendAuditEntry(prev, {
                category: "chat_sent",
                summary: `Approved message sent to ${d.recipient} (${d.platform})`,
                undoable: false,
              })
            );
          });
          setMessageDraft(sent.draft);
          sayAsJango(`Sent approved message to ${sent.draft.recipient}.`, "happy", 3200);
        }}
        onCancelMessageDraft={() => {
          setMessageDraft(messageEngineRef.current!.cancelDraft());
        }}
        onAnalyzeMessageLocal={(text, sender) =>
          messageEngineRef.current!.analyzeMessageText(text, sender)
        }
        onAddUserDocument={(doc) => {
          setUserDocuments((prev) => [doc, ...prev].slice(0, 5));
        }}
        providers={providersList}
        activeProvider={providerConfig.activeProvider}
        activeModel={providerConfig.activeModel}
        fallbackProvider={providerConfig.fallbackProvider}
        fallbackModel={providerConfig.fallbackModel}
        onSelectProvider={(provider, model) => {
          providerManagerRef.current!.selectProvider(provider, model);
          setProviderConfig(providerManagerRef.current!.getActiveConfig());
        }}
        onSetFallbackProvider={(provider, model) => {
          providerManagerRef.current!.setFallbackProvider(provider, model);
          setProviderConfig(providerManagerRef.current!.getActiveConfig());
        }}
        onRefreshProviderStatus={refreshProviderStatus}
        onRefreshGeminiModels={handleRefreshGeminiModels}
        onTestProvider={handleTestProvider}
        proactiveConfig={proactiveConfig}
        proactiveSuggestions={proactiveSuggestions}
        onUpdateProactiveConfig={(patch) => {
          setProactiveConfig(proactiveEngineRef.current!.updateConfig(patch));
        }}
        onDismissSuggestion={(id) => {
          proactiveEngineRef.current!.dismiss(id);
          setProactiveSuggestions((prev) => prev.filter((s) => s.id !== id));
        }}
        onReviewSuggestionGoal={(goal) => {
          setWorkspaceOpen(false);
          void runAutonomousWorkflow(goal);
        }}
        floatingAssistantEnabled={floatingAssistantEnabled}
        onToggleFloatingAssistant={setFloatingAssistantEnabled}
        autoAdaptationEnabled={autoAdaptationEnabled}
        manualAdaptiveMode={manualAdaptiveMode}
        adaptiveRecommendation={adaptiveRecommendation}
        isFocusOrBreakActive={breakActive}
        isMediaPlaying={isPlaying}
        mediaTitle={currentTrack?.title}
        onToggleAutoAdaptation={(enabled) => {
          setAutoAdaptationEnabled(enabled);
          try {
            window.localStorage.setItem("nova_adaptive_auto_v43", String(enabled));
          } catch {}
        }}
        onSetManualAdaptiveMode={(mode) => {
          setManualAdaptiveMode(mode);
          try {
            window.localStorage.setItem("nova_adaptive_manual_v43", mode ?? "null");
          } catch {}
        }}
      />

      {/* OPTIONAL COMPACT FLOATING ASSISTANT INTEGRATED WITH THE NOTCH */}
      <FloatingAssistantPanel
        visible={floatingAssistantEnabled && !desktopLocked && !workspaceOpen}
        privacyState={privacyState}
        isListening={voiceStatus !== "disconnected"}
        isBusy={aiBusy}
        lastReply={speechBubble}
        onSendPrompt={(prompt) => void handleSubmitAssistantPrompt(prompt)}
        onToggleVoice={handleToggleVoiceLive}
        onStopCapture={() => {
          const next = privacyControllerRef.current!.stopCapture();
          setPrivacyState(next);
        }}
        onOpenWorkspace={() => setWorkspaceOpen(true)}
        onClose={() => setFloatingAssistantEnabled(false)}
      />
    </div>
  );
}
