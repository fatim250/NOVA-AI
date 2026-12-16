import React from "react";

export type NovaOrbState = "idle" | "listening" | "thinking" | "speaking";
export type NovaOrbSize = "xs" | "sm" | "md" | "lg";

interface NovaOrbProps {
  state?: NovaOrbState;
  size?: NovaOrbSize;
  hudRings?: boolean;
  onClick?: () => void;
  title?: string;
  ariaLabel?: string;
  className?: string;
}

const SIZE_MAP: Record<NovaOrbSize, { box: number; core: number; ring: number }> = {
  xs: { box: 26, core: 16, ring: 24 },
  sm: { box: 36, core: 24, ring: 34 },
  md: { box: 48, core: 32, ring: 44 },
  lg: { box: 88, core: 56, ring: 82 },
};

/**
 * Reusable NOVA AI Orb:
 * Layered luminous cyan/magenta/violet optical core with 4 lightweight compositor-only states
 * (idle, listening, thinking, speaking) safe for modest Windows & mobile GPUs.
 */
export const NovaOrb: React.FC<NovaOrbProps> = ({
  state = "idle",
  size = "sm",
  hudRings = false,
  onClick,
  title,
  ariaLabel,
  className = "",
}) => {
  const dims = SIZE_MAP[size];

  const haloColor =
    state === "speaking"
      ? "rgba(52, 211, 153, 0.40)"
      : state === "thinking"
      ? "rgba(168, 85, 247, 0.44)"
      : state === "listening"
      ? "rgba(56, 189, 248, 0.48)"
      : "rgba(96, 165, 250, 0.34)";

  const coreGradient =
    state === "speaking"
      ? "radial-gradient(circle at 30% 26%, #f0fdfa 0%, #34d399 34%, #38bdf8 66%, #4f46e5 100%)"
      : state === "thinking"
      ? "radial-gradient(circle at 30% 26%, #faf5ff 0%, #c084fc 36%, #38bdf8 70%, #1e1b4b 100%)"
      : state === "listening"
      ? "radial-gradient(circle at 30% 26%, #f0f9ff 0%, #38bdf8 38%, #a855f7 74%, #1e1b4b 100%)"
      : "radial-gradient(circle at 30% 26%, #f0f9ff 0%, #38bdf8 34%, #c084fc 68%, #4338ca 92%, #0f172a 100%)";

  const animClass =
    state === "listening"
      ? "nova-orb-listen"
      : state === "thinking"
      ? "nova-orb-think"
      : state === "speaking"
      ? "nova-orb-speak"
      : "nova-orb-idle";

  const content = (
    <span
      className={`relative inline-flex items-center justify-center shrink-0 select-none ${className}`}
      style={{ width: dims.box, height: dims.box }}
      aria-label={onClick ? undefined : ariaLabel || `NOVA Orb (${state})`}
    >
      {/* Ambient soft radial aura */}
      <span
        aria-hidden="true"
        className={`absolute inset-0 rounded-full ${
          state === "listening" || state === "speaking" ? animClass : "nova-orb-idle"
        }`}
        style={{
          background: `radial-gradient(circle, ${haloColor} 0%, transparent 72%)`,
        }}
      />

      {/* Concentric Cyan HUD Reticle Ring (used on Phone / Camera HUD & hero) */}
      {hudRings && (
        <span
          aria-hidden="true"
          className="absolute inset-[-4px] rounded-full border border-dashed border-cyan-300/45 nova-hud-reticle pointer-events-none"
        />
      )}

      {/* Precision orbital rim (rotates smoothly when thinking, pulses when listening/speaking) */}
      <span
        aria-hidden="true"
        className={`absolute rounded-full border ${
          state === "thinking"
            ? "nova-orb-think border-violet-300/65 border-t-sky-300 border-r-transparent"
            : state === "listening"
            ? "nova-orb-listen border-sky-300/70"
            : state === "speaking"
            ? "nova-orb-speak border-emerald-300/70"
            : hudRings
            ? "border-cyan-300/40"
            : "border-white/20"
        }`}
        style={{ width: dims.ring, height: dims.ring }}
      />

      {/* Layered Optical Glass Core */}
      <span
        aria-hidden="true"
        className={`relative rounded-full border border-white/35 shadow-[inset_0_1px_2px_rgba(255,255,255,0.62)] ${
          state === "idle" ? "nova-orb-idle" : ""
        }`}
        style={{
          width: dims.core,
          height: dims.core,
          background: coreGradient,
        }}
      >
        {/* Top-left optical specular glint */}
        <span
          className="absolute rounded-full bg-white/75"
          style={{
            width: Math.max(3, Math.round(dims.core * 0.24)),
            height: Math.max(2, Math.round(dims.core * 0.14)),
            top: Math.max(2, Math.round(dims.core * 0.16)),
            left: Math.max(2, Math.round(dims.core * 0.2)),
            transform: "rotate(-24deg)",
          }}
        />
      </span>
    </span>
  );

  if (onClick) {
    return (
      <button
        type="button"
        onClick={onClick}
        title={title || `NOVA · ${state}`}
        aria-label={ariaLabel || `NOVA AI Orb (${state})`}
        className="inline-flex items-center justify-center rounded-full focus:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/60 cursor-pointer"
      >
        {content}
      </button>
    );
  }

  return (
    <span title={title || `NOVA · ${state}`} className="inline-flex items-center justify-center">
      {content}
    </span>
  );
};
