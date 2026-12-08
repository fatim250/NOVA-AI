import React, { useEffect, useRef, useState } from "react";
import type { JangoMood } from "../types/windowsNotch";

interface JangoCompanionProps {
  mood: JangoMood;
  size?: number;
  isPlayingMusic?: boolean;
  isSpeaking?: boolean;
  gpuAccelerated?: boolean;
  wearSantaHat?: boolean;
  onPoke?: () => void;
  onDoubleClickLove?: () => void;
  onHoverChange?: (hovering: boolean) => void;
}

/**
 * Release 1.20.1 GPU-Accelerated Jango Companion:
 * All iris tracking, eyelid blinks, music dance bounce, and micro-expressions
 * run on compositor-only transform layers (translate3d / scale3d) via rAF refs
 * without triggering React re-renders on pointer movement.
 */
export const JangoCompanion: React.FC<JangoCompanionProps> = ({
  mood,
  size = 34,
  isPlayingMusic = false,
  isSpeaking = false,
  gpuAccelerated = true,
  wearSantaHat = false,
  onPoke,
  onDoubleClickLove,
  onHoverChange,
}) => {
  const containerRef = useRef<HTMLButtonElement | null>(null);
  const leftIrisRef = useRef<SVGGElement | null>(null);
  const rightIrisRef = useRef<SVGGElement | null>(null);
  const bodyRef = useRef<SVGGElement | null>(null);
  const targetLookRef = useRef({ x: 0, y: 0 });
  const currentLookRef = useRef({ x: 0, y: 0 });

  const [isBlinking, setIsBlinking] = useState(false);
  const [pokeSquash, setPokeSquash] = useState(false);

  // Natural randomized blinking timer
  useEffect(() => {
    let active = true;
    let blinkTimeout: number | undefined;
    let reopenTimeout: number | undefined;

    const scheduleBlink = () => {
      if (!active) return;
      const delay = mood === "sleepy" ? 2100 + Math.random() * 1400 : 2800 + Math.random() * 3400;
      blinkTimeout = window.setTimeout(() => {
        if (!active) return;
        setIsBlinking(true);
        reopenTimeout = window.setTimeout(() => {
          if (!active) return;
          setIsBlinking(false);
          scheduleBlink();
        }, mood === "sleepy" ? 260 : 125);
      }, delay);
    };

    scheduleBlink();
    return () => {
      active = false;
      if (blinkTimeout) clearTimeout(blinkTimeout);
      if (reopenTimeout) clearTimeout(reopenTimeout);
    };
  }, [mood]);

  // Smooth mouse-tracking gaze + GPU compositor rAF loop (zero React state churn)
  useEffect(() => {
    const onPointerMove = (e: PointerEvent) => {
      const el = containerRef.current;
      if (!el) return;
      const rect = el.getBoundingClientRect();
      const cx = rect.left + rect.width / 2;
      const cy = rect.top + rect.height / 2;
      const dx = e.clientX - cx;
      const dy = e.clientY - cy;
      const dist = Math.hypot(dx, dy) || 1;
      const clamped = Math.min(1, dist / 260);
      targetLookRef.current = {
        x: (dx / dist) * clamped * 3.1,
        y: (dy / dist) * clamped * 2.4,
      };
    };

    window.addEventListener("pointermove", onPointerMove, { passive: true });

    let rafId = 0;
    const tick = (time: number) => {
      const curr = currentLookRef.current;
      const tgt = mood === "sleepy" ? { x: 0, y: 1.6 } : targetLookRef.current;
      const lerp = gpuAccelerated ? 0.16 : 0.08;
      curr.x += (tgt.x - curr.x) * lerp;
      curr.y += (tgt.y - curr.y) * lerp;

      const tx = curr.x.toFixed(2);
      const ty = curr.y.toFixed(2);
      const irisTransform = `translate3d(${tx}px, ${ty}px, 0)`;

      if (leftIrisRef.current) leftIrisRef.current.style.transform = irisTransform;
      if (rightIrisRef.current) rightIrisRef.current.style.transform = irisTransform;

      if (bodyRef.current) {
        if (isPlayingMusic) {
          const beat = Math.sin(time / 195);
          const tilt = Math.sin(time / 390) * 4.5;
          bodyRef.current.style.transform = `translate3d(0, ${(beat * -1.8).toFixed(2)}px, 0) rotate(${tilt.toFixed(2)}deg)`;
        } else if (isSpeaking) {
          const pulse = 1 + Math.sin(time / 110) * 0.035;
          bodyRef.current.style.transform = `scale3d(${pulse.toFixed(3)}, ${(2 - pulse).toFixed(3)}, 1)`;
        } else if (mood === "sleepy") {
          const breathe = Math.sin(time / 900) * 1.1;
          bodyRef.current.style.transform = `translate3d(0, ${breathe.toFixed(2)}px, 0)`;
        } else {
          bodyRef.current.style.transform = "translate3d(0, 0, 0)";
        }
      }

      rafId = requestAnimationFrame(tick);
    };

    rafId = requestAnimationFrame(tick);
    return () => {
      window.removeEventListener("pointermove", onPointerMove);
      cancelAnimationFrame(rafId);
    };
  }, [mood, isPlayingMusic, isSpeaking, gpuAccelerated]);

  const handleClick = (e: React.MouseEvent) => {
    e.stopPropagation();
    setPokeSquash(true);
    window.setTimeout(() => setPokeSquash(false), 190);
    onPoke?.();
  };

  const handleDoubleClick = (e: React.MouseEvent) => {
    e.stopPropagation();
    onDoubleClickLove?.();
  };

  const accentIris =
    mood === "love"
      ? "#F472B6"
      : mood === "angry"
      ? "#FB7185"
      : mood === "happy"
      ? "#34D399"
      : mood === "sad"
      ? "#60A5FA"
      : mood === "sleepy"
      ? "#A78BFA"
      : "#38BDF8";

  const lidScaleY = isBlinking
    ? 0.08
    : mood === "sleepy"
    ? 0.42
    : mood === "happy" || mood === "love"
    ? 0.88
    : mood === "surprised"
    ? 1.16
    : 1;

  // Eyebrow paths per mood (consistent geometry, crisp expressions)
  const leftBrow =
    mood === "angry"
      ? "M14 15.5 L23 18.5"
      : mood === "sad"
      ? "M14 18.5 L23 15.5"
      : mood === "surprised"
      ? "M14.5 13.5 Q18.5 11.2 22.5 13.5"
      : mood === "happy" || mood === "love"
      ? "M14.5 15 Q18.5 13.2 22.5 15"
      : "M15 16 Q18.5 15.2 22 16";

  const rightBrow =
    mood === "angry"
      ? "M34 15.5 L25 18.5"
      : mood === "sad"
      ? "M34 18.5 L25 15.5"
      : mood === "surprised"
      ? "M25.5 13.5 Q29.5 11.2 33.5 13.5"
      : mood === "happy" || mood === "love"
      ? "M25.5 15 Q29.5 13.2 33.5 15"
      : "M26 16 Q29.5 15.2 33 16";

  const mouthPath =
    mood === "happy"
      ? "M19 32 Q24 36.8 29 32"
      : mood === "love"
      ? "M19.5 32.2 Q24 36.2 28.5 32.2"
      : mood === "sad"
      ? "M19.5 35.5 Q24 31.8 28.5 35.5"
      : mood === "angry"
      ? "M19.5 34.5 Q24 32.2 28.5 34.5"
      : mood === "surprised"
      ? "M22 33.5 A2 2.4 0 1 0 26 33.5 A2 2.4 0 1 0 22 33.5"
      : mood === "sleepy"
      ? "M21.5 33.5 Q24 34.5 26.5 33.5"
      : "M20.5 33.2 Q24 34.8 27.5 33.2";

  return (
    <button
      ref={containerRef}
      type="button"
      onClick={handleClick}
      onDoubleClick={handleDoubleClick}
      onMouseEnter={() => onHoverChange?.(true)}
      onMouseLeave={() => onHoverChange?.(false)}
      title={`Jango (${mood}) — Click to poke, double-click for love`}
      aria-label={`Jango companion, mood ${mood}. Click to poke or double-click for affection.`}
      className="relative shrink-0 rounded-full focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70 select-none cursor-pointer"
      style={{
        width: size,
        height: size,
        transform: pokeSquash ? "scale3d(1.16, 0.86, 1)" : "scale3d(1, 1, 1)",
        transition: "transform 160ms cubic-bezier(0.16, 1, 0.3, 1)",
        willChange: "transform",
      }}
    >
      <svg
        viewBox="0 0 48 48"
        width={size}
        height={size}
        className="overflow-visible block"
      >
        <defs>
          <radialGradient id="jangoShell3d" cx="34%" cy="26%" r="72%">
            <stop offset="0%" stopColor="#3B4254" />
            <stop offset="44%" stopColor="#171B26" />
            <stop offset="86%" stopColor="#090B11" />
            <stop offset="100%" stopColor="#05070B" />
          </radialGradient>
          <linearGradient id="jangoSpecTop" x1="0%" y1="0%" x2="0%" y2="100%">
            <stop offset="0%" stopColor="rgba(255,255,255,0.46)" />
            <stop offset="100%" stopColor="rgba(255,255,255,0)" />
          </linearGradient>
          <radialGradient id="jangoRimGlow" cx="50%" cy="85%" r="55%">
            <stop offset="0%" stopColor={accentIris} stopOpacity="0.34" />
            <stop offset="100%" stopColor={accentIris} stopOpacity="0" />
          </radialGradient>
        </defs>

        <g
          ref={bodyRef}
          style={{
            transformOrigin: "24px 24px",
            willChange: "transform",
          }}
        >
          {/* Ambient lower rim light matching active mood */}
          <circle cx="24" cy="24" r="22.5" fill="url(#jangoRimGlow)" />

          {/* 3D Smoked Glass Sphere Body (consistent silhouette across all moods) */}
          <circle
            cx="24"
            cy="24"
            r="21"
            fill="url(#jangoShell3d)"
            stroke="rgba(255,255,255,0.22)"
            strokeWidth="1.2"
          />

          {/* Top 3D Specular Glass Reflection */}
          <ellipse cx="24" cy="11.5" rx="13.5" ry="5.4" fill="url(#jangoSpecTop)" />

          {/* Cheek Blush for Happy / Love */}
          {(mood === "happy" || mood === "love") && (
            <>
              <ellipse cx="13.5" cy="29.5" rx="3.4" ry="1.9" fill="#FB7185" opacity="0.32" />
              <ellipse cx="34.5" cy="29.5" rx="3.4" ry="1.9" fill="#FB7185" opacity="0.32" />
            </>
          )}

          {/* Expressive Eyebrows */}
          <path
            d={leftBrow}
            stroke="rgba(241,245,249,0.78)"
            strokeWidth="1.65"
            strokeLinecap="round"
            fill="none"
          />
          <path
            d={rightBrow}
            stroke="rgba(241,245,249,0.78)"
            strokeWidth="1.65"
            strokeLinecap="round"
            fill="none"
          />

          {/* Left Eye Socket + Blinking Eyelid */}
          <g
            style={{
              transformOrigin: "18px 24px",
              transform: `scale3d(1, ${lidScaleY}, 1)`,
              transition: "transform 110ms ease-out",
            }}
          >
            <ellipse cx="18" cy="24" rx="4.7" ry="5.4" fill="#0B0F19" stroke="rgba(255,255,255,0.16)" strokeWidth="0.8" />
            <g ref={leftIrisRef} style={{ willChange: "transform" }}>
              {mood === "love" ? (
                <path
                  d="M18 26.8 C15.4 24.9 14.8 22.7 16.4 21.8 C17.3 21.3 17.8 21.9 18 22.5 C18.2 21.9 18.7 21.3 19.6 21.8 C21.2 22.7 20.6 24.9 18 26.8 Z"
                  fill="#F472B6"
                />
              ) : (
                <>
                  <circle cx="18" cy="24" r="3.1" fill={accentIris} />
                  <circle cx="18" cy="24" r="1.45" fill="#05070B" />
                  <circle cx="16.9" cy="22.6" r="1.05" fill="#FFFFFF" opacity="0.92" />
                  <circle cx="19.3" cy="25.2" r="0.55" fill="#FFFFFF" opacity="0.6" />
                </>
              )}
            </g>
          </g>

          {/* Right Eye Socket + Blinking Eyelid */}
          <g
            style={{
              transformOrigin: "30px 24px",
              transform: `scale3d(1, ${lidScaleY}, 1)`,
              transition: "transform 110ms ease-out",
            }}
          >
            <ellipse cx="30" cy="24" rx="4.7" ry="5.4" fill="#0B0F19" stroke="rgba(255,255,255,0.16)" strokeWidth="0.8" />
            <g ref={rightIrisRef} style={{ willChange: "transform" }}>
              {mood === "love" ? (
                <path
                  d="M30 26.8 C27.4 24.9 26.8 22.7 28.4 21.8 C29.3 21.3 29.8 21.9 30 22.5 C30.2 21.9 30.7 21.3 31.6 21.8 C33.2 22.7 32.6 24.9 30 26.8 Z"
                  fill="#F472B6"
                />
              ) : (
                <>
                  <circle cx="30" cy="24" r="3.1" fill={accentIris} />
                  <circle cx="30" cy="24" r="1.45" fill="#05070B" />
                  <circle cx="28.9" cy="22.6" r="1.05" fill="#FFFFFF" opacity="0.92" />
                  <circle cx="31.3" cy="25.2" r="0.55" fill="#FFFFFF" opacity="0.6" />
                </>
              )}
            </g>
          </g>

          {/* Expressive Mouth */}
          <path
            d={mouthPath}
            stroke="rgba(241,245,249,0.88)"
            strokeWidth="1.75"
            strokeLinecap="round"
            fill={mood === "surprised" ? "rgba(15,23,42,0.8)" : "none"}
          />

          {/* December Santa Hat */}
          {wearSantaHat && (
            <g transform="translate(0, -3) rotate(-10 24 10)">
              {/* Red velvet hat body */}
              <path
                d="M 10,12 C 13,0 24,-6 34,1 C 38,3.5 40.5,8.5 39,12 C 34,8 28,9 24,9 C 18,9 14,10 10,12 Z"
                fill="#DC2626"
                stroke="#991B1B"
                strokeWidth="0.7"
              />
              {/* Hat highlight fold */}
              <path
                d="M 15,7 C 19,1.5 26,-1 32,2.5"
                stroke="rgba(255,255,255,0.28)"
                strokeWidth="1.2"
                strokeLinecap="round"
                fill="none"
              />
              {/* Fluffy white cuff brim */}
              <rect
                x="8.5"
                y="9.2"
                width="29"
                height="5.2"
                rx="2.6"
                fill="#F8FAFC"
                stroke="#CBD5E1"
                strokeWidth="0.6"
              />
              {/* Fluffy white pom-pom */}
              <circle
                cx="40.5"
                cy="11.5"
                r="3.3"
                fill="#FFFFFF"
                stroke="#CBD5E1"
                strokeWidth="0.55"
              />
            </g>
          )}

          {/* Subtle Sleepy Indicator */}
          {mood === "sleepy" && (
            <text
              x="35.5"
              y="12"
              fill="#C4B5FD"
              fontSize="8.5"
              fontWeight="600"
              fontFamily="JetBrains Mono, monospace"
            >
              z
            </text>
          )}
        </g>
      </svg>
    </button>
  );
};
