export type WritingTone = "Natural" | "Professional" | "Witty/Casual";

export type BrowserKind = "chrome" | "edge";

export interface InlineTypoMatch {
  original: string;
  suggestion: string;
  index: number;
  length: number;
}

export interface InlineTypoResult {
  hasTypos: boolean;
  matches: InlineTypoMatch[];
  fixedText: string;
}

export interface SafeBrowserLaunchSpec {
  browser: BrowserKind;
  executable: "chrome.exe" | "msedge.exe";
  profileDirectory: string;
  url: string;
  args: string[];
}

export type CopilotIntentKind =
  | "writing_fix"
  | "browser_chat_copilot"
  | "confirm_send"
  | "cancel_send"
  | "undo_last"
  | "none";

export interface ParsedCopilotIntent {
  kind: CopilotIntentKind;
  browser?: BrowserKind;
  profileName?: string;
  platform?: "Instagram" | "WhatsApp" | "Telegram" | "Messenger";
  targetUrl?: string;
  contactName?: string;
  goal?: string;
  tone?: WritingTone;
  rawTextToFix?: string;
}

export interface CopilotSuggestion {
  style: "Playful/Flirty" | "Warm & Genuine" | "Short & Witty";
  text: string;
}

export interface ChatCopilotAnalysis {
  contactName: string;
  platform: "Instagram" | "WhatsApp" | "Telegram" | "Messenger";
  profileName: string;
  moodSummary: string;
  vibeTag: string;
  recentTopics: string[];
  responseStyle: string;
  suggestions: CopilotSuggestion[];
  recommendedMood: "love" | "happy" | "neutral" | "surprised";
}

export type SendGateState =
  | "idle"
  | "analyzing"
  | "awaiting_approval"
  | "approved_sending"
  | "sent"
  | "cancelled";

export interface SendGateSnapshot {
  state: SendGateState;
  contactName: string;
  platform: string;
  profileName: string;
  draftText: string;
  explicitlyApproved: boolean;
  revision: number;
}

export interface ContextQuickAction {
  id: string;
  label: string;
  shortcut?: string;
  promptOrAction:
    | { kind: "writing_fix" }
    | { kind: "browser_copilot"; contactName?: string; platform?: "Instagram" | "WhatsApp" }
    | { kind: "assistant_prompt"; prompt: string }
    | { kind: "open_tab"; tab: "shelf" | "apps" | "activity" | "chats" };
}

export interface AuditLogEntry {
  id: string;
  timestamp: string;
  category: "writing_fix" | "chat_draft" | "chat_sent" | "browser_launch" | "file_rename" | "app_action";
  summary: string;
  undoable: boolean;
  undone?: boolean;
  undoPayload?: {
    kind: "text_replace" | "shelf_rename";
    previousValue: string;
    nextValue: string;
    targetId?: string;
  };
}

// Fast local typo dictionary for instant live prompt-bar auto-fix and offline dictation cleanup
const COMMON_TYPOS: Record<string, string> = {
  teh: "the",
  hte: "the",
  adn: "and",
  nad: "and",
  taht: "that",
  waht: "what",
  wiht: "with",
  wih: "with",
  recieve: "receive",
  receieve: "receive",
  seperate: "separate",
  definately: "definitely",
  definitly: "definitely",
  occured: "occurred",
  untill: "until",
  tommorow: "tomorrow",
  tomorow: "tomorrow",
  becuase: "because",
  beacuse: "because",
  freind: "friend",
  frend: "friend",
  mesage: "message",
  messge: "message",
  mesages: "messages",
  messges: "messages",
  instgram: "Instagram",
  instagrm: "Instagram",
  whatsap: "WhatsApp",
  watsapp: "WhatsApp",
  chorme: "Chrome",
  crome: "Chrome",
  proflie: "profile",
  porfile: "profile",
  anaylze: "analyze",
  analize: "analyze",
  conversaton: "conversation",
  converstion: "conversation",
  grammer: "grammar",
  speling: "spelling",
  repyl: "reply",
  rply: "reply",
  thier: "their",
  youre: "you're",
  dont: "don't",
  cant: "can't",
  wont: "won't",
  im: "I'm",
  ive: "I've",
  id: "I'd",
  plz: "please",
  pls: "please",
  thx: "thanks",
  availble: "available",
  beleive: "believe",
  calender: "calendar",
  chekc: "check",
  chek: "check",
  helo: "hello",
  hllo: "hello",
  wrk: "work",
  mornign: "morning",
  evning: "evening",
  tonite: "tonight",
  flrit: "flirt",
  natrually: "naturally",
  profesional: "professional",
};

function preserveCase(source: string, replacement: string): string {
  if (!source) return replacement;
  if (source === source.toUpperCase() && source.length > 1) {
    return replacement.toUpperCase();
  }
  if (source[0] === source[0].toUpperCase() && replacement[0] === replacement[0].toLowerCase()) {
    return replacement[0].toUpperCase() + replacement.slice(1);
  }
  return replacement;
}

/**
 * Fast, deterministic inline typo detector for the live Notch prompt bar.
 * Runs synchronously on keystrokes without hitting the network.
 */
export function detectInlineTypos(text: string): InlineTypoResult {
  if (!text || !text.trim()) {
    return { hasTypos: false, matches: [], fixedText: text };
  }

  const matches: InlineTypoMatch[] = [];
  const wordRegex = /\b([A-Za-z]{2,24})\b/g;
  let fixedText = text;
  let offsetDelta = 0;

  let m: RegExpExecArray | null;
  while ((m = wordRegex.exec(text)) !== null) {
    const rawWord = m[1];
    const lower = rawWord.toLowerCase();
    // Skip standalone "id" when lowercase unless clearly followed by a verb like "like"/"love"
    if (lower === "id" && !/\bid\s+(like|love|want|rather|be)\b/i.test(text.slice(m.index, m.index + 16))) {
      continue;
    }
    const replacement = COMMON_TYPOS[lower];
    if (!replacement || replacement === rawWord) continue;

    const cased = preserveCase(rawWord, replacement);
    if (cased === rawWord) continue;

    matches.push({
      original: rawWord,
      suggestion: cased,
      index: m.index,
      length: rawWord.length,
    });

    const adjIndex = m.index + offsetDelta;
    fixedText =
      fixedText.slice(0, adjIndex) + cased + fixedText.slice(adjIndex + rawWord.length);
    offsetDelta += cased.length - rawWord.length;
  }

  return {
    hasTypos: matches.length > 0,
    matches,
    fixedText,
  };
}

/**
 * Cleans raw voice dictation text before injection into any Windows app:
 * fixes spacing, common typos, capitalization, and terminal punctuation.
 */
export function cleanDictationText(raw: string): string {
  const collapsed = raw.replace(/\s+/g, " ").trim();
  if (!collapsed) return "";

  const typoPass = detectInlineTypos(collapsed).fixedText;
  // Normalize standalone lowercase 'i' -> 'I'
  const pronounFixed = typoPass.replace(/(^|\s)i(\s|'|$)/g, "$1I$2");
  // Capitalize first letter and sentence starts
  const capitalized = pronounFixed
    .replace(/^([a-z])/, (_, ch: string) => ch.toUpperCase())
    .replace(/([.!?]\s+)([a-z])/g, (_, punct: string, ch: string) => punct + ch.toUpperCase());

  // Add terminal period/question mark if missing
  if (/[.!?]$/.test(capitalized)) {
    return capitalized;
  }
  const isQuestion = /^(who|what|where|when|why|how|can|could|would|will|are|is|do|did|have|should)\b/i.test(
    capitalized
  );
  return `${capitalized}${isQuestion ? "?" : "."}`;
}

const SAFE_PROFILE_PATTERN = /^[A-Za-z0-9 _.-]{1,48}$/;

/**
 * Strictly sanitizes a browser profile directory name to prevent CLI flag injection,
 * quote escaping, path traversal, or shell metacharacters.
 */
export function sanitizeBrowserProfileName(raw: string): string | null {
  const trimmed = raw.trim().replace(/^["']+|["']+$/g, "").trim();
  if (!trimmed) return null;
  if (trimmed.length > 48) return null;
  if (
    trimmed.startsWith("-") ||
    trimmed.includes("--") ||
    trimmed.includes("..") ||
    trimmed.includes("/") ||
    trimmed.includes("\\") ||
    /[;&|`$<>'"\r\n\t]/.test(trimmed)
  ) {
    return null;
  }
  if (!SAFE_PROFILE_PATTERN.test(trimmed)) {
    return null;
  }
  return trimmed;
}

/**
 * Validates that a target URL uses HTTPS only (blocking javascript:, file:, data:, etc.).
 */
export function validateSafeHttpsUrl(raw: string): string | null {
  try {
    const parsed = new URL(raw.trim());
    if (parsed.protocol !== "https:") return null;
    return parsed.toString();
  } catch {
    return null;
  }
}

/**
 * Builds a strict, non-shell argument list for launching Chrome or Edge with a specific profile.
 */
export function buildSafeBrowserLaunchArgs(
  browser: BrowserKind,
  profileInput: string,
  urlInput: string
): SafeBrowserLaunchSpec {
  const sanitizedProfile = sanitizeBrowserProfileName(profileInput);
  if (!sanitizedProfile) {
    throw new Error(`Unsafe browser profile name rejected: "${profileInput}"`);
  }
  const safeUrl = validateSafeHttpsUrl(urlInput);
  if (!safeUrl) {
    throw new Error(`Only HTTPS URLs are allowed for browser copilot launch: "${urlInput}"`);
  }
  return {
    browser,
    executable: browser === "edge" ? "msedge.exe" : "chrome.exe",
    profileDirectory: sanitizedProfile,
    url: safeUrl,
    args: [`--profile-directory=${sanitizedProfile}`, safeUrl],
  };
}

/**
 * Parses natural-language commands for Writing Fix, Profile-Aware Browser/Chat Copilot,
 * Send Confirmation, and Undo.
 */
export function parseCopilotCommand(
  input: string,
  defaultChromeProfile = "Profile 1"
): ParsedCopilotIntent {
  const clean = input.trim();
  const lower = clean.toLowerCase();
  if (!clean) return { kind: "none" };

  // 1. Explicit send confirmation or cancellation
  if (/^(yes,?\s*send(\s+it)?|confirm\s*&?\s*send|send\s+it(\s+now)?|go\s+ahead\s+and\s+send)$/i.test(clean)) {
    return { kind: "confirm_send" };
  }
  if (/^(cancel(\s+send|\s+draft)?|don'?t\s+send|never\s*mind|abort\s+send)$/i.test(clean)) {
    return { kind: "cancel_send" };
  }

  // 2. Undo last action
  if (/^(undo(\s+last)?|revert(\s+that|\s+last)?|undo\s+text|undo\s+rename)$/i.test(clean)) {
    return { kind: "undo_last" };
  }

  // 3. Writing / Typo / Grammar Fix
  if (
    /\b(fix\s+my\s+text|fix\s+(this|my)\s+(grammar|spelling|typos?|writing)|proofread|polish\s+my\s+text|correct\s+my\s+text)\b/i.test(
      lower
    )
  ) {
    let tone: WritingTone = "Natural";
    if (/\b(professional|formal|business|work)\b/i.test(lower)) tone = "Professional";
    else if (/\b(witty|casual|playful|fun|chill)\b/i.test(lower)) tone = "Witty/Casual";

    const quotedMatch = clean.match(/[:"]\s*([^"]+?)\s*"?$/);
    const rawTextToFix = quotedMatch && quotedMatch[1].length >= 4 ? quotedMatch[1].trim() : undefined;
    return { kind: "writing_fix", tone, rawTextToFix };
  }

  // 4. Profile-Aware Browser & Chat Copilot
  const mentionsBrowserProfile =
    /\b(chrome|edge)\b/i.test(lower) && /\bprofile\b/i.test(lower);
  const mentionsChatCheck =
    /\b(check\s+(my\s+)?messages?|analyze\s+(our\s+)?(conversation|chat|thread)|help\s+me\s+(reply|flirt|respond)|read\s+(my\s+)?(dms?|messages?))\b/i.test(
      lower
    );

  if (mentionsBrowserProfile || mentionsChatCheck) {
    const browser: BrowserKind = /\bedge\b/i.test(lower) ? "edge" : "chrome";

    // Extract profile like "Profile 1", "profile 2", "default profile", "profile Work"
    let profileName = defaultChromeProfile;
    const profileNumMatch = clean.match(/\bprofile\s+(\d{1,2})\b/i);
    const defaultMatch = /\bdefault\s+profile\b/i.test(lower);
    const profileWordMatch = clean.match(/\bprofile\s+([A-Za-z][A-Za-z0-9_-]{0,20})\b/i);

    if (profileNumMatch) {
      profileName = `Profile ${profileNumMatch[1]}`;
    } else if (defaultMatch) {
      profileName = "Default";
    } else if (profileWordMatch && !/^(and|then|open|check|with|to|for)$/i.test(profileWordMatch[1])) {
      profileName = profileWordMatch[1];
    }

    let platform: "Instagram" | "WhatsApp" | "Telegram" | "Messenger" = "Instagram";
    let targetUrl = "https://www.instagram.com/direct/inbox/";
    if (/\bwhatsapp\b/i.test(lower)) {
      platform = "WhatsApp";
      targetUrl = "https://web.whatsapp.com/";
    } else if (/\btelegram\b/i.test(lower)) {
      platform = "Telegram";
      targetUrl = "https://web.telegram.org/";
    } else if (/\bmessenger\b/i.test(lower)) {
      platform = "Messenger";
      targetUrl = "https://www.messenger.com/";
    }

    // Extract contact name after "with <Name>" or "from <Name>"
    let contactName = "Sara K.";
    const contactMatch = clean.match(
      /\b(?:with|from|to)\s+([A-Za-z0-9_.-]+(?:\s+[A-Za-z0-9_.-]+)?)(?=\s*(?:,|and\b|analyze\b|help\b|reply\b|flirt\b|$))/i
    );
    if (contactMatch && contactMatch[1]) {
      const candidate = contactMatch[1].trim();
      if (!/^(my|the|chrome|edge|instagram|whatsapp|messages?)$/i.test(candidate)) {
        contactName = candidate;
      }
    }

    const goal = /\bflirt\b/i.test(lower)
      ? "flirt naturally"
      : /\bprofessional|formal\b/i.test(lower)
      ? "reply professionally"
      : "reply naturally";

    return {
      kind: "browser_chat_copilot",
      browser,
      profileName: sanitizeBrowserProfileName(profileName) ?? "Profile 1",
      platform,
      targetUrl,
      contactName,
      goal,
    };
  }

  return { kind: "none" };
}

/**
 * Mandatory Human-in-the-Loop Confirmation State Machine.
 * Guarantees NO chat reply can ever be sent without explicit user approval.
 */
export class ChatSendGateMachine {
  private state: SendGateState = "idle";
  private contactName = "";
  private platform = "Instagram";
  private profileName = "Profile 1";
  private draftText = "";
  private explicitlyApproved = false;
  private revision = 0;

  public getSnapshot(): SendGateSnapshot {
    return {
      state: this.state,
      contactName: this.contactName,
      platform: this.platform,
      profileName: this.profileName,
      draftText: this.draftText,
      explicitlyApproved: this.explicitlyApproved,
      revision: this.revision,
    };
  }

  public beginAnalysis(contactName: string, platform: string, profileName: string): SendGateSnapshot {
    this.state = "analyzing";
    this.contactName = contactName;
    this.platform = platform;
    this.profileName = profileName;
    this.draftText = "";
    this.explicitlyApproved = false;
    this.revision += 1;
    return this.getSnapshot();
  }

  public stageDraft(draftText: string): SendGateSnapshot {
    const clean = draftText.trim();
    if (!clean) {
      throw new Error("Draft text cannot be empty.");
    }
    this.draftText = clean;
    this.explicitlyApproved = false; // Every new/edited draft resets approval!
    this.state = "awaiting_approval";
    this.revision += 1;
    return this.getSnapshot();
  }

  public editDraft(nextDraftText: string): SendGateSnapshot {
    return this.stageDraft(nextDraftText);
  }

  public approveExplicitly(): SendGateSnapshot {
    if (this.state !== "awaiting_approval" || !this.draftText.trim()) {
      throw new Error("Cannot approve: no staged draft is awaiting approval.");
    }
    this.explicitlyApproved = true;
    this.state = "approved_sending";
    return this.getSnapshot();
  }

  public executeSend(sendFn: (draft: string) => void): SendGateSnapshot {
    if (this.state !== "approved_sending" || !this.explicitlyApproved) {
      throw new Error(
        "Safety gate blocked auto-send: explicit user approval is required before sending."
      );
    }
    sendFn(this.draftText);
    this.state = "sent";
    this.explicitlyApproved = false;
    return this.getSnapshot();
  }

  public cancel(): SendGateSnapshot {
    this.state = "cancelled";
    this.explicitlyApproved = false;
    this.draftText = "";
    return this.getSnapshot();
  }

  public reset(): SendGateSnapshot {
    this.state = "idle";
    this.explicitlyApproved = false;
    this.draftText = "";
    return this.getSnapshot();
  }
}

/**
 * Universal Context-Aware Action Bar — adapts Notch quick-action pills to the active foreground app.
 */
export function getContextActionsForApp(
  appName: string,
  windowTitle = ""
): ContextQuickAction[] {
  const combined = `${appName} ${windowTitle}`.toLowerCase();

  if (combined.includes("visual studio code") || combined.includes("vs code") || combined.includes("code")) {
    return [
      {
        id: "ctx-explain-error",
        label: "Explain Error",
        promptOrAction: {
          kind: "assistant_prompt",
          prompt: `Explain any error or tricky logic in ${windowTitle || "my active VS Code file"} concisely.`,
        },
      },
      {
        id: "ctx-fix-writing",
        label: "Fix Text",
        shortcut: "Ctrl+Shift+G",
        promptOrAction: { kind: "writing_fix" },
      },
      {
        id: "ctx-activity",
        label: "Build Status",
        promptOrAction: { kind: "open_tab", tab: "activity" },
      },
    ];
  }

  if (combined.includes("instagram") || combined.includes("whatsapp") || combined.includes("messenger")) {
    return [
      {
        id: "ctx-chat-coach",
        label: "Analyze & Reply",
        promptOrAction: {
          kind: "browser_copilot",
          platform: combined.includes("whatsapp") ? "WhatsApp" : "Instagram",
        },
      },
      {
        id: "ctx-fix-grammar",
        label: "Fix Grammar",
        shortcut: "Ctrl+Shift+G",
        promptOrAction: { kind: "writing_fix" },
      },
      {
        id: "ctx-open-chats",
        label: "Open Chats",
        promptOrAction: { kind: "open_tab", tab: "chats" },
      },
    ];
  }

  if (combined.includes("chrome") || combined.includes("edge") || combined.includes("browser")) {
    return [
      {
        id: "ctx-summarize-page",
        label: "Summarize Page",
        promptOrAction: {
          kind: "assistant_prompt",
          prompt: `Summarize the active browser page "${windowTitle || "current tab"}" in 2 bullet points.`,
        },
      },
      {
        id: "ctx-ig-copilot",
        label: "Instagram Copilot",
        promptOrAction: { kind: "browser_copilot", platform: "Instagram" },
      },
      {
        id: "ctx-fix-grammar",
        label: "Fix Grammar",
        shortcut: "Ctrl+Shift+G",
        promptOrAction: { kind: "writing_fix" },
      },
    ];
  }

  if (combined.includes("explorer") || combined.includes("documents") || combined.includes("releases")) {
    return [
      {
        id: "ctx-organize-folder",
        label: "Organize Folder",
        promptOrAction: {
          kind: "assistant_prompt",
          prompt: `Suggest a clean folder organization for ${windowTitle || "my current folder"}.`,
        },
      },
      {
        id: "ctx-open-shelf",
        label: "Drop Shelf",
        promptOrAction: { kind: "open_tab", tab: "shelf" },
      },
      {
        id: "ctx-fix-grammar",
        label: "Fix Text",
        shortcut: "Ctrl+Shift+G",
        promptOrAction: { kind: "writing_fix" },
      },
    ];
  }

  if (combined.includes("word") || combined.includes("docs") || combined.includes("notepad")) {
    return [
      {
        id: "ctx-fix-grammar",
        label: "Fix Grammar",
        shortcut: "Ctrl+Shift+G",
        promptOrAction: { kind: "writing_fix" },
      },
      {
        id: "ctx-polish-pro",
        label: "Polish Tone",
        promptOrAction: { kind: "writing_fix" },
      },
      {
        id: "ctx-open-shelf",
        label: "Pin to Shelf",
        promptOrAction: { kind: "open_tab", tab: "shelf" },
      },
    ];
  }

  // Default universal context actions
  return [
    {
      id: "ctx-fix-grammar",
      label: "Fix Text",
      shortcut: "Ctrl+Shift+G",
      promptOrAction: { kind: "writing_fix" },
    },
    {
      id: "ctx-ig-copilot",
      label: "Chat Copilot",
      promptOrAction: { kind: "browser_copilot", platform: "Instagram" },
    },
    {
      id: "ctx-open-apps",
      label: "Switch App",
      promptOrAction: { kind: "open_tab", tab: "apps" },
    },
  ];
}

/**
 * Pure helper for managing an append-only audit trail + LIFO undo stack.
 */
export function appendAuditEntry(
  entries: AuditLogEntry[],
  entry: Omit<AuditLogEntry, "id" | "timestamp">
): AuditLogEntry[] {
  const next: AuditLogEntry = {
    ...entry,
    id: `aud-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
    timestamp: new Date().toISOString(),
  };
  return [next, ...entries].slice(0, 60);
}

export function findLatestUndoableEntry(entries: AuditLogEntry[]): AuditLogEntry | null {
  return entries.find((e) => e.undoable && !e.undone && e.undoPayload) ?? null;
}

export function markAuditEntryUndone(entries: AuditLogEntry[], entryId: string): AuditLogEntry[] {
  return entries.map((e) => (e.id === entryId ? { ...e, undone: true } : e));
}

// ============================================================================
// v3.9.0: Chrome / Edge Local State Profile Resolution & Multi-Step Action Plan
// ============================================================================
export interface BrowserProfileRecord {
  directoryName: string;
  displayName: string;
  userName: string;
  browser: BrowserKind;
}

export interface ProfileResolutionResult {
  found: boolean;
  directoryName: string | null;
  available: BrowserProfileRecord[];
}

export type MultiStepActionKind =
  | "LaunchApp"
  | "LaunchBrowserProfile"
  | "OpenAndAnalyzeChat"
  | "SendApprovedReply"
  | "CancelSend"
  | "WritingFix"
  | "UndoLast";

export interface MultiStepAction {
  kind: MultiStepActionKind;
  appName?: string;
  browser?: BrowserKind;
  profileQuery?: string;
  targetUrl?: string;
  platform?: "Instagram" | "WhatsApp" | "Telegram" | "Messenger";
  contactName?: string;
  goalTone?: string;
  messageText?: string;
  writingTone?: WritingTone;
}

export interface MultiStepActionPlan {
  steps: MultiStepAction[];
  hasActionSteps: boolean;
}

/**
 * Parses Chrome/Edge Local State JSON (`profile.info_cache`) into sanitized profile entries.
 */
export function parseChromeLocalStateProfiles(
  localStateJson: string,
  browser: BrowserKind = "chrome"
): BrowserProfileRecord[] {
  if (!localStateJson || !localStateJson.trim()) return [];
  try {
    const parsed = JSON.parse(localStateJson) as {
      profile?: { info_cache?: Record<string, Record<string, unknown>> };
    };
    const cache = parsed?.profile?.info_cache;
    if (!cache || typeof cache !== "object") return [];

    const profiles: BrowserProfileRecord[] = [];
    for (const [dirKey, entry] of Object.entries(cache)) {
      const safeDir = sanitizeBrowserProfileName(dirKey);
      if (!safeDir || !entry || typeof entry !== "object") continue;

      const displayName =
        (typeof entry.name === "string" && entry.name.trim()) ||
        (typeof entry.shortcut_name === "string" && entry.shortcut_name.trim()) ||
        (typeof entry.gaia_name === "string" && entry.gaia_name.trim()) ||
        safeDir;
      const userName = typeof entry.user_name === "string" ? entry.user_name.trim() : "";

      profiles.push({
        directoryName: safeDir,
        displayName,
        userName,
        browser,
      });
    }
    return profiles;
  } catch {
    return [];
  }
}

/**
 * Resolves either a folder name ("Profile 1", "Default") or a friendly display name ("Work", "Personal")
 * against parsed Local State profiles to the exact `--profile-directory` value.
 */
export function resolveChromeProfileFromLocalState(
  profileQuery: string,
  localStateJson: string,
  browser: BrowserKind = "chrome"
): ProfileResolutionResult {
  const available = parseChromeLocalStateProfiles(localStateJson, browser);
  let query = (profileQuery ?? "").trim();
  if (!query) {
    return {
      found: true,
      directoryName: available[0]?.directoryName ?? "Default",
      available,
    };
  }
  if (/^\d{1,2}$/.test(query)) {
    query = `Profile ${query}`;
  }
  const qLower = query.toLowerCase();

  if (available.length > 0) {
    const byDir = available.find((p) => p.directoryName.toLowerCase() === qLower);
    if (byDir) return { found: true, directoryName: byDir.directoryName, available };

    const byName = available.find(
      (p) =>
        p.displayName.toLowerCase() === qLower ||
        (p.userName && p.userName.toLowerCase() === qLower)
    );
    if (byName) return { found: true, directoryName: byName.directoryName, available };

    const byPartial = available.find(
      (p) =>
        p.displayName.toLowerCase().includes(qLower) ||
        (p.userName && p.userName.toLowerCase().startsWith(`${qLower}@`))
    );
    if (byPartial) return { found: true, directoryName: byPartial.directoryName, available };

    return { found: false, directoryName: null, available };
  }

  const safeDir = sanitizeBrowserProfileName(query);
  if (safeDir && (/^default$/i.test(safeDir) || /^profile\s+\d{1,2}$/i.test(safeDir))) {
    return { found: true, directoryName: safeDir, available };
  }
  return { found: false, directoryName: null, available };
}

const NOTCH_TAB_NAMES = new Set([
  "media",
  "apps",
  "shelf",
  "control",
  "controls",
  "chats",
  "chat",
  "search",
  "activity",
  "alerts",
  "notifications",
  "todo",
  "to-do",
  "tasks",
]);

function resolveSocialPlatformUrl(platform: "Instagram" | "WhatsApp" | "Telegram" | "Messenger"): string {
  switch (platform) {
    case "WhatsApp":
      return "https://web.whatsapp.com/";
    case "Telegram":
      return "https://web.telegram.org/";
    case "Messenger":
      return "https://www.messenger.com/";
    default:
      return "https://www.instagram.com/direct/inbox/";
  }
}

/**
 * Multi-step natural-language CommandParser (mirrors WindowsNotch/Services/CommandParser.cs).
 */
export function parseMultiStepActionPlan(
  rawInput: string,
  defaultChromeProfile = "Profile 1"
): MultiStepActionPlan {
  const steps: MultiStepAction[] = [];
  const clean = (rawInput ?? "").trim();
  if (!clean) return { steps, hasActionSteps: false };
  const lower = clean.toLowerCase();

  if (/^(yes,?\s*send(\s+it)?|confirm\s*&?\s*send|send\s+it(\s+now)?|go\s+ahead\s+and\s+send)$/i.test(clean)) {
    steps.push({ kind: "SendApprovedReply" });
    return { steps, hasActionSteps: true };
  }
  if (/^(cancel(\s+send|\s+draft)?|don'?t\s+send|never\s*mind|abort\s+send)$/i.test(clean)) {
    steps.push({ kind: "CancelSend" });
    return { steps, hasActionSteps: true };
  }
  if (/^(undo(\s+last)?|revert(\s+that|\s+last)?|undo\s+text|undo\s+rename)$/i.test(clean)) {
    steps.push({ kind: "UndoLast" });
    return { steps, hasActionSteps: true };
  }

  const singleIntent = parseCopilotCommand(clean, defaultChromeProfile);
  if (singleIntent.kind === "writing_fix") {
    steps.push({
      kind: "WritingFix",
      writingTone: singleIntent.tone ?? "Natural",
      messageText: singleIntent.rawTextToFix,
    });
    return { steps, hasActionSteps: true };
  }

  const mentionsChrome = /\b(google\s+)?chrome\b/i.test(lower);
  const mentionsEdge = /\b(microsoft\s+)?edge\b/i.test(lower);
  const mentionsProfile = lower.includes("profile");

  let detectedPlatform: "Instagram" | "WhatsApp" | "Telegram" | "Messenger" | undefined;
  if (/\b(instagram|ig)\b/i.test(lower)) detectedPlatform = "Instagram";
  else if (lower.includes("whatsapp")) detectedPlatform = "WhatsApp";
  else if (lower.includes("telegram")) detectedPlatform = "Telegram";
  else if (lower.includes("messenger")) detectedPlatform = "Messenger";

  const withMatch = clean.match(
    /\b(?:with|from)\s+([A-Za-z0-9_.-]+(?:\s+[A-Za-z0-9_.-]+)?)(?=\s*(?:,|then\b|and\b|analyze\b|help\b|reply\b|flirt\b|on\b|$))/i
  );
  const checkMatch = clean.match(
    /\bcheck\s+(?:my\s+)?(?:messages?\s+(?:with|from)\s+|dms?\s+(?:with|from)\s+)?([A-Za-z0-9_.-]+)(?=\s*(?:,|then\b|and\b|analyze\b|help\b|reply\b|flirt\b|$))/i
  );
  const stopWords = /^(my|the|chrome|edge|instagram|ig|whatsapp|telegram|messenger|messages?|dms?|chat|conversation|profile)$/i;
  let contactName: string | undefined;
  if (withMatch?.[1] && !stopWords.test(withMatch[1].trim())) contactName = withMatch[1].trim();
  else if (checkMatch?.[1] && !stopWords.test(checkMatch[1].trim())) contactName = checkMatch[1].trim();

  const mentionsChatIntent =
    /\b(check\s+(my\s+)?(messages?|dms?|chat)?|messages?\s+(with|from)|analyze\s+(our\s+)?(conversation|chat|thread)|help\s+me\s+(reply|flirt|respond)|read\s+(my\s+)?(dms?|messages?)|dm\s+with)\b/i.test(
      lower
    );
  const hasDmWorkflow = mentionsChatIntent || (Boolean(detectedPlatform) && Boolean(contactName));

  // Extract profile query (Profile 1, Default, Work, Personal)
  let profileQuery: string | undefined;
  const numMatch = clean.match(/\bprofile\s+(\d{1,2})\b/i);
  const quotedMatch = clean.match(/\bprofile\s+["']([^"']{1,40})["']/i);
  const afterWord = clean.match(
    /\bprofile\s+([A-Za-z][A-Za-z0-9 _.-]{0,28}?)(?=\s*(?:,|then\b|and\b|open\b|to\b|check\b|with\b|$))/i
  );
  if (numMatch) profileQuery = `Profile ${numMatch[1]}`;
  else if (/\bdefault\s+profile\b|\bprofile\s+default\b/i.test(lower)) profileQuery = "Default";
  else if (quotedMatch) profileQuery = quotedMatch[1].trim();
  else if (afterWord && !/^(and|then|open|check|with|to|for|in)$/i.test(afterWord[1].trim())) {
    profileQuery = afterWord[1].trim();
  }

  const goalTone = lower.includes("flirt")
    ? "flirt naturally"
    : lower.includes("professional") || lower.includes("formal")
    ? "reply professionally"
    : "reply naturally";

  if ((mentionsChrome || mentionsEdge) && (mentionsProfile || Boolean(detectedPlatform) || hasDmWorkflow)) {
    const browser: BrowserKind = mentionsEdge && !mentionsChrome ? "edge" : "chrome";
    const platform = detectedPlatform ?? (hasDmWorkflow ? "Instagram" : undefined);
    steps.push({
      kind: "LaunchBrowserProfile",
      browser,
      profileQuery: profileQuery ?? defaultChromeProfile,
      targetUrl: platform ? resolveSocialPlatformUrl(platform) : undefined,
      platform,
    });
    if (hasDmWorkflow) {
      steps.push({
        kind: "OpenAndAnalyzeChat",
        platform: platform ?? "Instagram",
        contactName: contactName ?? "Contact",
        goalTone,
      });
    }
    return { steps, hasActionSteps: true };
  }

  if (hasDmWorkflow) {
    const platform = detectedPlatform ?? "Instagram";
    steps.push({
      kind: "LaunchBrowserProfile",
      browser: "chrome",
      profileQuery: profileQuery ?? defaultChromeProfile,
      targetUrl: resolveSocialPlatformUrl(platform),
      platform,
    });
    steps.push({
      kind: "OpenAndAnalyzeChat",
      platform,
      contactName: contactName ?? "Contact",
      goalTone,
    });
    return { steps, hasActionSteps: true };
  }

  const launchMatch = clean.match(/^(?:open|launch|start|run|switch\s+to|focus)\s+(.+)$/i);
  if (launchMatch?.[1]) {
    const rawTarget = launchMatch[1].trim().replace(/[.!?]+$/, "");
    if (rawTarget && !NOTCH_TAB_NAMES.has(rawTarget.toLowerCase())) {
      const segs = rawTarget.split(/\s+(?:and\s+then|then|and)\s+(?:open|launch|start)\s+/i);
      for (const seg of segs) {
        const app = seg.trim();
        if (!app || NOTCH_TAB_NAMES.has(app.toLowerCase())) continue;
        steps.push({ kind: "LaunchApp", appName: app });
      }
    }
  }

  return { steps, hasActionSteps: steps.length > 0 };
}

