import React from "react";

export type NovaOrbState = "idle" | "listening" | "thinking" | "speaking";
export type NovaOrbSize = "xs" | "sm" | "md" | "lg";

interface NovaOrbProps {
  state?: NovaOrbState;
  size?: NovaOrbSize;
  onClick?: () => void;
  title?: string;
  ariaLabel?: string;
  className?: string;
}

const SIZE_MAP: Record<NovaOrbSize, { box: number; core: number; ring: number }> = {
  xs: { box: 24, core: 14, ring: 22 },
  sm: { box: 32, core: 18, ring: 30 },
  md: { box: 44, core: 26, ring: 40 },
  lg: { box: 84, core: 52, ring: 78 },
};

/**
 * Reusable NOVA AI Orb:
 * Layered luminous cyan/violet optical core with 4 lightweight compositor-only states
 * (idle, listening, thinking, speaking) safe for modest Windows & mobile GPUs.
 */
export const NovaOrb: React.FC<NovaOrbProps> = ({
  state = "idle",
  size = "sm",
  onClick,
  title,
  ariaLabel,
  className = "",
}) => {
  const dims = SIZE_MAP[size];

  const haloColor =
    state === "speaking"
      ? "rgba(52, 211, 153, 0.34)"
      : state === "thinking"
      ? "rgba(139, 92, 246, 0.38)"
      : state === "listening"
      ? "rgba(56, 189, 248, 0.42)"
      : "rgba(56, 189, 248, 0.24)";

  const coreGradient =
    state === "speaking"
      ? "radial-gradient(circle at 32% 28%, #ecfeff 0%, #34d399 42%, #0ea5e9 78%, #1e1b4b 100%)"
      : state === "thinking"
      ? "radial-gradient(circle at 32% 28%, #f5f3ff 0%, #8b5cf6 46%, #38bdf8 82%, #0f172a 100%)"
      : state === "listening"
      ? "radial-gradient(circle at 32% 28%, #f0f9ff 0%, #38bdf8 46%, #6366f1 84%, #0f172a 100%)"
      : "radial-gradient(circle at 32% 28%, #e0f2fe 0%, #38bdf8 40%, #8b5cf6 82%, #0b1020 100%)";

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

      {/* Precision orbital rim (rotates smoothly when thinking, pulses when listening/speaking) */}
      <span
        aria-hidden="true"
        className={`absolute rounded-full border ${
          state === "thinking"
            ? "nova-orb-think border-violet-300/60 border-t-sky-300 border-r-transparent"
            : state === "listening"
            ? "nova-orb-listen border-sky-300/65"
            : state === "speaking"
            ? "nova-orb-speak border-emerald-300/65"
            : "border-white/15"
        }`}
        style={{ width: dims.ring, height: dims.ring }}
      />

      {/* Layered Optical Glass Core */}
      <span
        aria-hidden="true"
        className={`relative rounded-full border border-white/30 shadow-[inset_0_1px_2px_rgba(255,255,255,0.55)] ${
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
