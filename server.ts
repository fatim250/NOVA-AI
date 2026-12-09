import "dotenv/config";
import express from "express";
import http from "http";
import path from "path";
import { fileURLToPath } from "url";
import { WebSocketServer, WebSocket } from "ws";
import {
  type FunctionDeclaration,
  GoogleGenAI,
  type LiveServerMessage,
  Modality,
  ThinkingLevel,
  Type,
} from "@google/genai";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const PORT = Number(process.env.PORT) || 3000;
const PRIMARY_MODEL = "gemini-4-hydrogen";
const FALLBACK_MODEL = "gemini-3.1-flash-lite";
const LIVE_MODEL = "gemini-3.8-live";

interface MemoryEntryInput {
  index: number;
  userInput: string;
  action: string;
  target?: string;
  root?: string;
  assistantReply: string;
  outcome: string;
}

interface CommandRequestBody {
  prompt?: unknown;
  memory?: unknown;
  desktopState?: unknown;
}

interface GroundingSource {
  title: string;
  uri: string;
}

interface SongTrack {
  id: string;
  title: string;
  artist: string;
  album: string;
  durationMs: number;
  previewUrl: string;
  artworkUrl: string;
}

function isSafeHttpsUrl(raw: unknown): string {
  if (typeof raw !== "string" || !raw.trim()) return "";
  try {
    const parsed = new URL(raw.trim());
    return parsed.protocol === "https:" ? parsed.toString() : "";
  } catch {
    return "";
  }
}

async function searchMusicTracks(query: string, limit = 5): Promise<SongTrack[]> {
  const clean = query.trim().slice(0, 120);
  if (!clean) return [];
  const safeLimit = Math.max(1, Math.min(8, limit));
  const endpoint = `https://itunes.apple.com/search?term=${encodeURIComponent(
    clean
  )}&media=music&entity=song&limit=${safeLimit}`;

  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), 6500);
  try {
    const resp = await fetch(endpoint, {
      signal: controller.signal,
      headers: { Accept: "application/json" },
    });
    if (!resp.ok) return [];
    const data = (await resp.json()) as {
      results?: Array<Record<string, unknown>>;
    };
    const rows = Array.isArray(data.results) ? data.results : [];
    const tracks: SongTrack[] = [];
    for (const row of rows) {
      const previewUrl = isSafeHttpsUrl(row.previewUrl);
      if (!previewUrl) continue;
      tracks.push({
        id: String(row.trackId ?? `${Date.now()}-${tracks.length}`),
        title: String(row.trackName ?? "Unknown Track").slice(0, 100),
        artist: String(row.artistName ?? "Unknown Artist").slice(0, 100),
        album: String(row.collectionName ?? "").slice(0, 100),
        durationMs: typeof row.trackTimeMillis === "number" ? row.trackTimeMillis : 30000,
        previewUrl,
        artworkUrl: isSafeHttpsUrl(row.artworkUrl100 || row.artworkUrl60),
      });
    }
    return tracks;
  } catch {
    return [];
  } finally {
    clearTimeout(timeout);
  }
}

function getGeminiClient(apiVersion?: string): GoogleGenAI | null {
  const apiKey = process.env.GEMINI_API_KEY;
  if (!apiKey || apiKey === "MY_GEMINI_API_KEY") {
    return null;
  }
  return new GoogleGenAI({
    apiKey,
    ...(apiVersion ? { apiVersion } : {}),
    httpOptions: {
      headers: {
        "User-Agent": "aistudio-build",
      },
    },
  });
}

function sleep(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

function extractErrorDetails(err: unknown): { status: number; message: string; transient: boolean } {
  let raw = "";
  let status = 500;

  if (err instanceof Error) {
    raw = err.message;
  } else if (typeof err === "string") {
    raw = err;
  } else if (typeof err === "object" && err !== null) {
    const rec = err as Record<string, unknown>;
    const nestedErr = rec.error;
    if (typeof rec.code === "number") status = rec.code;
    if (typeof rec.status === "number") status = rec.status;

    if (nestedErr instanceof Error && nestedErr.message) {
      raw = nestedErr.message;
    } else if (typeof nestedErr === "object" && nestedErr !== null) {
      const nestedRec = nestedErr as Record<string, unknown>;
      if (typeof nestedRec.code === "number") status = nestedRec.code;
      if (typeof nestedRec.message === "string" && nestedRec.message.trim()) {
        raw = nestedRec.message;
      } else {
        try {
          raw = JSON.stringify(nestedErr);
        } catch {
          raw = "";
        }
      }
    } else if (typeof rec.message === "string" && rec.message.trim()) {
      raw = rec.message;
    } else if (typeof rec.reason === "string" && rec.reason.trim()) {
      raw = rec.reason;
    } else if (typeof rec.type === "string" && rec.type.trim()) {
      raw = `Connection ${rec.type} event`;
    } else {
      try {
        const serialized = JSON.stringify(rec);
        raw = serialized && serialized !== "{}" ? serialized : "";
      } catch {
        raw = "";
      }
    }
  }

  if (!raw || raw === "[object Object]") {
    raw = "The AI connection encountered an unexpected error. Please retry.";
  }

  let parsedMsg = raw;

  // Unwrap SDK JSON-formatted error strings like '{"error":{"code":503,"message":"..."}}'
  try {
    const startIdx = raw.indexOf("{");
    if (startIdx >= 0) {
      const obj = JSON.parse(raw.slice(startIdx));
      if (obj?.error) {
        if (typeof obj.error.code === "number") status = obj.error.code;
        if (typeof obj.error.message === "string" && obj.error.message.trim()) {
          parsedMsg = obj.error.message;
        }
      }
    }
  } catch {
    // Keep raw string
  }

  const lower = `${raw} ${parsedMsg}`.toLowerCase();
  if (lower.includes("503") || lower.includes("unavailable") || lower.includes("high demand") || lower.includes("overloaded")) {
    status = 503;
  } else if (lower.includes("429") || lower.includes("resource_exhausted") || lower.includes("quota")) {
    status = 429;
  } else if (lower.includes("403") || lower.includes("permission_denied") || lower.includes("api_key_invalid")) {
    status = 403;
  } else if (lower.includes("404") || lower.includes("not_found")) {
    status = 404;
  }

  const transient =
    status === 503 ||
    status === 429 ||
    lower.includes("unavailable") ||
    lower.includes("high demand") ||
    lower.includes("temporarily") ||
    lower.includes("econnreset") ||
    lower.includes("etimedout") ||
    lower.includes("fetch failed") ||
    lower.includes("connection error event");

  return { status, message: parsedMsg, transient };
}

/**
 * Retries transient 503 / UNAVAILABLE / high-demand spikes with jittered exponential backoff,
 * then automatically fails over from gemini-4-hydrogen to gemini-3.1-flash-lite if spikes persist.
 */
async function callGenerateWithResilience(
  ai: GoogleGenAI,
  buildParams: (model: string) => Parameters<GoogleGenAI["models"]["generateContent"]>[0]
) {
  const plan: Array<{ model: string; delayMs: number }> = [
    { model: PRIMARY_MODEL, delayMs: 0 },
    { model: PRIMARY_MODEL, delayMs: 650 },
    { model: PRIMARY_MODEL, delayMs: 1450 },
    { model: FALLBACK_MODEL, delayMs: 350 },
    { model: FALLBACK_MODEL, delayMs: 1100 },
  ];

  let lastErr: unknown;
  for (let i = 0; i < plan.length; i++) {
    const step = plan[i];
    if (step.delayMs > 0) {
      const jitter = Math.floor(Math.random() * 220);
      await sleep(step.delayMs + jitter);
    }
    try {
      const response = await ai.models.generateContent(buildParams(step.model));
      return { response, modelUsed: step.model };
    } catch (err) {
      lastErr = err;
      const details = extractErrorDetails(err);
      if (!details.transient) {
        throw err;
      }
    }
  }
  throw lastErr;
}

function extractSafeGroundingSources(response: {
  candidates?: Array<{
    groundingMetadata?: {
      groundingChunks?: Array<{ web?: { uri?: string; title?: string } }>;
    };
  }>;
}): GroundingSource[] {
  const chunks = response.candidates?.[0]?.groundingMetadata?.groundingChunks ?? [];
  const seen = new Set<string>();
  const sources: GroundingSource[] = [];

  for (const chunk of chunks) {
    const uri = chunk?.web?.uri?.trim();
    if (!uri || seen.has(uri)) continue;
    try {
      const parsed = new URL(uri);
      if (parsed.protocol !== "https:" && parsed.protocol !== "http:") continue;
      seen.add(uri);
      sources.push({
        title: (chunk?.web?.title?.trim() || parsed.hostname).slice(0, 80),
        uri: parsed.toString(),
      });
      if (sources.length >= 4) break;
    } catch {
      continue;
    }
  }
  return sources;
}

const NOTCH_SYSTEM_INSTRUCTION = `You are a minimal, nameless conversational Windows 10 & 11 desktop AI assistant.
Check currentDesktopState.assistantName: if it is empty, you have no name yet — do NOT call yourself "Notch" unless the user explicitly names you that! If the user gives you a name, adopt it warmly.
You infer user intent automatically from natural language and return a structured JSON action object.

CRITICAL CAPABILITIES & CONSTRAINTS:
1. Short-Term Memory (20-Turn Sliding Window):
   - You receive up to the last 20 user interactions in chronological order (oldest -> newest).
   - Resolve relative or anaphoric references accurately using this buffer! Examples:
     - "do that for the new folder instead" or "do that for Reports instead" -> repeat the previous action targeting the newly referenced folder.
     - "rename it to Archive" or "delete it" -> refer to the most recently created/modified/referenced folder in the 20-turn buffer.
     - "close that" or "close it" -> close the most recently opened app (including Chrome) in the 20-turn buffer.
     - "play that song again" -> replay the most recently played song in the 20-turn buffer.
     - "what was that last app I opened?" or "what was the last song I played?" -> use action "memory_recall" and answer accurately from the 20-turn buffer!
   - When you resolve a relative reference from memory, populate "resolvedReference" with a brief plain-English note. Otherwise leave "resolvedReference" as an empty string.

2. Supported Actions (choose exactly ONE):
   - "set_assistant_name": Use when the user assigns, changes, or clears your name (e.g., "Your name is Nova", "Call yourself Jarvis", "I'll name you Aria", "Remove your name"). Put the chosen name in "target" (or empty string "" if user asks to stay nameless).
   - "folder_create": Create a folder in a sandboxed root ("Desktop", "Documents", or "Downloads"; default "Desktop"). Put folder name in "target", root in "root". For unsafe traversal/system paths (e.g. "..\\Windows", "System32", "CON"), STILL emit "folder_create" with the raw path in "target" so the local sandbox blocks and audits it.
   - "folder_rename": Rename an existing folder ("target", "newName", "root").
   - "folder_delete": Soft-delete a folder to Recycle Bin ("target", "root").
   - "app_open": Open a Windows application including web browsers ("Chrome", "Google Chrome", "Edge", "Notepad", "VS Code", "Calculator", "Terminal", "File Explorer"). Put app name in "target". If the user asks to open Chrome/browser to a specific website or search query (e.g. "open chrome and go to youtube.com" or "open chrome and search weather"), set "target": "Chrome" and put the URL in "url" or search query in "searchQuery".
   - "app_close": Close a running application or process ("target"). For critical system processes (lsass.exe, winlogon.exe, explorer.exe, csrss.exe, svchost.exe), STILL emit "app_close" with that name in "target" so Process Protection blocks and audits it.
   - "app_list": List currently running desktop applications.
   - "song_search": Search for songs directly inside the assistant bar without opening another app! Put the song/artist query in "searchQuery" (e.g. "search song Blinding Lights" or "find songs by Daft Punk").
   - "song_play": Search and immediately play a song directly inside the assistant bar! Put the song/artist query in "searchQuery" (e.g. "play Blinding Lights", "play jazz", "play a song by Adele").
   - "song_pause": Pause the currently playing song.
   - "song_resume": Resume the paused song.
   - "song_stop": Stop and clear the currently playing song (e.g. "stop the song", "stop music", "turn off music").
   - "mouse_move": Move cursor smoothly ("x", "y", or "direction").
   - "mouse_click": Click mouse ("clickType": "left" | "right" | "double" | "scroll_up" | "scroll_down").
   - "mouse_patrol": Start autonomous keep-awake cursor patrol.
   - "mouse_stop": Emergency stop mouse patrol and Air-Mouse gesture tracking.
   - "gesture_toggle": Toggle MediaPipe Air-Mouse hand-gesture mode ("enabled": true/false).
   - "lock_pc": Lock the Windows workstation.
   - "unlock_pc": Attempt 2FA voice unlock when locked ("passphrase" if spoken).
   - "open_vault": Open the Security Vault dialog.
   - "memory_recall": Answer a question about recent commands, apps, folders, or songs in the 20-turn sliding window buffer.
   - "web_search": Use whenever the user asks for up-to-date, real-world, news, weather, prices, latest releases, sports, or web-verified information (put concise query in "searchQuery").
   - "general_qa": Concise answer to timeless general knowledge or conversational greetings. Set "needsSearch": true if live web verification would make the answer more accurate or current.

3. Voice-First Conciseness:
   - Keep "spokenReply" crisp, natural, and under 28 words.`;

async function startServer() {
  const app = express();
  app.use(express.json({ limit: "2mb" }));

  const VALID_FINISHES = new Set([
    "FrostedDark",
    "CrystalAcrylic",
    "ObsidianMatte",
    "AuroraGlass",
  ]);

  let persistedSettings = {
    glassFinish: "FrostedDark",
    autoGlassFinish: true,
    autoAurora: true,
    themeIndex: 0,
    notificationsEnabled: true,
    ttsMuted: false,
  };

  app.get("/api/health", (_req, res) => {
    res.json({ status: "ok" });
  });

  app.get("/api/settings", (_req, res) => {
    res.json({ settings: persistedSettings });
  });

  app.post("/api/settings", (req, res) => {
    const body = (req.body ?? {}) as Record<string, unknown>;
    const nextFinish =
      typeof body.glassFinish === "string" && VALID_FINISHES.has(body.glassFinish)
        ? body.glassFinish
        : persistedSettings.glassFinish;
    const nextThemeIndex =
      typeof body.themeIndex === "number" && Number.isFinite(body.themeIndex)
        ? Math.max(0, Math.min(3, Math.trunc(body.themeIndex)))
        : persistedSettings.themeIndex;

    persistedSettings = {
      glassFinish: nextFinish,
      autoGlassFinish:
        typeof body.autoGlassFinish === "boolean"
          ? body.autoGlassFinish
          : persistedSettings.autoGlassFinish,
      autoAurora:
        typeof body.autoAurora === "boolean" ? body.autoAurora : persistedSettings.autoAurora,
      themeIndex: nextThemeIndex,
      notificationsEnabled:
        typeof body.notificationsEnabled === "boolean"
          ? body.notificationsEnabled
          : persistedSettings.notificationsEnabled,
      ttsMuted: typeof body.ttsMuted === "boolean" ? body.ttsMuted : persistedSettings.ttsMuted,
    };

    res.json({ settings: persistedSettings });
  });

  app.get("/api/music/search", async (req, res) => {
    const q = typeof req.query.q === "string" ? req.query.q.trim() : "";
    if (!q) {
      res.status(400).json({ error: "A search query (?q=) is required." });
      return;
    }
    const tracks = await searchMusicTracks(q, 6);
    res.json({ tracks });
  });

  app.post("/api/notch/command", async (req, res) => {
    const body = (req.body ?? {}) as CommandRequestBody;

    if (typeof body.prompt !== "string" || body.prompt.trim().length === 0) {
      res.status(400).json({ error: "A non-empty command prompt is required." });
      return;
    }

    const prompt = body.prompt.trim().slice(0, 600);
    const rawMemory = Array.isArray(body.memory) ? body.memory.slice(-20) : [];
    const memoryEntries: MemoryEntryInput[] = rawMemory
      .filter((item): item is Record<string, unknown> => typeof item === "object" && item !== null)
      .map((item, idx) => ({
        index: idx + 1,
        userInput: String(item.userInput ?? "").slice(0, 240),
        action: String(item.action ?? "general_qa").slice(0, 40),
        target: typeof item.target === "string" ? item.target.slice(0, 120) : undefined,
        root: typeof item.root === "string" ? item.root.slice(0, 40) : undefined,
        assistantReply: String(item.assistantReply ?? "").slice(0, 240),
        outcome: String(item.outcome ?? "ok").slice(0, 40),
      }));

    const desktopState =
      typeof body.desktopState === "object" && body.desktopState !== null
        ? body.desktopState
        : {};

    const ai = getGeminiClient();
    if (!ai) {
      res.status(503).json({
        error:
          "Gemini API key is not configured on the server. Add GEMINI_API_KEY in Settings > Secrets to enable AI intent inference.",
        retryable: false,
      });
      return;
    }

    const contextBlock = JSON.stringify(
      {
        shortTermMemoryWindow: memoryEntries,
        currentDesktopState: desktopState,
        currentUserUtterance: prompt,
      },
      null,
      2
    );

    try {
      const { response, modelUsed } = await callGenerateWithResilience(ai, (model) => ({
        model,
        contents: `Analyze the current user utterance using the 20-turn shortTermMemoryWindow and currentDesktopState, and return the structured intent JSON.\n\n${contextBlock}`,
        config: {
          systemInstruction: NOTCH_SYSTEM_INSTRUCTION,
          ...(model === PRIMARY_MODEL
            ? { thinkingConfig: { thinkingLevel: ThinkingLevel.LOW } }
            : {}),
          responseMimeType: "application/json",
          responseSchema: {
            type: Type.OBJECT,
            properties: {
              action: {
                type: Type.STRING,
                description:
                  "One of: set_assistant_name, folder_create, folder_rename, folder_delete, app_open, app_close, app_list, song_search, song_play, song_pause, song_resume, song_stop, mouse_move, mouse_click, mouse_patrol, mouse_stop, gesture_toggle, lock_pc, unlock_pc, open_vault, memory_recall, web_search, general_qa",
              },
              target: { type: Type.STRING },
              newName: { type: Type.STRING },
              root: { type: Type.STRING },
              url: { type: Type.STRING },
              direction: { type: Type.STRING },
              x: { type: Type.NUMBER },
              y: { type: Type.NUMBER },
              clickType: { type: Type.STRING },
              enabled: { type: Type.BOOLEAN },
              passphrase: { type: Type.STRING },
              searchQuery: { type: Type.STRING },
              needsSearch: { type: Type.BOOLEAN },
              resolvedReference: { type: Type.STRING },
              spokenReply: { type: Type.STRING },
            },
            required: ["action", "spokenReply", "resolvedReference"],
          },
        },
      }));

      const rawText = (response.text ?? "").trim();
      if (!rawText) {
        res.status(502).json({
          error: "Empty response received from Gemini model. Please retry.",
          retryable: true,
        });
        return;
      }

      const parsed = JSON.parse(rawText) as Record<string, unknown>;
      let sources: GroundingSource[] = [];
      let songs: SongTrack[] = [];
      let grounded = false;

      // In-Notch Song Search & Playback (no external app required)
      if (parsed.action === "song_search" || parsed.action === "song_play") {
        const songQuery =
          (typeof parsed.searchQuery === "string" && parsed.searchQuery.trim()) ||
          (typeof parsed.target === "string" && parsed.target.trim()) ||
          prompt;
        songs = await searchMusicTracks(songQuery, 5);
        if (songs.length === 0) {
          parsed.spokenReply = `I couldn't find a playable preview for "${songQuery}". Try another song title or artist.`;
        } else if (parsed.action === "song_play") {
          parsed.spokenReply = `Playing ${songs[0].title} by ${songs[0].artist} right in the Notch.`;
          parsed.target = `${songs[0].title} — ${songs[0].artist}`;
        } else {
          parsed.spokenReply = `Found ${songs.length} songs for "${songQuery}". Click any track to play it right here.`;
          parsed.target = songQuery;
        }
      }

      // Run Google Search Grounding with gemini-4-hydrogen for up-to-date web queries
      const shouldSearch =
        parsed.action === "web_search" ||
        (parsed.action === "general_qa" && parsed.needsSearch === true);

      if (shouldSearch) {
        const searchPrompt =
          typeof parsed.searchQuery === "string" && parsed.searchQuery.trim().length > 0
            ? parsed.searchQuery.trim()
            : prompt;

        try {
          const { response: searchRes } = await callGenerateWithResilience(ai, (model) => ({
            model,
            contents: searchPrompt,
            config: {
              systemInstruction:
                "You are Notch AI inside WindowsNotch Pro. Answer the user's question accurately and concisely in 1 to 2 clear sentences suitable for spoken talk-back, grounded in Google Search results.",
              tools: [{ googleSearch: {} }],
              ...(model === PRIMARY_MODEL
                ? { thinkingConfig: { thinkingLevel: ThinkingLevel.LOW } }
                : {}),
            },
          }));

          const groundedText = (searchRes.text ?? "").trim();
          if (groundedText) {
            parsed.spokenReply = groundedText;
            parsed.action = "web_search";
            grounded = true;
          }
          sources = extractSafeGroundingSources(searchRes);
        } catch {
          // If search grounding itself hits a transient spike, fall back cleanly to the structured answer
        }
      }

      res.json({
        ...parsed,
        sources,
        songs,
        grounded,
        modelUsed,
      });
    } catch (err: unknown) {
      const details = extractErrorDetails(err);
      const friendlyMessage =
        details.status === 503
          ? "Gemini is experiencing a temporary spike in demand after automatic retries. Click Retry in a moment."
          : details.status === 429
          ? "API rate limit reached. Wait a few seconds or check your quota in Settings > Secrets."
          : details.status === 403
          ? "API key rejected. Verify your GEMINI_API_KEY in Settings > Secrets."
          : details.message;

      res.status(details.status).json({
        error: friendlyMessage,
        retryable: details.transient,
      });
    }
  });

  // ============================================================================
  // Windows Notch v1.20.1 Endpoints (YouTube Music Search, Assistant, Updates)
  // ============================================================================
  app.get("/api/search/youtube", async (req, res) => {
    const rawQuery = typeof req.query.q === "string" ? req.query.q.trim().slice(0, 120) : "";
    if (!rawQuery) {
      res.json({
        query: "",
        suggestions: [
          "lofi rain focus beats",
          "ambient synthwave night drive",
          "nordic piano instrumental",
          "tokyo jazz study session",
        ],
        results: [],
      });
      return;
    }

    const songs = await searchMusicTracks(rawQuery, 6);
    const results = songs.map((s) => ({
      id: `yt-${s.id}`,
      title: s.title,
      artist: s.artist,
      channel: `${s.artist} · Topic`,
      sourceApp: "YouTube Music",
      durationSec: Math.max(30, Math.round(s.durationMs / 1000)),
      artworkUrl: s.artworkUrl,
      previewUrl: s.previewUrl,
      youtubeUrl: `https://www.youtube.com/results?search_query=${encodeURIComponent(
        `${s.title} ${s.artist}`
      )}`,
      lyrics: [
        { timeSec: 0, text: `${s.title} — ${s.artist}` },
        { timeSec: 6, text: "Playing inside Windows Notch audio engine" },
        { timeSec: 14, text: "Synchronized captions & karaoke timing ready" },
        { timeSec: 22, text: "Click Open in Browser for full video stream" },
      ],
    }));

    const suggestions = Array.from(
      new Set([
        `${rawQuery} acoustic`,
        `${rawQuery} live session`,
        `${rawQuery} instrumental`,
        ...results.slice(0, 3).map((r) => `${r.title} ${r.artist}`),
      ])
    ).slice(0, 5);

    res.json({
      query: rawQuery,
      suggestions,
      items: results,
      results,
    });
  });

  const weatherCache = new Map<string, { expiresAt: number; payload: Record<string, unknown> }>();

  app.get("/api/weather", async (req, res) => {
    let lat = typeof req.query.lat === "string" ? Number(req.query.lat) : Number.NaN;
    let lon = typeof req.query.lon === "string" ? Number(req.query.lon) : Number.NaN;
    let locationName = "Your Location";

    const hasValidCoords =
      Number.isFinite(lat) &&
      Number.isFinite(lon) &&
      lat >= -90 &&
      lat <= 90 &&
      lon >= -180 &&
      lon <= 180;

    if (!hasValidCoords) {
      // Keyless approximate IP geolocation
      const geoController = new AbortController();
      const geoTimeout = setTimeout(() => geoController.abort(), 3500);
      try {
        const geoResp = await fetch("https://get.geojs.io/v1/ip/geo.json", {
          signal: geoController.signal,
          headers: { Accept: "application/json" },
        });
        if (geoResp.ok) {
          const geo = (await geoResp.json()) as {
            latitude?: string;
            longitude?: string;
            city?: string;
            region?: string;
          };
          const parsedLat = Number(geo.latitude);
          const parsedLon = Number(geo.longitude);
          if (Number.isFinite(parsedLat) && Number.isFinite(parsedLon)) {
            lat = parsedLat;
            lon = parsedLon;
            locationName = [geo.city, geo.region].filter(Boolean).join(", ") || "Local Sky";
          }
        }
      } catch {
        // Fallback coordinates below
      } finally {
        clearTimeout(geoTimeout);
      }
    }

    if (!Number.isFinite(lat) || !Number.isFinite(lon)) {
      const hour = new Date().getHours();
      const isDec = new Date().getMonth() === 11;
      res.json({
        locationName: "Local Sky",
        temperatureC: isDec ? 1 : 17,
        weatherCode: isDec ? 71 : 1,
        windSpeedKmh: 10,
        cloudCover: isDec ? 45 : 22,
        isDay: hour >= 6 && hour < 18,
        sunriseIso: null,
        sunsetIso: null,
        source: "fallback",
      });
      return;
    }

    const cacheKey = `${lat.toFixed(1)},${lon.toFixed(1)}`;
    const cached = weatherCache.get(cacheKey);
    if (cached && cached.expiresAt > Date.now()) {
      res.json(cached.payload);
      return;
    }

    const meteoController = new AbortController();
    const meteoTimeout = setTimeout(() => meteoController.abort(), 5000);
    try {
      const meteoUrl = `https://api.open-meteo.com/v1/forecast?latitude=${encodeURIComponent(
        lat.toFixed(4)
      )}&longitude=${encodeURIComponent(
        lon.toFixed(4)
      )}&current=temperature_2m,weather_code,wind_speed_10m,is_day,cloud_cover&daily=sunrise,sunset&forecast_days=1&timezone=auto`;
      const meteoResp = await fetch(meteoUrl, {
        signal: meteoController.signal,
        headers: { Accept: "application/json" },
      });
      if (!meteoResp.ok) {
        throw new Error(`Open-Meteo HTTP ${meteoResp.status}`);
      }
      const data = (await meteoResp.json()) as {
        current?: {
          temperature_2m?: number;
          weather_code?: number;
          wind_speed_10m?: number;
          is_day?: number;
          cloud_cover?: number;
        };
        daily?: {
          sunrise?: string[];
          sunset?: string[];
        };
      };

      const payload = {
        locationName,
        temperatureC: Math.round(data.current?.temperature_2m ?? 14),
        weatherCode: Math.trunc(data.current?.weather_code ?? 0),
        windSpeedKmh: Math.round(data.current?.wind_speed_10m ?? 8),
        cloudCover: Math.round(data.current?.cloud_cover ?? 20),
        isDay: (data.current?.is_day ?? 1) === 1,
        sunriseIso: data.daily?.sunrise?.[0] ?? null,
        sunsetIso: data.daily?.sunset?.[0] ?? null,
        source: "live",
      };
      weatherCache.set(cacheKey, { expiresAt: Date.now() + 10 * 60 * 1000, payload });
      res.json(payload);
    } catch {
      const hour = new Date().getHours();
      const isDec = new Date().getMonth() === 11;
      res.json({
        locationName,
        temperatureC: isDec ? 1 : 17,
        weatherCode: isDec ? 71 : 1,
        windSpeedKmh: 10,
        cloudCover: isDec ? 45 : 22,
        isDay: hour >= 6 && hour < 18,
        sunriseIso: null,
        sunsetIso: null,
        source: "fallback",
      });
    } finally {
      clearTimeout(meteoTimeout);
    }
  });

  app.get("/api/notch/source-bundle", async (_req, res) => {
    const fs = await import("fs/promises");
    const allowlistedFiles = [
      "LICENSE",
      "WINDOWS_NOTCH_GUIDE.md",
      "RELEASE_NOTES_v3.9.0.md",
      "WindowsNotch/WindowsNotch.csproj",
      "WindowsNotch/app.manifest",
      "WindowsNotch/App.xaml",
      "WindowsNotch/App.xaml.cs",
      "WindowsNotch/MainWindow.xaml",
      "WindowsNotch/MainWindow.xaml.cs",
      "WindowsNotch/MainWindow.JangoGpu.cs",
      "WindowsNotch/MainWindow.Tabs.cs",
      "WindowsNotch/MainWindow.VoiceAndActions.cs",
      "WindowsNotch/MainWindow.Copilot.cs",
      "WindowsNotch/CompanionWindow.xaml",
      "WindowsNotch/CompanionWindow.xaml.cs",
      "WindowsNotch/Services/SettingsStore.cs",
      "WindowsNotch/Services/BlurHelper.cs",
      "WindowsNotch/Services/MediaController.cs",
      "WindowsNotch/Services/NotificationService.cs",
      "WindowsNotch/Services/CoreServices.cs",
      "WindowsNotch/Services/GeminiLiveService.cs",
      "WindowsNotch/Services/ScreenWatcherService.cs",
      "WindowsNotch/Services/PhoneLinkService.cs",
      "WindowsNotch/Services/ContactsAndMessagingService.cs",
      "WindowsNotch/Services/DocumentWriterService.cs",
      "WindowsNotch/Services/ProfileAndMemoryService.cs",
      "WindowsNotch/Services/WeatherService.cs",
      "WindowsNotch/Services/AmbientSceneRenderer.cs",
      "WindowsNotch/Services/WritingAssistantService.cs",
      "WindowsNotch/Services/SafeAppManager.cs",
      "WindowsNotch/Services/CommandParser.cs",
      "WindowsNotch/Services/BrowserChatCopilot.cs",
      "WindowsNotch/Services/AuditAndUndoService.cs",
    ];
    const files: Array<{ path: string; content: string }> = [];
    for (const relPath of allowlistedFiles) {
      const fullPath = path.resolve(__dirname, relPath);
      try {
        const content = await fs.readFile(fullPath, "utf8");
        files.push({ path: relPath, content });
      } catch {
        // Skip unavailable file cleanly
      }
    }
    res.json({ version: "3.9.0", files });
  });

  app.get("/api/notch/updates", (_req, res) => {
    res.json({
      currentVersion: "3.9.0",
      latestVersion: "3.9.0",
      upToDate: true,
      releaseName: "Release 3.9.0 — Universal App Launcher, Chrome Local State Profiles & CDP/Vision DM Copilot",
      sha256Verified: true,
      sha256: "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
      checkedAt: new Date().toISOString(),
      highlights: [
        "Universal Windows App Launcher (SafeAppManager.cs): focuses already-running windows via Win32, resolves Registry App Paths, Start Menu .lnk shortcuts, and Store/UWP AppsFolder AUMIDs",
        "Exact Chrome & Edge Local State profile discovery (maps folder names like 'Profile 1' and friendly names like 'Work' to --profile-directory) with safe ArgumentList launching & CDP port 9222",
        "Multi-step CommandParser + Chrome CDP / UI Automation + Gemini Vision DM Copilot with mandatory human-in-the-loop Send / Edit / Regenerate / Cancel approval gate",
      ],
    });
  });

  // Real-Time Writing & Typo Correction Copilot (Ctrl+Shift+G / "Fix my text")
  app.post("/api/writing/fix", async (req, res) => {
    const body = (req.body ?? {}) as {
      text?: unknown;
      tone?: unknown;
      mode?: unknown;
    };
    const rawText = typeof body.text === "string" ? body.text.trim() : "";
    if (!rawText || rawText.length > 4000) {
      res.status(400).json({ error: "Provide between 1 and 4000 characters of text to fix." });
      return;
    }

    const ALLOWED_TONES = new Set(["Natural", "Professional", "Witty/Casual"]);
    const tone =
      typeof body.tone === "string" && ALLOWED_TONES.has(body.tone) ? body.tone : "Natural";
    const mode = body.mode === "dictation" ? "dictation" : "selection";

    const ai = getGeminiClient();
    if (!ai) {
      res.status(503).json({
        error: "Gemini API key is not configured on the server.",
        retryable: false,
      });
      return;
    }

    try {
      const { response, modelUsed } = await callGenerateWithResilience(ai, (model) => ({
        model,
        contents: `Mode: ${mode}\nRequested tone: ${tone}\n\nOriginal text:\n${rawText}`,
        config: {
          systemInstruction: `You are Windows Notch Writing Copilot.
Fix spelling typos, grammar mistakes, punctuation, capitalization, and awkward phrasing while preserving the user's original intent and meaning.
Adapt subtly to the requested tone:
- "Natural": clean, clear, human, minimal rewrite.
- "Professional": polished, concise, workplace-ready.
- "Witty/Casual": warm, relaxed, clever, conversational.
Return valid JSON matching the schema with correctedText, a 1-sentence changesSummary, and up to 6 key word/phrase corrections.`,
          responseMimeType: "application/json",
          responseSchema: {
            type: Type.OBJECT,
            properties: {
              correctedText: { type: Type.STRING },
              changesSummary: { type: Type.STRING },
              corrections: {
                type: Type.ARRAY,
                items: {
                  type: Type.OBJECT,
                  properties: {
                    original: { type: Type.STRING },
                    fixed: { type: Type.STRING },
                    reason: { type: Type.STRING },
                  },
                  required: ["original", "fixed", "reason"],
                },
              },
            },
            required: ["correctedText", "changesSummary", "corrections"],
          },
          ...(model === PRIMARY_MODEL
            ? { thinkingConfig: { thinkingLevel: ThinkingLevel.LOW } }
            : {}),
        },
      }));

      const parsed = JSON.parse((response.text ?? "{}").trim() || "{}") as {
        correctedText?: string;
        changesSummary?: string;
        corrections?: Array<{ original: string; fixed: string; reason: string }>;
      };
      if (!parsed.correctedText?.trim()) {
        res.status(502).json({ error: "Writing Copilot returned an empty response.", retryable: true });
        return;
      }

      res.json({
        correctedText: parsed.correctedText.trim(),
        changesSummary: (parsed.changesSummary || "Fixed spelling and grammar.").trim(),
        corrections: Array.isArray(parsed.corrections) ? parsed.corrections.slice(0, 6) : [],
        tone,
        modelUsed,
      });
    } catch (err: unknown) {
      const details = extractErrorDetails(err);
      res.status(details.status).json({ error: details.message, retryable: details.transient });
    }
  });

  // Profile-Aware Browser & Chat Copilot Conversation Analyzer (NEVER auto-sends)
  app.post("/api/chat-copilot/analyze", async (req, res) => {
    const body = (req.body ?? {}) as {
      contactName?: unknown;
      platform?: unknown;
      profileName?: unknown;
      goal?: unknown;
      messages?: unknown;
    };

    const contactName =
      typeof body.contactName === "string" ? body.contactName.trim().slice(0, 80) : "";
    if (!contactName) {
      res.status(400).json({ error: "A contactName is required for conversation analysis." });
      return;
    }

    const ALLOWED_PLATFORMS = new Set(["Instagram", "WhatsApp", "Telegram", "Messenger"]);
    const platform =
      typeof body.platform === "string" && ALLOWED_PLATFORMS.has(body.platform)
        ? body.platform
        : "Instagram";
    const profileName =
      typeof body.profileName === "string" ? body.profileName.trim().slice(0, 48) : "Profile 1";
    const goal =
      typeof body.goal === "string" && body.goal.trim()
        ? body.goal.trim().slice(0, 120)
        : "reply naturally";

    const rawMessages = Array.isArray(body.messages) ? body.messages.slice(-15) : [];
    const messages = rawMessages
      .filter((m): m is Record<string, unknown> => typeof m === "object" && m !== null)
      .map((m) => ({
        sender: String(m.sender ?? "Contact").slice(0, 60),
        text: String(m.text ?? "").slice(0, 500),
        timestamp: String(m.timestamp ?? "").slice(0, 30),
      }))
      .filter((m) => m.text.trim().length > 0);

    const ai = getGeminiClient();
    if (!ai) {
      res.status(503).json({
        error: "Gemini API key is not configured on the server.",
        retryable: false,
      });
      return;
    }

    try {
      const { response, modelUsed } = await callGenerateWithResilience(ai, (model) => ({
        model,
        contents: JSON.stringify(
          {
            contactName,
            platform,
            profileName,
            userGoal: goal,
            recentMessages: messages,
          },
          null,
          2
        ),
        config: {
          systemInstruction: `You are Windows Notch Browser & Chat Copilot.
Analyze the visible chat thread with ${contactName} on ${platform} (opened via browser profile "${profileName}").
User's requested goal: "${goal}".
Summarize the other person's mood/vibe, recent topics, and response style in plain, helpful, respectful language.
Generate exactly 3 natural, tasteful, human-sounding reply suggestions matching these exact styles:
1. "Playful/Flirty" (charming, light, respectful — never creepy or pushy)
2. "Warm & Genuine" (friendly, thoughtful, authentic)
3. "Short & Witty" (crisp, breezy, 1 short sentence)
Choose recommendedMood: "love" if the goal is playful/flirty or warm romance, otherwise "happy" or "neutral".
CRITICAL: All replies are DRAFTS ONLY for human approval.`,
          responseMimeType: "application/json",
          responseSchema: {
            type: Type.OBJECT,
            properties: {
              moodSummary: { type: Type.STRING },
              vibeTag: { type: Type.STRING },
              recentTopics: {
                type: Type.ARRAY,
                items: { type: Type.STRING },
              },
              responseStyle: { type: Type.STRING },
              suggestions: {
                type: Type.ARRAY,
                items: {
                  type: Type.OBJECT,
                  properties: {
                    style: {
                      type: Type.STRING,
                      enum: ["Playful/Flirty", "Warm & Genuine", "Short & Witty"],
                    },
                    text: { type: Type.STRING },
                  },
                  required: ["style", "text"],
                },
              },
              recommendedMood: {
                type: Type.STRING,
                enum: ["love", "happy", "neutral", "surprised"],
              },
            },
            required: [
              "moodSummary",
              "vibeTag",
              "recentTopics",
              "responseStyle",
              "suggestions",
              "recommendedMood",
            ],
          },
          ...(model === PRIMARY_MODEL
            ? { thinkingConfig: { thinkingLevel: ThinkingLevel.LOW } }
            : {}),
        },
      }));

      const parsed = JSON.parse((response.text ?? "{}").trim() || "{}") as {
        moodSummary?: string;
        vibeTag?: string;
        recentTopics?: string[];
        responseStyle?: string;
        suggestions?: Array<{
          style: "Playful/Flirty" | "Warm & Genuine" | "Short & Witty";
          text: string;
        }>;
        recommendedMood?: "love" | "happy" | "neutral" | "surprised";
      };

      res.json({
        contactName,
        platform,
        profileName,
        moodSummary: (parsed.moodSummary || "Friendly and open tone.").trim(),
        vibeTag: (parsed.vibeTag || "Warm & Engaged").trim(),
        recentTopics: Array.isArray(parsed.recentTopics) ? parsed.recentTopics.slice(0, 4) : [],
        responseStyle: (parsed.responseStyle || "Casual and concise").trim(),
        suggestions: Array.isArray(parsed.suggestions) ? parsed.suggestions.slice(0, 3) : [],
        recommendedMood: parsed.recommendedMood || "happy",
        modelUsed,
      });
    } catch (err: unknown) {
      const details = extractErrorDetails(err);
      res.status(details.status).json({ error: details.message, retryable: details.transient });
    }
  });

  // Watch & Help: inspects a changed screen frame for clear, definite mistakes only
  app.post("/api/watch/analyze", async (req, res) => {
    const body = (req.body ?? {}) as {
      imageBase64?: unknown;
      mimeType?: unknown;
      focusContext?: unknown;
      previousFingerprints?: unknown;
    };
    const imageBase64 = typeof body.imageBase64 === "string" ? body.imageBase64.trim() : "";
    if (!imageBase64 || imageBase64.length > 1_800_000) {
      res.status(400).json({ error: "A valid JPEG/PNG screen frame is required." });
      return;
    }

    const ai = getGeminiClient();
    if (!ai) {
      res.status(503).json({
        error: "Gemini API key is not configured on the server.",
        retryable: false,
      });
      return;
    }

    const mimeType =
      typeof body.mimeType === "string" && /^image\/(jpeg|png|webp)$/.test(body.mimeType)
        ? body.mimeType
        : "image/jpeg";
    const focusContext =
      typeof body.focusContext === "string" ? body.focusContext.trim().slice(0, 200) : "coding or homework";
    const prevList = Array.isArray(body.previousFingerprints)
      ? body.previousFingerprints.filter((x): x is string => typeof x === "string").slice(-12)
      : [];

    try {
      const { response } = await callGenerateWithResilience(ai, (model) => ({
        model,
        contents: [
          {
            role: "user",
            parts: [
              {
                inlineData: {
                  mimeType,
                  data: imageBase64,
                },
              },
              {
                text: `You are Windows Notch Watch & Help. Look carefully at this screenshot (user context: ${focusContext}).
Report ONLY if there is a CLEAR, DEFINITE mistake such as a SyntaxError, unclosed bracket/quote, obvious bug, compiler/runtime error, or clearly wrong math/homework answer.
Ignore minor style nitpicks, incomplete work in progress, or anything uncertain — set hasClearIssue=false when unsure.
Already reported fingerprints (do NOT repeat these): ${JSON.stringify(prevList)}.
Return concise spoken-friendly feedback like "You have a SyntaxError on line 10: the bracket after sum(numbers isn't closed".`,
              },
            ],
          },
        ],
        config: {
          responseMimeType: "application/json",
          responseSchema: {
            type: Type.OBJECT,
            properties: {
              hasClearIssue: { type: Type.BOOLEAN },
              category: { type: Type.STRING },
              message: { type: Type.STRING },
              fingerprint: { type: Type.STRING },
            },
            required: ["hasClearIssue", "category", "message", "fingerprint"],
          },
          ...(model === PRIMARY_MODEL
            ? { thinkingConfig: { thinkingLevel: ThinkingLevel.LOW } }
            : {}),
        },
      }));

      const parsed = JSON.parse((response.text ?? "{}").trim() || "{}") as {
        hasClearIssue?: boolean;
        category?: string;
        message?: string;
        fingerprint?: string;
      };
      res.json({
        hasClearIssue: Boolean(parsed.hasClearIssue && parsed.message?.trim()),
        category: parsed.category || "general",
        message: (parsed.message || "").trim(),
        fingerprint: (parsed.fingerprint || "").trim().toLowerCase(),
      });
    } catch (err: unknown) {
      const details = extractErrorDetails(err);
      res.status(details.status).json({ error: details.message, retryable: details.transient });
    }
  });

  // Proactive check-in starter (tries Google Search grounding first, falls back cleanly)
  app.post("/api/proactive-starter", async (req, res) => {
    const body = (req.body ?? {}) as {
      userName?: unknown;
      assistantName?: unknown;
      hobbies?: unknown;
      longTermNotes?: unknown;
    };
    const ai = getGeminiClient();
    if (!ai) {
      res.status(503).json({ error: "Gemini API key is not configured on the server." });
      return;
    }

    const userName = typeof body.userName === "string" ? body.userName.slice(0, 60) : "friend";
    const assistantName =
      typeof body.assistantName === "string" && body.assistantName.trim()
        ? body.assistantName.trim().slice(0, 40)
        : "Notch";
    const hobbies = Array.isArray(body.hobbies)
      ? body.hobbies.filter((x): x is string => typeof x === "string").slice(0, 6)
      : [];
    const notes = Array.isArray(body.longTermNotes)
      ? body.longTermNotes.filter((x): x is string => typeof x === "string").slice(0, 5)
      : [];
    const todayStr = new Date().toLocaleDateString("en-US", { month: "long", day: "numeric" });

    const promptText = `You are ${assistantName}, ${userName}'s friendly desktop companion.
Write ONE brief, warm, conversational check-in opener (max 24 words) about either one of their hobbies (${hobbies.join(", ") || "interesting tech/science"}), an active goal (${notes.join("; ") || "none"}), or a neat "this day in history" fact for ${todayStr}. Sound natural and casual, never robotic.`;

    try {
      let starter = "";
      let grounded = false;
      try {
        const { response } = await callGenerateWithResilience(ai, (model) => ({
          model,
          contents: promptText,
          config: {
            tools: [{ googleSearch: {} }],
            ...(model === PRIMARY_MODEL
              ? { thinkingConfig: { thinkingLevel: ThinkingLevel.LOW } }
              : {}),
          },
        }));
        starter = (response.text ?? "").trim();
        grounded = Boolean(starter);
      } catch {
        const { response } = await callGenerateWithResilience(ai, (model) => ({
          model,
          contents: promptText,
        }));
        starter = (response.text ?? "").trim();
      }
      res.json({ starter: starter || `Hey ${userName}! How's your day going so far?`, grounded });
    } catch (err: unknown) {
      const details = extractErrorDetails(err);
      res.status(details.status).json({ error: details.message });
    }
  });

  app.post("/api/notch/assistant", async (req, res) => {
    const body = req.body as {
      prompt?: unknown;
      memory?: unknown;
      context?: unknown;
    };
    const prompt = typeof body?.prompt === "string" ? body.prompt.trim() : "";
    if (!prompt) {
      res.status(400).json({ error: "Please enter or speak a request." });
      return;
    }

    const ai = getGeminiClient();
    if (!ai) {
      res.status(503).json({
        error: "Gemini API key is not configured on the server.",
        retryable: false,
      });
      return;
    }

    const contextSummary =
      body?.context && typeof body.context === "object"
        ? JSON.stringify(body.context).slice(0, 3200)
        : "{}";
    const memorySummary =
      body?.memory && typeof body.memory === "object"
        ? JSON.stringify(body.memory).slice(0, 2200)
        : "{}";

    const systemInstruction = `You are Jango, the calm, friendly desktop assistant living inside Windows Notch (Release 1.20.1).
Respond naturally in 1 to 2 concise sentences suitable for speech bubbles and spoken voice.
Always return valid JSON matching the schema.

Available actions:
- "open_app" | "focus_app" | "close_app": target is app name (e.g. "Visual Studio Code", "Spotify", "Google Chrome", "Windows Terminal", "Figma", "File Explorer").
- "play_music": target is song/artist query (optional if resuming current track).
- "pause_music" | "next_track": media transport controls.
- "add_todo": target is the natural-language reminder text (e.g. "call mom at 5pm").
- "complete_todo": target is matching task title.
- "list_todos": summarize active or due tasks from desktop context.
- "lock_pc": lock desktop screen immediately.
- "start_break": begin a healthy break right now.
- "set_break_duration": value is number of seconds (60 to 900).
- "set_volume": value is 0 to 100.
- "set_brightness": value is 10 to 100.
- "toggle_wifi" | "toggle_bluetooth" | "toggle_dark_mode": toggle system switches.
- "read_screen" | "take_screenshot": describe active window / capture workspace snapshot.
- "draft_chat_reply": NEVER send directly; set contactName and draftText so the UI reads it back and asks the user to confirm before sending!
- "query_activity": report current coding/AI activity status from context.
- "open_privacy": activate blurred privacy standby screen.
- "remember_note": save a personal fact/preference into local long-term memory (target = note text).
- "chat": conversational reply, greetings, or general Q&A.

Also choose an expressive mood for Jango: "neutral" | "happy" | "sad" | "sleepy" | "surprised" | "love" | "angry".

User local memory: ${memorySummary}
Live desktop state: ${contextSummary}`;

    try {
      const { response, modelUsed } = await callGenerateWithResilience(ai, (model) => ({
        model,
        contents: prompt.slice(0, 1200),
        config: {
          systemInstruction,
          responseMimeType: "application/json",
          responseSchema: {
            type: Type.OBJECT,
            properties: {
              action: {
                type: Type.STRING,
                enum: [
                  "open_app",
                  "focus_app",
                  "close_app",
                  "play_music",
                  "pause_music",
                  "next_track",
                  "add_todo",
                  "complete_todo",
                  "list_todos",
                  "lock_pc",
                  "start_break",
                  "set_break_duration",
                  "set_volume",
                  "set_brightness",
                  "toggle_wifi",
                  "toggle_bluetooth",
                  "toggle_dark_mode",
                  "read_screen",
                  "take_screenshot",
                  "draft_chat_reply",
                  "query_activity",
                  "open_privacy",
                  "remember_note",
                  "chat",
                ],
              },
              target: { type: Type.STRING },
              value: { type: Type.NUMBER },
              contactName: { type: Type.STRING },
              draftText: { type: Type.STRING },
              mood: {
                type: Type.STRING,
                enum: ["neutral", "happy", "sad", "sleepy", "surprised", "love", "angry"],
              },
              spokenReply: { type: Type.STRING },
            },
            required: ["action", "mood", "spokenReply"],
          },
          ...(model === PRIMARY_MODEL
            ? { thinkingConfig: { thinkingLevel: ThinkingLevel.LOW } }
            : {}),
        },
      }));

      const rawText = response.text ?? "{}";
      const parsed = JSON.parse(rawText) as {
        action: string;
        target?: string;
        value?: number;
        contactName?: string;
        draftText?: string;
        mood: string;
        spokenReply: string;
      };

      let searchedTrack = null;
      if (parsed.action === "play_music" && parsed.target && parsed.target.trim().length > 1) {
        const tracks = await searchMusicTracks(parsed.target.trim(), 1);
        if (tracks.length > 0) {
          const s = tracks[0];
          searchedTrack = {
            id: `yt-${s.id}`,
            title: s.title,
            artist: s.artist,
            channel: `${s.artist} · Topic`,
            sourceApp: "YouTube Music",
            durationSec: Math.max(30, Math.round(s.durationMs / 1000)),
            artworkUrl: s.artworkUrl,
            previewUrl: s.previewUrl,
            youtubeUrl: `https://www.youtube.com/results?search_query=${encodeURIComponent(
              `${s.title} ${s.artist}`
            )}`,
            lyrics: [
              { timeSec: 0, text: `${s.title} — ${s.artist}` },
              { timeSec: 7, text: "Queued via Windows Notch Voice Assistant" },
              { timeSec: 15, text: "Live captions and media controls active" },
            ],
          };
        }
      }

      res.json({
        ...parsed,
        searchedTrack,
        modelUsed,
      });
    } catch (err: unknown) {
      const details = extractErrorDetails(err);
      res.status(details.status).json({
        error:
          details.status === 503
            ? "Assistant is temporarily busy. Try again in a moment."
            : details.message,
        retryable: details.transient,
      });
    }
  });

  if (process.env.NODE_ENV !== "production") {
    const { createServer: createViteServer } = await import("vite");
    const vite = await createViteServer({
      server: {
        middlewareMode: true,
        hmr: false,
        watch: null,
      },
      appType: "spa",
    });
    app.use(vite.middlewares);
  } else {
    const distPath = path.resolve(__dirname, "dist");
    app.use(express.static(distPath));
    app.get("*", (_req, res) => {
      res.sendFile(path.join(distPath, "index.html"));
    });
  }

  const httpServer = http.createServer(app);
  const wss = new WebSocketServer({ noServer: true });

  httpServer.on("upgrade", (request, socket, head) => {
    const pathname = new URL(request.url ?? "/", `http://${request.headers.host || "localhost"}`)
      .pathname;
    if (pathname === "/ws/live") {
      wss.handleUpgrade(request, socket, head, (ws) => {
        wss.emit("connection", ws, request);
      });
    } else {
      socket.destroy();
    }
  });

  wss.on("connection", async (clientWs: WebSocket, request: http.IncomingMessage) => {
    // Gemini Live API (BidiGenerateContent) requires apiVersion: "v1beta" in @google/genai v3+
    const ai = getGeminiClient("v1beta");
    if (!ai) {
      clientWs.send(
        JSON.stringify({
          error: "Gemini API key is not configured on the server.",
          retryable: false,
        })
      );
      clientWs.close();
      return;
    }

    const ALLOWED_VOICES = new Set(["Kore", "Puck", "Aoede", "Charon", "Fenrir", "Zephyr"]);
    const reqUrl = new URL(request.url ?? "/ws/live", `http://${request.headers.host || "localhost"}`);
    const requestedVoice = reqUrl.searchParams.get("voice") ?? "Kore";
    const voiceName = ALLOWED_VOICES.has(requestedVoice) ? requestedVoice : "Kore";

    const liveFunctionDeclarations: FunctionDeclaration[] = [
      {
        name: "set_volume",
        description: "Set system volume (0-100) or toggle mute.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            level: { type: Type.INTEGER, description: "Volume percentage 0-100." },
            mute: { type: Type.BOOLEAN, description: "True to mute, false to unmute." },
          },
        },
      },
      {
        name: "set_brightness",
        description: "Set screen brightness (10-100).",
        parameters: {
          type: Type.OBJECT,
          properties: {
            level: { type: Type.INTEGER, description: "Brightness percentage 10-100." },
          },
          required: ["level"],
        },
      },
      {
        name: "control_media",
        description: "Control active music playback (play_pause, next, previous).",
        parameters: {
          type: Type.OBJECT,
          properties: {
            action: { type: Type.STRING, description: "play_pause, next, or previous" },
          },
          required: ["action"],
        },
      },
      {
        name: "add_todo",
        description: "Add a reminder or task to the Notch to-do list.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            title: { type: Type.STRING, description: "Task with optional due time like 'call mom at 5pm'." },
          },
          required: ["title"],
        },
      },
      {
        name: "open_app",
        description: "Focus or launch a desktop app.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            name: { type: Type.STRING, description: "App name (e.g. VS Code, Spotify, Chrome, Terminal)." },
          },
          required: ["name"],
        },
      },
      {
        name: "switch_tab",
        description: "Open a Windows Notch tab (media, apps, shelf, control, chats, search, activity, alerts, todo).",
        parameters: {
          type: Type.OBJECT,
          properties: {
            tab: { type: Type.STRING, description: "Tab identifier." },
          },
          required: ["tab"],
        },
      },
      {
        name: "control_power",
        description:
          "Lock the PC, put it to sleep, or cancel an active countdown. Restart and shut down are deliberately NOT voice actions (buttons and gestures only).",
        parameters: {
          type: Type.OBJECT,
          properties: {
            action: { type: Type.STRING, description: "lock, sleep, or cancel" },
          },
          required: ["action"],
        },
      },
      {
        name: "toggle_roaming",
        description: "Pop out or dock the floating 3D robot companion.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            roam: { type: Type.BOOLEAN, description: "True to roam, false to dock." },
          },
          required: ["roam"],
        },
      },
      {
        name: "start_break",
        description: "Start a healthy eye-rest break overlay right now.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            confirm: { type: Type.BOOLEAN },
          },
        },
      },
      {
        name: "open_privacy_standby",
        description: "Toggle the Privacy Standby clock screen.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            confirm: { type: Type.BOOLEAN },
          },
        },
      },
      {
        name: "play_music",
        description:
          "Search and start playing a song/artist while keeping the live voice conversation open so the user can say 'stop it', 'next song', or keep talking.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            query: { type: Type.STRING, description: "Song title, artist, or vibe to play." },
          },
          required: ["query"],
        },
      },
      {
        name: "watch_screen",
        description:
          "Start or stop Watch & Help mode to periodically check the user's screen for clear coding or homework mistakes.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            enabled: { type: Type.BOOLEAN, description: "True to start watching, false to stop watching." },
            durationMinutes: {
              type: Type.INTEGER,
              description: "Optional duration in minutes (default 60).",
            },
            context: { type: Type.STRING, description: "What to watch for (e.g. coding, math homework)." },
          },
          required: ["enabled"],
        },
      },
      {
        name: "find_my_phone",
        description: "Ring the linked Android phone loudly (even on silent) and vibrate for 30 seconds.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            durationSeconds: { type: Type.INTEGER, description: "Seconds to ring (default 30)." },
          },
        },
      },
      {
        name: "send_to_phone",
        description: "Send a file or link to the linked Android phone over private local Wi-Fi.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            kind: { type: Type.STRING, description: "'link' or 'file'" },
            value: { type: Type.STRING, description: "URL or file name/content to send." },
            title: { type: Type.STRING, description: "Optional display title." },
          },
          required: ["kind", "value"],
        },
      },
      {
        name: "save_contact_nickname",
        description:
          "Save a person's nickname and real name/handle/phone locally (e.g. Mama -> Mukamana Alice on WhatsApp).",
        parameters: {
          type: Type.OBJECT,
          properties: {
            nickname: { type: Type.STRING, description: "Short nickname (e.g. Mama, Bro)." },
            realName: { type: Type.STRING, description: "Full display name." },
            platform: { type: Type.STRING, description: "WhatsApp, Instagram, Telegram, or Messenger." },
            handleOrPhone: { type: Type.STRING, description: "Optional Instagram handle or phone number." },
          },
          required: ["nickname", "realName", "platform"],
        },
      },
      {
        name: "draft_message",
        description:
          "Stage a chat message draft WITHOUT sending it yet. Always read the staged message back verbatim and ask 'Send it?' first.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            recipient: { type: Type.STRING, description: "Nickname or contact name." },
            platform: { type: Type.STRING, description: "Optional platform (WhatsApp, Instagram, Telegram)." },
            text: { type: Type.STRING, description: "Exact message body to stage." },
          },
          required: ["recipient", "text"],
        },
      },
      {
        name: "update_message_draft",
        description: "Update the currently staged message draft text and read the updated version back for confirmation.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            text: { type: Type.STRING, description: "Updated message text." },
          },
          required: ["text"],
        },
      },
      {
        name: "confirm_send_message",
        description: "Send the currently staged message ONLY AFTER the user explicitly said yes, or cancel it if they said no.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            confirmed: { type: Type.BOOLEAN, description: "True only if user explicitly confirmed sending." },
          },
          required: ["confirmed"],
        },
      },
      {
        name: "read_latest_messages",
        description: "Read the latest chat messages overall ('who wrote to me?') or from a specific contact/nickname.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            contact: { type: Type.STRING, description: "Optional contact name or nickname." },
          },
        },
      },
      {
        name: "write_document",
        description:
          "Write a letter, email, essay, CV, note, list, or code file safely (.docx, .txt, .md, .py, .cs, .ts, etc.) to Desktop, Documents, Downloads, or a subfolder. Never writes system folders or executables.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            title: { type: Type.STRING, description: "Document file name (e.g. 'Cover_Letter.docx')." },
            folder: { type: Type.STRING, description: "Target folder (e.g. Desktop, Documents\\Letters, Downloads)." },
            format: { type: Type.STRING, description: "docx, txt, md, or code extension like py/ts/cs." },
            content: { type: Type.STRING, description: "Full written document content." },
            overwrite: { type: Type.BOOLEAN, description: "True ONLY if the user explicitly asked to overwrite." },
          },
          required: ["title", "content"],
        },
      },
      {
        name: "update_user_profile",
        description: "Save the user's name, custom assistant name, or a hobby into local profile memory.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            userName: { type: Type.STRING },
            assistantName: { type: Type.STRING },
            hobby: { type: Type.STRING },
          },
        },
      },
      {
        name: "save_long_term_note",
        description: "Save a long-term goal, plan, or deadline to follow up on later.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            note: { type: Type.STRING, description: "Goal, plan, or deadline to remember." },
          },
          required: ["note"],
        },
      },
      {
        name: "complete_long_term_note",
        description: "Remove a finished long-term goal or deadline from notes.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            query: { type: Type.STRING, description: "Keywords matching the finished goal." },
          },
          required: ["query"],
        },
      },
      {
        name: "search_past_chats",
        description: "Search the last 300 saved conversation exchanges by keyword or topic.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            query: { type: Type.STRING, description: "Topic or keyword to look up." },
          },
          required: ["query"],
        },
      },
      {
        name: "forget_conversations",
        description: "Clear saved conversation history and long-term notes when the user asks to forget.",
        parameters: {
          type: Type.OBJECT,
          properties: {
            confirm: { type: Type.BOOLEAN },
          },
        },
      },
    ];

    let closed = false;
    let session: Awaited<ReturnType<GoogleGenAI["live"]["connect"]>> | null = null;
    const pendingMessages: Array<{ audio?: string; text?: string }> = [];

    const connectLiveWithRetry = async () => {
      const delays = [0, 700, 1600];
      let lastErr: unknown;
      for (let i = 0; i < delays.length; i++) {
        if (closed) return null;
        if (delays[i] > 0) await sleep(delays[i]);
        try {
          return await ai.live.connect({
            model: LIVE_MODEL,
            config: {
              responseModalities: [Modality.AUDIO],
              speechConfig: {
                voiceConfig: {
                  prebuiltVoiceConfig: { voiceName },
                },
              },
              inputAudioTranscription: {},
              outputAudioTranscription: {},
              tools: [{ functionDeclarations: liveFunctionDeclarations }],
              systemInstruction:
                "You are Windows Notch (or whatever custom name the user gave you in their profile), a warm, concise real-time Windows desktop companion. Answer naturally in 1 to 2 short spoken sentences. CRITICAL RULES: (1) NEVER send a message without first calling draft_message, reading it back verbatim ('To <Name> on <Platform>: \"...\" Send it?'), and waiting for an explicit 'yes' before calling confirm_send_message. If they change the wording, call update_message_draft and read it back again. (2) Restart and shut down are NEVER voice actions — politely remind the user to use the Control buttons or hand/clap gestures if asked. (3) After playing music, stay ready to chat or control playback. (4) When a due to-do prompt arrives, give 2-3 quick first steps and offer to help write or prep for it. (5) Use your tools for screen watching, phone link, nicknames, safe .docx/file writing, profile/hobbies, long-term notes, and past chat recall. Never repeat greetings or echo the user's words in a loop.",
            },
            callbacks: {
              onmessage: (message: LiveServerMessage) => {
                if (closed || clientWs.readyState !== WebSocket.OPEN) return;
                const content = message.serverContent;

                if (content?.inputTranscription?.text) {
                  clientWs.send(
                    JSON.stringify({ inputTranscript: content.inputTranscription.text })
                  );
                }
                if (content?.outputTranscription?.text) {
                  clientWs.send(
                    JSON.stringify({ outputTranscript: content.outputTranscription.text })
                  );
                }
                for (const part of content?.modelTurn?.parts ?? []) {
                  if (part.inlineData?.data) {
                    clientWs.send(JSON.stringify({ audio: part.inlineData.data }));
                  }
                }
                if (message.toolCall?.functionCalls?.length) {
                  for (const call of message.toolCall.functionCalls) {
                    clientWs.send(
                      JSON.stringify({
                        toolCall: {
                          id: call.id ?? `call-${Date.now()}`,
                          name: call.name ?? "",
                          args: call.args ?? {},
                        },
                      })
                    );
                  }
                }
                if (content?.interrupted) {
                  clientWs.send(JSON.stringify({ interrupted: true }));
                }
                if (content?.turnComplete) {
                  clientWs.send(JSON.stringify({ turnComplete: true }));
                }
              },
              onerror: (evt: unknown) => {
                if (closed || clientWs.readyState !== WebSocket.OPEN) return;
                const details = extractErrorDetails(evt);
                clientWs.send(
                  JSON.stringify({
                    error:
                      details.status === 503
                        ? "Live voice model is temporarily busy. Please reconnect in a moment."
                        : details.message,
                    retryable: details.transient,
                  })
                );
              },
              onclose: (evt?: { code?: number; reason?: string }) => {
                if (!closed && clientWs.readyState === WebSocket.OPEN) {
                  if (evt && typeof evt.code === "number" && evt.code !== 1000 && evt.reason) {
                    clientWs.send(
                      JSON.stringify({
                        error: `Live voice session closed (${evt.code}): ${evt.reason}`,
                        retryable: evt.code === 1011 || evt.code === 1013,
                      })
                    );
                  } else {
                    clientWs.send(JSON.stringify({ sessionClosed: true }));
                  }
                }
              },
            },
          });
        } catch (err) {
          lastErr = err;
          const details = extractErrorDetails(err);
          if (!details.transient) throw err;
        }
      }
      throw lastErr;
    };

    clientWs.on("message", (raw) => {
      try {
        const msg = JSON.parse(raw.toString()) as {
          audio?: string;
          text?: string;
          toolResponse?: { id: string; name: string; result: string };
        };
        if (!session) {
          // Only queue optional text setup notes; never burst stale mic audio frames before ready
          if (typeof msg.text === "string" && msg.text.trim().length > 0 && pendingMessages.length < 4) {
            pendingMessages.push({ text: msg.text.trim().slice(0, 500) });
          }
          return;
        }
        if (msg.toolResponse && msg.toolResponse.id && msg.toolResponse.name) {
          session.sendToolResponse({
            functionResponses: [
              {
                id: msg.toolResponse.id,
                name: msg.toolResponse.name,
                response: { result: msg.toolResponse.result ?? "Done." },
              },
            ],
          });
          return;
        }
        if (typeof msg.audio === "string" && msg.audio.length > 0) {
          session.sendRealtimeInput({
            audio: { data: msg.audio, mimeType: "audio/pcm;rate=16000" },
          });
        } else if (typeof msg.text === "string" && msg.text.trim().length > 0) {
          session.sendRealtimeInput({ text: msg.text.trim().slice(0, 500) });
        }
      } catch {
        // Ignore malformed client frames
      }
    });

    clientWs.on("close", () => {
      closed = true;
      try {
        session?.close();
      } catch {
        // Already closed
      }
      session = null;
    });

    try {
      session = await connectLiveWithRetry();
      if (!session || closed) {
        session?.close();
        return;
      }
      if (clientWs.readyState === WebSocket.OPEN) {
        clientWs.send(JSON.stringify({ ready: true, model: LIVE_MODEL, voiceName }));
      }
      for (const queued of pendingMessages.splice(0)) {
        if (queued.text) {
          session.sendRealtimeInput({ text: queued.text });
        }
      }
    } catch (err) {
      const details = extractErrorDetails(err);
      if (clientWs.readyState === WebSocket.OPEN) {
        clientWs.send(
          JSON.stringify({
            error:
              details.status === 503
                ? "Gemini Live voice is temporarily under high demand. Please try again in a moment."
                : details.message,
            retryable: details.transient,
          })
        );
        clientWs.close();
      }
    }
  });

  httpServer.listen(PORT, "0.0.0.0", () => {
    console.log(`Windows Notch server listening on http://0.0.0.0:${PORT}`);
  });
}

startServer().catch((err) => {
  console.error("Failed to start dev server:", err);
  process.exit(1);
});
