import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  AlertTriangle,
  Check,
  CheckCircle2,
  Copy,
  Inbox,
  Link2,
  Lock,
  MessageSquare,
  RefreshCw,
  Search,
  Send,
  Shield,
  ShieldAlert,
  Sparkles,
  Unlink,
  UserCheck,
} from "lucide-react";
import type { PrivacyOperatingMode } from "../utils/novaPhase3Engine";
import {
  ALL_REPLY_TONE_STYLES,
  AuthorizedDesktopContextProvider,
  DEFAULT_MESSAGING_PRIVACY_POLICY,
  MessageApprovalService,
  MessageDraftService,
  MessagingConnectionManager,
  MessagingInboxService,
  MockTestMessagingProvider,
  OFFICIAL_PLATFORM_CAPABILITIES,
  ReplyIntelligenceService,
  computeMessagePayloadHash,
  type MessageDraftRecord,
  type MessagingConversation,
  type MessagingPlatform,
  type MessagingPrivacyPolicy,
  type NaturalLanguageQueryAnswer,
  type ReplyIntelligenceResult,
  type ReplyOperation,
  type ReplyToneStyle,
} from "../utils/novaMessagingIntelligence";

interface ServerConnectorState {
  providerId: string;
  platform: MessagingPlatform;
  accountLabel: string;
  accountId: string;
  configured: boolean;
  revoked: boolean;
  status: string;
  eligibility: string;
  isSimulated: boolean;
  scopes: string[];
  statusMessage: string;
}

export interface NovaMessagingCenterProps {
  privacyMode: PrivacyOperatingMode;
  authorizedMessagesEnabled: boolean;
}

const STYLE_LABELS: Record<ReplyToneStyle, string> = {
  friendly: "Friendly",
  casual: "Casual",
  professional: "Professional",
  respectful: "Respectful",
  short: "Short",
  detailed: "Detailed",
  warm: "Warm",
  apologetic: "Apologetic",
  neutral: "Neutral",
};

const QUICK_ASK_PROMPTS = [
  "Who last messaged me?",
  "Show my latest unread messages",
  "Summarize my latest conversation",
];

export const NovaMessagingCenter: React.FC<NovaMessagingCenterProps> = ({
  privacyMode,
  authorizedMessagesEnabled,
}) => {
  // Modular client-side services (in-memory only by default — zero permanent message retention)
  const servicesRef = useRef<{
    connectionManager: MessagingConnectionManager;
    inboxService: MessagingInboxService;
    replyService: ReplyIntelligenceService;
    draftService: MessageDraftService;
    approvalService: MessageApprovalService;
    desktopProvider: AuthorizedDesktopContextProvider;
    sandboxProvider: MockTestMessagingProvider;
  } | null>(null);

  if (!servicesRef.current) {
    const connectionManager = new MessagingConnectionManager();
    const desktopProvider = new AuthorizedDesktopContextProvider();
    const sandboxProvider = new MockTestMessagingProvider({
      providerId: "sandbox-mock-instagram-business",
      platform: "instagram_business",
      accountLabel: "Simulated Sandbox (Mock Data — Not Real Messages)",
    });
    connectionManager.registerProvider(desktopProvider);
    connectionManager.registerProvider(sandboxProvider);
    const draftService = new MessageDraftService();
    const inboxService = new MessagingInboxService(connectionManager);
    const replyService = new ReplyIntelligenceService();
    const approvalService = new MessageApprovalService(connectionManager, draftService);
    servicesRef.current = {
      connectionManager,
      inboxService,
      replyService,
      draftService,
      approvalService,
      desktopProvider,
      sandboxProvider,
    };
  }

  const [connectors, setConnectors] = useState<ServerConnectorState[]>([]);
  const [conversations, setConversations] = useState<MessagingConversation[]>([]);
  const [inboxErrors, setInboxErrors] = useState<Array<{ providerId: string; code: string; message: string }>>([]);
  const [honestyNotice, setHonestyNotice] = useState<string | null>(null);
  const [loadingInbox, setLoadingInbox] = useState(false);

  // Opt-in simulated sandbox data (OFF by default; explicitly labeled when enabled)
  const [sandboxEnabled, setSandboxEnabled] = useState(false);

  // Section B/C filters & NL Ask bar
  const [inboxFilter, setInboxFilter] = useState<"all" | "unread">("all");
  const [searchQuery, setSearchQuery] = useState("");
  const [askInput, setAskInput] = useState("");
  const [askAnswer, setAskAnswer] = useState<NaturalLanguageQueryAnswer | null>(null);

  // Section D: Selected conversation + Authorized Desktop / Selected Text input
  const [selectedConvId, setSelectedConvId] = useState<string | null>(null);
  const [desktopContact, setDesktopContact] = useState("");
  const [desktopAppLabel, setDesktopAppLabel] = useState("Instagram Web / WhatsApp Desktop (Authorized Selection)");
  const [desktopPastedText, setDesktopPastedText] = useState("");
  const [showDesktopImport, setShowDesktopImport] = useState(false);

  // Section E/F: AI Reply Intelligence
  const [preferredStyle, setPreferredStyle] = useState<ReplyToneStyle>("friendly");
  const [targetLanguage, setTargetLanguage] = useState("Spanish");
  const [userGoal, setUserGoal] = useState("");
  const [aiResult, setAiResult] = useState<ReplyIntelligenceResult | null>(null);
  const [aiModelLabel, setAiModelLabel] = useState<string | null>(null);
  const [analyzing, setAnalyzing] = useState(false);

  // Section G/H: Draft Editor + Payload-Bound Approval & Send
  const [activeDraft, setActiveDraft] = useState<MessageDraftRecord | null>(null);
  const [sendFeedback, setSendFeedback] = useState<{ ok: boolean; text: string } | null>(null);
  const [sending, setSending] = useState(false);
  const [copiedFeedback, setCopiedFeedback] = useState(false);

  // Section I: Integration permissions & ephemeral storage controls
  const [allowDesktopReading, setAllowDesktopReading] = useState(true);
  const [retentionHours, setRetentionHours] = useState(0); // 0 = ephemeral in-memory only
  const [personalCheckMessage, setPersonalCheckMessage] = useState<string | null>(null);

  const policy: MessagingPrivacyPolicy = useMemo(
    () => ({
      ...DEFAULT_MESSAGING_PRIVACY_POLICY,
      privacyMode,
      authorizedMessagesEnabled,
      persistHistoryByDefault: false,
      retentionHours,
      allowDesktopWindowReading: allowDesktopReading,
    }),
    [privacyMode, authorizedMessagesEnabled, retentionHours, allowDesktopReading]
  );

  const fetchProvidersAndInbox = useCallback(async () => {
    const svc = servicesRef.current;
    if (!svc) return;
    setLoadingInbox(true);
    setInboxErrors([]);

    try {
      const provRes = await fetch("/api/messaging/providers");
      if (provRes.ok) {
        const provData = (await provRes.json()) as { connectors?: ServerConnectorState[] };
        if (Array.isArray(provData.connectors)) {
          setConnectors(provData.connectors);
        }
      }

      if (privacyMode === "PRIVATE" || !authorizedMessagesEnabled) {
        setConversations([]);
        setInboxErrors([
          {
            providerId: "privacy-policy",
            code: "privacy_mode_blocked",
            message:
              privacyMode === "PRIVATE"
                ? "Privacy Mode is PRIVATE. Authorized message reading and sending are paused."
                : "Authorized Messages permission is disabled in NOVA Privacy settings.",
          },
        ]);
        setHonestyNotice(null);
        return;
      }

      // Fetch any real official server connectors
      let serverConvs: MessagingConversation[] = [];
      let serverErrs: Array<{ providerId: string; code: string; message: string }> = [];
      let notice: string | null = null;

      try {
        const inboxRes = await fetch("/api/messaging/inbox", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            privacyMode,
            authorizedMessagesEnabled,
          }),
        });
        const inboxData = (await inboxRes.json()) as {
          conversations?: MessagingConversation[];
          errors?: Array<{ providerId: string; code: string; message: string }>;
          honestyNotice?: string | null;
        };
        serverConvs = Array.isArray(inboxData.conversations) ? inboxData.conversations : [];
        serverErrs = Array.isArray(inboxData.errors) ? inboxData.errors : [];
        notice = inboxData.honestyNotice ?? null;
      } catch {
        serverErrs = [
          {
            providerId: "server-inbox",
            code: "network_error",
            message: "Unable to reach the local NOVA messaging backend.",
          },
        ];
      }

      // Merge local authorized desktop excerpts + opt-in simulated sandbox if enabled
      const localSnap = await svc.inboxService.fetchUnifiedInbox(policy, 25);
      const merged = [...serverConvs, ...localSnap.conversations];
      setConversations(merged);
      setInboxErrors([...serverErrs, ...localSnap.errors]);
      setHonestyNotice(merged.length === 0 ? notice : null);

      if (merged.length > 0 && !merged.some((c) => c.id === selectedConvId)) {
        setSelectedConvId(merged[0].id);
      }
    } finally {
      setLoadingInbox(false);
    }
  }, [privacyMode, authorizedMessagesEnabled, policy, selectedConvId]);

  useEffect(() => {
    void fetchProvidersAndInbox();
  }, [fetchProvidersAndInbox, sandboxEnabled]);

  const handleToggleSandbox = async () => {
    const svc = servicesRef.current;
    if (!svc) return;
    if (!sandboxEnabled) {
      await svc.connectionManager.connectProvider(svc.sandboxProvider.providerId);
      setSandboxEnabled(true);
    } else {
      await svc.connectionManager.disconnectAndRevoke(svc.sandboxProvider.providerId);
      setSandboxEnabled(false);
      if (selectedConvId?.startsWith("sim-")) {
        setSelectedConvId(null);
        setActiveDraft(null);
        setAiResult(null);
      }
    }
  };

  const handleDisconnectServerProvider = async (providerId: string) => {
    await fetch("/api/messaging/disconnect", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ providerId }),
    });
    await fetchProvidersAndInbox();
  };

  const handleReconnectServerProvider = async (providerId: string) => {
    await fetch("/api/messaging/reconnect", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ providerId }),
    });
    await fetchProvidersAndInbox();
  };

  const handleCheckPersonalEligibility = (platform: MessagingPlatform) => {
    const svc = servicesRef.current;
    if (!svc) return;
    const check = svc.connectionManager.validatePlatformEligibility(platform);
    setPersonalCheckMessage(check.reason);
  };

  const handleImportAuthorizedExcerpt = async () => {
    const svc = servicesRef.current;
    if (!svc || !desktopPastedText.trim()) return;
    if (privacyMode === "PRIVATE") return;

    const contactName = desktopContact.trim() || "Visible Contact";
    const rawLines = desktopPastedText
      .split(/\r?\n/)
      .map((l) => l.trim())
      .filter(Boolean);

    const parsedLines = rawLines.map((line) => {
      const youMatch = line.match(/^(?:you|me)\s*:\s*(.+)$/i);
      if (youMatch) {
        return {
          senderName: "You",
          direction: "outgoing" as const,
          body: youMatch[1].trim(),
          timestampIso: null,
          isRead: true,
        };
      }
      const namedMatch = line.match(/^([^:]{1,36})\s*:\s*(.+)$/);
      if (namedMatch) {
        return {
          senderName: namedMatch[1].trim(),
          direction: "incoming" as const,
          body: namedMatch[2].trim(),
          timestampIso: null,
          isRead: false,
        };
      }
      return {
        senderName: contactName,
        direction: "incoming" as const,
        body: line,
        timestampIso: null,
        isRead: false,
      };
    });

    await svc.connectionManager.connectProvider(svc.desktopProvider.providerId);
    const conv = svc.desktopProvider.ingestAuthorizedExcerpt({
      contactName,
      appLabel: desktopAppLabel,
      lines: parsedLines,
    });
    setDesktopPastedText("");
    setShowDesktopImport(false);
    setSelectedConvId(conv.id);
    await fetchProvidersAndInbox();
  };

  const selectedConversation = useMemo(
    () => conversations.find((c) => c.id === selectedConvId) ?? conversations[0] ?? null,
    [conversations, selectedConvId]
  );

  const latestIncoming = useMemo(() => {
    const svc = servicesRef.current;
    return svc ? svc.inboxService.getLatestIncomingMessage(conversations) : null;
  }, [conversations]);

  const unreadMessages = useMemo(() => {
    const svc = servicesRef.current;
    return svc ? svc.inboxService.getUnreadMessages(conversations) : [];
  }, [conversations]);

  const filteredConversations = useMemo(() => {
    const svc = servicesRef.current;
    if (!svc) return conversations;
    const searched = svc.inboxService.searchConversations(conversations, searchQuery);
    if (inboxFilter === "unread") {
      return searched.filter((c) => c.messages.some((m) => m.direction === "incoming" && !m.isRead));
    }
    return searched;
  }, [conversations, searchQuery, inboxFilter]);

  const handleAskNova = (promptOverride?: string) => {
    const svc = servicesRef.current;
    const q = (promptOverride ?? askInput).trim();
    if (!svc || !q) return;
    setAskInput(q);
    const ans = svc.inboxService.answerNaturalLanguageQuery(q, conversations);
    setAskAnswer(ans);
    if (ans.matchedConversation) {
      setSelectedConvId(ans.matchedConversation.id);
    }
  };

  const handleRunReplyIntelligence = async (operation: ReplyOperation) => {
    const svc = servicesRef.current;
    if (!svc || !selectedConversation) return;
    setAnalyzing(true);
    setSendFeedback(null);

    try {
      const res = await fetch("/api/messaging/reply-intelligence", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          conversation: selectedConversation,
          operation,
          preferredStyle,
          currentDraft: activeDraft?.body ?? "",
          targetLanguage,
          userGoal,
        }),
      });
      if (res.ok) {
        const data = (await res.json()) as ReplyIntelligenceResult & { modelUsed?: string };
        setAiResult(data);
        setAiModelLabel(data.modelUsed ?? data.generatedBy);
        if (data.suggestedReplies?.[0]) {
          stageDraftText(data.suggestedReplies[0].text, data.suggestedReplies[0].style);
        }
        return;
      }
    } catch {
      // Fall back cleanly to deterministic local analyzer
    } finally {
      setAnalyzing(false);
    }

    const fallback = svc.replyService.analyzeAndDraftLocally({
      conversation: selectedConversation,
      operation,
      preferredStyle,
      currentDraft: activeDraft?.body ?? "",
      targetLanguage,
      userGoal,
    });
    setAiResult(fallback);
    setAiModelLabel("local_deterministic");
    if (fallback.suggestedReplies[0]) {
      stageDraftText(fallback.suggestedReplies[0].text, fallback.suggestedReplies[0].style);
    }
  };

  const stageDraftText = (text: string, style?: ReplyToneStyle) => {
    const svc = servicesRef.current;
    if (!svc || !selectedConversation) return;
    setSendFeedback(null);
    if (activeDraft && activeDraft.conversationId === selectedConversation.id) {
      const updated = svc.draftService.updateDraft(activeDraft.draftId, {
        body: text,
        style,
      });
      setActiveDraft(updated);
    } else {
      const created = svc.draftService.createDraft({
        providerId: selectedConversation.providerId,
        platform: selectedConversation.platform,
        conversationId: selectedConversation.id,
        recipientId: selectedConversation.participantId,
        recipientName: selectedConversation.participantName,
        body: text,
        style,
      });
      setActiveDraft(created);
    }
  };

  const handleEditDraftBody = (body: string) => {
    const svc = servicesRef.current;
    if (!svc || !selectedConversation) return;
    setSendFeedback(null);
    if (!activeDraft || activeDraft.conversationId !== selectedConversation.id) {
      const created = svc.draftService.createDraft({
        providerId: selectedConversation.providerId,
        platform: selectedConversation.platform,
        conversationId: selectedConversation.id,
        recipientId: selectedConversation.participantId,
        recipientName: selectedConversation.participantName,
        body,
      });
      setActiveDraft(created);
    } else {
      setActiveDraft(svc.draftService.updateDraft(activeDraft.draftId, { body }));
    }
  };

  const handleEditDraftRecipient = (recipientName: string) => {
    const svc = servicesRef.current;
    if (!svc || !activeDraft) return;
    setSendFeedback(null);
    setActiveDraft(svc.draftService.updateDraft(activeDraft.draftId, { recipientName }));
  };

  const handleApproveDraft = () => {
    const svc = servicesRef.current;
    if (!svc || !activeDraft) return;
    try {
      const approved = svc.draftService.markApproved(activeDraft.draftId);
      setActiveDraft(approved);
      setSendFeedback(null);
    } catch (err: unknown) {
      setSendFeedback({
        ok: false,
        text: err instanceof Error ? err.message : "Could not approve draft.",
      });
    }
  };

  const handleCancelApproval = () => {
    const svc = servicesRef.current;
    if (!svc || !activeDraft) return;
    setActiveDraft(svc.draftService.revokeApproval(activeDraft.draftId));
    setSendFeedback(null);
  };

  const handleConfirmSend = async () => {
    const svc = servicesRef.current;
    if (!svc || !activeDraft || !selectedConversation) return;

    const check = svc.approvalService.verifyBeforeSend({
      draft: activeDraft,
      expectedConversation: selectedConversation,
      policy,
    });
    if (!check.allowed) {
      setSendFeedback({ ok: false, text: check.reason });
      return;
    }

    setSending(true);
    setSendFeedback(null);
    try {
      // Route simulated or desktop drafts through the local approval gate; route official server connectors through /api/messaging/send
      if (
        selectedConversation.isSimulated ||
        selectedConversation.platform === "windows_uia_desktop"
      ) {
        const res = await svc.approvalService.sendApprovedDraft({
          draftId: activeDraft.draftId,
          expectedConversation: selectedConversation,
          policy,
        });
        setActiveDraft(svc.draftService.getDraft(activeDraft.draftId) ?? null);
        if (res.ok) {
          setSendFeedback({
            ok: true,
            text: selectedConversation.isSimulated
              ? `Simulated sandbox delivery recorded to ${res.recipientName} (Mock only — no real external DM sent).`
              : `Sent to ${res.recipientName} (${res.messageId}).`,
          });
          await fetchProvidersAndInbox();
        } else {
          setSendFeedback({ ok: false, text: res.errorMessage || "Send failed." });
        }
      } else {
        const resp = await fetch("/api/messaging/send", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            providerId: activeDraft.providerId,
            platform: activeDraft.platform,
            conversationId: activeDraft.conversationId,
            recipientId: activeDraft.recipientId,
            recipientName: activeDraft.recipientName,
            body: activeDraft.body,
            approved: activeDraft.approved,
            approvedPayloadHash: activeDraft.approvedPayloadHash,
            privacyMode,
          }),
        });
        const data = (await resp.json()) as { ok?: boolean; errorMessage?: string; messageId?: string };
        setActiveDraft(
          svc.draftService.revokeApproval(
            activeDraft.draftId,
            data.ok ? "Message sent; approval consumed." : "Send failed; re-approve before retrying."
          )
        );
        if (data.ok) {
          setSendFeedback({
            ok: true,
            text: `Delivered via official API to ${activeDraft.recipientName} (ID: ${data.messageId ?? "confirmed"}).`,
          });
          await fetchProvidersAndInbox();
        } else {
          setSendFeedback({
            ok: false,
            text: data.errorMessage || "Official messaging API declined delivery.",
          });
        }
      }
    } finally {
      setSending(false);
    }
  };

  const handleCopyDraft = async () => {
    if (!activeDraft?.body.trim()) return;
    try {
      await navigator.clipboard.writeText(activeDraft.body.trim());
      setCopiedFeedback(true);
      setTimeout(() => setCopiedFeedback(false), 1800);
    } catch {
      // Clipboard unavailable in restricted iframe
    }
  };

  const currentPayloadHash = useMemo(() => {
    if (!activeDraft) return null;
    return computeMessagePayloadHash(activeDraft);
  }, [activeDraft]);

  return (
    <div className="space-y-5">
      {/* Header & Environment Boundary Banner */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
        <div>
          <div className="flex items-center gap-2">
            <MessageSquare className="w-4 h-4 text-sky-400" />
            <h2 className="text-base font-semibold text-white">
              NOVA Messaging Center (v4.2.0)
            </h2>
          </div>
          <p className="text-xs text-slate-400 mt-1">
            Official Meta API connectors (Instagram Professional, Facebook Page, WhatsApp Cloud) + Authorized Visible Window assistant. Never requests passwords; never invents contacts or messages.
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={() => void fetchProvidersAndInbox()}
            disabled={loadingInbox}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs bg-white/5 hover:bg-white/10 text-slate-200 border border-white/10 disabled:opacity-50"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${loadingInbox ? "animate-spin" : ""}`} />
            Refresh Inbox
          </button>
          <button
            type="button"
            onClick={() => setShowDesktopImport((v) => !v)}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs bg-sky-500/15 hover:bg-sky-500/25 text-sky-200 border border-sky-400/30"
          >
            <Inbox className="w-3.5 h-3.5" />
            Authorize Visible Text
          </button>
          <button
            type="button"
            onClick={() => void handleToggleSandbox()}
            className={`inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs border transition-colors ${
              sandboxEnabled
                ? "bg-amber-500/20 text-amber-200 border-amber-400/40"
                : "bg-white/5 hover:bg-white/10 text-slate-300 border-white/10"
            }`}
          >
            <Sparkles className="w-3.5 h-3.5" />
            {sandboxEnabled ? "Disable Mock Sandbox" : "Load Mock Sandbox (Test Only)"}
          </button>
        </div>
      </div>

      {/* Privacy Mode Warning */}
      {(privacyMode === "PRIVATE" || !authorizedMessagesEnabled) && (
        <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-400/30 flex items-start gap-2.5 text-xs text-rose-200">
          <ShieldAlert className="w-4 h-4 shrink-0 mt-0.5 text-rose-400" />
          <div>
            <span className="font-medium">Messaging Access Paused: </span>
            {privacyMode === "PRIVATE"
              ? "Privacy Mode is set to PRIVATE. Switch to Standard or Work mode to read authorized conversations or approve replies."
              : "Authorized Messages permission is turned off in NOVA Privacy Settings."}
          </div>
        </div>
      )}

      {/* A. Connected Accounts & Official Platform Limitations */}
      <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex items-center gap-2">
            <Link2 className="w-4 h-4 text-sky-400" />
            <h3 className="text-sm font-medium text-white">A. Connected Accounts & Official API Eligibility</h3>
          </div>
          <span className="text-[11px] font-mono text-slate-400">
            Web Simulator · Official Server OAuth Tokens + Authorized Selection
          </span>
        </div>

        <div className="grid grid-cols-1 md:grid-cols-3 gap-2.5">
          {connectors.map((conn) => (
            <div
              key={conn.providerId}
              className="p-3 rounded-md bg-[#0B0E14] border border-white/10 flex flex-col justify-between gap-2"
            >
              <div className="space-y-1">
                <div className="flex items-center justify-between gap-2">
                  <span className="text-xs font-medium text-slate-100">{conn.accountLabel}</span>
                  <span
                    className={`text-[10px] font-mono uppercase px-1.5 py-0.5 rounded ${
                      conn.status === "connected"
                        ? "bg-emerald-500/15 text-emerald-300 border border-emerald-400/30"
                        : "bg-slate-800 text-slate-400 border border-white/10"
                    }`}
                  >
                    {conn.status}
                  </span>
                </div>
                <p className="text-[11px] text-slate-400 leading-relaxed">{conn.statusMessage}</p>
              </div>
              <div className="flex items-center justify-between pt-1 border-t border-white/5">
                <span className="text-[10px] font-mono text-slate-500">
                  {conn.scopes.slice(0, 1).join(", ")}
                </span>
                {conn.configured && !conn.revoked ? (
                  <button
                    type="button"
                    onClick={() => void handleDisconnectServerProvider(conn.providerId)}
                    className="inline-flex items-center gap-1 text-[11px] text-rose-300 hover:text-rose-200"
                  >
                    <Unlink className="w-3 h-3" />
                    Disconnect & Revoke
                  </button>
                ) : conn.configured && conn.revoked ? (
                  <button
                    type="button"
                    onClick={() => void handleReconnectServerProvider(conn.providerId)}
                    className="text-[11px] text-sky-300 hover:text-sky-200"
                  >
                    Re-enable Session
                  </button>
                ) : (
                  <span className="text-[10px] text-slate-500">Server env required</span>
                )}
              </div>
            </div>
          ))}
        </div>

        {/* Honest Personal Account Eligibility Checker */}
        <div className="p-3 rounded-md bg-[#0B0E14] border border-amber-400/20 space-y-2 text-xs">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span className="text-amber-200 font-medium">
              Personal Instagram / WhatsApp / Messenger API Boundary
            </span>
            <div className="flex flex-wrap gap-1.5">
              {(["instagram_personal", "whatsapp_personal", "messenger_personal"] as MessagingPlatform[]).map(
                (plat) => (
                  <button
                    key={plat}
                    type="button"
                    onClick={() => handleCheckPersonalEligibility(plat)}
                    className="px-2 py-0.5 rounded bg-white/5 hover:bg-white/10 text-[11px] text-slate-300 border border-white/10"
                  >
                    Check {OFFICIAL_PLATFORM_CAPABILITIES[plat].displayName.split(" ")[0]} Personal
                  </button>
                )
              )}
            </div>
          </div>
          <p className="text-[11px] text-slate-400">
            {personalCheckMessage ||
              "Meta does NOT offer an official DM API for personal Instagram, personal WhatsApp, or personal Facebook accounts. NOVA refuses password scraping and instead supports eligible Professional/Business APIs or authorized visible-window / selected-text assistance."}
          </p>
        </div>
      </div>

      {/* Optional Authorized Visible Window / Selected Text Importer */}
      {showDesktopImport && (
        <div className="p-4 rounded-lg bg-[#111622] border border-sky-400/30 space-y-3">
          <div className="flex items-center justify-between">
            <h3 className="text-sm font-medium text-white">
              Authorize Visible Conversation Excerpt (Selected Text / Desktop Helper)
            </h3>
            <button
              type="button"
              onClick={() => setShowDesktopImport(false)}
              className="text-xs text-slate-400 hover:text-slate-200"
            >
              Close
            </button>
          </div>
          <p className="text-xs text-slate-400">
            In native WindowsNotch / WindowsNotchPro, NOVA reads the authorized visible window via Windows UI Automation when permitted. In the browser Web Simulator, paste your selected lines below (prefix your own lines with <span className="font-mono text-slate-300">You:</span> to separate outgoing from incoming messages).
          </p>
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
            <input
              value={desktopContact}
              onChange={(e) => setDesktopContact(e.target.value)}
              placeholder="Contact name (e.g. Alex Rivera)"
              className="bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
            />
            <input
              value={desktopAppLabel}
              onChange={(e) => setDesktopAppLabel(e.target.value)}
              placeholder="Source app label"
              className="bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
            />
          </div>
          <textarea
            value={desktopPastedText}
            onChange={(e) => setDesktopPastedText(e.target.value)}
            rows={4}
            placeholder={"Alex: Hey, did you get a chance to review the deck?\nYou: Looking at it right now.\nAlex: Awesome, let me know if 3pm works to chat."}
            className="w-full bg-[#0B0E14] border border-white/15 rounded-md p-2.5 text-xs text-slate-100"
          />
          <div className="flex justify-end">
            <button
              type="button"
              disabled={!desktopPastedText.trim() || privacyMode === "PRIVATE"}
              onClick={() => void handleImportAuthorizedExcerpt()}
              className="px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 disabled:opacity-40"
            >
              Load Authorized Excerpt (In-Memory Only)
            </button>
          </div>
        </div>
      )}

      {/* B. Ask NOVA About Your Messages + Latest Incoming Summary */}
      <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h3 className="text-sm font-medium text-white">
            B. Ask NOVA & Latest Incoming Message
          </h3>
          {latestIncoming ? (
            <span className="text-[11px] font-mono text-emerald-300">
              Latest incoming: {latestIncoming.message.senderName}
              {latestIncoming.message.isSimulated ? " (SIMULATED)" : ""}
            </span>
          ) : (
            <span className="text-[11px] font-mono text-slate-500">
              No incoming messages loaded
            </span>
          )}
        </div>

        <div className="flex flex-col sm:flex-row gap-2">
          <input
            value={askInput}
            onChange={(e) => setAskInput(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === "Enter") handleAskNova();
            }}
            placeholder='Ask e.g. "Who last messaged me?" or "Find the most recent message from Maya"'
            className="flex-1 bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
          />
          <button
            type="button"
            onClick={() => handleAskNova()}
            className="px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 shrink-0"
          >
            Ask NOVA
          </button>
        </div>

        <div className="flex flex-wrap gap-1.5">
          {QUICK_ASK_PROMPTS.map((q) => (
            <button
              key={q}
              type="button"
              onClick={() => handleAskNova(q)}
              className="px-2.5 py-1 rounded bg-white/5 hover:bg-white/10 text-[11px] text-slate-300 border border-white/10"
            >
              {q}
            </button>
          ))}
        </div>

        {askAnswer && (
          <div className="p-3 rounded-md bg-[#0B0E14] border border-sky-400/25 text-xs text-slate-200">
            <span className="font-mono text-[10px] uppercase text-sky-300 mr-2">
              Grounded Answer:
            </span>
            {askAnswer.summary}
          </div>
        )}

        {honestyNotice && (
          <div className="p-2.5 rounded-md bg-[#0B0E14] border border-white/10 text-[11px] text-slate-400">
            {honestyNotice}
          </div>
        )}

        {inboxErrors.length > 0 && (
          <div className="space-y-1">
            {inboxErrors.map((err, i) => (
              <div
                key={`${err.providerId}-${i}`}
                className="p-2.5 rounded-md bg-amber-500/10 border border-amber-400/25 text-xs text-amber-200 flex items-start gap-2"
              >
                <AlertTriangle className="w-3.5 h-3.5 shrink-0 mt-0.5 text-amber-400" />
                <span>
                  <span className="font-mono text-[11px] mr-1.5">[{err.code}]</span>
                  {err.message}
                </span>
              </div>
            ))}
          </div>
        )}
      </div>

      {/* Main Split: C. Unread / Inbox List + D. Conversation Preview */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-4">
        {/* C. Unread & Conversations List */}
        <div className="lg:col-span-5 p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
          <div className="flex items-center justify-between gap-2">
            <h3 className="text-sm font-medium text-white">C. Inbox & Unread Messages</h3>
            <div className="flex rounded-md overflow-hidden border border-white/10 text-[11px]">
              <button
                type="button"
                onClick={() => setInboxFilter("all")}
                className={`px-2.5 py-1 ${
                  inboxFilter === "all" ? "bg-sky-500/25 text-sky-200" : "bg-[#0B0E14] text-slate-400"
                }`}
              >
                All ({conversations.length})
              </button>
              <button
                type="button"
                onClick={() => setInboxFilter("unread")}
                className={`px-2.5 py-1 ${
                  inboxFilter === "unread" ? "bg-sky-500/25 text-sky-200" : "bg-[#0B0E14] text-slate-400"
                }`}
              >
                Unread ({unreadMessages.length})
              </button>
            </div>
          </div>

          <div className="relative">
            <Search className="w-3.5 h-3.5 text-slate-500 absolute left-2.5 top-2" />
            <input
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder="Search contact or message text..."
              className="w-full bg-[#0B0E14] border border-white/15 rounded-md pl-8 pr-2.5 py-1.5 text-xs text-slate-100"
            />
          </div>

          <div className="space-y-2 max-h-80 overflow-y-auto pr-0.5">
            {filteredConversations.length === 0 ? (
              <div className="p-4 rounded-md bg-[#0B0E14] border border-white/5 text-center text-xs text-slate-400 space-y-1.5">
                <p>No authorized conversations match this view.</p>
                <p className="text-[11px] text-slate-500">
                  Configure an official Business API connector, click &quot;Authorize Visible Text&quot;, or opt into the clearly labeled Mock Sandbox.
                </p>
              </div>
            ) : (
              filteredConversations.map((conv) => {
                const lastIncomingInConv = [...conv.messages]
                  .reverse()
                  .find((m) => m.direction === "incoming");
                const previewMsg = lastIncomingInConv ?? conv.messages[conv.messages.length - 1];
                const isSelected = selectedConversation?.id === conv.id;
                return (
                  <button
                    key={conv.id}
                    type="button"
                    onClick={() => {
                      setSelectedConvId(conv.id);
                      setAiResult(null);
                      setActiveDraft(null);
                      setSendFeedback(null);
                    }}
                    className={`w-full text-left p-3 rounded-md border transition-colors ${
                      isSelected
                        ? "bg-sky-500/15 border-sky-400/40"
                        : "bg-[#0B0E14] border-white/10 hover:border-white/20"
                    }`}
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="text-xs font-medium text-white truncate">
                        {conv.participantName}
                      </span>
                      <div className="flex items-center gap-1.5 shrink-0">
                        {conv.isSimulated && (
                          <span className="text-[10px] font-mono px-1.5 py-0.5 rounded bg-amber-500/15 text-amber-300 border border-amber-400/30">
                            MOCK
                          </span>
                        )}
                        {conv.unreadCount > 0 && (
                          <span className="text-[10px] font-mono px-1.5 py-0.5 rounded bg-sky-500/25 text-sky-200">
                            {conv.unreadCount} unread
                          </span>
                        )}
                      </div>
                    </div>
                    <div className="text-[10px] font-mono text-slate-500 mt-0.5">
                      {OFFICIAL_PLATFORM_CAPABILITIES[conv.platform]?.displayName ?? conv.platform}
                    </div>
                    {previewMsg && (
                      <p className="text-xs text-slate-300 mt-1 line-clamp-2">
                        <span className="text-slate-500 mr-1">
                          {previewMsg.direction === "outgoing" ? "You:" : `${previewMsg.senderName}:`}
                        </span>
                        {previewMsg.body}
                      </p>
                    )}
                  </button>
                );
              })
            )}
          </div>
        </div>

        {/* D. Conversation Preview */}
        <div className="lg:col-span-7 p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
          <div className="flex items-center justify-between gap-2">
            <div>
              <h3 className="text-sm font-medium text-white">
                D. Conversation Context Preview
              </h3>
              {selectedConversation && (
                <p className="text-[11px] text-slate-400">
                  {selectedConversation.participantName}
                  {selectedConversation.participantHandle
                    ? ` (${selectedConversation.participantHandle})`
                    : ""}{" "}
                  · {selectedConversation.messages.length} visible message(s)
                  {selectedConversation.isSimulated ? " · SIMULATED MOCK DATA" : ""}
                </p>
              )}
            </div>
            {selectedConversation && (
              <button
                type="button"
                disabled={analyzing}
                onClick={() => void handleRunReplyIntelligence("explain")}
                className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-medium bg-sky-500/20 text-sky-200 border border-sky-400/35 disabled:opacity-50"
              >
                <Sparkles className="w-3.5 h-3.5" />
                {analyzing ? "Analyzing..." : "Explain & Suggest Replies"}
              </button>
            )}
          </div>

          {!selectedConversation ? (
            <div className="p-6 rounded-md bg-[#0B0E14] border border-white/5 text-center text-xs text-slate-400">
              Select a conversation on the left to inspect its real message context before drafting a reply.
            </div>
          ) : (
            <div className="space-y-2 max-h-72 overflow-y-auto p-3 rounded-md bg-[#0B0E14] border border-white/10">
              {selectedConversation.messages.map((msg) => (
                <div
                  key={msg.id}
                  className={`p-2.5 rounded-md border text-xs ${
                    msg.direction === "outgoing"
                      ? "bg-sky-500/10 border-sky-400/25 ml-6"
                      : "bg-white/[0.03] border-white/10 mr-6"
                  }`}
                >
                  <div className="flex items-center justify-between gap-2 mb-1">
                    <span className="font-medium text-slate-200">
                      {msg.senderName}
                      <span className="ml-1.5 text-[10px] font-mono uppercase text-slate-400">
                        [{msg.direction}]
                      </span>
                    </span>
                    <span className="text-[10px] font-mono text-slate-500">
                      {msg.timestampIso || "time not provided"}
                    </span>
                  </div>
                  <p className="text-slate-200 leading-relaxed whitespace-pre-wrap">{msg.body}</p>
                </div>
              ))}
            </div>
          )}
        </div>
      </div>

      {/* E. AI Message Explanation & F. Suggested Replies */}
      {selectedConversation && (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
          {/* E. AI Message Explanation */}
          <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
            <div className="flex items-center justify-between gap-2">
              <h3 className="text-sm font-medium text-white">
                E. Message Meaning & Tone Analysis
              </h3>
              {aiModelLabel && (
                <span className="text-[10px] font-mono text-slate-400">
                  Engine: {aiModelLabel}
                </span>
              )}
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
              <input
                value={userGoal}
                onChange={(e) => setUserGoal(e.target.value)}
                placeholder="Optional reply goal (e.g. reschedule to 5pm)"
                className="bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100"
              />
              <input
                value={targetLanguage}
                onChange={(e) => setTargetLanguage(e.target.value)}
                placeholder="Translate target language (e.g. French)"
                className="bg-[#0B0E14] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100"
              />
            </div>

            <div className="flex flex-wrap gap-1.5">
              {(
                [
                  ["explain", "Explain"],
                  ["summarize", "Summarize"],
                  ["draft", "Draft Reply"],
                  ["shorten", "Shorten Draft"],
                  ["naturalize", "Make Natural"],
                  ["change_tone", "Change Tone"],
                  ["translate", `Translate (${targetLanguage || "EN"})`],
                  ["alternatives", "All 9 Styles"],
                ] as Array<[ReplyOperation, string]>
              ).map(([op, label]) => (
                <button
                  key={op}
                  type="button"
                  disabled={analyzing}
                  onClick={() => void handleRunReplyIntelligence(op)}
                  className="px-2.5 py-1 rounded bg-white/5 hover:bg-white/10 text-[11px] text-slate-200 border border-white/10 disabled:opacity-40"
                >
                  {label}
                </button>
              ))}
            </div>

            {aiResult ? (
              <div className="space-y-2.5 text-xs">
                {aiResult.untrustedInjectionNeutralized && (
                  <div className="p-2 rounded bg-amber-500/10 border border-amber-400/30 text-amber-200 text-[11px]">
                    Prompt-injection defense triggered: suspicious instruction-like text inside the incoming message was isolated as untrusted data only.
                  </div>
                )}

                <div className="p-2.5 rounded bg-[#0B0E14] border border-white/10">
                  <div className="text-[10px] font-mono uppercase text-slate-400">
                    Summary · Detected Language: {aiResult.detectedLanguage}
                  </div>
                  <p className="text-slate-200 mt-1">{aiResult.conversationSummary}</p>
                </div>

                <div className="p-2.5 rounded bg-[#0B0E14] border border-emerald-400/20">
                  <div className="text-[10px] font-mono uppercase text-emerald-300">
                    Observed Facts (Directly in Message)
                  </div>
                  <ul className="list-disc list-inside text-slate-200 mt-1 space-y-1">
                    {aiResult.observedFacts.map((fact, idx) => (
                      <li key={idx}>{fact}</li>
                    ))}
                  </ul>
                </div>

                <div className="p-2.5 rounded bg-[#0B0E14] border border-sky-400/20">
                  <div className="text-[10px] font-mono uppercase text-sky-300">
                    Possible Interpretations (Cautious — Not Certainty)
                  </div>
                  <ul className="list-disc list-inside text-slate-300 mt-1 space-y-1">
                    {aiResult.possibleInterpretations.map((interp, idx) => (
                      <li key={idx}>{interp}</li>
                    ))}
                  </ul>
                </div>
              </div>
            ) : (
              <div className="p-4 rounded-md bg-[#0B0E14] border border-white/5 text-xs text-slate-400">
                Click &quot;Explain&quot; or &quot;Draft Reply&quot; to inspect Observed Facts separately from Possible Interpretations and generate tailored replies.
              </div>
            )}
          </div>

          {/* F. Suggested Replies (All 9 Tone Styles) */}
          <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
            <div className="flex items-center justify-between gap-2">
              <h3 className="text-sm font-medium text-white">F. Suggested Replies (9 Styles)</h3>
              <select
                value={preferredStyle}
                onChange={(e) => setPreferredStyle(e.target.value as ReplyToneStyle)}
                aria-label="Preferred reply tone"
                className="bg-[#0B0E14] border border-white/15 rounded-md px-2 py-1 text-xs text-slate-100"
              >
                {ALL_REPLY_TONE_STYLES.map((style) => (
                  <option key={style} value={style}>
                    {STYLE_LABELS[style]}
                  </option>
                ))}
              </select>
            </div>

            {aiResult && aiResult.suggestedReplies.length > 0 ? (
              <div className="space-y-2 max-h-80 overflow-y-auto pr-0.5">
                {aiResult.suggestedReplies.map((opt, idx) => (
                  <div
                    key={`${opt.style}-${idx}`}
                    className="p-3 rounded-md bg-[#0B0E14] border border-white/10 space-y-1.5"
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="text-[11px] font-mono uppercase text-sky-300">
                        {opt.label}
                      </span>
                      <button
                        type="button"
                        onClick={() => stageDraftText(opt.text, opt.style)}
                        className="px-2 py-0.5 rounded text-[11px] bg-sky-500/20 hover:bg-sky-500/30 text-sky-200 border border-sky-400/30"
                      >
                        Use in Draft Editor
                      </button>
                    </div>
                    <p className="text-xs text-slate-100">{opt.text}</p>
                    <p className="text-[11px] text-slate-400">{opt.rationale}</p>
                  </div>
                ))}
              </div>
            ) : (
              <div className="p-4 rounded-md bg-[#0B0E14] border border-white/5 text-xs text-slate-400">
                Choose a tone style above and click &quot;Draft Reply&quot; or &quot;All 9 Styles&quot; to generate options you can edit before approving.
              </div>
            )}
          </div>
        </div>
      )}

      {/* G. Draft Editor & H. Payload-Bound Approval & Send Controls */}
      {selectedConversation && (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
          {/* G. Draft Editor */}
          <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-medium text-white">G. Draft Editor</h3>
              <button
                type="button"
                disabled={!activeDraft?.body.trim()}
                onClick={() => void handleCopyDraft()}
                className="inline-flex items-center gap-1 px-2.5 py-1 rounded text-[11px] bg-white/5 hover:bg-white/10 text-slate-200 border border-white/10 disabled:opacity-40"
              >
                <Copy className="w-3 h-3" />
                {copiedFeedback ? "Copied!" : "Copy Draft"}
              </button>
            </div>

            <div className="space-y-2">
              <label className="block text-[11px] text-slate-400">
                Verified Recipient (editing invalidates prior approval)
              </label>
              <input
                value={activeDraft?.recipientName ?? selectedConversation.participantName}
                onChange={(e) => handleEditDraftRecipient(e.target.value)}
                className="w-full bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
              />
              <label className="block text-[11px] text-slate-400">
                Reply Message Body
              </label>
              <textarea
                value={activeDraft?.body ?? ""}
                onChange={(e) => handleEditDraftBody(e.target.value)}
                rows={4}
                placeholder="Select a suggested reply above or type your reply draft here..."
                className="w-full bg-[#0B0E14] border border-white/15 rounded-md p-2.5 text-xs text-slate-100"
              />
            </div>

            {activeDraft?.invalidationReason && (
              <div className="p-2.5 rounded-md bg-amber-500/10 border border-amber-400/30 text-xs text-amber-200">
                {activeDraft.invalidationReason}
              </div>
            )}
          </div>

          {/* H. Approval & Send Controls */}
          <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
            <div className="flex items-center justify-between">
              <h3 className="text-sm font-medium text-white">
                H. Payload-Bound Approval & Send Gate
              </h3>
              <Lock className="w-4 h-4 text-amber-400" />
            </div>
            <p className="text-xs text-slate-400">
              NOVA never sends messages automatically. Verify the exact platform, conversation, recipient, and wording below. Any edit immediately revokes approval.
            </p>

            <div className="p-3 rounded-md bg-[#0B0E14] border border-white/10 text-xs space-y-1">
              <div>
                <span className="font-mono text-slate-400">PLATFORM: </span>
                <span className="text-slate-100">
                  {OFFICIAL_PLATFORM_CAPABILITIES[selectedConversation.platform]?.displayName ??
                    selectedConversation.platform}
                </span>
              </div>
              <div>
                <span className="font-mono text-slate-400">RECIPIENT: </span>
                <span className="text-slate-100">
                  {activeDraft?.recipientName ?? selectedConversation.participantName}
                </span>
              </div>
              <div>
                <span className="font-mono text-slate-400">CONVERSATION ID: </span>
                <span className="text-slate-300 font-mono text-[11px]">
                  {selectedConversation.id}
                </span>
              </div>
              <div>
                <span className="font-mono text-slate-400">PAYLOAD HASH: </span>
                <span className="text-amber-300 font-mono text-[11px]">
                  {currentPayloadHash ?? "no draft yet"}
                </span>
              </div>
              <div>
                <span className="font-mono text-slate-400">STATUS: </span>
                <span
                  className={`font-mono text-[11px] uppercase ${
                    activeDraft?.approved ? "text-emerald-300" : "text-amber-300"
                  }`}
                >
                  {activeDraft?.approved ? "APPROVED (EXACT MATCH)" : "UNAPPROVED DRAFT"}
                </span>
              </div>
            </div>

            <div className="flex flex-wrap gap-2">
              {!activeDraft?.approved ? (
                <button
                  type="button"
                  disabled={!activeDraft?.body.trim() || privacyMode === "PRIVATE"}
                  onClick={handleApproveDraft}
                  className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-medium bg-amber-500/20 text-amber-200 border border-amber-400/35 disabled:opacity-40"
                >
                  <UserCheck className="w-3.5 h-3.5" />
                  Approve Exact Recipient & Text
                </button>
              ) : (
                <>
                  <button
                    type="button"
                    disabled={sending || privacyMode === "PRIVATE"}
                    onClick={() => void handleConfirmSend()}
                    className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-medium bg-emerald-500/20 text-emerald-200 border border-emerald-400/35 disabled:opacity-40"
                  >
                    <Send className="w-3.5 h-3.5" />
                    {sending ? "Sending..." : "Confirm & Send Approved Message"}
                  </button>
                  <button
                    type="button"
                    onClick={handleCancelApproval}
                    className="px-3 py-1.5 rounded-md text-xs bg-white/5 text-slate-300 border border-white/10"
                  >
                    Revoke Approval
                  </button>
                </>
              )}
            </div>

            {sendFeedback && (
              <div
                className={`p-2.5 rounded-md text-xs flex items-start gap-2 border ${
                  sendFeedback.ok
                    ? "bg-emerald-500/10 border-emerald-400/30 text-emerald-200"
                    : "bg-rose-500/10 border-rose-400/30 text-rose-200"
                }`}
              >
                {sendFeedback.ok ? (
                  <CheckCircle2 className="w-4 h-4 shrink-0 mt-0.5 text-emerald-400" />
                ) : (
                  <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5 text-rose-400" />
                )}
                <span>{sendFeedback.text}</span>
              </div>
            )}
          </div>
        </div>
      )}

      {/* I. Integration Permissions & Privacy Controls */}
      <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2.5">
        <div className="flex items-center gap-2">
          <Shield className="w-4 h-4 text-emerald-400" />
          <h3 className="text-sm font-medium text-white">
            I. Messaging Permissions & Privacy Safeguards
          </h3>
        </div>
        <div className="grid grid-cols-1 md:grid-cols-3 gap-3 text-xs">
          <div className="p-2.5 rounded bg-[#0B0E14] border border-white/10 space-y-1">
            <div className="font-medium text-slate-200 flex items-center gap-1.5">
              <Check className="w-3.5 h-3.5 text-emerald-400" />
              Zero Password Collection
            </div>
            <p className="text-[11px] text-slate-400">
              Official OAuth tokens live strictly in server secrets or Windows DPAPI — never browser password inputs.
            </p>
          </div>
          <div className="p-2.5 rounded bg-[#0B0E14] border border-white/10 space-y-1">
            <div className="flex items-center justify-between">
              <span className="font-medium text-slate-200">Desktop Window Reading</span>
              <input
                type="checkbox"
                checked={allowDesktopReading}
                onChange={(e) => setAllowDesktopReading(e.target.checked)}
                aria-label="Allow authorized desktop window reading"
              />
            </div>
            <p className="text-[11px] text-slate-400">
              Only reads explicitly authorized visible chat windows or selected text; paused automatically in PRIVATE mode.
            </p>
          </div>
          <div className="p-2.5 rounded bg-[#0B0E14] border border-white/10 space-y-1">
            <div className="flex items-center justify-between gap-2">
              <span className="font-medium text-slate-200">History Retention</span>
              <select
                value={retentionHours}
                onChange={(e) => setRetentionHours(Number(e.target.value))}
                aria-label="Message history retention"
                className="bg-[#111622] border border-white/15 rounded px-1.5 py-0.5 text-[11px] text-slate-200"
              >
                <option value={0}>0h (Ephemeral Only — Default)</option>
                <option value={24}>24h (Session Opt-in)</option>
              </select>
            </div>
            <p className="text-[11px] text-slate-400">
              Message history is never permanently written to disk by default.
            </p>
          </div>
        </div>
      </div>
    </div>
  );
};
