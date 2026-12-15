import React, { useState } from "react";
import {
  Activity,
  AlertTriangle,
  Code2,
  Cpu,
  FolderGit2,
  Layers,
  Play,
  RefreshCw,
  Shield,
  Terminal,
  Zap,
} from "lucide-react";
import type { PrivacyOperatingMode } from "../utils/novaPhase3Engine";
import type {
  AdaptiveWorkspaceRecommendation,
  DeveloperWorkspaceReport,
  NovaEventRecord,
} from "../utils/novaCoreArchitecture";

export interface NovaDeveloperAndAdaptiveTabProps {
  privacyMode: PrivacyOperatingMode;
  adaptation: AdaptiveWorkspaceRecommendation;
  recentEvents: NovaEventRecord[];
  onSwitchWorkspaceTab: (tabId: string) => void;
  onRunAutonomyGoal: (goal: string) => void;
}

export const NovaDeveloperAndAdaptiveTab: React.FC<NovaDeveloperAndAdaptiveTabProps> = ({
  privacyMode,
  adaptation,
  recentEvents,
  onSwitchWorkspaceTab,
  onRunAutonomyGoal,
}) => {
  const [subpath, setSubpath] = useState("");
  const [includeAiBrief, setIncludeAiBrief] = useState(false);
  const [scanning, setScanning] = useState(false);
  const [report, setReport] = useState<DeveloperWorkspaceReport | null>(null);
  const [scanError, setScanError] = useState<string | null>(null);

  const handleScanWorkspace = async () => {
    setScanning(true);
    setScanError(null);
    try {
      const resp = await fetch("/api/dev/analyze", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          privacyMode,
          subpath: subpath.trim(),
          includeAiBrief,
        }),
      });
      const data = (await resp.json()) as DeveloperWorkspaceReport & { error?: string };
      if (!resp.ok || !data.ok) {
        setScanError(data.error || "Unable to analyze workspace directory.");
        setReport(null);
      } else {
        setReport(data);
      }
    } catch {
      setScanError("Failed to contact Developer Intelligence endpoint.");
    } finally {
      setScanning(false);
    }
  };

  return (
    <div className="space-y-6">
      <div>
        <h2 className="text-base font-semibold text-white">
          Developer Intelligence &amp; Adaptive Workspace
        </h2>
        <p className="text-xs text-slate-400 mt-1">
          On-demand, bounded, read-only codebase diagnostics paired with NOVA&apos;s event-driven Adaptive Workspace posture (runs offline by default; pauses automatically in PRIVATE mode).
        </p>
      </div>

      {/* Adaptive Workspace Posture Card */}
      <div className="p-4 rounded-lg bg-[#111622] border border-sky-400/25 space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex items-center gap-2">
            <Layers className="w-4 h-4 text-sky-400" />
            <h3 className="text-sm font-medium text-white">
              Active Adaptive Mode: {adaptation.title}
            </h3>
          </div>
          <div className="flex items-center gap-2">
            <span className="text-[11px] font-mono px-2 py-0.5 rounded bg-sky-500/15 text-sky-200 border border-sky-400/30 uppercase">
              {adaptation.mode.replace(/_/g, " ")}
            </span>
            <span className="text-[11px] font-mono px-2 py-0.5 rounded bg-white/5 text-slate-300 border border-white/10">
              CPU: {adaptation.resourcePosture.replace(/_/g, " ")}
            </span>
          </div>
        </div>
        <p className="text-xs text-slate-300">{adaptation.adaptationReason}</p>
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-2">
          {adaptation.priorityActions.map((act) => (
            <button
              key={act.id}
              type="button"
              onClick={() => onSwitchWorkspaceTab(act.targetTab)}
              className="text-left p-2.5 rounded-md bg-[#0B0E14] hover:bg-white/[0.04] border border-white/10 space-y-1 transition-colors"
            >
              <div className="flex items-center gap-1.5 text-xs font-medium text-sky-200">
                <Zap className="w-3.5 h-3.5 text-sky-400 shrink-0" />
                <span>{act.label}</span>
              </div>
              <p className="text-[11px] text-slate-400">{act.detail}</p>
            </button>
          ))}
        </div>
      </div>

      {/* Developer Intelligence Scanner */}
      <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex items-center gap-2">
            <Code2 className="w-4 h-4 text-emerald-400" />
            <h3 className="text-sm font-medium text-white">
              Read-Only Codebase &amp; Build Intelligence
            </h3>
          </div>
          <span className="text-[11px] font-mono text-slate-400">
            Bounded (depth &le; 4, files &le; 450) · Zero writes
          </span>
        </div>

        <div className="flex flex-col sm:flex-row gap-2">
          <input
            value={subpath}
            onChange={(e) => setSubpath(e.target.value)}
            placeholder="Optional subfolder (e.g. WindowsNotch, src, or leave empty for full repo)"
            className="flex-1 bg-[#0B0E14] border border-white/15 rounded-md px-3 py-1.5 text-xs text-slate-100"
          />
          <label className="inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-md bg-[#0B0E14] border border-white/10 text-xs text-slate-300 cursor-pointer shrink-0">
            <input
              type="checkbox"
              checked={includeAiBrief}
              onChange={(e) => setIncludeAiBrief(e.target.checked)}
            />
            <span>Add Gemini Architecture Brief</span>
          </label>
          <button
            type="button"
            disabled={scanning || privacyMode === "PRIVATE"}
            onClick={() => void handleScanWorkspace()}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-md text-xs font-medium bg-emerald-500/20 hover:bg-emerald-500/30 text-emerald-200 border border-emerald-400/35 disabled:opacity-40 shrink-0"
          >
            <RefreshCw className={`w-3.5 h-3.5 ${scanning ? "animate-spin" : ""}`} />
            {scanning ? "Scanning..." : "Analyze Codebase"}
          </button>
        </div>

        {privacyMode === "PRIVATE" && (
          <div className="p-2.5 rounded bg-rose-500/10 border border-rose-400/25 text-xs text-rose-200 flex items-center gap-2">
            <Shield className="w-4 h-4 shrink-0 text-rose-400" />
            <span>Codebase inspection is paused while Privacy Mode is set to PRIVATE.</span>
          </div>
        )}

        {scanError && (
          <div className="p-2.5 rounded bg-amber-500/10 border border-amber-400/30 text-xs text-amber-200 flex items-center gap-2">
            <AlertTriangle className="w-4 h-4 shrink-0 text-amber-400" />
            <span>{scanError}</span>
          </div>
        )}

        {report && (
          <div className="space-y-3 pt-1">
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 text-xs">
              <div className="p-2.5 rounded bg-[#0B0E14] border border-white/10">
                <div className="text-[10px] font-mono text-slate-400">FILES SCANNED</div>
                <div className="text-sm font-semibold text-white mt-0.5 tabular-nums">
                  {report.totalFilesScanned}
                  {report.truncatedByCap ? "+" : ""}
                </div>
              </div>
              <div className="p-2.5 rounded bg-[#0B0E14] border border-white/10">
                <div className="text-[10px] font-mono text-slate-400">MEASURED LINES</div>
                <div className="text-sm font-semibold text-white mt-0.5 tabular-nums">
                  {report.totalLinesMeasured.toLocaleString()}
                </div>
              </div>
              <div className="p-2.5 rounded bg-[#0B0E14] border border-white/10">
                <div className="text-[10px] font-mono text-slate-400">STACKS</div>
                <div className="text-xs text-sky-200 mt-0.5 truncate">
                  {report.detectedStacks.join(", ") || "General"}
                </div>
              </div>
              <div className="p-2.5 rounded bg-[#0B0E14] border border-white/10">
                <div className="text-[10px] font-mono text-slate-400">SCAN LATENCY</div>
                <div className="text-xs text-emerald-300 mt-0.5 font-mono tabular-nums">
                  {report.scanDurationMs}ms ({report.modelUsed})
                </div>
              </div>
            </div>

            {report.aiBrief && (
              <div className="p-3 rounded-md bg-[#0B0E14] border border-sky-400/25 text-xs text-slate-200 whitespace-pre-wrap">
                <div className="text-[10px] font-mono uppercase text-sky-300 mb-1">
                  Gemini Architecture Brief
                </div>
                {report.aiBrief}
              </div>
            )}

            <div className="grid grid-cols-1 lg:grid-cols-2 gap-3">
              {/* Hotspots & Duplication Risks */}
              <div className="p-3 rounded-md bg-[#0B0E14] border border-white/10 space-y-2 text-xs">
                <div className="flex items-center gap-1.5 font-medium text-white">
                  <FolderGit2 className="w-3.5 h-3.5 text-amber-400" />
                  <span>Architectural Hotspots &amp; Duplication</span>
                </div>
                {report.topHotspots.length === 0 ? (
                  <p className="text-slate-400 text-[11px]">No oversized modules detected in this scope.</p>
                ) : (
                  <div className="space-y-1.5">
                    {report.topHotspots.map((h) => (
                      <div key={h.relativePath} className="p-2 rounded bg-white/[0.03] border border-white/5">
                        <div className="flex items-center justify-between gap-2">
                          <span className="font-mono text-[11px] text-slate-200 truncate">
                            {h.relativePath}
                          </span>
                          <span
                            className={`text-[10px] font-mono px-1.5 py-0.5 rounded shrink-0 ${
                              h.severity === "high"
                                ? "bg-rose-500/20 text-rose-200"
                                : "bg-amber-500/20 text-amber-200"
                            }`}
                          >
                            {h.lineCount} LOC
                          </span>
                        </div>
                        <p className="text-[11px] text-slate-400 mt-0.5">{h.reason}</p>
                      </div>
                    ))}
                  </div>
                )}
                {report.duplicationSignals.length > 0 && (
                  <div className="pt-1 border-t border-white/10 space-y-1">
                    <div className="text-[10px] font-mono uppercase text-slate-400">
                      Cross-Target Shared Files
                    </div>
                    {report.duplicationSignals.slice(0, 3).map((sig, i) => (
                      <p key={i} className="text-[11px] text-slate-300">
                        {sig}
                      </p>
                    ))}
                  </div>
                )}
              </div>

              {/* Suggested Build & Test Commands */}
              <div className="p-3 rounded-md bg-[#0B0E14] border border-white/10 space-y-2 text-xs">
                <div className="flex items-center justify-between">
                  <div className="flex items-center gap-1.5 font-medium text-white">
                    <Terminal className="w-3.5 h-3.5 text-emerald-400" />
                    <span>Detected Build &amp; Test Commands</span>
                  </div>
                  <button
                    type="button"
                    onClick={() => onRunAutonomyGoal("Prepare my development environment")}
                    className="inline-flex items-center gap-1 px-2 py-0.5 rounded bg-sky-500/15 text-sky-200 border border-sky-400/30 text-[11px]"
                  >
                    <Play className="w-3 h-3" />
                    Launch Dev Autonomy
                  </button>
                </div>
                <div className="space-y-1.5">
                  {report.suggestedCommands.map((cmd, idx) => (
                    <div
                      key={idx}
                      className="p-2 rounded bg-white/[0.03] border border-white/5 flex items-center justify-between gap-2"
                    >
                      <div className="min-w-0">
                        <div className="text-slate-200 font-medium text-[11px]">{cmd.label}</div>
                        <div className="font-mono text-[11px] text-emerald-300 truncate">
                          {cmd.command}
                        </div>
                      </div>
                      <span className="text-[10px] font-mono uppercase text-slate-400 shrink-0">
                        {cmd.category}
                      </span>
                    </div>
                  ))}
                </div>
                {report.dotnetProjects.length > 0 && (
                  <div className="pt-1 border-t border-white/10 text-[11px] text-slate-400">
                    <span className="font-mono text-slate-300">.NET Projects: </span>
                    {report.dotnetProjects.join(", ")}
                  </div>
                )}
              </div>
            </div>
          </div>
        )}
      </div>

      {/* Core Event Bus Stream (Secret-Redacted) */}
      <div className="p-4 rounded-lg bg-[#111622] border border-white/10 space-y-2.5">
        <div className="flex items-center justify-between">
          <div className="flex items-center gap-2">
            <Activity className="w-4 h-4 text-sky-400" />
            <h3 className="text-sm font-medium text-white">
              NOVA Core Event Bus &amp; Audit Trace (Secret-Redacted)
            </h3>
          </div>
          <span className="inline-flex items-center gap-1 text-[11px] font-mono text-slate-400">
            <Cpu className="w-3 h-3" />
            Event-Driven · Zero Tight Polling
          </span>
        </div>
        {recentEvents.length === 0 ? (
          <p className="text-xs text-slate-400">No core orchestration events recorded in this session yet.</p>
        ) : (
          <div className="space-y-1.5 max-h-48 overflow-y-auto">
            {recentEvents.map((evt) => (
              <div
                key={evt.id}
                className="p-2 rounded bg-[#0B0E14] border border-white/5 text-xs flex items-center justify-between gap-2"
              >
                <div className="min-w-0">
                  <span className="font-mono text-[10px] uppercase text-sky-300 mr-2">
                    [{evt.topic}]
                  </span>
                  <span className="text-slate-200">{evt.summary}</span>
                </div>
                <span className="text-[10px] font-mono text-slate-500 shrink-0">
                  {evt.source}
                </span>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
};
