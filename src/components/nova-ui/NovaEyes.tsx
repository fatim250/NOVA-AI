import React from "react";

export type NovaEyeState =
  | "idle"
  | "listening"
  | "thinking"
  | "responding"
  | "executing"
  | "success"
  | "warning"
  | "error"
  | "paused";

export type NovaEyeSize = "xs" | "sm" | "md" | "lg";

interface NovaEyesProps {
  state?: NovaEyeState;
  size?: NovaEyeSize;
  reducedMotion?: boolean;
  showLabel?: boolean;
  className?: string;
}

const EYE_STATE_META: Record<
  NovaEyeState,
  { label: string; iris: string; rim: string; pupilX: number; pupilY: number; lidScaleY: number; animClass: string }
> = {
  idle: {
    label: "Ready",
    iris: "#7dd3fc",
    rim: "rgba(125, 211, 252, 0.28)",
    pupilX: 0,
    pupilY: 0,
    lidScaleY: 1,
    animClass: "nova-eyes-idle",
  },
  listening: {
    label: "Listening",
    iris: "#38bdf8",
    rim: "rgba(56, 189, 248, 0.52)",
    pupilX: 0,
    pupilY: -1,
    lidScaleY: 1.08,
    animClass: "nova-eyes-listen",
  },
  thinking: {
    label: "Thinking",
    iris: "#c4b5fd",
    rim: "rgba(196, 181, 253, 0.48)",
    pupilX: 4,
    pupilY: -2,
    lidScaleY: 0.78,
    animClass: "nova-eyes-think",
  },
  responding: {
    label: "Responding",
    iris: "#34d399",
    rim: "rgba(52, 211, 153, 0.5)",
    pupilX: 0,
    pupilY: 0,
    lidScaleY: 1.02,
    animClass: "nova-eyes-respond",
  },
  executing: {
    label: "Executing",
    iris: "#60a5fa",
    rim: "rgba(96, 165, 250, 0.54)",
    pupilX: 0,
    pupilY: 1.5,
    lidScaleY: 0.72,
    animClass: "nova-eyes-execute",
  },
  success: {
    label: "Verified",
    iris: "#34d399",
    rim: "rgba(52, 211, 153, 0.52)",
    pupilX: 0,
    pupilY: -1,
    lidScaleY: 0.88,
    animClass: "nova-eyes-success",
  },
  warning: {
    label: "Attention",
    iris: "#fbbf24",
    rim: "rgba(251, 191, 36, 0.55)",
    pupilX: 0,
    pupilY: 0,
    lidScaleY: 0.68,
    animClass: "",
  },
  error: {
    label: "Error",
    iris: "#fb7185",
    rim: "rgba(251, 113, 133, 0.58)",
    pupilX: 0,
    pupilY: 0,
    lidScaleY: 0.58,
    animClass: "nova-eyes-error",
  },
  paused: {
    label: "Paused",
    iris: "#94a3b8",
    rim: "rgba(148, 163, 184, 0.28)",
    pupilX: 0,
    pupilY: 2,
    lidScaleY: 0.22,
    animClass: "",
  },
};

const SIZE_DIMS: Record<NovaEyeSize, { w: number; h: number; pad: string; radius: string }> = {
  xs: { w: 34, h: 16, pad: "px-1.5 py-1", radius: "rounded-md" },
  sm: { w: 48, h: 22, pad: "px-2 py-1.5", radius: "rounded-lg" },
  md: { w: 72, h: 32, pad: "px-3.5 py-2.5", radius: "rounded-xl" },
  lg: { w: 124, h: 52, pad: "px-5 py-3.5", radius: "rounded-2xl" },
};

/**
 * NOVA Signature Animated Eyes.
 * Lightweight SVG + compositor-only (transform/opacity) dual-aperture expression system
 * bound strictly to real application states. Zero camera access, zero eye tracking,
 * full reduced-motion support.
 */
export const NovaEyes: React.FC<NovaEyesProps> = ({
  state = "idle",
  size = "md",
  reducedMotion = false,
  showLabel = false,
  className = "",
}) => {
  const meta = EYE_STATE_META[state];
  const dims = SIZE_DIMS[size];
  const anim = reducedMotion ? "" : meta.animClass;

  const isSuccess = state === "success";
  const isError = state === "error";
  const isWarning = state === "warning";

  const renderSingleEye = (cx: number, key: string) => (
    <g key={key} transform={`translate(${cx} 26)`}>
      {/* Aperture lid container — compositor scaleY reflects state posture */}
      <g
        style={{
          transformOrigin: "0px 0px",
          transform: `scaleY(${meta.lidScaleY})`,
          transition: reducedMotion
            ? "none"
            : "transform 220ms cubic-bezier(0.16, 1, 0.3, 1)",
        }}
      >
        <g className={anim}>
          {/* Sculpted eye silhouette */}
          {isSuccess ? (
            <path
              d="M -18 5 Q 0 -14 18 5"
              fill="none"
              stroke={meta.iris}
              strokeWidth="4.5"
              strokeLinecap="round"
            />
          ) : isError ? (
            <>
              <rect
                x="-19"
                y="-11"
                width="38"
                height="22"
                rx="11"
                fill="rgba(251, 113, 133, 0.14)"
                stroke={meta.iris}
                strokeWidth="2.4"
              />
              <line x1="-10" y1="0" x2="10" y2="0" stroke={meta.iris} strokeWidth="3.2" strokeLinecap="round" />
            </>
          ) : isWarning ? (
            <>
              <rect
                x="-19"
                y="-12"
                width="38"
                height="24"
                rx="10"
                fill="rgba(251, 191, 36, 0.14)"
                stroke={meta.iris}
                strokeWidth="2.2"
              />
              <circle cx="0" cy="-2" r="2.8" fill={meta.iris} />
              <rect x="-1.8" y="3.5" width="3.6" height="5" rx="1.8" fill={meta.iris} />
            </>
          ) : (
            <>
              <rect
                x="-19"
                y="-13"
                width="38"
                height="26"
                rx="13"
                fill="rgba(248, 250, 252, 0.06)"
                stroke={meta.iris}
                strokeWidth="2.2"
              />
              <g
                className={state === "thinking" && !reducedMotion ? "nova-eyes-pupil-scan" : ""}
                style={{
                  transform: `translate(${meta.pupilX}px, ${meta.pupilY}px)`,
                  transition: reducedMotion
                    ? "none"
                    : "transform 220ms cubic-bezier(0.16, 1, 0.3, 1)",
                }}
              >
                <circle cx="0" cy="0" r="6.8" fill={meta.iris} />
                <circle cx="-2.2" cy="-2.2" r="2" fill="#f8fafc" opacity="0.88" />
              </g>
            </>
          )}
        </g>
      </g>
    </g>
  );

  return (
    <span
      className={`inline-flex items-center gap-2.5 shrink-0 select-none ${className}`}
      role="status"
      aria-live="polite"
      aria-label={`NOVA state: ${meta.label}`}
    >
      <span
        className={`inline-flex items-center justify-center bg-[#06080d] ${dims.pad} ${dims.radius} border transition-colors duration-200`}
        style={{ borderColor: meta.rim }}
      >
        <svg
          width={dims.w}
          height={dims.h}
          viewBox="0 0 124 52"
          fill="none"
          aria-hidden="true"
          className="block"
        >
          {renderSingleEye(33, "left")}
          {renderSingleEye(91, "right")}
        </svg>
      </span>
      {showLabel && (
        <span className="text-xs font-medium text-slate-200 whitespace-nowrap">
          {meta.label}
        </span>
      )}
    </span>
  );
};
