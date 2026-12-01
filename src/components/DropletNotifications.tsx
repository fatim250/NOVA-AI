import React, { useState } from "react";
import { AnimatePresence, motion } from "motion/react";
import { Check, Clock, ExternalLink, Send, X } from "lucide-react";
import type { DropletAlertItem } from "../types/windowsNotch";

interface DropletNotificationsProps {
  activeBanners: DropletAlertItem[];
  onDismiss: (id: string) => void;
  onDone: (alert: DropletAlertItem) => void;
  onSnooze: (alert: DropletAlertItem) => void;
  onOpenApp: (alert: DropletAlertItem) => void;
  onQuickReply: (alert: DropletAlertItem, text: string) => void;
  onViewAll: () => void;
}

/**
 * Liquid Droplet Notification Banner Stack:
 * Drops from the Dynamic Island center, expands smoothly into a smoked frosted-glass card,
 * and retracts back upward into a droplet before disappearing.
 */
export const DropletNotifications: React.FC<DropletNotificationsProps> = ({
  activeBanners,
  onDismiss,
  onDone,
  onSnooze,
  onOpenApp,
  onQuickReply,
  onViewAll,
}) => {
  const [replyOpenId, setReplyOpenId] = useState<string | null>(null);
  const [replyDraft, setReplyDraft] = useState("");

  if (activeBanners.length === 0) return null;

  const visible = activeBanners.slice(0, 3);
  const overflowCount = Math.max(0, activeBanners.length - visible.length);

  return (
    <div
      className="pointer-events-none flex flex-col items-center gap-2 mt-2 w-full max-w-[420px] z-40"
      aria-live="polite"
    >
      <AnimatePresence mode="popLayout">
        {visible.map((alert, idx) => (
          <motion.div
            key={alert.id}
            layout
            initial={{ opacity: 0, y: -22, scaleX: 0.24, scaleY: 0.45, borderRadius: 999 }}
            animate={{
              opacity: 1,
              y: 0,
              scaleX: 1,
              scaleY: 1,
              borderRadius: 20,
            }}
            exit={{ opacity: 0, y: -20, scaleX: 0.2, scaleY: 0.35, borderRadius: 999 }}
            transition={{
              duration: 0.26,
              ease: [0.16, 1, 0.3, 1],
            }}
            style={{
              transformOrigin: "50% 0%",
              zIndex: 40 - idx,
            }}
            className="pointer-events-auto w-full bg-[#0D1017]/92 backdrop-blur-2xl border border-white/14 shadow-[0_18px_42px_-12px_rgba(0,0,0,0.85)] px-4 py-3 text-slate-100"
          >
            <div className="flex items-start justify-between gap-3">
              <div className="min-w-0 flex-1">
                <div className="flex items-center gap-2 text-[11px] text-slate-400">
                  <span className="font-medium text-slate-300 truncate">{alert.source}</span>
                  <span aria-hidden="true">·</span>
                  <span className="font-mono tabular-nums">{alert.timestamp}</span>
                </div>
                <p className="text-[13px] font-semibold text-white truncate mt-0.5">
                  {alert.title}
                </p>
                <p className="text-xs text-slate-300 leading-relaxed mt-0.5 line-clamp-2">
                  {alert.body}
                </p>
              </div>
              <button
                type="button"
                onClick={() => onDismiss(alert.id)}
                aria-label="Dismiss notification"
                className="p-1.5 rounded-lg text-slate-400 hover:text-white hover:bg-white/10 transition-colors shrink-0"
              >
                <X className="w-3.5 h-3.5" />
              </button>
            </div>

            {replyOpenId === alert.id ? (
              <form
                onSubmit={(e) => {
                  e.preventDefault();
                  const clean = replyDraft.trim();
                  if (!clean) return;
                  onQuickReply(alert, clean);
                  setReplyDraft("");
                  setReplyOpenId(null);
                }}
                className="mt-2.5 flex items-center gap-2"
              >
                <input
                  type="text"
                  value={replyDraft}
                  onChange={(e) => setReplyDraft(e.target.value)}
                  placeholder={`Reply to ${alert.source}...`}
                  autoFocus
                  className="flex-1 bg-black/40 border border-white/14 rounded-lg px-2.5 py-1.5 text-xs text-white placeholder:text-slate-500 focus:outline-none focus:border-sky-400/60"
                />
                <button
                  type="submit"
                  className="px-3 py-1.5 rounded-lg bg-sky-500/25 border border-sky-400/40 text-xs font-medium text-sky-100 hover:bg-sky-500/35 transition-colors flex items-center gap-1 whitespace-nowrap shrink-0"
                >
                  <Send className="w-3 h-3" />
                  Send
                </button>
              </form>
            ) : (
              <div className="mt-2.5 flex flex-wrap items-center gap-1.5">
                {alert.canReply && (
                  <button
                    type="button"
                    onClick={() => setReplyOpenId(alert.id)}
                    className="px-2.5 py-1 rounded-lg bg-sky-500/18 border border-sky-400/30 text-[11px] font-medium text-sky-200 hover:bg-sky-500/28 transition-colors whitespace-nowrap shrink-0"
                  >
                    Reply
                  </button>
                )}
                {(alert.appTarget || alert.category === "activity" || alert.category === "chat") && (
                  <button
                    type="button"
                    onClick={() => onOpenApp(alert)}
                    className="px-2.5 py-1 rounded-lg bg-white/8 border border-white/10 text-[11px] font-medium text-slate-200 hover:bg-white/14 transition-colors flex items-center gap-1 whitespace-nowrap shrink-0"
                  >
                    <ExternalLink className="w-3 h-3" />
                    Open App
                  </button>
                )}
                {(alert.category === "todo" || alert.todoId) && (
                  <>
                    <button
                      type="button"
                      onClick={() => onDone(alert)}
                      className="px-2.5 py-1 rounded-lg bg-emerald-500/18 border border-emerald-400/30 text-[11px] font-medium text-emerald-200 hover:bg-emerald-500/28 transition-colors flex items-center gap-1 whitespace-nowrap shrink-0"
                    >
                      <Check className="w-3 h-3" />
                      Done
                    </button>
                    <button
                      type="button"
                      onClick={() => onSnooze(alert)}
                      className="px-2.5 py-1 rounded-lg bg-white/8 border border-white/10 text-[11px] font-medium text-slate-200 hover:bg-white/14 transition-colors flex items-center gap-1 whitespace-nowrap shrink-0"
                    >
                      <Clock className="w-3 h-3" />
                      Snooze 10m
                    </button>
                  </>
                )}
                {!alert.todoId && alert.category !== "todo" && (
                  <button
                    type="button"
                    onClick={() => onDone(alert)}
                    className="px-2.5 py-1 rounded-lg bg-white/6 border border-white/10 text-[11px] text-slate-300 hover:bg-white/12 transition-colors whitespace-nowrap shrink-0"
                  >
                    Done
                  </button>
                )}
              </div>
            )}
          </motion.div>
        ))}
      </AnimatePresence>

      {overflowCount > 0 && (
        <button
          type="button"
          onClick={onViewAll}
          className="pointer-events-auto px-3 py-1 rounded-full bg-[#0D1017]/90 border border-white/12 text-[11px] text-slate-300 hover:text-white hover:bg-white/10 transition-colors"
        >
          View all ({activeBanners.length} stacked alerts)
        </button>
      )}
    </div>
  );
};
