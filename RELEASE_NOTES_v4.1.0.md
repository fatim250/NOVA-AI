# NOVA-AI v4.1.0 — Phase 3 Release Notes

**Release Date:** December 2026  
**Upgrade From:** v3.9.0 (Phase 1 & Phase 2 Autonomous Execution) → **v4.1.0 (Phase 3 Context Intelligence)**  
**Target Desktop Targets:** `WindowsNotch` (`WindowsNotch.exe`, .NET 8 WPF x64) & `WindowsNotchPro` (`NOVA.exe`, .NET 8 WPF x64) + React/Vite Web Simulator.

---

## What's New in NOVA-AI 4.1.0

### 1. Privacy-Controlled Context Intelligence & 3 Explicit Operating Modes
- **Private Mode (Default):** Zero screen capture, zero notification reading, zero background window observation. Explicit user input only.
- **Context Mode:** Ephemeral screen understanding only when you explicitly select a window/screen and start capture. Displays a live capture indicator with an immediate **Stop Capture** control and never writes screenshots to disk.
- **Assistant Mode:** Combines authorized window context, approved long-term memory, active autonomy task progress, and individually toggleable notification previews.
- **Honest Source Boundaries:** NOVA never fabricates private messages or pretends to read inaccessible apps; when a source is not authorized or connected, NOVA clearly explains the limitation and offers user-controlled alternatives (pasting text, uploading a one-time screenshot, or selecting a window in Context Mode).

### 2. 6-Category Structured Long-Term Memory
Extended existing `ProfileAndMemoryService` (`WindowsNotch`), added `NovaContextIntelligenceService` (`WindowsNotchPro`), and unified `StructuredMemoryManager` (Web Simulator):
1. **User-Approved Preferences** (`preferences`)
2. **Frequent Workflows** (`workflows`)
3. **Projects & Ongoing Work** (`projects`)
4. **Completed Tasks** (`completed_tasks`)
5. **Approved Reference Info** (`reference`)
6. **Temporary Context** (`temp_context`, short-TTL auto-expiring)

- Full user inspection, inline edit/correction, single-entry deletion, category clearing, and configurable retention (7–365 days).
- Strict privacy guard: private screen captures and private DMs are never auto-promoted to permanent memory without explicit user approval.
- Approved memory hints feed directly into `NovaAutonomyEngine` planning and execution.

### 3. Multi-Model AI Provider Architecture with Automatic Fallback
Supported across `WindowsNotch` (`NovaPhase3IntelligenceService`), `WindowsNotchPro` (`AiBrainService`), `server.ts`, and the Unified Workspace:
- **Google Gemini** (`gemini-4-hydrogen`, `gemini-3.5-flash-lite`)
- **OpenAI** (`gpt-4o-mini`, `gpt-4.1-mini`, `gpt-4.1`)
- **Anthropic Claude** (`claude-3-5-haiku-latest`, `claude-3-7-sonnet-latest`)
- **DeepSeek** (`deepseek-chat`, `deepseek-reasoner`)
- **OpenRouter** (`google/gemini-2.5-flash`, `anthropic/claude-3.5-haiku`, `openai/gpt-4o-mini`)
- **Ollama (Optional Local)** (`llama3.2:3b`, `qwen2.5:3b`, `phi3:mini` — loopback-only `127.0.0.1`/`localhost`)

Includes connection testing, latency tracking, automatic fallback routing on primary error, secret redaction in logs/history, Windows DPAPI credential storage in WPF builds, and server-side `process.env` secrets in Web builds.

### 4. Authorized Message Intelligence & Mandatory Send Approval Gate
- Provider-independent messaging layer supporting official APIs (e.g. Instagram Business/Creator Graph API), authorized notification previews, and user-shared text/screenshots.
- Summarizes messages, detects topic & tone, suggests tailored replies, rewrites professionally, and translates.
- Sending always drafts first, displays exact recipient + message text, binds approval to a canonical SHA-256 hash, and immediately invalidates approval if either the recipient or message body changes.

### 5. Rate-Limited Proactive Assistance, Scheduled Tasks & Document Understanding
- **Proactive Assistance Engine:** Surfaces overdue reminders, interrupted resumable workflows, repeated-workflow scheduling suggestions, and shared-document highlights — strictly rate-limited (quiet hours + configurable daily cap) and strictly separated from actions (never auto-executes sends, deletes, or financial actions).
- **Scheduled Tasks:** One-time, daily, weekday, and weekly tasks integrated with `NovaAutonomyEngine` and execution history.
- **Ephemeral Document & Image Understanding:** Analyze user-selected text/code files, screenshots, charts, and receipts in memory only with zero permanent disk storage.
- **Unified Workspace & Optional Floating Assistant:** Clean dark-slate workspace drawer plus toggleable compact floating assistant panel integrated with (never replacing) the Dynamic Island notch.

---

## Preserved Phase 1 & Phase 2 Capabilities
All existing NOVA / Windows Notch capabilities remain intact:
- Smoked-glass Dynamic Island pill with 9 tabs, live media & karaoke lyrics, and GPU-accelerated Jango companion.
- Weather & December Christmas privacy, standby, and break screens (`Control → 🎄` & `Control → 🌦`) with Jango's Santa hat.
- Real-Time Writing & Typo Correction Copilot (`Ctrl+Shift+G`).
- Universal Windows App Launcher & Chrome/Edge Local State profile discovery (`SafeAppManager.cs`).
- Phase 1 & Phase 2 `NovaAutonomyEngine` (3-level permission policy, zero unrestricted shell execution, real verification, bounded recovery, atomic history, resume/discard).

---

## Hardware Optimization Profile
Designed to run smoothly on modest Windows laptops (e.g., **Intel i5-6200U, 8 GB RAM, AMD Radeon R7 M340 2 GB**):
- Cloud-first AI routing (no heavy local LLM required; Ollama is strictly optional).
- Async I/O with debounced atomic disk writes and bounded in-memory histories (`<= 120` structured memories, `<= 40` schedules, `<= 30` autonomy task records).
- User-triggered expensive vision/document analysis and individually toggleable optional modules.

---

## Implemented vs. Planned / Unsupported Integrations (Honest Matrix)

| Capability | Status in v4.1.0 | Notes |
| --- | --- | --- |
| User-Shared Text, Files & Screenshots | **Implemented** | Ephemeral in-memory analysis across any app. |
| Windows Notification Previews | **Implemented** | Assistant Mode + explicit permission required; preview snippets only. |
| Instagram Graph API (Business/Creator) | **Implemented** | Requires authorized Business/Creator token; no unauthorized personal DM scraping. |
| Android LAN Phone Link (QR + PIN) | **Implemented** | File, link, and notification relay on private local Wi-Fi. |
| Multi-Provider AI (6 Providers + Fallback) | **Implemented** | Server-side env vars (Web) and Windows DPAPI (WPF). |
| WhatsApp / Telegram / Discord Personal DMs | **User-Controlled Only** | Supported via user-shared text, explicit Context Mode window, or notification previews — never background scraping. |
| Slack / Microsoft Teams Official OAuth | **Planned** | Provider-independent adapter ready; OAuth registration planned for a future release. |
| Android Companion Notification Quick-Reply APK | **Planned** | Integration architecture reserved on top of `PhoneLinkService`. |
| Wearable & Smart Home Hardware Bridges | **Unsupported** | Not implemented in v4.1.0; no simulated fake device connections. |
