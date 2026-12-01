import React, { useEffect, useRef, useState } from "react";
import { motion } from "motion/react";
import { Mic, Send, ShieldAlert } from "lucide-react";
import { JangoCompanion } from "./JangoCompanion";
import type { JangoMood } from "../types/windowsNotch";

interface HealthyBreakOverlayProps {
  secondsRemaining: number;
  totalSeconds: number;
  jangoMood: JangoMood;
  assistantReply: string;
  onAskAssistant: (prompt: string) => void;
  onToggleVoice: () => void;
  isVoiceActive: boolean;
  onEmergencyDismiss: () => void;
}

const WELLNESS_CUES = [
  {
    title: "20-20-20 Eye Rest",
    detail: "Look at an object at least 20 feet away for 20 seconds to relax your eye muscles.",
  },
  {
    title: "Hydrate & Reset",
    detail: "Drink a full glass of water and unclench your jaw and shoulders.",
  },
  {
    title: "Neck & Shoulder Stretch",
    detail: "Roll your shoulders back slowly five times and gently tilt your neck side to side.",
  },
  {
    title: "Brief Walk",
    detail: "Stand up, walk around the room for a minute, and let your wrists rest flat.",
  },
];

export const HealthyBreakOverlay: React.FC<HealthyBreakOverlayProps> = ({
  secondsRemaining,
  totalSeconds,
  jangoMood,
  assistantReply,
  onAskAssistant,
  onToggleVoice,
  isVoiceActive,
  onEmergencyDismiss,
}) => {
  const [clockText, setClockText] = useState(() =>
    new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
  );
  const [prompt, setPrompt] = useState("");
  const [holdProgress, setHoldProgress] = useState(0);
  const holdTimerRef = useRef<number | null>(null);

  useEffect(() => {
    const id = window.setInterval(() => {
      setClockText(
        new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
      );
    }, 1000);
    return () => clearInterval(id);
  }, []);

  // Block normal Escape / close shortcuts during healthy breaks; require Shift+Esc hold or emergency hold button
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape" && !e.shiftKey) {
        e.preventDefault();
        e.stopPropagation();
      }
    };
    window.addEventListener("keydown", onKeyDown, true);
    return () => window.removeEventListener("keydown", onKeyDown, true);
  }, []);

  const startEmergencyHold = () => {
    const started = performance.now();
    if (holdTimerRef.current) clearInterval(holdTimerRef.current);
    holdTimerRef.current = window.setInterval(() => {
      const elapsed = performance.now() - started;
      const pct = Math.min(100, (elapsed / 2400) * 100);
      setHoldProgress(pct);
      if (pct >= 100) {
        if (holdTimerRef.current) clearInterval(holdTimerRef.current);
        onEmergencyDismiss();
      }
    }, 40);
  };

  const cancelEmergencyHold = () => {
    if (holdTimerRef.current) {
      clearInterval(holdTimerRef.current);
      holdTimerRef.current = null;
    }
    setHoldProgress(0);
  };

  const mins = Math.floor(secondsRemaining / 60);
  const secs = secondsRemaining % 60;
  const countdown = `${String(mins).padStart(2, "0")}:${String(secs).padStart(2, "0")}`;
  const cueIdx = Math.floor(((totalSeconds - secondsRemaining) / 25) % WELLNESS_CUES.length);
  const cue = WELLNESS_CUES[Math.max(0, cueIdx)];
  const pctDone = totalSeconds > 0 ? ((totalSeconds - secondsRemaining) / totalSeconds) * 100 : 0;

  return (
    <motion.div
      initial={{ opacity: 0 }}
      animate={{ opacity: 1 }}
      exit={{ opacity: 0 }}
      transition={{ duration: 0.3 }}
      className="fixed inset-0 z-50 bg-[#06080E]/92 backdrop-blur-3xl flex flex-col items-center justify-center px-6 text-slate-100"
      role="dialog"
      aria-modal="true"
      aria-label="Healthy break screen"
    >
      <div className="w-full max-w-xl flex flex-col items-center text-center">
        <div className="text-xs text-slate-400 font-mono tabular-nums tracking-wide">
          {clockText} · Healthy Break Active
        </div>

        <div className="mt-6">
          <JangoCompanion mood={jangoMood} size={64} isSpeaking={isVoiceActive} />
        </div>

        <div className="mt-5 font-mono tabular-nums text-7xl font-semibold tracking-tight text-white">
          {countdown}
        </div>

        <div className="w-64 h-1.5 rounded-full bg-white/10 overflow-hidden mt-4">
          <div
            className="h-full bg-sky-400 transition-all duration-500"
            style={{ width: `${Math.min(100, Math.max(0, pctDone))}%` }}
          />
        </div>

        <div className="mt-7 max-w-md">
          <h2 className="text-lg font-semibold text-white font-display">{cue.title}</h2>
          <p className="text-sm text-slate-300 mt-1.5 leading-relaxed">{cue.detail}</p>
        </div>

        {/* Jango remains available during the break */}
        <div className="mt-8 w-full max-w-md bg-white/[0.04] border border-white/10 rounded-2xl p-4 text-left">
          <div className="flex items-center justify-between gap-3 mb-2">
            <span className="text-xs font-medium text-slate-300">
              Jango stays available during your break
            </span>
            <button
              type="button"
              onClick={onToggleVoice}
              className={`px-3 py-1 rounded-lg text-xs font-medium flex items-center gap-1.5 transition-colors whitespace-nowrap shrink-0 ${
                isVoiceActive
                  ? "bg-emerald-500/25 border border-emerald-400/40 text-emerald-100"
                  : "bg-white/8 border border-white/12 text-slate-200 hover:bg-white/14"
              }`}
            >
              <Mic className="w-3.5 h-3.5" />
              {isVoiceActive ? "Voice Live" : "Talk to Jango"}
            </button>
          </div>
          {assistantReply && (
            <p className="text-xs text-slate-300 leading-relaxed mb-3">{assistantReply}</p>
          )}
          <form
            onSubmit={(e) => {
              e.preventDefault();
              if (!prompt.trim()) return;
              onAskAssistant(prompt.trim());
              setPrompt("");
            }}
            className="flex items-center gap-2"
          >
            <input
              type="text"
              value={prompt}
              onChange={(e) => setPrompt(e.target.value)}
              placeholder="Ask Jango or say 'set break to 2 minutes'..."
              className="flex-1 bg-black/40 border border-white/12 rounded-xl px-3 py-2 text-xs text-white placeholder:text-slate-500 focus:outline-none focus:border-sky-400/60"
            />
            <button
              type="submit"
              className="px-3 py-2 rounded-xl bg-sky-500/20 border border-sky-400/35 text-xs font-medium text-sky-100 hover:bg-sky-500/30 transition-colors"
              aria-label="Send message to Jango"
            >
              <Send className="w-3.5 h-3.5" />
            </button>
          </form>
        </div>

        {/* Emergency-only hold-to-dismiss */}
        <div className="mt-8 flex flex-col items-center gap-2">
          <button
            type="button"
            onPointerDown={startEmergencyHold}
            onPointerUp={cancelEmergencyHold}
            onPointerLeave={cancelEmergencyHold}
            className="relative overflow-hidden px-4 py-2 rounded-xl bg-white/[0.04] border border-white/10 text-xs text-slate-400 hover:text-slate-200 transition-colors flex items-center gap-2 select-none"
          >
            <span
              className="absolute inset-y-0 left-0 bg-rose-500/30 transition-[width] duration-75"
              style={{ width: `${holdProgress}%` }}
            />
            <ShieldAlert className="w-3.5 h-3.5 relative z-10 text-rose-400" />
            <span className="relative z-10">
              {holdProgress > 0
                ? "Keep holding for emergency dismiss..."
                : "Emergency exit only (hold 2.5s)"}
            </span>
          </button>
        </div>
      </div>
    </motion.div>
  );
};
