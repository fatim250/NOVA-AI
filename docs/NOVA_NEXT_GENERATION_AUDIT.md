# NOVA-AI — Next-Generation Repository Audit & Engineering Blueprint

- **Repository:** `https://github.com/fatim250/NOVA-AI`
- **Brand Identity:** NOVA-AI — *Your computer. Your assistant. Your control.*
- **Baseline Version Audited:** `4.1.0`
- **Target Hardware Baseline:** Intel Core i5-6200U (2C/4T, 2.3–2.8 GHz), 8 GB RAM, AMD Radeon R7 M340 (2 GB), Windows 10/11
- **Audit Scope:** Full static code trace across `WindowsNotch` (.NET 8 WPF), `WindowsNotchPro` (.NET 8 WPF), `NovaUpdater` (.NET 8 console helper), `server.ts` (Express + `@google/genai` + WebSockets), `src/` (React/Vite Web Simulator), and `tests/notchServices.test.ts`.
- **Verification Environment Honesty Note:** `.NET 8` SDK is not installed in this Linux execution environment; native C# / WPF / `NovaUpdater` code paths were audited statically and verified via XML/XAML/brace/symbol checks, while TypeScript, Vite, Express routes, and automated tests were executed directly. Native `.NET 8` Release builds must be verified on Windows or via the Windows GitHub Actions workflow.

---

## 1. Architecture Overview

NOVA-AI currently spans four distinct codebases inside one repository:

| Component | Runtime & Stack | Role |
|---|---|---|
| `WindowsNotch/` | `.NET 8` WPF, zero NuGet dependencies | Primary Dynamic Island desktop notch app with Weather/Christmas scenes, Jango companion, Gemini Live voice, ScreenWatcherService, BrowserChatCopilot, Autonomy Engine, Phase 3 Intelligence, and Update Service. |
| `WindowsNotchPro/` | `.NET 8` WPF, zero NuGet dependencies | Pro desktop notch variant with `AiBrainService`, `NovaAutonomyEngine`, `NovaContextIntelligenceService`, `SecurityVault` (DPAPI), `SystemControlService`, and `NovaUpdateService`. |
| `NovaUpdater/` | `.NET 8` Console helper, zero NuGet dependencies | External safe updater executable that waits for main process exit, validates SHA-256 checksum & package integrity, backs up existing binaries, installs updates, preserves user data, and supports automatic rollback. |
| `server.ts` + `src/` | Node.js / Express + React 19 / Vite + `@google/genai@^3.6.1` | Interactive Web Simulator & API backend hosting `/api/command`, `/api/live` WebSocket proxy, `/api/providers/*`, `/api/updates/*`, and `/api/agent/*` (added in this Next-Gen upgrade). |

### Key Architectural Observations
1. **Parallel Duplication Between `WindowsNotch` and `WindowsNotchPro`:** Core autonomy, update, settings, and memory logic is duplicated across two separate `.csproj` trees (`WindowsNotch/Services/` and `WindowsNotchPro/Services/`) rather than living in a shared `Nova.Core` library. While keeping zero-NuGet parity preserves build simplicity today, extracting a shared `Nova.Core` class library is the #1 medium-term maintainability recommendation.
2. **Simulator vs. Native Boundary:** The React/Vite workspace (`src/components/NovaWorkspacePanel.tsx`) provides a rich interactive simulator and live server-backed Gemini API testing, whereas real Windows OS operations (Win32 P/Invoke, DPAPI, process control, window capture, UI Automation, file moves) execute only inside the native `.NET 8` WPF binaries on Windows.

---

## 2. Feature Implementation Matrix (Pre-Upgrade Baseline vs. Honest Status)

Status definitions:
- **Fully implemented and verified** — Real code path implemented and executed/verified in its target runtime.
- **Implemented (static/Windows-pending)** — Real native C#/.NET code implemented cleanly, awaiting Windows `.NET 8` runtime execution test.
- **Implemented but incomplete** — Exists in code but has material functional or safety gaps.
- **Partially connected** — Core logic exists in one surface (e.g., Web Simulator or one WPF app) but lacks full parity or wiring.
- **UI demonstration only** — Simulated in web UI without real Windows OS backing.
- **Missing** — Not yet present in the baseline codebase.

| # | Subsystem | Pre-Upgrade Status | Code Evidence & Technical Findings | Next-Gen Action Taken |
|---|---|---|---|---|
| 1 | Dynamic Island Notch UI, Weather/Christmas Scenes, Jango Companion | **Implemented (static/Windows-pending)** | `WindowsNotch/MainWindow.xaml`, `AmbientSceneRenderer.cs`, `WindowsNotchPro/MainWindow.xaml` | Preserved untouched; zero regressions. |
| 2 | Multi-step Autonomy Planner, Dependencies, Verification, Recovery, Audit | **Implemented (static/Windows-pending)** + **Fully verified (TS)** | `WindowsNotch/Services/NovaAutonomyEngine.cs`, `WindowsNotchPro/Services/NovaAutonomyEngine.cs`, `src/utils/novaAutonomyEngine.ts` | Extended with Next-Gen Orchestrator: safe parallel read-only execution, persistent pause/resume checkpoints, non-idempotent timeout guards, and explicit separation of model suggestions vs. verified tool outcomes. |
| 3 | Permission Levels (L1/L2/L3) & Payload-Bound Approval Gates | **Implemented (static/Windows-pending)** + **Fully verified (TS)** | `NovaPermissionPolicy.ComputePayloadHash` in both WPF apps & TS engine | Strengthened with prompt-injection boundary enforcement so untrusted context can never trigger or auto-approve L3 actions. |
| 4 | Privacy-Controlled Screen Capture (`ScreenWatcherService`) | **Broken / Critical Privacy Defect** | `WindowsNotch/Services/ScreenWatcherService.cs:251–271` stored `SelectedWindowTitle` as a string label but called `GetDC(IntPtr.Zero)` + `GetSystemMetrics`, capturing the **entire desktop** instead of the authorized `HWND` window, with no sensitive-window exclusion and silent `catch { return null; }`. | **Fixed in Phase 1:** Real `HWND`-scoped capture via `PrintWindow(PW_RENDERFULLCONTENT)` / region-cropped fallback, automatic sensitive-window exclusion (password managers, incognito/InPrivate, UAC, banking), observable `CaptureErrorOccurred` event, and `x-goog-api-key` header. |
| 5 | Gemini API Authentication in Native C# Services | **Implemented with Security Weakness** | 6 native C# files passed `?key=...` in URL query strings (`ScreenWatcherService.cs:381`, `ProfileAndMemoryService.cs:495`, `WritingAssistantService.cs:258`, `NovaPhase3IntelligenceService.cs:530`, `BrowserChatCopilot.cs:556`, `WindowsNotchPro/Services/AiBrainService.cs:345`). | **Fixed in Phase 1:** All 6 call sites migrated to `x-goog-api-key` HTTP header; legacy `gemini-2.5-flash` upgraded to `gemini-4-hydrogen`. |
| 6 | Prompt Injection Defense & Context Source Attribution | **Missing** | Untrusted webpage/screen/notification/message text was interpolated into prompts without explicit source tagging or injection detection. | **Implemented:** Dedicated `PromptInjectionShield` & `SanitizeUntrustedContext` in TS orchestrator and native WPF services; system prompts explicitly mark external context as untrusted data. |
| 7 | Windows UI Automation (`UIAutomationCore.dll`) | **Missing** | Neither `WindowsNotch` nor `WindowsNotchPro` had a reusable Windows UI Automation service; relied on process launch, Chrome CDP, or SendKeys. | **Implemented:** Created zero-NuGet `WindowsUiAutomationService.cs` in both `WindowsNotch` and `WindowsNotchPro` with window discovery, accessible control inspection, semantic invocation, sensitive/elevated window blocking, and post-action state verification. |
| 8 | Structured Long-Term Memory (6 Tiers) | **Implemented but incomplete** | `ProfileAndMemoryService.cs` and `NovaContextIntelligenceService.cs` lacked duplicate detection, confidence/freshness scoring, and secret-redacted JSON export/import. | **Upgraded:** Added duplicate detection, source/confidence/freshness metadata, secret-redacted JSON export/import, and automated expiration pruning. |
| 9 | Google Gemini First-Class Provider & Multi-Provider Manager | **Fully implemented and verified** | `NovaPhase3IntelligenceService.cs`, `AiBrainService.cs`, `server.ts`, `NovaWorkspacePanel.tsx` | Preserved and hardened; added provider-fallback idempotency guard so completed non-idempotent tools never re-execute during failover. |
| 10 | Gemini Interactions API (`ai.interactions.create`) | **Missing** | `@google/genai@^3.6.1` was installed in `package.json`, but `server.ts` only called `ai.models.generateContent`. | **Implemented:** Added `POST /api/agent/interact` using `ai.interactions.create` (`gemini-4-hydrogen`, `previous_interaction_id`, task-filtered tools, structured `steps` timeline) and `GET /api/agent/capabilities`. |
| 11 | Voice & Gemini Live Pipeline | **Implemented but aging model** | `server.ts:39` and native Live services targeted `gemini-3.8-live`. | Upgraded `server.ts` Live model to `gemini-4-live` with clean error reporting and reconnectable session state. |
| 12 | Declarative NOVA Skills Architecture | **Missing** | No structured skill manifest registry existed. | **Implemented:** `DeclarativeSkillRegistry` (manifest schema, required tools/permissions, expected outputs, verification conditions, zero arbitrary code, zero permission escalation). |
| 13 | Controlled MCP & External Integration Manager | **Missing** | Only static read-only device capability descriptors existed. | **Implemented:** `ControlledMcpIntegrationManager` with discovery, explicit install, per-connector scopes, untrusted tool-description injection scanning, connection testing, revocation, and audit logging. |
| 14 | Proactive Intelligence Engine | **Implemented but incomplete** | Basic quiet hours + daily limit existed, without unfinished-task reminders, interrupted-workflow detection, repeated-task workflow suggestions, snooze/pause, or *"why this appeared"* explanations. | **Upgraded:** `EnhancedProactiveEngine` adds all triggers, transparent reasons, snooze/dismiss/pause controls, and strict zero-auto-execution guarantee. |
| 15 | Built-In Update System + `NovaUpdater` | **Implemented (static/Windows-pending)** + **Fully verified (TS)** | `NovaUpdateService.cs`, `NovaUpdater/Program.cs`, `src/utils/novaUpdateEngine.ts`, `server.ts` `/api/updates/*` | Preserved intact (including `CS0165` fix). |
| 16 | Desktop App Control & Sandboxed File Management | **Implemented (static/Windows-pending)** + **UI demo (Web)** | `CoreServices.cs`, `SystemControlService.cs`, `NovaAutonomyEngine.cs` | Preserved; enhanced with UIA verification and tool-schema validation. |
| 17 | Phone Link / Messaging Draft Gate | **Implemented (static/Windows-pending)** | `PhoneLinkService.cs`, `BrowserChatCopilot.cs`, `NovaContextIntelligenceService.cs` | Preserved; never sends without explicit payload-hash approval. |
| 18 | Agent Evaluation Suite & Benchmarks | **Missing** | 35 unit/parity tests existed, but no structured agent evaluation suite measuring accuracy, injection resistance, verification, recovery, or latency. | **Implemented:** Added deterministic Agent Evaluation Suite + native C#/XAML parity tests in `tests/notchServices.test.ts`. |

---

## 3. Critical Defects Identified

1. **CRITICAL — Unscoped Desktop Capture in `WindowsNotch/Services/ScreenWatcherService.cs` (Fixed):**
   - `SelectedWindowTitle` was stored for display badges only, while `CaptureScreenJpegAndSignature()` always captured `GetDC(IntPtr.Zero)` at full primary display dimensions.
   - Could inadvertently transmit sensitive windows (password managers, private browsing windows, banking tabs) to a cloud vision endpoint even when the user authorized only one application window.
   - All capture and network exceptions were swallowed silently (`catch { return null; }`).
2. **HIGH — API Keys Transmitted in URL Query Strings (Fixed):**
   - Six native C# REST call sites appended `?key=<API_KEY>` to URLs, risking leakage into proxy logs, HTTP diagnostics, or crash traces. Migrated to `x-goog-api-key` HTTP headers.
3. **MEDIUM — Outdated Model Identifiers in Secondary Native Services (Fixed):**
   - `WritingAssistantService.cs` and `BrowserChatCopilot.cs` still targeted `gemini-2.5-flash` instead of `gemini-4-hydrogen`.
4. **MEDIUM — Missing Prompt Injection Boundary for External Context (Fixed):**
   - External screen summaries, browser snippets, notifications, and messages lacked source attribution and injection filtering prior to prompt assembly.
5. **MEDIUM — Missing Native UI Automation Abstraction (Fixed):**
   - Without UI Automation (`UIAutomationCore.dll`), NOVA could not inspect semantic Windows controls (buttons, inputs, menus) or verify UI state transitions reliably without fragile coordinate clicks.

---

## 4. Security Weaknesses & Hardening Posture

| Area | Weakness Found | Mitigation Implemented |
|---|---|---|
| Credential Transport | Gemini API keys in URL query strings in 6 C# files | Migrated all 6 files to `x-goog-api-key` request header; secrets never logged or stored in memory/history. |
| Screen Privacy | Full desktop BitBlt despite single-window authorization; no sensitive-window blocklist | Enforced `HWND`-scoped `PrintWindow` capture + `ExcludedSensitiveKeywords` blocklist + instant Private Mode / lock kill-switch. |
| Prompt Injection | Untrusted web/screen/notification/MCP text unfiltered | Added deterministic `PromptInjectionShield` + `<untrusted_context source="...">` isolation + execution-layer rule prohibiting untrusted text from approving or bypassing permissions. |
| Non-Idempotent Failure | Provider failover or timeout could risk re-invoking a completed side-effect step | Added `completedToolFingerprints` idempotency ledger in Next-Gen Task Executor so completed non-idempotent steps are never re-executed on provider retry/fallback. |
| External Connectors / Skills | Future extensibility could introduce arbitrary script execution or scope escalation | Enforced declarative-only NOVA Skills (no shell/script blobs, cannot exceed active policy) and MCP connector review (explicit install, per-connector scopes, untrusted tool-description validation, revocation). |

---

## 5. Performance Analysis for Target Hardware

**Target Machine:** Intel Core i5-6200U (dual-core, 4 threads, 15W mobile Skylake), 8 GB RAM, AMD Radeon R7 M340 (2 GB VRAM).

| Resource Budget | Current Characteristics | Optimizations & Guidelines |
|---|---|---|
| **Idle RAM** | WPF `.NET 8` runtime (~65–95 MB) + zero external NuGet bloat | Keep screen capture strictly ephemeral in memory (dispose GDI `HBITMAP`/`HDC` in `finally`, never cache frames); cap talk exchanges at 300, structured memories at 120, task history at 30. |
| **Idle CPU** | Event-driven timers; ScreenWatcher only runs when explicitly authorized | 5-second capture interval with 16×16 luminance diff signature skips unchanged frames before JPEG encoding or network upload; UIA discovery runs strictly on-demand (never continuous background tree polling). |
| **Startup Time** | Offline SAPI wake-word & update checks run asynchronously off the WPF UI thread | Keep all COM/UIA/HTTP initialization off the `Dispatcher` thread; lazy-load secondary views. |
| **Local AI (Ollama)** | 8 GB system RAM + 2 GB VRAM cannot comfortably run 14B+ models alongside Chrome/VS Code | Recommend lightweight quantized 1B–3B models (e.g., `llama3.2:1b`, `qwen2.5:1.5b`) when using local Ollama, and default to cloud Gemini (`gemini-4-hydrogen`) for complex planning. |
| **Network Latency** | Transient provider spikes / high demand | Task-relevant tool filtering shrinks prompt token budgets; Interactions API (`previous_interaction_id`) avoids re-sending full conversation histories on every turn. |

---

## 6. Missing Capabilities Addressed & Remaining Future Work

### Addressed in This Next-Gen Upgrade
- Scoped `HWND` window capture with sensitive-window exclusion & observable error reporting.
- `x-goog-api-key` header migration across all 6 native C# services.
- Zero-NuGet `WindowsUiAutomationService.cs` in both `WindowsNotch` and `WindowsNotchPro`.
- Modular Next-Gen Agent Orchestrator (`src/utils/novaNextGenOrchestrator.ts`) with 10 separated responsibilities, prompt-injection defense, task-relevant tool filtering, safe parallel read-only execution, persistent pause/resume/crash-recovery checkpoints, and verified-vs-suggested outcome separation.
- Official Gemini Interactions API backend route (`POST /api/agent/interact`) + capability inspection (`GET /api/agent/capabilities`) + `gemini-4-live` upgrade in `server.ts`.
- Advanced 6-tier memory with duplicate detection, confidence/freshness scoring, and secret-redacted JSON export/import.
- Declarative NOVA Skills Registry & Controlled MCP Integration Manager.
- Enhanced Proactive Intelligence with unfinished-task, interrupted-workflow, and repeated-task detection + transparent explanations + snooze/dismiss/pause.
- Deterministic Agent Evaluation Suite & expanded native C#/XAML static verification tests.

### Remaining Work Requiring Windows Hardware / Future Milestones
1. **Native Windows `.NET 8` Release Build & Runtime E2E Test:** Compile and run `WindowsNotch`, `WindowsNotchPro`, and `NovaUpdater` on Windows 10/11 (or via Windows GitHub Actions CI) to validate `PrintWindow` DPI scaling and `UIAutomationCore.dll` COM tree traversal on live Win32/UWP/Electron windows.
2. **Shared `Nova.Core` .NET Class Library Extraction:** Consolidate duplicated service models (`NovaAutonomyEngine`, `NovaUpdateService`, `WindowsUiAutomationService`) into a single shared `.NET 8` project referenced by both `WindowsNotch` and `WindowsNotchPro`.
3. **Native `.NET` xUnit Test Project:** Add a Windows CI xUnit project covering `NovaAutonomyEngine`, `ScreenWatcherService`, `WindowsUiAutomationService`, and `NovaUpdater` directly under `dotnet test`.
4. **Live MCP Transport Connectors:** Connect the controlled MCP registry to real stdio/Streamable-HTTP local MCP servers once users configure specific external integrations.

---

## 7. Prioritized Implementation Roadmap

| Phase | Scope | Priority | Status |
|---|---|---|---|
| **Phase 1** | Fix `ScreenWatcherService` window-scoped capture & sensitive-window exclusion; migrate all 6 native C# Gemini calls from `?key=` to `x-goog-api-key`; add prompt-injection defense | **P0 — Critical** | Implemented in this cycle |
| **Phase 2** | Modular Next-Gen Agent Orchestration Engine (10 components, task-filtered tools, parallel read-only steps, crash-recovery checkpoints, non-idempotent timeout guards) | **P0 — High** | Implemented in this cycle |
| **Phase 3** | Native `WindowsUiAutomationService.cs` in `WindowsNotch` & `WindowsNotchPro` (zero-NuGet UIA window/control discovery, semantic invoke, sensitive/UAC blocks, verification) | **P1 — High** | Implemented in this cycle |
| **Phase 4** | Advanced 6-tier Memory (duplicate detection, confidence/freshness, secret-redacted export/import) | **P1 — High** | Implemented in this cycle |
| **Phase 5** | Gemini Interactions API (`POST /api/agent/interact`), `GET /api/agent/capabilities`, Live model `gemini-4-live` modernization | **P1 — High** | Implemented in this cycle |
| **Phase 6** | Declarative NOVA Skills Registry & Controlled MCP Integration Manager + Enhanced Proactive Intelligence | **P1 — Medium-High** | Implemented in this cycle |
| **Phase 7** | NOVA Workspace Simulator UI integration + Comprehensive Agent Evaluation Suite | **P1 — Medium-High** | Implemented in this cycle |
| **Phase 8** | Windows CI native `.NET 8` Release builds + live Windows 10/11 verification (`PrintWindow`, `UIAutomationCore`, `NovaUpdater`) | **P2 — Release Gate** | Pending Windows runner |
| **Phase 9** | Extract shared `Nova.Core` library & native xUnit suite | **P2 — Architecture** | Planned |
