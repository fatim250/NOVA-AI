# NOVA — Feature Matrix & Architecture Audit

**Baseline Version:** `5.0.1` (unified `NOVA.exe`, targeting `net8.0-windows10.0.19041.0` + shared `Nova.Core` `net8.0`)  
**Audit Date:** 2026-12-23  
**Purpose:** Permanent, evidence-based inventory of every project, service, UI surface, provider, persistence store, security gate, migration path, and workflow. Updated at the end of every phase.

> **Honesty Rule:** A feature is NEVER classified as "Implemented and tested" merely because a class or interface exists. Classifications distinguish host wiring, local Node/TS checks, and unverified Windows `.NET 8` runtime execution.

### Classification Taxonomy
- **Implemented and tested** — Code is wired and verified by executable tests in this environment.
- **Implemented but not tested** — Code is wired and present, but runtime/unit tests have not run in this environment (e.g., Windows-only WPF/WinMM/DPAPI).
- **Partially implemented** — Core logic exists and some entry points work, but key user workflows or UI controls are incomplete.
- **UI-only** — Web simulator or visual control exists without native Windows execution backing.
- **Backend-only** — Server route or shared `Nova.Core` module exists with no native UI surface consuming it.
- **Declared but not wired** — Service file exists in `WindowsNotchPro/Services/` but is not instantiated or invoked by `MainWindow`, `UnifiedWorkspaceWindow`, or `App`.
- **Broken** — Known defect preventing expected behavior.
- **Missing** — Requested capability does not exist yet in code.

---

## 1. Existing Feature Inventory

| Domain / Feature | Primary Location(s) | Host Wiring | Tests Covering It | Classification | Notes |
|---|---|---|---|---|---|
| Shared `Nova.Core` zero-NuGet foundation | `Nova.Core/*.csproj`, 12 `.cs` modules (4,654 LOC) | Referenced by `WindowsNotchPro` & `Nova.Core.Tests` | `NovaCoreTests.cs`, `NovaVoiceTests.cs` *(xUnit; not run in Linux)* | **Implemented but not tested (`.NET`)** | Compiles cleanly in Windows CI once `NovaVoiceTests.cs` `using Nova.Core.Security;` fix is pushed. |
| Unified single-instance desktop shell (`NOVA.exe`) | `WindowsNotchPro/App.xaml.cs`, `MainWindow.xaml/.cs` | Canonical host (`Local\NOVA_Unified_SingleInstance`) | XML/XAML handler check (49/49), `notchServices.test.ts` | **Implemented but not tested (WPF runtime)** | Compact smoked-glass pill, DPI scaling fix, maximized-window Orb tuck. |
| Unified Workspace Window | `WindowsNotchPro/UnifiedWorkspaceWindow.xaml/.cs` | Opened from `MainWindow` header button | XML check, `notchServices.test.ts` | **Partially implemented** | 5 tabs (`Tasks`, `Memory`, `Providers`, `Audit`, `Settings`). Missing: dedicated Memory edit/delete controls, Integrations/Device Hub, Developer Workspace. |
| Multi-Provider AI Brain | `WindowsNotchPro/Services/AiBrainService.cs` (848 LOC), `Nova.Core/Providers/NovaProviderRegistry.cs` | Wired in `MainWindow`, `UnifiedWorkspaceWindow` | `NovaCoreTests.cs`, `notchServices.test.ts`, `backendApi.test.ts` | **Partially implemented** | Supports Gemini, OpenAI, Anthropic, DeepSeek, OpenRouter, Ollama with header auth. Needs unified health metrics, latency tracking, automatic fallback policy, and provider-neutral core orchestration. |
| Native Gemini Live Voice | `GeminiLiveVoiceService.cs` (770 LOC), `WinMmAudioIO.cs` (521 LOC), `Nova.Core/Voice/NovaVoiceContracts.cs` (580 LOC) | Wired to `CollapsedMicBtn` & `VoiceListenButton` in `MainWindow` (zero `Win + H`) | `NovaVoiceTests.cs` *(xUnit; pending Windows CI)*, `notchServices.test.ts` | **Implemented but not tested (Windows audio/WS)** | Header auth (`x-goog-api-key`), key reuse across providers, strict mic-open gate, bounded PCM channel, epoch guard, honest audit statuses. Needs abstract `IVoiceProvider` for future non-Gemini voice engines. |
| Layered Memory & Activity Store | `Nova.Core/Memory/NovaMemoryAndActivityStore.cs`, `NovaContextIntelligenceService.cs` (600 LOC) | Wired in `MainWindow` & `UnifiedWorkspaceWindow` | `NovaCoreTests.cs` | **Partially implemented** | Search, merge, redaction, and verified activity exist in core. Missing: full review/edit/delete/expiration UI workflows and relevance-ranked retrieval across all 5 layers. |
| User Profile Service | `WindowsNotchPro/Services/UserProfileService.cs` (135 LOC) | Wired in `UnifiedWorkspaceWindow` | Static only | **Partially implemented** | Loaded by workspace; limited editable profile fields in UI. |
| Autonomous Task Center | `WindowsNotchPro/Services/NovaAutonomyEngine.cs` (2,177 LOC) | Wired in `MainWindow` & `UnifiedWorkspaceWindow` | `NovaCoreTests.cs`, `notchServices.test.ts` | **Implemented but not tested (WPF runtime)** | Supports step planning, pause/resume, approval, discard, `autonomy-tasks.json` persistence. |
| Core Orchestrator & Event Bus | `Nova.Core/Orchestration/NovaOrchestrationEngine.cs`, `WindowsNotchPro/Services/NovaCoreOrchestratorService.cs` | Wired in `MainWindow` | `NovaCoreTests.cs` | **Partially implemented** | Event bus, adaptive workspace recommendation, developer intelligence exist. Duplicate type definitions exist between `Nova.Core` and `WindowsNotchPro/Services`. |
| Permission Gate & Security Vault | `Nova.Core/Security/NovaToolActionGate.cs`, `NovaSecurityPrimitives.cs`, `SecurityVault.cs`, `AuditLogger.cs` | Enforced in `MainWindow.ExecuteAiToolAsync` & `GeminiLiveVoiceService` | `NovaCoreTests.cs`, `NovaVoiceTests.cs`, `notchServices.test.ts` | **Implemented and tested (TS static)** / **Pending `.NET` CI** | Default-deny allowlist, bypass detection (now includes `bypassConfirm`/`bypass_confirm`), Level-3 confirmation, DPAPI vault, redacted JSONL audit. |
| Encrypted Settings & Migration | `SettingsService.cs`, `SettingsStore.cs`, `NovaLegacyMigrationService.cs` | Wired at startup in `SettingsService` | `NovaCoreTests.cs` (v4.5/v4.6/v4.7 fixtures) | **Implemented but not tested (DPAPI runtime)** | Unified `%LocalAppData%\NOVA`, DPAPI encryption, backups, rollback, idempotent v470 schema marker. |
| App & File Management | `SafeAppManager.cs`, `SafeFileManager.cs`, `SystemControlService.cs`, `CommandParser.cs` | Wired via `MainWindow` command & tool execution | `NovaCoreTests.cs`, `notchServices.test.ts` | **Implemented but not tested (Windows runtime)** | Safe app launch/close, file operations, screenshots, power actions (gated at L3). |
| Media Controls | `MediaController.cs` (172 LOC) | Wired to `MainWindow` footer transport | Static only | **Partially implemented** | Play/Pause/Prev/Next wired; `MediaSessionService.cs` and `MediaMetadataLyricsService.cs` are **Declared but not wired**. |
| Audio & Brightness Control | `AudioBrightnessService.cs` (276 LOC) | Wired in `MainWindow` | Static only | **Implemented but not tested** | System volume, mute, brightness. |
| System Telemetry | `SystemTelemetryService.cs` (236 LOC) | Wired in `MainWindow` | Static only | **Implemented but not tested** | CPU/RAM/battery telemetry. |
| Notifications | `NotificationService.cs` (154 LOC) | Wired to `MainWindow` notification banner (`Reply`, `Dismiss`) | Static only | **Implemented but not tested** | No live Windows Action Center listener in unified host. |
| Writing Assistant | `WritingAssistantService.cs` (356 LOC) | Wired to `LiveTypoFixChip` in `MainWindow` | Static only | **Partially implemented** | Inline typo detection works; global rewrite hotkey/modal not wired. |
| Weather Service | `WeatherService.cs` (307 LOC) | Instantiated in `MainWindow` & module-toggled | Static only | **Partially implemented** | Background refresh exists; **no weather readout UI** in unified host. |
| Phone Link & Contacts | `PhoneLinkService.cs` (557 LOC), `ContactsAndMessagingService.cs` (317 LOC), `CompanionServer.cs` (352 LOC) | Instantiated in `MainWindow`; module toggle only | `NovaCoreTests.cs` (`NovaCompanionRegistry`) | **Partially implemented** | `CompanionServer` starts on load; Phone Link lacks pairing code/device UI and Contacts lacks viewer UI. |
| Document Writer | `DocumentWriterService.cs` (259 LOC) | Only static helper `GetNonOverwritingPath` used by `PhoneLinkService` | Static only | **Partially implemented** | Document creation methods (`.docx`/text) are **not wired** to AI tool switch or UI. |
| Windows UI Automation | `WindowsUiAutomationService.cs` (592 LOC) | Referenced only by unwired `NovaMessagingIntelligenceService` & `WindowsPlatformCapabilities` | Static only | **Declared but not wired** | Password-field read/write block is implemented inside the service. |
| Clipboard History | `ClipboardHistoryService.cs` (175 LOC) | **None** | Static only | **Declared but not wired** | Only direct `clipboard_action` tool exists in `MainWindow`. |
| File Shelf / Drop Zone | `FileShelfService.cs` (106 LOC) | **None** | Static only | **Declared but not wired** | Preserved intact; no UI drop zone in unified host. |
| Global Hotkeys | `GlobalHotkeyService.cs` (97 LOC) | **None** | Static only | **Declared but not wired** | Preserved intact; not instantiated. |
| System Tray Icon | `TrayIconService.cs` (108 LOC) | **None** | Static only | **Declared but not wired** | Preserved intact; not instantiated. |
| Messaging Intelligence | `NovaMessagingIntelligenceService.cs` (868 LOC) | **None** in `WindowsNotchPro` | TS engine tested in `notchServices.test.ts` | **Declared but not wired** (native) / **UI-only** (web) | Rich implementation exists in both TS and C#, not mounted in unified desktop UI. |
| Media Session & Lyrics | `MediaSessionService.cs` (424 LOC), `MediaMetadataLyricsService.cs` (199 LOC) | **None** | Static only | **Declared but not wired** | Preserved intact. |
| Platform Capabilities Probe | `WindowsPlatformCapabilities.cs` (51 LOC) | **None** | `NovaCoreTests.cs` tests `PlatformCapabilityProbe` | **Declared but not wired** | Native Windows implementation exists, not registered in DI container. |
| Built-in Updater & Bootstrapper | `NovaUpdateService.cs` (972 LOC), `NovaUpdater/Program.cs` | Wired in `MainWindow` Updates drawer | `NovaCoreTests.cs`, `notchServices.test.ts` | **Implemented but not tested (Windows runtime)** | SHA-256 verification, HTTPS allowlist, Zip-Slip defense, product lineage guard. |
| Web Simulator & Express API | `src/` (24 components, 19 utils), `server.ts` (38 routes) | Independent web preview/simulator | `npm test` (56/56), `npm run lint`, `npm run build` | **Implemented and tested (web)** | Strictly separated from native Windows execution (`nativeWindowsExecution: false`). |
| Specialist Agents (Phase 7) | Partial concepts in `NovaAutonomyEngine.cs` & `src/utils/novaNextGenOrchestrator.ts` | No bounded specialist agent graph in `Nova.Core` | None for multi-agent graph | **Missing** | Planned for Phase 7. |
| Agent Skills & Agensi Integration (Phase 11) | `src/utils/novaNextGenOrchestrator.ts` (declarative skill registry concepts) | Not packaged as independent skills | None for Agensi format | **Missing** | Must remain independent from desktop releases. |
| Developer Plugin SDK (Phase 12) | None | None | None | **Missing** | Planned for Phase 12. |

---

## 2. Existing Service Dependency Graph

```text
App.xaml.cs (Mutex: Local\NOVA_Unified_SingleInstance)
  └── MainWindow.xaml.cs (Host + NovaServiceContainer + NovaModuleRegistry)
        ├── SettingsService ──► SettingsStore ──► NativeInterop (DPAPI) + NovaLegacyMigrationService
        ├── AuditLogger ──► %LocalAppData%\NOVA\audit.jsonl (NovaSecretRedactor)
        ├── SecurityVault ──► %LocalAppData%\NOVA\vault.bin (DPAPI)
        ├── AiBrainService ──► SettingsService + NovaProviderRegistry + NovaToolActionGate
        ├── GeminiLiveVoiceService ──► SettingsService + PcmAudioRecorder + PcmAudioPlayer + NovaVoiceStateTracker
        │                              └── ToolExecutor ──► MainWindow.ExecuteAiToolAsync ──► NovaToolActionGate
        ├── NovaAutonomyEngine ──► NovaCore + SafeAppManager + SafeFileManager + AuditLogger
        ├── NovaContextIntelligenceService ──► NovaStructuredMemoryStore + NovaActivityHistoryStore
        ├── NovaCoreOrchestratorService ──► NovaEventBus + AdaptiveWorkspaceEngine + DeveloperIntelligenceService
        ├── SystemControlService / SafeAppManager / SafeFileManager / AudioBrightnessService / SystemTelemetryService
        ├── MediaController / NotificationService / WeatherService / WritingAssistantService
        ├── PhoneLinkService ──► DocumentWriterService.GetNonOverwritingPath + NovaCompanionRegistry
        ├── ContactsAndMessagingService / CompanionServer / UserProfileService
        ├── NovaUpdateService ──► NovaUpdateSecurity ──► NovaUpdater.exe
        └── UnifiedWorkspaceWindow ──► (SettingsService, AiBrainService, NovaAutonomyEngine,
                                        NovaContextIntelligenceService, UserProfileService)

Unwired (Orphaned in WindowsNotchPro/Services/):
  ClipboardHistoryService, FileShelfService, GlobalHotkeyService, MediaMetadataLyricsService,
  MediaSessionService, NovaMessagingIntelligenceService, TrayIconService,
  WindowsPlatformCapabilities (references WindowsUiAutomationService)
```

---

## 3. UI-to-Service Wiring Map

| Native UI Surface | Control / Trigger | Service / Method |
|---|---|---|
| Collapsed Pill | `CollapsedMicBtn` | `VoiceListen_Click` → `_liveVoice.StartLiveAsync()` / `Stop()` |
| Collapsed Pill | Header Workspace Button | `_workspaceWindow.ShowAndRefresh(...)` |
| Expanded Pill | `VoiceListenButton` | `VoiceListen_Click` → `_liveVoice.StartLiveAsync()` / `Stop()` |
| Expanded Pill | Command input + Submit | `ExecuteUserPromptAsync` → `CommandParser` / `_aiBrain.AskAsync` (or `_liveVoice.SendTextMessageAsync` if live) |
| Expanded Pill | `LiveTypoFixChip` | `_writingAssistant.DetectInlineTypos` |
| Expanded Pill | `NotificationBanner` (`Reply`/`Dismiss`) | `_notificationService` |
| Expanded Pill | `AutonomyTaskBanner` | `_autonomyEngine` (approve/pause/resume/discard) |
| Expanded Pill | Footer (`Prev`/`Play`/`Next`, `Focus`, `Coffee`) | `_mediaController`, `_focusTimer`, `SetKeepAwake` |
| Expanded Pill | `AI` drawer (`ProAiProviderCombo`, `ProTestConnection_Click`) | `SettingsService`, `AiBrainService.TestConnectionAsync` |
| Expanded Pill | `ProModulesPanel` | `NovaModuleRegistry` (enable/disable + stop on disable) |
| Expanded Pill | `Updates` drawer | `NovaUpdateService` |
| Workspace `Tasks` | Task list + controls | `_autonomyEngine` |
| Workspace `Memory` | Search / list | `_contextIntelligence` + `_aiBrain` recent turns |
| Workspace `Providers` | Provider config + key save + test | `_settingsService` + `_aiBrain` |
| Workspace `Audit` | Log viewer | `AuditLogger` |
| Workspace `Settings` | Theme, Orb tuck, Privacy mode, Voice | `_settingsService` |

---

## 4. AI Provider Integration Map

| Provider | Default Model | Default Endpoint | Auth Mechanism | Tool Calling | Live Voice |
|---|---|---|---|---|---|
| Google Gemini | `gemini-4-hydrogen` (chat), `gemini-4-live` (live) | `https://generativelanguage.googleapis.com` | `x-goog-api-key` header (REST + WebSocket) | Yes | Yes |
| OpenAI | `gpt-4o-mini` | `https://api.openai.com/v1` | `Authorization: Bearer` header | Yes | No |
| Anthropic | `claude-3-5-haiku-latest` | `https://api.anthropic.com/v1` | `x-api-key` header | Yes | No |
| DeepSeek | `deepseek-chat` | `https://api.deepseek.com/v1` | `Authorization: Bearer` header | Yes | No |
| OpenRouter | `google/gemini-2.5-flash` | `https://openrouter.ai/api/v1` | `Authorization: Bearer` header | Yes | No |
| Ollama (Local) | `llama3.2:1b` | `http://127.0.0.1:11434` (loopback HTTP allowed) | None (local) | No (explicitly reported) | No |

*Security invariant:* `NovaProviderRegistry.HasQueryStringApiKey` and `IsAllowedEndpointUrl` reject API keys in URL query strings and non-HTTPS remote endpoints. `NovaProviderRegistry.ClassifyHttpError` runs `NovaSecretRedactor.Redact` on every error string.

---

## 5. Settings & Data Persistence Map

| Artifact | Path (Unified) | Protection | Owner |
|---|---|---|---|
| App Settings | `%LocalAppData%\NOVA\settings.json` | Atomic write + `.bak` backup; API keys DPAPI-encrypted (`EncryptedProviderKeys`, `EncryptedApiKeyBase64`) | `SettingsStore` / `SettingsService` |
| Credential Vault | `%LocalAppData%\NOVA\vault.bin` | DPAPI-encrypted binary blob | `SecurityVault` |
| Audit Log | `%LocalAppData%\NOVA\audit.jsonl` | Redacted via `NovaSecretRedactor` | `AuditLogger` |
| Autonomy Tasks | `%LocalAppData%\NOVA\autonomy-tasks.json` | JSON | `NovaAutonomyEngine` |
| Structured Memory | `%LocalAppData%\NOVA\structured-memory.json` | Redacted on write; approval-gated for screen capture | `NovaStructuredMemoryStore` |
| Verified Activity | `%LocalAppData%\NOVA\verified-activity.jsonl` | Model claims rejected as verified evidence | `NovaActivityHistoryStore` |
| Migrated Legacy Files | `profile.json`, `shelf.json`, `todos.json`, `contacts.json`, `clipboard-history.json`, `file-shelf.json`, `scheduled-tasks.json`, `audit-legacy-windowsnotchpro.jsonl` | Preserved in `%LocalAppData%\NOVA\` | `NovaLegacyMigrationService` |
| Migration Marker | `%LocalAppData%\NOVA\migration-v470.json` | Versioned (`470`), idempotent | `NovaLegacyMigrationService` |
| Backups | `%LocalAppData%\NOVA\backups\<timestamp>\` | Timestamped copy before migration; supports `RollbackMigration` | `NovaLegacyMigrationService` |
| Updates | `%LocalAppData%\NOVA\updates\NOVA\` | `update-status.json`, `startup-verified.txt` | `NovaUpdateService` |
| Startup Registry | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\NOVA_Desktop` | Per-user standard privilege | `SettingsService` |

*Legacy paths still referenced in code (for compatibility/migration only):* `NativeInterop.cs` contains Credential Provider constants `"WindowsNotchPro_Vault"` and `"\\\\.\\pipe\\WindowsNotchUnlock"`.

---

## 6. Security & Permission Map

- **Fail-closed module registry**: `NovaModuleRegistry.HasRequiredPermission` returns `false` until explicitly granted via `GrantPermission(...)`. Core modules (`IsCore = true`) cannot be disabled while required.
- **Host-side AI tool gate**: `NovaToolActionGate.Evaluate` enforces:
  1. Model bypass flag rejection (`autoApprove`, `skipConfirmation`, `bypassPermission`, `bypassConfirm`, `bypass_confirm`, `bypass`, `userApproved`, `force`, `overrideGate`, snake/camel variants).
  2. Default-deny tool allowlist (unknown tools rejected).
  3. Module permission check.
  4. Level-3 explicit user confirmation for destructive/high-impact actions (`shutdown`, `restart`, `sleep`, `hibernate`, `empty_recycle_bin`, `lock`, `sign_out`, `close_app`, `window_action:close_active`, `delete_folder`, `write_text_file`, `type_text`, `press_hotkey`, non-scroll `mouse_action`, `clipboard_action:set`).
- **Prompt injection shield**: `NovaPromptInjectionShield.WrapUntrustedContext` flags override/auto-approve instructions, strips secrets, wraps external data as `treat_as_data_only="true"`.
- **Voice tool parity**: `GeminiLiveVoiceService.ToolExecutor` routes to `MainWindow.ExecuteAiToolAsync` and records honest audit status (`denied`, `failed`, `executed`) via `NovaVoiceDiagnostics.ClassifyToolAuditStatus`.
- **Updater integrity**: `NovaUpdateSecurity` enforces trusted GitHub hosts, SemVer comparison, Zip-Slip path checks, SHA-256 verification, optional Authenticode signing, and product lineage isolation (`NOVA` blocks legacy `WindowsNotch`/`WindowsNotchPro` overwrites).
- **See full details in [`SECURITY_MODEL.md`](SECURITY_MODEL.md).**

---

## 7. Migration & Recovery Map

- `NovaLegacyMigrationService.RunIfNeeded(unifiedDir, legacyProDir, legacyNotchDir)` runs automatically inside `SettingsService` constructor on launch.
- Detects `%LocalAppData%\WindowsNotchPro` and `%AppData%\WindowsNotch` (both v4.5 and v4.6 markers).
- Creates timestamped backup **before** modifying files; strips plaintext API keys (`ApiKey`, `GeminiApiKey`, `OpenAiApiKey`, `InstagramToken`, `PhoneLinkKey`) while preserving DPAPI-encrypted blobs.
- Migrates companion files (`vault.bin`, `audit.jsonl`, `autonomy-tasks.json`, `profile.json`, `shelf.json`, `todos.json`, `contacts.json`, `structured-memory.json`, etc.) without deleting source directories.
- Records unmapped files in `SkippedFiles` (never silently discarded).
- Idempotent via schema marker `470`; supports `RollbackMigration(backupDir, unifiedDir)`.

---

## 8. Release & Installer Packaging Map

- **CI Verification Only** (`.github/workflows/verify-p0-windows.yml`): Triggered by `pull_request` and `workflow_dispatch`; `contents: read`; builds `Nova.Core`, `Nova.Core.Tests`, `WindowsNotchPro`, `NovaUpdater`; checks TRX zero failures and static secret/path guards.
- **Release Workflow** (`.github/workflows/build-windows-release.yml`):
  - Ordinary pushes to `main`/`master` build, test, package, verify all 5 assets, and upload CI artifacts ONLY (**never publishes a release**).
  - Publishing gated strictly on `refs/tags/v*` OR manual `workflow_dispatch` with `publish_release: true`.
  - Refuses to overwrite existing GitHub release tags (protects `v5.0.0`).
  - Installs Inno Setup 6 if missing, compiles `NOVA-Setup-v<ver>-win-x64.exe` (now supports `/DMyAppVersion` override via `#ifndef MyAppVersion`), builds `NOVA-v<ver>-win-x64.zip`, generates `.sha256` sidecars for both, writes `release-manifest.json`, and asserts all 5 files exist and are non-empty.
- **Local builder**: `build_windows_exe.bat` (VERSION=`5.0.1`).
- **Installer script**: `installer/NOVA-Setup.iss` (per-user `PrivilegesRequired=lowest`, preserves `%LocalAppData%\NOVA`).

---

## 9. Missing Functionality Report (for Phases 2–14)

1. **Unified Intelligence Core (Phase 2)**: Provider-neutral interface with automated fallback chain, per-provider latency/health stats, and structured response contract in `Nova.Core`.
2. **Memory & Reasoning UX (Phase 3)**: Full review/edit/delete/expiration UI for all 5 memory layers and explicit multi-stage reasoning trace (planned vs attempted vs completed).
3. **Event-Driven Awareness (Phase 4)**: Lightweight foreground/notification/health event subscriptions with debounce, rate limits, and pause toggle.
4. **Voice Provider Abstraction (Phase 5)**: `IVoiceProvider` abstraction in `Nova.Core` so future voice providers can plug in alongside Gemini Live.
5. **Unified Device Hub (Phase 6)**: Expose unwired `ClipboardHistoryService`, `FileShelfService`, `GlobalHotkeyService`, `TrayIconService`, `DocumentWriterService`, `WeatherService`, `ContactsAndMessagingService`, `PhoneLinkService`, and `MediaMetadataLyricsService` behind consistent capability contracts.
6. **Bounded Specialist Agents (Phase 7)**: Research, Developer, Productivity, System Assistant, Writing, and Planning agents with explicit tool allowlists, budgets, timeouts, and dependency graph.
7. **Decision Quality & Evidence (Phase 8)**: Grounded source citations, contradiction detection, and non-fabricated uncertainty reporting.
8. **Reversible Automation & Undo (Phase 9)**: Action preview, reversible undo stack, task checkpoints, and explicit irreversible warnings.
9. **Expanded Workspace Views (Phase 10)**: Integrations workspace, Developer workspace, Memory review workspace, Security & Permission Center.
10. **Independent Agent Skills / Agensi (Phase 11)**: Packaged Developer/Research/Productivity skills and verified Agensi adapter (separate from desktop releases).
11. **Developer Plugin SDK (Phase 12)**: Versioned manifest, permission declarations, and sandboxed lifecycle.

---

## 10. Duplicate & Dead-Code Report

### Duplicate Services (`WindowsNotch/` legacy vs `WindowsNotchPro/` unified)
17 files share names across both projects because `WindowsNotch/` is preserved as the frozen v4.5.0 legacy edition until full parity verification completes:
- `BlurHelper.cs`, `CommandParser.cs`, `ContactsAndMessagingService.cs`, `DocumentWriterService.cs`, `MediaController.cs`, `NotificationService.cs`, `NovaAutonomyEngine.cs`, `NovaCoreOrchestratorService.cs`, `NovaMessagingIntelligenceService.cs`, `NovaUpdateService.cs`, `PhoneLinkService.cs`, `SafeAppManager.cs`, `SettingsStore.cs`, `WeatherService.cs`, `WindowsPlatformCapabilities.cs`, `WindowsUiAutomationService.cs`, `WritingAssistantService.cs`.
- *Action:* Do NOT delete `WindowsNotch/` yet (Rule 3). Freeze it as legacy reference until all unwired items reach parity.

### Duplicate Public Type Names (`Nova.Core` vs `WindowsNotchPro/Services`)
Static type audit detected 4 type names shadowed between `Nova.Core` and `WindowsNotchPro/Services`:
1. `PrivacyOperatingMode` (`Nova.Core.Memory` vs `WindowsNotchPro.Services`)
2. `AdaptiveWorkspaceMode` (`Nova.Core.Orchestration` vs `WindowsNotchPro.Services`)
3. `NovaCoreOrchestrator` (`Nova.Core.Orchestration` vs `WindowsNotchPro.Services`)
4. `NovaEventTopic` (`Nova.Core.Orchestration` vs `WindowsNotchPro.Services`)
- *Action:* Consolidate onto `Nova.Core` canonical definitions in Phases 2–3 to prevent single-brain drift (Rule 4).

### Unwired / Dormant Files in `WindowsNotchPro/Services/`
- `ClipboardHistoryService.cs` (175 LOC)
- `FileShelfService.cs` (106 LOC)
- `GlobalHotkeyService.cs` (97 LOC)
- `MediaMetadataLyricsService.cs` (199 LOC)
- `MediaSessionService.cs` (424 LOC)
- `NovaMessagingIntelligenceService.cs` (868 LOC)
- `TrayIconService.cs` (108 LOC)
- `WindowsPlatformCapabilities.cs` (51 LOC)
- `DocumentWriterService.cs` (259 LOC — only `GetNonOverwritingPath` used)
- `WindowsUiAutomationService.cs` (592 LOC — only used by unwired services)
