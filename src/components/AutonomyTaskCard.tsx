import React, { useEffect, useState } from "react";
import {
  Check,
  ChevronDown,
  ChevronRight,
  Circle,
  Clock,
  Eye,
  History,
  Loader2,
  Pause,
  Play,
  RotateCcw,
  ShieldAlert,
  ShieldCheck,
  Trash2,
  X,
} from "lucide-react";
import {
  isTerminalTaskStatus,
  type AutonomyPlanStep,
  type AutonomyStepState,
  type AutonomyTaskRecord,
  type PermissionLevel,
  type VerificationEvidenceSource,
  type VerificationStatus,
} from "../utils/novaAutonomyEngine";

interface AutonomyTaskCardProps {
  task: AutonomyTaskRecord;
  history: AutonomyTaskRecord[];
  onApprove: (payloadHash: string) => void;
  onDecline: (payloadHash: string) => void;
  onPauseTask?: () => void;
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
    case "Paused":
      return <Pause className="w-3.5 h-3.5 text-sky-300 shrink-0" />;
    case "Awaiting Approval":
      return <ShieldAlert className="w-3.5 h-3.5 text-amber-400 shrink-0" />;
    case "Failed":
      return <X className="w-3.5 h-3.5 text-rose-400 shrink-0" />;
    default:
      return <Circle className="w-3 h-3 text-slate-500 shrink-0" />;
  }
}

function formatPermissionLevel(level: PermissionLevel): string {
  switch (level) {
    case 1:
      return "L1 Read-Only";
    case 2:
      return "L2 Reversible";
    case 3:
      return "L3 Consequential";
  }
}

function formatApprovalStatus(step: AutonomyPlanStep, task: AutonomyTaskRecord): string {
  if (step.permission < 3) return "Auto-authorized (L1/L2)";
  if (task.pendingApproval?.stepId === step.stepId && task.status === "Awaiting Approval") {
    return "Awaiting explicit user approval";
  }
  if (step.approvedHash && step.approvalPlanRevision === task.planRevision) {
    return `Approved (rev ${step.approvalPlanRevision})`;
  }
  if (step.state === "Paused" || task.status === "Paused") {
    return "Cleared on pause — re-approval required on resume";
  }
  if (step.state === "Failed" && /declin|denied|approv/i.test(step.errorMessage || "")) {
    return "Declined or expired";
  }
  return "Pending confirmation gate";
}

function formatVerificationSource(
  source?: VerificationEvidenceSource,
  modelClaimsExcluded = true
): string {
  const exclusionSuffix = modelClaimsExcluded ? " (AI claims excluded)" : "";
  switch (source) {
    case "runtime_verifier":
      return `Runtime verifier${exclusionSuffix}`;
    case "not_required":
      return `Policy check — not required${exclusionSuffix}`;
    default:
      return `Awaiting runtime verifier${exclusionSuffix}`;
  }
}

function verificationTextTone(status?: VerificationStatus): string {
  switch (status) {
    case "Verified":
      return "text-emerald-300";
    case "Failed":
      return "text-rose-300";
    case "Unknown":
      return "text-amber-300";
    default:
      return "text-slate-400";
  }
}

function statusBadgeTone(status: AutonomyTaskRecord["status"]): string {
  if (status === "Completed") return "border-emerald-500/30 bg-emerald-500/10 text-emerald-300";
  if (status === "PartiallyCompleted" || status === "Paused") {
    return "border-sky-500/30 bg-sky-500/10 text-sky-200";
  }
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
  onPauseTask,
  onCancelOrDismiss,
  onResumeTask,
  onDiscardTask,
  onSelectHistoryTask,
}) => {
  const [viewMode, setViewMode] = useState<"active" | "history">("active");
  const [inspectAll, setInspectAll] = useState(false);
  const [expandedStepIds, setExpandedStepIds] = useState<Record<string, boolean>>({});
  const [nowMs, setNowMs] = useState(() => Date.now());

  const isTerminal = isTerminalTaskStatus(task.status);
  const isPaused = task.status === "Paused";

  useEffect(() => {
    if ((isTerminal || isPaused) && !task.pendingApproval) return;
    const timer = window.setInterval(() => setNowMs(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [isTerminal, isPaused, task.pendingApproval]);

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

  const activeStep =
    task.steps.find(
      (s) =>
        s.state === "Running" ||
        s.state === "Verifying" ||
        s.state === "Recovering" ||
        s.state === "Awaiting Approval" ||
        s.state === "Paused"
    ) ??
    task.steps[Math.max(0, Math.min(task.steps.length - 1, task.currentStepIndex - 1))] ??
    null;

  const maxPermission: PermissionLevel = task.requiredPermissions?.length
    ? (Math.max(...task.requiredPermissions) as PermissionLevel)
    : 1;

  const taskApprovalSummary =
    task.status === "Awaiting Approval" && task.pendingApproval
      ? `Awaiting confirmation (${task.pendingApproval.toolName})`
      : isPaused
      ? "Paused — L3 approvals cleared"
      : maxPermission === 3
      ? "Explicit L3 approval gate enforced"
      : "Auto-authorized (L1/L2 only)";

  const totalRecoveryAttempts = task.steps.reduce(
    (sum, s) => sum + (s.recoveryAttempts?.length ?? 0),
    0
  );

  const verifiedCount = task.steps.filter((s) => s.verificationStatus === "Verified").length;

  const toggleStepDetails = (stepId: string) => {
    setInspectAll(false);
    setExpandedStepIds((prev) => ({ ...prev, [stepId]: !prev[stepId] }));
  };

  const handleToggleInspectAll = () => {
    const next = !inspectAll;
    setInspectAll(next);
    const updated: Record<string, boolean> = {};
    for (const s of task.steps) {
      updated[s.stepId] = next;
    }
    setExpandedStepIds(updated);
  };

  return (
    <div
      className="pointer-events-auto mt-2.5 w-[min(94vw,560px)] rounded-2xl bg-[#0D1017]/96 backdrop-blur-2xl border border-white/[0.12] p-4 shadow-[0_22px_56px_-14px_rgba(0,0,0,0.85)] text-slate-100 nova-panel-enter"
      aria-label="NOVA Verified Autonomy Timeline"
    >
      {/* Header & Mode Switcher */}
      <div className="flex items-start justify-between gap-3 mb-2.5 pb-2.5 border-b border-white/[0.07]">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-1.5 text-[10.5px] text-slate-400">
            <span className="font-semibold text-sky-300">NOVA Verified Autonomy</span>
            <span aria-hidden="true">·</span>
            <span className="font-mono tabular-nums">Rev {task.planRevision}</span>
            <span aria-hidden="true">·</span>
            <span>{formatPermissionLevel(maxPermission)}</span>
          </div>
          <div className="text-xs font-semibold text-white mt-0.5 leading-snug">
            {task.userRequest || task.goal}
          </div>
          <div className="text-[11px] text-slate-300/90 leading-snug mt-0.5">
            <span className="text-slate-400">Interpreted objective: </span>
            {task.interpretedIntent?.objective || "Structured autonomous execution plan"}
          </div>
        </div>

        <div className="flex items-center gap-1.5 shrink-0">
          {viewMode === "active" && (
            <button
              type="button"
              onClick={handleToggleInspectAll}
              className={`inline-flex items-center gap-1 px-2.5 py-1 rounded-lg text-[10.5px] font-medium border transition-colors whitespace-nowrap shrink-0 cursor-pointer ${
                inspectAll
                  ? "bg-sky-500/20 border-sky-400/35 text-sky-200"
                  : "bg-white/[0.05] hover:bg-white/[0.11] border-white/10 text-slate-200"
              }`}
              title="Inspect full execution, verification & recovery evidence across all steps"
            >
              <Eye className="w-3 h-3" />
              {inspectAll ? "Collapse" : "Inspect"}
            </button>
          )}
          <button
            type="button"
            onClick={() => setViewMode((m) => (m === "active" ? "history" : "active"))}
            className="inline-flex items-center gap-1 px-2.5 py-1 rounded-lg text-[10.5px] font-medium bg-white/[0.05] hover:bg-white/[0.11] border border-white/10 text-slate-200 transition-colors whitespace-nowrap shrink-0 cursor-pointer"
            title="Switch between Active Plan and Execution History"
          >
            <History className="w-3 h-3" />
            {viewMode === "active" ? `History (${history.length})` : "Timeline"}
          </button>
          <span
            className={`text-[10.5px] font-medium px-2 py-0.5 rounded-md border whitespace-nowrap shrink-0 ${statusBadgeTone(
              task.status
            )}`}
          >
            {task.status}
          </span>
        </div>
      </div>

      {/* Summary Metadata Line (Unboxed, Tabular Numerals) */}
      <div className="mb-2.5">
        <div className="flex flex-wrap items-center justify-between gap-2 text-[10.5px] text-slate-400 mb-1.5 tabular-nums">
          <div className="flex flex-wrap items-center gap-1.5 min-w-0">
            <span>
              Step {activeStep ? activeStep.index : Math.min(task.currentStepIndex, task.steps.length)}/
              {task.steps.length}
            </span>
            <span aria-hidden="true">·</span>
            <span>{taskApprovalSummary}</span>
            <span aria-hidden="true">·</span>
            <span>
              {verifiedCount}/{task.steps.length} verified
            </span>
            {totalRecoveryAttempts > 0 && (
              <>
                <span aria-hidden="true">·</span>
                <span className="text-amber-300">{totalRecoveryAttempts} recoveries</span>
              </>
            )}
          </div>
          <span className="inline-flex items-center gap-1 shrink-0">
            <Clock className="w-3 h-3" />
            {elapsedLabel}
          </span>
        </div>
        <div className="h-1.5 w-full rounded-full bg-white/[0.08] overflow-hidden">
          <div
            className={`h-full rounded-full transition-all duration-300 ${
              isPaused ? "bg-amber-400" : task.status === "Failed" ? "bg-rose-400" : "bg-sky-400"
            }`}
            style={{ width: `${progressPct}%` }}
          />
        </div>
      </div>

      {viewMode === "active" ? (
        <>
          {/* Execution Plan & Inspectable Step Evidence */}
          <div className="space-y-1.5 mb-3 max-h-72 overflow-y-auto pr-0.5">
            {task.steps.map((step) => {
              const isExpanded = inspectAll || !!expandedStepIds[step.stepId];
              const stepRecord = task.stepResults.find((r) => r.stepId === step.stepId);
              const isCurrent =
                activeStep?.stepId === step.stepId ||
                step.state === "Running" ||
                step.state === "Verifying" ||
                step.state === "Recovering" ||
                step.state === "Awaiting Approval";
              const actualResultText =
                stepRecord?.actualOutput || step.resultOutput || step.errorMessage;
              const verifyStatus = stepRecord?.verificationStatus ?? step.verificationStatus;
              const verifySource = stepRecord?.verificationSource ?? step.verificationSource;
              const verifiedAtIso = stepRecord?.verifiedAtIso ?? step.verifiedAtIso;
              const modelClaimsExcluded =
                stepRecord?.modelClaimsExcluded ?? step.modelClaimsExcluded ?? true;
              const recoveryList = step.recoveryAttempts ?? stepRecord?.recoveryAttempts ?? [];
              const argsEntries = Object.entries(step.args || {});

              const isVerifiedComplete =
                step.state === "Completed" && verifyStatus === "Verified";
              const isPlannedPending = step.state === "Pending";

              return (
                <div
                  key={step.stepId}
                  className={`rounded-xl border px-3 py-2 transition-colors ${
                    step.state === "Awaiting Approval"
                      ? "bg-amber-500/[0.07] border-amber-400/35"
                      : isCurrent
                      ? "bg-sky-500/[0.08] border-sky-400/35"
                      : isVerifiedComplete
                      ? "bg-emerald-500/[0.04] border-emerald-400/20"
                      : "bg-[#131823]/75 border-white/[0.07]"
                  }`}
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
                    <div className="flex items-center gap-1.5 shrink-0 text-[10px] font-mono tabular-nums">
                      <span className="text-slate-400">L{step.permission}</span>
                      <span aria-hidden="true" className="text-slate-600">
                        ·
                      </span>
                      <span className={verificationTextTone(verifyStatus)}>
                        {isVerifiedComplete
                          ? "Verified"
                          : isPlannedPending
                          ? "Planned"
                          : verifyStatus ?? step.state}
                      </span>
                    </div>
                  </button>

                  {!isExpanded && (
                    <div className="text-[10.5px] text-slate-400 mt-1 pl-6 leading-snug line-clamp-2">
                      {actualResultText || step.previewSummary}
                    </div>
                  )}

                  {isExpanded && (
                    <div className="mt-2 pl-6 pt-2 border-t border-white/[0.06] space-y-1.5 text-[10.5px] text-slate-300">
                      <div className="grid grid-cols-1 sm:grid-cols-2 gap-x-3 gap-y-1 text-slate-400">
                        <div>
                          Current state: <span className="text-slate-200">{step.state}</span>
                        </div>
                        <div>
                          Permission:{" "}
                          <span className="text-slate-200">
                            {formatPermissionLevel(step.permission)}
                          </span>
                        </div>
                        <div className="sm:col-span-2">
                          Approval status:{" "}
                          <span className="text-slate-200">
                            {formatApprovalStatus(step, task)}
                          </span>
                        </div>
                        <div>
                          Tool: <span className="text-slate-200 font-mono">{step.toolName}</span>
                        </div>
                        <div>
                          Target: <span className="text-slate-200 break-all">{step.target || "—"}</span>
                        </div>
                      </div>

                      {argsEntries.length > 0 && (
                        <div className="text-[10px] text-slate-400 font-mono bg-black/25 rounded px-2 py-1 break-all">
                          {argsEntries.map(([k, v]) => `${k}="${v}"`).join("  ")}
                        </div>
                      )}

                      <div>
                        <span className="text-slate-400">Actual tool result: </span>
                        <span className={step.errorMessage ? "text-rose-200" : "text-slate-100"}>
                          {actualResultText || "Not executed yet"}
                        </span>
                      </div>

                      <div className="flex items-start gap-1.5 text-slate-400">
                        <ShieldCheck className="w-3.5 h-3.5 text-sky-300 shrink-0 mt-0.5" />
                        <div>
                          <div>
                            Verification evidence:{" "}
                            <span className={verificationTextTone(verifyStatus)}>
                              {verifyStatus ?? "Pending"}
                            </span>
                            <span aria-hidden="true"> · </span>
                            <span className="text-slate-200">
                              {formatVerificationSource(verifySource, modelClaimsExcluded)}
                            </span>
                            {verifiedAtIso && (
                              <>
                                <span aria-hidden="true"> · </span>
                                <span className="tabular-nums">
                                  {new Date(verifiedAtIso).toLocaleTimeString([], {
                                    hour: "2-digit",
                                    minute: "2-digit",
                                    second: "2-digit",
                                  })}
                                </span>
                              </>
                            )}
                          </div>
                          {step.verificationNote && (
                            <div className="text-slate-300 mt-0.5">{step.verificationNote}</div>
                          )}
                        </div>
                      </div>

                      <div className="text-slate-400 tabular-nums">
                        Retry / recovery: Attempts {step.attempts}
                        {recoveryList.length > 0
                          ? ` · ${recoveryList.length} recovery attempt(s)`
                          : " · No recovery needed"}
                        {stepRecord ? ` · Duration ${stepRecord.durationMs}ms` : ""}
                      </div>

                      {recoveryList.length > 0 && (
                        <div className="rounded bg-amber-500/[0.06] border border-amber-500/20 p-1.5 space-y-0.5">
                          {recoveryList.map((ra) => (
                            <div
                              key={`${step.stepId}_ra_${ra.attempt}`}
                              className="text-[10px] text-slate-300"
                            >
                              #{ra.attempt}: {ra.strategy} ({ra.succeeded ? "recovered" : "retrying"})
                            </div>
                          ))}
                        </div>
                      )}
                    </div>
                  )}
                </div>
              );
            })}
          </div>

          {/* Action Approval Panel (Explicit Confirmation Gate for Level 3 Actions) */}
          {task.pendingApproval && task.status === "Awaiting Approval" && (
            <div className="rounded-xl bg-amber-500/[0.08] border border-amber-400/35 p-3 mb-3">
              <div className="flex items-center justify-between gap-2 mb-1">
                <span className="text-[11px] font-semibold text-amber-300">
                  Confirmation required (Level 3 consequential action)
                </span>
                <span className="text-[10px] text-amber-200/80 tabular-nums">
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
                  className="px-3 py-1 rounded-lg text-[11px] font-medium bg-white/8 hover:bg-white/14 border border-white/10 text-slate-200 transition-colors whitespace-nowrap shrink-0 cursor-pointer"
                >
                  Decline
                </button>
                <button
                  type="button"
                  onClick={() => onApprove(task.pendingApproval!.payloadHash)}
                  className="px-3 py-1 rounded-lg text-[11px] font-medium bg-emerald-600 hover:bg-emerald-500 text-white transition-colors whitespace-nowrap shrink-0 cursor-pointer"
                >
                  Approve
                </button>
              </div>
            </div>
          )}
        </>
      ) : (
        /* Execution History */
        <div className="space-y-1.5 mb-3 max-h-60 overflow-y-auto pr-0.5">
          {history.length === 0 ? (
            <div className="text-[11px] text-slate-400 py-4 text-center">
              No completed, paused, or interrupted tasks recorded yet.
            </div>
          ) : (
            history.slice(0, 10).map((rec) => {
              const recVerifiedCount = rec.steps.filter(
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
                        {rec.userRequest || rec.goal}
                      </div>
                      <div className="text-[10px] text-slate-400 mt-0.5 tabular-nums">
                        {startedLabel} · {recVerifiedCount}/{rec.steps.length} verified ·{" "}
                        {rec.finalReport || rec.status}
                      </div>
                    </button>
                    <div className="flex items-center gap-1 shrink-0">
                      <span
                        className={`text-[9.5px] px-1.5 py-0.5 rounded border whitespace-nowrap ${statusBadgeTone(
                          rec.status
                        )}`}
                      >
                        {rec.status}
                      </span>
                      {(recTerminal || rec.status === "Paused") && rec.resumable && onResumeTask && (
                        <button
                          type="button"
                          onClick={() => {
                            setViewMode("active");
                            onResumeTask(rec.taskId);
                          }}
                          className="p-1 rounded bg-white/8 hover:bg-white/15 border border-white/10 text-slate-200 cursor-pointer"
                          title="Resume task"
                        >
                          <Play className="w-3 h-3" />
                        </button>
                      )}
                      {recTerminal && rec.status !== "Paused" && onDiscardTask && (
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

      {/* Final Outcome Footer & Lifecycle Controls (Pause, Resume, Cancel/Dismiss) */}
      <div className="flex items-center justify-between gap-3 pt-2 border-t border-white/[0.06]">
        <div className="text-[11px] text-slate-300 leading-snug min-w-0">
          <span className="text-slate-400">Final outcome: </span>
          {task.finalReport ||
            task.errorMessage ||
            (isPaused ? "Task paused cleanly. Press Resume to continue." : "Executing planned steps...")}
        </div>
        <div className="flex items-center gap-1.5 shrink-0">
          {!isTerminal && !isPaused && onPauseTask && (
            <button
              type="button"
              onClick={onPauseTask}
              className="inline-flex items-center gap-1 px-2.5 py-1 rounded-lg text-[11px] font-medium bg-white/8 hover:bg-white/14 border border-white/10 text-slate-200 transition-colors whitespace-nowrap shrink-0 cursor-pointer"
            >
              <Pause className="w-3 h-3" />
              Pause
            </button>
          )}
          {(isPaused || isTerminal) && task.resumable && onResumeTask && (
            <button
              type="button"
              onClick={() => onResumeTask(task.taskId)}
              className="inline-flex items-center gap-1 px-2.5 py-1 rounded-lg text-[11px] font-medium bg-sky-600/80 hover:bg-sky-500 text-white transition-colors whitespace-nowrap shrink-0 cursor-pointer"
            >
              <Play className="w-3 h-3" />
              Resume
            </button>
          )}
          <button
            type="button"
            onClick={onCancelOrDismiss}
            className="px-2.5 py-1 rounded-lg text-[11px] font-medium bg-white/8 hover:bg-white/14 border border-white/10 text-slate-200 transition-colors whitespace-nowrap shrink-0 cursor-pointer"
          >
            {isTerminal && !isPaused ? "Dismiss" : "Cancel"}
          </button>
        </div>
      </div>
    </div>
  );
};

