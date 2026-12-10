import React, { useEffect, useRef, useState } from "react";
import {
  Battery,
  BatteryCharging,
  Bluetooth,
  Camera,
  Check,
  Coffee,
  Copy,
  Download,
  Eye,
  EyeOff,
  FileText,
  Folder,
  FolderOpen,
  Hand,
  Lock,
  Mic,
  Monitor,
  Moon,
  Pause,
  Play,
  Power,
  RefreshCw,
  RotateCcw,
  Search,
  SkipBack,
  SkipForward,
  Smartphone,
  Sparkles,
  Subtitles,
  Sun,
  Trash2,
  Upload,
  Volume2,
  VolumeX,
  Wifi,
  X,
} from "lucide-react";
import {
  isDecemberMonth,
  type LocalWeatherSnapshot,
  type WeatherPreviewMode,
} from "../utils/weatherAndChristmas";
import type { AuditLogEntry, WritingTone } from "../utils/writingAndCopilot";
import type {
  DesktopWindowApp,
  MediaTrackItem,
  PowerCountdownState,
  ShelfEntry,
  UserMemoryProfile,
  WindowsNotchSettings,
} from "../types/windowsNotch";

function formatClockSec(sec: number): string {
  const s = Math.max(0, Math.floor(sec));
  const m = Math.floor(s / 60);
  const r = s % 60;
  return `${m}:${String(r).padStart(2, "0")}`;
}

// ============================================================================
// 1. MEDIA TAB
// ============================================================================
interface MediaTabProps {
  track: MediaTrackItem;
  isPlaying: boolean;
  progressSec: number;
  liveCaptionsEnabled: boolean;
  captionLine: string;
  queueCount: number;
  onTogglePlay: () => void;
  onPrev: () => void;
  onNext: () => void;
  onSeek: (sec: number) => void;
  onToggleCaptions: () => void;
  onOpenSearch: () => void;
}

export const MediaTabView: React.FC<MediaTabProps> = ({
  track,
  isPlaying,
  progressSec,
  liveCaptionsEnabled,
  captionLine,
  queueCount,
  onTogglePlay,
  onPrev,
  onNext,
  onSeek,
  onToggleCaptions,
  onOpenSearch,
}) => {
  const [imgFailed, setImgFailed] = useState(false);

  useEffect(() => {
    setImgFailed(false);
  }, [track.id]);

  // Active karaoke lyric index
  let activeLyricIdx = 0;
  for (let i = 0; i < track.lyrics.length; i++) {
    if (progressSec >= track.lyrics[i].timeSec) {
      activeLyricIdx = i;
    }
  }

  return (
    <div className="grid grid-cols-1 md:grid-cols-12 gap-4">
      {/* Left: Artwork + Transport + Scrubber */}
      <div className="md:col-span-6 flex flex-col justify-between gap-3">
        <div className="flex items-center gap-3.5">
          <div className="w-16 h-16 rounded-2xl overflow-hidden bg-slate-900 border border-white/12 shrink-0 relative">
            {!imgFailed && track.artworkUrl ? (
              <img
                src={track.artworkUrl}
                alt={`${track.title} cover art`}
                referrerPolicy="no-referrer"
                onError={() => setImgFailed(true)}
                className="w-full h-full object-cover"
              />
            ) : (
              <div className="w-full h-full bg-gradient-to-br from-slate-800 to-slate-950 flex items-center justify-center text-xs font-medium text-slate-400">
                Audio
              </div>
            )}
          </div>
          <div className="min-w-0 flex-1">
            <div className="text-[11px] text-slate-400 truncate">
              {track.sourceApp} · Up next: {queueCount}
            </div>
            <h3 className="text-sm font-semibold text-white truncate font-display mt-0.5">
              {track.title}
            </h3>
            <p className="text-xs text-slate-300 truncate">{track.artist}</p>
          </div>
        </div>

        {/* Seekable Progress */}
        <div>
          <input
            type="range"
            min={0}
            max={Math.max(1, track.durationSec)}
            value={Math.min(track.durationSec, Math.floor(progressSec))}
            onChange={(e) => onSeek(Number(e.target.value))}
            aria-label="Seek track progress"
            className="w-full h-1.5 accent-sky-400 bg-white/12 rounded-full cursor-pointer"
          />
          <div className="flex justify-between text-[11px] text-slate-400 font-mono tabular-nums mt-1">
            <span>{formatClockSec(progressSec)}</span>
            <span>{formatClockSec(track.durationSec)}</span>
          </div>
        </div>

        {/* Transport & Quick Actions */}
        <div className="flex items-center justify-between gap-2">
          <div className="flex items-center gap-1.5">
            <button
              type="button"
              onClick={onPrev}
              aria-label="Previous track"
              className="p-2 rounded-xl bg-white/[0.06] hover:bg-white/[0.12] border border-white/10 text-slate-200 transition-colors"
            >
              <SkipBack className="w-4 h-4" />
            </button>
            <button
              type="button"
              onClick={onTogglePlay}
              aria-label={isPlaying ? "Pause" : "Play"}
              className="px-4 py-2 rounded-xl bg-white text-slate-950 hover:bg-slate-200 font-medium text-xs transition-colors flex items-center gap-1.5 whitespace-nowrap shrink-0"
            >
              {isPlaying ? <Pause className="w-3.5 h-3.5" /> : <Play className="w-3.5 h-3.5" />}
              {isPlaying ? "Pause" : "Play"}
            </button>
            <button
              type="button"
              onClick={onNext}
              aria-label="Next track"
              className="p-2 rounded-xl bg-white/[0.06] hover:bg-white/[0.12] border border-white/10 text-slate-200 transition-colors"
            >
              <SkipForward className="w-4 h-4" />
            </button>
          </div>

          <div className="flex items-center gap-1.5">
            <button
              type="button"
              onClick={onToggleCaptions}
              className={`px-2.5 py-1.5 rounded-xl text-[11px] font-medium border transition-colors flex items-center gap-1 whitespace-nowrap shrink-0 ${
                liveCaptionsEnabled
                  ? "bg-sky-500/20 border-sky-400/40 text-sky-100"
                  : "bg-white/[0.05] border-white/10 text-slate-300 hover:bg-white/10"
              }`}
            >
              <Subtitles className="w-3.5 h-3.5" />
              Captions
            </button>
            <button
              type="button"
              onClick={onOpenSearch}
              className="px-2.5 py-1.5 rounded-xl text-[11px] font-medium bg-white/[0.05] border border-white/10 text-slate-200 hover:bg-white/10 transition-colors flex items-center gap-1 whitespace-nowrap shrink-0"
            >
              <Search className="w-3.5 h-3.5" />
              YouTube
            </button>
          </div>
        </div>
      </div>

      {/* Right: Synchronized Karaoke Lyrics + Live Captions */}
      <div className="md:col-span-6 border-t md:border-t-0 md:border-l border-white/10 pt-3 md:pt-0 md:pl-4 flex flex-col justify-between">
        <div>
          <div className="flex items-center justify-between text-[11px] text-slate-400 mb-2">
            <span>Synchronized Lyrics</span>
            <span>{isPlaying ? "Karaoke Sync Active" : "Paused"}</span>
          </div>
          <div className="space-y-1.5 max-h-[140px] overflow-y-auto pr-1">
            {track.lyrics.map((line, i) => {
              const isCurrent = i === activeLyricIdx;
              const isPast = i < activeLyricIdx;
              return (
                <button
                  key={`${track.id}-${line.timeSec}`}
                  type="button"
                  onClick={() => onSeek(line.timeSec)}
                  className={`block w-full text-left text-xs leading-relaxed transition-all duration-200 rounded-lg px-2 py-1 ${
                    isCurrent
                      ? "text-white font-semibold bg-sky-500/15"
                      : isPast
                      ? "text-slate-500 hover:text-slate-300"
                      : "text-slate-400 hover:text-slate-200"
                  }`}
                >
                  {line.text}
                </button>
              );
            })}
          </div>
        </div>

        {liveCaptionsEnabled && (
          <div className="mt-2.5 pt-2 border-t border-white/8 text-[11px] text-slate-300 flex items-center justify-between gap-2">
            <span className="text-slate-400 shrink-0">Live Captions</span>
            <span className="truncate text-sky-200">{captionLine}</span>
          </div>
        )}
      </div>
    </div>
  );
};

// ============================================================================
// 2. APPS TAB
// ============================================================================
interface AppsTabProps {
  apps: DesktopWindowApp[];
  onFocusApp: (id: string) => void;
  onCloseApp: (id: string) => void;
  onRefreshApps: () => void;
}

export const AppsTabView: React.FC<AppsTabProps> = ({
  apps,
  onFocusApp,
  onCloseApp,
  onRefreshApps,
}) => {
  return (
    <div>
      <div className="flex items-center justify-between mb-3">
        <div className="text-xs text-slate-400">
          Open Windows · {apps.length} active · Auto-refresh enabled
        </div>
        <button
          type="button"
          onClick={onRefreshApps}
          className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 border border-white/10 text-[11px] text-slate-200 flex items-center gap-1.5 transition-colors whitespace-nowrap shrink-0"
        >
          <RefreshCw className="w-3 h-3" />
          Refresh
        </button>
      </div>

      {apps.length === 0 ? (
        <div className="py-8 text-center text-xs text-slate-400">
          No open desktop windows detected. Click Refresh to restore workspace windows.
        </div>
      ) : (
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-2 max-h-[200px] overflow-y-auto pr-1">
          {apps.map((app) => (
            <div
              key={app.id}
              onClick={() => onFocusApp(app.id)}
              role="button"
              tabIndex={0}
              onKeyDown={(e) => {
                if (e.key === "Enter" || e.key === " ") {
                  e.preventDefault();
                  onFocusApp(app.id);
                }
              }}
              className={`group flex items-center justify-between gap-3 px-3 py-2.5 rounded-xl border transition-colors cursor-pointer ${
                app.isFocused
                  ? "bg-sky-500/14 border-sky-400/35"
                  : "bg-white/[0.04] border-white/8 hover:bg-white/[0.08]"
              }`}
            >
              <div className="min-w-0 flex-1">
                <div className="flex items-center gap-2">
                  <span className="text-xs font-semibold text-white truncate">
                    {app.name}
                  </span>
                  {app.isFocused && (
                    <span className="text-[10px] text-sky-300 font-medium">Focused</span>
                  )}
                </div>
                <p className="text-[11px] text-slate-400 truncate mt-0.5">
                  {app.windowTitle}
                </p>
              </div>
              <div className="flex items-center gap-2 shrink-0">
                <span className="text-[10px] font-mono tabular-nums text-slate-500">
                  {app.memoryMb} MB
                </span>
                <button
                  type="button"
                  onClick={(e) => {
                    e.stopPropagation();
                    onCloseApp(app.id);
                  }}
                  aria-label={`Close ${app.name}`}
                  className="opacity-0 group-hover:opacity-100 focus-visible:opacity-100 p-1 rounded-lg bg-rose-500/20 text-rose-200 hover:bg-rose-500/35 transition-all"
                >
                  <X className="w-3 h-3" />
                </button>
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  );
};

// ============================================================================
// 3. SHELF TAB
// ============================================================================
interface ShelfTabProps {
  items: ShelfEntry[];
  onAddItems: (entries: ShelfEntry[]) => void;
  onOpenItem: (item: ShelfEntry) => void;
  onRevealItem: (item: ShelfEntry) => void;
  onRemoveItem: (id: string) => void;
}

export const ShelfTabView: React.FC<ShelfTabProps> = ({
  items,
  onAddItems,
  onOpenItem,
  onRevealItem,
  onRemoveItem,
}) => {
  const [dragActive, setDragActive] = useState(false);
  const [quickText, setQuickText] = useState("");
  const [contextMenu, setContextMenu] = useState<{
    item: ShelfEntry;
    x: number;
    y: number;
  } | null>(null);

  const handleDrop = (e: React.DragEvent) => {
    e.preventDefault();
    setDragActive(false);
    const nowLabel = new Date().toLocaleTimeString([], {
      hour: "2-digit",
      minute: "2-digit",
    });

    const added: ShelfEntry[] = [];
    if (e.dataTransfer.files && e.dataTransfer.files.length > 0) {
      Array.from(e.dataTransfer.files).forEach((file, idx) => {
        const kb = Math.max(1, Math.round(file.size / 1024));
        added.push({
          id: `shelf-${Date.now()}-${idx}`,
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
        added.push({
          id: `shelf-${Date.now()}`,
          kind: "text",
          name: text.length > 28 ? `${text.slice(0, 28)}...` : text,
          pathOrContent: text,
          sizeLabel: `${text.length} chars`,
          addedAt: `Today · ${nowLabel}`,
        });
      }
    }

    if (added.length > 0) onAddItems(added);
  };

  return (
    <div
      className="relative"
      onClick={() => setContextMenu(null)}
      onDragOver={(e) => {
        e.preventDefault();
        setDragActive(true);
      }}
      onDragLeave={() => setDragActive(false)}
      onDrop={handleDrop}
    >
      <div
        className={`rounded-xl border border-dashed px-3.5 py-2.5 mb-3 flex flex-wrap items-center justify-between gap-2 transition-colors ${
          dragActive
            ? "border-sky-400 bg-sky-500/14"
            : "border-white/14 bg-white/[0.03]"
        }`}
      >
        <div className="flex items-center gap-2 text-xs text-slate-300">
          <Upload className="w-3.5 h-3.5 text-sky-400 shrink-0" />
          <span>Drop files, folders, or text here — saved across restarts</span>
        </div>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            const clean = quickText.trim();
            if (!clean) return;
            onAddItems([
              {
                id: `shelf-${Date.now()}`,
                kind: "text",
                name: clean.length > 26 ? `${clean.slice(0, 26)}...` : clean,
                pathOrContent: clean,
                sizeLabel: `${clean.length} chars`,
                addedAt: `Today · ${new Date().toLocaleTimeString([], {
                  hour: "2-digit",
                  minute: "2-digit",
                })}`,
              },
            ]);
            setQuickText("");
          }}
          className="flex items-center gap-1.5"
        >
          <input
            type="text"
            value={quickText}
            onChange={(e) => setQuickText(e.target.value)}
            placeholder="Pin snippet..."
            className="w-36 bg-black/40 border border-white/12 rounded-lg px-2 py-1 text-[11px] text-white placeholder:text-slate-500 focus:outline-none focus:border-sky-400/50"
          />
          <button
            type="submit"
            className="px-2.5 py-1 rounded-lg bg-white/10 hover:bg-white/16 text-[11px] text-white transition-colors whitespace-nowrap shrink-0"
          >
            Pin
          </button>
        </form>
      </div>

      <div className="grid grid-cols-1 sm:grid-cols-3 gap-2 max-h-[155px] overflow-y-auto pr-1">
        {items.map((item) => (
          <div
            key={item.id}
            draggable
            onDragStart={(e) => {
              e.dataTransfer.setData("text/plain", item.pathOrContent);
              e.dataTransfer.effectAllowed = "copyMove";
            }}
            onDoubleClick={() => onOpenItem(item)}
            onContextMenu={(e) => {
              e.preventDefault();
              setContextMenu({ item, x: e.nativeEvent.offsetX, y: e.nativeEvent.offsetY });
            }}
            title="Double-click to open · Drag out to drop elsewhere · Right-click for File Explorer"
            className="group rounded-xl bg-white/[0.04] hover:bg-white/[0.08] border border-white/8 px-3 py-2.5 cursor-grab active:cursor-grabbing transition-colors"
          >
            <div className="flex items-center justify-between gap-2">
              {item.kind === "folder" ? (
                <Folder className="w-4 h-4 text-amber-300 shrink-0" />
              ) : (
                <FileText className="w-4 h-4 text-sky-300 shrink-0" />
              )}
              <button
                type="button"
                onClick={(e) => {
                  e.stopPropagation();
                  onRemoveItem(item.id);
                }}
                aria-label={`Remove ${item.name}`}
                className="opacity-0 group-hover:opacity-100 p-1 rounded text-slate-400 hover:text-rose-300 transition-opacity"
              >
                <Trash2 className="w-3 h-3" />
              </button>
            </div>
            <p className="text-xs font-medium text-white truncate mt-1.5">{item.name}</p>
            <p className="text-[10px] text-slate-400 truncate mt-0.5">
              {item.sizeLabel} · {item.addedAt}
            </p>
          </div>
        ))}
      </div>

      {contextMenu && (
        <div
          className="absolute z-30 bg-[#10141E] border border-white/15 rounded-xl shadow-xl py-1 w-48 text-xs text-slate-200"
          style={{ left: Math.min(260, contextMenu.x), top: Math.min(90, contextMenu.y) }}
        >
          <button
            type="button"
            onClick={() => {
              onRevealItem(contextMenu.item);
              setContextMenu(null);
            }}
            className="w-full px-3 py-1.5 text-left hover:bg-white/10 flex items-center gap-2"
          >
            <FolderOpen className="w-3.5 h-3.5 text-sky-400" />
            Reveal in File Explorer
          </button>
          <button
            type="button"
            onClick={() => {
              navigator.clipboard?.writeText(contextMenu.item.pathOrContent).catch(() => {});
              setContextMenu(null);
            }}
            className="w-full px-3 py-1.5 text-left hover:bg-white/10 flex items-center gap-2"
          >
            <Copy className="w-3.5 h-3.5 text-slate-400" />
            Copy path / text
          </button>
          <button
            type="button"
            onClick={() => {
              onRemoveItem(contextMenu.item.id);
              setContextMenu(null);
            }}
            className="w-full px-3 py-1.5 text-left hover:bg-rose-500/20 text-rose-300 flex items-center gap-2"
          >
            <Trash2 className="w-3.5 h-3.5" />
            Remove from Shelf
          </button>
        </div>
      )}
    </div>
  );
};

// ============================================================================
// 4. CONTROL TAB
// ============================================================================
interface ControlTabProps {
  settings: WindowsNotchSettings;
  localWeather: LocalWeatherSnapshot;
  userMemory: UserMemoryProfile;
  powerCountdown: PowerCountdownState | null;
  clapLevel: number;
  clapListening: boolean;
  updateStatus: string;
  auditLog: AuditLogEntry[];
  onUndoLastAction: () => void;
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
}

const GEMINI_LIVE_VOICES: Array<WindowsNotchSettings["geminiVoiceName"]> = [
  "Kore",
  "Puck",
  "Aoede",
  "Charon",
  "Fenrir",
  "Zephyr",
];

const WEATHER_PREVIEW_MODES: Array<{ id: WeatherPreviewMode; label: string }> = [
  { id: "auto", label: "Live" },
  { id: "clear", label: "☀️ Sun" },
  { id: "sunset", label: "🌅 Sunset" },
  { id: "night", label: "🌙 Moon" },
  { id: "cloudy", label: "☁️ Clouds" },
  { id: "rain", label: "🌧️ Rain" },
  { id: "snow", label: "🌨️ Snow" },
  { id: "wind", label: "💨 Wind" },
  { id: "fog", label: "🌫️ Fog" },
  { id: "thunderstorm", label: "⛈️ Storm" },
];

export const ControlTabView: React.FC<ControlTabProps> = ({
  settings,
  localWeather,
  userMemory,
  powerCountdown,
  clapLevel,
  clapListening,
  updateStatus,
  auditLog,
  onUndoLastAction,
  onUpdateSettings,
  onLockPc,
  onSleepPc,
  onStartCountdown,
  onCancelCountdown,
  onStartBreakNow,
  onOpenPrivacyScreen,
  onSimulateGesture,
  onSimulateClaps,
  onCheckUpdates,
  onToggleWatchScreen,
  onFindMyPhone,
  onSendToPhone,
  onTogglePhoneLink,
  onRegeneratePhoneCode,
  onForgetConversations,
  onTriggerProactiveChat,
}) => {
  const [cameraOpen, setCameraOpen] = useState(false);
  const [voiceSetupOpen, setVoiceSetupOpen] = useState(false);
  const [phoneSetupOpen, setPhoneSetupOpen] = useState(false);
  const [phoneShareInput, setPhoneShareInput] = useState("");
  const [cameraError, setCameraError] = useState("");
  const videoRef = useRef<HTMLVideoElement | null>(null);

  useEffect(() => {
    if (!cameraOpen) return;
    let stream: MediaStream | null = null;
    let cancelled = false;

    navigator.mediaDevices
      ?.getUserMedia({ video: { width: 320, height: 180 } })
      .then((s) => {
        if (cancelled) {
          s.getTracks().forEach((t) => t.stop());
          return;
        }
        stream = s;
        if (videoRef.current) {
          videoRef.current.srcObject = s;
        }
      })
      .catch(() => {
        if (!cancelled) {
          setCameraError(
            "Local camera unavailable in sandbox — use the calibration gesture triggers below."
          );
        }
      });

    return () => {
      cancelled = true;
      if (stream) stream.getTracks().forEach((t) => t.stop());
    };
  }, [cameraOpen]);

  const toggleRows: Array<{
    key: keyof WindowsNotchSettings;
    label: string;
    icon: React.ReactNode;
  }> = [
    { key: "weatherBackdropEnabled", label: "🌦 Weather", icon: <span className="text-xs leading-none">🌦</span> },
    { key: "christmasSceneEnabled", label: "🎄 Christmas", icon: <span className="text-xs leading-none">🎄</span> },
    { key: "watchScreenActive", label: "Watch Screen", icon: <Eye className="w-3.5 h-3.5" /> },
    { key: "phoneLinked", label: "Phone · Pair", icon: <Smartphone className="w-3.5 h-3.5" /> },
    { key: "voiceAssistantEnabled", label: "Voice Assistant", icon: <Sparkles className="w-3.5 h-3.5" /> },
    { key: "clapControlsEnabled", label: "Mic Clap Controls", icon: <Mic className="w-3.5 h-3.5" /> },
    { key: "handGesturesEnabled", label: "Hand Gestures", icon: <Hand className="w-3.5 h-3.5" /> },
    { key: "healthyBreaksEnabled", label: "Healthy Breaks", icon: <Coffee className="w-3.5 h-3.5" /> },
    { key: "standbyPrivacyEnabled", label: "Standby Privacy", icon: <EyeOff className="w-3.5 h-3.5" /> },
    { key: "hideInFullscreen", label: "Hide in Fullscreen", icon: <Monitor className="w-3.5 h-3.5" /> },
    { key: "startWithWindows", label: "Start with Windows", icon: <Power className="w-3.5 h-3.5" /> },
    { key: "autoUpdatesEnabled", label: "Auto-Install Updates", icon: <Download className="w-3.5 h-3.5" /> },
  ];

  return (
    <div className="space-y-3 max-h-[230px] overflow-y-auto pr-1">
      {/* Cancellable Restart / Shutdown Banner */}
      {powerCountdown && (
        <div className="rounded-xl bg-rose-500/18 border border-rose-400/40 px-3.5 py-2.5 flex items-center justify-between gap-3">
          <div>
            <p className="text-xs font-semibold text-rose-100">
              {powerCountdown.action === "restart" ? "Restarting Windows" : "Shutting down Windows"} in{" "}
              <span className="font-mono tabular-nums">{powerCountdown.secondsLeft}s</span>
            </p>
            <p className="text-[11px] text-rose-200/80">
              Clap twice, hold hand gesture, or click Cancel to abort.
            </p>
          </div>
          <button
            type="button"
            onClick={onCancelCountdown}
            className="px-3 py-1.5 rounded-lg bg-white text-slate-950 text-xs font-semibold hover:bg-slate-200 transition-colors whitespace-nowrap shrink-0"
          >
            Cancel
          </button>
        </div>
      )}

      {/* Power Actions + Battery Summary */}
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-wrap items-center gap-1.5">
          <button
            type="button"
            onClick={onLockPc}
            className="px-2.5 py-1.5 rounded-xl bg-white/[0.06] hover:bg-white/12 border border-white/10 text-xs text-slate-100 flex items-center gap-1.5 whitespace-nowrap shrink-0"
          >
            <Lock className="w-3.5 h-3.5 text-sky-300" />
            Lock
          </button>
          <button
            type="button"
            onClick={onSleepPc}
            className="px-2.5 py-1.5 rounded-xl bg-white/[0.06] hover:bg-white/12 border border-white/10 text-xs text-slate-100 flex items-center gap-1.5 whitespace-nowrap shrink-0"
          >
            <Moon className="w-3.5 h-3.5 text-indigo-300" />
            Sleep
          </button>
          <button
            type="button"
            onClick={() => onStartCountdown("restart")}
            className="px-2.5 py-1.5 rounded-xl bg-amber-500/15 hover:bg-amber-500/25 border border-amber-400/30 text-xs text-amber-100 flex items-center gap-1.5 whitespace-nowrap shrink-0"
          >
            <RotateCcw className="w-3.5 h-3.5" />
            Restart
          </button>
          <button
            type="button"
            onClick={() => onStartCountdown("shutdown")}
            className="px-2.5 py-1.5 rounded-xl bg-rose-500/15 hover:bg-rose-500/25 border border-rose-400/30 text-xs text-rose-100 flex items-center gap-1.5 whitespace-nowrap shrink-0"
          >
            <Power className="w-3.5 h-3.5" />
            Shut Down
          </button>
        </div>

        <button
          type="button"
          onClick={() =>
            onUpdateSettings({ batteryCharging: !settings.batteryCharging })
          }
          className="px-2.5 py-1.5 rounded-xl bg-white/[0.04] border border-white/10 text-xs text-slate-200 flex items-center gap-1.5 font-mono tabular-nums whitespace-nowrap shrink-0"
        >
          {settings.batteryCharging ? (
            <BatteryCharging className="w-3.5 h-3.5 text-emerald-400" />
          ) : (
            <Battery className="w-3.5 h-3.5 text-slate-300" />
          )}
          {settings.batteryPercent}% {settings.batteryCharging ? "AC" : "Bat"}
        </button>
      </div>

      {/* Volume, Brightness, Wi-Fi & Bluetooth */}
      <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 pt-1">
        <div className="flex items-center gap-2.5">
          <button
            type="button"
            onClick={() => onUpdateSettings({ muted: !settings.muted })}
            aria-label="Toggle mute"
            className="p-1.5 rounded-lg bg-white/[0.06] text-slate-200 hover:bg-white/12"
          >
            {settings.muted ? <VolumeX className="w-3.5 h-3.5 text-rose-300" /> : <Volume2 className="w-3.5 h-3.5 text-sky-300" />}
          </button>
          <input
            type="range"
            min={0}
            max={100}
            value={settings.muted ? 0 : settings.volume}
            onChange={(e) => onUpdateSettings({ volume: Number(e.target.value), muted: false })}
            aria-label="System volume"
            className="flex-1 h-1.5 accent-sky-400"
          />
          <span className="text-[11px] font-mono tabular-nums text-slate-400 w-8 text-right">
            {settings.muted ? "Mute" : `${settings.volume}%`}
          </span>
        </div>

        <div className="flex items-center gap-2.5">
          <Sun className="w-3.5 h-3.5 text-amber-300 shrink-0 ml-1" />
          <input
            type="range"
            min={10}
            max={100}
            value={settings.brightness}
            onChange={(e) => onUpdateSettings({ brightness: Number(e.target.value) })}
            aria-label="Screen brightness"
            className="flex-1 h-1.5 accent-amber-300"
          />
          <span className="text-[11px] font-mono tabular-nums text-slate-400 w-8 text-right">
            {settings.brightness}%
          </span>
        </div>
      </div>

      {/* Feature Toggles Grid */}
      <div className="grid grid-cols-2 sm:grid-cols-5 gap-1.5">
        {toggleRows.map((item) => {
          const isVoiceChip = item.key === "voiceAssistantEnabled";
          const isPhoneChip = item.key === "phoneLinked";
          const isWatchChip = item.key === "watchScreenActive";
          const active = isVoiceChip
            ? voiceSetupOpen || Boolean(settings.voiceAssistantEnabled)
            : isPhoneChip
            ? phoneSetupOpen || Boolean(settings.phoneLinked)
            : Boolean(settings[item.key]);
          const isWeatherChip = item.key === "weatherBackdropEnabled";
          const isChristmasChip = item.key === "christmasSceneEnabled";
          const displayLabel = isVoiceChip
            ? `Voice · ${settings.geminiVoiceName || "Kore"}`
            : isPhoneChip
            ? settings.phoneLinked
              ? `Phone · ${settings.phoneBatteryPercent}%`
              : "Phone · Pair"
            : isWatchChip
            ? settings.watchScreenActive
              ? "Watching..."
              : "Watch Screen"
            : isWeatherChip
            ? settings.weatherBackdropEnabled
              ? `Weather · ${localWeather.temperatureC}°C`
              : "Weather Off"
            : isChristmasChip
            ? settings.christmasSceneEnabled
              ? isDecemberMonth()
                ? "Christmas ON"
                : "Christmas (Dec)"
              : "Christmas Off"
            : item.label;
          return (
            <button
              key={item.key}
              type="button"
              onClick={() => {
                if (isVoiceChip) {
                  setVoiceSetupOpen((v) => !v);
                  setPhoneSetupOpen(false);
                } else if (isPhoneChip) {
                  setPhoneSetupOpen((v) => !v);
                  setVoiceSetupOpen(false);
                } else if (isWatchChip) {
                  onToggleWatchScreen();
                } else {
                  onUpdateSettings({ [item.key]: !Boolean(settings[item.key]) });
                }
              }}
              className={`px-2.5 py-2 rounded-xl border text-left transition-colors flex items-center justify-between gap-1.5 ${
                isWatchChip && settings.watchScreenActive
                  ? "bg-emerald-500/18 border-emerald-400/45 text-emerald-100"
                  : isChristmasChip && active
                  ? "bg-emerald-500/16 border-emerald-400/40 text-emerald-100"
                  : active
                  ? "bg-sky-500/14 border-sky-400/35 text-white"
                  : "bg-white/[0.03] border-white/8 text-slate-400 hover:text-slate-200"
              }`}
            >
              <span className="flex items-center gap-1.5 text-[11px] font-medium truncate">
                {item.icon}
                <span className="truncate">{displayLabel}</span>
              </span>
              {active && <Check className="w-3 h-3 text-sky-300 shrink-0" />}
            </button>
          );
        })}
      </div>

      {/* Weather & December Christmas Scene Strip */}
      <div className="rounded-xl bg-white/[0.035] border border-white/10 p-2.5 space-y-2">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="text-[11px] text-slate-200">
            <span className="font-semibold text-white">
              🌦 Ambient Privacy, Standby &amp; Break Sky
            </span>
            <span className="text-slate-400">
              {" "}
              · {localWeather.locationName} ({localWeather.temperatureC}°C, {localWeather.conditionLabel})
              {settings.christmasSceneEnabled && isDecemberMonth() ? " · 🎄 Santa Hat & Tree Active" : ""}
            </span>
          </div>
          <div className="flex items-center gap-1.5">
            <button
              type="button"
              onClick={onOpenPrivacyScreen}
              className="px-2 py-0.5 rounded-lg bg-sky-500/20 hover:bg-sky-500/30 border border-sky-400/35 text-[10px] font-medium text-sky-100"
            >
              Open Standby
            </button>
            <button
              type="button"
              onClick={onStartBreakNow}
              className="px-2 py-0.5 rounded-lg bg-emerald-500/20 hover:bg-emerald-500/30 border border-emerald-400/35 text-[10px] font-medium text-emerald-100"
            >
              Open Break
            </button>
          </div>
        </div>
        {settings.weatherBackdropEnabled && (
          <div className="flex flex-wrap items-center gap-1">
            {WEATHER_PREVIEW_MODES.map((m) => {
              const selected = (settings.weatherPreviewOverride || "auto") === m.id;
              return (
                <button
                  key={m.id}
                  type="button"
                  onClick={() => onUpdateSettings({ weatherPreviewOverride: m.id })}
                  className={`px-2 py-0.5 rounded-lg border text-[10px] transition-colors ${
                    selected
                      ? "bg-sky-500/25 border-sky-400/45 text-white font-medium"
                      : "bg-white/[0.04] border-white/10 text-slate-300 hover:text-white"
                  }`}
                >
                  {m.label}
                </button>
              );
            })}
          </div>
        )}
      </div>

      {/* Copilot Preferences (Local Writing Tone, Chrome Profile & Smart Undo Audit) */}
      <div className="rounded-xl bg-white/[0.035] border border-white/10 p-2.5 space-y-2">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="text-[10.5px] font-semibold text-white">Writing Tone:</span>
            {(["Natural", "Professional", "Witty/Casual"] as WritingTone[]).map((tone) => {
              const active = (settings.preferredWritingTone || "Natural") === tone;
              return (
                <button
                  key={tone}
                  type="button"
                  onClick={() => onUpdateSettings({ preferredWritingTone: tone })}
                  className={`px-2 py-0.5 rounded-lg border text-[10px] transition-colors ${
                    active
                      ? "bg-sky-500/25 border-sky-400/50 text-white font-medium"
                      : "bg-white/[0.04] border-white/10 text-slate-300 hover:text-white"
                  }`}
                >
                  {tone}
                </button>
              );
            })}
          </div>
          <div className="flex items-center gap-1.5">
            <span className="text-[10.5px] text-slate-400">Chrome Profile:</span>
            {(["Default", "Profile 1", "Profile 2"] as const).map((prof) => {
              const active = (settings.defaultChromeProfile || "Profile 1") === prof;
              return (
                <button
                  key={prof}
                  type="button"
                  onClick={() => onUpdateSettings({ defaultChromeProfile: prof })}
                  className={`px-2 py-0.5 rounded-lg border text-[10px] transition-colors ${
                    active
                      ? "bg-emerald-500/22 border-emerald-400/45 text-emerald-100 font-medium"
                      : "bg-white/[0.04] border-white/10 text-slate-300 hover:text-white"
                  }`}
                >
                  {prof}
                </button>
              );
            })}
          </div>
        </div>

        {auditLog.length > 0 && (
          <div className="pt-1.5 border-t border-white/8 flex items-center justify-between gap-2 text-[10px]">
            <span className="text-slate-400 truncate">
              Last audit: <span className="text-slate-200">{auditLog[0].summary}</span>
            </span>
            {auditLog.some((e) => e.undoable && !e.undone) && (
              <button
                type="button"
                onClick={onUndoLastAction}
                className="px-2 py-0.5 rounded-lg bg-amber-500/20 hover:bg-amber-500/30 border border-amber-400/35 text-amber-100 shrink-0"
              >
                Undo Last
              </button>
            )}
          </div>
        )}
      </div>

      {/* Private Local Wi-Fi Phone Link Drawer (Notch Island for Android) */}
      {phoneSetupOpen && (
        <div className="rounded-xl bg-emerald-500/10 border border-emerald-400/25 p-2.5 space-y-2">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div>
              <p className="text-[11px] font-semibold text-white">
                📱 Your Phone, Linked · Private Local Wi-Fi (UDP 47621 / HTTP 47622)
              </p>
              <p className="text-[10px] text-slate-300">
                {settings.phoneLinked
                  ? `Paired with ${settings.phoneName} (${settings.phoneBatteryPercent}% battery) · Notifications, Replies, Find My Phone & LAN file transfer active.`
                  : "In Notch Island for Android: Link with your PC → Find my PC, then enter this 6-digit code."}
              </p>
            </div>
            <div className="flex items-center gap-1.5">
              <span className="px-2.5 py-1 rounded-lg bg-black/50 border border-emerald-400/35 font-mono text-xs tracking-widest text-emerald-200">
                {settings.phonePairingCode}
              </span>
              <button
                type="button"
                onClick={onRegeneratePhoneCode}
                className="px-2 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 border border-white/10 text-[10px] text-slate-200"
              >
                New Code
              </button>
              <button
                type="button"
                onClick={onTogglePhoneLink}
                className={`px-2.5 py-1 rounded-lg border text-[10px] font-medium ${
                  settings.phoneLinked
                    ? "bg-rose-500/20 border-rose-400/40 text-rose-100"
                    : "bg-emerald-500/25 border-emerald-400/45 text-emerald-100"
                }`}
              >
                {settings.phoneLinked ? "Unlink" : "Pair Phone"}
              </button>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-1.5">
            <button
              type="button"
              onClick={onFindMyPhone}
              className="px-2.5 py-1 rounded-lg bg-amber-500/20 hover:bg-amber-500/30 border border-amber-400/35 text-[10.5px] text-amber-100 whitespace-nowrap"
            >
              Find My Phone (Ring 30s)
            </button>
            <form
              onSubmit={(e) => {
                e.preventDefault();
                const clean = phoneShareInput.trim();
                if (!clean) return;
                const isLink = /^https?:\/\//i.test(clean);
                onSendToPhone(isLink ? "link" : "file", clean);
                setPhoneShareInput("");
              }}
              className="flex-1 flex items-center gap-1.5 min-w-[200px]"
            >
              <input
                type="text"
                value={phoneShareInput}
                onChange={(e) => setPhoneShareInput(e.target.value)}
                placeholder="Send link or file name to Download/Notch..."
                className="flex-1 bg-black/45 border border-white/12 rounded-lg px-2 py-1 text-[11px] text-white placeholder:text-slate-500 focus:outline-none focus:border-emerald-400/50"
              />
              <button
                type="submit"
                className="px-2.5 py-1 rounded-lg bg-white/10 hover:bg-white/16 text-[10.5px] text-white whitespace-nowrap"
              >
                Send to Phone
              </button>
            </form>
          </div>
        </div>
      )}

      {/* Gemini Live Voice Setup Drawer (opened from Voice chip) */}
      {voiceSetupOpen && (
        <div className="rounded-xl bg-sky-500/10 border border-sky-400/25 p-2.5 space-y-2">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div>
              <p className="text-[11px] font-semibold text-white">
                🎙 Talk with {userMemory.assistantName || "Notch"} · Gemini Live Voice
              </p>
              <p className="text-[10px] text-slate-300">
                Click header mic, press Ctrl+Alt+T, say “Hey {userMemory.assistantName || "Notch"}”, or clap 4 times. Stays open during music (15m quiet timeout).
              </p>
            </div>
            <button
              type="button"
              onClick={() => onUpdateSettings({ ttsEnabled: !settings.ttsEnabled })}
              className={`px-2 py-1 rounded-lg border text-[10px] font-medium ${
                settings.ttsEnabled
                  ? "bg-sky-500/20 border-sky-400/40 text-sky-100"
                  : "bg-white/[0.06] border-white/10 text-slate-300"
              }`}
            >
              Speaking Voice: {settings.ttsEnabled ? "ON" : "OFF"}
            </button>
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="text-[10px] text-slate-400 mr-1">Voice:</span>
            {GEMINI_LIVE_VOICES.map((voice) => {
              const selected = (settings.geminiVoiceName || "Kore") === voice;
              return (
                <button
                  key={voice}
                  type="button"
                  onClick={() => onUpdateSettings({ geminiVoiceName: voice })}
                  className={`px-2 py-0.5 rounded-lg border text-[10.5px] font-medium transition-colors ${
                    selected
                      ? "bg-sky-500/25 border-sky-400/50 text-white"
                      : "bg-white/[0.05] border-white/10 text-slate-300 hover:text-white"
                  }`}
                >
                  {voice}
                </button>
              );
            })}
          </div>
          <div className="flex flex-wrap items-center gap-1.5 pt-1 border-t border-white/10">
            <button
              type="button"
              onClick={() => onUpdateSettings({ wakeWordEnabled: !settings.wakeWordEnabled })}
              className={`px-2 py-1 rounded-lg border text-[10px] font-medium ${
                settings.wakeWordEnabled
                  ? "bg-sky-500/20 border-sky-400/40 text-sky-100"
                  : "bg-white/[0.05] border-white/10 text-slate-300"
              }`}
            >
              Wake Word (“Hey {userMemory.assistantName || "Notch"}”): {settings.wakeWordEnabled ? "ON" : "OFF"}
            </button>
            <button
              type="button"
              onClick={() =>
                onUpdateSettings({ proactiveChatsEnabled: !settings.proactiveChatsEnabled })
              }
              className={`px-2 py-1 rounded-lg border text-[10px] font-medium ${
                settings.proactiveChatsEnabled
                  ? "bg-sky-500/20 border-sky-400/40 text-sky-100"
                  : "bg-white/[0.05] border-white/10 text-slate-300"
              }`}
            >
              Proactive Chats (≤3/day): {settings.proactiveChatsEnabled ? "ON" : "OFF"}
            </button>
            <button
              type="button"
              onClick={() =>
                onUpdateSettings({ talkOnDueTodoEnabled: !settings.talkOnDueTodoEnabled })
              }
              className={`px-2 py-1 rounded-lg border text-[10px] font-medium ${
                settings.talkOnDueTodoEnabled
                  ? "bg-sky-500/20 border-sky-400/40 text-sky-100"
                  : "bg-white/[0.05] border-white/10 text-slate-300"
              }`}
            >
              Talk on Due To-Do: {settings.talkOnDueTodoEnabled ? "ON" : "OFF"}
            </button>
            <button
              type="button"
              onClick={onTriggerProactiveChat}
              className="px-2 py-1 rounded-lg bg-emerald-500/18 hover:bg-emerald-500/28 border border-emerald-400/35 text-[10px] text-emerald-100"
            >
              Check-In Now
            </button>
            <button
              type="button"
              onClick={onForgetConversations}
              className="px-2 py-1 rounded-lg bg-rose-500/18 hover:bg-rose-500/28 border border-rose-400/35 text-[10px] text-rose-100"
            >
              Forget Memory
            </button>
          </div>
          <p className="text-[10px] text-slate-400 truncate">
            Memory: {userMemory.name} · {userMemory.contacts?.length ?? 0} nickname(s) ·{" "}
            {userMemory.longTermNotes.length} goal(s) · {userMemory.recentConversations.length}/300 saved turns
          </p>
        </div>
      )}

      {/* Camera Calibration, Clap Monitor, Break & Standby Triggers, Updates */}
      <div className="flex flex-wrap items-center justify-between gap-2 pt-1 border-t border-white/8">
        <div className="flex flex-wrap items-center gap-1.5">
          <button
            type="button"
            onClick={() => setCameraOpen((v) => !v)}
            className="px-2.5 py-1.5 rounded-lg bg-white/[0.06] hover:bg-white/12 border border-white/10 text-[11px] text-slate-200 flex items-center gap-1.5 whitespace-nowrap shrink-0"
          >
            <Camera className="w-3 h-3 text-sky-300" />
            {cameraOpen ? "Close Camera" : "Camera Preview"}
          </button>
          <button
            type="button"
            onClick={onStartBreakNow}
            className="px-2.5 py-1.5 rounded-lg bg-white/[0.06] hover:bg-white/12 border border-white/10 text-[11px] text-slate-200 whitespace-nowrap shrink-0"
          >
            Start Break
          </button>
          <button
            type="button"
            onClick={onOpenPrivacyScreen}
            className="px-2.5 py-1.5 rounded-lg bg-white/[0.06] hover:bg-white/12 border border-white/10 text-[11px] text-slate-200 whitespace-nowrap shrink-0"
          >
            Privacy (Ctrl+Alt+P)
          </button>
          <button
            type="button"
            onClick={() => onUpdateSettings({ wifiEnabled: !settings.wifiEnabled })}
            className={`px-2 py-1.5 rounded-lg border text-[11px] flex items-center gap-1 whitespace-nowrap shrink-0 ${
              settings.wifiEnabled
                ? "bg-white/[0.06] border-white/10 text-slate-200"
                : "bg-rose-500/15 border-rose-400/30 text-rose-200"
            }`}
          >
            <Wifi className="w-3 h-3" />
            {settings.wifiEnabled ? settings.wifiName : "Wi-Fi Off"}
          </button>
          <button
            type="button"
            onClick={() => onUpdateSettings({ bluetoothEnabled: !settings.bluetoothEnabled })}
            className="px-2 py-1.5 rounded-lg bg-white/[0.06] border border-white/10 text-[11px] text-slate-200 flex items-center gap-1 whitespace-nowrap shrink-0"
          >
            <Bluetooth className="w-3 h-3 text-sky-300" />
            {settings.bluetoothEnabled ? "BT On" : "BT Off"}
          </button>
        </div>

        <button
          type="button"
          onClick={onCheckUpdates}
          className="px-2.5 py-1.5 rounded-lg bg-white/[0.05] hover:bg-white/12 border border-white/10 text-[11px] text-slate-300 whitespace-nowrap shrink-0"
        >
          {updateStatus || "v4.1.0 · Check Updates"}
        </button>
      </div>

      {/* Camera Preview Calibration + Clap Local Testing Row */}
      {cameraOpen && (
        <div className="rounded-xl bg-black/45 border border-white/10 p-3 flex flex-col sm:flex-row items-center gap-3">
          <div className="w-40 h-24 rounded-lg overflow-hidden bg-slate-950 border border-white/10 shrink-0 flex items-center justify-center">
            {cameraError ? (
              <span className="text-[10px] text-slate-400 px-2 text-center leading-snug">
                {cameraError}
              </span>
            ) : (
              <video
                ref={videoRef}
                autoPlay
                muted
                playsInline
                className="w-full h-full object-cover"
              />
            )}
          </div>
          <div className="flex-1 min-w-0 space-y-2">
            <p className="text-[11px] text-slate-300">
              Local-only hand tracking calibration (frames never stored or uploaded; ignores small background hands).
            </p>
            <div className="flex flex-wrap gap-1.5">
              <button
                type="button"
                onClick={() => onSimulateGesture("fist")}
                className="px-2.5 py-1 rounded-lg bg-white/10 hover:bg-white/16 text-[11px] text-white"
              >
                Test Closed Fist → Lock
              </button>
              <button
                type="button"
                onClick={() => onSimulateGesture("palm")}
                className="px-2.5 py-1 rounded-lg bg-amber-500/20 hover:bg-amber-500/30 text-[11px] text-amber-100"
              >
                Test Open Palm → Restart
              </button>
              <button
                type="button"
                onClick={() => onSimulateGesture("hold_cancel")}
                className="px-2.5 py-1 rounded-lg bg-emerald-500/20 hover:bg-emerald-500/30 text-[11px] text-emerald-100"
              >
                Hold Gesture → Cancel
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Local Clap Sensor Status Bar */}
      {settings.clapControlsEnabled && (
        <div className="rounded-xl bg-white/[0.03] border border-white/8 px-3 py-2 flex flex-wrap items-center justify-between gap-2 text-[11px]">
          <div className="flex items-center gap-2 text-slate-300">
            <span>Clap Sensor ({clapListening ? "Local Mic Live" : "Standby"} · never recorded)</span>
            <div className="w-16 h-1.5 rounded-full bg-white/10 overflow-hidden">
              <div
                className="h-full bg-sky-400 transition-[width] duration-75"
                style={{ width: `${Math.round(clapLevel * 100)}%` }}
              />
            </div>
          </div>
          <div className="flex items-center gap-1.5">
            <button
              type="button"
              onClick={() => onSimulateClaps(2)}
              className="px-2 py-0.5 rounded bg-white/8 hover:bg-white/14 text-slate-200"
            >
              2 Claps
            </button>
            <button
              type="button"
              onClick={() => onSimulateClaps(3)}
              className="px-2 py-0.5 rounded bg-white/8 hover:bg-white/14 text-slate-200"
            >
              3 Claps
            </button>
            <button
              type="button"
              onClick={() => onSimulateClaps(4)}
              className="px-2 py-0.5 rounded bg-sky-500/20 hover:bg-sky-500/30 border border-sky-400/35 text-sky-100"
            >
              4 Claps (Talk)
            </button>
          </div>
        </div>
      )}
    </div>
  );
};
