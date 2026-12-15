import React, { useState } from "react";
import { LayoutGrid, Mic, MicOff, Send, Shield, Square, X } from "lucide-react";
import type { PrivacyControlState } from "../utils/novaPhase3Engine";

interface FloatingAssistantPanelProps {
  visible: boolean;
  privacyState: PrivacyControlState;
  isListening: boolean;
  isBusy: boolean;
  lastReply: string;
  onSendPrompt: (text: string) => void;
  onToggleVoice: () => void;
  onStopCapture: () => void;
  onOpenWorkspace: () => void;
  onClose: () => void;
}

/**
 * Optional compact Floating Assistant panel integrated with the Notch (never replaces it).
 * Provides push-to-talk voice toggle with clear listening indicator, instant stop/interrupt,
 * privacy mode awareness, and quick command input.
 */
export const FloatingAssistantPanel: React.FC<FloatingAssistantPanelProps> = ({
  visible,
  privacyState,
  isListening,
  isBusy,
  lastReply,
  onSendPrompt,
  onToggleVoice,
  onStopCapture,
  onOpenWorkspace,
  onClose,
}) => {
  const [input, setInput] = useState("");

  if (!visible) return null;

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const clean = input.trim();
    if (!clean) return;
    onSendPrompt(clean);
    setInput("");
  };

  return (
    <div
      className="fixed bottom-5 right-5 z-40 w-[340px] rounded-xl bg-[#0D1017]/96 border border-white/[0.12] shadow-[0_22px_54px_-12px_rgba(0,0,0,0.85)] backdrop-blur-xl text-slate-100 overflow-hidden nova-panel-enter"
      aria-label="NOVA Floating Assistant"
    >
      <div className="px-3.5 py-2.5 border-b border-white/[0.08] flex items-center justify-between gap-2 bg-[#131823]">
        <div className="flex items-center gap-2 min-w-0">
          <Shield className="w-3.5 h-3.5 text-sky-400 shrink-0" />
          <span className="text-xs font-semibold text-white truncate">NOVA Assistant</span>
          <span className="text-[10px] font-mono text-slate-400 shrink-0">{privacyState.mode}</span>
        </div>
        <div className="flex items-center gap-1">
          <button
            type="button"
            onClick={onOpenWorkspace}
            className="p-1 rounded text-slate-400 hover:text-white hover:bg-white/5"
            title="Open Unified Workspace"
          >
            <LayoutGrid className="w-3.5 h-3.5" />
          </button>
          <button
            type="button"
            onClick={onClose}
            className="p-1 rounded text-slate-400 hover:text-white hover:bg-white/5"
            title="Hide Floating Assistant"
          >
            <X className="w-3.5 h-3.5" />
          </button>
        </div>
      </div>

      <div className="p-3 space-y-2.5">
        {privacyState.captureActive && (
          <div className="flex items-center justify-between gap-2 px-2.5 py-1.5 rounded-md bg-rose-500/15 border border-rose-400/25 text-[11px] text-rose-200">
            <span className="truncate">Capturing: {privacyState.selectedWindowTitle}</span>
            <button
              type="button"
              onClick={onStopCapture}
              className="inline-flex items-center gap-1 font-medium text-rose-100 hover:underline shrink-0"
            >
              <Square className="w-3 h-3" />
              Stop
            </button>
          </div>
        )}

        {isListening && (
          <div className="flex items-center justify-between px-2.5 py-1.5 rounded-md bg-sky-500/15 border border-sky-400/30 text-[11px] text-sky-200">
            <span>Listening for voice command...</span>
            <button
              type="button"
              onClick={onToggleVoice}
              className="font-medium text-white hover:underline"
            >
              Interrupt
            </button>
          </div>
        )}

        <div className="text-xs text-slate-300 leading-relaxed min-h-[34px] max-h-24 overflow-y-auto">
          {lastReply || "Ask NOVA to plan a workflow, summarize a shared note, or open Workspace."}
        </div>

        <form onSubmit={submit} className="flex items-center gap-1.5">
          <button
            type="button"
            onClick={onToggleVoice}
            className={`p-2 rounded-lg border transition-colors ${
              isListening
                ? "bg-rose-500/20 text-rose-200 border-rose-400/35"
                : "bg-white/5 text-slate-300 border-white/10 hover:text-white"
            }`}
            title={isListening ? "Stop voice listening" : "Push-to-talk voice"}
          >
            {isListening ? <MicOff className="w-3.5 h-3.5" /> : <Mic className="w-3.5 h-3.5" />}
          </button>
          <input
            value={input}
            onChange={(e) => setInput(e.target.value)}
            placeholder="Ask NOVA..."
            className="flex-1 bg-[#0B0E14] border border-white/12 rounded-lg px-2.5 py-1.5 text-xs text-slate-100 placeholder:text-slate-500 focus:outline-none focus:border-sky-400/50"
          />
          <button
            type="submit"
            disabled={isBusy || !input.trim()}
            className="p-2 rounded-lg bg-sky-500/20 text-sky-200 border border-sky-400/35 hover:bg-sky-500/30 disabled:opacity-40"
            title="Send"
          >
            <Send className="w-3.5 h-3.5" />
          </button>
        </form>
      </div>
    </div>
  );
};
