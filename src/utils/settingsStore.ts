export type GlassFinish = "FrostedDark" | "CrystalAcrylic" | "ObsidianMatte" | "AuroraGlass";

export interface GlassFinishPreset {
  id: GlassFinish;
  shortLabel: string;
  label: string;
  description: string;
  capsuleSurfaceClass: string;
  outerGlowMultiplier: number;
  innerGlowMultiplier: number;
  fallbackBorderColor: string;
}

export interface NotchSettings {
  glassFinish: GlassFinish;
  autoGlassFinish: boolean;
  autoAurora: boolean;
  themeIndex: number;
  notificationsEnabled: boolean;
  ttsMuted: boolean;
}

export type WindowAppearanceContext = "desktop" | "app" | "browser" | "media" | "locked";

export interface WindowAppearanceSignals {
  colorScheme: "light" | "dark";
  prefersHighContrast: boolean;
  prefersReducedTransparency: boolean;
  windowContext: WindowAppearanceContext;
}

export interface AutoGlassFinishResult {
  finish: GlassFinish;
  reason: string;
}

export const VALID_GLASS_FINISHES: readonly GlassFinish[] = [
  "FrostedDark",
  "CrystalAcrylic",
  "ObsidianMatte",
  "AuroraGlass",
] as const;

export const GLASS_FINISH_PRESETS: Record<GlassFinish, GlassFinishPreset> = {
  FrostedDark: {
    id: "FrostedDark",
    shortLabel: "Frosted",
    label: "Frosted Dark",
    description: "Balanced dark frosted glass with subtle aurora refraction",
    capsuleSurfaceClass:
      "bg-[#12141c]/84 backdrop-blur-2xl saturate-150 shadow-[0_24px_58px_-14px_rgba(0,0,0,0.82),inset_0_1px_0_rgba(255,255,255,0.14)]",
    outerGlowMultiplier: 0.88,
    innerGlowMultiplier: 0.85,
    fallbackBorderColor: "rgba(255, 255, 255, 0.16)",
  },
  CrystalAcrylic: {
    id: "CrystalAcrylic",
    shortLabel: "Crystal",
    label: "Crystal Acrylic",
    description: "High-blur luminous acrylic with crisp edge highlights",
    capsuleSurfaceClass:
      "bg-[#161c2a]/72 backdrop-blur-3xl saturate-[180%] shadow-[0_24px_62px_-12px_rgba(2,6,23,0.78),inset_0_1px_0_rgba(255,255,255,0.24)]",
    outerGlowMultiplier: 0.72,
    innerGlowMultiplier: 0.65,
    fallbackBorderColor: "rgba(226, 232, 240, 0.28)",
  },
  ObsidianMatte: {
    id: "ObsidianMatte",
    shortLabel: "Obsidian",
    label: "Obsidian Matte",
    description: "High-contrast deep matte surface for maximum legibility",
    capsuleSurfaceClass:
      "bg-[#090b10]/95 backdrop-blur-md saturate-110 shadow-[0_26px_64px_-14px_rgba(0,0,0,0.92),inset_0_1px_0_rgba(255,255,255,0.09)]",
    outerGlowMultiplier: 0.34,
    innerGlowMultiplier: 0.24,
    fallbackBorderColor: "rgba(148, 163, 184, 0.22)",
  },
  AuroraGlass: {
    id: "AuroraGlass",
    shortLabel: "Aurora",
    label: "Aurora Glass",
    description: "Vibrant translucent glass with full-spectrum ambient glow",
    capsuleSurfaceClass:
      "bg-[#111524]/78 backdrop-blur-2xl saturate-[195%] shadow-[0_28px_68px_-12px_rgba(15,23,42,0.86),inset_0_1px_0_rgba(255,255,255,0.20)]",
    outerGlowMultiplier: 1.0,
    innerGlowMultiplier: 1.0,
    fallbackBorderColor: "rgba(103, 232, 249, 0.38)",
  },
};

export const DEFAULT_NOTCH_SETTINGS: NotchSettings = {
  glassFinish: "FrostedDark",
  autoGlassFinish: true,
  autoAurora: true,
  themeIndex: 0,
  notificationsEnabled: true,
  ttsMuted: false,
};

const STORAGE_KEY = "nova.notch.settings.v1";

export function isGlassFinish(value: unknown): value is GlassFinish {
  return typeof value === "string" && (VALID_GLASS_FINISHES as readonly string[]).includes(value);
}

/**
 * Automatically selects the best glass finish for the current OS / window appearance:
 * - High contrast, reduced transparency, or lock screen -> ObsidianMatte
 * - Active media playback -> AuroraGlass
 * - Windows Light appearance or active desktop/browser app window -> CrystalAcrylic
 * - Standard Dark desktop -> FrostedDark
 */
export function resolveAutoGlassFinish(signals: WindowAppearanceSignals): AutoGlassFinishResult {
  if (signals.prefersHighContrast || signals.prefersReducedTransparency) {
    return {
      finish: "ObsidianMatte",
      reason: "Matched high-contrast / reduced-transparency window appearance.",
    };
  }
  if (signals.windowContext === "locked") {
    return {
      finish: "ObsidianMatte",
      reason: "Matched Windows lock screen appearance.",
    };
  }
  if (signals.windowContext === "media") {
    return {
      finish: "AuroraGlass",
      reason: "Matched active media playback appearance.",
    };
  }
  if (signals.colorScheme === "light") {
    return {
      finish: "CrystalAcrylic",
      reason: "Matched Windows Light system appearance.",
    };
  }
  if (signals.windowContext === "browser" || signals.windowContext === "app") {
    return {
      finish: "CrystalAcrylic",
      reason: "Matched active window acrylic appearance.",
    };
  }
  return {
    finish: "FrostedDark",
    reason: "Matched Windows Dark desktop appearance.",
  };
}

export function readSystemAppearanceSignals(
  windowContext: WindowAppearanceContext
): WindowAppearanceSignals {
  if (typeof window === "undefined" || typeof window.matchMedia !== "function") {
    return {
      colorScheme: "dark",
      prefersHighContrast: false,
      prefersReducedTransparency: false,
      windowContext,
    };
  }
  return {
    colorScheme: window.matchMedia("(prefers-color-scheme: light)").matches ? "light" : "dark",
    prefersHighContrast:
      window.matchMedia("(prefers-contrast: more)").matches ||
      window.matchMedia("(forced-colors: active)").matches,
    prefersReducedTransparency: window.matchMedia("(prefers-reduced-transparency: reduce)").matches,
    windowContext,
  };
}

export function normalizeNotchSettings(raw: unknown): NotchSettings {
  if (!raw || typeof raw !== "object") {
    return { ...DEFAULT_NOTCH_SETTINGS };
  }
  const obj = raw as Record<string, unknown>;
  const glassFinish: GlassFinish = isGlassFinish(obj.glassFinish)
    ? obj.glassFinish
    : DEFAULT_NOTCH_SETTINGS.glassFinish;
  const themeNum =
    typeof obj.themeIndex === "number" && Number.isFinite(obj.themeIndex)
      ? Math.max(0, Math.min(3, Math.trunc(obj.themeIndex)))
      : DEFAULT_NOTCH_SETTINGS.themeIndex;

  return {
    glassFinish,
    autoGlassFinish:
      typeof obj.autoGlassFinish === "boolean"
        ? obj.autoGlassFinish
        : DEFAULT_NOTCH_SETTINGS.autoGlassFinish,
    autoAurora:
      typeof obj.autoAurora === "boolean" ? obj.autoAurora : DEFAULT_NOTCH_SETTINGS.autoAurora,
    themeIndex: themeNum,
    notificationsEnabled:
      typeof obj.notificationsEnabled === "boolean"
        ? obj.notificationsEnabled
        : DEFAULT_NOTCH_SETTINGS.notificationsEnabled,
    ttsMuted: typeof obj.ttsMuted === "boolean" ? obj.ttsMuted : DEFAULT_NOTCH_SETTINGS.ttsMuted,
  };
}

export function loadLocalNotchSettings(): NotchSettings {
  if (typeof window === "undefined" || !window.localStorage) {
    return { ...DEFAULT_NOTCH_SETTINGS };
  }
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    if (!raw) return { ...DEFAULT_NOTCH_SETTINGS };
    return normalizeNotchSettings(JSON.parse(raw));
  } catch {
    return { ...DEFAULT_NOTCH_SETTINGS };
  }
}

export function saveLocalNotchSettings(settings: NotchSettings): void {
  if (typeof window === "undefined" || !window.localStorage) return;
  try {
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(normalizeNotchSettings(settings)));
  } catch {
    // Ignore storage quota or privacy-mode restrictions
  }
}

export async function fetchNotchSettings(): Promise<NotchSettings | null> {
  try {
    const res = await fetch("/api/settings");
    if (!res.ok) return null;
    const data = (await res.json()) as { settings?: unknown };
    if (!data?.settings) return null;
    return normalizeNotchSettings(data.settings);
  } catch {
    return null;
  }
}

export async function persistNotchSettings(
  settings: NotchSettings
): Promise<NotchSettings | null> {
  const normalized = normalizeNotchSettings(settings);
  saveLocalNotchSettings(normalized);
  try {
    const res = await fetch("/api/settings", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(normalized),
    });
    if (!res.ok) return normalized;
    const data = (await res.json()) as { settings?: unknown };
    return data?.settings ? normalizeNotchSettings(data.settings) : normalized;
  } catch {
    return normalized;
  }
}
