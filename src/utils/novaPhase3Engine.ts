import {
  computeCanonicalPayloadHash,
  redactAuditText,
  type AutonomyTaskRecord,
} from "./novaAutonomyEngine";

export const NOVA_APP_VERSION = "5.0.1";

// ============================================================================
// 1. PRIVACY-CONTROLLED SCREEN & CONTEXT OPERATING MODES
// ============================================================================

export type PrivacyOperatingMode = "PRIVATE" | "CONTEXT" | "ASSISTANT";

export interface IntegrationPermissionScopes {
  screenCapture: boolean;
  notificationPreviews: boolean;
  authorizedMessages: boolean;
  documentUnderstanding: boolean;
  memoryRetrieval: boolean;
  proactiveSuggestions: boolean;
  phoneLinkLan: boolean;
}

export interface PrivacyControlState {
  mode: PrivacyOperatingMode;
  captureActive: boolean;
  selectedWindowTitle: string | null;
  selectedScreenLabel: string | null;
  captureStartedAtIso: string | null;
  storeScreenshotsPermanently: false; // Hard invariant: never permanently store screenshots by default
  temporaryContextTtlMinutes: number;
  scopes: IntegrationPermissionScopes;
}

export const DEFAULT_PRIVACY_STATE: PrivacyControlState = {
  mode: "PRIVATE",
  captureActive: false,
  selectedWindowTitle: null,
  selectedScreenLabel: null,
  captureStartedAtIso: null,
  storeScreenshotsPermanently: false,
  temporaryContextTtlMinutes: 30,
  scopes: {
    screenCapture: false,
    notificationPreviews: false,
    authorizedMessages: false,
    documentUnderstanding: true,
    memoryRetrieval: true,
    proactiveSuggestions: true,
    phoneLinkLan: false,
  },
};

export class PrivacyModeController {
  private state: PrivacyControlState;

  constructor(initial?: Partial<PrivacyControlState>) {
    this.state = {
      ...DEFAULT_PRIVACY_STATE,
      ...initial,
      storeScreenshotsPermanently: false,
      scopes: {
        ...DEFAULT_PRIVACY_STATE.scopes,
        ...(initial?.scopes ?? {}),
      },
    };
    if (this.state.mode === "PRIVATE") {
      this.enforcePrivateInvariants();
    }
  }

  getState(): PrivacyControlState {
    return {
      ...this.state,
      scopes: { ...this.state.scopes },
    };
  }

  setMode(mode: PrivacyOperatingMode): PrivacyControlState {
    this.state.mode = mode;
    if (mode === "PRIVATE") {
      this.enforcePrivateInvariants();
    } else if (mode === "CONTEXT") {
      // Context mode never activates screen capture silently — user must select a window/screen explicitly
      this.state.scopes.notificationPreviews = false;
    }
    return this.getState();
  }

  setScope(scope: keyof IntegrationPermissionScopes, enabled: boolean): PrivacyControlState {
    if (this.state.mode === "PRIVATE" && (scope === "screenCapture" || scope === "notificationPreviews")) {
      // Private mode strictly forbids background screen capture and notification reading
      this.state.scopes[scope] = false;
      this.state.captureActive = false;
      return this.getState();
    }
    if (this.state.mode === "CONTEXT" && scope === "notificationPreviews") {
      this.state.scopes.notificationPreviews = false;
      return this.getState();
    }
    this.state.scopes[scope] = enabled;
    if (scope === "screenCapture" && !enabled) {
      this.stopCapture();
    }
    return this.getState();
  }

  authorizeWindowCapture(windowTitle: string, screenLabel = "Primary Display"): {
    allowed: boolean;
    reason: string;
    state: PrivacyControlState;
  } {
    const cleanWindow = windowTitle.trim();
    if (!cleanWindow) {
      return {
        allowed: false,
        reason: "Select a specific window or screen before starting capture.",
        state: this.getState(),
      };
    }
    if (this.state.mode === "PRIVATE") {
      return {
        allowed: false,
        reason: "Screen understanding is blocked in Private Mode. Switch to Context or Assistant Mode first.",
        state: this.getState(),
      };
    }
    if (!this.state.scopes.screenCapture) {
      return {
        allowed: false,
        reason: "Screen Capture permission is currently disabled. Enable it explicitly first.",
        state: this.getState(),
      };
    }

    this.state.captureActive = true;
    this.state.selectedWindowTitle = cleanWindow;
    this.state.selectedScreenLabel = screenLabel;
    this.state.captureStartedAtIso = new Date().toISOString();
    return {
      allowed: true,
      reason: `Authorized live observation of "${cleanWindow}" (${screenLabel}). No screenshots are saved to disk.`,
      state: this.getState(),
    };
  }

  stopCapture(): PrivacyControlState {
    this.state.captureActive = false;
    this.state.selectedWindowTitle = null;
    this.state.selectedScreenLabel = null;
    this.state.captureStartedAtIso = null;
    return this.getState();
  }

  canReadScreen(): boolean {
    return (
      this.state.mode !== "PRIVATE" &&
      this.state.scopes.screenCapture &&
      this.state.captureActive &&
      Boolean(this.state.selectedWindowTitle)
    );
  }

  canReadNotifications(): boolean {
    return this.state.mode === "ASSISTANT" && this.state.scopes.notificationPreviews;
  }

  canUseAuthorizedMessages(): boolean {
    return this.state.scopes.authorizedMessages;
  }

  canUseMemory(): boolean {
    return this.state.scopes.memoryRetrieval;
  }

  private enforcePrivateInvariants(): void {
    this.state.captureActive = false;
    this.state.selectedWindowTitle = null;
    this.state.selectedScreenLabel = null;
    this.state.captureStartedAtIso = null;
    this.state.scopes.screenCapture = false;
    this.state.scopes.notificationPreviews = false;
  }
}

// ============================================================================
// 2. CONTEXT INTELLIGENCE ENGINE
// ============================================================================

export interface AuthorizedNotificationPreview {
  id: string;
  app: string;
  sender: string;
  preview: string;
  receivedAtIso: string;
}

export interface UserProvidedDocument {
  id: string;
  name: string;
  kind: "text" | "screenshot" | "chart" | "receipt" | "code";
  contentSummary: string;
  rawTextExcerpt?: string;
  providedAtIso: string;
}

export interface ContextInputs {
  activeApp?: string;
  activeWindowTitle?: string;
  selectedScreenSummary?: string;
  notifications?: AuthorizedNotificationPreview[];
  userDocuments?: UserProvidedDocument[];
  connectedServices?: string[];
  activeTask?: AutonomyTaskRecord | null;
  conversationSummary?: string;
}

export interface ContextSnapshot {
  mode: PrivacyOperatingMode;
  generatedAtIso: string;
  activeApp: string | null;
  activeWindowTitle: string | null;
  authorizedScreenExcerpt: string | null;
  authorizedNotifications: AuthorizedNotificationPreview[];
  userDocuments: UserProvidedDocument[];
  connectedServices: string[];
  activeTaskSummary: string | null;
  memoryHints: string[];
  blockedSources: string[];
  promptContextBlock: string;
}

export class ContextIntelligenceEngine {
  constructor(
    private readonly privacy: PrivacyModeController,
    private readonly memory: StructuredMemoryManager
  ) {}

  buildContext(inputs: ContextInputs, queryForMemory = ""): ContextSnapshot {
    const pState = this.privacy.getState();
    const blockedSources: string[] = [];

    const allowWindowMeta = pState.mode !== "PRIVATE";
    const activeApp = allowWindowMeta && inputs.activeApp ? redactAuditText(inputs.activeApp) : null;
    const activeWindowTitle =
      allowWindowMeta && inputs.activeWindowTitle ? redactAuditText(inputs.activeWindowTitle) : null;

    if (!allowWindowMeta && (inputs.activeApp || inputs.activeWindowTitle)) {
      blockedSources.push("active_window_metadata (Private Mode)");
    }

    let authorizedScreenExcerpt: string | null = null;
    if (inputs.selectedScreenSummary) {
      if (this.privacy.canReadScreen()) {
        authorizedScreenExcerpt = redactAuditText(inputs.selectedScreenSummary).slice(0, 600);
      } else {
        blockedSources.push("screen_capture (unauthorized or inactive)");
      }
    }

    let authorizedNotifications: AuthorizedNotificationPreview[] = [];
    if (inputs.notifications && inputs.notifications.length > 0) {
      if (this.privacy.canReadNotifications()) {
        authorizedNotifications = inputs.notifications.slice(0, 8).map((n) => ({
          ...n,
          sender: redactAuditText(n.sender),
          preview: redactAuditText(n.preview).slice(0, 200),
        }));
      } else {
        blockedSources.push("notifications (requires Assistant Mode + permission)");
      }
    }

    const userDocuments = pState.scopes.documentUnderstanding
      ? (inputs.userDocuments ?? []).slice(0, 5).map((d) => ({
          ...d,
          contentSummary: redactAuditText(d.contentSummary).slice(0, 500),
          rawTextExcerpt: d.rawTextExcerpt ? redactAuditText(d.rawTextExcerpt).slice(0, 1200) : undefined,
        }))
      : [];

    const memoryHints = this.privacy.canUseMemory()
      ? this.memory
          .retrieveRelevant(queryForMemory || activeApp || activeWindowTitle || "", 5)
          .map((m) => `[${m.category}] ${m.title}: ${m.content}`)
      : [];

    const activeTaskSummary = inputs.activeTask
      ? `${inputs.activeTask.goal} (${inputs.activeTask.status}, step ${inputs.activeTask.currentStepIndex + 1}/${inputs.activeTask.steps.length})`
      : null;

    const lines: string[] = [`Privacy Mode: ${pState.mode}`];
    if (activeApp) lines.push(`Active App: ${activeApp}${activeWindowTitle ? ` — ${activeWindowTitle}` : ""}`);
    if (authorizedScreenExcerpt) lines.push(`Selected Window Context: ${authorizedScreenExcerpt}`);
    if (userDocuments.length > 0) {
      lines.push(`User-Shared Documents (${userDocuments.length}): ${userDocuments.map((d) => d.name).join(", ")}`);
    }
    if (authorizedNotifications.length > 0) {
      lines.push(
        `Authorized Notifications (${authorizedNotifications.length}): ${authorizedNotifications
          .map((n) => `${n.app}/${n.sender}`)
          .join(", ")}`
      );
    }
    if (activeTaskSummary) lines.push(`Active Task: ${activeTaskSummary}`);
    if (memoryHints.length > 0) lines.push(`Approved Memory:\n- ${memoryHints.join("\n- ")}`);

    return {
      mode: pState.mode,
      generatedAtIso: new Date().toISOString(),
      activeApp,
      activeWindowTitle,
      authorizedScreenExcerpt,
      authorizedNotifications,
      userDocuments,
      connectedServices: (inputs.connectedServices ?? []).slice(0, 12),
      activeTaskSummary,
      memoryHints,
      blockedSources,
      promptContextBlock: lines.join("\n"),
    };
  }

  /**
   * Honest boundary check: if a user asks to read a private DM or inaccessible app
   * that is not connected or shared, NOVA never fabricates messages.
   */
  checkSourceAccessibility(sourceName: string, connectedSources: string[]): {
    accessible: boolean;
    message: string;
    alternatives: string[];
  } {
    const normalized = sourceName.trim().toLowerCase();
    const isConnected = connectedSources.some((c) => c.toLowerCase() === normalized);

    if (isConnected && this.privacy.canUseAuthorizedMessages()) {
      return {
        accessible: true,
        message: `Connected authorized source '${sourceName}' is available.`,
        alternatives: [],
      };
    }

    return {
      accessible: false,
      message: `NOVA cannot directly access private '${sourceName}' conversations without an authorized integration or your explicit input.`,
      alternatives: [
        "Paste or share the relevant message text directly",
        "Upload a user-selected screenshot for one-time analysis",
        "Enable Context Mode and select the specific window explicitly",
        "Enable authorized notification previews in Assistant Mode",
      ],
    };
  }
}

// ============================================================================
// 3. AUTHORIZED MESSAGE & DM INTELLIGENCE (PROVIDER-INDEPENDENT)
// ============================================================================

export type MessageSourceType =
  | "official_api"
  | "authorized_connector"
  | "user_selected_window"
  | "user_pasted_text"
  | "notification_preview";

export interface PlatformCapabilityEntry {
  platform: string;
  integrationStatus: "implemented" | "user_controlled_only" | "planned";
  supportedSources: MessageSourceType[];
  limitationNote: string;
}

export const MESSAGE_PLATFORM_CAPABILITIES: PlatformCapabilityEntry[] = [
  {
    platform: "User-Provided Text & Screenshots",
    integrationStatus: "implemented",
    supportedSources: ["user_pasted_text", "user_selected_window"],
    limitationNote: "Works across any app when you explicitly share text or select a window.",
  },
  {
    platform: "Windows Notification Previews",
    integrationStatus: "implemented",
    supportedSources: ["notification_preview"],
    limitationNote: "Requires Assistant Mode and explicit Notification Preview permission; reads preview snippets only.",
  },
  {
    platform: "Instagram Graph API (Business/Creator)",
    integrationStatus: "implemented",
    supportedSources: ["official_api"],
    limitationNote: "Supports authorized Business/Creator Graph tokens only. Personal private DMs are not accessible via API without user-controlled window/text sharing.",
  },
  {
    platform: "WhatsApp / Telegram / Discord Personal DMs",
    integrationStatus: "user_controlled_only",
    supportedSources: ["user_pasted_text", "user_selected_window", "notification_preview"],
    limitationNote: "No unauthorized scraping or background inbox access. Share text, select a window in Context Mode, or use official bot/business APIs.",
  },
  {
    platform: "Slack / Microsoft Teams Official OAuth",
    integrationStatus: "planned",
    supportedSources: ["official_api"],
    limitationNote: "Provider-independent adapter interface is ready; OAuth app registration is planned for a future release.",
  },
];

export interface AuthorizedMessageRecord {
  id: string;
  platform: string;
  sender: string;
  recipient: string;
  body: string;
  sourceType: MessageSourceType;
  receivedAtIso: string;
}

export interface MessageAnalysisResult {
  topic: string;
  tone: "warm" | "professional" | "urgent" | "casual" | "neutral";
  summary: string;
  suggestedReplies: Array<{ style: string; text: string }>;
  notes: string[];
}

export interface MessageSendDraft {
  draftId: string;
  platform: string;
  recipient: string;
  body: string;
  payloadHash: string;
  approvedHash: string | null;
  status: "draft" | "awaiting_approval" | "approved" | "sent" | "cancelled";
  createdAtIso: string;
  sentAtIso?: string;
}

export class AuthorizedMessageEngine {
  private authorizedHistory: AuthorizedMessageRecord[] = [];
  private activeDraft: MessageSendDraft | null = null;
  private readonly maxHistory = 100;

  ingestAuthorizedMessage(msg: Omit<AuthorizedMessageRecord, "id">): AuthorizedMessageRecord {
    const clean: AuthorizedMessageRecord = {
      ...msg,
      id: `msg_${Math.random().toString(36).slice(2, 10)}`,
      sender: redactAuditText(msg.sender).slice(0, 80),
      recipient: redactAuditText(msg.recipient).slice(0, 80),
      body: redactAuditText(msg.body).slice(0, 1200),
    };
    this.authorizedHistory = [clean, ...this.authorizedHistory].slice(0, this.maxHistory);
    return clean;
  }

  searchAuthorizedHistory(query: string): AuthorizedMessageRecord[] {
    const q = query.trim().toLowerCase();
    if (!q) return [...this.authorizedHistory];
    return this.authorizedHistory.filter(
      (m) =>
        m.sender.toLowerCase().includes(q) ||
        m.platform.toLowerCase().includes(q) ||
        m.body.toLowerCase().includes(q)
    );
  }

  clearAuthorizedHistory(): void {
    this.authorizedHistory = [];
  }

  analyzeMessageText(text: string, sender = "Contact"): MessageAnalysisResult {
    const clean = text.trim();
    const lower = clean.toLowerCase();

    const tone: MessageAnalysisResult["tone"] = /\b(asap|urgent|immediately|deadline|critical|broken)\b/.test(lower)
      ? "urgent"
      : /\b(please|regarding|schedule|meeting|proposal|attached|sincerely|invoice)\b/.test(lower)
      ? "professional"
      : /\b(thanks|love|awesome|miss|coffee|dinner|glad|happy)\b/.test(lower)
      ? "warm"
      : /\b(hey|yo|lol|haha|sup|bro)\b/.test(lower)
      ? "casual"
      : "neutral";

    const topic = /\b(meeting|call|schedule|tomorrow|time|calendar)\b/.test(lower)
      ? "Scheduling & Coordination"
      : /\b(bug|error|deploy|code|pr|build|release)\b/.test(lower)
      ? "Engineering & Delivery"
      : /\b(invoice|budget|quote|price|payment)\b/.test(lower)
      ? "Billing & Operations"
      : /\b(coffee|dinner|hangout|weekend|catch up)\b/.test(lower)
      ? "Personal Plans"
      : "General Conversation";

    const excerpt = clean.length > 140 ? `${clean.slice(0, 137)}...` : clean;
    const summary = `${sender} wrote about ${topic.toLowerCase()} (${tone} tone): "${excerpt}"`;

    const suggestedReplies = [
      {
        style: "Concise",
        text: `Thanks for reaching out, ${sender}. I saw your note about ${topic.toLowerCase()} and will follow up shortly.`,
      },
      {
        style: "Professional",
        text: `Hi ${sender}, thank you for the update regarding ${topic.toLowerCase()}. Let me review the details and confirm next steps with you.`,
      },
      {
        style: "Warm",
        text: `Hey ${sender}! Thanks for messaging — sounds good on my end. Let me know what time works best for you.`,
      },
    ];

    return {
      topic,
      tone,
      summary,
      suggestedReplies,
      notes: [
        `Topic: ${topic}`,
        `Detected tone: ${tone}`,
        `Action: Review and edit a draft before approving send.`,
      ],
    };
  }

  rewriteProfessionally(text: string): string {
    const clean = text.trim();
    if (!clean) return "";
    const normalized = clean
      .replace(/\b(u|ur)\b/gi, (m) => (m.toLowerCase() === "u" ? "you" : "your"))
      .replace(/\b(thx|ty)\b/gi, "thank you")
      .replace(/\b(pls|plz)\b/gi, "please")
      .replace(/\b(cant)\b/gi, "cannot")
      .replace(/\b(wont)\b/gi, "will not")
      .replace(/\s+/g, " ");
    const capitalized = normalized.charAt(0).toUpperCase() + normalized.slice(1);
    return /[.!?]$/.test(capitalized) ? capitalized : `${capitalized}.`;
  }

  createDraft(platform: string, recipient: string, body: string): MessageSendDraft {
    const cleanPlatform = platform.trim() || "Authorized Channel";
    const cleanRecipient = recipient.trim();
    const cleanBody = body.trim();
    if (!cleanRecipient || !cleanBody) {
      throw new Error("Both recipient and message body are required to create a draft.");
    }
    const payloadHash = computeCanonicalPayloadHash("send_authorized_message", cleanRecipient, {
      platform: cleanPlatform,
      recipient: cleanRecipient,
      body: cleanBody,
    });
    this.activeDraft = {
      draftId: `draft_${Math.random().toString(36).slice(2, 10)}`,
      platform: cleanPlatform,
      recipient: cleanRecipient,
      body: cleanBody,
      payloadHash,
      approvedHash: null,
      status: "awaiting_approval",
      createdAtIso: new Date().toISOString(),
    };
    return { ...this.activeDraft };
  }

  /**
   * Editing recipient OR message body ALWAYS recomputes payloadHash and invalidates prior approval.
   */
  updateDraft(patch: { recipient?: string; body?: string; platform?: string }): MessageSendDraft {
    if (!this.activeDraft) {
      throw new Error("No active message draft to update.");
    }
    const platform = (patch.platform ?? this.activeDraft.platform).trim();
    const recipient = (patch.recipient ?? this.activeDraft.recipient).trim();
    const body = (patch.body ?? this.activeDraft.body).trim();
    const payloadHash = computeCanonicalPayloadHash("send_authorized_message", recipient, {
      platform,
      recipient,
      body,
    });

    this.activeDraft = {
      ...this.activeDraft,
      platform,
      recipient,
      body,
      payloadHash,
      approvedHash: null, // Mandatory invalidation on any edit
      status: "awaiting_approval",
    };
    return { ...this.activeDraft };
  }

  approveDraft(expectedHash: string): MessageSendDraft {
    if (!this.activeDraft || this.activeDraft.status === "cancelled" || this.activeDraft.status === "sent") {
      throw new Error("No pending message draft available for approval.");
    }
    const freshHash = computeCanonicalPayloadHash("send_authorized_message", this.activeDraft.recipient, {
      platform: this.activeDraft.platform,
      recipient: this.activeDraft.recipient,
      body: this.activeDraft.body,
    });
    if (expectedHash !== freshHash || expectedHash !== this.activeDraft.payloadHash) {
      throw new Error("Draft approval rejected because recipient or message text changed.");
    }
    this.activeDraft.approvedHash = freshHash;
    this.activeDraft.status = "approved";
    return { ...this.activeDraft };
  }

  executeApprovedSend(
    deliver: (draft: MessageSendDraft) => void
  ): { ok: boolean; draft: MessageSendDraft } {
    if (!this.activeDraft) {
      throw new Error("No active draft.");
    }
    const freshHash = computeCanonicalPayloadHash("send_authorized_message", this.activeDraft.recipient, {
      platform: this.activeDraft.platform,
      recipient: this.activeDraft.recipient,
      body: this.activeDraft.body,
    });
    if (
      this.activeDraft.status !== "approved" ||
      !this.activeDraft.approvedHash ||
      this.activeDraft.approvedHash !== freshHash
    ) {
      throw new Error("Blocked send: explicit approval matching the exact recipient and message body is required.");
    }

    deliver({ ...this.activeDraft });
    this.activeDraft.status = "sent";
    this.activeDraft.approvedHash = null; // Single-use approval
    this.activeDraft.sentAtIso = new Date().toISOString();
    return { ok: true, draft: { ...this.activeDraft } };
  }

  cancelDraft(): MessageSendDraft | null {
    if (!this.activeDraft) return null;
    this.activeDraft.status = "cancelled";
    this.activeDraft.approvedHash = null;
    return { ...this.activeDraft };
  }

  getActiveDraft(): MessageSendDraft | null {
    return this.activeDraft ? { ...this.activeDraft } : null;
  }
}

// ============================================================================
// 4. INTELLIGENT STRUCTURED MEMORY SYSTEM (6 ORGANIZED CATEGORIES)
// ============================================================================

export type StructuredMemoryCategory =
  | "preferences"
  | "workflows"
  | "projects"
  | "completed_tasks"
  | "reference"
  | "temp_context";

export const MEMORY_CATEGORY_LABELS: Record<StructuredMemoryCategory, string> = {
  preferences: "User-Approved Preferences",
  workflows: "Frequent Workflows",
  projects: "Projects & Ongoing Work",
  completed_tasks: "Completed Tasks",
  reference: "Approved Reference Info",
  temp_context: "Temporary Context",
};

export type MemorySourceOrigin =
  | "user_explicit"
  | "autonomy_completed_task"
  | "screen_capture"
  | "private_dm"
  | "conversation_temp";

export interface StructuredMemoryEntry {
  id: string;
  category: StructuredMemoryCategory;
  title: string;
  content: string;
  source: MemorySourceOrigin;
  approvedByUser: boolean;
  createdAtIso: string;
  updatedAtIso: string;
  expiresAtIso: string | null;
}

export class StructuredMemoryManager {
  private entries: StructuredMemoryEntry[] = [];
  private readonly maxEntries: number;
  private retentionDays: number;
  private readonly storageKey?: string;

  constructor(options?: { maxEntries?: number; retentionDays?: number; storageKey?: string; initial?: StructuredMemoryEntry[] }) {
    this.maxEntries = options?.maxEntries ?? 120;
    this.retentionDays = options?.retentionDays ?? 90;
    this.storageKey = options?.storageKey;
    if (options?.initial) {
      this.entries = options.initial.slice(0, this.maxEntries);
    } else if (this.storageKey && typeof window !== "undefined" && window.localStorage) {
      try {
        const raw = window.localStorage.getItem(this.storageKey);
        if (raw) {
          const parsed = JSON.parse(raw);
          if (Array.isArray(parsed)) this.entries = parsed.slice(0, this.maxEntries);
        }
      } catch {
        // Ignore storage read errors
      }
    }
  }

  setRetentionDays(days: number): void {
    this.retentionDays = Math.max(1, Math.min(365, Math.round(days)));
  }

  getRetentionDays(): number {
    return this.retentionDays;
  }

  /**
   * Privacy invariant: screen_capture and private_dm sources are strictly blocked
   * from permanent memory unless explicitly approved by the user as non-temporary.
   */
  addEntry(input: {
    category: StructuredMemoryCategory;
    title: string;
    content: string;
    source: MemorySourceOrigin;
    approvedByUser: boolean;
    ttlMinutes?: number;
    nowMs?: number;
  }): { saved: boolean; reason: string; entry?: StructuredMemoryEntry } {
    const isSensitiveOrigin = input.source === "screen_capture" || input.source === "private_dm";
    if (isSensitiveOrigin && (!input.approvedByUser || input.category !== "temp_context")) {
      if (!input.approvedByUser) {
        return {
          saved: false,
          reason: "Private screen captures and DMs are never saved to memory automatically without explicit user approval.",
        };
      }
    }

    const nowMs = input.nowMs ?? Date.now();
    const nowIso = new Date(nowMs).toISOString();
    const ttlMs =
      input.category === "temp_context"
        ? Math.max(1, input.ttlMinutes ?? 30) * 60_000
        : this.retentionDays * 24 * 60 * 60_000;

    const entry: StructuredMemoryEntry = {
      id: `mem_${Math.random().toString(36).slice(2, 10)}`,
      category: input.category,
      title: redactAuditText(input.title.trim()).slice(0, 120),
      content: redactAuditText(input.content.trim()).slice(0, 600),
      source: input.source,
      approvedByUser: input.approvedByUser,
      createdAtIso: nowIso,
      updatedAtIso: nowIso,
      expiresAtIso: new Date(nowMs + ttlMs).toISOString(),
    };

    this.entries = [entry, ...this.entries].slice(0, this.maxEntries);
    this.persist();
    return { saved: true, reason: "Memory entry saved.", entry: { ...entry } };
  }

  list(category?: StructuredMemoryCategory, nowMs = Date.now()): StructuredMemoryEntry[] {
    this.pruneExpired(nowMs);
    const filtered = category
      ? this.entries.filter((e) => e.category === category)
      : this.entries;
    return filtered.map((e) => ({ ...e }));
  }

  updateEntry(id: string, patch: { title?: string; content?: string; category?: StructuredMemoryCategory }): StructuredMemoryEntry | null {
    const target = this.entries.find((e) => e.id === id);
    if (!target) return null;
    if (patch.title !== undefined) target.title = redactAuditText(patch.title.trim()).slice(0, 120);
    if (patch.content !== undefined) target.content = redactAuditText(patch.content.trim()).slice(0, 600);
    if (patch.category !== undefined) target.category = patch.category;
    target.updatedAtIso = new Date().toISOString();
    target.approvedByUser = true;
    this.persist();
    return { ...target };
  }

  deleteEntry(id: string): boolean {
    const before = this.entries.length;
    this.entries = this.entries.filter((e) => e.id !== id);
    if (this.entries.length !== before) {
      this.persist();
      return true;
    }
    return false;
  }

  clearCategory(category?: StructuredMemoryCategory): number {
    const before = this.entries.length;
    this.entries = category ? this.entries.filter((e) => e.category !== category) : [];
    const removed = before - this.entries.length;
    if (removed > 0) this.persist();
    return removed;
  }

  pruneExpired(nowMs = Date.now()): number {
    const before = this.entries.length;
    this.entries = this.entries.filter((e) => !e.expiresAtIso || Date.parse(e.expiresAtIso) > nowMs);
    const removed = before - this.entries.length;
    if (removed > 0) this.persist();
    return removed;
  }

  searchEntries(
    query: string,
    categoryFilter?: StructuredMemoryCategory,
    limit = 8,
    nowMs = Date.now()
  ): Array<{ entry: StructuredMemoryEntry; score: number; matchedTerms: number }> {
    this.pruneExpired(nowMs);
    const eligible = this.entries.filter(
      (e) =>
        (e.approvedByUser || e.category === "completed_tasks") &&
        (!categoryFilter || e.category === categoryFilter)
    );
    const tokens = Array.from(
      new Set(
        query
          .toLowerCase()
          .split(/[^a-z0-9]+/)
          .filter((t) => t.length >= 2)
      )
    );

    if (tokens.length === 0) {
      return eligible.slice(0, limit).map((entry) => ({ entry: { ...entry }, score: 1, matchedTerms: 0 }));
    }

    return eligible
      .map((entry) => {
        const titleLower = entry.title.toLowerCase();
        const contentLower = entry.content.toLowerCase();
        const catLower = entry.category.toLowerCase();
        let kw = 0;
        let matchedTerms = 0;
        for (const tok of tokens) {
          if (titleLower.includes(tok)) {
            kw += 2.5;
            matchedTerms++;
          } else if (contentLower.includes(tok)) {
            kw += 1.25;
            matchedTerms++;
          } else if (catLower.includes(tok)) {
            kw += 1.0;
            matchedTerms++;
          }
        }
        if (matchedTerms === 0) return null;
        const ageDays = Math.max(0, (nowMs - Date.parse(entry.updatedAtIso)) / 86_400_000);
        const freshness = Number.isFinite(ageDays) ? Math.max(0.25, Math.exp(-ageDays / 45)) : 1;
        return {
          entry: { ...entry },
          score: Number((kw * freshness).toFixed(3)),
          matchedTerms,
        };
      })
      .filter((x): x is { entry: StructuredMemoryEntry; score: number; matchedTerms: number } => x !== null)
      .sort((a, b) => b.score - a.score)
      .slice(0, limit);
  }

  retrieveRelevant(query: string, limit = 5, nowMs = Date.now()): StructuredMemoryEntry[] {
    const hits = this.searchEntries(query, undefined, limit, nowMs);
    if (hits.length > 0 && query.trim().length > 0) {
      return hits.map((h) => h.entry);
    }
    const eligible = this.entries.filter((e) => e.approvedByUser || e.category === "completed_tasks");
    return eligible.slice(0, Math.min(2, limit)).map((e) => ({ ...e }));
  }

  private persist(): void {
    if (!this.storageKey || typeof window === "undefined" || !window.localStorage) return;
    try {
      window.localStorage.setItem(this.storageKey, JSON.stringify(this.entries.slice(0, this.maxEntries)));
    } catch {
      // Ignore quota errors
    }
  }
}

// ============================================================================
// 5. MULTI-MODEL AI PROVIDER ARCHITECTURE
// ============================================================================

export type AiProviderId = "gemini" | "openai" | "anthropic" | "deepseek" | "openrouter" | "ollama";

export type ProviderErrorCode =
  | "missing_key"
  | "invalid_api_key"
  | "model_unavailable"
  | "quota_exceeded"
  | "network_error"
  | "provider_error";

export interface AiProviderDescriptor {
  id: AiProviderId;
  label: string;
  models: string[];
  defaultModel: string;
  modelsSource?: "live" | "default";
  isLocal: boolean;
  envVarName: string;
  configured: boolean;
  status: "connected" | "configured" | "not_configured" | "error";
  lastLatencyMs: number | null;
  lastError: string | null;
  lastErrorCode?: ProviderErrorCode | null;
  requestsCount: number;
}

const DEPRECATED_GEMINI_MODEL_NAMES = new Set([
  "gemini-1.5-flash",
  "gemini-1.5-pro",
  "gemini-pro",
  "gemini-2.0-flash",
  "gemini-2.0-pro",
  "gemini-2.0-flash-thinking",
]);

export function isDeprecatedGeminiModel(model: string): boolean {
  const m = model.trim().toLowerCase().replace(/^models\//, "");
  if (!m) return false;
  if (DEPRECATED_GEMINI_MODEL_NAMES.has(m)) return true;
  return (
    m.startsWith("gemini-1.0") ||
    m.startsWith("gemini-1.5-") ||
    m.startsWith("gemini-2.0-") ||
    m === "gemini-pro" ||
    m.startsWith("gemini-pro-")
  );
}

export function filterActiveGeminiModels(rawModels: string[]): string[] {
  const defaults = ["gemini-4-hydrogen", "gemini-3.5-flash-lite"];
  const merged = [...defaults];
  for (const item of rawModels) {
    const clean = item.trim().replace(/^models\//, "");
    if (!clean || !clean.toLowerCase().startsWith("gemini-")) continue;
    if (isDeprecatedGeminiModel(clean)) continue;
    const lower = clean.toLowerCase();
    if (
      lower.includes("embedding") ||
      lower.includes("image") ||
      lower.includes("tts") ||
      lower.includes("transcribe") ||
      lower.includes("live") ||
      lower.includes("omni") ||
      lower.includes("vision") ||
      lower.includes("aqa")
    ) {
      continue;
    }
    if (!merged.includes(clean)) {
      merged.push(clean);
    }
  }
  return merged;
}

export function classifyProviderErrorMessage(
  provider: AiProviderId,
  rawError: string
): { code: ProviderErrorCode; message: string } {
  const clean = redactAuditText(rawError || "");
  const lower = clean.toLowerCase();
  if (lower.includes("not configured") || (lower.includes("missing") && lower.includes("key"))) {
    return {
      code: "missing_key",
      message: `${provider.toUpperCase()} API key is not configured.`,
    };
  }
  if (
    lower.includes("api_key_invalid") ||
    lower.includes("invalid api key") ||
    lower.includes("permission_denied") ||
    lower.includes("unauthorized") ||
    lower.includes("401") ||
    lower.includes("403")
  ) {
    return {
      code: "invalid_api_key",
      message: "Invalid or unauthorized API key. Verify your credentials and try again.",
    };
  }
  if (
    lower.includes("not_found") ||
    lower.includes("model_not_found") ||
    lower.includes("deprecated") ||
    lower.includes("unsupported model") ||
    lower.includes("404")
  ) {
    return {
      code: "model_unavailable",
      message: "Requested model is unavailable or unsupported. Choose an active model.",
    };
  }
  if (lower.includes("resource_exhausted") || lower.includes("quota") || lower.includes("rate limit") || lower.includes("429")) {
    return {
      code: "quota_exceeded",
      message: "API quota or rate limit exceeded. Wait briefly or switch to a lighter model.",
    };
  }
  if (
    lower.includes("timeout") ||
    lower.includes("abort") ||
    lower.includes("econnrefused") ||
    lower.includes("enotfound") ||
    lower.includes("network") ||
    lower.includes("fetch failed")
  ) {
    return {
      code: "network_error",
      message: "Network error reaching AI provider. Check your connection and retry.",
    };
  }
  return {
    code: "provider_error",
    message: clean || "AI provider request failed.",
  };
}

export const DEFAULT_AI_PROVIDERS: AiProviderDescriptor[] = [
  {
    id: "gemini",
    label: "Google Gemini",
    models: ["gemini-4-hydrogen", "gemini-3.5-flash-lite"],
    defaultModel: "gemini-4-hydrogen",
    modelsSource: "default",
    isLocal: false,
    envVarName: "GEMINI_API_KEY",
    configured: false,
    status: "not_configured",
    lastLatencyMs: null,
    lastError: null,
    lastErrorCode: null,
    requestsCount: 0,
  },
  {
    id: "openai",
    label: "OpenAI",
    models: ["gpt-4o-mini", "gpt-4.1-mini", "gpt-4.1"],
    defaultModel: "gpt-4o-mini",
    modelsSource: "default",
    isLocal: false,
    envVarName: "OPENAI_API_KEY",
    configured: false,
    status: "not_configured",
    lastLatencyMs: null,
    lastError: null,
    lastErrorCode: null,
    requestsCount: 0,
  },
  {
    id: "anthropic",
    label: "Anthropic Claude",
    models: ["claude-3-5-haiku-latest", "claude-3-7-sonnet-latest"],
    defaultModel: "claude-3-5-haiku-latest",
    modelsSource: "default",
    isLocal: false,
    envVarName: "ANTHROPIC_API_KEY",
    configured: false,
    status: "not_configured",
    lastLatencyMs: null,
    lastError: null,
    lastErrorCode: null,
    requestsCount: 0,
  },
  {
    id: "deepseek",
    label: "DeepSeek",
    models: ["deepseek-chat", "deepseek-reasoner"],
    defaultModel: "deepseek-chat",
    modelsSource: "default",
    isLocal: false,
    envVarName: "DEEPSEEK_API_KEY",
    configured: false,
    status: "not_configured",
    lastLatencyMs: null,
    lastError: null,
    lastErrorCode: null,
    requestsCount: 0,
  },
  {
    id: "openrouter",
    label: "OpenRouter",
    models: ["google/gemini-2.5-flash", "anthropic/claude-3.5-haiku", "openai/gpt-4o-mini"],
    defaultModel: "google/gemini-2.5-flash",
    modelsSource: "default",
    isLocal: false,
    envVarName: "OPENROUTER_API_KEY",
    configured: false,
    status: "not_configured",
    lastLatencyMs: null,
    lastError: null,
    lastErrorCode: null,
    requestsCount: 0,
  },
  {
    id: "ollama",
    label: "Ollama (Optional Local)",
    models: ["llama3.2:3b", "qwen2.5:3b", "phi3:mini"],
    defaultModel: "llama3.2:3b",
    modelsSource: "default",
    isLocal: true,
    envVarName: "OLLAMA_BASE_URL",
    configured: false,
    status: "not_configured",
    lastLatencyMs: null,
    lastError: null,
    lastErrorCode: null,
    requestsCount: 0,
  },
];

export interface ProviderRoutingDecision {
  selectedProvider: AiProviderId;
  selectedModel: string;
  usedFallback: boolean;
  reason: string;
}

export class MultiProviderManager {
  private providers: Map<AiProviderId, AiProviderDescriptor>;
  private activeProvider: AiProviderId = "gemini";
  private activeModel = "gemini-4-hydrogen";
  private fallbackProvider: AiProviderId | null = "openai";
  private fallbackModel = "gpt-4o-mini";

  constructor(initial?: AiProviderDescriptor[]) {
    this.providers = new Map(
      (initial ?? DEFAULT_AI_PROVIDERS).map((p) => [p.id, { ...p, models: [...p.models] }])
    );
  }

  updateProviderStatuses(statuses: Array<Partial<AiProviderDescriptor> & { id: AiProviderId }>): void {
    for (const s of statuses) {
      const existing = this.providers.get(s.id);
      if (!existing) continue;
      const nextModels =
        Array.isArray(s.models) && s.models.length > 0
          ? s.id === "gemini"
            ? filterActiveGeminiModels(s.models)
            : [...s.models]
          : existing.models;
      this.providers.set(s.id, {
        ...existing,
        ...s,
        models: nextModels,
        lastError:
          s.lastError === null
            ? null
            : s.lastError !== undefined
            ? redactAuditText(s.lastError)
            : existing.lastError,
        lastErrorCode:
          s.lastErrorCode === null
            ? null
            : s.lastErrorCode !== undefined
            ? s.lastErrorCode
            : existing.lastErrorCode,
      });
    }
  }

  listProviders(): AiProviderDescriptor[] {
    return Array.from(this.providers.values()).map((p) => ({ ...p, models: [...p.models] }));
  }

  selectProvider(providerId: AiProviderId, model?: string): { provider: AiProviderId; model: string } {
    const desc = this.providers.get(providerId);
    if (!desc) throw new Error(`Unknown provider: ${providerId}`);
    this.activeProvider = providerId;
    const requested = model && model.trim() ? model.trim() : desc.defaultModel;
    this.activeModel =
      providerId === "gemini" && isDeprecatedGeminiModel(requested) ? desc.defaultModel : requested;
    return { provider: this.activeProvider, model: this.activeModel };
  }

  setFallbackProvider(providerId: AiProviderId | null, model?: string): void {
    if (!providerId) {
      this.fallbackProvider = null;
      this.fallbackModel = "";
      return;
    }
    const desc = this.providers.get(providerId);
    if (!desc) throw new Error(`Unknown fallback provider: ${providerId}`);
    this.fallbackProvider = providerId;
    this.fallbackModel = model && model.trim() ? model.trim() : desc.defaultModel;
  }

  getActiveConfig(): {
    activeProvider: AiProviderId;
    activeModel: string;
    fallbackProvider: AiProviderId | null;
    fallbackModel: string;
  } {
    return {
      activeProvider: this.activeProvider,
      activeModel: this.activeModel,
      fallbackProvider: this.fallbackProvider,
      fallbackModel: this.fallbackModel,
    };
  }

  resolveExecutionTarget(): ProviderRoutingDecision {
    const primary = this.providers.get(this.activeProvider);
    if (primary && (primary.configured || primary.status === "connected")) {
      return {
        selectedProvider: primary.id,
        selectedModel: this.activeModel,
        usedFallback: false,
        reason: `Primary provider ${primary.label} is available.`,
      };
    }

    if (this.fallbackProvider) {
      const fb = this.providers.get(this.fallbackProvider);
      if (fb && (fb.configured || fb.status === "connected")) {
        return {
          selectedProvider: fb.id,
          selectedModel: this.fallbackModel || fb.defaultModel,
          usedFallback: true,
          reason: `Primary provider '${this.activeProvider}' unavailable; routed to fallback '${fb.label}'.`,
        };
      }
    }

    return {
      selectedProvider: this.activeProvider,
      selectedModel: this.activeModel,
      usedFallback: false,
      reason: `No configured provider detected; attempting '${this.activeProvider}'.`,
    };
  }

  async executeWithFallback<T>(
    invoke: (provider: AiProviderId, model: string) => Promise<{ result: T; latencyMs: number }>
  ): Promise<{ provider: AiProviderId; model: string; usedFallback: boolean; result: T; latencyMs: number }> {
    const primary = this.providers.get(this.activeProvider)!;
    try {
      const out = await invoke(this.activeProvider, this.activeModel);
      primary.status = "connected";
      primary.lastLatencyMs = out.latencyMs;
      primary.lastError = null;
      primary.requestsCount += 1;
      return {
        provider: this.activeProvider,
        model: this.activeModel,
        usedFallback: false,
        result: out.result,
        latencyMs: out.latencyMs,
      };
    } catch (primaryErr) {
      const safeErr = redactAuditText(primaryErr instanceof Error ? primaryErr.message : String(primaryErr));
      primary.status = "error";
      primary.lastError = safeErr;

      if (this.fallbackProvider && this.fallbackProvider !== this.activeProvider) {
        const fb = this.providers.get(this.fallbackProvider)!;
        const fbModel = this.fallbackModel || fb.defaultModel;
        const out = await invoke(this.fallbackProvider, fbModel);
        fb.status = "connected";
        fb.lastLatencyMs = out.latencyMs;
        fb.lastError = null;
        fb.requestsCount += 1;
        return {
          provider: this.fallbackProvider,
          model: fbModel,
          usedFallback: true,
          result: out.result,
          latencyMs: out.latencyMs,
        };
      }

      throw new Error(safeErr);
    }
  }
}

// ============================================================================
// 6. PROACTIVE ASSISTANCE ENGINE (RATE-LIMITED, SUGGESTIONS ONLY)
// ============================================================================

export interface ProactiveSuggestion {
  id: string;
  kind:
    | "overdue_task"
    | "resume_workflow"
    | "document_highlight"
    | "project_next_step"
    | "daily_overview"
    | "workflow_automation";
  title: string;
  detail: string;
  suggestedActionLabel: string;
  suggestedGoal?: string;
  autoExecutable: false; // Hard invariant: suggestions NEVER auto-execute
  createdAtIso: string;
  dismissed: boolean;
}

export interface ProactiveConfig {
  enabled: boolean;
  maxNotificationsPerDay: number;
  quietHoursStart: number; // 0-23
  quietHoursEnd: number;   // 0-23
}

export class ProactiveAssistanceEngine {
  private config: ProactiveConfig;
  private emittedTodayCount = 0;
  private lastResetDayKey = "";
  private dismissedIds = new Set<string>();

  constructor(config?: Partial<ProactiveConfig>) {
    this.config = {
      enabled: true,
      maxNotificationsPerDay: 6,
      quietHoursStart: 22,
      quietHoursEnd: 7,
      ...config,
    };
  }

  getConfig(): ProactiveConfig {
    return { ...this.config };
  }

  updateConfig(patch: Partial<ProactiveConfig>): ProactiveConfig {
    this.config = {
      ...this.config,
      ...patch,
      maxNotificationsPerDay: Math.max(0, Math.min(20, patch.maxNotificationsPerDay ?? this.config.maxNotificationsPerDay)),
    };
    return this.getConfig();
  }

  dismiss(suggestionId: string): void {
    this.dismissedIds.add(suggestionId);
  }

  isQuietHour(nowDate: Date): boolean {
    const h = nowDate.getHours();
    const { quietHoursStart, quietHoursEnd } = this.config;
    if (quietHoursStart === quietHoursEnd) return false;
    if (quietHoursStart > quietHoursEnd) {
      return h >= quietHoursStart || h < quietHoursEnd;
    }
    return h >= quietHoursStart && h < quietHoursEnd;
  }

  evaluate(input: {
    nowMs?: number;
    overdueTodos?: Array<{ id: string; title: string; dueLabel?: string }>;
    resumableTasks?: AutonomyTaskRecord[];
    completedTasks?: AutonomyTaskRecord[];
    selectedDocuments?: UserProvidedDocument[];
    activeProjectNotes?: StructuredMemoryEntry[];
  }): ProactiveSuggestion[] {
    const nowDate = new Date(input.nowMs ?? Date.now());
    const dayKey = nowDate.toISOString().slice(0, 10);
    if (dayKey !== this.lastResetDayKey) {
      this.lastResetDayKey = dayKey;
      this.emittedTodayCount = 0;
    }

    if (!this.config.enabled || this.isQuietHour(nowDate)) {
      return [];
    }

    const remainingBudget = Math.max(0, this.config.maxNotificationsPerDay - this.emittedTodayCount);
    if (remainingBudget === 0) return [];

    const candidates: ProactiveSuggestion[] = [];
    const nowIso = nowDate.toISOString();

    for (const todo of input.overdueTodos ?? []) {
      const id = `pro_todo_${todo.id}`;
      if (this.dismissedIds.has(id)) continue;
      candidates.push({
        id,
        kind: "overdue_task",
        title: `Overdue reminder: ${todo.title}`,
        detail: todo.dueLabel ? `Was due ${todo.dueLabel}. Review or reschedule when ready.` : "This task is past due.",
        suggestedActionLabel: "Open in Tasks",
        autoExecutable: false,
        createdAtIso: nowIso,
        dismissed: false,
      });
    }

    for (const task of (input.resumableTasks ?? []).filter((t) => t.resumable)) {
      const id = `pro_resume_${task.taskId}`;
      if (this.dismissedIds.has(id)) continue;
      candidates.push({
        id,
        kind: "resume_workflow",
        title: `Resume interrupted workflow`,
        detail: `"${task.goal}" stopped with status ${task.status}. You can resume from the last completed step.`,
        suggestedActionLabel: "Review & Resume",
        suggestedGoal: task.goal,
        autoExecutable: false,
        createdAtIso: nowIso,
        dismissed: false,
      });
    }

    // Detect repeated approved workflows (>= 2 completions of same normalized goal)
    const goalCounts = new Map<string, number>();
    for (const done of (input.completedTasks ?? []).filter((t) => t.status === "Completed")) {
      const key = done.goal.trim().toLowerCase();
      goalCounts.set(key, (goalCounts.get(key) ?? 0) + 1);
    }
    for (const [goalKey, count] of goalCounts.entries()) {
      if (count >= 2) {
        const id = `pro_auto_${goalKey.replace(/[^a-z0-9]/g, "_").slice(0, 24)}`;
        if (this.dismissedIds.has(id)) continue;
        candidates.push({
          id,
          kind: "workflow_automation",
          title: `Schedule repeated workflow?`,
          detail: `You ran "${goalKey}" ${count} times recently. Would you like to create an optional scheduled task?`,
          suggestedActionLabel: "Create Schedule",
          suggestedGoal: goalKey,
          autoExecutable: false,
          createdAtIso: nowIso,
          dismissed: false,
        });
      }
    }

    if ((input.selectedDocuments ?? []).length > 0) {
      const doc = input.selectedDocuments![0];
      const id = `pro_doc_${doc.id}`;
      if (!this.dismissedIds.has(id)) {
        candidates.push({
          id,
          kind: "document_highlight",
          title: `Insight ready for ${doc.name}`,
          detail: `You shared a ${doc.kind}. Ask NOVA to summarize key figures or action items.`,
          suggestedActionLabel: "Summarize Document",
          autoExecutable: false,
          createdAtIso: nowIso,
          dismissed: false,
        });
      }
    }

    if ((input.activeProjectNotes ?? []).length > 0) {
      const proj = input.activeProjectNotes![0];
      const id = `pro_proj_${proj.id}`;
      if (!this.dismissedIds.has(id)) {
        candidates.push({
          id,
          kind: "project_next_step",
          title: `Next step for ${proj.title}`,
          detail: proj.content.slice(0, 140),
          suggestedActionLabel: "Plan Next Step",
          suggestedGoal: `Prepare my development environment`,
          autoExecutable: false,
          createdAtIso: nowIso,
          dismissed: false,
        });
      }
    }

    const granted = candidates.slice(0, remainingBudget);
    this.emittedTodayCount += granted.length;
    return granted;
  }
}

// ============================================================================
// 7. SCHEDULED TASKS MANAGER (INTEGRATED WITH AUTONOMY ENGINE)
// ============================================================================

export type ScheduleRecurrence = "once" | "daily" | "weekdays" | "weekly";

export interface ScheduledTaskRunLog {
  runId: string;
  executedAtIso: string;
  status: "Completed" | "PartiallyCompleted" | "Failed" | "Cancelled" | "Notified";
  summary: string;
}

export interface ScheduledTaskItem {
  id: string;
  title: string;
  goal: string;
  recurrence: ScheduleRecurrence;
  nextRunAtIso: string;
  enabled: boolean;
  requiresApproval: boolean;
  lastRunAtIso: string | null;
  history: ScheduledTaskRunLog[];
}

export class ScheduledTaskManager {
  private tasks: ScheduledTaskItem[] = [];
  private readonly maxTasks = 40;
  private readonly storageKey?: string;

  constructor(options?: { storageKey?: string; initial?: ScheduledTaskItem[] }) {
    this.storageKey = options?.storageKey;
    if (options?.initial) {
      this.tasks = options.initial.slice(0, this.maxTasks);
    } else if (this.storageKey && typeof window !== "undefined" && window.localStorage) {
      try {
        const raw = window.localStorage.getItem(this.storageKey);
        if (raw) {
          const parsed = JSON.parse(raw);
          if (Array.isArray(parsed)) this.tasks = parsed.slice(0, this.maxTasks);
        }
      } catch {
        // Ignore
      }
    }
  }

  list(): ScheduledTaskItem[] {
    return this.tasks.map((t) => ({ ...t, history: [...t.history] }));
  }

  create(input: {
    title: string;
    goal: string;
    recurrence: ScheduleRecurrence;
    nextRunAtIso: string;
    requiresApproval?: boolean;
  }): ScheduledTaskItem {
    const item: ScheduledTaskItem = {
      id: `sched_${Math.random().toString(36).slice(2, 10)}`,
      title: redactAuditText(input.title.trim()).slice(0, 120),
      goal: redactAuditText(input.goal.trim()).slice(0, 260),
      recurrence: input.recurrence,
      nextRunAtIso: input.nextRunAtIso,
      enabled: true,
      requiresApproval: input.requiresApproval ?? true,
      lastRunAtIso: null,
      history: [],
    };
    this.tasks = [item, ...this.tasks].slice(0, this.maxTasks);
    this.persist();
    return { ...item, history: [] };
  }

  toggle(id: string, enabled: boolean): ScheduledTaskItem | null {
    const found = this.tasks.find((t) => t.id === id);
    if (!found) return null;
    found.enabled = enabled;
    this.persist();
    return { ...found, history: [...found.history] };
  }

  remove(id: string): boolean {
    const before = this.tasks.length;
    this.tasks = this.tasks.filter((t) => t.id !== id);
    if (this.tasks.length !== before) {
      this.persist();
      return true;
    }
    return false;
  }

  getDueTasks(nowMs = Date.now()): ScheduledTaskItem[] {
    return this.tasks
      .filter((t) => t.enabled && Date.parse(t.nextRunAtIso) <= nowMs)
      .map((t) => ({ ...t, history: [...t.history] }));
  }

  recordRun(
    id: string,
    status: ScheduledTaskRunLog["status"],
    summary: string,
    nowMs = Date.now()
  ): ScheduledTaskItem | null {
    const found = this.tasks.find((t) => t.id === id);
    if (!found) return null;
    const nowIso = new Date(nowMs).toISOString();
    found.lastRunAtIso = nowIso;
    found.history = [
      {
        runId: `run_${Math.random().toString(36).slice(2, 8)}`,
        executedAtIso: nowIso,
        status,
        summary: redactAuditText(summary).slice(0, 240),
      },
      ...found.history,
    ].slice(0, 12);

    if (found.recurrence === "once") {
      found.enabled = false;
    } else {
      const next = new Date(Math.max(nowMs, Date.parse(found.nextRunAtIso)));
      if (found.recurrence === "daily") {
        next.setDate(next.getDate() + 1);
      } else if (found.recurrence === "weekly") {
        next.setDate(next.getDate() + 7);
      } else if (found.recurrence === "weekdays") {
        do {
          next.setDate(next.getDate() + 1);
        } while (next.getDay() === 0 || next.getDay() === 6);
      }
      found.nextRunAtIso = next.toISOString();
    }

    this.persist();
    return { ...found, history: [...found.history] };
  }

  private persist(): void {
    if (!this.storageKey || typeof window === "undefined" || !window.localStorage) return;
    try {
      window.localStorage.setItem(this.storageKey, JSON.stringify(this.tasks.slice(0, this.maxTasks)));
    } catch {
      // Ignore
    }
  }
}

// ============================================================================
// 8. HONEST DEVICE INTEGRATION ARCHITECTURE REGISTRY
// ============================================================================

export interface DeviceIntegrationCapability {
  id: string;
  name: string;
  status: "implemented" | "planned" | "unsupported";
  transport: string;
  description: string;
}

export const DEVICE_INTEGRATION_REGISTRY: DeviceIntegrationCapability[] = [
  {
    id: "phone_link_lan",
    name: "Android LAN Phone Link (QR Pairing)",
    status: "implemented",
    transport: "Local Wi-Fi HTTP + 6-digit Pairing PIN",
    description: "Transfer files, clipboard links, and remote notifications between Windows and Android on the same private LAN.",
  },
  {
    id: "android_notification_relay",
    name: "Android Companion Protocol & Security Registry (nova-companion-v2)",
    status: "planned",
    transport: "LAN HTTP + 5-Attempt PIN Lockout + Scoped Device Revocation",
    description: "Server-side companion protocol, PIN brute-force protection, and 25 MB LAN transfer enforcement are implemented in Nova.Core & PhoneLinkService; standalone native Android APK build remains planned.",
  },
  {
    id: "wearable_iot_bridge",
    name: "Wearable & Smart Home Controls",
    status: "unsupported",
    transport: "None",
    description: "Not implemented in v5.0.1. NOVA never simulates hardware or device telemetry.",
  },
];
