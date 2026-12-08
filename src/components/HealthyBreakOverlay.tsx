import React, { useEffect, useRef, useState } from "react";
import { motion } from "motion/react";
import { Eye, Mic, MicOff, Send, Sparkles } from "lucide-react";
import { JangoCompanion } from "./JangoCompanion";
import { AmbientWeatherChristmasCanvas } from "./AmbientWeatherChristmasCanvas";
import {
  applyWeatherPreviewOverride,
  computeMoonPhase,
  computeSunPosition,
  getWeatherEmoji,
  isDecemberMonth,
  type LocalWeatherSnapshot,
  type WeatherPreviewMode,
} from "../utils/weatherAndChristmas";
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
  weather: LocalWeatherSnapshot;
  weatherEnabled: boolean;
  christmasEnabled: boolean;
  weatherPreviewOverride: WeatherPreviewMode;
}

const PROMPTS = [
  "Look 20 feet away and let your eye muscles soften.",
  "Drop your shoulders, unclench your jaw, and take a slow breath in.",
  "Stand up, roll your wrists gently, and stretch your upper back.",
  "Hydrate with a sip of water before returning to deep focus.",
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
  weather,
  weatherEnabled,
  christmasEnabled,
  weatherPreviewOverride,
}) => {
  const [promptIndex, setPromptIndex] = useState(0);
  const [breathPhase, setBreathPhase] = useState<"Inhale" | "Hold" | "Exhale">("Inhale");
  const [chatInput, setChatInput] = useState("");
  const [holdProgress, setHoldProgress] = useState(0);
  const holdStartRef = useRef<number | null>(null);
  const holdRafRef = useRef<number | null>(null);

  useEffect(() => {
    const promptTimer = window.setInterval(() => {
      setPromptIndex((prev) => (prev + 1) % PROMPTS.length);
    }, 9000);
    const breathTimer = window.setInterval(() => {
      setBreathPhase((prev) =>
        prev === "Inhale" ? "Hold" : prev === "Hold" ? "Exhale" : "Inhale"
      );
    }, 4000);
    return () => {
      clearInterval(promptTimer);
      clearInterval(breathTimer);
    };
  }, []);

  const stopHold = () => {
    holdStartRef.current = null;
    if (holdRafRef.current) cancelAnimationFrame(holdRafRef.current);
    holdRafRef.current = null;
    setHoldProgress(0);
  };

  const startHold = () => {
    holdStartRef.current = performance.now();
    const tick = (now: number) => {
      if (holdStartRef.current === null) return;
      const pct = Math.min(100, ((now - holdStartRef.current) / 3000) * 100);
      setHoldProgress(pct);
      if (pct >= 100) {
        stopHold();
        onEmergencyDismiss();
        return;
      }
      holdRafRef.current = requestAnimationFrame(tick);
    };
    holdRafRef.current = requestAnimationFrame(tick);
  };

  useEffect(() => () => stopHold(), []);

  const { weather: effectiveWeather, effectiveDate } = applyWeatherPreviewOverride(
    weather,
    weatherPreviewOverride
  );
  const sun = computeSunPosition(
    effectiveDate,
    effectiveWeather.sunriseIso,
    effectiveWeather.sunsetIso
  );
  const moon = computeMoonPhase(effectiveDate);
  const showChristmas = christmasEnabled && isDecemberMonth(effectiveDate);
  const weatherEmoji = getWeatherEmoji(effectiveWeather.kind, sun.isNight);

  const mins = Math.floor(secondsRemaining / 60);
  const secs = secondsRemaining % 60;
  const formatted = `${String(mins).padStart(2, "0")}:${String(secs).padStart(2, "0")}`;
  const progress = Math.max(0, Math.min(1, 1 - secondsRemaining / Math.max(1, totalSeconds)));

  return (
    <motion.div
      initial={{ opacity: 0 }}
      animate={{ opacity: 1 }}
      exit={{ opacity: 0 }}
      transition={{ duration: 0.35 }}
      className="fixed inset-0 z-[90] bg-[#060910]/90 backdrop-blur-2xl flex flex-col items-center justify-center p-6 select-none overflow-hidden"
    >
      <AmbientWeatherChristmasCanvas
        weather={effectiveWeather}
        effectiveDate={effectiveDate}
        weatherEnabled={weatherEnabled}
        christmasEnabled={christmasEnabled}
      />

      <div className="relative z-10 w-full max-w-md text-center space-y-5 rounded-3xl bg-black/42 backdrop-blur-2xl border border-white/14 px-7 py-7 shadow-[0_24px_80px_rgba(0,0,0,0.55)]">
        <div className="flex flex-col items-center gap-2.5">
          <div className="relative">
            <motion.div
              animate={{
                scale: breathPhase === "Inhale" ? 1.2 : breathPhase === "Hold" ? 1.2 : 0.94,
                opacity: breathPhase === "Exhale" ? 0.35 : 0.65,
              }}
              transition={{ duration: 3.6, ease: "easeInOut" }}
              className="absolute -inset-6 rounded-full bg-sky-500/18 blur-2xl"
            />
            <JangoCompanion
              mood={jangoMood}
              size={84}
              gpuAccelerated
              wearSantaHat={showChristmas}
            />
          </div>

          <div className="flex flex-wrap items-center justify-center gap-2 text-xs text-sky-200 font-medium tracking-wide uppercase">
            <span className="inline-flex items-center gap-1.5">
              <Eye className="w-3.5 h-3.5" />
              Healthy Break · 20-20-20 Rest
            </span>
            {weatherEnabled && (
              <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full bg-white/10 border border-white/15 normal-case tracking-normal text-[11px] text-white/90">
                <span>{weatherEmoji}</span>
                <span className="tabular-nums font-semibold">{effectiveWeather.temperatureC}°C</span>
                <span>· {effectiveWeather.conditionLabel}</span>
                {sun.isNight && <span>· {moon.name}</span>}
              </span>
            )}
          </div>
        </div>

        {/* Circular countdown ring */}
        <div className="relative mx-auto w-40 h-40 flex items-center justify-center">
          <svg className="w-full h-full -rotate-90" viewBox="0 0 120 120">
            <circle
              cx="60"
              cy="60"
              r="52"
              fill="none"
              stroke="rgba(255,255,255,0.12)"
              strokeWidth="6"
            />
            <circle
              cx="60"
              cy="60"
              r="52"
              fill="none"
              stroke="#38BDF8"
              strokeWidth="6"
              strokeLinecap="round"
              strokeDasharray={2 * Math.PI * 52}
              strokeDashoffset={2 * Math.PI * 52 * (1 - progress)}
              className="transition-all duration-700"
            />
          </svg>
          <div className="absolute inset-0 flex flex-col items-center justify-center">
            <span className="text-4xl font-mono font-semibold text-white tabular-nums">
              {formatted}
            </span>
            <span className="text-xs text-sky-200 mt-1 flex items-center gap-1">
              <Sparkles className="w-3 h-3" />
              {breathPhase}
            </span>
          </div>
        </div>

        <p className="text-sm text-slate-100 leading-relaxed min-h-[38px] px-2">
          {assistantReply || PROMPTS[promptIndex]}
        </p>

        {/* Chat with Jango during break */}
        <form
          onSubmit={(e) => {
            e.preventDefault();
            const clean = chatInput.trim();
            if (!clean) return;
            onAskAssistant(clean);
            setChatInput("");
          }}
          className="flex items-center gap-2"
        >
          <button
            type="button"
            onClick={onToggleVoice}
            aria-label="Toggle voice during break"
            className={`p-2 rounded-xl border transition-colors ${
              isVoiceActive
                ? "bg-sky-500/25 border-sky-400/50 text-sky-100"
                : "bg-white/[0.08] border-white/14 text-slate-200 hover:bg-white/14"
            }`}
          >
            {isVoiceActive ? <Mic className="w-4 h-4" /> : <MicOff className="w-4 h-4" />}
          </button>
          <input
            type="text"
            value={chatInput}
            onChange={(e) => setChatInput(e.target.value)}
            placeholder="Chat with Jango while resting..."
            className="flex-1 bg-black/45 border border-white/15 rounded-xl px-3 py-2 text-xs text-white placeholder:text-slate-400 focus:outline-none focus:border-sky-400/60"
          />
          <button
            type="submit"
            aria-label="Send message"
            className="p-2 rounded-xl bg-sky-500/25 hover:bg-sky-500/35 border border-sky-400/40 text-sky-100 transition-colors"
          >
            <Send className="w-4 h-4" />
          </button>
        </form>

        {/* Emergency hold 3s to dismiss */}
        <div className="pt-1">
          <button
            type="button"
            onPointerDown={startHold}
            onPointerUp={stopHold}
            onPointerLeave={stopHold}
            onPointerCancel={stopHold}
            className="relative overflow-hidden px-4 py-2 rounded-xl bg-white/[0.08] hover:bg-white/14 border border-white/15 text-xs font-medium text-slate-200 transition-colors"
          >
            <span
              className="absolute inset-y-0 left-0 bg-rose-500/40 pointer-events-none"
              style={{ width: `${holdProgress}%` }}
            />
            <span className="relative z-10">Hold 3s to end break early</span>
          </button>
        </div>
      </div>
    </motion.div>
  );
};
