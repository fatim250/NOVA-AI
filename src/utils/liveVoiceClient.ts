/**
 * Browser client for Gemini 3.8 Live API over server-side WebSocket (/ws/live).
 * Uses 16kHz Int16 PCM mic capture (with automatic resampling when hardware locks
 * AudioContext to 44.1kHz/48kHz), silent GainNode sink + half-duplex playback echo
 * gating to prevent AI-to-mic feedback loops, and a 24kHz AudioContext with gapless
 * nextStartTime scheduling for model audio playback.
 */

export interface LiveVoiceToolCall {
  id: string;
  name: string;
  args: Record<string, unknown>;
}

export interface LiveVoiceCallbacks {
  onStatusChange: (status: "connecting" | "live" | "speaking" | "disconnected") => void;
  onInputTranscript: (delta: string) => void;
  onOutputTranscript: (delta: string) => void;
  onTurnComplete: () => void;
  onToolCall?: (call: LiveVoiceToolCall) => string | Promise<string>;
  onAutoEnded?: (reason: string) => void;
  onError: (message: string, retryable: boolean) => void;
  isMusicPlaying?: () => boolean;
}

const TARGET_INPUT_SAMPLE_RATE = 16000;
const ECHO_COOLDOWN_MS = 550;
const SILENCE_AUTO_END_MS = 60_000;
const MUSIC_SILENCE_AUTO_END_MS = 15 * 60_000;
const SEAMLESS_RECONNECT_MS = 560_000; // ~9m20s before Gemini's 10-minute Live session limit
const BASE_VOCAL_RMS_GATE = 0.018;
const MUSIC_VOCAL_RMS_GATE = 0.048;

/**
 * Downsamples mono Float32 PCM from any browser hardware sample rate (e.g. 48kHz / 44.1kHz)
 * to 16kHz using box-averaging so Windows audio drivers never send pitch-shifted/slowed PCM.
 */
export function downsampleTo16k(
  samples: Float32Array,
  sourceSampleRate: number
): Float32Array {
  if (!Number.isFinite(sourceSampleRate) || sourceSampleRate <= 0) {
    return samples;
  }
  if (Math.abs(sourceSampleRate - TARGET_INPUT_SAMPLE_RATE) < 50) {
    return samples;
  }
  const ratio = sourceSampleRate / TARGET_INPUT_SAMPLE_RATE;
  const outputLength = Math.max(1, Math.round(samples.length / ratio));
  const result = new Float32Array(outputLength);

  let offsetResult = 0;
  let offsetBuffer = 0;
  while (offsetResult < result.length) {
    const nextOffsetBuffer = Math.min(
      samples.length,
      Math.round((offsetResult + 1) * ratio)
    );
    let sum = 0;
    let count = 0;
    for (let i = offsetBuffer; i < nextOffsetBuffer; i++) {
      sum += samples[i];
      count++;
    }
    result[offsetResult] = count > 0 ? sum / count : 0;
    offsetResult++;
    offsetBuffer = nextOffsetBuffer;
  }
  return result;
}

/**
 * Safely merges streaming transcription chunks from Gemini Live without duplicating
 * cumulative prefixes or echoing identical consecutive fragments.
 */
export function mergeTranscriptSegment(accumulated: string, incoming: string): string {
  const nextRaw = incoming ?? "";
  if (!nextRaw) return accumulated;

  const prevTrim = accumulated.trim();
  const nextTrim = nextRaw.trim();
  if (!prevTrim) return nextRaw.trimStart();
  if (!nextTrim) return accumulated;

  // Ignore exact repeated segment (e.g. duplicate echo packet)
  if (prevTrim.toLowerCase() === nextTrim.toLowerCase()) {
    return prevTrim;
  }

  // If the server sent a cumulative snapshot that already starts with accumulated text, replace cleanly
  if (nextTrim.toLowerCase().startsWith(prevTrim.toLowerCase())) {
    return nextTrim;
  }

  // Avoid repeating the immediately preceding word/phrase if it arrives twice back-to-back
  if (
    nextTrim.length >= 3 &&
    prevTrim.toLowerCase().endsWith(nextTrim.toLowerCase())
  ) {
    return prevTrim;
  }

  return `${accumulated}${nextRaw}`.trimStart();
}

function float32ToPcm16Base64(float32: Float32Array): string {
  const int16 = new Int16Array(float32.length);
  for (let i = 0; i < float32.length; i++) {
    const s = Math.max(-1, Math.min(1, float32[i]));
    int16[i] = s < 0 ? s * 0x8000 : s * 0x7fff;
  }
  const bytes = new Uint8Array(int16.buffer);
  let binary = "";
  const chunk = 0x8000;
  for (let i = 0; i < bytes.length; i += chunk) {
    binary += String.fromCharCode(...bytes.subarray(i, i + chunk));
  }
  return btoa(binary);
}

function base64Pcm16ToFloat32(base64: string): Float32Array<ArrayBuffer> {
  const binary = atob(base64);
  const byteLen = binary.length;
  const bytes = new Uint8Array(byteLen);
  for (let i = 0; i < byteLen; i++) {
    bytes[i] = binary.charCodeAt(i);
  }
  const view = new DataView(bytes.buffer);
  const sampleCount = Math.floor(byteLen / 2);
  const out = new Float32Array(sampleCount);
  for (let i = 0; i < sampleCount; i++) {
    out[i] = view.getInt16(i * 2, true) / 32768;
  }
  return out;
}

export class LiveVoiceSession {
  private ws: WebSocket | null = null;
  private inputCtx: AudioContext | null = null;
  private outputCtx: AudioContext | null = null;
  private mediaStream: MediaStream | null = null;
  private processor: ScriptProcessorNode | null = null;
  private sourceNode: MediaStreamAudioSourceNode | null = null;
  private silentGain: GainNode | null = null;
  private activeSources = new Set<AudioBufferSourceNode>();
  private nextStartTime = 0;
  private disposed = false;
  private micStarted = false;
  private modelTurnActive = false;
  private echoCooldownUntil = 0;
  private silentFrameBase64 = "";
  private lastActivityMs = 0;
  private sessionStartedMs = 0;
  private reconnecting = false;
  private activeVoiceName = "Kore";
  private memoryContextNote = "";
  private silenceTimer: number | null = null;
  private callbacks: LiveVoiceCallbacks;

  constructor(callbacks: LiveVoiceCallbacks) {
    this.callbacks = callbacks;
  }

  async start(
    memoryContextNote?: string,
    voiceName = "Kore",
    customInitialPrompt?: string
  ): Promise<void> {
    this.disposed = false;
    this.micStarted = false;
    this.modelTurnActive = false;
    this.reconnecting = false;
    this.echoCooldownUntil = 0;
    this.lastActivityMs = Date.now();
    this.sessionStartedMs = Date.now();
    this.activeVoiceName = voiceName || "Kore";
    this.memoryContextNote = memoryContextNote || "";
    this.callbacks.onStatusChange("connecting");

    try {
      this.mediaStream = await navigator.mediaDevices.getUserMedia({
        audio: {
          channelCount: 1,
          echoCancellation: true,
          noiseSuppression: true,
          autoGainControl: true,
        },
      });
    } catch {
      this.callbacks.onError(
        "Microphone access was denied or unavailable. Allow microphone permission to start a live voice conversation.",
        false
      );
      this.callbacks.onStatusChange("disconnected");
      return;
    }

    this.inputCtx = new AudioContext({ sampleRate: TARGET_INPUT_SAMPLE_RATE });
    this.outputCtx = new AudioContext({ sampleRate: 24000 });
    this.nextStartTime = this.outputCtx.currentTime;

    this.openSocket(customInitialPrompt);

    this.silenceTimer = window.setInterval(() => {
      if (this.disposed || this.isEchoGated() || this.reconnecting) return;
      const musicActive = Boolean(this.callbacks.isMusicPlaying?.());
      const quietLimit = musicActive ? MUSIC_SILENCE_AUTO_END_MS : SILENCE_AUTO_END_MS;
      if (Date.now() - this.lastActivityMs >= quietLimit) {
        this.callbacks.onAutoEnded?.(
          musicActive
            ? "Ended live voice conversation after 15 minutes of silence while music played."
            : "Ended live voice conversation after 1 minute of silence."
        );
        this.stop();
        return;
      }
      // Seamless auto-reconnect around ~9m20s before Gemini's 10-minute session limit
      if (Date.now() - this.sessionStartedMs >= SEAMLESS_RECONNECT_MS) {
        this.seamlessReconnect();
      }
    }, 2000);
  }

  private openSocket(customInitialPrompt?: string, isSilentReconnect = false): void {
    const protocol = window.location.protocol === "https:" ? "wss:" : "ws:";
    const ws = new WebSocket(
      `${protocol}//${window.location.host}/ws/live?voice=${encodeURIComponent(this.activeVoiceName)}`
    );
    this.ws = ws;
    this.sessionStartedMs = Date.now();

    ws.onopen = () => {
      if (this.disposed) {
        ws.close();
        return;
      }
      if (isSilentReconnect) {
        ws.send(
          JSON.stringify({
            text: `${this.memoryContextNote} Session refreshed silently; stay quiet and keep listening until the user speaks.`,
          })
        );
        return;
      }
      const greetingPrompt = customInitialPrompt
        ? `${this.memoryContextNote} ${customInitialPrompt}`.trim()
        : this.memoryContextNote
        ? `${this.memoryContextNote} Please greet the user warmly in one short sentence and ask how you can help.`
        : "Hello! Please greet the user warmly in one short sentence and ask how you can help.";
      ws.send(JSON.stringify({ text: greetingPrompt }));
    };

    ws.onmessage = (event) => {
      if (this.disposed) return;
      try {
        const msg = JSON.parse(String(event.data)) as {
          ready?: boolean;
          audio?: string;
          inputTranscript?: string;
          outputTranscript?: string;
          toolCall?: LiveVoiceToolCall;
          interrupted?: boolean;
          turnComplete?: boolean;
          sessionClosed?: boolean;
          error?: string;
          retryable?: boolean;
        };

        if (msg.ready) {
          this.lastActivityMs = Date.now();
          this.callbacks.onStatusChange("live");
          if (!this.micStarted) {
            void this.startMicStreaming();
          }
        }
        if (msg.inputTranscript) {
          this.lastActivityMs = Date.now();
          this.callbacks.onInputTranscript(msg.inputTranscript);
        }
        if (msg.outputTranscript) {
          this.lastActivityMs = Date.now();
          this.callbacks.onOutputTranscript(msg.outputTranscript);
        }
        if (msg.audio) {
          this.lastActivityMs = Date.now();
          this.modelTurnActive = true;
          this.callbacks.onStatusChange("speaking");
          this.schedulePcm24kChunk(msg.audio);
        }
        if (msg.toolCall && this.callbacks.onToolCall) {
          this.lastActivityMs = Date.now();
          const call = msg.toolCall;
          Promise.resolve(this.callbacks.onToolCall(call))
            .then((result) => {
              if (!this.disposed && this.ws && this.ws.readyState === WebSocket.OPEN) {
                this.ws.send(
                  JSON.stringify({
                    toolResponse: { id: call.id, name: call.name, result: result || "Done." },
                  })
                );
              }
            })
            .catch(() => {});
        }
        if (msg.interrupted) {
          this.modelTurnActive = false;
          this.flushPlaybackQueue();
          this.echoCooldownUntil = performance.now() + 250;
          this.callbacks.onStatusChange("live");
        }
        if (msg.turnComplete) {
          this.modelTurnActive = false;
          this.callbacks.onTurnComplete();
          if (this.activeSources.size === 0) {
            this.echoCooldownUntil = Math.max(
              this.echoCooldownUntil,
              performance.now() + ECHO_COOLDOWN_MS
            );
            this.callbacks.onStatusChange("live");
          }
        }
        if (msg.error) {
          const errorText =
            typeof msg.error === "string" && msg.error !== "[object Object]"
              ? msg.error
              : "Live voice connection error. Please reconnect.";
          this.callbacks.onError(errorText, Boolean(msg.retryable));
          this.stop();
        }
        if (msg.sessionClosed) {
          this.stop();
        }
      } catch {
        // Ignore non-JSON frames
      }
    };

    ws.onerror = () => {
      if (!this.disposed && !this.reconnecting) {
        this.callbacks.onError("Lost connection to Gemini Live voice bridge.", true);
        this.stop();
      }
    };

    ws.onclose = () => {
      if (!this.disposed && !this.reconnecting && this.ws === ws) {
        this.stop();
      }
    };
  }

  private seamlessReconnect(): void {
    if (this.disposed || this.reconnecting) return;
    this.reconnecting = true;
    const prevWs = this.ws;
    try {
      prevWs?.close();
    } catch {
      // Ignore
    }
    this.openSocket(undefined, true);
    window.setTimeout(() => {
      this.reconnecting = false;
    }, 1500);
  }

  /** Injects a proactive/watch/due-todo prompt into an already-open live conversation. */
  injectPrompt(text: string): boolean {
    if (this.disposed || !this.ws || this.ws.readyState !== WebSocket.OPEN) return false;
    const clean = text.trim();
    if (!clean) return false;
    this.lastActivityMs = Date.now();
    this.ws.send(JSON.stringify({ text: clean.slice(0, 500) }));
    return true;
  }

  private isEchoGated(): boolean {
    return (
      this.modelTurnActive ||
      this.activeSources.size > 0 ||
      performance.now() < this.echoCooldownUntil
    );
  }

  private async startMicStreaming(): Promise<void> {
    if (this.micStarted || this.disposed || !this.inputCtx || !this.mediaStream || !this.ws) {
      return;
    }
    this.micStarted = true;

    if (this.inputCtx.state === "suspended") {
      await this.inputCtx.resume().catch(() => {});
    }
    if (this.disposed || !this.inputCtx || !this.mediaStream) return;

    this.sourceNode = this.inputCtx.createMediaStreamSource(this.mediaStream);
    this.processor = this.inputCtx.createScriptProcessor(4096, 1, 1);

    // Zero-gain sink keeps ScriptProcessorNode active while guaranteeing zero mic-to-speaker loopback
    this.silentGain = this.inputCtx.createGain();
    this.silentGain.gain.value = 0;

    const actualRate = this.inputCtx.sampleRate;
    const expected16kLen = Math.max(1, Math.round((4096 * TARGET_INPUT_SAMPLE_RATE) / actualRate));
    this.silentFrameBase64 = float32ToPcm16Base64(new Float32Array(expected16kLen));

    this.processor.onaudioprocess = (e) => {
      // Explicitly zero output buffer to guarantee no local mic monitoring bleed
      const outBuf = e.outputBuffer.getChannelData(0);
      outBuf.fill(0);

      if (this.disposed || !this.ws || this.ws.readyState !== WebSocket.OPEN) return;

      // Half-duplex echo gate: send pure silence while the AI is speaking (+ acoustic tail)
      // so speaker output can never loop back into the mic and re-trigger "hello" endlessly.
      if (this.isEchoGated()) {
        this.ws.send(JSON.stringify({ audio: this.silentFrameBase64 }));
        return;
      }

      const rawSamples = e.inputBuffer.getChannelData(0);
      let sumSq = 0;
      for (let i = 0; i < rawSamples.length; i += 4) {
        sumSq += rawSamples[i] * rawSamples[i];
      }
      const rms = Math.sqrt(sumSq / Math.max(1, rawSamples.length / 4));
      const musicActive = Boolean(this.callbacks.isMusicPlaying?.());
      const gateThreshold = musicActive ? MUSIC_VOCAL_RMS_GATE : BASE_VOCAL_RMS_GATE;

      // While music plays, gate soft background lyrics so only clear nearby speech reaches Gemini
      if (musicActive && rms < gateThreshold) {
        this.ws.send(JSON.stringify({ audio: this.silentFrameBase64 }));
        return;
      }

      if (rms > gateThreshold) {
        this.lastActivityMs = Date.now();
      }
      const pcm16k = downsampleTo16k(rawSamples, actualRate);
      const base64 = float32ToPcm16Base64(pcm16k);
      this.ws.send(JSON.stringify({ audio: base64 }));
    };

    this.sourceNode.connect(this.processor);
    this.processor.connect(this.silentGain);
    this.silentGain.connect(this.inputCtx.destination);
  }

  private schedulePcm24kChunk(base64Audio: string): void {
    if (!this.outputCtx || this.disposed) return;
    if (this.outputCtx.state === "suspended") {
      this.outputCtx.resume().catch(() => {});
    }

    const floatSamples = base64Pcm16ToFloat32(base64Audio);
    if (floatSamples.length === 0) return;

    const buffer = this.outputCtx.createBuffer(1, floatSamples.length, 24000);
    buffer.copyToChannel(floatSamples, 0);

    const src = this.outputCtx.createBufferSource();
    src.buffer = buffer;
    src.connect(this.outputCtx.destination);

    const now = this.outputCtx.currentTime;
    if (this.nextStartTime < now) {
      this.nextStartTime = now + 0.02;
    }
    const startAt = this.nextStartTime;
    this.nextStartTime = startAt + buffer.duration;

    this.activeSources.add(src);
    src.onended = () => {
      this.activeSources.delete(src);
      if (this.activeSources.size === 0 && !this.disposed) {
        // Hold echo gate briefly after speaker audio finishes so room reverb cannot trigger another turn
        this.echoCooldownUntil = performance.now() + ECHO_COOLDOWN_MS;
        if (!this.modelTurnActive) {
          this.callbacks.onStatusChange("live");
        }
      }
    };
    src.start(startAt);
  }

  private flushPlaybackQueue(): void {
    for (const src of this.activeSources) {
      try {
        src.stop();
      } catch {
        // Ignore already stopped source
      }
    }
    this.activeSources.clear();
    if (this.outputCtx) {
      this.nextStartTime = this.outputCtx.currentTime;
    }
  }

  /** Allows the user to manually cut off AI playback and speak immediately. */
  interruptPlayback(): void {
    if (this.disposed) return;
    this.modelTurnActive = false;
    this.flushPlaybackQueue();
    this.echoCooldownUntil = performance.now() + 180;
    this.callbacks.onStatusChange("live");
  }

  stop(): void {
    if (this.disposed) return;
    this.disposed = true;
    this.micStarted = false;
    this.modelTurnActive = false;
    if (this.silenceTimer !== null) {
      window.clearInterval(this.silenceTimer);
      this.silenceTimer = null;
    }
    this.flushPlaybackQueue();

    try {
      this.processor?.disconnect();
      this.sourceNode?.disconnect();
      this.silentGain?.disconnect();
    } catch {
      // Ignore disconnect errors
    }
    this.processor = null;
    this.sourceNode = null;
    this.silentGain = null;

    if (this.mediaStream) {
      this.mediaStream.getTracks().forEach((t) => t.stop());
      this.mediaStream = null;
    }
    if (this.inputCtx) {
      this.inputCtx.close().catch(() => {});
      this.inputCtx = null;
    }
    if (this.outputCtx) {
      this.outputCtx.close().catch(() => {});
      this.outputCtx = null;
    }
    if (
      this.ws &&
      (this.ws.readyState === WebSocket.OPEN || this.ws.readyState === WebSocket.CONNECTING)
    ) {
      this.ws.close();
    }
    this.ws = null;
    this.callbacks.onStatusChange("disconnected");
  }
}
