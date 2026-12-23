import React, { useRef, useState } from "react";
import {
  Check,
  ChevronDown,
  ChevronRight,
  Copy,
  FileText,
  Loader2,
  Mic,
  MicOff,
  Paperclip,
  RotateCcw,
  Send,
  Sparkles,
  Square,
  Trash2,
} from "lucide-react";
import { NovaOrb, type NovaOrbState } from "./nova-ui/NovaOrb";
import { NovaEyes, type NovaEyeState } from "./nova-ui/NovaEyes";
import { NovaEmptyState, NovaSectionHeader, NovaSurface } from "./nova-ui/NovaPrimitives";
import type { AdaptiveWorkspaceRecommendation } from "../utils/novaCoreArchitecture";
import type {
  AiProviderDescriptor,
  AiProviderId,
  PrivacyControlState,
  UserProvidedDocument,
} from "../utils/novaPhase3Engine";

export interface NovaWorkspaceMessage {
  id: string;
  role: "user" | "assistant";
  text: string;
  timestamp: string;
  providerLabel?: string;
  model?: string;
  cancelled?: boolean;
}

interface NovaAiWorkspaceViewProps {
  messages: NovaWorkspaceMessage[];
  interactionState: NovaOrbState;
  eyeState?: NovaEyeState;
  reducedMotion?: boolean;
  voiceActive: boolean;
  liveUserCaption: string;
  liveAssistantCaption: string;
  aiBusy: boolean;
  activeProvider: AiProviderId;
  activeModel: string;
  providers: AiProviderDescriptor[];
  privacyState: PrivacyControlState;
  adaptiveRecommendation: AdaptiveWorkspaceRecommendation;
  userDocuments: UserProvidedDocument[];
  onSubmitPrompt: (prompt: string) => void;
  onCancelPrompt: () => void;
  onToggleVoice: () => void;
  onAddDocument: (doc: UserProvidedDocument) => void;
  onRemoveDocument?: (id: string) => void;
  onOpenProviders: () => void;
}

const MAX_ATTACHED_TEXT_CHARS = 12_000;

function renderSafeFormattedText(text: string): React.ReactNode {
  const segments = text.split(/(```[\s\S]*?```)/g);
  return segments.map((seg, idx) => {
    if (seg.startsWith("```") && seg.endsWith("```") && seg.length >= 6) {
      const inner = seg.slice(3, -3);
      const newlineIdx = inner.indexOf("\n");
      const lang = newlineIdx > 0 && newlineIdx < 24 ? inner.slice(0, newlineIdx).trim() : "";
      const code = newlineIdx > 0 && newlineIdx < 24 ? inner.slice(newlineIdx + 1) : inner;
      return (
        <div
          key={`code-${idx}`}
          className="my-2 rounded-lg bg-[#05070b] border border-white/[0.1] overflow-hidden"
        >
          {lang && (
            <div className="px-3 py-1 border-b border-white/[0.08] text-[10px] font-mono text-slate-400">
              {lang}
            </div>
          )}
          <pre className="p-3 overflow-x-auto text-[11.5px] font-mono leading-relaxed text-sky-100">
            <code>{code}</code>
          </pre>
        </div>
      );
    }

    const inlineParts = seg.split(/(`[^`\n]+`)/g);
    return (
      <span key={`txt-${idx}`} className="whitespace-pre-wrap">
        {inlineParts.map((part, pIdx) => {
          if (part.startsWith("`") && part.endsWith("`") && part.length >= 2) {
            return (
              <code
                key={`ic-${pIdx}`}
                className="px-1 py-0.5 rounded bg-white/[0.08] font-mono text-[11px] text-sky-200"
              >
                {part.slice(1, -1)}
              </code>
            );
          }
          return <React.Fragment key={`t-${pIdx}`}>{part}</React.Fragment>;
        })}
      </span>
    );
  });
}

export const NovaAiWorkspaceView: React.FC<NovaAiWorkspaceViewProps> = ({
  messages,
  interactionState,
  eyeState,
  reducedMotion = false,
  voiceActive,
  liveUserCaption,
  liveAssistantCaption,
  aiBusy,
  activeProvider,
  activeModel,
  providers,
  privacyState,
  adaptiveRecommendation,
  userDocuments,
  onSubmitPrompt,
  onCancelPrompt,
  onToggleVoice,
  onAddDocument,
  onRemoveDocument,
  onOpenProviders,
}) => {
  const [draft, setDraft] = useState("");
  const [attachError, setAttachError] = useState<string | null>(null);
  const [copiedId, setCopiedId] = useState<string | null>(null);
  const [expandedDetailsId, setExpandedDetailsId] = useState<string | null>(null);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const resolvedEyeState: NovaEyeState =
    eyeState ??
    (interactionState === "speaking"
      ? "responding"
      : interactionState);

  const activeProviderMeta = providers.find((p) => p.id === activeProvider) ?? providers[0];

  const suggestionsByMode: Record<string, string[]> = {
    coding: [
      "Inspect my active code context and identify potential bugs",
      "Prepare my development environment",
      "Summarize attached documents into engineering action items",
    ],
    communication: [
      "Who last messaged me?",
      "Summarize my latest unread conversation",
      "Draft a concise professional reply",
    ],
    study: [
      "Summarize the attached study notes into key concepts",
      "Create a 25-minute structured study checklist",
      "Review my upcoming tasks and prioritize",
    ],
    focus: [
      "Review my due to-dos in 2 concise bullets",
      "Keep distractions minimal and hold non-urgent prompts",
    ],
    media: [
      "Recommend a calm focus playlist from my library",
      "Review open background tasks silently",
    ],
    productivity: [
      "Plan my next hour based on open tasks and recent context",
      "Prepare my development environment",
      "Review my upcoming tasks and suggest what to tackle first",
    ],
    privacy_lockdown: [
      "Explain what stays offline in Private Mode",
    ],
  };

  const contextSuggestions =
    suggestionsByMode[adaptiveRecommendation.mode] ?? suggestionsByMode.productivity;

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const clean = draft.trim();
    if (!clean || aiBusy) return;
    onSubmitPrompt(clean);
    setDraft("");
  };

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    setAttachError(null);
    const files = Array.from(e.target.files ?? []);
    if (files.length === 0) return;

    files.slice(0, 3).forEach((file) => {
      const lower = file.name.toLowerCase();
      const isTextLike =
        file.type.startsWith("text/") ||
        /\.(txt|md|json|ts|tsx|js|jsx|cs|xaml|py|csv|log|yml|yaml|xml)$/i.test(lower);
      if (!isTextLike) {
        setAttachError(
          `"${file.name}" is binary. Attach text, markdown, code, JSON, CSV, or logs for grounded context.`
        );
        return;
      }
      const reader = new FileReader();
      reader.onload = () => {
        const text = typeof reader.result === "string" ? reader.result : "";
        onAddDocument({
          id: `doc-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
          name: file.name,
          kind: lower.endsWith(".md") || lower.endsWith(".txt") ? "text" : "code",
          contentSummary: text.slice(0, 220).replace(/\s+/g, " ") || file.name,
          rawTextExcerpt: text.slice(0, MAX_ATTACHED_TEXT_CHARS),
          providedAtIso: new Date().toISOString(),
        });
      };
      reader.readAsText(file);
    });
    e.target.value = "";
  };

  return (
    <div className="space-y-4 nova-panel-enter">
      {/* AI Workspace Context Header */}
      <NovaSurface className="p-4 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
        <div className="flex items-center gap-3 min-w-0">
          <NovaEyes state={resolvedEyeState} size="sm" reducedMotion={reducedMotion} />
          <div className="min-w-0">
            <div className="text-xs font-semibold text-white flex items-center gap-2">
              <span>NOVA AI Workspace</span>
              <span className="text-slate-500 font-normal">·</span>
              <span className="font-mono text-[11px] text-sky-300 truncate">{activeModel}</span>
            </div>
            <p className="text-[11px] text-slate-400 truncate">
              {adaptiveRecommendation.title} · {privacyState.mode} privacy policy ·{" "}
              {userDocuments.length} attached file{userDocuments.length === 1 ? "" : "s"}
            </p>
          </div>
        </div>
        <div className="flex items-center gap-2 shrink-0">
          <button
            type="button"
            onClick={onOpenProviders}
            className="px-3 py-1.5 rounded-lg bg-[#131823] hover:bg-[#192030] border border-white/[0.09] text-[11px] font-medium text-slate-200 transition-colors cursor-pointer whitespace-nowrap"
          >
            {activeProviderMeta?.label ?? activeProvider}
          </button>
          <button
            type="button"
            onClick={onToggleVoice}
            className={`px-3 py-1.5 rounded-lg border text-[11px] font-medium inline-flex items-center gap-1.5 transition-colors cursor-pointer whitespace-nowrap ${
              voiceActive
                ? "bg-sky-500/20 border-sky-400/45 text-sky-100"
                : "bg-white/[0.05] hover:bg-white/[0.1] border-white/[0.1] text-slate-200"
            }`}
          >
            {voiceActive ? <Mic className="w-3.5 h-3.5 text-sky-300" /> : <MicOff className="w-3.5 h-3.5" />}
            <span>{voiceActive ? "Voice Live" : "Voice Input"}</span>
          </button>
        </div>
      </NovaSurface>

      {/* Main Split: Conversation Canvas (left) + Context & Attachments (right) */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-4 items-start">
        <NovaSurface elevated className="lg:col-span-8 flex flex-col min-h-[420px] max-h-[540px] overflow-hidden">
          {/* Live Voice Captions Strip */}
          {(voiceActive || liveUserCaption || liveAssistantCaption) && (
            <div className="px-4 py-2.5 border-b border-white/[0.08] bg-sky-500/[0.06] flex flex-col sm:flex-row sm:items-center justify-between gap-2 text-xs">
              <div className="min-w-0">
                <span className="font-mono text-[10px] uppercase tracking-wider text-sky-300 mr-2">
                  Live Voice
                </span>
                <span className="text-slate-200">
                  {liveAssistantCaption || liveUserCaption || "Listening for your voice..."}
                </span>
              </div>
              <div className="flex items-center gap-[2.5px] h-3.5 shrink-0" aria-hidden="true">
                <span className="w-[2.5px] h-2 rounded-full bg-sky-400 nova-wave-1" />
                <span className="w-[2.5px] h-3.5 rounded-full bg-cyan-300 nova-wave-2" />
                <span className="w-[2.5px] h-2.5 rounded-full bg-sky-400 nova-wave-3" />
                <span className="w-[2.5px] h-3.5 rounded-full bg-violet-300 nova-wave-4" />
                <span className="w-[2.5px] h-2 rounded-full bg-sky-400 nova-wave-5" />
              </div>
            </div>
          )}

          {/* Conversation Stream */}
          <div className="flex-1 overflow-y-auto p-4 space-y-3">
            {messages.length === 0 ? (
              <NovaEmptyState
                icon={<Sparkles className="w-4 h-4 text-sky-400" />}
                title="Start a grounded NOVA conversation"
                description="Ask questions, inspect attached files, run multi-step workflows, or speak directly with NOVA."
              />
            ) : (
              messages.map((msg, msgIndex) => {
                const isUser = msg.role === "user";
                const previousUserPrompt = !isUser
                  ? [...messages.slice(0, msgIndex)].reverse().find((m) => m.role === "user")?.text
                  : undefined;
                const detailsExpanded = expandedDetailsId === msg.id;
                return (
                  <div
                    key={msg.id}
                    className={`flex ${isUser ? "justify-end" : "justify-start"}`}
                  >
                    <div
                      className={`max-w-[86%] rounded-2xl px-4 py-3 text-xs leading-relaxed border ${
                        isUser
                          ? "bg-sky-500/16 border-sky-400/28 text-slate-100 rounded-br-md"
                          : "bg-[#0A0D14]/95 border-white/[0.09] text-slate-200 rounded-bl-md"
                      }`}
                    >
                      <div className="flex items-center justify-between gap-4 mb-1.5 text-[10.5px] text-slate-400 font-mono tabular-nums">
                        <span>
                          {isUser ? "You" : `NOVA · ${msg.providerLabel || "Assistant"}`}
                          {!isUser && msg.model ? ` / ${msg.model}` : ""}
                          {msg.cancelled ? " · Cancelled" : ""}
                        </span>
                        <div className="flex items-center gap-2 shrink-0">
                          <span>{msg.timestamp}</span>
                          {!isUser && previousUserPrompt && (
                            <button
                              type="button"
                              disabled={aiBusy}
                              onClick={() => onSubmitPrompt(previousUserPrompt)}
                              aria-label="Regenerate response"
                              title="Regenerate response"
                              className="text-slate-400 hover:text-white disabled:opacity-40 cursor-pointer"
                            >
                              <RotateCcw className="w-3 h-3" />
                            </button>
                          )}
                          {!isUser && (
                            <button
                              type="button"
                              onClick={() => {
                                navigator.clipboard?.writeText(msg.text).catch(() => {});
                                setCopiedId(msg.id);
                                window.setTimeout(() => setCopiedId(null), 1500);
                              }}
                              aria-label="Copy response"
                              title="Copy response"
                              className="text-slate-400 hover:text-white cursor-pointer"
                            >
                              {copiedId === msg.id ? (
                                <Check className="w-3 h-3 text-emerald-400" />
                              ) : (
                                <Copy className="w-3 h-3" />
                              )}
                            </button>
                          )}
                        </div>
                      </div>
                      <div className="text-[12.5px] leading-relaxed text-slate-100">
                        {renderSafeFormattedText(msg.text)}
                      </div>
                      {!isUser && (
                        <div className="mt-2 pt-2 border-t border-white/[0.06]">
                          <button
                            type="button"
                            onClick={() => setExpandedDetailsId(detailsExpanded ? null : msg.id)}
                            className="inline-flex items-center gap-1 text-[10.5px] text-slate-400 hover:text-slate-200 cursor-pointer"
                          >
                            {detailsExpanded ? (
                              <ChevronDown className="w-3 h-3" />
                            ) : (
                              <ChevronRight className="w-3 h-3" />
                            )}
                            <span>Context &amp; execution details</span>
                          </button>
                          {detailsExpanded && (
                            <div className="mt-1.5 text-[10.5px] font-mono text-slate-400 space-y-0.5 tabular-nums">
                              <div>
                                Provider: {msg.providerLabel || activeProvider} · Model: {msg.model || activeModel}
                              </div>
                              <div>
                                Privacy: {privacyState.mode} · Attached files: {userDocuments.length}
                              </div>
                              <div>
                                Tool status: Conversational output only (no unverified actions claimed)
                              </div>
                            </div>
                          )}
                        </div>
                      )}
                    </div>
                  </div>
                );
              })
            )}

            {aiBusy && (
              <div className="flex justify-start">
                <div className="rounded-2xl rounded-bl-md px-4 py-3 bg-[#0A0D14]/95 border border-violet-400/30 flex items-center gap-3">
                  <NovaOrb state="thinking" size="xs" />
                  <div className="text-xs text-slate-200">
                    NOVA is reasoning with {activeModel}...
                  </div>
                  <button
                    type="button"
                    onClick={onCancelPrompt}
                    className="ml-2 px-2.5 py-1 rounded-md bg-rose-500/20 hover:bg-rose-500/30 border border-rose-400/35 text-[11px] font-medium text-rose-100 inline-flex items-center gap-1 cursor-pointer"
                  >
                    <Square className="w-3 h-3" />
                    Stop
                  </button>
                </div>
              </div>
            )}
          </div>

          {/* Composer & File Attachment Bar */}
          <form
            onSubmit={handleSubmit}
            className="p-3 border-t border-white/[0.08] bg-[#080A0F]/90 space-y-2"
          >
            {attachError && (
              <div className="text-[11px] text-amber-200 bg-amber-500/12 border border-amber-400/25 rounded-lg px-3 py-1.5">
                {attachError}
              </div>
            )}
            <div className="flex items-center gap-2">
              <input
                ref={fileInputRef}
                type="file"
                multiple
                accept=".txt,.md,.json,.ts,.tsx,.js,.jsx,.cs,.xaml,.py,.csv,.log,.yml,.yaml,.xml"
                onChange={handleFileChange}
                className="hidden"
              />
              <button
                type="button"
                onClick={() => fileInputRef.current?.click()}
                title="Attach text, code, or markdown file to NOVA Context"
                className="p-2 rounded-xl bg-white/[0.05] hover:bg-white/[0.1] border border-white/[0.1] text-slate-300 hover:text-white transition-colors cursor-pointer shrink-0"
              >
                <Paperclip className="w-4 h-4" />
              </button>
              <input
                type="text"
                value={draft}
                onChange={(e) => setDraft(e.target.value)}
                placeholder="Message NOVA or issue a workspace task..."
                className="flex-1 bg-[#111520] border border-white/[0.1] focus:border-sky-400/55 rounded-xl px-3.5 py-2 text-xs text-white placeholder:text-slate-500 focus:outline-none"
              />
              {aiBusy ? (
                <button
                  type="button"
                  onClick={onCancelPrompt}
                  className="px-3.5 py-2 rounded-xl bg-rose-500/22 hover:bg-rose-500/32 border border-rose-400/40 text-xs font-medium text-rose-100 inline-flex items-center gap-1.5 cursor-pointer shrink-0"
                >
                  <Loader2 className="w-3.5 h-3.5 animate-spin" />
                  <span>Stop</span>
                </button>
              ) : (
                <button
                  type="submit"
                  disabled={!draft.trim()}
                  className="px-4 py-2 rounded-xl bg-sky-500/24 hover:bg-sky-500/34 border border-sky-400/40 text-xs font-medium text-white inline-flex items-center gap-1.5 disabled:opacity-40 transition-colors cursor-pointer shrink-0"
                >
                  <Send className="w-3.5 h-3.5" />
                  <span>Send</span>
                </button>
              )}
            </div>
          </form>
        </NovaSurface>

        {/* Right Side: Context Suggestions + Attached Files */}
        <div className="lg:col-span-4 space-y-4">
          <NovaSurface className="p-4 space-y-3">
            <NovaSectionHeader
              eyebrow="Context-Aware"
              title="Suggested Prompts"
              subtitle={`Tailored for ${adaptiveRecommendation.title}`}
            />
            <div className="space-y-2">
              {contextSuggestions.map((prompt) => (
                <button
                  key={prompt}
                  type="button"
                  disabled={aiBusy}
                  onClick={() => onSubmitPrompt(prompt)}
                  className="w-full text-left rounded-xl bg-[#0B0E15]/90 hover:bg-[#151B28] border border-white/[0.08] hover:border-sky-400/35 px-3 py-2.5 text-xs text-slate-200 transition-colors cursor-pointer disabled:opacity-40"
                >
                  {prompt}
                </button>
              ))}
            </div>
          </NovaSurface>

          <NovaSurface className="p-4 space-y-3">
            <NovaSectionHeader
              eyebrow="Grounded Files"
              title="Attached Context"
              action={
                <button
                  type="button"
                  onClick={() => fileInputRef.current?.click()}
                  className="text-[11px] font-medium text-sky-300 hover:text-sky-200 cursor-pointer whitespace-nowrap"
                >
                  + Attach File
                </button>
              }
            />
            {userDocuments.length === 0 ? (
              <p className="text-[11px] text-slate-400 leading-relaxed">
                No files attached yet. Attach code, notes, or logs to ground NOVA replies without uploading permanently.
              </p>
            ) : (
              <div className="space-y-2">
                {userDocuments.map((doc) => (
                  <div
                    key={doc.id}
                    className="rounded-xl bg-[#080A0F]/90 border border-white/[0.08] px-3 py-2 flex items-center justify-between gap-2"
                  >
                    <div className="flex items-center gap-2 min-w-0">
                      <FileText className="w-3.5 h-3.5 text-sky-400 shrink-0" />
                      <div className="min-w-0">
                        <div className="text-xs font-medium text-slate-100 truncate">
                          {doc.name}
                        </div>
                        <div className="text-[10px] font-mono text-slate-400 tabular-nums">
                          {doc.kind} · {(doc.rawTextExcerpt ?? doc.contentSummary).length} chars
                        </div>
                      </div>
                    </div>
                    {onRemoveDocument && (
                      <button
                        type="button"
                        onClick={() => onRemoveDocument(doc.id)}
                        aria-label={`Remove ${doc.name}`}
                        className="p-1 rounded text-slate-400 hover:text-rose-300 cursor-pointer shrink-0"
                      >
                        <Trash2 className="w-3.5 h-3.5" />
                      </button>
                    )}
                  </div>
                ))}
              </div>
            )}
          </NovaSurface>
        </div>
      </div>
    </div>
  );
};
