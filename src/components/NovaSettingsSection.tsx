import React, { useEffect, useState } from "react";
import {
  Bell,
  Brain,
  Cpu,
  Gauge,
  Link2,
  Lock,
  Mic,
  Palette,
  ShieldCheck,
} from "lucide-react";
import { NovaSectionHeader, NovaSurface } from "./nova-ui/NovaPrimitives";
import type { WindowsNotchSettings } from "../types/windowsNotch";
import type {
  AiProviderDescriptor,
  AiProviderId,
  IntegrationPermissionScopes,
  PrivacyControlState,
  PrivacyOperatingMode,
  ProactiveConfig,
} from "../utils/novaPhase3Engine";
import type { UnifiedModuleState } from "../utils/novaUnifiedEngine";

type SettingsCategoryId =
  | "all"
  | "appearance"
  | "ai_providers"
  | "voice"
  | "notifications"
  | "integrations"
  | "memory"
  | "privacy"
  | "permissions"
  | "performance";

interface NovaSettingsSectionProps {
  settings: WindowsNotchSettings;
  onUpdateSettings: (patch: Partial<WindowsNotchSettings>) => void;
  privacyState: PrivacyControlState;
  onSetPrivacyMode: (mode: PrivacyOperatingMode) => void;
  onSetPrivacyScope: (scope: keyof IntegrationPermissionScopes, enabled: boolean) => void;
  providers: AiProviderDescriptor[];
  activeProvider: AiProviderId;
  activeModel: string;
  onOpenProvidersTab: () => void;
  proactiveConfig: ProactiveConfig;
  onUpdateProactiveConfig: (patch: Partial<ProactiveConfig>) => void;
  retentionDays: number;
  memoryCount: number;
  onSetRetentionDays: (days: number) => void;
  onOpenMemoryTab: () => void;
  floatingAssistantEnabled: boolean;
  onToggleFloatingAssistant: (enabled: boolean) => void;
  autoAdaptationEnabled: boolean;
  onToggleAutoAdaptation: (enabled: boolean) => void;
  onOpenMessagesTab: () => void;
  onOpenUpdatesTab: () => void;
}

const CATEGORIES: Array<{
  id: SettingsCategoryId;
  label: string;
  icon: React.ReactNode;
}> = [
  { id: "all", label: "All Categories", icon: <Gauge className="w-3.5 h-3.5" /> },
  { id: "appearance", label: "Appearance", icon: <Palette className="w-3.5 h-3.5" /> },
  { id: "ai_providers", label: "AI Providers", icon: <Cpu className="w-3.5 h-3.5" /> },
  { id: "voice", label: "Voice", icon: <Mic className="w-3.5 h-3.5" /> },
  { id: "notifications", label: "Notifications", icon: <Bell className="w-3.5 h-3.5" /> },
  { id: "integrations", label: "Integrations", icon: <Link2 className="w-3.5 h-3.5" /> },
  { id: "memory", label: "Memory", icon: <Brain className="w-3.5 h-3.5" /> },
  { id: "privacy", label: "Privacy", icon: <Lock className="w-3.5 h-3.5" /> },
  { id: "permissions", label: "Permissions", icon: <ShieldCheck className="w-3.5 h-3.5" /> },
  { id: "performance", label: "Performance", icon: <Gauge className="w-3.5 h-3.5" /> },
];

interface ToggleRowProps {
  label: string;
  description: string;
  checked: boolean;
  disabled?: boolean;
  onChange: (next: boolean) => void;
}

const ToggleRow: React.FC<ToggleRowProps> = ({
  label,
  description,
  checked,
  disabled = false,
  onChange,
}) => (
  <div className="py-2.5 flex items-center justify-between gap-4">
    <div className="min-w-0">
      <div className="text-xs font-medium text-slate-100">{label}</div>
      <div className="text-[11px] text-slate-400 mt-0.5 leading-snug">{description}</div>
    </div>
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      disabled={disabled}
      onClick={() => onChange(!checked)}
      className={`px-3 py-1 rounded-md text-[11px] font-medium border transition-colors whitespace-nowrap shrink-0 cursor-pointer disabled:opacity-40 ${
        checked
          ? "bg-sky-500/20 text-sky-200 border-sky-400/40"
          : "bg-white/[0.04] text-slate-400 border-white/10 hover:text-slate-200"
      }`}
    >
      {checked ? "Enabled" : "Off"}
    </button>
  </div>
);

export const NovaSettingsSection: React.FC<NovaSettingsSectionProps> = ({
  settings,
  onUpdateSettings,
  privacyState,
  onSetPrivacyMode,
  onSetPrivacyScope,
  providers,
  activeProvider,
  activeModel,
  onOpenProvidersTab,
  proactiveConfig,
  onUpdateProactiveConfig,
  retentionDays,
  memoryCount,
  onSetRetentionDays,
  onOpenMemoryTab,
  floatingAssistantEnabled,
  onToggleFloatingAssistant,
  autoAdaptationEnabled,
  onToggleAutoAdaptation,
  onOpenMessagesTab,
  onOpenUpdatesTab,
}) => {
  const [category, setCategory] = useState<SettingsCategoryId>("all");

  const show = (id: SettingsCategoryId) => category === "all" || category === id;
  const activeProviderDesc = providers.find((p) => p.id === activeProvider) ?? providers[0];

  return (
    <div className="space-y-5 nova-panel-enter">
      <NovaSectionHeader
        eyebrow="System & Personalization"
        title="NOVA Settings & Personalization"
        subtitle="Manage desktop appearance, AI model routing, voice interaction, proactive alerts, integrations, approved memory, privacy, permissions, and runtime performance."
      />

      {/* Category Filter Strip */}
      <div className="flex flex-wrap gap-1.5 pb-1">
        {CATEGORIES.map((item) => {
          const active = category === item.id;
          return (
            <button
              key={item.id}
              type="button"
              onClick={() => setCategory(item.id)}
              className={`inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg text-[11px] font-medium border transition-colors whitespace-nowrap cursor-pointer ${
                active
                  ? "bg-sky-500/18 text-white border-sky-400/40"
                  : "bg-[#111520] text-slate-400 border-white/[0.08] hover:text-slate-200 hover:border-white/15"
              }`}
            >
              <span className={active ? "text-sky-300" : "text-slate-400"}>{item.icon}</span>
              <span>{item.label}</span>
            </button>
          );
        })}
      </div>

      <div className="space-y-4">
        {/* 1. Appearance */}
        {show("appearance") && (
          <NovaSurface className="p-4 space-y-2">
            <h3 className="text-xs font-semibold text-white uppercase tracking-wider text-slate-200">
              Appearance
            </h3>
            <div className="divide-y divide-white/[0.06]">
              <ToggleRow
                label="Deep Graphite Dark Theme"
                description="Use NOVA smoked obsidian surfaces across desktop overlays and notch controls."
                checked={settings.darkMode}
                onChange={(val) => onUpdateSettings({ darkMode: val })}
              />
              <ToggleRow
                label="Ambient Weather Backdrop"
                description="Render live astronomical sun, moon phase, and local weather cues on standby views."
                checked={settings.weatherBackdropEnabled}
                onChange={(val) => onUpdateSettings({ weatherBackdropEnabled: val })}
              />
              <ToggleRow
                label="December Seasonal Detail"
                description="Show seasonal garland lighting and Jango's Santa hat during December."
                checked={settings.christmasSceneEnabled}
                onChange={(val) => onUpdateSettings({ christmasSceneEnabled: val })}
              />
              <div className="py-2.5 flex flex-wrap items-center justify-between gap-4">
                <div>
                  <div className="text-xs font-medium text-slate-100">Default Writing Tone</div>
                  <div className="text-[11px] text-slate-400">
                    Used by Ctrl+Shift+G Writing Copilot and draft polishing.
                  </div>
                </div>
                <select
                  aria-label="Default Writing Tone"
                  value={settings.preferredWritingTone}
                  onChange={(e) =>
                    onUpdateSettings({
                      preferredWritingTone: e.target.value as WindowsNotchSettings["preferredWritingTone"],
                    })
                  }
                  className="bg-[#080A0F] border border-white/15 rounded-md px-2.5 py-1.5 text-xs text-slate-100"
                >
                  <option value="Natural">Natural</option>
                  <option value="Professional">Professional</option>
                  <option value="Witty/Casual">Witty/Casual</option>
                </select>
              </div>
            </div>
          </NovaSurface>
        )}

        {/* 2. AI Providers */}
        {show("ai_providers") && (
          <NovaSurface className="p-4 space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div>
                <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-200">
                  AI Providers
                </h3>
                <p className="text-[11px] text-slate-400 mt-0.5">
                  Primary model:{" "}
                  <span className="font-mono text-sky-300">
                    {activeProviderDesc?.label ?? activeProvider} · {activeModel}
                  </span>{" "}
                  ({activeProviderDesc?.configured ? "Configured on server" : "Not configured"})
                </p>
              </div>
              <button
                type="button"
                onClick={onOpenProvidersTab}
                className="px-3 py-1.5 rounded-lg bg-sky-500/18 hover:bg-sky-500/28 border border-sky-400/35 text-xs font-medium text-sky-100 whitespace-nowrap cursor-pointer"
              >
                Configure Providers &amp; Models
              </button>
            </div>
          </NovaSurface>
        )}

        {/* 3. Voice */}
        {show("voice") && (
          <NovaSurface className="p-4 space-y-2">
            <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-200">Voice</h3>
            <div className="divide-y divide-white/[0.06]">
              <ToggleRow
                label="Voice Assistant"
                description="Enable real-time push-to-talk and Gemini Live voice conversation."
                checked={settings.voiceAssistantEnabled}
                onChange={(val) => onUpdateSettings({ voiceAssistantEnabled: val })}
              />
              <ToggleRow
                label="Spoken Replies (TTS)"
                description="Allow NOVA to speak short summaries and confirmations aloud."
                checked={settings.ttsEnabled}
                onChange={(val) => onUpdateSettings({ ttsEnabled: val })}
              />
              <ToggleRow
                label="Duck Media During Speech"
                description="Automatically lower active music playback volume while NOVA speaks."
                checked={settings.duckMediaDuringSpeech}
                onChange={(val) => onUpdateSettings({ duckMediaDuringSpeech: val })}
              />
              <ToggleRow
                label="Quiet Voice During Music"
                description="Reduce proactive vocal interruptions when media playback is active."
                checked={settings.quietVoiceDuringMusic}
                onChange={(val) => onUpdateSettings({ quietVoiceDuringMusic: val })}
              />
              <ToggleRow
                label="Offline Wake Word"
                description="Listen locally on-device for wake phrase without streaming audio continuously."
                checked={settings.wakeWordEnabled}
                onChange={(val) => onUpdateSettings({ wakeWordEnabled: val })}
              />
              <div className="py-2.5 flex flex-wrap items-center justify-between gap-4">
                <div>
                  <div className="text-xs font-medium text-slate-100">Assistant Voice Profile</div>
                  <div className="text-[11px] text-slate-400">
                    Synchronized across Web Live Voice and Windows Notch TTS.
                  </div>
                </div>
                <select
                  aria-label="Assistant Voice Profile"
                  value={settings.geminiVoiceName}
                  onChange={(e) =>
                    onUpdateSettings({
                      geminiVoiceName: e.target.value as WindowsNotchSettings["geminiVoiceName"],
                    })
                  }
                  className="bg-[#080A0F] border border-white/15 rounded-md px-2.5 py-1.5 text-xs font-mono text-slate-100"
                >
                  {["Kore", "Puck", "Aoede", "Charon", "Fenrir", "Zephyr"].map((v) => (
                    <option key={v} value={v}>
                      {v}
                    </option>
                  ))}
                </select>
              </div>
            </div>
          </NovaSurface>
        )}

        {/* 4. Notifications */}
        {show("notifications") && (
          <NovaSurface className="p-4 space-y-2">
            <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-200">
              Notifications
            </h3>
            <div className="divide-y divide-white/[0.06]">
              <ToggleRow
                label="Proactive Assistance Banners"
                description={`Quiet hours ${proactiveConfig.quietHoursStart}:00–${proactiveConfig.quietHoursEnd}:00 · Max ${proactiveConfig.maxNotificationsPerDay}/day.`}
                checked={proactiveConfig.enabled}
                onChange={(val) => onUpdateProactiveConfig({ enabled: val })}
              />
              <ToggleRow
                label="Speak When Due To-Do Triggers"
                description="Read a concise voice prompt when a scheduled reminder becomes due."
                checked={settings.talkOnDueTodoEnabled}
                onChange={(val) => onUpdateSettings({ talkOnDueTodoEnabled: val })}
              />
              <ToggleRow
                label="Proactive Check-Ins"
                description="Allow rate-limited companion check-ins when idle."
                checked={settings.proactiveChatsEnabled}
                onChange={(val) => onUpdateSettings({ proactiveChatsEnabled: val })}
              />
            </div>
          </NovaSurface>
        )}

        {/* 5. Integrations */}
        {show("integrations") && (
          <NovaSurface className="p-4 space-y-2">
            <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-200">
              Integrations
            </h3>
            <div className="divide-y divide-white/[0.06]">
              <ToggleRow
                label="Floating Assistant Companion"
                description="Keep a compact floating prompt & voice trigger alongside the top Notch."
                checked={floatingAssistantEnabled}
                onChange={onToggleFloatingAssistant}
              />
              <ToggleRow
                label="Android LAN Phone Link"
                description={`${settings.phoneName} · Code ${settings.phonePairingCode}`}
                checked={settings.phoneLinked}
                onChange={(val) => onUpdateSettings({ phoneLinked: val })}
              />
              <div className="py-2.5 flex flex-wrap items-center justify-between gap-4">
                <div>
                  <div className="text-xs font-medium text-slate-100">
                    Messaging &amp; Profile Copilot
                  </div>
                  <div className="text-[11px] text-slate-400">
                    Default browser profile: <span className="font-mono text-slate-300">{settings.defaultChromeProfile}</span>
                  </div>
                </div>
                <button
                  type="button"
                  onClick={onOpenMessagesTab}
                  className="px-3 py-1.5 rounded-lg bg-white/[0.05] hover:bg-white/10 border border-white/12 text-xs text-slate-200 whitespace-nowrap cursor-pointer"
                >
                  Open Messaging Center
                </button>
              </div>
            </div>
          </NovaSurface>
        )}

        {/* 6. Memory */}
        {show("memory") && (
          <NovaSurface className="p-4 space-y-2">
            <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-200">
              Memory
            </h3>
            <div className="py-2 flex flex-wrap items-center justify-between gap-4">
              <div>
                <div className="text-xs font-medium text-slate-100">
                  Structured Long-Term Memory ({memoryCount} entries)
                </div>
                <div className="text-[11px] text-slate-400">
                  Private screen captures and DMs are never saved without explicit approval.
                </div>
              </div>
              <div className="flex items-center gap-2">
                <select
                  aria-label="Memory Retention Days"
                  value={retentionDays}
                  onChange={(e) => onSetRetentionDays(Number(e.target.value))}
                  className="bg-[#080A0F] border border-white/15 rounded-md px-2.5 py-1.5 text-xs font-mono text-slate-100"
                >
                  <option value={7}>7 days</option>
                  <option value={30}>30 days</option>
                  <option value={90}>90 days</option>
                  <option value={180}>180 days</option>
                </select>
                <button
                  type="button"
                  onClick={onOpenMemoryTab}
                  className="px-3 py-1.5 rounded-lg bg-white/[0.05] hover:bg-white/10 border border-white/12 text-xs text-slate-200 whitespace-nowrap cursor-pointer"
                >
                  Manage Memory
                </button>
              </div>
            </div>
          </NovaSurface>
        )}

        {/* 7. Privacy */}
        {show("privacy") && (
          <NovaSurface className="p-4 space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div>
                <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-200">
                  Privacy
                </h3>
                <p className="text-[11px] text-slate-400 mt-0.5">
                  Operating mode controls context collection and notification inspection.
                </p>
              </div>
              <div className="flex items-center gap-1.5">
                {(["PRIVATE", "CONTEXT", "ASSISTANT"] as PrivacyOperatingMode[]).map((mode) => (
                  <button
                    key={mode}
                    type="button"
                    onClick={() => onSetPrivacyMode(mode)}
                    className={`px-2.5 py-1 rounded-md text-[11px] font-mono border cursor-pointer ${
                      privacyState.mode === mode
                        ? "bg-sky-500/20 text-sky-200 border-sky-400/45"
                        : "bg-white/[0.04] text-slate-400 border-white/10 hover:text-slate-200"
                    }`}
                  >
                    {mode}
                  </button>
                ))}
              </div>
            </div>
            <div className="divide-y divide-white/[0.06]">
              <ToggleRow
                label="Standby Privacy Veil"
                description={`Automatically dim & shield the desktop after ${settings.standbyIdleSeconds}s of inactivity.`}
                checked={settings.standbyPrivacyEnabled}
                onChange={(val) => onUpdateSettings({ standbyPrivacyEnabled: val })}
              />
            </div>
          </NovaSurface>
        )}

        {/* 8. Permissions */}
        {show("permissions") && (
          <NovaSurface className="p-4 space-y-2">
            <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-200">
              Permissions
            </h3>
            <div className="divide-y divide-white/[0.06]">
              <ToggleRow
                label="Screen Understanding (User-Selected Window)"
                description="Blocked automatically whenever Private Mode is active."
                checked={privacyState.scopes.screenCapture}
                disabled={privacyState.mode === "PRIVATE"}
                onChange={(val) => onSetPrivacyScope("screenCapture", val)}
              />
              <ToggleRow
                label="Notification Previews"
                description="Available in Assistant Mode only."
                checked={privacyState.scopes.notificationPreviews}
                disabled={privacyState.mode !== "ASSISTANT"}
                onChange={(val) => onSetPrivacyScope("notificationPreviews", val)}
              />
              <ToggleRow
                label="Authorized Messaging Intelligence"
                description="Read explicitly connected APIs or pasted/shared message threads."
                checked={privacyState.scopes.authorizedMessages}
                onChange={(val) => onSetPrivacyScope("authorizedMessages", val)}
              />
              <ToggleRow
                label="Approved Long-Term Memory Retrieval"
                description="Supply approved user preferences into task planning."
                checked={privacyState.scopes.memoryRetrieval}
                onChange={(val) => onSetPrivacyScope("memoryRetrieval", val)}
              />
              <ToggleRow
                label="Automatic Adaptive Workspace Switching"
                description="Allow NOVA Core Orchestrator to adapt layout for Coding, Study, Media, or Focus."
                checked={autoAdaptationEnabled}
                onChange={onToggleAutoAdaptation}
              />
            </div>
          </NovaSurface>
        )}

        {/* 9. Performance & Updates */}
        {show("performance") && (
          <NovaSurface className="p-4 space-y-2">
            <div className="flex items-center justify-between">
              <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-200">
                Performance &amp; Desktop Behavior
              </h3>
              <button
                type="button"
                onClick={onOpenUpdatesTab}
                className="text-[11px] font-medium text-sky-300 hover:text-sky-200 cursor-pointer"
              >
                Open Update Center
              </button>
            </div>
            <div className="divide-y divide-white/[0.06]">
              <ToggleRow
                label="GPU-Accelerated Jango Compositor"
                description="Use hardware-composited transforms tailored for smooth 60fps on i5 / 8 GB RAM."
                checked={settings.gpuAcceleratedJango}
                onChange={(val) => onUpdateSettings({ gpuAcceleratedJango: val })}
              />
              <ToggleRow
                label="Live Captions"
                description="Display synchronized lyrics & live voice captions inside the compact Notch."
                checked={settings.liveCaptionsEnabled}
                onChange={(val) => onUpdateSettings({ liveCaptionsEnabled: val })}
              />
              <ToggleRow
                label="Hide Notch During Fullscreen"
                description="Step out of the way when full-screen video or IDE focus mode is active."
                checked={settings.hideInFullscreen}
                onChange={(val) => onUpdateSettings({ hideInFullscreen: val })}
              />
              <ToggleRow
                label="Start With Windows"
                description="Launch NOVA-AI automatically when signing in to Windows."
                checked={settings.startWithWindows}
                onChange={(val) => onUpdateSettings({ startWithWindows: val })}
              />
              <ToggleRow
                label="Healthy Break Reminders"
                description={`Remind every ${settings.breakIntervalMinutes} min for a ${settings.breakDurationSeconds}s eye rest.`}
                checked={settings.healthyBreaksEnabled}
                onChange={(val) => onUpdateSettings({ healthyBreaksEnabled: val })}
              />
              <ToggleRow
                label="Automatic Release Checks"
                description="Check official fatim250/NOVA-AI GitHub Releases on startup."
                checked={settings.autoUpdatesEnabled}
                onChange={(val) => onUpdateSettings({ autoUpdatesEnabled: val })}
              />
            </div>
          </NovaSurface>
        )}

        {/* 10. v5.0.0 Unified Feature Module Registry */}
        {show("integrations") && <UnifiedModulesSettingsCard />}
      </div>
    </div>
  );
};

const UnifiedModulesSettingsCard: React.FC = () => {
  const [modules, setModules] = useState<UnifiedModuleState[]>([]);
  const [message, setMessage] = useState<string>("");

  useEffect(() => {
    let active = true;
    fetch("/api/unified/modules")
      .then((r) => (r.ok ? r.json() : null))
      .then((data) => {
        if (active && data?.ok && Array.isArray(data.modules)) {
          setModules(data.modules);
        }
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, []);

  const handleToggle = async (mod: UnifiedModuleState) => {
    try {
      const resp = await fetch("/api/unified/modules", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ moduleId: mod.id, enabled: !mod.enabled }),
      });
      const data = await resp.json();
      if (Array.isArray(data?.modules)) setModules(data.modules);
      setMessage(data?.ok ? data.message : data?.error || "Could not update module.");
    } catch {
      setMessage("Unable to reach module registry endpoint.");
    }
  };

  if (modules.length === 0) return null;

  return (
    <NovaSurface className="p-4 space-y-2.5">
      <div className="flex items-center justify-between gap-2">
        <div>
          <h3 className="text-xs font-semibold uppercase tracking-wider text-slate-200">
            Unified NOVA Modules (v5.0.0)
          </h3>
          <p className="text-[11px] text-slate-400">
            Core modules stay locked on. Optional modules stop background activity when disabled.
          </p>
        </div>
        <span className="text-[11px] font-medium text-sky-300 whitespace-nowrap">
          {modules.filter((m) => m.enabled).length}/{modules.length} active
        </span>
      </div>
      {message && (
        <div className="text-[11px] text-sky-200 bg-sky-500/10 border border-sky-400/20 rounded-lg px-2.5 py-1.5">
          {message}
        </div>
      )}
      <div className="grid grid-cols-1 md:grid-cols-2 gap-2">
        {modules.map((mod) => (
          <div
            key={mod.id}
            className="flex items-center justify-between gap-2 rounded-lg border border-white/[0.06] bg-white/[0.02] px-3 py-2"
          >
            <div className="min-w-0">
              <div className="text-xs font-medium text-slate-100 truncate">
                {mod.name}
                {mod.isCore && <span className="ml-1.5 text-[10px] text-violet-300">Core</span>}
              </div>
              <div className="text-[10.5px] text-slate-400 truncate">
                {mod.originEdition} · {mod.requiredPermissions.join(", ")}
              </div>
            </div>
            <button
              type="button"
              disabled={mod.isCore}
              onClick={() => handleToggle(mod)}
              className={`shrink-0 rounded-md px-2.5 py-1 text-[10.5px] font-medium border transition-colors cursor-pointer disabled:cursor-not-allowed disabled:opacity-60 ${
                mod.enabled
                  ? "bg-sky-500/20 border-sky-400/40 text-sky-200"
                  : "bg-white/[0.04] border-white/10 text-slate-400 hover:text-slate-200"
              }`}
            >
              {mod.isCore ? "Locked" : mod.enabled ? "Enabled" : "Disabled"}
            </button>
          </div>
        ))}
      </div>
    </NovaSurface>
  );
};
