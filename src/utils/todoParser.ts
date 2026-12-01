export interface ParsedTodoResult {
  title: string;
  dueAtMs: number | null;
  dueLabel: string;
}

const WEEKDAYS = [
  "sunday",
  "monday",
  "tuesday",
  "wednesday",
  "thursday",
  "friday",
  "saturday",
];

function formatDueLabel(dueAtMs: number, nowMs: number): string {
  const due = new Date(dueAtMs);
  const now = new Date(nowMs);
  const diffMin = Math.round((dueAtMs - nowMs) / 60000);

  if (diffMin >= 0 && diffMin < 60) {
    return diffMin <= 1 ? "In 1 min" : `In ${diffMin} min`;
  }

  const timeStr = due.toLocaleTimeString([], {
    hour: "numeric",
    minute: "2-digit",
  });

  const sameDay =
    due.getFullYear() === now.getFullYear() &&
    due.getMonth() === now.getMonth() &&
    due.getDate() === now.getDate();

  if (sameDay) {
    return `Today · ${timeStr}`;
  }

  const tomorrow = new Date(now);
  tomorrow.setDate(now.getDate() + 1);
  const isTomorrow =
    due.getFullYear() === tomorrow.getFullYear() &&
    due.getMonth() === tomorrow.getMonth() &&
    due.getDate() === tomorrow.getDate();

  if (isTomorrow) {
    return `Tomorrow · ${timeStr}`;
  }

  const dayStr = due.toLocaleDateString([], {
    weekday: "short",
    month: "short",
    day: "numeric",
  });
  return `${dayStr} · ${timeStr}`;
}

export function buildQuickScheduleMs(
  preset: "15m" | "1h" | "tonight" | "tomorrow",
  nowMs = Date.now()
): { dueAtMs: number; dueLabel: string } {
  const base = new Date(nowMs);
  let target: Date;

  if (preset === "15m") {
    target = new Date(nowMs + 15 * 60 * 1000);
  } else if (preset === "1h") {
    target = new Date(nowMs + 60 * 60 * 1000);
  } else if (preset === "tonight") {
    target = new Date(base);
    target.setHours(20, 0, 0, 0);
    if (target.getTime() <= nowMs) {
      target.setHours(22, 0, 0, 0);
    }
    if (target.getTime() <= nowMs) {
      target = new Date(nowMs + 60 * 60 * 1000);
    }
  } else {
    target = new Date(base);
    target.setDate(base.getDate() + 1);
    target.setHours(9, 0, 0, 0);
  }

  return {
    dueAtMs: target.getTime(),
    dueLabel: formatDueLabel(target.getTime(), nowMs),
  };
}

/**
 * Parses natural-language task strings such as:
 * - "call mom at 5pm"
 * - "stretch in 15 minutes"
 * - "review PR tomorrow at 9:30am"
 * - "backup repo tonight"
 * - "team sync on Friday at 2pm"
 */
export function parseNaturalLanguageTodo(
  rawInput: string,
  nowMs = Date.now()
): ParsedTodoResult {
  const original = rawInput.trim();
  if (!original) {
    return { title: "", dueAtMs: null, dueLabel: "No due time" };
  }

  let working = original;
  let due: Date | null = null;
  let explicitDate = false;
  let explicitTime = false;

  // 1. Relative offset: "in 15m", "in 20 minutes", "in 2 hours", "in 1 hr"
  const relMatch = working.match(
    /\bin\s+(\d+)\s*(min(?:ute)?s?|m|hr?s?|hours?)\b/i
  );
  if (relMatch) {
    const qty = Math.max(1, parseInt(relMatch[1], 10));
    const unit = relMatch[2].toLowerCase();
    const ms = unit.startsWith("h") ? qty * 3600 * 1000 : qty * 60 * 1000;
    due = new Date(nowMs + ms);
    explicitDate = true;
    explicitTime = true;
    working = working.replace(relMatch[0], " ");
  }

  // 2. Day keywords: "tomorrow", "tonight", "today", or weekday name
  if (!due) {
    const dayMatch = working.match(
      /\b(?:on\s+)?(tomorrow|tonight|today|sunday|monday|tuesday|wednesday|thursday|friday|saturday)\b/i
    );
    if (dayMatch) {
      const token = dayMatch[1].toLowerCase();
      due = new Date(nowMs);
      explicitDate = true;

      if (token === "tomorrow") {
        due.setDate(due.getDate() + 1);
        due.setHours(9, 0, 0, 0);
      } else if (token === "tonight") {
        due.setHours(20, 0, 0, 0);
      } else if (token === "today") {
        due.setHours(due.getHours() + 1, 0, 0, 0);
      } else {
        const targetDow = WEEKDAYS.indexOf(token);
        const currDow = due.getDay();
        let delta = (targetDow - currDow + 7) % 7;
        if (delta === 0) delta = 7;
        due.setDate(due.getDate() + delta);
        due.setHours(9, 0, 0, 0);
      }
      working = working.replace(dayMatch[0], " ");
    }
  }

  // 3. Explicit ISO/slash date: "2026-12-05" or "12/05"
  if (!explicitDate) {
    const isoMatch = working.match(/\b(\d{4})-(\d{1,2})-(\d{1,2})\b/);
    if (isoMatch) {
      due = new Date(
        parseInt(isoMatch[1], 10),
        parseInt(isoMatch[2], 10) - 1,
        parseInt(isoMatch[3], 10),
        9,
        0,
        0,
        0
      );
      explicitDate = true;
      working = working.replace(isoMatch[0], " ");
    }
  }

  // 4. Explicit clock time: "at 5pm", "at 5:30 pm", "17:15"
  const timeMatch = working.match(
    /\b(?:at\s+)?(\d{1,2})(?::(\d{2}))?\s*(am|pm)\b|\bat\s+(\d{1,2}):(\d{2})\b/i
  );
  if (timeMatch) {
    let hour = 0;
    let minute = 0;
    if (timeMatch[3]) {
      hour = parseInt(timeMatch[1], 10);
      minute = timeMatch[2] ? parseInt(timeMatch[2], 10) : 0;
      const meridiem = timeMatch[3].toLowerCase();
      if (meridiem === "pm" && hour < 12) hour += 12;
      if (meridiem === "am" && hour === 12) hour = 0;
    } else {
      hour = parseInt(timeMatch[4], 10);
      minute = parseInt(timeMatch[5], 10);
    }

    if (hour >= 0 && hour <= 23 && minute >= 0 && minute <= 59) {
      if (!due) {
        due = new Date(nowMs);
      }
      due.setHours(hour, minute, 0, 0);
      if (!explicitDate && due.getTime() <= nowMs) {
        due.setDate(due.getDate() + 1);
      }
      explicitTime = true;
      working = working.replace(timeMatch[0], " ");
    }
  }

  const cleanedTitle = working
    .replace(/\b(at|on|by)\s*$/i, "")
    .replace(/\s{2,}/g, " ")
    .trim();

  const finalTitle = cleanedTitle || original;
  if (!due && !explicitTime) {
    return { title: finalTitle, dueAtMs: null, dueLabel: "Anytime" };
  }

  const dueAtMs = due!.getTime();
  return {
    title: finalTitle,
    dueAtMs,
    dueLabel: formatDueLabel(dueAtMs, nowMs),
  };
}
