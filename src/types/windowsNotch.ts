export type NotchState = "droplet" | "collapsed" | "peek" | "expanded" | "hidden";

export type JangoMood =
  | "neutral"
  | "happy"
  | "sad"
  | "sleepy"
  | "surprised"
  | "love"
  | "angry";

export type NotchTabId =
  | "media"
  | "apps"
  | "shelf"
  | "control"
  | "chats"
  | "search"
  | "activity"
  | "alerts"
  | "todo";

export interface LyricLine {
  timeSec: number;
  text: string;
}

export interface MediaTrackItem {
  id: string;
  title: string;
  artist: string;
  channel: string;
  sourceApp: "Spotify" | "YouTube Music" | "Windows Notch" | "Browser";
  durationSec: number;
  artworkUrl: string;
  previewUrl?: string;
  youtubeUrl?: string;
  lyrics: LyricLine[];
}

export interface DesktopWindowApp {
  id: string;
  name: string;
  windowTitle: string;
  category: "editor" | "browser" | "terminal" | "media" | "design" | "system";
  memoryMb: number;
  isFocused: boolean;
  isFullscreen?: boolean;
  isProtected?: boolean;
}

export interface ShelfEntry {
  id: string;
  kind: "file" | "folder" | "text";
  name: string;
  pathOrContent: string;
  sizeLabel: string;
  addedAt: string;
}

export type MessengerPlatform = "WhatsApp" | "Instagram" | "Telegram" | "Messenger";

export interface ChatMessageItem {
  id: string;
  sender: string;
  text: string;
  timestamp: string;
  outgoing?: boolean;
}

export interface ChatConversation {
  id: string;
  platform: MessengerPlatform;
  contactName: string;
  supportsDirectReply: boolean;
  unreadCount: number;
  messages: ChatMessageItem[];
}

export type ActivityStatus = "working" | "idle" | "completed";

export interface TrackedActivityJob {
  id: string;
  app: "Claude Code" | "Terminal" | "ChatGPT" | "Claude" | "VS Code";
  title: string;
  detail: string;
  status: ActivityStatus;
  startedAtMs: number;
  elapsedSec: number;
}

export interface DropletAlertItem {
  id: string;
  title: string;
  body: string;
  source: string;
  category:
    | "system"
    | "media"
    | "chat"
    | "activity"
    | "todo"
    | "device"
    | "power";
  timestamp: string;
  unread: boolean;
  conversationId?: string;
  todoId?: string;
  appTarget?: string;
  canReply?: boolean;
  snoozedUntilMs?: number;
}

export interface TodoTaskItem {
  id: string;
  title: string;
  rawInput: string;
  dueAtMs: number | null;
  dueLabel: string;
  completed: boolean;
  notifiedDue?: boolean;
  createdAtMs: number;
}

export interface ContactNicknameEntry {
  nickname: string;
  realName: string;
  platform: MessengerPlatform;
  handleOrPhone?: string;
}

export interface UserMemoryProfile {
  name: string;
  assistantName: string;
  introduced?: boolean;
  hobbies: string[];
  contacts: ContactNicknameEntry[];
  longTermNotes: string[];
  recentConversations: Array<{
    role: "user" | "assistant";
    text: string;
    timestamp: string;
  }>;
  proactiveCountToday?: number;
  proactiveDateKey?: string;
}

export interface PendingChatConfirmation {
  conversationId: string;
  contactName: string;
  platform: MessengerPlatform;
  draftText: string;
}

export interface WindowsNotchSettings {
  startWithWindows: boolean;
  hideInFullscreen: boolean;
  handGesturesEnabled: boolean;
  clapControlsEnabled: boolean;
  healthyBreaksEnabled: boolean;
  breakIntervalMinutes: number;
  breakDurationSeconds: number;
  voiceAssistantEnabled: boolean;
  ttsEnabled: boolean;
  quietVoiceDuringMusic: boolean;
  duckMediaDuringSpeech: boolean;
  standbyPrivacyEnabled: boolean;
  standbyIdleSeconds: number;
  autoUpdatesEnabled: boolean;
  gpuAcceleratedJango: boolean;
  liveCaptionsEnabled: boolean;
  darkMode: boolean;
  wifiEnabled: boolean;
  wifiName: string;
  bluetoothEnabled: boolean;
  volume: number;
  muted: boolean;
  brightness: number;
  batteryPercent: number;
  batteryCharging: boolean;
  lowStorageGb: number;
  companionRoaming: boolean;
  companionLastX?: number;
  companionLastY?: number;
  geminiVoiceName: "Kore" | "Puck" | "Aoede" | "Charon" | "Fenrir" | "Zephyr";
  wakeWordEnabled: boolean;
  proactiveChatsEnabled: boolean;
  talkOnDueTodoEnabled: boolean;
  phoneLinked: boolean;
  phoneName: string;
  phoneBatteryPercent: number;
  phonePairingCode: string;
  watchScreenActive: boolean;
  weatherBackdropEnabled: boolean;
  christmasSceneEnabled: boolean;
  weatherPreviewOverride:
    | "auto"
    | "clear"
    | "sunset"
    | "night"
    | "cloudy"
    | "rain"
    | "snow"
    | "wind"
    | "fog"
    | "thunderstorm";
  preferredWritingTone: "Natural" | "Professional" | "Witty/Casual";
  defaultChromeProfile: string;
  chromeProfileAliases: Record<string, string>;
}

export interface WritingCorrectionCardState {
  originalText: string;
  correctedText: string;
  changesSummary: string;
  corrections: Array<{ original: string; fixed: string; reason: string }>;
  tone: "Natural" | "Professional" | "Witty/Casual";
  loading?: boolean;
  error?: string;
}

export interface BrowserCopilotCardState {
  browser: "chrome" | "edge";
  profileName: string;
  platform: "Instagram" | "WhatsApp" | "Telegram" | "Messenger";
  targetUrl: string;
  contactName: string;
  goal: string;
  loading?: boolean;
  error?: string;
  moodSummary: string;
  vibeTag: string;
  recentTopics: string[];
  responseStyle: string;
  suggestions: Array<{
    style: "Playful/Flirty" | "Warm & Genuine" | "Short & Witty";
    text: string;
  }>;
  draftText: string;
  isEditing: boolean;
  awaitingApproval: boolean;
  conversationId?: string;
}

export interface PowerCountdownState {
  action: "restart" | "shutdown";
  secondsLeft: number;
}
