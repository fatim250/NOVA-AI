import React, { useEffect, useState } from "react";
import { motion } from "motion/react";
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

interface PrivacyStandbyOverlayProps {
  open?: boolean;
  onWake: () => void;
  weather: LocalWeatherSnapshot;
  weatherEnabled: boolean;
  christmasEnabled: boolean;
  weatherPreviewOverride: WeatherPreviewMode;
}

export const PrivacyStandbyOverlay: React.FC<PrivacyStandbyOverlayProps> = ({
  open = true,
  onWake,
  weather,
  weatherEnabled,
  christmasEnabled,
  weatherPreviewOverride,
}) => {
  const [now, setNow] = useState(() => new Date());

  useEffect(() => {
    if (!open) return;
    setNow(new Date());
    const id = window.setInterval(() => setNow(new Date()), 1000);
    return () => clearInterval(id);
  }, [open]);

  useEffect(() => {
    if (!open) return;
    let movedCount = 0;
    const handleWake = () => onWake();
    const handleMove = () => {
      movedCount += 1;
      if (movedCount >= 3) onWake();
    };
    const timer = window.setTimeout(() => {
      window.addEventListener("keydown", handleWake);
      window.addEventListener("pointerdown", handleWake);
      window.addEventListener("mousemove", handleMove);
    }, 350);

    return () => {
      clearTimeout(timer);
      window.removeEventListener("keydown", handleWake);
      window.removeEventListener("pointerdown", handleWake);
      window.removeEventListener("mousemove", handleMove);
    };
  }, [open, onWake]);

  if (!open) return null;

  const { weather: effectiveWeather, effectiveDate } = applyWeatherPreviewOverride(
    weather,
    weatherPreviewOverride,
    now
  );
  const sun = computeSunPosition(
    effectiveDate,
    effectiveWeather.sunriseIso,
    effectiveWeather.sunsetIso
  );
  const moon = computeMoonPhase(effectiveDate);
  const showChristmas = christmasEnabled && isDecemberMonth(effectiveDate);

  const timeStr = now.toLocaleTimeString([], {
    hour: "2-digit",
    minute: "2-digit",
  });
  const secondsStr = now.toLocaleTimeString([], { second: "2-digit" });
  const dateStr = now.toLocaleDateString([], {
    weekday: "long",
    month: "long",
    day: "numeric",
  });

  const weatherEmoji = getWeatherEmoji(effectiveWeather.kind, sun.isNight);

  return (
    <motion.div
      initial={{ opacity: 0 }}
      animate={{ opacity: 1 }}
      exit={{ opacity: 0 }}
      transition={{ duration: 0.35 }}
      className="fixed inset-0 z-[85] bg-black/80 backdrop-blur-2xl flex flex-col items-center justify-center select-none cursor-default overflow-hidden"
    >
      <AmbientWeatherChristmasCanvas
        weather={effectiveWeather}
        effectiveDate={effectiveDate}
        weatherEnabled={weatherEnabled}
        christmasEnabled={christmasEnabled}
      />

      <div className="relative z-10 text-center px-6">
        {weatherEnabled && (
          <div className="inline-flex items-center gap-2 px-4 py-1.5 rounded-full bg-black/35 backdrop-blur-xl border border-white/16 text-xs text-white/90 shadow-lg mb-5">
            <span className="text-sm leading-none">{weatherEmoji}</span>
            <span className="font-semibold tabular-nums">
              {effectiveWeather.temperatureC}°C
            </span>
            <span className="text-white/50">·</span>
            <span>{effectiveWeather.conditionLabel}</span>
            {sun.isNight && (
              <>
                <span className="text-white/50">·</span>
                <span className="text-sky-200/90">🌙 {moon.name}</span>
              </>
            )}
            <span className="text-white/50">·</span>
            <span className="text-white/75">{effectiveWeather.locationName}</span>
            {showChristmas && (
              <>
                <span className="text-white/50">·</span>
                <span className="text-emerald-200">🎄 December</span>
              </>
            )}
          </div>
        )}

        <div className="flex items-baseline justify-center gap-3">
          <span className="text-7xl sm:text-8xl md:text-9xl font-light tracking-tight text-white font-mono tabular-nums drop-shadow-[0_12px_40px_rgba(0,0,0,0.55)]">
            {timeStr}
          </span>
          <span className="text-2xl sm:text-3xl font-light text-white/70 font-mono tabular-nums drop-shadow">
            {secondsStr}
          </span>
        </div>
        <p className="mt-3 text-base sm:text-lg text-white/85 font-medium tracking-wide drop-shadow">
          {dateStr}
        </p>
        <p className="mt-8 text-xs text-white/65 tracking-wider uppercase drop-shadow">
          Privacy Standby · Move mouse or press any key to wake
        </p>
      </div>
    </motion.div>
  );
};
