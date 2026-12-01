import React, { useEffect, useState } from "react";
import JSZip from "jszip";
import { AnimatePresence, motion } from "motion/react";
import {
  CheckCircle2,
  Code2,
  Cpu,
  Download,
  FileCode2,
  FolderTree,
  Globe,
  Laptop,
  Lock,
  ShieldCheck,
  Smartphone,
  Terminal,
  X,
} from "lucide-react";

interface NativeArchitectureDrawerProps {
  open: boolean;
  onClose: () => void;
}

interface SourceBundleFile {
  path: string;
  content: string;
}

type DrawerSection = "wpf" | "privacy" | "qa" | "platforms";

export const NativeArchitectureDrawer: React.FC<NativeArchitectureDrawerProps> = ({
  open,
  onClose,
}) => {
  const [section, setSection] = useState<DrawerSection>("wpf");
  const [bundleFiles, setBundleFiles] = useState<SourceBundleFile[]>([]);
  const [selectedFile, setSelectedFile] = useState<string>("WindowsNotch/MainWindow.JangoGpu.cs");
  const [exporting, setExporting] = useState(false);
  const [exportedDone, setExportedDone] = useState(false);

  useEffect(() => {
    if (!open || bundleFiles.length > 0) return;
    fetch("/api/notch/source-bundle")
      .then((r) => (r.ok ? r.json() : null))
      .then((data: { files?: SourceBundleFile[] } | null) => {
        if (data?.files && data.files.length > 0) {
          setBundleFiles(data.files);
        }
      })
      .catch(() => {});
  }, [open, bundleFiles.length]);

  const handleDownloadZip = async () => {
    setExporting(true);
    try {
      let files = bundleFiles;
      if (files.length === 0) {
        const res = await fetch("/api/notch/source-bundle");
        if (res.ok) {
          const data = (await res.json()) as { files?: SourceBundleFile[] };
          files = data.files ?? [];
          setBundleFiles(files);
        }
      }
      const zip = new JSZip();
      for (const file of files) {
        zip.file(file.path, file.content);
      }
      const blob = await zip.generateAsync({ type: "blob" });
      const url = URL.createObjectURL(blob);
      const a = document.createElement("a");
      a.href = url;
      a.download = "WindowsNotch-1.20.1-WPF-Source.zip";
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
      setExportedDone(true);
      window.setTimeout(() => setExportedDone(false), 3000);
    } finally {
      setExporting(false);
    }
  };

  const activeFileObj =
    bundleFiles.find((f) => f.path === selectedFile) ?? bundleFiles[0] ?? null;

  return (
    <AnimatePresence>
      {open && (
        <>
          <motion.div
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{ opacity: 0 }}
            onClick={onClose}
            className="fixed inset-0 z-50 bg-black/60 backdrop-blur-sm"
          />
          <motion.aside
            initial={{ x: "100%" }}
            animate={{ x: 0 }}
            exit={{ x: "100%" }}
            transition={{ duration: 0.28, ease: [0.16, 1, 0.3, 1] }}
            className="fixed right-0 top-0 bottom-0 z-50 w-full max-w-2xl bg-[#0B0E14]/96 border-l border-white/12 shadow-2xl flex flex-col text-slate-100"
          >
            {/* Header */}
            <div className="px-6 py-4 border-b border-white/10 flex items-center justify-between gap-4">
              <div className="min-w-0">
                <div className="text-[11px] font-mono text-sky-300">
                  Windows Notch · Release 1.20.1 · MIT License
                </div>
                <h2 className="text-base font-semibold text-white truncate">
                  Native WPF / .NET 8 Architecture & Cross-Platform Specs
                </h2>
              </div>
              <div className="flex items-center gap-2 shrink-0">
                <button
                  type="button"
                  onClick={handleDownloadZip}
                  disabled={exporting}
                  className="px-3 py-1.5 rounded-xl bg-sky-500/20 hover:bg-sky-500/30 border border-sky-400/35 text-xs font-medium text-sky-100 flex items-center gap-1.5 transition-colors whitespace-nowrap"
                >
                  {exportedDone ? (
                    <>
                      <CheckCircle2 className="w-3.5 h-3.5 text-emerald-300" />
                      Exported ZIP
                    </>
                  ) : (
                    <>
                      <Download className="w-3.5 h-3.5" />
                      {exporting ? "Packing..." : "Download WPF Source"}
                    </>
                  )}
                </button>
                <button
                  type="button"
                  onClick={onClose}
                  aria-label="Close architecture drawer"
                  className="p-2 rounded-xl bg-white/[0.05] hover:bg-white/12 text-slate-300"
                >
                  <X className="w-4 h-4" />
                </button>
              </div>
            </div>

            {/* Section tabs */}
            <div className="px-6 py-2.5 border-b border-white/8 flex items-center gap-2 overflow-x-auto">
              {(
                [
                  { id: "wpf", label: "WPF C# Codebase", icon: Code2 },
                  { id: "privacy", label: "Local Storage & Privacy", icon: ShieldCheck },
                  { id: "qa", label: "Design-QA & Build CLI", icon: Terminal },
                  { id: "platforms", label: "Cross-Platform", icon: Globe },
                ] as const
              ).map((tab) => {
                const Icon = tab.icon;
                const active = section === tab.id;
                return (
                  <button
                    key={tab.id}
                    type="button"
                    onClick={() => setSection(tab.id)}
                    className={`px-3 py-1.5 rounded-lg text-xs flex items-center gap-1.5 whitespace-nowrap shrink-0 transition-colors ${
                      active
                        ? "bg-white/12 text-white font-medium"
                        : "text-slate-400 hover:text-slate-200 hover:bg-white/[0.04]"
                    }`}
                  >
                    <Icon className="w-3.5 h-3.5" />
                    {tab.label}
                  </button>
                );
              })}
            </div>

            {/* Body */}
            <div className="flex-1 overflow-y-auto p-6 space-y-5 text-xs leading-relaxed">
              {section === "wpf" && (
                <>
                  <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
                    <div className="rounded-xl bg-white/[0.04] border border-white/8 p-3.5">
                      <div className="flex items-center gap-2 text-sky-300 font-medium mb-1">
                        <Cpu className="w-3.5 h-3.5" />
                        Release 1.20.1 GPU
                      </div>
                      <p className="text-slate-400">
                        Jango uses WPF <span className="font-mono text-slate-200">BitmapCache</span> +{" "}
                        <span className="font-mono text-slate-200">CompositionTarget.Rendering</span>{" "}
                        for hardware transforms and sub-1% idle CPU.
                      </p>
                    </div>
                    <div className="rounded-xl bg-white/[0.04] border border-white/8 p-3.5">
                      <div className="flex items-center gap-2 text-emerald-300 font-medium mb-1">
                        <FolderTree className="w-3.5 h-3.5" />
                        Partial Classes
                      </div>
                      <p className="text-slate-400">
                        Organized into modular partial classes (<span className="font-mono text-slate-200">MainWindow.*.cs</span>) and dedicated service classes.
                      </p>
                    </div>
                    <div className="rounded-xl bg-white/[0.04] border border-white/8 p-3.5">
                      <div className="flex items-center gap-2 text-amber-300 font-medium mb-1">
                        <Lock className="w-3.5 h-3.5" />
                        Single Instance
                      </div>
                      <p className="text-slate-400">
                        Enforces global Mutex guard, <span className="font-mono text-slate-200">SessionSwitch</span> lock-screen isolation, and SHA-256 updater.
                      </p>
                    </div>
                  </div>

                  {/* Interactive source viewer */}
                  <div className="rounded-xl border border-white/10 overflow-hidden bg-black/40">
                    <div className="flex items-center gap-1.5 overflow-x-auto px-3 py-2 border-b border-white/8 bg-white/[0.03]">
                      {bundleFiles.map((f) => (
                        <button
                          key={f.path}
                          type="button"
                          onClick={() => setSelectedFile(f.path)}
                          className={`px-2.5 py-1 rounded-lg font-mono text-[11px] flex items-center gap-1.5 whitespace-nowrap shrink-0 transition-colors ${
                            activeFileObj?.path === f.path
                              ? "bg-sky-500/20 text-sky-200 border border-sky-400/30"
                              : "text-slate-400 hover:text-slate-200 hover:bg-white/[0.06]"
                          }`}
                        >
                          <FileCode2 className="w-3 h-3" />
                          {f.path.split("/").pop()}
                        </button>
                      ))}
                    </div>
                    <pre className="p-4 text-[11px] font-mono text-slate-300 overflow-x-auto max-h-[340px] leading-5">
                      {activeFileObj?.content ?? "Loading native WPF project files..."}
                    </pre>
                  </div>
                </>
              )}

              {section === "privacy" && (
                <div className="space-y-4">
                  <div className="rounded-xl bg-white/[0.04] border border-white/8 p-4 space-y-2">
                    <h3 className="text-sm font-semibold text-white">
                      Local Data Directory (%APPDATA%\WindowsNotch)
                    </h3>
                    <p className="text-slate-400">
                      Every setting, pinned shelf item, to-do reminder, voice memory profile, and crash log stays strictly on your PC inside{" "}
                      <span className="font-mono text-sky-300">%APPDATA%\WindowsNotch</span>.
                    </p>
                    <ul className="space-y-1 text-slate-300 font-mono text-[11px] pt-1">
                      <li>settings.json — appearance, gestures, claps, break intervals, hotkeys</li>
                      <li>shelf.json — persisted drag-and-drop files, folders, text snippets</li>
                      <li>todos.json — natural-language tasks, due times, snooze state</li>
                      <li>memory.json — user name, hobbies, recent voice context, long-term notes</li>
                    </ul>
                  </div>

                  <div className="rounded-xl bg-white/[0.04] border border-white/8 p-4 space-y-2">
                    <h3 className="text-sm font-semibold text-white">
                      Zero-Recording Hardware & Lock-Screen Guarantees
                    </h3>
                    <ul className="space-y-1.5 text-slate-300 list-disc pl-4">
                      <li>
                        <strong>Camera Gestures:</strong> Hand pose frames are evaluated locally in volatile RAM and discarded immediately — never saved to disk or uploaded.
                      </li>
                      <li>
                        <strong>Clap Detection:</strong> Short-window impulse energy runs locally without recording, storing, or transmitting microphone audio.
                      </li>
                      <li>
                        <strong>Lock Screen Isolation:</strong> Subscribes to <span className="font-mono">SystemEvents.SessionSwitch</span> to pause camera, microphone, voice, breaks, and privacy screens immediately upon lock.
                      </li>
                      <li>
                        <strong>Confirm-Before-Send Messaging:</strong> Voice-drafted replies are always read aloud and require explicit confirmation before dispatch.
                      </li>
                    </ul>
                  </div>
                </div>
              )}

              {section === "qa" && (
                <div className="space-y-4">
                  <div className="rounded-xl bg-white/[0.04] border border-white/8 p-4 space-y-2.5">
                    <h3 className="text-sm font-semibold text-white">
                      Build, Publish & Design-QA CLI Commands
                    </h3>
                    <pre className="p-3 rounded-lg bg-black/50 border border-white/8 font-mono text-[11px] text-sky-200 overflow-x-auto">
{`# Build native Windows 10/11 WPF executable (.NET 8)
dotnet publish WindowsNotch\\WindowsNotch.csproj -c Release -r win-x64 --self-contained true

# Run automated Design-QA screenshot suite (captures collapsed, peek, all 9 tabs & overlays)
WindowsNotch.exe --design-qa

# Run headless startup & service smoke test
WindowsNotch.exe --smoke-test`}
                    </pre>
                  </div>

                  <div className="rounded-xl bg-white/[0.04] border border-white/8 p-4 space-y-2">
                    <h3 className="text-sm font-semibold text-white">Known Platform Limitations</h3>
                    <ul className="space-y-1.5 text-slate-300 list-disc pl-4">
                      <li>
                        Windows UWP/Win32 notification listener access requires Windows 10 build 19041+ and Notification Access permission enabled in Settings.
                      </li>
                      <li>
                        Direct inline reply depends on whether the source messenger (WhatsApp Desktop, Telegram, Phone Link) exposes a WinRT toast quick-reply input; otherwise Windows Notch gracefully falls back to Copy &amp; Open.
                      </li>
                      <li>
                        Browser sandbox mode demonstrates desktop lock, fullscreen hiding, and file explorer reveal without mutating host OS processes.
                      </li>
                    </ul>
                  </div>
                </div>
              )}

              {section === "platforms" && (
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                  <div className="rounded-xl bg-white/[0.04] border border-white/8 p-4 space-y-1.5">
                    <div className="flex items-center gap-2 text-emerald-300 font-semibold">
                      <Smartphone className="w-4 h-4" />
                      Android Companion
                    </div>
                    <p className="text-slate-400">
                      Kotlin + Jetpack Compose foreground overlay pill with <span className="font-mono text-slate-200">NotificationListenerService</span>, media session controls, and local LAN pairing for desktop chat mirroring.
                    </p>
                  </div>
                  <div className="rounded-xl bg-white/[0.04] border border-white/8 p-4 space-y-1.5">
                    <div className="flex items-center gap-2 text-amber-300 font-semibold">
                      <Laptop className="w-4 h-4" />
                      Linux GTK / MPRIS
                    </div>
                    <p className="text-slate-400">
                      GTK4 Layer-Shell top-center notch (Wayland &amp; X11) hooked into D-Bus <span className="font-mono text-slate-200">org.mpris.MediaPlayer2</span>, <span className="font-mono text-slate-200">org.freedesktop.Notifications</span>, and PipeWire audio telemetry.
                    </p>
                  </div>
                  <div className="rounded-xl bg-white/[0.04] border border-white/8 p-4 space-y-1.5">
                    <div className="flex items-center gap-2 text-sky-300 font-semibold">
                      <Smartphone className="w-4 h-4" />
                      iOS Dynamic Island
                    </div>
                    <p className="text-slate-400">
                      SwiftUI + <span className="font-mono text-slate-200">ActivityKit</span> Live Activities for break countdowns, Claude Code / build timers, and Jango status pinned natively inside the iPhone Dynamic Island.
                    </p>
                  </div>
                  <div className="rounded-xl bg-white/[0.04] border border-white/8 p-4 space-y-1.5">
                    <div className="flex items-center gap-2 text-violet-300 font-semibold">
                      <Globe className="w-4 h-4" />
                      Web Live Preview
                    </div>
                    <p className="text-slate-400">
                      Interactive React + Express edition running live right now with GPU-composited Jango animations, Gemini Live voice, real audio playback, and local storage persistence.
                    </p>
                  </div>
                </div>
              )}
            </div>
          </motion.aside>
        </>
      )}
    </AnimatePresence>
  );
};
