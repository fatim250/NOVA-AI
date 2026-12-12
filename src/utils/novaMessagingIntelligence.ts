/**
 * NOVA-AI 4.2.0 — Personal Messaging Intelligence & DM Assistant Engine
 *
 * Modular, provider-independent messaging architecture:
 *  - IMessagingProvider (provider abstraction)
 *  - MessagingConnectionManager (official API eligibility, token/permission errors, disconnect & revoke)
 *  - MessagingInboxService (latest incoming vs outgoing separation, unread, contact search, safe timestamp sorting, NL queries)
 *  - ConversationContextService (prompt-injection isolation via attributeAndSanitizeContext)
 *  - ReplyIntelligenceService (9 tones, 8 operations, strict Observed Facts vs Possible Interpretations separation)
 *  - MessageDraftService & MessageApprovalService (payload-bound approval gate, automatic invalidation on edit, recipient verification)
 *  - AuthorizedDesktopContextProvider (authorized visible window / selected text parsing + accessibility fallback)
 *  - MockTestMessagingProvider (explicitly labeled isSimulated=true, for unit tests & opt-in sandbox demo ONLY)
 */

import { attributeAndSanitizeContext, redactSensitiveSecrets } from "./novaNextGenOrchestrator";
import type { PrivacyOperatingMode } from "./novaPhase3Engine";

export type MessagingPrivacyMode = PrivacyOperatingMode | "STANDARD" | "WORK";

// ---------------------------------------------------------------------------
// Core Types & Platform Eligibility Matrix
// ---------------------------------------------------------------------------

export type MessagingPlatform =
  | "instagram_business"
  | "instagram_personal"
  | "whatsapp_cloud"
  | "whatsapp_personal"
  | "messenger_page"
  | "messenger_personal"
  | "windows_uia_desktop"
  | "phone_link_lan";

export type AccountEligibility =
  | "official_supported"
  | "desktop_authorized_only"
  | "unsupported_personal_api";

export type MessageDirection = "incoming" | "outgoing" | "unknown";

export type ConnectionStatus =
  | "disconnected"
  | "connected"
  | "token_expired"
  | "permission_denied"
  | "unsupported_account_type"
  | "error";

export type ReplyToneStyle =
  | "friendly"
  | "casual"
  | "professional"
  | "respectful"
  | "short"
  | "detailed"
  | "warm"
  | "apologetic"
  | "neutral";

export type ReplyOperation =
  | "explain"
  | "summarize"
  | "draft"
  | "shorten"
  | "naturalize"
  | "change_tone"
  | "translate"
  | "alternatives";

export const ALL_REPLY_TONE_STYLES: ReplyToneStyle[] = [
  "friendly",
  "casual",
  "professional",
  "respectful",
  "short",
  "detailed",
  "warm",
  "apologetic",
  "neutral",
];

export interface MessagingProviderCapabilities {
  platform: MessagingPlatform;
  displayName: string;
  eligibility: AccountEligibility;
  canReadOfficialApi: boolean;
  canSendOfficialApi: boolean;
  canReceiveWebhooks: boolean;
  requiresBusinessOrCreatorAccount: boolean;
  requiredScopes: string[];
  officialApiNotes: string;
  safeFallback: string;
}

export const OFFICIAL_PLATFORM_CAPABILITIES: Record<
  MessagingPlatform,
  MessagingProviderCapabilities
> = {
  instagram_business: {
    platform: "instagram_business",
    displayName: "Instagram Professional (Business / Creator)",
    eligibility: "official_supported",
    canReadOfficialApi: true,
    canSendOfficialApi: true,
    canReceiveWebhooks: true,
    requiresBusinessOrCreatorAccount: true,
    requiredScopes: [
      "instagram_business_basic",
      "instagram_business_manage_messages",
    ],
    officialApiNotes:
      "Supported via Meta Instagram API (graph.instagram.com/v21.0) for eligible Professional (Business or Creator) accounts. Reply-only within Meta's 24-hour messaging window; Advanced Access requires Meta App Review.",
    safeFallback:
      "For non-eligible accounts, use Windows Desktop Authorized Window reading or paste the selected message text.",
  },
  instagram_personal: {
    platform: "instagram_personal",
    displayName: "Instagram Personal Account",
    eligibility: "unsupported_personal_api",
    canReadOfficialApi: false,
    canSendOfficialApi: false,
    canReceiveWebhooks: false,
    requiresBusinessOrCreatorAccount: true,
    requiredScopes: [],
    officialApiNotes:
      "Meta does NOT provide an official API to read or send personal Instagram DMs (the legacy Basic Display API was retired and never supported messaging). NOVA will never ask for your Instagram password or scrape private cookies.",
    safeFallback:
      "Either switch to an eligible Instagram Professional (Business/Creator) account with Meta OAuth, or use NOVA's authorized Windows Desktop / selected-text assistant while your chat is visibly open.",
  },
  whatsapp_cloud: {
    platform: "whatsapp_cloud",
    displayName: "WhatsApp Business Cloud API",
    eligibility: "official_supported",
    canReadOfficialApi: true,
    canSendOfficialApi: true,
    canReceiveWebhooks: true,
    requiresBusinessOrCreatorAccount: true,
    requiredScopes: ["whatsapp_business_messaging", "whatsapp_business_management"],
    officialApiNotes:
      "Supported via Meta WhatsApp Business Cloud API (graph.facebook.com/v21.0) with official webhook delivery and 24-hour customer service window rules.",
    safeFallback:
      "Use Windows Desktop Authorized Window or Android Phone Link LAN notifications for personal WhatsApp threads.",
  },
  whatsapp_personal: {
    platform: "whatsapp_personal",
    displayName: "WhatsApp Personal Account",
    eligibility: "unsupported_personal_api",
    canReadOfficialApi: false,
    canSendOfficialApi: false,
    canReceiveWebhooks: false,
    requiresBusinessOrCreatorAccount: true,
    requiredScopes: [],
    officialApiNotes:
      "Meta does NOT offer an official personal consumer WhatsApp inbox API. Unofficial QR/session scraping clients violate platform terms and risk account bans.",
    safeFallback:
      "Use NOVA's authorized Windows Desktop window helper (while WhatsApp Desktop is visibly open) or paired Android Phone Link LAN notifications.",
  },
  messenger_page: {
    platform: "messenger_page",
    displayName: "Facebook Page Messenger",
    eligibility: "official_supported",
    canReadOfficialApi: true,
    canSendOfficialApi: true,
    canReceiveWebhooks: true,
    requiresBusinessOrCreatorAccount: true,
    requiredScopes: ["pages_messaging", "pages_read_engagement"],
    officialApiNotes:
      "Supported via Meta Graph API (graph.facebook.com/v21.0) for Facebook Pages where you hold an authorized Page Access Token.",
    safeFallback:
      "Use Windows Desktop Authorized Window reading for personal Messenger web/desktop chats.",
  },
  messenger_personal: {
    platform: "messenger_personal",
    displayName: "Facebook Personal Messenger",
    eligibility: "unsupported_personal_api",
    canReadOfficialApi: false,
    canSendOfficialApi: false,
    canReceiveWebhooks: false,
    requiresBusinessOrCreatorAccount: true,
    requiredScopes: [],
    officialApiNotes:
      "Meta prohibits automated API access to personal Facebook profile Messenger inboxes. Only Facebook Pages are eligible.",
    safeFallback:
      "Use NOVA's authorized Windows Desktop window helper or selected-text paste while Messenger is visibly open.",
  },
  windows_uia_desktop: {
    platform: "windows_uia_desktop",
    displayName: "Windows Authorized Desktop Window / Selection",
    eligibility: "desktop_authorized_only",
    canReadOfficialApi: false,
    canSendOfficialApi: false,
    canReceiveWebhooks: false,
    requiresBusinessOrCreatorAccount: false,
    requiredScopes: ["desktop_active_window_read_opt_in"],
    officialApiNotes:
      "Reads only explicitly authorized, currently visible desktop messaging windows via Windows UI Automation (native WPF) or user-pasted selected text in the Web Simulator. Never captures hidden windows or password fields.",
    safeFallback:
      "If an Electron or browser app restricts UIA text exposure, copy/paste the visible message excerpt into NOVA's Selected Text pane.",
  },
  phone_link_lan: {
    platform: "phone_link_lan",
    displayName: "Android Phone Link (Local LAN Notifications)",
    eligibility: "desktop_authorized_only",
    canReadOfficialApi: false,
    canSendOfficialApi: false,
    canReceiveWebhooks: false,
    requiresBusinessOrCreatorAccount: false,
    requiredScopes: ["lan_notification_mirror_opt_in"],
    officialApiNotes:
      "Receives real incoming Android messaging notifications over your private local network when explicitly paired in native WindowsNotch.",
    safeFallback:
      "Use official Business connectors or authorized desktop window text when Android Phone Link is not paired.",
  },
};

export interface ConnectedAccountDescriptor {
  providerId: string;
  platform: MessagingPlatform;
  accountLabel: string;
  accountId: string;
  status: ConnectionStatus;
  eligibility: AccountEligibility;
  isSimulated: boolean;
  scopes: string[];
  connectedAtIso?: string;
  lastSyncedAtIso?: string;
  errorCode?: string;
  statusMessage: string;
}

export interface MessagingMessage {
  id: string;
  conversationId: string;
  providerId: string;
  platform: MessagingPlatform;
  senderId: string;
  senderName: string;
  direction: MessageDirection;
  body: string;
  timestampIso: string | null;
  isRead: boolean;
  isSimulated: boolean;
  sourceLabel?: string;
}

export interface MessagingConversation {
  id: string;
  providerId: string;
  platform: MessagingPlatform;
  participantId: string;
  participantName: string;
  participantHandle?: string;
  unreadCount: number;
  lastUpdatedIso: string | null;
  messages: MessagingMessage[];
  isSimulated: boolean;
}

export interface MessagingFetchResult {
  ok: boolean;
  providerId: string;
  platform: MessagingPlatform;
  status: ConnectionStatus;
  conversations: MessagingConversation[];
  errorCode?: string;
  errorMessage?: string;
  fallbackSuggestion?: string;
}

export interface MessagingSendResult {
  ok: boolean;
  providerId: string;
  platform: MessagingPlatform;
  conversationId: string;
  recipientName: string;
  messageId?: string;
  sentAtIso?: string;
  errorCode?: string;
  errorMessage?: string;
}

export interface MessagingPrivacyPolicy {
  privacyMode: MessagingPrivacyMode;
  authorizedMessagesEnabled: boolean;
  persistHistoryByDefault: boolean; // Always false by default per privacy design
  retentionHours: number; // 0 = ephemeral in-memory only
  allowDesktopWindowReading: boolean;
}

export const DEFAULT_MESSAGING_PRIVACY_POLICY: MessagingPrivacyPolicy = {
  privacyMode: "ASSISTANT",
  authorizedMessagesEnabled: true,
  persistHistoryByDefault: false,
  retentionHours: 0,
  allowDesktopWindowReading: true,
};

// ---------------------------------------------------------------------------
// Provider Interface
// ---------------------------------------------------------------------------

export interface IMessagingProvider {
  readonly providerId: string;
  readonly platform: MessagingPlatform;
  readonly isSimulated: boolean;
  getAccountDescriptor(): ConnectedAccountDescriptor;
  connect(credentials?: { accountLabel?: string; accountId?: string; scopes?: string[] }): Promise<ConnectedAccountDescriptor>;
  disconnectAndRevoke(): Promise<void>;
  fetchConversations(limit?: number): Promise<MessagingFetchResult>;
  sendApprovedMessage(params: {
    conversationId: string;
    recipientId: string;
    recipientName: string;
    body: string;
  }): Promise<MessagingSendResult>;
}

// ---------------------------------------------------------------------------
// Safe Timestamp Utilities (never throws on missing or malformed timestamps)
// ---------------------------------------------------------------------------

export function parseSafeTimestampMs(iso: string | null | undefined): number | null {
  if (!iso || typeof iso !== "string") return null;
  const trimmed = iso.trim();
  if (!trimmed) return null;
  const ms = Date.parse(trimmed);
  return Number.isFinite(ms) ? ms : null;
}

export function compareTimestampsDesc(
  aIso: string | null | undefined,
  bIso: string | null | undefined
): number {
  const aMs = parseSafeTimestampMs(aIso);
  const bMs = parseSafeTimestampMs(bIso);
  if (aMs !== null && bMs !== null) return bMs - aMs;
  if (aMs !== null) return -1;
  if (bMs !== null) return 1;
  return 0;
}

export function compareTimestampsAsc(
  aIso: string | null | undefined,
  bIso: string | null | undefined
): number {
  const aMs = parseSafeTimestampMs(aIso);
  const bMs = parseSafeTimestampMs(bIso);
  if (aMs !== null && bMs !== null) return aMs - bMs;
  if (aMs !== null) return -1;
  if (bMs !== null) return 1;
  return 0;
}

// ---------------------------------------------------------------------------
// Payload-Bound Approval Hashing (deterministic across browser & Node)
// ---------------------------------------------------------------------------

export function canonicalizeMessagePayload(payload: {
  providerId: string;
  platform: MessagingPlatform;
  conversationId: string;
  recipientId: string;
  recipientName: string;
  body: string;
}): string {
  return [
    payload.providerId.trim(),
    payload.platform.trim(),
    payload.conversationId.trim(),
    payload.recipientId.trim(),
    payload.recipientName.trim(),
    payload.body.replace(/\r\n/g, "\n").trim(),
  ].join("\u001f");
}

/**
 * Deterministic 64-bit double-FNV1a hex digest usable synchronously in browser,
 * Node, and unit tests so approval hashes are strictly bound to exact target + text.
 */
export function computeMessagePayloadHash(payload: {
  providerId: string;
  platform: MessagingPlatform;
  conversationId: string;
  recipientId: string;
  recipientName: string;
  body: string;
}): string {
  const canonical = canonicalizeMessagePayload(payload);
  let h1 = 0x811c9dc5;
  let h2 = 0x9e3779b9;
  for (let i = 0; i < canonical.length; i++) {
    const ch = canonical.charCodeAt(i);
    h1 ^= ch;
    h1 = Math.imul(h1, 0x01000193);
    h2 ^= ch + ((i & 0xff) << 1);
    h2 = Math.imul(h2, 0x85ebca6b);
  }
  const part1 = (h1 >>> 0).toString(16).padStart(8, "0");
  const part2 = (h2 >>> 0).toString(16).padStart(8, "0");
  const lenPart = canonical.length.toString(16).padStart(4, "0");
  return `nova-msg-${part1}${part2}-${lenPart}`;
}

// ---------------------------------------------------------------------------
// 1. MessagingConnectionManager
// ---------------------------------------------------------------------------

export class MessagingConnectionManager {
  private readonly providers = new Map<string, IMessagingProvider>();
  private readonly revokedProviderIds = new Set<string>();

  registerProvider(provider: IMessagingProvider): void {
    this.providers.set(provider.providerId, provider);
  }

  getProvider(providerId: string): IMessagingProvider | undefined {
    return this.providers.get(providerId);
  }

  listProviders(): IMessagingProvider[] {
    return Array.from(this.providers.values());
  }

  listAccountDescriptors(): ConnectedAccountDescriptor[] {
    return this.listProviders().map((p) => p.getAccountDescriptor());
  }

  isRevoked(providerId: string): boolean {
    return this.revokedProviderIds.has(providerId);
  }

  /**
   * Validates official platform eligibility before connecting.
   * Explicitly rejects personal Instagram/WhatsApp/Messenger official API attempts
   * with clear, honest platform limitations and safe desktop alternatives.
   */
  validatePlatformEligibility(platform: MessagingPlatform): {
    allowed: boolean;
    capability: MessagingProviderCapabilities;
    reason: string;
  } {
    const capability = OFFICIAL_PLATFORM_CAPABILITIES[platform];
    if (capability.eligibility === "unsupported_personal_api") {
      return {
        allowed: false,
        capability,
        reason: `${capability.displayName} is not supported by an official messaging API. ${capability.officialApiNotes} Alternative: ${capability.safeFallback}`,
      };
    }
    return {
      allowed: true,
      capability,
      reason: `${capability.displayName} is eligible (${capability.eligibility}).`,
    };
  }

  async connectProvider(
    providerId: string,
    credentials?: { accountLabel?: string; accountId?: string; scopes?: string[] }
  ): Promise<ConnectedAccountDescriptor> {
    const provider = this.providers.get(providerId);
    if (!provider) {
      return {
        providerId,
        platform: "windows_uia_desktop",
        accountLabel: providerId,
        accountId: "",
        status: "error",
        eligibility: "desktop_authorized_only",
        isSimulated: false,
        scopes: [],
        errorCode: "provider_not_found",
        statusMessage: `Messaging provider "${providerId}" is not registered.`,
      };
    }

    const eligibility = this.validatePlatformEligibility(provider.platform);
    if (!eligibility.allowed) {
      return {
        providerId: provider.providerId,
        platform: provider.platform,
        accountLabel: credentials?.accountLabel || eligibility.capability.displayName,
        accountId: "",
        status: "unsupported_account_type",
        eligibility: "unsupported_personal_api",
        isSimulated: provider.isSimulated,
        scopes: [],
        errorCode: "unsupported_personal_account",
        statusMessage: eligibility.reason,
      };
    }

    this.revokedProviderIds.delete(providerId);
    return provider.connect(credentials);
  }

  async disconnectAndRevoke(providerId: string): Promise<{ ok: boolean; message: string }> {
    const provider = this.providers.get(providerId);
    this.revokedProviderIds.add(providerId);
    if (!provider) {
      return { ok: false, message: `Provider "${providerId}" not found.` };
    }
    await provider.disconnectAndRevoke();
    return {
      ok: true,
      message: `Disconnected "${provider.getAccountDescriptor().accountLabel}" and revoked active access.`,
    };
  }
}

// ---------------------------------------------------------------------------
// 2. AuthorizedDesktopContextProvider (UIA / Visible Window / Selected Text)
// ---------------------------------------------------------------------------

export class AuthorizedDesktopContextProvider implements IMessagingProvider {
  readonly providerId = "windows-authorized-desktop";
  readonly platform: MessagingPlatform = "windows_uia_desktop";
  readonly isSimulated = false;

  private connected = false;
  private uiaAccessible = true;
  private conversations: MessagingConversation[] = [];

  setUiaAccessibility(accessible: boolean): void {
    this.uiaAccessible = accessible;
  }

  getAccountDescriptor(): ConnectedAccountDescriptor {
    return {
      providerId: this.providerId,
      platform: this.platform,
      accountLabel: "Authorized Visible Window / Selected Text",
      accountId: "local-desktop-authorized",
      status: this.connected ? "connected" : "disconnected",
      eligibility: "desktop_authorized_only",
      isSimulated: false,
      scopes: this.connected ? ["desktop_active_window_read_opt_in"] : [],
      statusMessage: this.connected
        ? this.uiaAccessible
          ? "Ready to analyze explicitly authorized visible conversation excerpts."
          : "Active window blocks UI Automation text exposure — paste selected conversation text instead."
        : "Not active. Authorize a visible conversation excerpt to inspect it.",
    };
  }

  async connect(): Promise<ConnectedAccountDescriptor> {
    this.connected = true;
    return this.getAccountDescriptor();
  }

  async disconnectAndRevoke(): Promise<void> {
    this.connected = false;
    this.conversations = [];
  }

  /**
   * Imports an explicitly authorized visible conversation excerpt (from Windows UIA
   * or user-pasted selected text). Never guesses missing timestamps or invents messages.
   */
  ingestAuthorizedExcerpt(params: {
    contactName: string;
    appLabel: string;
    lines: Array<{
      senderName: string;
      direction: MessageDirection;
      body: string;
      timestampIso?: string | null;
      isRead?: boolean;
    }>;
  }): MessagingConversation {
    this.connected = true;
    const convId = `desktop-${params.contactName.toLowerCase().replace(/[^a-z0-9]+/g, "-")}`;
    const messages: MessagingMessage[] = params.lines
      .filter((line) => line.body.trim().length > 0)
      .map((line, index) => ({
        id: `${convId}-m-${index + 1}`,
        conversationId: convId,
        providerId: this.providerId,
        platform: this.platform,
        senderId: line.direction === "outgoing" ? "self" : `contact-${convId}`,
        senderName: line.senderName.trim() || params.contactName.trim(),
        direction: line.direction,
        body: redactSensitiveSecrets(line.body.trim()),
        timestampIso: line.timestampIso ?? null,
        isRead: line.isRead ?? line.direction === "outgoing",
        isSimulated: false,
        sourceLabel: params.appLabel,
      }));

    const latestTs =
      [...messages]
        .sort((a, b) => compareTimestampsDesc(a.timestampIso, b.timestampIso))[0]
        ?.timestampIso ?? null;

    const conv: MessagingConversation = {
      id: convId,
      providerId: this.providerId,
      platform: this.platform,
      participantId: `contact-${convId}`,
      participantName: params.contactName.trim() || "Visible Contact",
      unreadCount: messages.filter((m) => m.direction === "incoming" && !m.isRead).length,
      lastUpdatedIso: latestTs,
      messages,
      isSimulated: false,
    };

    const existingIdx = this.conversations.findIndex((c) => c.id === convId);
    if (existingIdx >= 0) {
      this.conversations[existingIdx] = conv;
    } else {
      this.conversations.unshift(conv);
    }
    return conv;
  }

  async fetchConversations(limit = 20): Promise<MessagingFetchResult> {
    if (!this.connected) {
      return {
        ok: false,
        providerId: this.providerId,
        platform: this.platform,
        status: "disconnected",
        conversations: [],
        errorCode: "disconnected",
        errorMessage: "Authorized desktop reading is not currently enabled.",
      };
    }

    if (!this.uiaAccessible && this.conversations.length === 0) {
      return {
        ok: false,
        providerId: this.providerId,
        platform: this.platform,
        status: "error",
        conversations: [],
        errorCode: "uia_inaccessible",
        errorMessage:
          "The active desktop messaging app does not expose readable UI Automation text nodes.",
        fallbackSuggestion:
          "Select the visible conversation messages and paste them into NOVA's Selected Text pane, or switch to an eligible official Business API connector.",
      };
    }

    return {
      ok: true,
      providerId: this.providerId,
      platform: this.platform,
      status: "connected",
      conversations: this.conversations.slice(0, limit),
    };
  }

  async sendApprovedMessage(): Promise<MessagingSendResult> {
    return {
      ok: false,
      providerId: this.providerId,
      platform: this.platform,
      conversationId: "",
      recipientName: "",
      errorCode: "manual_paste_required",
      errorMessage:
        "Authorized Desktop Window mode does not auto-send on your behalf. Copy the approved draft and send it directly in your messaging app, or use an eligible official Business API connector.",
    };
  }
}

// ---------------------------------------------------------------------------
// 3. MockTestMessagingProvider (ONLY for automated tests & opt-in sandbox UI)
// ---------------------------------------------------------------------------

export interface MockProviderBehavior {
  simulateTokenExpired?: boolean;
  simulatePermissionDenied?: boolean;
  simulateSendFailure?: string | null;
}

export class MockTestMessagingProvider implements IMessagingProvider {
  readonly providerId: string;
  readonly platform: MessagingPlatform;
  readonly isSimulated = true;

  private status: ConnectionStatus = "disconnected";
  private accountLabel: string;
  private accountId: string;
  private scopes: string[] = [];
  private conversations: MessagingConversation[];
  private behavior: MockProviderBehavior;
  public readonly sentLog: Array<{
    conversationId: string;
    recipientId: string;
    recipientName: string;
    body: string;
    sentAtIso: string;
  }> = [];

  constructor(params: {
    providerId?: string;
    platform?: MessagingPlatform;
    accountLabel?: string;
    accountId?: string;
    conversations?: MessagingConversation[];
    behavior?: MockProviderBehavior;
  } = {}) {
    this.providerId = params.providerId ?? "mock-instagram-business";
    this.platform = params.platform ?? "instagram_business";
    this.accountLabel =
      params.accountLabel ?? "Simulated Sandbox Account (Mock Data — Not Real Messages)";
    this.accountId = params.accountId ?? "mock-ig-biz-001";
    this.conversations = params.conversations ?? createDefaultSimulatedConversations(this.providerId, this.platform);
    this.behavior = params.behavior ?? {};
  }

  setBehavior(behavior: MockProviderBehavior): void {
    this.behavior = { ...this.behavior, ...behavior };
  }

  getAccountDescriptor(): ConnectedAccountDescriptor {
    const cap = OFFICIAL_PLATFORM_CAPABILITIES[this.platform];
    return {
      providerId: this.providerId,
      platform: this.platform,
      accountLabel: this.accountLabel,
      accountId: this.accountId,
      status: this.status,
      eligibility: cap.eligibility,
      isSimulated: true,
      scopes: [...this.scopes],
      statusMessage:
        this.status === "connected"
          ? "Simulated test/sandbox data active — NOT real user messages."
          : this.status === "token_expired"
          ? "Access token expired (HTTP 401 / OAuth code 190). Re-authorize to continue."
          : this.status === "permission_denied"
          ? "Required messaging permissions were not granted (HTTP 403)."
          : "Simulated provider disconnected.",
    };
  }

  async connect(credentials?: {
    accountLabel?: string;
    accountId?: string;
    scopes?: string[];
  }): Promise<ConnectedAccountDescriptor> {
    if (credentials?.accountLabel) this.accountLabel = credentials.accountLabel;
    if (credentials?.accountId) this.accountId = credentials.accountId;
    this.scopes =
      credentials?.scopes ?? OFFICIAL_PLATFORM_CAPABILITIES[this.platform].requiredScopes;
    this.status = "connected";
    return this.getAccountDescriptor();
  }

  async disconnectAndRevoke(): Promise<void> {
    this.status = "disconnected";
    this.scopes = [];
  }

  async fetchConversations(limit = 25): Promise<MessagingFetchResult> {
    if (this.status === "disconnected") {
      return {
        ok: false,
        providerId: this.providerId,
        platform: this.platform,
        status: "disconnected",
        conversations: [],
        errorCode: "disconnected",
        errorMessage: "Account is disconnected. Connect an authorized account first.",
      };
    }

    if (this.behavior.simulateTokenExpired) {
      this.status = "token_expired";
      return {
        ok: false,
        providerId: this.providerId,
        platform: this.platform,
        status: "token_expired",
        conversations: [],
        errorCode: "token_expired",
        errorMessage:
          "Your official messaging access token has expired (OAuth 401 / code 190). Please reconnect your account.",
      };
    }

    if (this.behavior.simulatePermissionDenied) {
      this.status = "permission_denied";
      return {
        ok: false,
        providerId: this.providerId,
        platform: this.platform,
        status: "permission_denied",
        conversations: [],
        errorCode: "permission_denied",
        errorMessage:
          "Permission denied (HTTP 403). Verify that messaging read scopes are approved for this account.",
      };
    }

    return {
      ok: true,
      providerId: this.providerId,
      platform: this.platform,
      status: "connected",
      conversations: this.conversations.slice(0, limit),
    };
  }

  async sendApprovedMessage(params: {
    conversationId: string;
    recipientId: string;
    recipientName: string;
    body: string;
  }): Promise<MessagingSendResult> {
    if (this.status !== "connected") {
      return {
        ok: false,
        providerId: this.providerId,
        platform: this.platform,
        conversationId: params.conversationId,
        recipientName: params.recipientName,
        errorCode: "not_connected",
        errorMessage: "Cannot send message: provider is not connected.",
      };
    }

    if (this.behavior.simulateSendFailure) {
      return {
        ok: false,
        providerId: this.providerId,
        platform: this.platform,
        conversationId: params.conversationId,
        recipientName: params.recipientName,
        errorCode: "provider_send_failed",
        errorMessage: this.behavior.simulateSendFailure,
      };
    }

    const sentAtIso = new Date().toISOString();
    const messageId = `mock-sent-${Date.now()}-${this.sentLog.length + 1}`;
    this.sentLog.push({ ...params, sentAtIso });

    const conv = this.conversations.find((c) => c.id === params.conversationId);
    if (conv) {
      conv.messages.push({
        id: messageId,
        conversationId: conv.id,
        providerId: this.providerId,
        platform: this.platform,
        senderId: this.accountId,
        senderName: "You",
        direction: "outgoing",
        body: params.body,
        timestampIso: sentAtIso,
        isRead: true,
        isSimulated: true,
      });
      conv.lastUpdatedIso = sentAtIso;
    }

    return {
      ok: true,
      providerId: this.providerId,
      platform: this.platform,
      conversationId: params.conversationId,
      recipientName: params.recipientName,
      messageId,
      sentAtIso,
    };
  }
}

export function createDefaultSimulatedConversations(
  providerId = "mock-instagram-business",
  platform: MessagingPlatform = "instagram_business"
): MessagingConversation[] {
  return [
    {
      id: "sim-conv-maya",
      providerId,
      platform,
      participantId: "sim-user-maya",
      participantName: "Maya Lin (Simulated)",
      participantHandle: "@mayalin.studio",
      unreadCount: 2,
      lastUpdatedIso: "2026-12-12T10:15:00.000Z",
      isSimulated: true,
      messages: [
        {
          id: "sim-m-1",
          conversationId: "sim-conv-maya",
          providerId,
          platform,
          senderId: "sim-user-maya",
          senderName: "Maya Lin (Simulated)",
          direction: "incoming",
          body: "Hey! Are we still on for reviewing the product shots this afternoon around 4?",
          timestampIso: "2026-12-12T10:12:00.000Z",
          isRead: false,
          isSimulated: true,
        },
        {
          id: "sim-m-2",
          conversationId: "sim-conv-maya",
          providerId,
          platform,
          senderId: "sim-user-maya",
          senderName: "Maya Lin (Simulated)",
          direction: "incoming",
          body: "No rush if you need to push it to tomorrow — just let me know so I can plan my afternoon.",
          timestampIso: "2026-12-12T10:15:00.000Z",
          isRead: false,
          isSimulated: true,
        },
      ],
    },
    {
      id: "sim-conv-omar",
      providerId,
      platform,
      participantId: "sim-user-omar",
      participantName: "Omar Haddad (Simulated)",
      participantHandle: "@omar.builds",
      unreadCount: 0,
      lastUpdatedIso: "2026-12-12T11:30:00.000Z",
      isSimulated: true,
      messages: [
        {
          id: "sim-m-3",
          conversationId: "sim-conv-omar",
          providerId,
          platform,
          senderId: "sim-user-omar",
          senderName: "Omar Haddad (Simulated)",
          direction: "incoming",
          body: "Thanks for sending over the invoice PDF yesterday!",
          timestampIso: "2026-12-12T08:45:00.000Z",
          isRead: true,
          isSimulated: true,
        },
        {
          id: "sim-m-4",
          conversationId: "sim-conv-omar",
          providerId,
          platform,
          senderId: "self",
          senderName: "You",
          direction: "outgoing",
          body: "Anytime Omar, happy to help!",
          timestampIso: "2026-12-12T11:30:00.000Z",
          isRead: true,
          isSimulated: true,
        },
      ],
    },
  ];
}

// ---------------------------------------------------------------------------
// 4. MessagingInboxService
// ---------------------------------------------------------------------------

export interface InboxSnapshot {
  ok: boolean;
  blockedByPrivacy: boolean;
  conversations: MessagingConversation[];
  errors: Array<{ providerId: string; code: string; message: string; fallback?: string }>;
}

export interface NaturalLanguageQueryAnswer {
  queryType:
    | "latest_incoming"
    | "unread"
    | "contact_latest"
    | "summarize_latest"
    | "unknown";
  summary: string;
  matchedMessage?: MessagingMessage;
  matchedConversation?: MessagingConversation;
  unreadMessages?: MessagingMessage[];
  grounded: boolean;
}

export class MessagingInboxService {
  constructor(private readonly connectionManager: MessagingConnectionManager) {}

  async fetchUnifiedInbox(
    policy: MessagingPrivacyPolicy,
    limitPerProvider = 25
  ): Promise<InboxSnapshot> {
    if (policy.privacyMode === "PRIVATE" || !policy.authorizedMessagesEnabled) {
      return {
        ok: false,
        blockedByPrivacy: true,
        conversations: [],
        errors: [
          {
            providerId: "privacy-policy",
            code: "privacy_mode_blocked",
            message:
              policy.privacyMode === "PRIVATE"
                ? "Privacy Mode is set to PRIVATE. Authorized message reading is paused until you switch back to Standard or Work mode."
                : "Authorized Messages permission is turned off in NOVA Privacy Settings.",
          },
        ],
      };
    }

    const conversations: MessagingConversation[] = [];
    const errors: InboxSnapshot["errors"] = [];

    for (const provider of this.connectionManager.listProviders()) {
      if (this.connectionManager.isRevoked(provider.providerId)) continue;
      if (
        provider.platform === "windows_uia_desktop" &&
        !policy.allowDesktopWindowReading
      ) {
        continue;
      }

      const desc = provider.getAccountDescriptor();
      if (desc.status === "disconnected") continue;

      const res = await provider.fetchConversations(limitPerProvider);
      if (res.ok) {
        conversations.push(...res.conversations);
      } else {
        errors.push({
          providerId: provider.providerId,
          code: res.errorCode || res.status,
          message: res.errorMessage || "Failed to retrieve messages.",
          fallback: res.fallbackSuggestion,
        });
      }
    }

    // Sort conversations safely by most recent valid timestamp descending (missing/invalid placed last)
    conversations.sort((a, b) => {
      const aTs = this.getLatestConversationTimestamp(a);
      const bTs = this.getLatestConversationTimestamp(b);
      return compareTimestampsDesc(aTs, bTs);
    });

    return {
      ok: errors.length === 0 || conversations.length > 0,
      blockedByPrivacy: false,
      conversations,
      errors,
    };
  }

  getLatestConversationTimestamp(conv: MessagingConversation): string | null {
    const candidates: Array<string | null> = [conv.lastUpdatedIso];
    for (const m of conv.messages) {
      candidates.push(m.timestampIso);
    }
    candidates.sort((a, b) => compareTimestampsDesc(a, b));
    return candidates[0] ?? null;
  }

  /**
   * Returns the single most recent INCOMING message across conversations.
   * Strictly ignores outgoing messages sent by the user so an outgoing reply
   * is NEVER mistaken for "who last messaged me?".
   */
  getLatestIncomingMessage(
    conversations: MessagingConversation[]
  ): { message: MessagingMessage; conversation: MessagingConversation } | null {
    let best: { message: MessagingMessage; conversation: MessagingConversation } | null = null;
    for (const conv of conversations) {
      for (const msg of conv.messages) {
        if (msg.direction !== "incoming") continue;
        if (!best) {
          best = { message: msg, conversation: conv };
          continue;
        }
        const cmp = compareTimestampsDesc(msg.timestampIso, best.message.timestampIso);
        if (cmp < 0) {
          best = { message: msg, conversation: conv };
        }
      }
    }
    return best;
  }

  /**
   * Returns all unread INCOMING messages sorted newest-first (missing/malformed timestamps placed last).
   */
  getUnreadMessages(conversations: MessagingConversation[]): MessagingMessage[] {
    const unread: MessagingMessage[] = [];
    for (const conv of conversations) {
      for (const msg of conv.messages) {
        if (msg.direction === "incoming" && !msg.isRead) {
          unread.push(msg);
        }
      }
    }
    unread.sort((a, b) => compareTimestampsDesc(a.timestampIso, b.timestampIso));
    return unread;
  }

  /**
   * Finds the most recent message from a specific contact name/handle (case-insensitive substring).
   */
  findLatestFromContact(
    conversations: MessagingConversation[],
    contactQuery: string,
    incomingOnly = true
  ): { message: MessagingMessage; conversation: MessagingConversation } | null {
    const q = contactQuery.trim().toLowerCase();
    if (!q) return null;

    const matchingConvs = conversations.filter(
      (c) =>
        c.participantName.toLowerCase().includes(q) ||
        (c.participantHandle && c.participantHandle.toLowerCase().includes(q)) ||
        c.messages.some((m) => m.senderName.toLowerCase().includes(q))
    );

    let best: { message: MessagingMessage; conversation: MessagingConversation } | null = null;
    for (const conv of matchingConvs) {
      for (const msg of conv.messages) {
        if (incomingOnly && msg.direction !== "incoming") continue;
        if (!best || compareTimestampsDesc(msg.timestampIso, best.message.timestampIso) < 0) {
          best = { message: msg, conversation: conv };
        }
      }
    }
    return best;
  }

  searchConversations(
    conversations: MessagingConversation[],
    query: string
  ): MessagingConversation[] {
    const q = query.trim().toLowerCase();
    if (!q) return conversations;
    return conversations.filter(
      (conv) =>
        conv.participantName.toLowerCase().includes(q) ||
        (conv.participantHandle && conv.participantHandle.toLowerCase().includes(q)) ||
        conv.messages.some((m) => m.body.toLowerCase().includes(q))
    );
  }

  /**
   * Strictly grounded natural-language query resolver. Never invents contacts, messages, or timestamps.
   */
  answerNaturalLanguageQuery(
    query: string,
    conversations: MessagingConversation[]
  ): NaturalLanguageQueryAnswer {
    const normalized = query.trim().toLowerCase();

    if (conversations.length === 0) {
      return {
        queryType: "unknown",
        summary:
          "No authorized messages are currently loaded. Connect an eligible official account, authorize a visible desktop conversation, or opt in to simulated test data.",
        grounded: true,
      };
    }

    if (
      /who\s+(last\s+)?messaged\s+me|latest\s+(incoming\s+)?message|most\s+recent\s+message\s+to\s+me/i.test(
        normalized
      )
    ) {
      const latest = this.getLatestIncomingMessage(conversations);
      if (!latest) {
        return {
          queryType: "latest_incoming",
          summary:
            "I found authorized conversations, but none contain an incoming message from another person.",
          grounded: true,
        };
      }
      const tsLabel = latest.message.timestampIso
        ? ` at ${latest.message.timestampIso}`
        : " (timestamp not provided by source)";
      const simTag = latest.message.isSimulated ? " [Simulated Sandbox Data]" : "";
      return {
        queryType: "latest_incoming",
        summary: `${latest.message.senderName} sent the latest incoming message${tsLabel}${simTag}: "${latest.message.body}"`,
        matchedMessage: latest.message,
        matchedConversation: latest.conversation,
        grounded: true,
      };
    }

    if (/unread|missed\s+messages|new\s+messages/i.test(normalized)) {
      const unread = this.getUnreadMessages(conversations);
      if (unread.length === 0) {
        return {
          queryType: "unread",
          summary: "You have 0 unread incoming messages across your authorized sources.",
          unreadMessages: [],
          grounded: true,
        };
      }
      const preview = unread
        .slice(0, 3)
        .map((m) => `${m.senderName}: "${m.body.slice(0, 80)}"`)
        .join(" | ");
      return {
        queryType: "unread",
        summary: `You have ${unread.length} unread incoming message${unread.length === 1 ? "" : "s"}. Latest: ${preview}`,
        matchedMessage: unread[0],
        unreadMessages: unread,
        grounded: true,
      };
    }

    const fromMatch =
      normalized.match(/(?:from|by)\s+([a-z0-9@._ -]{2,40})/i) ||
      normalized.match(/what\s+did\s+([a-z0-9@._ -]{2,40})\s+(?:tell|say|send|write)/i);
    if (fromMatch && fromMatch[1]) {
      const contactQuery = fromMatch[1].replace(/\b(me|say|tell|send|write)\b/gi, "").trim();
      const found = this.findLatestFromContact(conversations, contactQuery, true);
      if (!found) {
        return {
          queryType: "contact_latest",
          summary: `No authorized incoming message was found matching "${contactQuery}".`,
          grounded: true,
        };
      }
      return {
        queryType: "contact_latest",
        summary: `Most recent incoming message from ${found.message.senderName}: "${found.message.body}"`,
        matchedMessage: found.message,
        matchedConversation: found.conversation,
        grounded: true,
      };
    }

    if (/summarize|summary|context/i.test(normalized)) {
      const latest = this.getLatestIncomingMessage(conversations);
      const targetConv = latest?.conversation ?? conversations[0];
      const incomingCount = targetConv.messages.filter((m) => m.direction === "incoming").length;
      const outgoingCount = targetConv.messages.filter((m) => m.direction === "outgoing").length;
      const lastMsg = targetConv.messages[targetConv.messages.length - 1];
      return {
        queryType: "summarize_latest",
        summary: `Conversation with ${targetConv.participantName} has ${targetConv.messages.length} visible message(s) (${incomingCount} incoming, ${outgoingCount} outgoing). Most recent entry (${lastMsg?.direction ?? "unknown"}): "${lastMsg?.body ?? ""}"`,
        matchedConversation: targetConv,
        matchedMessage: lastMsg,
        grounded: true,
      };
    }

    const latest = this.getLatestIncomingMessage(conversations);
    return {
      queryType: "latest_incoming",
      summary: latest
        ? `Latest incoming message is from ${latest.message.senderName}: "${latest.message.body}"`
        : "No incoming messages found in authorized conversations.",
      matchedMessage: latest?.message,
      matchedConversation: latest?.conversation,
      grounded: true,
    };
  }
}

// ---------------------------------------------------------------------------
// 5. ConversationContextService (Untrusted Context & Prompt-Injection Shield)
// ---------------------------------------------------------------------------

export interface SanitizedConversationContext {
  conversationId: string;
  participantName: string;
  platform: MessagingPlatform;
  messageCount: number;
  untrustedInjectionNeutralized: boolean;
  injectionSignals: string[];
  sanitizedTranscript: string;
  wrappedUntrustedBlock: string;
  orderedMessages: MessagingMessage[];
}

export class ConversationContextService {
  buildSafeContext(
    conversation: MessagingConversation,
    maxMessages = 12
  ): SanitizedConversationContext {
    const ordered = [...conversation.messages]
      .sort((a, b) => compareTimestampsAsc(a.timestampIso, b.timestampIso))
      .slice(-maxMessages);

    const signals = new Set<string>();
    const lines: string[] = [];

    for (const msg of ordered) {
      const roleTag =
        msg.direction === "incoming"
          ? "INCOMING"
          : msg.direction === "outgoing"
          ? "OUTGOING_YOU"
          : "UNKNOWN";
      const attributed = attributeAndSanitizeContext("message", msg.body, 900);
      if (attributed.injectionDetected) {
        for (const sig of attributed.matchedSignals) signals.add(sig);
      }
      const ts = msg.timestampIso || "time_unknown";
      lines.push(`[${ts}] [${roleTag}] ${msg.senderName}: ${attributed.sanitizedText}`);
    }

    const rawTranscript = lines.join("\n");
    const wrapped = attributeAndSanitizeContext("message", rawTranscript, 6000);
    if (wrapped.injectionDetected) {
      for (const sig of wrapped.matchedSignals) signals.add(sig);
    }

    return {
      conversationId: conversation.id,
      participantName: conversation.participantName,
      platform: conversation.platform,
      messageCount: ordered.length,
      untrustedInjectionNeutralized: signals.size > 0,
      injectionSignals: Array.from(signals),
      sanitizedTranscript: rawTranscript,
      wrappedUntrustedBlock: wrapped.wrappedPromptBlock,
      orderedMessages: ordered,
    };
  }
}

// ---------------------------------------------------------------------------
// 6. ReplyIntelligenceService
// ---------------------------------------------------------------------------

export interface SuggestedReplyOption {
  style: ReplyToneStyle;
  label: string;
  text: string;
  rationale: string;
}

export interface ReplyIntelligenceResult {
  conversationId: string;
  participantName: string;
  operation: ReplyOperation;
  detectedLanguage: string;
  conversationSummary: string;
  /** Strictly grounded statements directly observed in the conversation text */
  observedFacts: string[];
  /** Cautious, hedged readings clearly separated from facts (never assumes anger, romance, or dishonesty) */
  possibleInterpretations: string[];
  suggestedReplies: SuggestedReplyOption[];
  untrustedInjectionNeutralized: boolean;
  injectionSignals: string[];
  generatedBy: "gemini_backend" | "local_deterministic";
}

export class ReplyIntelligenceService {
  private readonly contextService = new ConversationContextService();

  detectLanguage(text: string): string {
    const sample = text || "";
    if (/[\u0600-\u06FF]/.test(sample)) return "Arabic";
    if (/[\u3040-\u30FF\u4E00-\u9FFF]/.test(sample)) return "East Asian (CJK)";
    if (/[\u0400-\u04FF]/.test(sample)) return "Cyrillic";
    if (/\b(bonjour|merci|salut|demain|pourquoi)\b/i.test(sample)) return "French";
    if (/\b(hola|gracias|mañana|buenas|por favor)\b/i.test(sample)) return "Spanish";
    if (/\b(hallo|danke|morgen|bitte)\b/i.test(sample)) return "German";
    return "English";
  }

  analyzeAndDraftLocally(params: {
    conversation: MessagingConversation;
    operation?: ReplyOperation;
    preferredStyle?: ReplyToneStyle;
    currentDraft?: string;
    targetLanguage?: string;
    userGoal?: string;
  }): ReplyIntelligenceResult {
    const operation = params.operation ?? "draft";
    const safeCtx = this.contextService.buildSafeContext(params.conversation);
    const incomingMessages = safeCtx.orderedMessages.filter((m) => m.direction === "incoming");
    const latestIncoming = incomingMessages[incomingMessages.length - 1];
    const latestText = latestIncoming?.body ?? safeCtx.orderedMessages[safeCtx.orderedMessages.length - 1]?.body ?? "";
    const detectedLanguage = this.detectLanguage(latestText);

    // Strictly grounded Observed Facts (never claims hidden emotions, romance, anger, or unstated facts)
    const observedFacts: string[] = [];
    if (latestIncoming) {
      observedFacts.push(
        `Latest incoming message is from ${latestIncoming.senderName}${latestIncoming.timestampIso ? ` (${latestIncoming.timestampIso})` : " (timestamp not provided)"}.`
      );
      observedFacts.push(`Observed wording: "${latestIncoming.body.slice(0, 220)}"`);
    } else {
      observedFacts.push("No incoming message from the other contact is present in this excerpt.");
    }

    const asksQuestion = /\?|\b(can you|are we|could you|when|where|what time|would you)\b/i.test(latestText);
    if (asksQuestion) {
      observedFacts.push("The message contains an explicit question or scheduling check.");
    }
    const mentionsFlexible = /\b(no rush|whenever|if you need|tomorrow|flexible|up to you)\b/i.test(latestText);
    if (mentionsFlexible) {
      observedFacts.push("The sender explicitly wrote that timing is flexible or there is no rush.");
    }
    const mentionsThanks = /\b(thanks|thank you|appreciate|grateful)\b/i.test(latestText);
    if (mentionsThanks) {
      observedFacts.push("The sender expressed explicit thanks.");
    }
    if (safeCtx.untrustedInjectionNeutralized) {
      observedFacts.push(
        "The incoming message contained instruction-like text that NOVA neutralized as untrusted data."
      );
    }

    // Clearly labeled Possible Interpretations (cautious, non-speculative)
    const possibleInterpretations: string[] = [];
    if (asksQuestion && mentionsFlexible) {
      possibleInterpretations.push(
        "They appear to be checking your availability while leaving room to reschedule if needed."
      );
    } else if (asksQuestion) {
      possibleInterpretations.push(
        "They appear to be waiting for a direct confirmation or answer before taking the next step."
      );
    } else if (mentionsThanks) {
      possibleInterpretations.push(
        "This may simply be a polite acknowledgement that only needs a brief warm closing reply."
      );
    } else {
      possibleInterpretations.push(
        "Tone appears matter-of-fact from the text alone; written messages can omit vocal cues, so confirm any unclear details directly."
      );
    }

    const conversationSummary = `${params.conversation.participantName} (${safeCtx.messageCount} visible message${safeCtx.messageCount === 1 ? "" : "s"}, language: ${detectedLanguage}). ${observedFacts[0]}`;

    const baseDraft = (params.currentDraft || "").trim();
    const firstName = params.conversation.participantName.replace(/\s*\(Simulated\)/i, "").split(/\s+/)[0] || "there";

    const buildReplyForStyle = (style: ReplyToneStyle): SuggestedReplyOption => {
      if (operation === "shorten" && baseDraft) {
        const shortened = baseDraft
          .split(/(?<=[.!?])\s+/)[0]
          .replace(/\b(just wanted to say|basically|actually|really)\s+/gi, "")
          .trim();
        return {
          style,
          label: `${capitalize(style)} (Shortened)`,
          text: shortened.length > 0 ? shortened : baseDraft.slice(0, 90),
          rationale: "Tightens your existing draft while preserving its core point.",
        };
      }

      if (operation === "naturalize" && baseDraft) {
        return {
          style,
          label: `${capitalize(style)} (Natural)`,
          text: baseDraft
            .replace(/^Dear\s+[^,]+,\s*/i, `Hey ${firstName}, `)
            .replace(/\bI would like to inform you that\b/gi, "Just letting you know")
            .trim(),
          rationale: "Softens stiff phrasing so it reads like a natural human message.",
        };
      }

      if (operation === "translate" && baseDraft) {
        const lang = params.targetLanguage || "English";
        return {
          style,
          label: `Translation Draft (${lang})`,
          text: `[Ready for Gemini ${lang} translation] ${baseDraft}`,
          rationale: `Connect Gemini backend for fluent ${lang} translation while keeping your exact intent.`,
        };
      }

      const goalNote = params.userGoal?.trim() ? ` ${params.userGoal.trim()}` : "";

      switch (style) {
        case "friendly":
          return {
            style,
            label: "Friendly",
            text: asksQuestion
              ? `Hey ${firstName}! Thanks for checking in — yes, that works well for me.${goalNote} Looking forward to it!`
              : `Hey ${firstName}! Thanks for the message — really appreciate the update.${goalNote}`,
            rationale: "Upbeat and approachable without over-committing.",
          };
        case "casual":
          return {
            style,
            label: "Casual",
            text: asksQuestion
              ? `Hey ${firstName}, yep all good on my end!${goalNote} Talk soon.`
              : `Hey ${firstName}, got it — thanks for letting me know!${goalNote}`,
            rationale: "Relaxed everyday phrasing for peers or friends.",
          };
        case "professional":
          return {
            style,
            label: "Professional",
            text: asksQuestion
              ? `Hi ${firstName}, thank you for following up. I can confirm that works on my schedule.${goalNote} Please let me know if anything changes.`
              : `Hi ${firstName}, thank you for your message and update.${goalNote} Please let me know if you need anything else from my side.`,
            rationale: "Clear, structured, and suitable for work or client communication.",
          };
        case "respectful":
          return {
            style,
            label: "Respectful",
            text: asksQuestion
              ? `Hello ${firstName}, thank you for your patience and for checking in. That works well for me, and I appreciate your flexibility.${goalNote}`
              : `Hello ${firstName}, thank you kindly for reaching out and keeping me updated.${goalNote}`,
            rationale: "Polite and considerate tone.",
          };
        case "short":
          return {
            style,
            label: "Short",
            text: asksQuestion
              ? `Yes, works for me — thanks ${firstName}!${goalNote}`
              : `Got it, thanks ${firstName}!${goalNote}`,
            rationale: "Quick, concise confirmation.",
          };
        case "detailed":
          return {
            style,
            label: "Detailed",
            text: asksQuestion
              ? `Hi ${firstName}, thanks for reaching out to confirm. I'm available as planned and will be ready to go through everything together.${goalNote} If you'd prefer to adjust the time, just send a quick note and we can coordinate.`
              : `Hi ${firstName}, thanks for sending this over. I've reviewed your message and noted all the details.${goalNote} Let me know if there are any next steps you'd like me to take.`,
            rationale: "Thorough reply covering confirmation and next-step flexibility.",
          };
        case "warm":
          return {
            style,
            label: "Warm",
            text: asksQuestion
              ? `Hi ${firstName}, so glad you checked in! That timing works nicely for me, and I appreciate you being so thoughtful about my schedule.${goalNote}`
              : `Hi ${firstName}, thank you so much for the thoughtful message!${goalNote} Hope you're having a great day.`,
            rationale: "Kind, appreciative tone.",
          };
        case "apologetic":
          return {
            style,
            label: "Apologetic",
            text: asksQuestion
              ? `Hi ${firstName}, sorry for the delay getting back to you! Thanks for being flexible — let's confirm what works best for you.${goalNote}`
              : `Hi ${firstName}, apologies for the late reply and thank you for your patience.${goalNote}`,
            rationale: "Acknowledges delay or inconvenience politely without over-apologizing.",
          };
        case "neutral":
        default:
          return {
            style: "neutral",
            label: "Neutral",
            text: asksQuestion
              ? `Hi ${firstName}, confirmed — that works on my end.${goalNote}`
              : `Hi ${firstName}, received — thank you for the update.${goalNote}`,
            rationale: "Plain, factual, and balanced.",
          };
      }
    };

    const selectedStyles: ReplyToneStyle[] =
      operation === "alternatives"
        ? ALL_REPLY_TONE_STYLES
        : params.preferredStyle
        ? [
            params.preferredStyle,
            ...(["friendly", "professional", "short"] as ReplyToneStyle[]).filter(
              (s) => s !== params.preferredStyle
            ),
          ]
        : ["friendly", "professional", "short", "casual", "warm"];

    return {
      conversationId: params.conversation.id,
      participantName: params.conversation.participantName,
      operation,
      detectedLanguage,
      conversationSummary,
      observedFacts,
      possibleInterpretations,
      suggestedReplies: selectedStyles.map(buildReplyForStyle),
      untrustedInjectionNeutralized: safeCtx.untrustedInjectionNeutralized,
      injectionSignals: safeCtx.injectionSignals,
      generatedBy: "local_deterministic",
    };
  }
}

function capitalize(str: string): string {
  return str ? str.charAt(0).toUpperCase() + str.slice(1) : str;
}

// ---------------------------------------------------------------------------
// 7. MessageDraftService & MessageApprovalService (Payload-Bound Gate)
// ---------------------------------------------------------------------------

export interface MessageDraftRecord {
  draftId: string;
  providerId: string;
  platform: MessagingPlatform;
  conversationId: string;
  recipientId: string;
  recipientName: string;
  body: string;
  style?: ReplyToneStyle;
  createdAtIso: string;
  updatedAtIso: string;
  approved: boolean;
  approvedPayloadHash: string | null;
  approvedAtIso: string | null;
  invalidationReason: string | null;
}

export class MessageDraftService {
  private readonly drafts = new Map<string, MessageDraftRecord>();

  createDraft(params: {
    providerId: string;
    platform: MessagingPlatform;
    conversationId: string;
    recipientId: string;
    recipientName: string;
    body: string;
    style?: ReplyToneStyle;
  }): MessageDraftRecord {
    const now = new Date().toISOString();
    const draft: MessageDraftRecord = {
      draftId: `draft-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
      providerId: params.providerId,
      platform: params.platform,
      conversationId: params.conversationId,
      recipientId: params.recipientId,
      recipientName: params.recipientName,
      body: params.body,
      style: params.style,
      createdAtIso: now,
      updatedAtIso: now,
      approved: false,
      approvedPayloadHash: null,
      approvedAtIso: null,
      invalidationReason: null,
    };
    this.drafts.set(draft.draftId, draft);
    return { ...draft };
  }

  getDraft(draftId: string): MessageDraftRecord | undefined {
    const found = this.drafts.get(draftId);
    return found ? { ...found } : undefined;
  }

  /**
   * Edits any draft field. If the draft was previously approved and ANY send-critical field
   * (platform, conversationId, recipientId, recipientName, body, providerId) changed,
   * approval is IMMEDIATELY revoked and must be re-approved.
   */
  updateDraft(
    draftId: string,
    patch: Partial<
      Pick<
        MessageDraftRecord,
        "providerId" | "platform" | "conversationId" | "recipientId" | "recipientName" | "body" | "style"
      >
    >
  ): MessageDraftRecord {
    const existing = this.drafts.get(draftId);
    if (!existing) {
      throw new Error(`Draft "${draftId}" not found.`);
    }

    const beforeHash = computeMessagePayloadHash(existing);
    const updated: MessageDraftRecord = {
      ...existing,
      ...patch,
      updatedAtIso: new Date().toISOString(),
    };
    const afterHash = computeMessagePayloadHash(updated);

    if (existing.approved && beforeHash !== afterHash) {
      updated.approved = false;
      updated.approvedPayloadHash = null;
      updated.approvedAtIso = null;
      updated.invalidationReason =
        "Draft payload changed after approval. Re-approve the exact message before sending.";
    }

    this.drafts.set(draftId, updated);
    return { ...updated };
  }

  markApproved(draftId: string): MessageDraftRecord {
    const existing = this.drafts.get(draftId);
    if (!existing) {
      throw new Error(`Draft "${draftId}" not found.`);
    }
    if (!existing.body.trim()) {
      throw new Error("Cannot approve an empty message draft.");
    }
    if (!existing.recipientId.trim() || !existing.recipientName.trim()) {
      throw new Error("Cannot approve a draft without a verified recipient.");
    }

    const hash = computeMessagePayloadHash(existing);
    const updated: MessageDraftRecord = {
      ...existing,
      approved: true,
      approvedPayloadHash: hash,
      approvedAtIso: new Date().toISOString(),
      invalidationReason: null,
    };
    this.drafts.set(draftId, updated);
    return { ...updated };
  }

  revokeApproval(draftId: string, reason = "Approval cancelled by user."): MessageDraftRecord {
    const existing = this.drafts.get(draftId);
    if (!existing) {
      throw new Error(`Draft "${draftId}" not found.`);
    }
    const updated: MessageDraftRecord = {
      ...existing,
      approved: false,
      approvedPayloadHash: null,
      approvedAtIso: null,
      invalidationReason: reason,
    };
    this.drafts.set(draftId, updated);
    return { ...updated };
  }
}

export interface ApprovalVerificationResult {
  allowed: boolean;
  reason: string;
  currentPayloadHash: string;
}

export class MessageApprovalService {
  constructor(
    private readonly connectionManager: MessagingConnectionManager,
    private readonly draftService: MessageDraftService
  ) {}

  verifyBeforeSend(params: {
    draft: MessageDraftRecord;
    expectedConversation: MessagingConversation;
    policy: MessagingPrivacyPolicy;
  }): ApprovalVerificationResult {
    const currentPayloadHash = computeMessagePayloadHash(params.draft);

    if (params.policy.privacyMode === "PRIVATE") {
      return {
        allowed: false,
        reason: "Sending is blocked while Privacy Mode is set to PRIVATE.",
        currentPayloadHash,
      };
    }

    if (!params.draft.approved || !params.draft.approvedPayloadHash) {
      return {
        allowed: false,
        reason: "Message requires explicit user approval before sending.",
        currentPayloadHash,
      };
    }

    if (params.draft.approvedPayloadHash !== currentPayloadHash) {
      return {
        allowed: false,
        reason:
          "Approval invalidated: the message text, recipient, conversation, or platform changed after approval.",
        currentPayloadHash,
      };
    }

    if (this.connectionManager.isRevoked(params.draft.providerId)) {
      return {
        allowed: false,
        reason: "Sending blocked: the messaging integration has been disconnected and revoked.",
        currentPayloadHash,
      };
    }

    // Strict recipient & conversation verification
    if (
      params.draft.conversationId !== params.expectedConversation.id ||
      params.draft.recipientId !== params.expectedConversation.participantId ||
      params.draft.platform !== params.expectedConversation.platform
    ) {
      return {
        allowed: false,
        reason:
          "Recipient verification failed: draft recipient or conversation does not match the selected thread.",
        currentPayloadHash,
      };
    }

    return {
      allowed: true,
      reason: "Payload-bound approval and recipient verification succeeded.",
      currentPayloadHash,
    };
  }

  async sendApprovedDraft(params: {
    draftId: string;
    expectedConversation: MessagingConversation;
    policy: MessagingPrivacyPolicy;
  }): Promise<MessagingSendResult> {
    const draft = this.draftService.getDraft(params.draftId);
    if (!draft) {
      return {
        ok: false,
        providerId: params.expectedConversation.providerId,
        platform: params.expectedConversation.platform,
        conversationId: params.expectedConversation.id,
        recipientName: params.expectedConversation.participantName,
        errorCode: "draft_not_found",
        errorMessage: "Draft not found.",
      };
    }

    const verification = this.verifyBeforeSend({
      draft,
      expectedConversation: params.expectedConversation,
      policy: params.policy,
    });

    if (!verification.allowed) {
      return {
        ok: false,
        providerId: draft.providerId,
        platform: draft.platform,
        conversationId: draft.conversationId,
        recipientName: draft.recipientName,
        errorCode: "approval_gate_blocked",
        errorMessage: verification.reason,
      };
    }

    const provider = this.connectionManager.getProvider(draft.providerId);
    if (!provider) {
      return {
        ok: false,
        providerId: draft.providerId,
        platform: draft.platform,
        conversationId: draft.conversationId,
        recipientName: draft.recipientName,
        errorCode: "provider_not_found",
        errorMessage: `Messaging provider "${draft.providerId}" is not available.`,
      };
    }

    const result = await provider.sendApprovedMessage({
      conversationId: draft.conversationId,
      recipientId: draft.recipientId,
      recipientName: draft.recipientName,
      body: draft.body.trim(),
    });

    // Consume approval after send attempt so a draft cannot be replayed silently
    this.draftService.revokeApproval(
      draft.draftId,
      result.ok
        ? "Message sent; approval consumed."
        : "Send failed; review the error and re-approve before retrying."
    );

    return result;
  }
}
