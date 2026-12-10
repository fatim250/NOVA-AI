import React, { useEffect, useState } from "react";
import {
  Check,
  ChevronDown,
  ChevronRight,
  Circle,
  Clock,
  History,
  Loader2,
  Play,
  RotateCcw,
  ShieldAlert,
  Trash2,
  X,
} from "lucide-react";
import {
  isTerminalTaskStatus,
  type AutonomyStepState,
  type AutonomyTaskRecord,
  type VerificationStatus,
} from "../utils/novaAutonomyEngine";

interface AutonomyTaskCardProps {
  task: AutonomyTaskRecord;
  history: AutonomyTaskRecord[];
  onApprove: (payloadHash: string) => void;
  onDecline: (payloadHash: string) => void;
  onCancelOrDismiss: () => void;
  onResumeTask?: (taskId: string) => void;
  onDiscardTask?: (taskId: string) => void;
  onSelectHistoryTask?: (task: AutonomyTaskRecord) => void;
}

function renderStepIcon(state: AutonomyStepState) {
  switch (state) {
    case "Completed":
      return <Check className="w-3.5 h-3.5 text-emerald-400 shrink-0" />;
    case "Running":
    case "Verifying":
      return <Loader2 className="w-3.5 h-3.5 text-sky-300 animate-spin shrink-0" />;
    case "Recovering":
      return <RotateCcw className="w-3.5 h-3.5 text-amber-300 animate-spin shrink-0" />;
    case "Awaiting Approval":
      return <ShieldAlert className="w-3.5 h-3.5 text-amber-400 shrink-0" />;
    case "Failed":
      return <X className="w-3.5 h-3.5 text-rose-400 shrink-0" />;
    default:
      return <Circle className="w-3 h-3 text-slate-500 shrink-0" />;
  }
}

function verificationBadgeClass(status?: VerificationStatus): string {
  switch (status) {
    case "Verified":
      return "border-emerald-500/30 bg-emerald-500/10 text-emerald-300";
    case "Failed":
      return "border-rose-500/35 bg-rose-500/10 text-rose-300";
    case "Unknown":
      return "border-amber-500/30 bg-amber-500/10 text-amber-300";
    default:
      return "border-white/10 bg-white/5 text-slate-400";
  }
}

function statusBadgeClass(status: AutonomyTaskRecord["status"]): string {
  if (status === "Completed") return "border-emerald-500/30 bg-emerald-500/10 text-emerald-300";
  if (status === "PartiallyCompleted") return "border-amber-500/35 bg-amber-500/10 text-amber-200";
  if (status === "Awaiting Approval" || status === "Recovering") {
    return "border-amber-500/35 bg-amber-500/10 text-amber-300";
  }
  if (status === "Failed") return "border-rose-500/35 bg-rose-500/10 text-rose-300";
  return "border-white/15 bg-white/5 text-slate-200";
}

function formatDurationSeconds(startedAtIso: string, completedAtIso: string | undefined, nowMs: number): string {
  const start = Date.parse(startedAtIso);
  if (Number.isNaN(start)) return "0s";
  const end = completedAtIso ? Date.parse(completedAtIso) : nowMs;
  const secs = Math.max(0, Math.floor((end - start) / 1000));
  if (secs < 60) return `${secs}s`;
  const mins = Math.floor(secs / 60);
  const rem = secs % 60;
  return `${mins}m ${rem.toString().padStart(2, "0")}s`;
}

export const AutonomyTaskCard: React.FC<AutonomyTaskCardProps> = ({
  task,
  history,
  onApprove,
  onDecline,
  onCancelOrDismiss,
  onResumeTask,
  onDiscardTask,
  onSelectHistoryTask,
}) => {
  const [viewMode, setViewMode] = useState<"active" | "history">("active");
  const [expandedStepIds, setExpandedStepIds] = useState<Record<string, boolean>>({});
  const [nowMs, setNowMs] = useState(() => Date.now());

  const isTerminal = isTerminalTaskStatus(task.status);

  useEffect(() => {
    if (isTerminal && !task.pendingApproval) return;
    const timer = window.setInterval(() => setNowMs(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [isTerminal, task.pendingApproval]);

  const completedSteps = task.steps.filter((s) => s.state === "Completed").length;
  const progressPct =
    task.steps.length === 0
      ? task.status === "Completed"
        ? 100
        : 0
      : Math.round((completedSteps / task.steps.length) * 100);

  const elapsedLabel = formatDurationSeconds(task.startedAtIso, task.completedAtIso, nowMs);

  const approvalExpiresSec = task.pendingApproval
    ? Math.max(0, Math.ceil((Date.parse(task.pendingApproval.expiresAtIso) - nowMs) / 1000))
    : 0;

  const toggleStepDetails = (stepId: string) => {
    setExpandedStepIds((prev) => ({ ...prev, [stepId]: !prev[stepId] }));
  };

  return (
    <div className="pointer-events-auto mt-2.5 w-[min(94vw,496px)] rounded-2xl bg-[#11151D]/96 backdrop-blur-xl border border-white/12 p-4 shadow-2xl text-slate-100">
      {/* Header & Section Switcher */}
      <div className="flex items-start justify-between gap-3 mb-2.5">
        <div className="min-w-0">
          <div className="flex items-center gap-2">
            <span className="text-[10px] font-semibold uppercase tracking-wider text-slate-400">
              NOVA Task Center
            </span>
            <span className="text-[10px] text-slate-500">rev {task.planRevision}</span>
          </div>
          <div className="text-xs font-semibold text-white truncate mt-0.5">{task.goal}</div>
          {task.interpretedIntent?.objective && (
            <div className="text-[10.5px] text-slate-400 leading-snug mt-0.5 line-clamp-2">
              {task.interpretedIntent.objective}
            </div>
          )}
        </div>

        <div className="flex items-center gap-1.5 shrink-0">
          <button
            type="button"
            onClick={() => setViewMode((m) => (m === "active" ? "history" : "active"))}
            className="inline-flex items-center gap-1 px-2 py-0.5 rounded-md text-[10.5px] font-medium bg-white/6 hover:bg-white/12 border border-white/10 text-slate-200 transition-colors cursor-pointer"
            title="Switch between Active Plan and Execution History"
          >
            <History className="w-3 h-3" />
            {viewMode === "active" ? `History (${history.length})` : "Active Task"}
          </button>
          <span
            className={`text-[10.5px] font-medium px-2 py-0.5 rounded-md border ${statusBadgeClass(task.status)}`}
          >
            {task.status}
          </span>
        </div>
      </div>

      {/* A. Active Task Progress & Timing */}
      <div className="mb-3">
        <div className="flex items-center justify-between text-[10px] text-slate-400 mb-1">
          <span>
            {task.taskId} · {completedSteps}/{task.steps.length} verified
          </span>
          <span className="inline-flex items-center gap-1">
            <Clock className="w-3 h-3" />
            {elapsedLabel}
          </span>
        </div>
        <div className="h-1.5 w-full rounded-full bg-white/[0.08] overflow-hidden">
          <div
            className="h-full rounded-full bg-sky-400 transition-all duration-300"
            style={{ width: `${progressPct}%` }}
          />
        </div>
      </div>

      {viewMode === "active" ? (
        <>
          {/* B & E. Execution Plan + Expandable Task Details */}
          <div className="space-y-1.5 mb-3 max-h-60 overflow-y-auto pr-0.5">
            {task.steps.map((step) => {
              const isExpanded = !!expandedStepIds[step.stepId];
              const stepRecord = task.stepResults.find((r) => r.stepId === step.stepId);
              const detail = step.errorMessage || step.resultOutput || step.previewSummary;
              const argsEntries = Object.entries(step.args || {});

              return (
                <div
                  key={step.stepId}
                  className="rounded-lg bg-white/[0.035] border border-white/[0.07] px-2.5 py-2"
                >
                  <button
                    type="button"
                    onClick={() => toggleStepDetails(step.stepId)}
                    className="w-full flex items-center justify-between gap-2 text-left cursor-pointer"
                  >
                    <div className="flex items-center gap-1.5 min-w-0">
                      {isExpanded ? (
                        <ChevronDown className="w-3 h-3 text-slate-400 shrink-0" />
                      ) : (
                        <ChevronRight className="w-3 h-3 text-slate-500 shrink-0" />
                      )}
                      {renderStepIcon(step.state)}
                      <span className="text-[11.5px] font-medium text-slate-100 truncate">
                        {step.index}. {step.title}
                      </span>
                    </div>
                    <div className="flex items-center gap-1.5 shrink-0">
                      {step.verificationStatus && (
                        <span
                          className={`text-[9.5px] px-1.5 py-0.5 rounded border ${verificationBadgeClass(
                            step.verificationStatus
                          )}`}
                        >
                          {step.verificationStatus}
                        </span>
                      )}
                      <span className="text-[10px] text-slate-400">
                        L{step.permission} · {step.state}
                      </span>
                    </div>
                  </button>

                  {detail && !isExpanded && (
                    <div className="text-[10.5px] text-slate-400 mt-1 pl-6 leading-snug line-clamp-2">
                      {detail}
                    </div>
                  )}

                  {isExpanded && (
                    <div className="mt-2 pl-6 pt-2 border-t border-white/[0.06] space-y-1.5 text-[10.5px] text-slate-300">
                      <div className="flex flex-wrap gap-x-3 gap-y-1 text-slate-400">
                        <span>
                          Tool: <strong className="text-slate-200 font-mono">{step.toolName}</strong>
                        </span>
                        <span>
                          Target: <strong className="text-slate-200">{step.target || "—"}</strong>
                        </span>
                        {step.dependencies.length > 0 && (
                          <span>
                            Depends on:{" "}
                            <strong className="text-slate-200">{step.dependencies.join(", ")}</strong>
                          </span>
                        )}
                      </div>

                      {argsEntries.length > 0 && (
                        <div className="text-[10px] text-slate-400 font-mono bg-black/25 rounded px-2 py-1 break-all">
                          {argsEntries.map(([k, v]) => `${k}="${v}"`).join("  ")}
                        </div>
                      )}

                      <div>
                        <span className="text-slate-400">Outcome: </span>
                        <span>{step.errorMessage || step.resultOutput || step.expectedOutcome}</span>
                      </div>

                      {step.verificationNote && (
                        <div className="text-slate-400">
                          Verification ({step.verificationStatus ?? "Unknown"}):{" "}
                          <span className="text-slate-200">{step.verificationNote}</span>
                        </div>
                      )}

                      {(step.recoveryAttempts?.length ?? 0) > 0 && (
                        <div className="rounded bg-amber-500/[0.06] border border-amber-500/20 p-1.5 space-y-0.5">
                          <div className="text-[10px] font-medium text-amber-300">
                            Recovery Attempts ({step.recoveryAttempts!.length})
                          </div>
                          {step.recoveryAttempts!.map((ra) => (
                            <div key={`${step.stepId}_ra_${ra.attempt}`} className="text-[10px] text-slate-300">
                              #{ra.attempt}: {ra.strategy} ({ra.succeeded ? "recovered" : "retrying"})
                            </div>
                          ))}
                        </div>
                      )}

                      {stepRecord && (
                        <div className="text-[9.5px] text-slate-500">
                          Duration: {stepRecord.durationMs}ms · Attempts: {step.attempts}
                        </div>
                      )}
                    </div>
                  )}
                </div>
              );
            })}
          </div>

          {/* C. Action Approval Panel (Exact Tool, Target, Args, Reason & Expiration) */}
          {task.pendingApproval && task.status === "Awaiting Approval" && (
            <div className="rounded-xl bg-amber-500/[0.08] border border-amber-400/35 p-3 mb-3">
              <div className="flex items-center justify-between gap-2 mb-1">
                <span className="text-[11px] font-semibold text-amber-300">
                  Approval required (Level 3 action)
                </span>
                <span className="text-[10px] text-amber-200/80">
                  Expires in {approvalExpiresSec}s
                </span>
              </div>
              <div className="text-[11px] text-slate-100 leading-relaxed mb-2">
                {task.pendingApproval.previewSummary}
              </div>
              <div className="rounded-lg bg-black/25 border border-white/[0.08] p-2 text-[10px] text-slate-300 space-y-1 mb-2.5">
                <div>
                  <span className="text-slate-400">Operation: </span>
                  <span className="font-mono text-white">{task.pendingApproval.toolName}</span>
                </div>
                <div className="break-all">
                  <span className="text-slate-400">Target: </span>
                  <span className="text-slate-100">{task.pendingApproval.target}</span>
                </div>
                {Object.keys(task.pendingApproval.args || {}).length > 0 && (
                  <div className="break-all">
                    <span className="text-slate-400">Arguments: </span>
                    <span className="font-mono text-slate-200">
                      {Object.entries(task.pendingApproval.args)
                        .map(([k, v]) => `${k}=${v}`)
                        .join(", ")}
                    </span>
                  </div>
                )}
                {task.pendingApproval.reason && (
                  <div>
                    <span className="text-slate-400">Reason: </span>
                    <span>{task.pendingApproval.reason}</span>
                  </div>
                )}
              </div>
              <div className="flex items-center justify-end gap-2">
                <button
                  type="button"
                  onClick={() => onDecline(task.pendingApproval!.payloadHash)}
                  className="px-3 py-1 rounded-lg text-[11px] font-medium bg-white/8 hover:bg-white/14 border border-white/10 text-slate-200 transition-colors cursor-pointer"
                >
                  Decline
                </button>
                <button
                  type="button"
                  onClick={() => onApprove(task.pendingApproval!.payloadHash)}
                  className="px-3 py-1 rounded-lg text-[11px] font-medium bg-emerald-600 hover:bg-emerald-500 text-white transition-colors cursor-pointer"
                >
                  Approve
                </button>
              </div>
            </div>
          )}
        </>
      ) : (
        /* D. Execution History */
        <div className="space-y-1.5 mb-3 max-h-60 overflow-y-auto pr-0.5">
          {history.length === 0 ? (
            <div className="text-[11px] text-slate-400 py-4 text-center">
              No completed or interrupted tasks recorded yet.
            </div>
          ) : (
            history.slice(0, 10).map((rec) => {
              const verifiedCount = rec.steps.filter(
                (s) => s.verificationStatus === "Verified"
              ).length;
              const recTerminal = isTerminalTaskStatus(rec.status);
              const startedLabel = new Date(rec.startedAtIso).toLocaleTimeString([], {
                hour: "2-digit",
                minute: "2-digit",
              });

              return (
                <div
                  key={rec.taskId}
                  className="rounded-lg bg-white/[0.035] border border-white/[0.07] px-2.5 py-2"
                >
                  <div className="flex items-start justify-between gap-2">
                    <button
                      type="button"
                      onClick={() => {
                        onSelectHistoryTask?.(rec);
                        setViewMode("active");
                      }}
                      className="min-w-0 text-left cursor-pointer"
                    >
                      <div className="text-[11.5px] font-medium text-slate-100 truncate">
                        {rec.goal}
                      </div>
                      <div className="text-[10px] text-slate-400 mt-0.5">
                        {startedLabel} · {verifiedCount}/{rec.steps.length} verified ·{" "}
                        {rec.finalReport || rec.status}
                      </div>
                    </button>
                    <div className="flex items-center gap-1 shrink-0">
                      <span
                        className={`text-[9.5px] px-1.5 py-0.5 rounded border ${statusBadgeClass(
                          rec.status
                        )}`}
                      >
                        {rec.status}
                      </span>
                      {recTerminal && rec.resumable && onResumeTask && (
                        <button
                          type="button"
                          onClick={() => {
                            setViewMode("active");
                            onResumeTask(rec.taskId);
                          }}
                          className="p-1 rounded bg-white/8 hover:bg-white/15 border border-white/10 text-slate-200 cursor-pointer"
                          title="Resume interrupted task"
                        >
                          <Play className="w-3 h-3" />
                        </button>
                      )}
                      {recTerminal && onDiscardTask && (
                        <button
                          type="button"
                          onClick={() => onDiscardTask(rec.taskId)}
                          className="p-1 rounded bg-white/6 hover:bg-rose-500/20 border border-white/10 text-slate-400 hover:text-rose-300 cursor-pointer"
                          title="Discard task from history"
                        >
                          <Trash2 className="w-3 h-3" />
                        </button>
                      )}
                    </div>
                  </div>
                </div>
              );
            })
          )}
        </div>
      )}

      {/* Footer Status & Controls */}
      <div className="flex items-center justify-between gap-3 pt-2 border-t border-white/[0.06]">
        <div className="text-[11px] text-slate-300 leading-snug">
          {task.finalReport || "Executing planned steps..."}
        </div>
        <div className="flex items-center gap-1.5 shrink-0">
          {isTerminal && task.resumable && onResumeTask && (
            <button
              type="button"
              onClick={() => onResumeTask(task.taskId)}
              className="px-2.5 py-1 rounded-lg text-[11px] font-medium bg-sky-600/80 hover:bg-sky-500 text-white transition-colors cursor-pointer"
            >
              Resume
            </button>
          )}
          <button
            type="button"
            onClick={onCancelOrDismiss}
            className="px-2.5 py-1 rounded-lg text-[11px] font-medium bg-white/8 hover:bg-white/14 border border-white/10 text-slate-200 transition-colors cursor-pointer"
          >
            {isTerminal ? "Dismiss" : "Cancel"}
          </button>
        </div>
      </div>
    </div>
  );
};
