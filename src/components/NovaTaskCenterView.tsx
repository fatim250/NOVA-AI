import React, { useState } from "react";
import {
  CalendarClock,
  CheckCircle2,
  Pause,
  Play,
  ShieldCheck,
  Square,
} from "lucide-react";
import { AutonomyTaskCard } from "./AutonomyTaskCard";
import { NovaEmptyState, NovaSectionHeader, NovaSurface } from "./nova-ui/NovaPrimitives";
import { isTerminalTaskStatus, type AutonomyTaskRecord } from "../utils/novaAutonomyEngine";
import type { ScheduledTaskItem } from "../utils/novaPhase3Engine";

interface NovaTaskCenterViewProps {
  activeTask: AutonomyTaskRecord | null;
  history: AutonomyTaskRecord[];
  scheduledTasks: ScheduledTaskItem[];
  onApprove: (payloadHash: string) => void;
  onDecline: (payloadHash: string) => void;
  onPauseTask: () => void;
  onResumeTask: (taskId: string) => void;
  onCancelOrDismiss: () => void;
  onDiscardTask: (taskId: string) => void;
  onSelectHistoryTask: (task: AutonomyTaskRecord) => void;
  onRunGoal: (goal: string) => void;
  onToggleSchedule: (id: string, enabled: boolean) => void;
  onRunScheduledNow: (item: ScheduledTaskItem) => void;
  onOpenScheduleManager: () => void;
}

export const NovaTaskCenterView: React.FC<NovaTaskCenterViewProps> = ({
  activeTask,
  history,
  scheduledTasks,
  onApprove,
  onDecline,
  onPauseTask,
  onResumeTask,
  onCancelOrDismiss,
  onDiscardTask,
  onSelectHistoryTask,
  onRunGoal,
  onToggleSchedule,
  onRunScheduledNow,
  onOpenScheduleManager,
}) => {
  const [statusFilter, setStatusFilter] = useState<
    "all" | "active" | "pending_approval" | "completed" | "failed" | "cancelled"
  >("all");
  const inspectedTask = activeTask ?? history[0] ?? null;
  const activeCount = history.filter(
    (t) => !isTerminalTaskStatus(t.status) || t.status === "Paused"
  ).length;
  const pendingApprovalCount = history.filter(
    (t) => t.status === "Awaiting Approval"
  ).length;
  const completedCount = history.filter((t) => t.status === "Completed").length;
  const failedCount = history.filter((t) => t.status === "Failed").length;
  const cancelledCount = history.filter((t) => t.status === "Cancelled").length;
  const filteredHistory = history.filter((t) => {
    switch (statusFilter) {
      case "active":
        return !isTerminalTaskStatus(t.status) || t.status === "Paused";
      case "pending_approval":
        return t.status === "Awaiting Approval";
      case "completed":
        return t.status === "Completed";
      case "failed":
        return t.status === "Failed";
      case "cancelled":
        return t.status === "Cancelled";
      default:
        return true;
    }
  });
  const verifiedSteps = inspectedTask
    ? inspectedTask.steps.filter((s) => s.verificationStatus === "Verified").length
    : 0;

  return (
    <div className="space-y-4 nova-panel-enter">
      {/* Top Task Summary Strip */}
      <NovaSurface className="p-4 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
        <div>
          <div className="text-xs font-semibold text-white flex items-center gap-2">
            <ShieldCheck className="w-4 h-4 text-sky-400" />
            <span>NOVA Verified Task Center</span>
          </div>
          <p className="text-[11px] text-slate-400 mt-0.5 tabular-nums">
            {activeCount} active/paused · {history.length} total runs · {scheduledTasks.length}{" "}
            scheduled workflows · Runtime verification only (AI claims excluded)
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2 shrink-0">
          {inspectedTask &&
            !isTerminalTaskStatus(inspectedTask.status) && (
              <button
                type="button"
                onClick={onPauseTask}
                className="px-3 py-1.5 rounded-lg bg-white/[0.06] hover:bg-white/[0.12] border border-white/10 text-[11px] font-medium text-slate-200 inline-flex items-center gap-1.5 cursor-pointer"
              >
                <Pause className="w-3.5 h-3.5 text-sky-300" />
                Pause Active
              </button>
            )}
          {inspectedTask && inspectedTask.status === "Paused" && inspectedTask.resumable && (
            <button
              type="button"
              onClick={() => onResumeTask(inspectedTask.taskId)}
              className="px-3 py-1.5 rounded-lg bg-sky-500/20 hover:bg-sky-500/30 border border-sky-400/35 text-[11px] font-medium text-sky-100 inline-flex items-center gap-1.5 cursor-pointer"
            >
              <Play className="w-3.5 h-3.5" />
              Resume Task
            </button>
          )}
          {inspectedTask && !isTerminalTaskStatus(inspectedTask.status) && (
            <button
              type="button"
              onClick={onCancelOrDismiss}
              className="px-3 py-1.5 rounded-lg bg-rose-500/20 hover:bg-rose-500/30 border border-rose-400/35 text-[11px] font-medium text-rose-100 inline-flex items-center gap-1.5 cursor-pointer"
            >
              <Square className="w-3 h-3" />
              Cancel
            </button>
          )}
          <button
            type="button"
            onClick={() => onRunGoal("Prepare my development environment")}
            className="px-3.5 py-1.5 rounded-lg bg-sky-500/22 hover:bg-sky-500/32 border border-sky-400/40 text-[11px] font-medium text-white inline-flex items-center gap-1.5 cursor-pointer"
          >
            <Play className="w-3.5 h-3.5" />
            New Dev Workflow
          </button>
        </div>
      </NovaSurface>

      <div className="grid grid-cols-1 lg:grid-cols-12 gap-4 items-start">
        {/* Left: Live Verified Autonomy Timeline */}
        <div className="lg:col-span-8 space-y-3">
          {inspectedTask ? (
            <div className="space-y-2">
              <div className="text-[11px] text-slate-400 font-mono tabular-nums px-1">
                Verified steps: {verifiedSteps}/{inspectedTask.steps.length} · Revision{" "}
                {inspectedTask.planRevision}
              </div>
              <div className="flex justify-center">
                <AutonomyTaskCard
                  task={inspectedTask}
                  history={history}
                  onApprove={onApprove}
                  onDecline={onDecline}
                  onPauseTask={onPauseTask}
                  onResumeTask={onResumeTask}
                  onCancelOrDismiss={onCancelOrDismiss}
                  onDiscardTask={onDiscardTask}
                  onSelectHistoryTask={onSelectHistoryTask}
                />
              </div>
            </div>
          ) : (
            <NovaEmptyState
              icon={<CheckCircle2 className="w-4 h-4 text-sky-400" />}
              title="No active or recorded task yet"
              description="Run an autonomous plan to inspect its interpreted goal, L1–L3 permission gates, pause/resume controls, and verified outputs."
              actionLabel="Run Dev Environment Plan"
              onAction={() => onRunGoal("Prepare my development environment")}
            />
          )}
        </div>

        {/* Right: History & Scheduled Runs */}
        <div className="lg:col-span-4 space-y-4">
          <NovaSurface className="p-4 space-y-3">
            <NovaSectionHeader
              eyebrow="Timeline History"
              title="Recent Task Runs"
            />
            <div className="flex flex-wrap gap-1 p-1 rounded-lg bg-[#080A0F] border border-white/[0.08]">
              {(
                [
                  { id: "all", label: `All (${history.length})` },
                  { id: "active", label: `Active (${activeCount})` },
                  { id: "pending_approval", label: `Approval (${pendingApprovalCount})` },
                  { id: "completed", label: `Done (${completedCount})` },
                  { id: "failed", label: `Failed (${failedCount})` },
                  { id: "cancelled", label: `Cancelled (${cancelledCount})` },
                ] as const
              ).map((tab) => (
                <button
                  key={tab.id}
                  type="button"
                  onClick={() => setStatusFilter(tab.id)}
                  className={`px-2 py-1 rounded-md text-[10.5px] font-medium whitespace-nowrap tabular-nums transition-colors cursor-pointer ${
                    statusFilter === tab.id
                      ? "bg-[#171D2B] text-white"
                      : "text-slate-400 hover:text-slate-200"
                  }`}
                >
                  {tab.label}
                </button>
              ))}
            </div>
            {filteredHistory.length === 0 ? (
              <p className="text-[11px] text-slate-400">
                {history.length === 0
                  ? "Completed, paused, and cancelled tasks appear here for full inspection."
                  : "No tasks match the selected status filter."}
              </p>
            ) : (
              <div className="space-y-2 max-h-[260px] overflow-y-auto">
                {filteredHistory.slice(0, 12).map((rec) => {
                  const selected = inspectedTask?.taskId === rec.taskId;
                  return (
                    <button
                      key={rec.taskId}
                      type="button"
                      onClick={() => onSelectHistoryTask(rec)}
                      className={`w-full text-left rounded-xl border px-3 py-2.5 transition-colors cursor-pointer ${
                        selected
                          ? "bg-sky-500/14 border-sky-400/40"
                          : "bg-[#080A0F]/85 border-white/[0.08] hover:border-white/20"
                      }`}
                    >
                      <div className="flex items-center justify-between gap-2 text-xs">
                        <span className="font-medium text-white truncate">
                          {rec.userRequest || rec.goal}
                        </span>
                        <span className="font-mono tabular-nums text-[10px] text-sky-300 shrink-0">
                          {rec.status}
                        </span>
                      </div>
                      <div className="text-[10.5px] text-slate-400 mt-1 tabular-nums">
                        {rec.steps.filter((s) => s.verificationStatus === "Verified").length}/
                        {rec.steps.length} verified
                      </div>
                    </button>
                  );
                })}
              </div>
            )}
          </NovaSurface>

          <NovaSurface className="p-4 space-y-3">
            <NovaSectionHeader
              eyebrow="Automation"
              title="Scheduled Workflows"
              action={
                <button
                  type="button"
                  onClick={onOpenScheduleManager}
                  className="text-[11px] font-medium text-sky-300 hover:text-sky-200 cursor-pointer whitespace-nowrap"
                >
                  Manage
                </button>
              }
            />
            {scheduledTasks.length === 0 ? (
              <p className="text-[11px] text-slate-400">
                No scheduled workflows configured. Create one inside Autonomy &amp; Schedule.
              </p>
            ) : (
              <div className="space-y-2">
                {scheduledTasks.slice(0, 5).map((item) => (
                  <div
                    key={item.id}
                    className="rounded-xl bg-[#080A0F]/85 border border-white/[0.08] px-3 py-2.5 space-y-1.5"
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="text-xs font-medium text-slate-100 truncate flex items-center gap-1.5">
                        <CalendarClock className="w-3.5 h-3.5 text-violet-300 shrink-0" />
                        {item.title}
                      </span>
                      <span className="text-[10px] font-mono text-slate-400 shrink-0">
                        {item.recurrence}
                      </span>
                    </div>
                    <div className="flex items-center justify-between gap-2 text-[11px]">
                      <button
                        type="button"
                        onClick={() => onToggleSchedule(item.id, !item.enabled)}
                        className={`px-2 py-0.5 rounded border cursor-pointer ${
                          item.enabled
                            ? "bg-emerald-500/15 border-emerald-400/30 text-emerald-200"
                            : "bg-white/[0.04] border-white/10 text-slate-400"
                        }`}
                      >
                        {item.enabled ? "Enabled" : "Paused"}
                      </button>
                      <button
                        type="button"
                        onClick={() => onRunScheduledNow(item)}
                        className="px-2.5 py-0.5 rounded bg-sky-500/20 hover:bg-sky-500/30 border border-sky-400/35 text-sky-100 cursor-pointer"
                      >
                        Run Now
                      </button>
                    </div>
                  </div>
                ))}
              </div>
            )}
          </NovaSurface>
        </div>
      </div>
    </div>
  );
};
