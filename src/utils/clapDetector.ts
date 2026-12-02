export type ClapAction = "double_clap" | "triple_clap" | "quad_clap";

export interface ClapClassifierOptions {
  minGapMs?: number;
  maxGapMs?: number;
  settleWindowMs?: number;
  applauseRejectCount?: number;
}

/**
 * Pure deterministic clap sequence state machine:
 * - Filters impulses too close together (< 130ms = echo/reverb or keyboard bounce)
 * - Rejects rapid bursts >= 5 impulses (applause, music beats, typing)
 * - Classifies 2 clean distinct claps -> "double_clap" (lock or cancel countdown)
 * - Classifies 3 clean distinct claps -> "triple_clap" (start restart countdown)
 * - Classifies 4 clean distinct claps -> "quad_clap" (start/stop Gemini Live or toggle speaking voice)
 */
export class ClapSequenceClassifier {
  private readonly minGapMs: number;
  private readonly maxGapMs: number;
  private readonly settleWindowMs: number;
  private readonly applauseRejectCount: number;
  private timestamps: number[] = [];

  constructor(opts: ClapClassifierOptions = {}) {
    this.minGapMs = opts.minGapMs ?? 130;
    this.maxGapMs = opts.maxGapMs ?? 780;
    this.settleWindowMs = opts.settleWindowMs ?? 650;
    this.applauseRejectCount = opts.applauseRejectCount ?? 5;
  }

  public recordImpulse(nowMs: number, isSuppressed = false): number {
    if (isSuppressed) {
      this.timestamps = [];
      return 0;
    }

    if (this.timestamps.length > 0) {
      const last = this.timestamps[this.timestamps.length - 1];
      const delta = nowMs - last;
      if (delta < this.minGapMs) {
        // Ignore room echo or bounce
        return this.timestamps.length;
      }
      if (delta > this.maxGapMs) {
        this.timestamps = [];
      }
    }

    this.timestamps.push(nowMs);
    return this.timestamps.length;
  }

  public evaluate(nowMs: number): ClapAction | null {
    if (this.timestamps.length === 0) return null;
    const last = this.timestamps[this.timestamps.length - 1];
    if (nowMs - last < this.settleWindowMs) {
      return null;
    }

    const count = this.timestamps.length;
    this.timestamps = [];

    if (count >= this.applauseRejectCount) {
      return null; // Reject applause / sustained percussion
    }
    if (count === 2) return "double_clap";
    if (count === 3) return "triple_clap";
    if (count === 4) return "quad_clap";
    return null;
  }

  public reset(): void {
    this.timestamps = [];
  }
}

/**
 * Local-only Web Audio microphone clap monitor.
 * Never records, buffers, or transmits any audio stream — analyzes transient
 * high-frequency energy ratios in-memory and discards frames immediately.
 */
export class LocalMicrophoneClapMonitor {
  private audioCtx: AudioContext | null = null;
  private stream: MediaStream | null = null;
  private analyser: AnalyserNode | null = null;
  private rafId: number | null = null;
  private classifier = new ClapSequenceClassifier();
  private ambientFloor = 0.015;
  private running = false;

  public async start(callbacks: {
    isSuppressed: () => boolean;
    onLevel?: (level: number) => void;
    onAction: (action: ClapAction) => void;
    onError?: (message: string) => void;
  }): Promise<boolean> {
    if (this.running) return true;
    if (typeof navigator === "undefined" || !navigator.mediaDevices?.getUserMedia) {
      callbacks.onError?.("Microphone API unavailable in this browser.");
      return false;
    }

    try {
      this.stream = await navigator.mediaDevices.getUserMedia({
        audio: {
          echoCancellation: true,
          noiseSuppression: false,
          autoGainControl: false,
        },
      });
      this.audioCtx = new AudioContext();
      const source = this.audioCtx.createMediaStreamSource(this.stream);
      this.analyser = this.audioCtx.createAnalyser();
      this.analyser.fftSize = 512;
      source.connect(this.analyser);

      const timeData = new Float32Array(this.analyser.fftSize);
      const freqData = new Uint8Array(this.analyser.frequencyBinCount);
      this.running = true;

      const loop = () => {
        if (!this.running || !this.analyser) return;
        const now = performance.now();
        this.analyser.getFloatTimeDomainData(timeData);
        this.analyser.getByteFrequencyData(freqData);

        let peak = 0;
        for (let i = 0; i < timeData.length; i++) {
          const abs = Math.abs(timeData[i]);
          if (abs > peak) peak = abs;
        }

        // Claps concentrate energy in mid-high bands (1kHz - 6kHz) vs low rumble
        let lowEnergy = 0;
        let highEnergy = 0;
        for (let i = 1; i < 12; i++) lowEnergy += freqData[i];
        for (let i = 18; i < 96; i++) highEnergy += freqData[i];
        const sharpRatio = highEnergy / Math.max(1, lowEnergy * 2.2);

        this.ambientFloor = this.ambientFloor * 0.96 + peak * 0.04;
        callbacks.onLevel?.(Math.min(1, peak * 2.2));

        const suppressed = callbacks.isSuppressed();
        const threshold = Math.max(0.24, this.ambientFloor * 4.2);
        if (!suppressed && peak > threshold && sharpRatio > 1.15) {
          this.classifier.recordImpulse(now, false);
        }

        const action = this.classifier.evaluate(now);
        if (action) {
          callbacks.onAction(action);
        }

        this.rafId = requestAnimationFrame(loop);
      };

      this.rafId = requestAnimationFrame(loop);
      return true;
    } catch (err) {
      callbacks.onError?.(
        err instanceof Error ? err.message : "Microphone permission denied."
      );
      this.stop();
      return false;
    }
  }

  public stop(): void {
    this.running = false;
    if (this.rafId !== null) {
      cancelAnimationFrame(this.rafId);
      this.rafId = null;
    }
    this.classifier.reset();
    if (this.stream) {
      for (const track of this.stream.getTracks()) track.stop();
      this.stream = null;
    }
    if (this.audioCtx) {
      this.audioCtx.close().catch(() => {});
      this.audioCtx = null;
    }
    this.analyser = null;
  }
}
