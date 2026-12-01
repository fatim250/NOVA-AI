import React, { useEffect, useState } from "react";
import { motion } from "motion/react";

interface PrivacyStandbyOverlayProps {
  onWake: () => void;
}

/**
 * Privacy & Standby Screen:
 * Large crisp tabular clock over blurred smoked desktop.
 * Triggered via Ctrl+Alt+P or configured inactivity; dismisses immediately on mouse move or keypress.
 */
export const PrivacyStandbyOverlay: React.FC<PrivacyStandbyOverlayProps> = ({
  onWake,
}) => {
  const [now, setNow] = useState(() => new Date());

  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 1000);
    return () => clearInterval(id);
  }, []);

  useEffect(() => {
    // Grace delay so the triggering Ctrl+Alt+P keypress doesn't immediately dismiss
    let armed = false;
    const armId = window.setTimeout(() => {
      armed = true;
    }, 450);

    const wakeHandler = () => {
      if (!armed) return;
      onWake();
    };

    window.addEventListener("mousemove", wakeHandler, { passive: true });
    window.addEventListener("keydown", wakeHandler);
    window.addEventListener("pointerdown", wakeHandler);

    return () => {
      clearTimeout(armId);
      window.removeEventListener("mousemove", wakeHandler);
      window.removeEventListener("keydown", wakeHandler);
      window.removeEventListener("pointerdown", wakeHandler);
    };
  }, [onWake]);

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

  return (
    <motion.div
      initial={{ opacity: 0 }}
      animate={{ opacity: 1 }}
      exit={{ opacity: 0 }}
      transition={{ duration: 0.25 }}
      className="fixed inset-0 z-50 bg-[#05070C]/78 backdrop-blur-3xl flex flex-col items-center justify-center select-none cursor-none"
      role="dialog"
      aria-label="Privacy standby screen"
    >
      <div className="text-center">
        <div className="flex items-baseline justify-center gap-3 font-mono tabular-nums text-white">
          <span className="text-8xl sm:text-9xl font-semibold tracking-tight">
            {timeStr}
          </span>
          <span className="text-2xl text-slate-400 font-normal">{secondsStr}</span>
        </div>
        <p className="mt-4 text-base text-slate-300 tracking-wide font-display">
          {dateStr}
        </p>
        <p className="mt-10 text-xs text-slate-500">
          Privacy standby · Move mouse or press any key to resume
        </p>
      </div>
    </motion.div>
  );
};
