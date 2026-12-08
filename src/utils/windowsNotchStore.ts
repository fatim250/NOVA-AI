import type {
  ChatConversation,
  DesktopWindowApp,
  DropletAlertItem,
  MediaTrackItem,
  ShelfEntry,
  TodoTaskItem,
  TrackedActivityJob,
  UserMemoryProfile,
  WindowsNotchSettings,
} from "../types/windowsNotch";

const STORAGE_PREFIX = "windows_notch_appdata_v1201";

export const DEFAULT_WINDOWS_NOTCH_SETTINGS: WindowsNotchSettings = {
  startWithWindows: true,
  hideInFullscreen: true,
  handGesturesEnabled: false,
  clapControlsEnabled: true,
  healthyBreaksEnabled: true,
  breakIntervalMinutes: 45,
  breakDurationSeconds: 180,
  voiceAssistantEnabled: true,
  ttsEnabled: true,
  quietVoiceDuringMusic: true,
  duckMediaDuringSpeech: true,
  standbyPrivacyEnabled: true,
  standbyIdleSeconds: 180,
  autoUpdatesEnabled: true,
  gpuAcceleratedJango: true,
  liveCaptionsEnabled: true,
  darkMode: true,
  wifiEnabled: true,
  wifiName: "Studio-5G",
  bluetoothEnabled: true,
  volume: 72,
  muted: false,
  brightness: 84,
  batteryPercent: 86,
  batteryCharging: true,
  lowStorageGb: 142,
  companionRoaming: false,
  geminiVoiceName: "Kore",
  wakeWordEnabled: true,
  proactiveChatsEnabled: true,
  talkOnDueTodoEnabled: true,
  phoneLinked: false,
  phoneName: "Notch Island Android",
  phoneBatteryPercent: 78,
  phonePairingCode: String(Math.floor(100000 + Math.random() * 900000)),
  watchScreenActive: false,
  weatherBackdropEnabled: true,
  christmasSceneEnabled: true,
  weatherPreviewOverride: "auto",
  preferredWritingTone: "Natural",
  defaultChromeProfile: "Profile 1",
  chromeProfileAliases: {
    personal: "Profile 1",
    work: "Profile 2",
    default: "Default",
  },
};

export const INITIAL_MEDIA_TRACKS: MediaTrackItem[] = [
  {
    id: "trk-midnight-amber",
    title: "Amber Streetlight",
    artist: "Kieran Vance",
    channel: "Kieran Vance · Official",
    sourceApp: "Spotify",
    durationSec: 214,
    artworkUrl: "/src/assets/images/album_midnight_synth_1796130040313.jpg",
    youtubeUrl: "https://www.youtube.com/results?search_query=ambient+electronic+focus+music",
    lyrics: [
      { timeSec: 0, text: "Rain softens every window on the avenue" },
      { timeSec: 12, text: "Amber glass reflecting midnight blue" },
      { timeSec: 26, text: "Quiet pulse beneath the static glow" },
      { timeSec: 42, text: "Take a breath and let the evening slow" },
      { timeSec: 58, text: "Footsteps fading down the silver lane" },
      { timeSec: 74, text: "Every chord dissolves into the rain" },
      { timeSec: 94, text: "Hold the rhythm while the city sleeps" },
      { timeSec: 116, text: "Steady light the quiet harbor keeps" },
    ],
  },
  {
    id: "trk-alpine-mist",
    title: "Pine Ridge at Dawn",
    artist: "Nordic Tape Club",
    channel: "Nordic Tape Club",
    sourceApp: "YouTube Music",
    durationSec: 196,
    artworkUrl: "/src/assets/images/album_alpine_ambient_1796130041176.jpg",
    youtubeUrl: "https://www.youtube.com/results?search_query=nordic+ambient+instrumental",
    lyrics: [
      { timeSec: 0, text: "Cold silver fog across the cedar line" },
      { timeSec: 18, text: "Still water mirrors every silent pine" },
      { timeSec: 38, text: "First daylight tracing across the ridge" },
      { timeSec: 60, text: "Soft analog warmth on the timber bridge" },
      { timeSec: 84, text: "Instrumental drift — breathe in, breathe out" },
    ],
  },
  {
    id: "trk-tokyo-glass",
    title: "Rain on Studio Glass",
    artist: "Haruto Sato",
    channel: "Haruto Sato Sessions",
    sourceApp: "Windows Notch",
    durationSec: 184,
    artworkUrl: "/src/assets/images/album_tokyo_lofi_1796130040435.jpg",
    youtubeUrl: "https://www.youtube.com/results?search_query=late+night+tokyo+lofi+rain",
    lyrics: [
      { timeSec: 0, text: "Drops trace lines across the seventh floor" },
      { timeSec: 16, text: "Warm bokeh drifting past the studio door" },
      { timeSec: 34, text: "Keys hum softly in a minor seventh chord" },
      { timeSec: 54, text: "Focus settles in, no rush toward the dawn" },
    ],
  },
];

export const INITIAL_OPEN_APPS: DesktopWindowApp[] = [
  {
    id: "app-vscode",
    name: "Visual Studio Code",
    windowTitle: "WindowsNotch — MainWindow.JangoGpu.cs",
    category: "editor",
    memoryMb: 612,
    isFocused: true,
  },
  {
    id: "app-terminal",
    name: "Windows Terminal",
    windowTitle: "Claude Code · Refactor GPU animation loop",
    category: "terminal",
    memoryMb: 194,
    isFocused: false,
  },
  {
    id: "app-spotify",
    name: "Spotify",
    windowTitle: "Amber Streetlight — Kieran Vance",
    category: "media",
    memoryMb: 348,
    isFocused: false,
  },
  {
    id: "app-chrome",
    name: "Google Chrome",
    windowTitle: "Windows Notch v1.20.1 Release Checklist",
    category: "browser",
    memoryMb: 842,
    isFocused: false,
  },
  {
    id: "app-figma",
    name: "Figma",
    windowTitle: "Smoked Glass Pill & Droplet Motion Spec",
    category: "design",
    memoryMb: 420,
    isFocused: false,
  },
  {
    id: "app-explorer",
    name: "File Explorer",
    windowTitle: "Documents\\Releases",
    category: "system",
    memoryMb: 118,
    isFocused: false,
  },
];

export const INITIAL_SHELF_ITEMS: ShelfEntry[] = [
  {
    id: "shelf-1",
    kind: "file",
    name: "Release_1.20.1_Notes.md",
    pathOrContent: "C:\\Users\\Demo\\Documents\\Release_1.20.1_Notes.md",
    sizeLabel: "14 KB",
    addedAt: "Today · 09:40",
  },
  {
    id: "shelf-2",
    kind: "folder",
    name: "Design-QA-Screenshots",
    pathOrContent: "C:\\Users\\Demo\\Pictures\\WindowsNotch-QA",
    sizeLabel: "12 items",
    addedAt: "Today · 10:12",
  },
  {
    id: "shelf-3",
    kind: "text",
    name: "SHA-256 Verification Command",
    pathOrContent: "Get-FileHash .\\WindowsNotch-1.20.1-win-x64.zip -Algorithm SHA256",
    sizeLabel: "64 chars",
    addedAt: "Today · 10:35",
  },
];

export const INITIAL_CHATS: ChatConversation[] = [
  {
    id: "chat-whatsapp-maya",
    platform: "WhatsApp",
    contactName: "Maya Chen",
    supportsDirectReply: true,
    unreadCount: 2,
    messages: [
      {
        id: "m1",
        sender: "Maya Chen",
        text: "Did the GPU Jango patch drop idle CPU under 1%?",
        timestamp: "10:41",
      },
      {
        id: "m2",
        sender: "Maya Chen",
        text: "Also are we still on for coffee at 3?",
        timestamp: "10:42",
      },
    ],
  },
  {
    id: "chat-telegram-dev",
    platform: "Telegram",
    contactName: "Liam · Core Eng",
    supportsDirectReply: true,
    unreadCount: 1,
    messages: [
      {
        id: "m3",
        sender: "Liam · Core Eng",
        text: "SHA-256 hash matches on the win-x64 publish artifact.",
        timestamp: "10:18",
      },
    ],
  },
  {
    id: "chat-instagram-sara",
    platform: "Instagram",
    contactName: "Sara K.",
    supportsDirectReply: false,
    unreadCount: 1,
    messages: [
      {
        id: "m4",
        sender: "Sara K.",
        text: "Shared a reel: Minimalist dark desk setups 2026",
        timestamp: "09:54",
      },
    ],
  },
  {
    id: "chat-messenger-alex",
    platform: "Messenger",
    contactName: "Alex Rivera",
    supportsDirectReply: true,
    unreadCount: 0,
    messages: [
      {
        id: "m5",
        sender: "Alex Rivera",
        text: "Let me know when you push the release notes!",
        timestamp: "Yesterday",
      },
    ],
  },
];

export const INITIAL_ACTIVITY_JOBS: TrackedActivityJob[] = [
  {
    id: "job-claude-code",
    app: "Claude Code",
    title: "GPU-accelerate Jango companion",
    detail: "Migrating eyelid & iris transforms to hardware BitmapCache",
    status: "working",
    startedAtMs: Date.now() - 184_000,
    elapsedSec: 184,
  },
  {
    id: "job-terminal",
    app: "Terminal",
    title: "dotnet test WindowsNotch.Tests",
    detail: "24/24 unit & smoke tests passed",
    status: "completed",
    startedAtMs: Date.now() - 420_000,
    elapsedSec: 19,
  },
  {
    id: "job-vscode",
    app: "VS Code",
    title: "MainWindow.BreaksAndPrivacy.cs",
    detail: "Editing active-usage break countdown overlay",
    status: "working",
    startedAtMs: Date.now() - 620_000,
    elapsedSec: 620,
  },
  {
    id: "job-chatgpt",
    app: "ChatGPT",
    title: "WinRT Toast Listener Notes",
    detail: "Idle · waiting for follow-up prompt",
    status: "idle",
    startedAtMs: Date.now() - 1200_000,
    elapsedSec: 48,
  },
];

export const INITIAL_ALERTS: DropletAlertItem[] = [
  {
    id: "alrt-1",
    title: "Maya Chen · WhatsApp",
    body: "Also are we still on for coffee at 3?",
    source: "WhatsApp",
    category: "chat",
    timestamp: "10:42",
    unread: true,
    conversationId: "chat-whatsapp-maya",
    canReply: true,
  },
  {
    id: "alrt-2",
    title: "Windows Terminal · Build Completed",
    body: "dotnet test WindowsNotch.Tests passed (24/24).",
    source: "Terminal",
    category: "activity",
    timestamp: "10:38",
    unread: true,
    appTarget: "Windows Terminal",
  },
  {
    id: "alrt-3",
    title: "USB-C Dock Connected",
    body: "CalDigit TS4 Audio & 100W Power Delivery active.",
    source: "Windows Devices",
    category: "device",
    timestamp: "10:15",
    unread: false,
  },
];

export function createInitialTodos(nowMs = Date.now()): TodoTaskItem[] {
  return [
    {
      id: "todo-1",
      title: "Call mom",
      rawInput: "call mom at 5pm",
      dueAtMs: nowMs + 45 * 60 * 1000,
      dueLabel: "In 45 min",
      completed: false,
      createdAtMs: nowMs - 3600_000,
    },
    {
      id: "todo-2",
      title: "Publish Windows Notch v1.20.1 checksums",
      rawInput: "publish checksums in 15m",
      dueAtMs: nowMs - 10 * 60 * 1000,
      dueLabel: "Overdue · 10m ago",
      completed: false,
      createdAtMs: nowMs - 7200_000,
    },
    {
      id: "todo-3",
      title: "Standup demo with design team",
      rawInput: "standup demo tomorrow 9am",
      dueAtMs: nowMs + 22 * 3600 * 1000,
      dueLabel: "Tomorrow · 9:00 AM",
      completed: false,
      createdAtMs: nowMs - 1800_000,
    },
  ];
}

export const INITIAL_USER_MEMORY: UserMemoryProfile = {
  name: "Alex",
  assistantName: "Notch",
  introduced: true,
  hobbies: ["Mechanical keyboards", "Lo-fi synth production", "Evening running"],
  contacts: [
    {
      nickname: "Maya",
      realName: "Maya Chen",
      platform: "WhatsApp",
    },
  ],
  longTermNotes: [
    "Prefers dark smoked-glass UI with low-distraction notifications.",
    "Usually takes a 3-minute stretch break every 45 minutes of coding.",
  ],
  recentConversations: [
    {
      role: "assistant",
      text: "Welcome back! Windows Notch v3.6.0 is ready with Watch & Help, Phone Link, and memory.",
      timestamp: "09:30",
    },
  ],
  proactiveCountToday: 0,
  proactiveDateKey: new Date().toISOString().slice(0, 10),
};

export function loadLocalSection<T>(key: string, fallback: T): T {
  if (typeof window === "undefined") return fallback;
  try {
    const raw = window.localStorage.getItem(`${STORAGE_PREFIX}:${key}`);
    if (!raw) return fallback;
    const parsed = JSON.parse(raw);
    if (parsed === null || parsed === undefined) return fallback;
    if (typeof fallback === "object" && !Array.isArray(fallback) && fallback !== null) {
      return { ...fallback, ...parsed };
    }
    return parsed as T;
  } catch {
    return fallback;
  }
}

export function saveLocalSection<T>(key: string, value: T): void {
  if (typeof window === "undefined") return;
  try {
    window.localStorage.setItem(`${STORAGE_PREFIX}:${key}`, JSON.stringify(value));
  } catch {
    // Ignore storage quota errors
  }
}
