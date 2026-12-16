import React, { useEffect, useRef, useState } from "react";
import {
  Bell,
  Camera,
  CameraOff,
  CheckCircle2,
  Laptop,
  MessageSquare,
  Mic,
  MicOff,
  RefreshCw,
  Send,
  Shield,
  Smartphone,
  Sparkles,
  Wifi,
} from "lucide-react";
import { NovaOrb, type NovaOrbState } from "./nova-ui/NovaOrb";
import { NovaSectionHeader, NovaSurface } from "./nova-ui/NovaPrimitives";
import type { NovaWorkspaceMessage } from "./NovaAiWorkspaceView";
import type {
  IntegrationPermissionScopes,
  PrivacyControlState,
} from "../utils/novaPhase3Engine";
import type {
  DropletAlertItem,
  TrackedActivityJob,
  WindowsNotchSettings,
} from "../types/windowsNotch";

export type MobileTabId = "assistant" | "voice" | "camera" | "devices";

interface NovaMobileExperienceProps {
  interactionState: NovaOrbState;
  voiceActive: boolean;
  aiBusy: boolean;
  liveUserCaption: string;
  liveAssistantCaption: string;
  messages: NovaWorkspaceMessage[];
  alerts: DropletAlertItem[];
  activityJobs: TrackedActivityJob[];
  settings: WindowsNotchSettings;
  privacyState: PrivacyControlState;
  embeddedPreview?: boolean;
  onSubmitPrompt: (prompt: string) => void;
  onCancelPrompt: () => void;
  onToggleVoice: () => void;
  onTogglePhoneLink: () => void;
  onFindMyPhone: () => void;
  onRegeneratePhoneCode: () => void;
  onSetPrivacyScope: (scope: keyof IntegrationPermissionScopes, enabled: boolean) => void;
  onMarkAlertDone: (alert: DropletAlertItem) => void;
}

export const NovaMobileExperience: React.FC<NovaMobileExperienceProps> = ({
  interactionState,
  voiceActive,
  aiBusy,
  liveUserCaption,
  liveAssistantCaption,
  messages,
  alerts,
  activityJobs,
  settings,
  privacyState,
  embeddedPreview = true,
  onSubmitPrompt,
  onCancelPrompt,
  onToggleVoice,
  onTogglePhoneLink,
  onFindMyPhone,
  onRegeneratePhoneCode,
  onSetPrivacyScope,
  onMarkAlertDone,
}) => {
  const [mobileTab, setMobileTab] = useState<MobileTabId>("assistant");
  const [mobilePrompt, setMobilePrompt] = useState("");
  const [cameraActive, setCameraActive] = useState(false);
  const [cameraError, setCameraError] = useState<string | null>(null);
  const videoRef = useRef<HTMLVideoElement | null>(null);
  const streamRef = useRef<MediaStream | null>(null);

  useEffect(() => {
    return () => {
      if (streamRef.current) {
        streamRef.current.getTracks().forEach((t) => t.stop());
        streamRef.current = null;
      }
    };
  }, []);

  const toggleMobileCamera = async () => {
    if (cameraActive) {
      if (streamRef.current) {
        streamRef.current.getTracks().forEach((t) => t.stop());
        streamRef.current = null;
      }
      setCameraActive(false);
      setCameraError(null);
      return;
    }

    if (typeof navigator === "undefined" || !navigator.mediaDevices?.getUserMedia) {
      setCameraError("Camera preview is unavailable in this browser context.");
      return;
    }
    try {
      const stream = await navigator.mediaDevices.getUserMedia({
        video: { facingMode: "environment" },
        audio: false,
      });
      streamRef.current = stream;
      setCameraActive(true);
      setCameraError(null);
      if (videoRef.current) {
        videoRef.current.srcObject = stream;
      }
    } catch {
      setCameraError(
        "Camera permission declined or no webcam attached. Native Android app uses CameraX on device."
      );
    }
  };

  useEffect(() => {
    if (cameraActive && videoRef.current && streamRef.current) {
      videoRef.current.srcObject = streamRef.current;
    }
  }, [cameraActive, mobileTab]);

  const handleMobileSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const clean = mobilePrompt.trim();
    if (!clean || aiBusy) return;
    onSubmitPrompt(clean);
    setMobilePrompt("");
  };

  const unreadAlerts = alerts.filter((a) => a.unread);

  const phoneShell = (
    <div className="w-full max-w-[390px] mx-auto rounded-[38px] bg-[#06080D] border border-white/[0.16] shadow-[0_30px_80px_rgba(0,0,0,0.85)] overflow-hidden flex flex-col min-h-[640px] max-h-[720px]">
      {/* Compact Top Mobile Dynamic Notch Bar with Cyan HUD Reticle Orb */}
      <div className="px-4 pt-3 pb-2.5 flex items-center justify-between gap-2 bg-[#090C13]/95 border-b border-white/[0.07]">
        <div className="flex items-center gap-2.5 min-w-0">
          <NovaOrb state={interactionState} size="sm" hudRings />
          <div className="min-w-0">
            <div className="text-xs font-semibold text-white tracking-tight truncate">
              NOVA Mobile
            </div>
            <div className="text-[10px] font-mono text-slate-400 truncate tabular-nums">
              {settings.phoneLinked
                ? `Linked · ${settings.phoneName}`
                : "Standalone Web Session"}
            </div>
          </div>
        </div>
        <div className="flex items-center gap-2 text-[11px] font-mono tabular-nums text-slate-300 shrink-0">
          <Wifi className={`w-3.5 h-3.5 ${settings.phoneLinked ? "text-sky-400" : "text-slate-500"}`} />
          <span>{settings.phoneBatteryPercent}%</span>
        </div>
      </div>

      {/* Scrollable Thumb-Friendly Content Body */}
      <div className="flex-1 overflow-y-auto px-4 py-4 space-y-4">
        {mobileTab === "assistant" && (
          <>
            {/* Compact Hero Card */}
            <div className="rounded-2xl bg-[#0F141F] border border-white/[0.09] p-4 flex items-center gap-3.5">
              <NovaOrb
                state={interactionState}
                size="md"
                onClick={onToggleVoice}
                title="Tap to toggle NOVA Voice"
              />
              <div className="min-w-0 flex-1">
                <div className="text-sm font-semibold text-white">
                  {voiceActive
                    ? "Listening to you..."
                    : aiBusy
                    ? "Thinking..."
                    : "How can NOVA help?"}
                </div>
                <p className="text-[11px] text-slate-400 mt-0.5 leading-snug">
                  {settings.phoneLinked
                    ? `Synced with Windows desktop · ${unreadAlerts.length} notifications`
                    : "Web companion preview · Link desktop for LAN notifications"}
                </p>
              </div>
            </div>

            {/* Quick Mobile Prompts */}
            <div className="flex items-center gap-2 overflow-x-auto pb-1">
              {[
                "Summarize unread chats",
                "Check desktop tasks",
                "Review today's reminders",
              ].map((q) => (
                <button
                  key={q}
                  type="button"
                  disabled={aiBusy}
                  onClick={() => onSubmitPrompt(q)}
                  className="min-h-[44px] px-3.5 rounded-xl bg-[#121723] hover:bg-[#192030] border border-white/[0.09] text-xs text-slate-200 whitespace-nowrap shrink-0 cursor-pointer"
                >
                  {q}
                </button>
              ))}
            </div>

            {/* Mobile Conversation Feed */}
            <div className="space-y-2.5">
              {messages.slice(-5).map((msg) => (
                <div
                  key={msg.id}
                  className={`rounded-2xl px-3.5 py-2.5 text-xs leading-relaxed border ${
                    msg.role === "user"
                      ? "ml-8 bg-sky-500/18 border-sky-400/30 text-white"
                      : "mr-4 bg-[#10141F] border-white/[0.08] text-slate-200"
                  }`}
                >
                  <div className="text-[10px] font-mono text-slate-400 mb-0.5 tabular-nums">
                    {msg.role === "user" ? "You" : "NOVA"} · {msg.timestamp}
                  </div>
                  <p>{msg.text}</p>
                </div>
              ))}
            </div>

            {/* Mobile Notifications Stack */}
            <div className="space-y-2 pt-1">
              <div className="flex items-center justify-between text-xs font-medium text-slate-300">
                <span className="inline-flex items-center gap-1.5">
                  <Bell className="w-3.5 h-3.5 text-sky-400" />
                  Notifications
                </span>
                <span className="font-mono text-[11px] text-slate-400 tabular-nums">
                  {unreadAlerts.length} unread
                </span>
              </div>
              {alerts.slice(0, 2).map((alert) => (
                <div
                  key={alert.id}
                  className="rounded-2xl bg-[#10141F] border border-white/[0.08] px-3.5 py-3 flex items-center justify-between gap-3"
                >
                  <div className="min-w-0">
                    <div className="text-xs font-medium text-white truncate">{alert.title}</div>
                    <div className="text-[11px] text-slate-400 truncate mt-0.5">{alert.body}</div>
                  </div>
                  <button
                    type="button"
                    onClick={() => onMarkAlertDone(alert)}
                    className="min-h-[44px] min-w-[44px] flex items-center justify-center rounded-xl bg-white/[0.05] hover:bg-white/[0.1] text-sky-300 shrink-0 cursor-pointer"
                    aria-label={`Mark ${alert.title} done`}
                  >
                    <CheckCircle2 className="w-4 h-4" />
                  </button>
                </div>
              ))}
            </div>
          </>
        )}

        {mobileTab === "voice" && (
          <div className="flex flex-col items-center justify-center text-center py-6 space-y-5">
            <NovaOrb
              state={interactionState}
              size="lg"
              onClick={onToggleVoice}
              title="Tap to start or stop NOVA Voice"
            />
            <div className="space-y-1.5 max-w-[280px]">
              <h3 className="text-base font-semibold text-white">
                {voiceActive
                  ? interactionState === "speaking"
                    ? "NOVA is Speaking"
                    : "NOVA is Listening"
                  : "Tap Orb for Voice"}
              </h3>
              <p className="text-xs text-slate-400 leading-relaxed">
                {liveAssistantCaption ||
                  liveUserCaption ||
                  "Ask for a quick reply, check your tasks, or control connected Windows workspace actions."}
              </p>
            </div>
            {(voiceActive || interactionState === "speaking") && (
              <div className="flex items-center justify-center gap-1 h-6" aria-hidden="true">
                <span className="w-1 h-3 rounded-full bg-sky-400 nova-wave-1" />
                <span className="w-1 h-6 rounded-full bg-cyan-300 nova-wave-2" />
                <span className="w-1 h-4 rounded-full bg-violet-400 nova-wave-3" />
                <span className="w-1 h-6 rounded-full bg-sky-300 nova-wave-4" />
                <span className="w-1 h-3 rounded-full bg-sky-400 nova-wave-5" />
              </div>
            )}
            <button
              type="button"
              onClick={voiceActive && aiBusy ? onCancelPrompt : onToggleVoice}
              className={`min-h-[48px] px-6 rounded-2xl border text-sm font-medium inline-flex items-center gap-2 cursor-pointer transition-colors ${
                voiceActive
                  ? "bg-rose-500/20 border-rose-400/40 text-rose-100"
                  : "bg-sky-500/22 border-sky-400/45 text-white"
              }`}
            >
              {voiceActive ? <MicOff className="w-4 h-4" /> : <Mic className="w-4 h-4" />}
              <span>{voiceActive ? "End Voice Session" : "Start Voice Session"}</span>
            </button>
          </div>
        )}

        {mobileTab === "camera" && (
          <div className="space-y-4">
            <div className="rounded-2xl overflow-hidden bg-[#070A10] border border-white/[0.12] aspect-[4/3] flex flex-col justify-between relative">
              {/* Top HUD Orb Reticle Inside Viewfinder */}
              <div className="relative z-10 flex items-center justify-between px-3 pt-2.5">
                <span className="text-[10px] font-mono text-cyan-300/85 tracking-wider uppercase">
                  NOVA Vision HUD
                </span>
                <NovaOrb state={interactionState} size="xs" hudRings />
              </div>

              {cameraActive ? (
                <video
                  ref={videoRef}
                  autoPlay
                  muted
                  playsInline
                  className="absolute inset-0 w-full h-full object-cover"
                />
              ) : (
                <div className="relative z-10 px-5 text-center space-y-1.5 my-auto">
                  <Camera className="w-6 h-6 text-sky-400 mx-auto" />
                  <div className="text-xs font-medium text-white">Camera &amp; Visual Context</div>
                  <p className="text-[11px] text-slate-400 leading-relaxed">
                    {cameraError ||
                      "Tap shutter below for local preview. Zero frames leave your device unless you ask NOVA."}
                  </p>
                </div>
              )}

              {/* Viewfinder Corner Framing Brackets & Center Focus Reticle */}
              <div aria-hidden="true" className="pointer-events-none absolute inset-5">
                <span className="absolute top-0 left-0 w-3.5 h-3.5 border-t-2 border-l-2 border-cyan-300/55" />
                <span className="absolute top-0 right-0 w-3.5 h-3.5 border-t-2 border-r-2 border-cyan-300/55" />
                <span className="absolute bottom-0 left-0 w-3.5 h-3.5 border-b-2 border-l-2 border-cyan-300/55" />
                <span className="absolute bottom-0 right-0 w-3.5 h-3.5 border-b-2 border-r-2 border-cyan-300/55" />
                <span className="absolute top-1/2 left-1/2 -translate-x-1/2 -translate-y-1/2 w-6 h-6 border border-white/25" />
              </div>

              {/* Bottom Shutter Control Strip */}
              <div className="relative z-10 bg-black/55 backdrop-blur-sm px-4 py-2.5 flex items-center justify-between border-t border-white/[0.08]">
                <span className="text-[10px] font-mono text-slate-300">
                  {cameraActive ? "LIVE" : "STANDBY"}
                </span>
                <button
                  type="button"
                  onClick={() => void toggleMobileCamera()}
                  aria-label={cameraActive ? "Stop Camera Preview" : "Enable Camera Preview"}
                  className={`w-10 h-10 rounded-full border-2 flex items-center justify-center cursor-pointer transition-transform active:scale-95 ${
                    cameraActive
                      ? "bg-rose-500 border-white text-white"
                      : "bg-white border-slate-300 text-slate-900"
                  }`}
                >
                  {cameraActive ? <CameraOff className="w-4 h-4" /> : <Camera className="w-4 h-4" />}
                </button>
                <span className="text-[10px] font-mono text-slate-400">
                  {cameraActive ? "LOCAL" : "OFF"}
                </span>
              </div>
            </div>

            <div className="rounded-2xl bg-[#10141F] border border-white/[0.08] p-3.5 space-y-2.5">
              <div className="text-xs font-semibold text-white">Context Permissions</div>
              {[
                { key: "documentUnderstanding" as const, label: "Document & Visual Context" },
                { key: "notificationPreviews" as const, label: "Notification Mirroring" },
                { key: "phoneLinkLan" as const, label: "Local Wi-Fi Phone Link" },
              ].map((item) => {
                const enabled = privacyState.scopes[item.key];
                return (
                  <button
                    key={item.key}
                    type="button"
                    onClick={() => onSetPrivacyScope(item.key, !enabled)}
                    className="w-full min-h-[44px] flex items-center justify-between gap-2 px-3 rounded-xl bg-[#080A0F] border border-white/[0.07] text-xs text-slate-200 cursor-pointer"
                  >
                    <span>{item.label}</span>
                    <span className="font-mono text-[11px] text-sky-300">
                      {enabled ? "Allowed" : "Off"}
                    </span>
                  </button>
                );
              })}
            </div>
          </div>
        )}

        {mobileTab === "devices" && (
          <div className="space-y-3">
            <div className="rounded-2xl bg-[#10141F] border border-white/[0.09] p-4 space-y-3">
              <div className="flex items-center justify-between gap-2">
                <div className="flex items-center gap-2.5">
                  <Laptop className="w-4 h-4 text-sky-400" />
                  <div>
                    <div className="text-xs font-semibold text-white">Windows Desktop Link</div>
                    <div className="text-[11px] text-slate-400 font-mono tabular-nums">
                      Code {settings.phonePairingCode} · {settings.phoneLinked ? "Connected" : "Unpaired"}
                    </div>
                  </div>
                </div>
                <button
                  type="button"
                  onClick={onTogglePhoneLink}
                  className={`min-h-[44px] px-3 rounded-xl border text-xs font-medium cursor-pointer ${
                    settings.phoneLinked
                      ? "bg-emerald-500/18 border-emerald-400/35 text-emerald-100"
                      : "bg-sky-500/20 border-sky-400/40 text-white"
                  }`}
                >
                  {settings.phoneLinked ? "Linked" : "Pair"}
                </button>
              </div>
              <div className="grid grid-cols-2 gap-2">
                <button
                  type="button"
                  onClick={onFindMyPhone}
                  className="min-h-[44px] rounded-xl bg-[#080A0F] hover:bg-[#151B28] border border-white/[0.08] text-xs text-slate-200 cursor-pointer"
                >
                  Ping Phone
                </button>
                <button
                  type="button"
                  onClick={onRegeneratePhoneCode}
                  className="min-h-[44px] rounded-xl bg-[#080A0F] hover:bg-[#151B28] border border-white/[0.08] text-xs text-slate-200 inline-flex items-center justify-center gap-1.5 cursor-pointer"
                >
                  <RefreshCw className="w-3.5 h-3.5" />
                  New Code
                </button>
              </div>
            </div>

            <div className="rounded-2xl bg-[#10141F] border border-white/[0.08] p-3.5 space-y-2">
              <div className="text-xs font-semibold text-white">Cross-Device Activity</div>
              {activityJobs.slice(0, 3).map((job) => (
                <div
                  key={job.id}
                  className="rounded-xl bg-[#080A0F] border border-white/[0.06] px-3 py-2 flex items-center justify-between gap-2 text-xs"
                >
                  <div className="min-w-0">
                    <div className="font-medium text-slate-100 truncate">{job.app}</div>
                    <div className="text-[11px] text-slate-400 truncate">{job.title}</div>
                  </div>
                  <span className="font-mono text-[10px] text-sky-300 shrink-0">{job.status}</span>
                </div>
              ))}
            </div>
          </div>
        )}
      </div>

      {/* Natural Thumb Zone Composer + 4-Destination Bottom Navigation */}
      <div className="bg-[#090C13]/95 border-t border-white/[0.08]">
        {mobileTab === "assistant" && (
          <form onSubmit={handleMobileSubmit} className="px-3 pt-2.5 pb-1 flex items-center gap-2">
            <input
              type="text"
              value={mobilePrompt}
              onChange={(e) => setMobilePrompt(e.target.value)}
              placeholder="Ask NOVA..."
              className="flex-1 min-h-[44px] bg-[#111520] border border-white/[0.1] rounded-xl px-3 text-xs text-white placeholder:text-slate-500 focus:outline-none focus:border-sky-400/50"
            />
            <button
              type="submit"
              disabled={aiBusy || !mobilePrompt.trim()}
              aria-label="Send mobile command"
              className="min-h-[44px] min-w-[44px] flex items-center justify-center rounded-xl bg-sky-500/24 border border-sky-400/40 text-white disabled:opacity-40 cursor-pointer"
            >
              <Send className="w-4 h-4" />
            </button>
          </form>
        )}

        <nav aria-label="NOVA Mobile navigation" className="grid grid-cols-4 h-16">
          {(
            [
              { id: "assistant", label: "Assistant", icon: MessageSquare },
              { id: "voice", label: "Voice", icon: Mic },
              { id: "camera", label: "Camera", icon: Camera },
              { id: "devices", label: "Devices", icon: Smartphone },
            ] as const
          ).map((item) => {
            const Icon = item.icon;
            const active = mobileTab === item.id;
            return (
              <button
                key={item.id}
                type="button"
                onClick={() => setMobileTab(item.id)}
                className={`min-h-[44px] flex flex-col items-center justify-center gap-1 transition-colors cursor-pointer ${
                  active ? "text-sky-300" : "text-slate-400 hover:text-slate-200"
                }`}
              >
                <Icon className="w-[18px] h-[18px]" />
                <span className="text-[10.5px] font-medium tracking-tight">{item.label}</span>
              </button>
            );
          })}
        </nav>
      </div>
    </div>
  );

  if (!embeddedPreview) {
    return <div className="p-3 nova-panel-enter">{phoneShell}</div>;
  }

  return (
    <div className="grid grid-cols-1 lg:grid-cols-12 gap-6 items-start nova-panel-enter">
      {/* Interactive Mobile Companion Viewport */}
      <div className="lg:col-span-5 flex justify-center">{phoneShell}</div>

      {/* Cross-Device Identity & Honest Runtime Coverage */}
      <div className="lg:col-span-7 space-y-4">
        <NovaSurface elevated className="p-5 space-y-3">
          <div className="flex items-center gap-3">
            <NovaOrb state={interactionState} size="sm" />
            <div>
              <h3 className="text-sm font-semibold text-white">
                NOVA Cross-Device Identity
              </h3>
              <p className="text-xs text-slate-400">
                Unified graphite surface, cyan/violet optical orb, and shared workflow language across Windows, Android, and Linux.
              </p>
            </div>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 pt-1">
            {[
              {
                os: "Windows 10 / 11",
                target: "WindowsNotch & WindowsNotchPro (WPF .NET 8)",
                status: "Native source included; compile on Windows",
              },
              {
                os: "Android Companion",
                target: "Notch Island LAN Phone Link & Mobile Web",
                status: settings.phoneLinked ? `Paired (${settings.phoneName})` : "Ready to pair",
              },
              {
                os: "Linux / Browser",
                target: "NOVA Command Center & Signature Notch",
                status: "Running live in browser + Express backend",
              },
            ].map((platform) => (
              <div
                key={platform.os}
                className="rounded-xl bg-[#080A0F]/90 border border-white/[0.08] p-3.5 space-y-1.5"
              >
                <div className="text-xs font-semibold text-white">{platform.os}</div>
                <div className="text-[11px] text-slate-300 leading-snug">{platform.target}</div>
                <div className="text-[10.5px] font-mono text-sky-300/90">{platform.status}</div>
              </div>
            ))}
          </div>
        </NovaSurface>

        <NovaSurface className="p-5 space-y-3">
          <NovaSectionHeader
            eyebrow="Platform Honesty"
            title="Live vs. Native Device Capabilities"
            subtitle="NOVA never pretends an OS-native integration works inside a sandboxed web tab."
          />
          <div className="divide-y divide-white/[0.06] text-xs">
            <div className="py-2.5 flex items-center justify-between gap-3">
              <span className="text-slate-200 inline-flex items-center gap-2">
                <Sparkles className="w-3.5 h-3.5 text-sky-400" />
                Gemini AI Reasoning, Streaming &amp; File Grounding
              </span>
              <span className="font-mono text-[11px] text-emerald-300">Live Here</span>
            </div>
            <div className="py-2.5 flex items-center justify-between gap-3">
              <span className="text-slate-200 inline-flex items-center gap-2">
                <Camera className="w-3.5 h-3.5 text-sky-400" />
                Browser Camera Preview &amp; Voice Microphone
              </span>
              <span className="font-mono text-[11px] text-emerald-300">Live With Permission</span>
            </div>
            <div className="py-2.5 flex items-center justify-between gap-3">
              <span className="text-slate-200 inline-flex items-center gap-2">
                <Shield className="w-3.5 h-3.5 text-violet-300" />
                Win32 Window Capture, UI Automation &amp; DPAPI Vault
              </span>
              <span className="font-mono text-[11px] text-amber-300">Windows Desktop Runtime</span>
            </div>
            <div className="py-2.5 flex items-center justify-between gap-3">
              <span className="text-slate-200 inline-flex items-center gap-2">
                <Smartphone className="w-3.5 h-3.5 text-violet-300" />
                Android Background Notification Listener &amp; CameraX
              </span>
              <span className="font-mono text-[11px] text-amber-300">Android Companion App</span>
            </div>
          </div>
        </NovaSurface>
      </div>
    </div>
  );
};
