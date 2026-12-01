export type NotificationSeverity = "info" | "success" | "warning" | "security";

export interface NotchNotificationInput {
  title: string;
  body: string;
  source?: string;
  severity?: NotificationSeverity;
  durationMs?: number;
}

export interface NotchNotification {
  id: string;
  title: string;
  body: string;
  source: string;
  severity: NotificationSeverity;
  durationMs: number;
  createdAt: number;
}

export interface NotificationSnapshot {
  active: NotchNotification | null;
  queueCount: number;
  enabled: boolean;
}

export interface NotificationServiceOptions {
  dedupeWindowMs?: number;
  defaultDurationMs?: number;
  maxQueueSize?: number;
  enabled?: boolean;
  nowFn?: () => number;
  setTimerFn?: (cb: () => void, ms: number) => ReturnType<typeof setTimeout>;
  clearTimerFn?: (handle: ReturnType<typeof setTimeout>) => void;
}

type NotificationListener = (snapshot: NotificationSnapshot) => void;

export class NotificationService {
  private readonly dedupeWindowMs: number;
  private readonly defaultDurationMs: number;
  private readonly maxQueueSize: number;
  private readonly nowFn: () => number;
  private readonly setTimerFn: (cb: () => void, ms: number) => ReturnType<typeof setTimeout>;
  private readonly clearTimerFn: (handle: ReturnType<typeof setTimeout>) => void;

  private enabled: boolean;
  private active: NotchNotification | null = null;
  private queue: NotchNotification[] = [];
  private recentKeys = new Map<string, number>();
  private listeners = new Set<NotificationListener>();
  private activeTimer: ReturnType<typeof setTimeout> | null = null;
  private idCounter = 0;

  constructor(options: NotificationServiceOptions = {}) {
    this.dedupeWindowMs = options.dedupeWindowMs ?? 8000;
    this.defaultDurationMs = options.defaultDurationMs ?? 5000;
    this.maxQueueSize = options.maxQueueSize ?? 10;
    this.enabled = options.enabled ?? true;
    this.nowFn = options.nowFn ?? (() => Date.now());
    this.setTimerFn = options.setTimerFn ?? ((cb, ms) => setTimeout(cb, ms));
    this.clearTimerFn = options.clearTimerFn ?? ((handle) => clearTimeout(handle));
  }

  public getSnapshot(): NotificationSnapshot {
    return {
      active: this.active,
      queueCount: this.queue.length,
      enabled: this.enabled,
    };
  }

  public subscribe(listener: NotificationListener): () => void {
    this.listeners.add(listener);
    listener(this.getSnapshot());
    return () => {
      this.listeners.delete(listener);
    };
  }

  public setEnabled(enabled: boolean): void {
    if (this.enabled === enabled) return;
    this.enabled = enabled;
    if (!enabled) {
      this.clearAutoTimer();
      this.active = null;
      this.queue = [];
    }
    this.emit();
  }

  public enqueue(input: NotchNotificationInput): boolean {
    if (!this.enabled) return false;

    const title = input.title.trim().slice(0, 80);
    const body = input.body.trim().slice(0, 220);
    if (!title && !body) return false;

    const now = this.nowFn();
    this.pruneDedupeCache(now);

    const dedupeKey = `${title.toLowerCase()}|${body.toLowerCase()}`;
    const lastSeen = this.recentKeys.get(dedupeKey);
    if (typeof lastSeen === "number" && now - lastSeen < this.dedupeWindowMs) {
      return false;
    }
    this.recentKeys.set(dedupeKey, now);

    const item: NotchNotification = {
      id: `notif-${now}-${++this.idCounter}`,
      title: title || "NOVA Notice",
      body,
      source: (input.source ?? "NOVA").trim().slice(0, 32) || "NOVA",
      severity: input.severity ?? "info",
      durationMs: Math.max(1500, Math.min(15000, input.durationMs ?? this.defaultDurationMs)),
      createdAt: now,
    };

    if (!this.active) {
      this.activate(item);
    } else {
      if (this.queue.length >= this.maxQueueSize) {
        this.queue.shift();
      }
      this.queue.push(item);
      this.emit();
    }
    return true;
  }

  public dismissCurrent(): void {
    this.clearAutoTimer();
    const next = this.queue.shift() ?? null;
    if (next) {
      this.activate(next);
    } else {
      this.active = null;
      this.emit();
    }
  }

  public clearAll(): void {
    this.clearAutoTimer();
    this.active = null;
    this.queue = [];
    this.emit();
  }

  public dispose(): void {
    this.clearAutoTimer();
    this.listeners.clear();
  }

  private activate(item: NotchNotification): void {
    this.clearAutoTimer();
    this.active = item;
    this.activeTimer = this.setTimerFn(() => {
      this.dismissCurrent();
    }, item.durationMs);
    this.emit();
  }

  private clearAutoTimer(): void {
    if (this.activeTimer !== null) {
      this.clearTimerFn(this.activeTimer);
      this.activeTimer = null;
    }
  }

  private pruneDedupeCache(now: number): void {
    for (const [key, ts] of this.recentKeys.entries()) {
      if (now - ts >= this.dedupeWindowMs) {
        this.recentKeys.delete(key);
      }
    }
  }

  private emit(): void {
    const snap = this.getSnapshot();
    for (const listener of this.listeners) {
      listener(snap);
    }
  }
}
