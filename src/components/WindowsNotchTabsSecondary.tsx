import React, { useEffect, useState } from "react";
import {
  Bell,
  Check,
  CheckCircle2,
  Clock,
  Copy,
  ExternalLink,
  ListPlus,
  Loader2,
  Mic,
  Play,
  Plus,
  Search,
  Send,
  Terminal,
  Trash2,
} from "lucide-react";
import { buildQuickScheduleMs, parseNaturalLanguageTodo } from "../utils/todoParser";
import type {
  ChatConversation,
  DropletAlertItem,
  MediaTrackItem,
  TodoTaskItem,
  TrackedActivityJob,
} from "../types/windowsNotch";

// ============================================================================
// 5. CHATS TAB
// ============================================================================
interface ChatsTabProps {
  conversations: ChatConversation[];
  onSendReply: (conversationId: string, text: string) => void;
  onMarkRead: (conversationId: string) => void;
  onOpenMessengerApp: (platform: string) => void;
}

export const ChatsTabView: React.FC<ChatsTabProps> = ({
  conversations,
  onSendReply,
  onMarkRead,
  onOpenMessengerApp,
}) => {
  const [selectedId, setSelectedId] = useState(conversations[0]?.id ?? "");
  const [draft, setDraft] = useState("");
  const [copiedNotice, setCopiedNotice] = useState(false);

  const selected = conversations.find((c) => c.id === selectedId) ?? conversations[0];

  useEffect(() => {
    if (selected && selected.unreadCount > 0) {
      onMarkRead(selected.id);
    }
  }, [selected?.id]);

  if (!selected) {
    return (
      <div className="py-8 text-center text-xs text-slate-400">
        No messaging notifications captured yet.
      </div>
    );
  }

  return (
    <div className="grid grid-cols-1 md:grid-cols-12 gap-3 h-[210px]">
      {/* Thread list */}
      <div className="md:col-span-5 space-y-1.5 overflow-y-auto pr-1">
        {conversations.map((conv) => (
          <button
            key={conv.id}
            type="button"
            onClick={() => setSelectedId(conv.id)}
            className={`w-full text-left px-3 py-2 rounded-xl border transition-colors ${
              conv.id === selected.id
                ? "bg-sky-500/14 border-sky-400/35"
                : "bg-white/[0.03] border-white/8 hover:bg-white/[0.07]"
            }`}
          >
            <div className="flex items-center justify-between gap-2">
              <span className="text-xs font-semibold text-white truncate">
                {conv.contactName}
              </span>
              {conv.unreadCount > 0 && (
                <span className="text-[10px] font-mono tabular-nums text-sky-300 font-semibold">
                  {conv.unreadCount} new
                </span>
              )}
            </div>
            <div className="text-[10px] text-slate-400 truncate mt-0.5">
              {conv.platform} · {conv.messages[conv.messages.length - 1]?.text ?? ""}
            </div>
          </button>
        ))}
      </div>

      {/* Active conversation */}
      <div className="md:col-span-7 flex flex-col border-t md:border-t-0 md:border-l border-white/10 pt-2 md:pt-0 md:pl-3 min-h-0">
        <div className="flex items-center justify-between text-xs pb-2 border-b border-white/8">
          <div className="truncate">
            <span className="font-semibold text-white">{selected.contactName}</span>
            <span className="text-slate-400"> · {selected.platform}</span>
          </div>
          <button
            type="button"
            onClick={() => onOpenMessengerApp(selected.platform)}
            className="text-[11px] text-slate-300 hover:text-white flex items-center gap-1 whitespace-nowrap shrink-0"
          >
            <ExternalLink className="w-3 h-3" />
            Open
          </button>
        </div>

        <div className="flex-1 overflow-y-auto py-2 space-y-2 pr-1">
          {selected.messages.map((m) => (
            <div
              key={m.id}
              className={`flex flex-col ${m.outgoing ? "items-end" : "items-start"}`}
            >
              <div
                className={`max-w-[85%] rounded-xl px-2.5 py-1.5 text-xs leading-relaxed ${
                  m.outgoing
                    ? "bg-sky-500/25 text-sky-50 border border-sky-400/30"
                    : "bg-white/[0.06] text-slate-200 border border-white/8"
                }`}
              >
                {m.text}
              </div>
              <span className="text-[10px] text-slate-500 font-mono tabular-nums mt-0.5">
                {m.timestamp}
              </span>
            </div>
          ))}
        </div>

        <form
          onSubmit={(e) => {
            e.preventDefault();
            const clean = draft.trim();
            if (!clean) return;
            if (selected.supportsDirectReply) {
              onSendReply(selected.id, clean);
              setDraft("");
            } else {
              navigator.clipboard?.writeText(clean).catch(() => {});
              setCopiedNotice(true);
              window.setTimeout(() => setCopiedNotice(false), 2000);
              onOpenMessengerApp(selected.platform);
            }
          }}
          className="pt-2 flex items-center gap-2"
        >
          <input
            type="text"
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
            placeholder={
              selected.supportsDirectReply
                ? `Reply directly on ${selected.platform}...`
                : `Direct reply unavailable — copy & open ${selected.platform}...`
            }
            className="flex-1 bg-black/40 border border-white/12 rounded-xl px-3 py-1.5 text-xs text-white placeholder:text-slate-500 focus:outline-none focus:border-sky-400/60"
          />
          <button
            type="submit"
            className="px-3 py-1.5 rounded-xl bg-sky-500/22 border border-sky-400/35 text-xs font-medium text-sky-100 hover:bg-sky-500/32 transition-colors flex items-center gap-1 whitespace-nowrap shrink-0"
          >
            {selected.supportsDirectReply ? (
              <>
                <Send className="w-3 h-3" />
                Reply
              </>
            ) : (
              <>
                <Copy className="w-3 h-3" />
                {copiedNotice ? "Copied" : "Copy & Open"}
              </>
            )}
          </button>
        </form>
      </div>
    </div>
  );
};

// ============================================================================
// 6. SEARCH TAB (YouTube Live Suggestions + Up-Next Queue)
// ============================================================================
interface SearchTabProps {
  initialTracks: MediaTrackItem[];
  queue: MediaTrackItem[];
  onPlayTrack: (track: MediaTrackItem) => void;
  onAddToQueue: (track: MediaTrackItem) => void;
  onRemoveFromQueue: (id: string) => void;
}

export const SearchTabView: React.FC<SearchTabProps> = ({
  initialTracks,
  queue,
  onPlayTrack,
  onAddToQueue,
  onRemoveFromQueue,
}) => {
  const [query, setQuery] = useState("");
  const [loading, setLoading] = useState(false);
  const [results, setResults] = useState<MediaTrackItem[]>(initialTracks);
  const [suggestions, setSuggestions] = useState<string[]>([
    "ambient electronic focus",
    "late night lo-fi rain",
    "nordic synthwave instrumental",
    "acoustic coding playlist",
  ]);

  useEffect(() => {
    const clean = query.trim();
    if (!clean) {
      setResults(initialTracks);
      return;
    }

    const timer = window.setTimeout(async () => {
      setLoading(true);
      try {
        const res = await fetch(`/api/search/youtube?q=${encodeURIComponent(clean)}`);
        if (res.ok) {
          const data = (await res.json()) as {
            items?: MediaTrackItem[];
            suggestions?: string[];
          };
          if (Array.isArray(data.items) && data.items.length > 0) {
            setResults(data.items);
          }
          if (Array.isArray(data.suggestions) && data.suggestions.length > 0) {
            setSuggestions(data.suggestions);
          }
        }
      } catch {
        // Keep current results
      } finally {
        setLoading(false);
      }
    }, 280);

    return () => clearTimeout(timer);
  }, [query, initialTracks]);

  return (
    <div className="space-y-2.5">
      <div className="flex items-center gap-2">
        <div className="relative flex-1">
          <Search className="w-3.5 h-3.5 text-slate-400 absolute left-3 top-1/2 -translate-y-1/2" />
          <input
            type="text"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search YouTube songs, live sessions, or artists..."
            className="w-full bg-black/40 border border-white/12 rounded-xl pl-8 pr-3 py-1.5 text-xs text-white placeholder:text-slate-500 focus:outline-none focus:border-sky-400/60"
          />
        </div>
        {loading && <Loader2 className="w-4 h-4 text-sky-400 animate-spin shrink-0" />}
      </div>

      {/* Live suggestion buttons */}
      <div className="flex items-center gap-1.5 overflow-x-auto pb-0.5">
        {suggestions.slice(0, 4).map((s) => (
          <button
            key={s}
            type="button"
            onClick={() => setQuery(s)}
            className="px-2.5 py-1 rounded-lg bg-white/[0.05] hover:bg-white/10 border border-white/8 text-[11px] text-slate-300 whitespace-nowrap shrink-0 transition-colors"
          >
            {s}
          </button>
        ))}
      </div>

      <div className="grid grid-cols-1 md:grid-cols-12 gap-3 max-h-[145px] overflow-y-auto pr-1">
        <div className="md:col-span-8 space-y-1.5">
          {results.map((item) => (
            <div
              key={item.id}
              className="flex items-center justify-between gap-2.5 px-2.5 py-2 rounded-xl bg-white/[0.04] hover:bg-white/[0.08] border border-white/8 transition-colors"
            >
              <div className="flex items-center gap-2.5 min-w-0 flex-1">
                <div className="w-10 h-10 rounded-lg overflow-hidden bg-slate-900 border border-white/10 shrink-0">
                  {item.artworkUrl ? (
                    <img
                      src={item.artworkUrl}
                      alt={item.title}
                      referrerPolicy="no-referrer"
                      className="w-full h-full object-cover"
                    />
                  ) : null}
                </div>
                <div className="min-w-0">
                  <p className="text-xs font-medium text-white truncate">{item.title}</p>
                  <p className="text-[10px] text-slate-400 truncate">
                    {item.channel || item.artist} ·{" "}
                    <span className="font-mono tabular-nums">
                      {Math.floor(item.durationSec / 60)}:
                      {String(item.durationSec % 60).padStart(2, "0")}
                    </span>
                  </p>
                </div>
              </div>
              <div className="flex items-center gap-1 shrink-0">
                <button
                  type="button"
                  onClick={() => onPlayTrack(item)}
                  aria-label={`Play ${item.title} inside notch`}
                  className="p-1.5 rounded-lg bg-sky-500/20 hover:bg-sky-500/35 text-sky-100"
                >
                  <Play className="w-3 h-3" />
                </button>
                <button
                  type="button"
                  onClick={() => onAddToQueue(item)}
                  aria-label={`Add ${item.title} to Up Next`}
                  className="p-1.5 rounded-lg bg-white/8 hover:bg-white/14 text-slate-200"
                >
                  <ListPlus className="w-3 h-3" />
                </button>
                <a
                  href={
                    item.youtubeUrl ||
                    `https://www.youtube.com/results?search_query=${encodeURIComponent(
                      `${item.title} ${item.artist}`
                    )}`
                  }
                  target="_blank"
                  rel="noreferrer"
                  aria-label={`Open ${item.title} in browser`}
                  className="p-1.5 rounded-lg bg-white/8 hover:bg-white/14 text-slate-300"
                >
                  <ExternalLink className="w-3 h-3" />
                </a>
              </div>
            </div>
          ))}
        </div>

        {/* Up-Next Queue */}
        <div className="md:col-span-4 border-t md:border-t-0 md:border-l border-white/10 pt-2 md:pt-0 md:pl-3">
          <div className="text-[11px] text-slate-400 mb-1.5">
            Up Next · {queue.length} queued
          </div>
          {queue.length === 0 ? (
            <p className="text-[11px] text-slate-500">Queue empty. Click + on any track.</p>
          ) : (
            <div className="space-y-1.5">
              {queue.map((q) => (
                <div
                  key={q.id}
                  className="flex items-center justify-between gap-1.5 text-[11px] bg-white/[0.03] rounded-lg px-2 py-1.5"
                >
                  <span className="truncate text-slate-200">{q.title}</span>
                  <button
                    type="button"
                    onClick={() => onRemoveFromQueue(q.id)}
                    className="text-slate-500 hover:text-rose-300 shrink-0"
                    aria-label="Remove from queue"
                  >
                    <Trash2 className="w-3 h-3" />
                  </button>
                </div>
              ))}
            </div>
          )}
        </div>
      </div>
    </div>
  );
};

// ============================================================================
// 7. ACTIVITY TAB (Claude Code, Terminal, ChatGPT, Claude, VS Code)
// ============================================================================
interface ActivityTabProps {
  jobs: TrackedActivityJob[];
  onCompleteJob: (id: string) => void;
  onOpenApp: (appName: string) => void;
  onStartDemoJob: () => void;
}

export const ActivityTabView: React.FC<ActivityTabProps> = ({
  jobs,
  onCompleteJob,
  onOpenApp,
  onStartDemoJob,
}) => {
  return (
    <div>
      <div className="flex items-center justify-between mb-2.5">
        <div className="text-xs text-slate-400">
          Tracked Coding & AI Sessions · {jobs.filter((j) => j.status === "working").length} working
        </div>
        <button
          type="button"
          onClick={onStartDemoJob}
          className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 border border-white/10 text-[11px] text-slate-200 flex items-center gap-1 whitespace-nowrap shrink-0"
        >
          <Plus className="w-3 h-3" />
          New Session
        </button>
      </div>

      <div className="space-y-2 max-h-[185px] overflow-y-auto pr-1">
        {jobs.map((job) => {
          const mins = Math.floor(job.elapsedSec / 60);
          const secs = job.elapsedSec % 60;
          const elapsed = `${mins}m ${String(secs).padStart(2, "0")}s`;
          const statusLabel =
            job.status === "working"
              ? "Working"
              : job.status === "completed"
              ? "Completed"
              : "Idle";
          const statusColor =
            job.status === "working"
              ? "text-sky-300"
              : job.status === "completed"
              ? "text-emerald-300"
              : "text-slate-400";

          return (
            <div
              key={job.id}
              className="flex items-center justify-between gap-3 px-3 py-2.5 rounded-xl bg-white/[0.04] border border-white/8"
            >
              <div className="flex items-start gap-2.5 min-w-0 flex-1">
                <Terminal className="w-4 h-4 text-slate-300 mt-0.5 shrink-0" />
                <div className="min-w-0">
                  <div className="flex items-center gap-2 text-xs">
                    <span className="font-semibold text-white truncate">{job.title}</span>
                    <span className="text-slate-500">·</span>
                    <span className={`text-[11px] font-medium ${statusColor}`}>
                      {statusLabel}
                    </span>
                  </div>
                  <p className="text-[11px] text-slate-400 truncate mt-0.5">
                    {job.app} · {job.detail}
                  </p>
                </div>
              </div>
              <div className="flex items-center gap-2 shrink-0">
                <span className="text-[11px] font-mono tabular-nums text-slate-400">
                  {elapsed}
                </span>
                {job.status === "working" && (
                  <button
                    type="button"
                    onClick={() => onCompleteJob(job.id)}
                    className="px-2 py-1 rounded-lg bg-emerald-500/18 border border-emerald-400/30 text-[11px] text-emerald-200 hover:bg-emerald-500/28 whitespace-nowrap"
                  >
                    Finish
                  </button>
                )}
                <button
                  type="button"
                  onClick={() => onOpenApp(job.app)}
                  className="px-2 py-1 rounded-lg bg-white/8 hover:bg-white/14 text-[11px] text-slate-200 whitespace-nowrap"
                >
                  Open
                </button>
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
};

// ============================================================================
// 8. ALERTS TAB (Stacked Notification Center + Live System Triggers)
// ============================================================================
interface AlertsTabProps {
  alerts: DropletAlertItem[];
  onClearAll: () => void;
  onMarkDone: (alert: DropletAlertItem) => void;
  onSnooze: (alert: DropletAlertItem) => void;
  onOpenApp: (alert: DropletAlertItem) => void;
  onTriggerSystemEvent: (kind: "usb" | "battery" | "wifi" | "chat") => void;
}

export const AlertsTabView: React.FC<AlertsTabProps> = ({
  alerts,
  onClearAll,
  onMarkDone,
  onSnooze,
  onOpenApp,
  onTriggerSystemEvent,
}) => {
  const [viewAll, setViewAll] = useState(true);
  const unreadCount = alerts.filter((a) => a.unread).length;
  const shown = viewAll ? alerts : alerts.slice(0, 2);

  return (
    <div className="space-y-2.5">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="text-xs text-slate-400">
          Notification History · {alerts.length} total · {unreadCount} unread
        </div>
        <div className="flex items-center gap-1.5">
          <button
            type="button"
            onClick={() => setViewAll((v) => !v)}
            className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 text-[11px] text-slate-200 whitespace-nowrap"
          >
            {viewAll ? "Fold Stack" : "View All"}
          </button>
          <button
            type="button"
            onClick={onClearAll}
            className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-rose-500/20 text-[11px] text-slate-300 hover:text-rose-200 whitespace-nowrap"
          >
            Clear
          </button>
        </div>
      </div>

      {/* Test System Droplet Reactions */}
      <div className="flex flex-wrap items-center gap-1.5 text-[11px]">
        <span className="text-slate-500 mr-1">Test droplet:</span>
        <button
          type="button"
          onClick={() => onTriggerSystemEvent("usb")}
          className="px-2 py-0.5 rounded-lg bg-white/[0.05] hover:bg-white/12 text-slate-300"
        >
          USB Device
        </button>
        <button
          type="button"
          onClick={() => onTriggerSystemEvent("battery")}
          className="px-2 py-0.5 rounded-lg bg-white/[0.05] hover:bg-white/12 text-slate-300"
        >
          Low Battery
        </button>
        <button
          type="button"
          onClick={() => onTriggerSystemEvent("wifi")}
          className="px-2 py-0.5 rounded-lg bg-white/[0.05] hover:bg-white/12 text-slate-300"
        >
          Wi-Fi Switch
        </button>
        <button
          type="button"
          onClick={() => onTriggerSystemEvent("chat")}
          className="px-2 py-0.5 rounded-lg bg-white/[0.05] hover:bg-white/12 text-slate-300"
        >
          Messenger Ping
        </button>
      </div>

      {shown.length === 0 ? (
        <div className="py-7 text-center text-xs text-slate-500 flex flex-col items-center gap-1.5">
          <Bell className="w-4 h-4 text-slate-600" />
          All caught up — no active alerts.
        </div>
      ) : (
        <div className="space-y-1.5 max-h-[145px] overflow-y-auto pr-1">
          {shown.map((a) => (
            <div
              key={a.id}
              className="flex items-center justify-between gap-3 px-3 py-2 rounded-xl bg-white/[0.04] border border-white/8"
            >
              <div className="min-w-0 flex-1">
                <div className="flex items-center gap-2 text-[11px] text-slate-400">
                  <span className="font-medium text-slate-300">{a.source}</span>
                  <span>·</span>
                  <span className="font-mono tabular-nums">{a.timestamp}</span>
                  {a.unread && <span className="text-sky-300 font-medium">Unread</span>}
                </div>
                <p className="text-xs font-medium text-white truncate">{a.title}</p>
                <p className="text-[11px] text-slate-400 truncate">{a.body}</p>
              </div>
              <div className="flex items-center gap-1 shrink-0">
                <button
                  type="button"
                  onClick={() => onOpenApp(a)}
                  className="px-2 py-1 rounded-lg bg-white/8 hover:bg-white/14 text-[10px] text-slate-200"
                >
                  Open
                </button>
                <button
                  type="button"
                  onClick={() => onSnooze(a)}
                  className="px-2 py-1 rounded-lg bg-white/8 hover:bg-white/14 text-[10px] text-slate-300"
                >
                  Snooze
                </button>
                <button
                  type="button"
                  onClick={() => onMarkDone(a)}
                  className="px-2 py-1 rounded-lg bg-emerald-500/18 hover:bg-emerald-500/28 text-[10px] text-emerald-200"
                >
                  Done
                </button>
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  );
};

// ============================================================================
// 9. TO-DO TAB (Natural-Language Date/Time Parser + Quick Presets + AI)
// ============================================================================
interface TodoTabProps {
  todos: TodoTaskItem[];
  onAddTodo: (rawInput: string, preset?: "15m" | "1h" | "tonight" | "tomorrow") => void;
  onToggleTodo: (id: string) => void;
  onDeleteTodo: (id: string) => void;
  onTriggerReminder: (todo: TodoTaskItem) => void;
  onDiscussDueWithAi: () => void;
}

export const TodoTabView: React.FC<TodoTabProps> = ({
  todos,
  onAddTodo,
  onToggleTodo,
  onDeleteTodo,
  onTriggerReminder,
  onDiscussDueWithAi,
}) => {
  const [input, setInput] = useState("");
  const preview = input.trim() ? parseNaturalLanguageTodo(input) : null;
  const now = Date.now();

  return (
    <div className="space-y-2.5">
      <form
        onSubmit={(e) => {
          e.preventDefault();
          if (!input.trim()) return;
          onAddTodo(input.trim());
          setInput("");
        }}
        className="flex items-center gap-2"
      >
        <input
          type="text"
          value={input}
          onChange={(e) => setInput(e.target.value)}
          placeholder='Add naturally, e.g. "call mom at 5pm" or "review PR tomorrow 9am"...'
          className="flex-1 bg-black/40 border border-white/12 rounded-xl px-3 py-1.5 text-xs text-white placeholder:text-slate-500 focus:outline-none focus:border-sky-400/60"
        />
        <button
          type="submit"
          className="px-3 py-1.5 rounded-xl bg-sky-500/22 border border-sky-400/35 text-xs font-medium text-sky-100 hover:bg-sky-500/32 transition-colors whitespace-nowrap shrink-0"
        >
          Add
        </button>
      </form>

      {/* Quick schedule buttons + NLP preview + Voice discuss */}
      <div className="flex flex-wrap items-center justify-between gap-2 text-[11px]">
        <div className="flex flex-wrap items-center gap-1.5">
          {(["15m", "1h", "tonight", "tomorrow"] as const).map((preset) => (
            <button
              key={preset}
              type="button"
              onClick={() => {
                const label = input.trim() || `Quick reminder (${preset})`;
                onAddTodo(label, preset);
                setInput("");
              }}
              className="px-2.5 py-1 rounded-lg bg-white/[0.05] hover:bg-white/12 border border-white/8 text-slate-300 capitalize whitespace-nowrap"
            >
              {preset === "15m"
                ? "15 min"
                : preset === "1h"
                ? "1 hour"
                : preset}
            </button>
          ))}
          {preview && (
            <span className="text-sky-300 ml-1 truncate">
              Parsed: {preview.title} · {preview.dueLabel}
            </span>
          )}
        </div>

        <button
          type="button"
          onClick={onDiscussDueWithAi}
          className="px-2.5 py-1 rounded-lg bg-white/[0.06] hover:bg-white/12 border border-white/10 text-slate-200 flex items-center gap-1 whitespace-nowrap shrink-0"
        >
          <Mic className="w-3 h-3 text-sky-300" />
          Discuss due tasks
        </button>
      </div>

      {/* Task List */}
      <div className="space-y-1.5 max-h-[140px] overflow-y-auto pr-1">
        {todos.map((t) => {
          const isOverdue = !t.completed && t.dueAtMs !== null && t.dueAtMs < now;
          return (
            <div
              key={t.id}
              className={`flex items-center justify-between gap-2.5 px-3 py-2 rounded-xl border transition-colors ${
                isOverdue
                  ? "bg-rose-500/10 border-rose-400/30"
                  : "bg-white/[0.04] border-white/8"
              }`}
            >
              <button
                type="button"
                onClick={() => onToggleTodo(t.id)}
                className="flex items-center gap-2.5 min-w-0 flex-1 text-left"
              >
                {t.completed ? (
                  <CheckCircle2 className="w-4 h-4 text-emerald-400 shrink-0" />
                ) : (
                  <span className="w-4 h-4 rounded-full border border-white/25 shrink-0 inline-flex items-center justify-center">
                    <Check className="w-2.5 h-2.5 opacity-0" />
                  </span>
                )}
                <div className="min-w-0">
                  <p
                    className={`text-xs truncate ${
                      t.completed ? "line-through text-slate-500" : "text-white font-medium"
                    }`}
                  >
                    {t.title}
                  </p>
                  <p
                    className={`text-[10px] font-mono tabular-nums ${
                      isOverdue ? "text-rose-300" : "text-slate-400"
                    }`}
                  >
                    {isOverdue ? "Overdue · " : ""}
                    {t.dueLabel}
                  </p>
                </div>
              </button>
              <div className="flex items-center gap-1 shrink-0">
                {!t.completed && (
                  <button
                    type="button"
                    onClick={() => onTriggerReminder(t)}
                    title="Preview droplet reminder banner"
                    className="p-1 rounded-lg bg-white/6 hover:bg-white/12 text-slate-300"
                  >
                    <Clock className="w-3 h-3" />
                  </button>
                )}
                <button
                  type="button"
                  onClick={() => onDeleteTodo(t.id)}
                  aria-label={`Delete ${t.title}`}
                  className="p-1 rounded-lg text-slate-500 hover:text-rose-300"
                >
                  <Trash2 className="w-3 h-3" />
                </button>
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
};

// Re-export helper so callers can use quick schedule presets seamlessly
export { buildQuickScheduleMs };
