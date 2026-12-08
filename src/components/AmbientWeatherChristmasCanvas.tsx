import React, { useEffect, useRef } from "react";
import {
  computeMoonPhase,
  computeSunPosition,
  isDecemberMonth,
  type LocalWeatherSnapshot,
} from "../utils/weatherAndChristmas";

interface AmbientWeatherChristmasCanvasProps {
  weather: LocalWeatherSnapshot;
  effectiveDate?: Date;
  weatherEnabled: boolean;
  christmasEnabled: boolean;
}

interface StarParticle {
  x: number;
  y: number;
  r: number;
  phase: number;
  speed: number;
  alpha: number;
}

interface CloudItem {
  x: number;
  y: number;
  scale: number;
  speed: number;
  opacity: number;
  layer: number;
}

interface RainDrop {
  x: number;
  y: number;
  len: number;
  speed: number;
  alpha: number;
}

interface RainSplash {
  x: number;
  y: number;
  radius: number;
  maxRadius: number;
  alpha: number;
}

interface SnowFlake {
  x: number;
  y: number;
  r: number;
  speedY: number;
  driftPhase: number;
  driftAmp: number;
  depth: 0 | 1 | 2;
  alpha: number;
}

interface WindStreak {
  x: number;
  y: number;
  len: number;
  speed: number;
  curve: number;
  alpha: number;
}

interface LightningBolt {
  segments: Array<{ x1: number; y1: number; x2: number; y2: number; width: number }>;
  alpha: number;
}

function lerp(a: number, b: number, t: number): number {
  return a + (b - a) * Math.max(0, Math.min(1, t));
}

function lerpColor(
  c1: [number, number, number],
  c2: [number, number, number],
  t: number
): [number, number, number] {
  return [
    Math.round(lerp(c1[0], c2[0], t)),
    Math.round(lerp(c1[1], c2[1], t)),
    Math.round(lerp(c1[2], c2[2], t)),
  ];
}

function rgb(c: [number, number, number], alpha = 1): string {
  return `rgba(${c[0]}, ${c[1]}, ${c[2]}, ${alpha})`;
}

export const AmbientWeatherChristmasCanvas: React.FC<AmbientWeatherChristmasCanvasProps> = ({
  weather,
  effectiveDate,
  weatherEnabled,
  christmasEnabled,
}) => {
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const propsRef = useRef({ weather, effectiveDate, weatherEnabled, christmasEnabled });
  propsRef.current = { weather, effectiveDate, weatherEnabled, christmasEnabled };

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    let width = window.innerWidth;
    let height = window.innerHeight;
    let dpr = Math.min(window.devicePixelRatio || 1, 2);

    const resize = () => {
      width = window.innerWidth;
      height = window.innerHeight;
      dpr = Math.min(window.devicePixelRatio || 1, 2);
      canvas.width = Math.max(1, Math.floor(width * dpr));
      canvas.height = Math.max(1, Math.floor(height * dpr));
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    };
    resize();
    window.addEventListener("resize", resize);

    // Deterministic-feeling seeded stars
    const stars: StarParticle[] = Array.from({ length: 120 }, (_, i) => ({
      x: ((i * 73.137) % 100) / 100,
      y: ((i * 31.791) % 68) / 100 + 0.03,
      r: 0.7 + ((i * 19) % 10) * 0.16,
      phase: (i * 1.37) % (Math.PI * 2),
      speed: 0.8 + ((i * 7) % 10) * 0.18,
      alpha: 0.45 + ((i * 13) % 10) * 0.055,
    }));

    const clouds: CloudItem[] = Array.from({ length: 10 }, (_, i) => ({
      x: (i / 10) * 1.25 - 0.1,
      y: 0.1 + (i % 4) * 0.095 + ((i * 17) % 7) * 0.01,
      scale: 0.75 + (i % 3) * 0.34,
      speed: 0.008 + (i % 3) * 0.0045,
      opacity: 0.28 + (i % 3) * 0.16,
      layer: i % 3,
    }));

    const raindrops: RainDrop[] = Array.from({ length: 170 }, () => ({
      x: Math.random() * width,
      y: Math.random() * height,
      len: 14 + Math.random() * 18,
      speed: 620 + Math.random() * 340,
      alpha: 0.22 + Math.random() * 0.4,
    }));

    const splashes: RainSplash[] = [];

    const snowflakes: SnowFlake[] = Array.from({ length: 135 }, (_, i) => {
      const depth = (i % 3) as 0 | 1 | 2;
      return {
        x: Math.random() * width,
        y: Math.random() * height,
        r: depth === 0 ? 1.4 + Math.random() * 1.2 : depth === 1 ? 2.6 + Math.random() * 1.8 : 4.2 + Math.random() * 2.8,
        speedY: depth === 0 ? 22 + Math.random() * 14 : depth === 1 ? 44 + Math.random() * 24 : 74 + Math.random() * 32,
        driftPhase: Math.random() * Math.PI * 2,
        driftAmp: depth === 0 ? 14 : depth === 1 ? 26 : 42,
        depth,
        alpha: depth === 0 ? 0.38 : depth === 1 ? 0.68 : 0.9,
      };
    });

    const windStreaks: WindStreak[] = Array.from({ length: 24 }, () => ({
      x: Math.random() * width,
      y: height * (0.12 + Math.random() * 0.72),
      len: 110 + Math.random() * 190,
      speed: 380 + Math.random() * 340,
      curve: (Math.random() - 0.5) * 26,
      alpha: 0.14 + Math.random() * 0.24,
    }));

    let lightning: LightningBolt | null = null;
    let nextLightningSec = 2.6;
    let flashAlpha = 0;

    // Offscreen moon buffer so shadow compositing never punches holes in the sky
    const moonCanvas = document.createElement("canvas");
    moonCanvas.width = 220;
    moonCanvas.height = 220;
    const moonCtx = moonCanvas.getContext("2d");

    const spawnLightning = () => {
      const startX = width * (0.16 + Math.random() * 0.68);
      const startY = height * 0.08;
      const segments: LightningBolt["segments"] = [];
      let cx = startX;
      let cy = startY;
      const steps = 11;
      for (let i = 0; i < steps; i++) {
        const nx = cx + (Math.random() - 0.5) * 68;
        const ny = cy + (height * 0.68) / steps;
        segments.push({ x1: cx, y1: cy, x2: nx, y2: ny, width: Math.max(1.2, 4.2 - i * 0.26) });
        // Occasional branch
        if (i > 1 && i < steps - 2 && Math.random() < 0.42) {
          const bx = nx + (Math.random() < 0.5 ? -1 : 1) * (34 + Math.random() * 54);
          const by = ny + 38 + Math.random() * 58;
          segments.push({ x1: nx, y1: ny, x2: bx, y2: by, width: 1.5 });
        }
        cx = nx;
        cy = ny;
      }
      lightning = { segments, alpha: 1 };
      flashAlpha = 0.36;
    };

    const drawCloud = (cx: number, cy: number, scale: number, fill: string) => {
      ctx.save();
      ctx.translate(cx, cy);
      ctx.scale(scale, scale);
      ctx.fillStyle = fill;
      ctx.beginPath();
      ctx.arc(-58, 12, 34, 0, Math.PI * 2);
      ctx.arc(-18, -4, 48, 0, Math.PI * 2);
      ctx.arc(32, 0, 42, 0, Math.PI * 2);
      ctx.arc(72, 16, 30, 0, Math.PI * 2);
      ctx.arc(6, 22, 36, 0, Math.PI * 2);
      ctx.fill();
      ctx.restore();
    };

    const drawSun = (x: number, y: number, goldenFactor: number, overcastDim: number) => {
      const sunRadius = Math.min(width, height) * 0.072;
      const discCore = lerpColor([255, 250, 220], [255, 166, 78], goldenFactor);
      const discEdge = lerpColor([255, 214, 112], [255, 92, 36], goldenFactor);
      const glowOuter = lerpColor([255, 200, 110], [255, 102, 42], goldenFactor);
      const intensity = 1 - overcastDim * 0.55;

      // Huge atmospheric halo
      const halo = ctx.createRadialGradient(x, y, sunRadius * 0.3, x, y, sunRadius * 4.8);
      halo.addColorStop(0, rgb(discEdge, 0.58 * intensity));
      halo.addColorStop(0.32, rgb(glowOuter, 0.24 * intensity));
      halo.addColorStop(0.68, rgb(glowOuter, 0.08 * intensity));
      halo.addColorStop(1, "rgba(255,140,60,0)");
      ctx.fillStyle = halo;
      ctx.beginPath();
      ctx.arc(x, y, sunRadius * 4.8, 0, Math.PI * 2);
      ctx.fill();

      // Solar disc
      const discGrad = ctx.createRadialGradient(
        x - sunRadius * 0.18,
        y - sunRadius * 0.18,
        sunRadius * 0.08,
        x,
        y,
        sunRadius
      );
      discGrad.addColorStop(0, rgb(discCore, 0.98 * intensity));
      discGrad.addColorStop(0.75, rgb(discEdge, 0.95 * intensity));
      discGrad.addColorStop(1, rgb(discEdge, 0.2 * intensity));
      ctx.fillStyle = discGrad;
      ctx.beginPath();
      ctx.arc(x, y, sunRadius, 0, Math.PI * 2);
      ctx.fill();
    };

    const drawRealMoon = (x: number, y: number, phase: number, overcastDim: number) => {
      if (!moonCtx) return;
      const r = Math.min(width, height) * 0.062;
      const alpha = 1 - overcastDim * 0.52;

      // Soft lunar halo
      const halo = ctx.createRadialGradient(x, y, r * 0.4, x, y, r * 3.6);
      halo.addColorStop(0, `rgba(218, 234, 255, ${0.34 * alpha})`);
      halo.addColorStop(0.45, `rgba(165, 198, 255, ${0.12 * alpha})`);
      halo.addColorStop(1, "rgba(140, 180, 255, 0)");
      ctx.fillStyle = halo;
      ctx.beginPath();
      ctx.arc(x, y, r * 3.6, 0, Math.PI * 2);
      ctx.fill();

      // Draw real phase onto offscreen buffer
      const size = moonCanvas.width;
      const cx = size / 2;
      const cy = size / 2;
      const mr = size * 0.42;
      moonCtx.clearRect(0, 0, size, size);

      // Subtle earthshine dark lunar disc
      moonCtx.fillStyle = "rgba(180, 200, 232, 0.14)";
      moonCtx.beginPath();
      moonCtx.arc(cx, cy, mr, 0, Math.PI * 2);
      moonCtx.fill();

      // Clip to circular moon limb and paint illuminated portion
      moonCtx.save();
      moonCtx.beginPath();
      moonCtx.arc(cx, cy, mr, 0, Math.PI * 2);
      moonCtx.clip();

      // Base illuminated lunar surface
      const moonGrad = moonCtx.createRadialGradient(
        cx - mr * 0.25,
        cy - mr * 0.25,
        mr * 0.1,
        cx,
        cy,
        mr * 1.05
      );
      moonGrad.addColorStop(0, "#FFFDF6");
      moonGrad.addColorStop(0.7, "#E8EFFB");
      moonGrad.addColorStop(1, "#BCCAE3");

      // Compute illuminated shape using waxing/waning semicircle + terminator ellipse
      const waxing = phase < 0.5;
      const k = Math.cos(phase * Math.PI * 2); // 1 at new, 0 at quarters, -1 at full
      const termRx = Math.abs(k) * mr;

      moonCtx.beginPath();
      if (waxing) {
        // Right side lit
        moonCtx.arc(cx, cy, mr, -Math.PI / 2, Math.PI / 2, false);
        moonCtx.ellipse(cx, cy, termRx, mr, 0, Math.PI / 2, -Math.PI / 2, k < 0);
      } else {
        // Left side lit
        moonCtx.arc(cx, cy, mr, Math.PI / 2, (3 * Math.PI) / 2, false);
        moonCtx.ellipse(cx, cy, termRx, mr, 0, -Math.PI / 2, Math.PI / 2, k < 0);
      }
      moonCtx.closePath();
      moonCtx.fillStyle = moonGrad;
      moonCtx.fill();

      // Subtle lunar craters clipped inside lit area
      moonCtx.globalCompositeOperation = "source-atop";
      const craters: Array<[number, number, number]> = [
        [-0.28, -0.18, 0.16],
        [0.24, -0.26, 0.12],
        [0.14, 0.2, 0.19],
        [-0.14, 0.34, 0.1],
        [0.36, 0.04, 0.11],
      ];
      moonCtx.fillStyle = "rgba(130, 148, 178, 0.2)";
      for (const [dx, dy, cr] of craters) {
        moonCtx.beginPath();
        moonCtx.arc(cx + dx * mr, cy + dy * mr, cr * mr, 0, Math.PI * 2);
        moonCtx.fill();
      }
      moonCtx.restore();

      ctx.save();
      ctx.globalAlpha = alpha;
      ctx.drawImage(moonCanvas, x - r * 1.18, y - r * 1.18, r * 2.36, r * 2.36);
      ctx.restore();
    };

    const drawChristmasLightsTop = (t: number) => {
      const bulbCount = Math.max(16, Math.min(34, Math.floor(width / 46)));
      const palette = [
        { core: "#FF4D5E", glow: "rgba(255, 77, 94, 0.65)" },
        { core: "#FFD152", glow: "rgba(255, 209, 82, 0.65)" },
        { core: "#34D399", glow: "rgba(52, 211, 153, 0.62)" },
        { core: "#38BDF8", glow: "rgba(56, 189, 248, 0.62)" },
        { core: "#FB923C", glow: "rgba(251, 146, 60, 0.65)" },
      ];

      // Draped dark evergreen cord with gentle scalloped swags
      ctx.save();
      ctx.strokeStyle = "rgba(22, 48, 34, 0.9)";
      ctx.lineWidth = 2.6;
      ctx.beginPath();
      const swags = 4;
      const swagW = width / swags;
      for (let s = 0; s < swags; s++) {
        const sx = s * swagW;
        const ex = (s + 1) * swagW;
        if (s === 0) ctx.moveTo(sx, 6);
        ctx.quadraticCurveTo(sx + swagW * 0.5, 42, ex, 6);
      }
      ctx.stroke();

      // Twinkling bulbs hanging along the swags
      for (let i = 0; i <= bulbCount; i++) {
        const u = i / bulbCount;
        const bx = u * width;
        const localSwag = (u * swags) % 1;
        const sag = 4 * localSwag * (1 - localSwag);
        const by = 6 + sag * 18;
        const color = palette[i % palette.length];
        const twinkle = 0.52 + 0.48 * Math.sin(t * 2.8 + i * 1.15);

        // Socket
        ctx.fillStyle = "#1F2937";
        ctx.fillRect(bx - 2.2, by - 1, 4.4, 5);

        // Warm halo bloom
        const glowR = 16 + twinkle * 11;
        const grad = ctx.createRadialGradient(bx, by + 9, 1, bx, by + 9, glowR);
        grad.addColorStop(0, color.glow);
        grad.addColorStop(1, "rgba(0,0,0,0)");
        ctx.save();
        ctx.globalAlpha = 0.45 + twinkle * 0.55;
        ctx.fillStyle = grad;
        ctx.beginPath();
        ctx.arc(bx, by + 9, glowR, 0, Math.PI * 2);
        ctx.fill();

        // Glass bulb
        ctx.fillStyle = color.core;
        ctx.beginPath();
        ctx.ellipse(bx, by + 8.5, 4.2, 6.2, 0, 0, Math.PI * 2);
        ctx.fill();

        // Bright filament glint
        ctx.fillStyle = "rgba(255, 255, 255, 0.85)";
        ctx.beginPath();
        ctx.arc(bx - 1.2, by + 6.5, 1.3, 0, Math.PI * 2);
        ctx.fill();
        ctx.restore();
      }
      ctx.restore();
    };

    const drawSnowbankAndTree = (t: number) => {
      const bankHeight = Math.max(54, Math.min(96, height * 0.11));

      // Back gentle snow hill
      ctx.save();
      const backGrad = ctx.createLinearGradient(0, height - bankHeight * 1.4, 0, height);
      backGrad.addColorStop(0, "rgba(214, 232, 252, 0.85)");
      backGrad.addColorStop(1, "rgba(182, 208, 238, 0.94)");
      ctx.fillStyle = backGrad;
      ctx.beginPath();
      ctx.moveTo(0, height);
      ctx.lineTo(0, height - bankHeight * 0.72);
      ctx.bezierCurveTo(
        width * 0.25,
        height - bankHeight * 1.25,
        width * 0.55,
        height - bankHeight * 0.42,
        width,
        height - bankHeight * 0.92
      );
      ctx.lineTo(width, height);
      ctx.closePath();
      ctx.fill();

      // Decorated Christmas Tree anchored on the right-hand snowbank
      const treeH = Math.max(190, Math.min(310, height * 0.36));
      const treeW = treeH * 0.62;
      const tx = width - Math.max(108, treeW * 0.78);
      const baseY = height - bankHeight * 0.48;

      // Trunk
      ctx.fillStyle = "#4A2E1B";
      ctx.fillRect(tx - treeW * 0.08, baseY - treeH * 0.14, treeW * 0.16, treeH * 0.16);

      // 4 lush layered evergreen tiers
      const tiers = [
        { topY: baseY - treeH * 0.56, botY: baseY - treeH * 0.11, halfW: treeW * 0.5 },
        { topY: baseY - treeH * 0.74, botY: baseY - treeH * 0.32, halfW: treeW * 0.41 },
        { topY: baseY - treeH * 0.89, botY: baseY - treeH * 0.53, halfW: treeW * 0.31 },
        { topY: baseY - treeH * 1.0, botY: baseY - treeH * 0.71, halfW: treeW * 0.2 },
      ];
      for (let i = 0; i < tiers.length; i++) {
        const tier = tiers[i];
        const boughGrad = ctx.createLinearGradient(tx - tier.halfW, tier.topY, tx + tier.halfW, tier.botY);
        boughGrad.addColorStop(0, "#1E6B45");
        boughGrad.addColorStop(0.55, "#114B30");
        boughGrad.addColorStop(1, "#092D1D");
        ctx.fillStyle = boughGrad;
        ctx.beginPath();
        ctx.moveTo(tx, tier.topY);
        ctx.quadraticCurveTo(tx + tier.halfW * 0.55, (tier.topY + tier.botY) * 0.54, tx + tier.halfW, tier.botY);
        ctx.quadraticCurveTo(tx, tier.botY + 12, tx - tier.halfW, tier.botY);
        ctx.quadraticCurveTo(tx - tier.halfW * 0.55, (tier.topY + tier.botY) * 0.54, tx, tier.topY);
        ctx.closePath();
        ctx.fill();

        // Soft snow frosting along lower bough ridge
        ctx.strokeStyle = "rgba(235, 246, 255, 0.52)";
        ctx.lineWidth = 3;
        ctx.beginPath();
        ctx.moveTo(tx - tier.halfW * 0.86, tier.botY - 1);
        ctx.quadraticCurveTo(tx, tier.botY + 9, tx + tier.halfW * 0.86, tier.botY - 1);
        ctx.stroke();
      }

      // Golden garland draped across boughs
      ctx.strokeStyle = "rgba(255, 218, 117, 0.72)";
      ctx.lineWidth = 2;
      const garlands = [
        [0.18, 0.76],
        [0.29, 0.56],
        [0.39, 0.36],
      ];
      for (const [hwRatio, yRatio] of garlands) {
        const gy = baseY - treeH * yRatio;
        const ghw = treeW * hwRatio;
        ctx.beginPath();
        ctx.moveTo(tx - ghw, gy - 4);
        ctx.quadraticCurveTo(tx, gy + 16, tx + ghw, gy - 6);
        ctx.stroke();
      }

      // Ornaments & twinkling fairy lights on the tree
      const ornaments: Array<[number, number, string, number]> = [
        [-0.08, 0.82, "#EF4444", 4.6],
        [0.09, 0.76, "#FBBF24", 4.5],
        [-0.17, 0.65, "#38BDF8", 5.0],
        [0.04, 0.61, "#EF4444", 5.2],
        [0.2, 0.58, "#F472B6", 4.8],
        [-0.25, 0.45, "#FBBF24", 5.4],
        [-0.05, 0.43, "#34D399", 5.2],
        [0.14, 0.41, "#EF4444", 5.4],
        [0.28, 0.37, "#38BDF8", 5.0],
        [-0.31, 0.25, "#EF4444", 5.6],
        [-0.11, 0.24, "#FBBF24", 5.6],
        [0.1, 0.22, "#38BDF8", 5.4],
        [0.32, 0.23, "#F472B6", 5.5],
      ];

      ornaments.forEach(([ox, oy, color, radius], idx) => {
        const px = tx + ox * treeW;
        const py = baseY - oy * treeH;
        const twinkle = 0.55 + 0.45 * Math.sin(t * 3.4 + idx * 1.4);

        // Glow
        const glow = ctx.createRadialGradient(px, py, 1, px, py, radius * 3.2);
        glow.addColorStop(0, color);
        glow.addColorStop(1, "rgba(0,0,0,0)");
        ctx.save();
        ctx.globalAlpha = 0.32 * twinkle;
        ctx.fillStyle = glow;
        ctx.beginPath();
        ctx.arc(px, py, radius * 3.2, 0, Math.PI * 2);
        ctx.fill();
        ctx.restore();

        // Bauble
        ctx.fillStyle = color;
        ctx.beginPath();
        ctx.arc(px, py, radius, 0, Math.PI * 2);
        ctx.fill();
        ctx.fillStyle = "rgba(255,255,255,0.75)";
        ctx.beginPath();
        ctx.arc(px - radius * 0.32, py - radius * 0.32, radius * 0.28, 0, Math.PI * 2);
        ctx.fill();
      });

      // Glowing 5-point Star Topper
      const starY = baseY - treeH * 1.02;
      const starPulse = 0.8 + 0.2 * Math.sin(t * 3.1);
      const starGlow = ctx.createRadialGradient(tx, starY, 2, tx, starY, 34 * starPulse);
      starGlow.addColorStop(0, "rgba(255, 240, 150, 0.92)");
      starGlow.addColorStop(0.45, "rgba(255, 198, 66, 0.38)");
      starGlow.addColorStop(1, "rgba(255, 198, 66, 0)");
      ctx.fillStyle = starGlow;
      ctx.beginPath();
      ctx.arc(tx, starY, 34 * starPulse, 0, Math.PI * 2);
      ctx.fill();

      ctx.fillStyle = "#FFE673";
      ctx.beginPath();
      for (let p = 0; p < 10; p++) {
        const ang = (p * Math.PI) / 5 - Math.PI / 2;
        const rad = p % 2 === 0 ? 13 : 5.5;
        const sx = tx + Math.cos(ang) * rad;
        const sy = starY + Math.sin(ang) * rad;
        if (p === 0) ctx.moveTo(sx, sy);
        else ctx.lineTo(sx, sy);
      }
      ctx.closePath();
      ctx.fill();

      // Wrapped Presents under the tree
      const gifts: Array<{ dx: number; w: number; h: number; box: string; ribbon: string }> = [
        { dx: -treeW * 0.42, w: 30, h: 24, box: "#DC2626", ribbon: "#FDE047" },
        { dx: -treeW * 0.14, w: 26, h: 30, box: "#2563EB", ribbon: "#F8FAFC" },
        { dx: treeW * 0.14, w: 32, h: 22, box: "#059669", ribbon: "#F87171" },
        { dx: treeW * 0.38, w: 22, h: 20, box: "#D97706", ribbon: "#FEF08A" },
      ];
      for (const g of gifts) {
        const gx = tx + g.dx - g.w / 2;
        const gy = baseY - g.h + 6;
        ctx.fillStyle = g.box;
        ctx.fillRect(gx, gy, g.w, g.h);
        // Lid lip
        ctx.fillStyle = "rgba(255,255,255,0.16)";
        ctx.fillRect(gx - 1.5, gy, g.w + 3, 5);
        // Cross ribbons
        ctx.fillStyle = g.ribbon;
        ctx.fillRect(gx + g.w / 2 - 2.5, gy, 5, g.h);
        ctx.fillRect(gx, gy + g.h / 2 - 2, g.w, 4);
        // Ribbon bow
        ctx.beginPath();
        ctx.ellipse(gx + g.w / 2 - 4, gy - 2, 4.5, 2.6, -0.4, 0, Math.PI * 2);
        ctx.ellipse(gx + g.w / 2 + 4, gy - 2, 4.5, 2.6, 0.4, 0, Math.PI * 2);
        ctx.fill();
      }

      // Foreground crisp snowbank overlapping tree base slightly
      const frontGrad = ctx.createLinearGradient(0, height - bankHeight * 0.9, 0, height);
      frontGrad.addColorStop(0, "rgba(241, 248, 255, 0.96)");
      frontGrad.addColorStop(1, "rgba(208, 226, 248, 0.98)");
      ctx.fillStyle = frontGrad;
      ctx.beginPath();
      ctx.moveTo(0, height);
      ctx.lineTo(0, height - bankHeight * 0.48);
      ctx.bezierCurveTo(
        width * 0.22,
        height - bankHeight * 0.85,
        width * 0.62,
        height - bankHeight * 0.2,
        width,
        height - bankHeight * 0.6
      );
      ctx.lineTo(width, height);
      ctx.closePath();
      ctx.fill();

      // Tiny sparkling snow crystals on the snowbank
      for (let i = 0; i < 24; i++) {
        const sx = ((i * 97.3) % 100) * 0.01 * width;
        const sy = height - 8 - ((i * 29) % Math.max(12, Math.floor(bankHeight * 0.42)));
        const glint = 0.25 + 0.75 * Math.max(0, Math.sin(t * 2.6 + i * 2.1));
        ctx.fillStyle = `rgba(255, 255, 255, ${glint * 0.9})`;
        ctx.beginPath();
        ctx.arc(sx, sy, 1.4, 0, Math.PI * 2);
        ctx.fill();
      }
      ctx.restore();
    };

    let rafId = 0;
    let lastTime = performance.now();

    const frame = (nowMs: number) => {
      const dt = Math.min(0.05, Math.max(0.001, (nowMs - lastTime) / 1000));
      lastTime = nowMs;
      const t = nowMs / 1000;

      const {
        weather: curWeather,
        effectiveDate: curDate,
        weatherEnabled: showWeather,
        christmasEnabled: showChristmasFlag,
      } = propsRef.current;

      const activeDate = curDate ?? new Date();
      const showChristmas = showChristmasFlag && isDecemberMonth(activeDate);

      ctx.clearRect(0, 0, width, height);

      if (!showWeather) {
        // Sleek dark standby backdrop when Weather is turned off via Control -> 🌦
        const darkGrad = ctx.createLinearGradient(0, 0, 0, height);
        darkGrad.addColorStop(0, "#05070D");
        darkGrad.addColorStop(1, "#0B101D");
        ctx.fillStyle = darkGrad;
        ctx.fillRect(0, 0, width, height);
      } else {
        const sun = computeSunPosition(activeDate, curWeather.sunriseIso, curWeather.sunsetIso);
        const moon = computeMoonPhase(activeDate);
        const isNight = sun.isNight;
        const kind = curWeather.kind;
        const isStorm = kind === "thunderstorm";
        const isRain = kind === "rain" || isStorm;
        const isSnow = kind === "snow";
        const isFog = kind === "fog";
        const isWind = kind === "wind" || curWeather.windSpeedKmh >= 26;
        const overcastFactor = isStorm
          ? 0.92
          : isRain || isFog
          ? 0.72
          : kind === "cloudy"
          ? 0.62
          : isSnow
          ? 0.5
          : kind === "partly_cloudy"
          ? 0.22
          : 0;

        // 1. Sky Gradient (Day / Sunrise-Sunset Orange / Starry Night / Stormy)
        let topCol: [number, number, number];
        let midCol: [number, number, number];
        let botCol: [number, number, number];

        if (isNight) {
          topCol = [5, 10, 26];
          midCol = [12, 22, 48];
          botCol = lerpColor([22, 36, 68], [86, 46, 54], sun.goldenFactor);
        } else {
          const dayTop: [number, number, number] = [19, 64, 134];
          const dayMid: [number, number, number] = [54, 126, 198];
          const dayBot: [number, number, number] = [132, 185, 228];

          const goldenTop: [number, number, number] = [36, 42, 86];
          const goldenMid: [number, number, number] = [184, 84, 58];
          const goldenBot: [number, number, number] = [245, 148, 72];

          topCol = lerpColor(dayTop, goldenTop, sun.goldenFactor);
          midCol = lerpColor(dayMid, goldenMid, sun.goldenFactor);
          botCol = lerpColor(dayBot, goldenBot, sun.goldenFactor);
        }

        if (overcastFactor > 0) {
          const gloomTop: [number, number, number] = isStorm ? [12, 15, 24] : isNight ? [10, 14, 24] : [48, 60, 78];
          const gloomMid: [number, number, number] = isStorm ? [24, 30, 44] : isNight ? [18, 24, 38] : [76, 90, 108];
          const gloomBot: [number, number, number] = isStorm ? [34, 42, 58] : isNight ? [26, 34, 50] : [112, 124, 140];
          topCol = lerpColor(topCol, gloomTop, overcastFactor);
          midCol = lerpColor(midCol, gloomMid, overcastFactor);
          botCol = lerpColor(botCol, gloomBot, overcastFactor);
        }

        const skyGrad = ctx.createLinearGradient(0, 0, 0, height);
        skyGrad.addColorStop(0, rgb(topCol));
        skyGrad.addColorStop(0.55, rgb(midCol));
        skyGrad.addColorStop(1, rgb(botCol));
        ctx.fillStyle = skyGrad;
        ctx.fillRect(0, 0, width, height);

        // 2. Twinkling Starfield at Night
        if (isNight && overcastFactor < 0.85) {
          const starVisibility = 1 - overcastFactor * 0.9;
          for (const s of stars) {
            const tw = 0.45 + 0.55 * Math.sin(t * s.speed + s.phase);
            ctx.fillStyle = `rgba(235, 244, 255, ${s.alpha * tw * starVisibility})`;
            ctx.beginPath();
            ctx.arc(s.x * width, s.y * height, s.r, 0, Math.PI * 2);
            ctx.fill();
          }
        }

        // 3. Realistic Sun (day) OR Real-Phase Moon (night)
        if (!isNight) {
          drawSun(sun.screenX * width, sun.screenY * height, sun.goldenFactor, overcastFactor);
        } else {
          drawRealMoon(sun.screenX * width, sun.screenY * height, moon.phase, overcastFactor);
        }

        // 4. Drifting Clouds
        const cloudCount =
          kind === "clear"
            ? 2
            : kind === "partly_cloudy" || kind === "wind"
            ? 5
            : clouds.length;
        const windMult = Math.max(0.6, curWeather.windSpeedKmh / 12);
        const cloudColor = isStorm
          ? "rgba(28, 35, 50, 0.72)"
          : isNight
          ? "rgba(56, 72, 104, 0.42)"
          : sun.goldenFactor > 0.35
          ? `rgba(255, 198, 162, ${0.42 + overcastFactor * 0.2})`
          : `rgba(232, 242, 255, ${0.42 + overcastFactor * 0.32})`;

        for (let i = 0; i < cloudCount; i++) {
          const c = clouds[i];
          c.x += c.speed * windMult * dt;
          if (c.x > 1.24) c.x = -0.24;
          ctx.save();
          ctx.globalAlpha = c.opacity * (0.65 + overcastFactor * 0.55);
          drawCloud(c.x * width, c.y * height, c.scale * (width / 1150 + 0.55), cloudColor);
          ctx.restore();
        }

        // 5. Wind Streaks
        if (isWind) {
          ctx.save();
          ctx.lineCap = "round";
          for (const ws of windStreaks) {
            ws.x += ws.speed * dt;
            if (ws.x - ws.len > width + 40) {
              ws.x = -ws.len - Math.random() * 160;
              ws.y = height * (0.14 + Math.random() * 0.68);
            }
            const g = ctx.createLinearGradient(ws.x - ws.len, ws.y, ws.x, ws.y);
            g.addColorStop(0, "rgba(225, 242, 255, 0)");
            g.addColorStop(0.55, `rgba(225, 242, 255, ${ws.alpha})`);
            g.addColorStop(1, "rgba(225, 242, 255, 0)");
            ctx.strokeStyle = g;
            ctx.lineWidth = 2;
            ctx.beginPath();
            ctx.moveTo(ws.x - ws.len, ws.y);
            ctx.quadraticCurveTo(ws.x - ws.len * 0.5, ws.y + ws.curve, ws.x, ws.y);
            ctx.stroke();
          }
          ctx.restore();
        }

        // 6. Rain + Surface Splashes
        if (isRain) {
          const slant = isStorm ? -130 : -70;
          const floorY = height - (showChristmas ? Math.max(46, height * 0.08) : 14);
          ctx.save();
          ctx.lineWidth = isStorm ? 1.5 : 1.15;
          for (const drop of raindrops) {
            drop.y += drop.speed * dt;
            drop.x += slant * dt;
            if (drop.y >= floorY) {
              if (splashes.length < 48 && Math.random() < 0.45) {
                splashes.push({
                  x: drop.x,
                  y: floorY + (Math.random() - 0.5) * 10,
                  radius: 2,
                  maxRadius: 11 + Math.random() * 12,
                  alpha: 0.65,
                });
              }
              drop.y = -20 - Math.random() * 80;
              drop.x = Math.random() * (width + 180);
            }
            ctx.strokeStyle = `rgba(195, 224, 255, ${drop.alpha})`;
            ctx.beginPath();
            ctx.moveTo(drop.x, drop.y);
            ctx.lineTo(drop.x + slant * 0.025, drop.y + drop.len);
            ctx.stroke();
          }

          // Animated expanding rain splash ripples
          for (let i = splashes.length - 1; i >= 0; i--) {
            const sp = splashes[i];
            sp.radius += 34 * dt;
            sp.alpha -= 1.65 * dt;
            if (sp.alpha <= 0 || sp.radius >= sp.maxRadius) {
              splashes.splice(i, 1);
              continue;
            }
            ctx.strokeStyle = `rgba(210, 232, 255, ${sp.alpha})`;
            ctx.lineWidth = 1.2;
            ctx.beginPath();
            ctx.ellipse(sp.x, sp.y, sp.radius, sp.radius * 0.34, 0, 0, Math.PI * 2);
            ctx.stroke();
          }
          ctx.restore();
        }

        // 7. Multi-Depth Snow (also gently flurries lightly in December Christmas snowbank if snowing)
        if (isSnow) {
          for (const flake of snowflakes) {
            flake.y += flake.speedY * dt;
            const sway = Math.sin(t * (0.9 + flake.depth * 0.35) + flake.driftPhase) * flake.driftAmp * dt;
            flake.x += sway + (curWeather.windSpeedKmh * 0.7) * dt;
            if (flake.y > height + 10) {
              flake.y = -10;
              flake.x = Math.random() * width;
            }
            if (flake.x > width + 12) flake.x = -12;
            if (flake.x < -12) flake.x = width + 12;

            ctx.fillStyle = `rgba(244, 250, 255, ${flake.alpha})`;
            ctx.beginPath();
            ctx.arc(flake.x, flake.y, flake.r, 0, Math.PI * 2);
            ctx.fill();
          }
        }

        // 8. Drifting Fog Layers
        if (isFog) {
          ctx.save();
          for (let i = 0; i < 4; i++) {
            const bandY = height * (0.34 + i * 0.16);
            const driftX = Math.sin(t * (0.22 + i * 0.08) + i * 1.9) * width * 0.12;
            const fogGrad = ctx.createLinearGradient(0, bandY - 90, 0, bandY + 110);
            fogGrad.addColorStop(0, "rgba(216, 226, 238, 0)");
            fogGrad.addColorStop(0.5, `rgba(216, 226, 238, ${0.22 + i * 0.04})`);
            fogGrad.addColorStop(1, "rgba(216, 226, 238, 0)");
            ctx.fillStyle = fogGrad;
            ctx.fillRect(driftX - width * 0.2, bandY - 90, width * 1.4, 200);
          }
          ctx.restore();
        }

        // 9. Thunderstorm Lightning Bolts & Sky Flash
        if (isStorm) {
          nextLightningSec -= dt;
          if (nextLightningSec <= 0) {
            spawnLightning();
            nextLightningSec = 3.2 + Math.random() * 4.4;
          }
          if (flashAlpha > 0) {
            ctx.fillStyle = `rgba(210, 230, 255, ${flashAlpha})`;
            ctx.fillRect(0, 0, width, height);
            flashAlpha = Math.max(0, flashAlpha - dt * 1.8);
          }
          if (lightning) {
            ctx.save();
            ctx.shadowColor = "rgba(155, 210, 255, 0.95)";
            ctx.shadowBlur = 18;
            ctx.strokeStyle = `rgba(242, 250, 255, ${lightning.alpha})`;
            ctx.lineCap = "round";
            for (const seg of lightning.segments) {
              ctx.lineWidth = seg.width;
              ctx.beginPath();
              ctx.moveTo(seg.x1, seg.y1);
              ctx.lineTo(seg.x2, seg.y2);
              ctx.stroke();
            }
            ctx.restore();
            lightning.alpha -= dt * 3.4;
            if (lightning.alpha <= 0) lightning = null;
          }
        }
      }

      // 10. December Christmas Scene Overlay (Top Twinkling Lights + Decorated Tree + Snowbank)
      if (showChristmas) {
        drawSnowbankAndTree(t);
        drawChristmasLightsTop(t);
      }

      // Subtle center readability vignette so standby clock / break countdown stays crystal clear
      const vig = ctx.createRadialGradient(
        width * 0.5,
        height * 0.45,
        Math.min(width, height) * 0.1,
        width * 0.5,
        height * 0.45,
        Math.max(width, height) * 0.65
      );
      vig.addColorStop(0, "rgba(4, 7, 16, 0.26)");
      vig.addColorStop(1, "rgba(4, 7, 16, 0.12)");
      ctx.fillStyle = vig;
      ctx.fillRect(0, 0, width, height);

      rafId = requestAnimationFrame(frame);
    };

    rafId = requestAnimationFrame(frame);
    return () => {
      cancelAnimationFrame(rafId);
      window.removeEventListener("resize", resize);
    };
  }, []);

  return (
    <canvas
      ref={canvasRef}
      aria-hidden="true"
      className="fixed inset-0 w-full h-full pointer-events-none"
    />
  );
};
