# CHANGE_IMPACT_LOG — Development Change Ledger

Every meaningful change must append a row or entry recording affected files, rationale, regression risks, executed tests, and verification status.

**Strict Status Values:** `NOT_STARTED` | `PLANNED` | `IN_PROGRESS` | `IMPLEMENTED` | `TESTED` | `VERIFIED` | `BLOCKED` | `REGRESSION`

---

## Entries

### CHG-2026-12-24-002 — Preview vs Native Windows Desktop UI Parity Fix (Full Workspace + Single State)
- **Date:** 2026-12-24
- **Commit Hash:** Unavailable (no `.git` directory in container)
- **Changed Files:**
  - Created: `WindowsNotchPro/Services/NovaDesktopHostState.cs`
  - Updated: `WindowsNotchPro/UnifiedWorkspaceWindow.xaml`, `WindowsNotchPro/UnifiedWorkspaceWindow.xaml.cs`, `WindowsNotchPro/MainWindow.xaml`, `WindowsNotchPro/MainWindow.xaml.cs`, `WindowsNotchPro/Services/TrayIconService.cs`, `tests/notchServices.test.ts`, `CHANGELOG.md`, `FEATURE_MATRIX.md`, `PROJECT_STATUS.md`, `TEST_REPORT.md`, `docs/development/CHANGE_IMPACT_LOG.md`
- **Reason for Change:** The React web preview (`src/components/NovaCommandCenter.tsx`) rendered the full 8-section workspace while native `NOVA.exe` (`WindowsNotchPro`) opened only the compact notch pill and a 5-tab `UnifiedWorkspaceWindow` disconnected from `UnifiedConversationEngine` and `TrayIconService`.
- **Features Affected:** Adds shared `NovaDesktopHostState` coordinator wrapping the single `UnifiedProviderRouter`, `UnifiedConversationEngine`, and `SettingsCredentialResolver`, upgrades `UnifiedWorkspaceWindow` (`1180×760`, DPI work-area clamped) to all 8 primary sections (`Home`, `Chat`, `Tasks`, `Memory`, `Skills`, `Voice`, `System`, `Updates`) + `Providers`, `Audit`, `Settings` wired to real services and 4 `NovaEyesControl` instances, adds `CollapsedWorkspaceBtn` on the Floating Notch pill, wires `TrayIconService` safely with hide-on-close workspace lifecycle, and preserves `AiBrainService` fallback for tool calls/non-router providers. Version stays `5.0.1`.
- **Potential Regressions:** WPF runtime layout at 150%/200% DPI, live `UnifiedProviderRouter` HTTP response handling on Windows, and tray icon shell behavior must be verified on Windows 10/11 hardware.
- **Tests Executed:** Python XML/hex/`StaticResource`/`x:Name`/C# delimiter audit (`TOTAL_STATIC_ERRORS=0`); `npm test` (**58/58 passed**); `compile_applet` & `lint_applet` (`tsc --noEmit`, 0 errors); `python3 scripts/validate-project-docs.py`.
- **Verification Status:** `BLOCKED` *(static checks & TS parity tests `TESTED`; native Windows WPF build, live DPI checks, and Windows screenshots `NOT_STARTED`/`BLOCKED` on Linux)*

---

### CHG-2026-12-24-001 — WindowsNotchPro UI Regression Correction (Signature Eyes, Sizing & Controls)
- **Date:** 2026-12-24
- **Commit Hash:** Unavailable (no `.git` directory in container)
- **Changed Files:**
  - Updated: `WindowsNotchPro/Controls/NovaEyesControl.xaml`, `WindowsNotchPro/Controls/NovaEyesControl.xaml.cs`, `WindowsNotchPro/App.xaml`, `WindowsNotchPro/MainWindow.xaml`, `WindowsNotchPro/MainWindow.xaml.cs`, `WindowsNotchPro/UnifiedWorkspaceWindow.xaml`, `tests/notchServices.test.ts`, `CHANGELOG.md`, `FEATURE_MATRIX.md`, `PROJECT_STATUS.md`, `TEST_REPORT.md`, `docs/development/CHANGE_IMPACT_LOG.md`
- **Reason for Change:** Fix the UI regression where `NovaEyesControl` was never referenced by `MainWindow.xaml` (leaving legacy `2×2.6 DIP` dot ellipses), the window dimensions were overly compact, and controls/typography were too small. Also fixed a malformed Lock button hex color (`#2A F43F5E` → `#2AF43F5E`) and remaining `<11 DIP` fonts in `RenderAutonomyInspectTimeline`, `ProModulesWrapPanel`, and `UnifiedWorkspaceWindow.xaml`.
- **Features Affected:** Visual presentation, layout sizing, keyboard focus visuals, and eye-state binding across `MainWindow` and `UnifiedWorkspaceWindow`. All existing `x:Name`s, event handlers, voice/provider/security/DPAPI/autonomy/updater logic, and version `5.0.1` preserved intact.
- **Potential Regressions:** Unverified WPF XAML rendering nuances (e.g., `ScrollViewer` sizing or visual clipping at 150%/200% DPI on small laptops) until compiled and inspected on Windows 10/11.
- **Tests Executed:** Python XML/hex/`StaticResource`/C# delimiter checks (`TOTAL_STATIC_ERRORS=0`); `npm test` (**57/57 passed**, including new `WindowsNotchPro UI Regression` test); `python3 scripts/validate-project-docs.py`.
- **Verification Status:** `BLOCKED` *(static checks & TS regression tests `TESTED`; Windows WPF compilation, live 100/125/150/200% DPI checks, and native screenshots `NOT_STARTED`/`BLOCKED` on Linux)*

---

### CHG-2026-12-23-007 — Fix `Build & Test Nova.Core (.NET 8)` CI Failures (3 Root Causes)
- **Date:** 2026-12-23
- **Commit Hash:** Unavailable in container (addresses remote failing run `51443134147` on `dcb44415`; regressions originated in `bd6e25ce` and `3606f635`)
- **Changed Files:**
  - Updated: `Nova.Core/Intelligence/NovaProviderRouting.cs`, `Nova.Core/Voice/NovaVoiceContracts.cs`, `tests/Nova.Core.Tests/NovaVoiceTests.cs`, `TEST_REPORT.md`, `docs/development/CHANGE_IMPACT_LOG.md`
- **Reason for Change:** Resolve all failures reproduced with real `.NET 8.0.428` SDK matching GitHub Actions step `Build & Test Nova.Core (.NET 8)`:
  1. `NovaProviderRouting.cs:1053` prematurely set `sawTerminal = true;` on caller cancellation, suppressing `StreamingEventKind.Cancelled` and causing `UnifiedConversationEngine` to emit `Error` (`IncompleteStream`).
  2. `NovaVoiceContracts.cs:473-480` failed to advance `_epoch` in `RecordingFailed` and did not restrict `AudioChunkAvailable` to active streaming states, allowing stale post-disconnect audio chunks to propagate.
  3. `NovaVoiceTests.cs:223-230` shared one `idx` counter across `_recorderFactory` and `_playerFactory` even though `NovaVoiceSessionCoordinator.StartAsync` intentionally opens the player before the recorder.
- **Features Affected:** Streaming cancellation in `UnifiedProviderRouter`, mid-session mic disconnect isolation in `NovaVoiceSessionCoordinator`, and its xUnit fixture. No tests removed, no security checks weakened, no existing features removed.
- **Potential Regressions:** Low. Both production fixes strictly tighten correctness (honest `Cancelled` terminal event and zero stale post-disconnect PCM leakage).
- **Tests Executed:** `/tmp/dotnet/dotnet build Nova.Core/Nova.Core.csproj -c Release --no-incremental` (`0` warnings, `0` errors); `/tmp/dotnet/dotnet test tests/Nova.Core.Tests/Nova.Core.Tests.csproj -c Release --verbosity normal` (**56/56 passed, 0 failed**, `1` non-blocking `xUnit2031` warning); `python3 scripts/validate-project-docs.py` (re-run below).
- **Verification Status:** `TESTED` *(`Nova.Core` & `Nova.Core.Tests` passing on `.NET 8.0.428` Linux; Windows WPF `WindowsNotchPro`/`NovaUpdater`, Inno Setup installer, and Windows CI confirmation remain `BLOCKED`)*

---

### CHG-2026-12-23-006 — Phase 2 Milestone D: Controlled Tool Orchestration & Signature NOVA Eyes
- **Date:** 2026-12-23
- **Commit Hash:** Unavailable (no `.git` directory in container)
- **Changed Files:**
  - Created: `Nova.Core/Intelligence/ControlledToolOrchestrator.cs`, `tests/Nova.Core.Tests/NovaToolOrchestratorTests.cs`, `src/components/nova-ui/NovaEyes.tsx`, `WindowsNotchPro/Controls/NovaEyesControl.xaml`, `WindowsNotchPro/Controls/NovaEyesControl.xaml.cs`
  - Updated: `src/index.css`, `index.html`, `src/components/NovaCommandCenter.tsx`, `src/components/NovaAiWorkspaceView.tsx`, `src/components/NovaTaskCenterView.tsx`, `CHANGELOG.md`, `FEATURE_MATRIX.md`, `PROJECT_STATUS.md`, `ARCHITECTURE.md`, `DECISIONS.md` (`ADR-009`), `TEST_REPORT.md`, `docs/development/PHASE_TRACKER.md`, `docs/development/CHANGE_IMPACT_LOG.md`
- **Reason for Change:** Complete Phase 2 Milestone D controlled tool orchestration behind existing security gates, launch NOVA's state-bound Signature Eyes visual identity across web and WPF control library, upgrade Chat/Task Center UX, and verify `5.0.1` release metadata consistency.
- **Features Affected:** Additive `ControlledToolOrchestrator` + tests, `NovaEyes` web SVG + `NovaEyesControl` WPF UserControl, upgraded Command Center/Chat/Task Center navigation & filters. Existing `AiBrainService`, `GeminiLiveVoiceService`, `SettingsService`, `SecurityVault`, `NovaToolActionGate`, `NovaModuleRegistry`, `WindowsNotch/`, and release workflow preserved intact.
- **Potential Regressions:** Low; fixed exact `"Awaiting Approval"` `AutonomyTaskStatus` literal caught by `tsc --noEmit`. Primary unverified risk is `.NET 8` compilation and Windows hardware testing on CI/Windows 10/11.
- **Tests Executed:** `npm test` (56/56 passed), `npm run lint` (`tsc --noEmit`, 0 errors), `npm run build` (`vite build`, succeeded), `python3 scripts/validate-project-docs.py` (passed: `files=14 links=77 feature_statuses=117 phase_statuses=16`), Python C# lexer/XML/manifest/collision/security check (passed: 22 `Nova.Core` files, 136 unique public types, 0 duplicates, 0 WPF collisions, 52 total xUnit tests, all `5.0.1`/`5.0.1.0` version files matched).
- **Verification Status:** `BLOCKED` *(Web/TS `TESTED`; `.NET 8` xUnit, WPF `NovaEyesControl` build, Inno Setup installer, and Windows runtime awaiting Windows CI / hardware)*

---

### CHG-2026-12-23-005 — Phase 2 Milestone C: Unified Conversation Engine & Context Manager
- **Date:** 2026-12-23
- **Commit Hash:** Unavailable (no `.git` directory in container)
- **Changed Files:**
  - Created: `Nova.Core/Intelligence/StructuredMemoryBridge.cs`, `ControlledContextManager.cs`, `UnifiedConversationEngine.cs`, `tests/Nova.Core.Tests/NovaConversationEngineTests.cs`
  - Updated: `Nova.Core/Intelligence/NovaIntelligenceContracts.cs` (idempotent `untrusted_context` wrapping), `ARCHITECTURE.md`, `PROJECT_STATUS.md`, `FEATURE_MATRIX.md`, `ROADMAP.md`, `CHANGELOG.md`, `DECISIONS.md` (`ADR-008`), `TEST_REPORT.md`, `docs/development/PHASE_TRACKER.md`, `docs/development/CHANGE_IMPACT_LOG.md`
- **Reason for Change:** Implement Phase 2 Milestone C only — one shared conversation engine (`IConversationEngine`), bounded context manager (`IControlledContextManager`), and privacy-bounded memory bridge (`IMemoryBridge`) wrapping existing `NovaStructuredMemoryStore` and routing exclusively through Milestone B `IUnifiedProviderRouter`.
- **Features Affected:** Additive `Nova.Core.Intelligence` classes and xUnit tests. Existing `AiBrainService`, `GeminiLiveVoiceService`, `MainWindow.xaml.cs`, `SettingsService`, `SettingsStore`, `SecurityVault`, `NovaContextIntelligenceService`, `WindowsNotch/`, and web UI preserved unchanged.
- **Potential Regressions:** Low; additive implementation. Existing host UI call sites remain intact until the integration milestone after review and green Windows `.NET 8` CI.
- **Tests Executed:** `python3 scripts/validate-project-docs.py` (passed: `files=14 links=77 feature_statuses=111 phase_statuses=16`), Python C# lexer/CS1626/collision/security check (passed: 21 `Nova.Core` files, 124 unique public types, 0 duplicates, 0 `WindowsNotchPro` collisions, 5 Milestone C files balanced with 0 duplicate `using`, 0 `?key=`, 0 direct tool exec, 10 files checked with 0 real CS1626 errors, 5 xUnit `[Fact]` tests in `NovaConversationEngineTests.cs`), `npm test` (56/56 passed, 0 failed), `npm run lint` (`tsc --noEmit`, 0 errors), `npm run build` (`vite build`, succeeded). `.NET 8` xUnit tests not runnable on Linux.
- **Verification Status:** `BLOCKED` *(source implementation `IMPLEMENTED`; `.NET 8` xUnit tests awaiting Windows CI)*

---

### CHG-2026-12-23-004 — Phase 2 Milestone B: Unified Provider Router & Adapters
- **Date:** 2026-12-23
- **Commit Hash:** Unavailable (no `.git` directory in container)
- **Changed Files:**
  - Created: `Nova.Core/Intelligence/NovaProviderRouting.cs`, `GeminiProviderAdapter.cs`, `OpenAiProviderAdapter.cs`, `AnthropicProviderAdapter.cs`, `OllamaProviderAdapter.cs`, `WindowsNotchPro/Services/SettingsCredentialResolver.cs`, `tests/Nova.Core.Tests/NovaProviderRoutingTests.cs`
  - Updated: `Nova.Core/Providers/NovaProviderRegistry.cs`, `Nova.Core/Intelligence/NovaIntelligenceContracts.cs`, `ARCHITECTURE.md`, `FEATURE_MATRIX.md`, `PROJECT_STATUS.md`, `SECURITY_MODEL.md`, `CHANGELOG.md`, `TEST_REPORT.md`, `docs/development/PHASE_TRACKER.md`, `docs/development/CHANGE_IMPACT_LOG.md`
- **Reason for Change:** Implement Phase 2 Milestone B only — one consistent `UnifiedProviderRouter` integrating Gemini, OpenAI, Anthropic, and Ollama with model-aware capabilities, explicit fallback, streaming/cancellation, header auth, and encrypted credential reuse.
- **Features Affected:** Additive `Nova.Core.Intelligence` routing/adapter layer and `SettingsCredentialResolver` bridge. Existing `AiBrainService`, `GeminiLiveVoiceService`, `SettingsService`, `SettingsStore`, `SecurityVault`, `MainWindow.xaml.cs`, `WindowsNotch/`, and release workflows preserved unchanged.
- **Potential Regressions:** Low; additive components with backwards-compatible optional parameters on `IntelligenceRequest`, `IntelligenceResponse`, and `StreamingEvent`. Primary unverified risk is `.NET 8` compilation on Windows CI until pushed.
- **Tests Executed:** `python3 scripts/validate-project-docs.py` (passed: `files=14 links=77 feature_statuses=108 phase_statuses=16`), Python C# lexer/using/CS1626/security check (passed: 115 `Nova.Core` types, 0 duplicates, 0 missing `using`, 0 CS1626 risks, 0 `?key=`, 0 direct tool execution, all 10 files balanced), `npm test` (56/56 passed), `npm run lint` (passed), `npm run build` (passed). `.NET 8` xUnit tests not runnable on Linux.
- **Verification Status:** `BLOCKED` *(source adapters `IMPLEMENTED`; `.NET 8` xUnit tests awaiting Windows CI)*

---

### CHG-2026-12-23-003 — Phase 2 Milestone A: Unified Intelligence Core Contracts
- **Date:** 2026-12-23
- **Commit Hash:** Unavailable (no `.git` directory in container)
- **Changed Files:**
  - Created: `Nova.Core/Intelligence/NovaIntelligenceContracts.cs`, `tests/Nova.Core.Tests/NovaIntelligenceContractsTests.cs`, `docs/development/PHASE_2_ARCHITECTURE_DESIGN.md`
  - Updated: `ARCHITECTURE.md`, `PROJECT_STATUS.md`, `FEATURE_MATRIX.md`, `ROADMAP.md`, `docs/development/PHASE_TRACKER.md`, `CHANGELOG.md`, `DECISIONS.md`, `docs/development/CHANGE_IMPACT_LOG.md`, `TEST_REPORT.md`
- **Reason for Change:** Complete Phase 2 Milestone A only — establish shared, zero-NuGet intelligence contracts and architecture boundaries before implementing Milestones B–G.
- **Features Affected:** Adds new `Nova.Core.Intelligence` namespace and tests. No existing desktop UI (`WindowsNotchPro`), legacy `WindowsNotch/`, provider runtime code, DPAPI keys, `NovaToolActionGate`, or release workflows were altered.
- **Potential Regressions:** Minimal; additive contracts only. Main risk is unverified `.NET 8` compilation on Windows CI until pushed.
- **Tests Executed:** `python3 scripts/validate-project-docs.py` (passed: `files=14 links=77 feature_statuses=105 phase_statuses=16`), Python C# lexer/using/collision check (passed: 101 `Nova.Core` types, 0 duplicates, 0 `WindowsNotchPro` collisions, 0 missing `using`), `npm test` (56/56 passed), `npm run lint` (passed), `npm run build` (passed). `.NET 8` xUnit tests not runnable on Linux.
- **Verification Status:** `BLOCKED` *(source contracts `IMPLEMENTED`; `.NET 8` xUnit tests awaiting Windows CI)*

---

### CHG-2026-12-23-002 — Permanent Documentation, Governance & Change Tracking System
- **Date:** 2026-12-23
- **Commit Hash:** Unavailable (no `.git` directory in container)
- **Changed Files:**
  - Created: `README.md`, `CHANGELOG.md`, `PROJECT_STATUS.md`, `ROADMAP.md`, `ARCHITECTURE.md`, `DECISIONS.md`, `CONTRIBUTING.md`, `AGENTS.md`, `docs/development/PHASE_TRACKER.md`, `docs/development/CHANGE_IMPACT_LOG.md`, `docs/development/RELEASE_CHECKLIST.md`, `scripts/validate-project-docs.py`, `.github/workflows/validate-docs.yml`
  - Updated: `FEATURE_MATRIX.md`, `SECURITY_MODEL.md`, `TEST_REPORT.md`
- **Reason for Change:** Establish permanent, evidence-based self-documentation and lightweight CI doc validation without starting Phase 2.
- **Features Affected:** Documentation, developer/AI-agent governance, PR validation workflow. No application source code, settings, encrypted keys, or release workflows modified.
- **Potential Regressions:** Low. Only new Markdown files, one stdlib Python script, and one read-only GitHub Actions workflow were added.
- **Tests Executed:** `python3 scripts/validate-project-docs.py`, `npm test`, `npm run lint`, `npm run build` (recorded in `TEST_REPORT.md`).
- **Verification Status:** `TESTED` *(GitHub Actions trigger for `validate-docs.yml` pending branch push)*

---

### CHG-2026-12-23-001 — Phase 0 Baseline Restoration & Phase 1 Audit
- **Date:** 2026-12-23
- **Commit Hash:** Unavailable (addresses CI run `50762076333` on reported commit `bd6e25ce`)
- **Changed Files:**
  - Updated: `tests/Nova.Core.Tests/NovaVoiceTests.cs` (added `using Nova.Core.Security;`)
  - Updated: `Nova.Core/Security/NovaToolActionGate.cs` (added `"bypassConfirm"` and `"bypass_confirm"` to `ModelBypassArgNames`)
  - Created: `FEATURE_MATRIX.md`, `SECURITY_MODEL.md`, `TEST_REPORT.md`
- **Reason for Change:** Fix CS0103 compilation error (`NovaToolActionGate` not found) in `NovaVoiceTests.cs` and close a latent model-bypass flag gap discovered during static inspection; produce Phase 1 architecture and feature audit.
- **Features Affected:** `Nova.Core` security gate (`NovaToolActionGate`), `Nova.Core.Tests` voice security tests, audit documentation.
- **Potential Regressions:** Low. Adding `"bypassConfirm"` and `"bypass_confirm"` only tightens rejection of unauthorized model-supplied flags.
- **Tests Executed:** `npm test` (56/56 passed), `npm run lint` (passed), `npm run build` (passed), Python `Nova.Core` namespace/using & brace checks (passed). `dotnet test` not runnable in Linux container.
- **Verification Status:** `BLOCKED` *(source fixes `IMPLEMENTED`; Windows `.NET 8` CI execution pending)*

---

### CHG-2026-12-20-001 — NOVA v5.0.1 Unreleased Voice Hotfix & Safe Release Workflow
- **Date:** 2026-12-20
- **Commit Hash:** Unavailable (no `.git` directory in container)
- **Changed Files:**
  - Added: `Nova.Core/Voice/NovaVoiceContracts.cs`, `tests/Nova.Core.Tests/NovaVoiceTests.cs`, `docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`, `RELEASE_NOTES_v5.0.1.md`
  - Updated: `WindowsNotchPro/MainWindow.xaml.cs`, `MainWindow.xaml`, `UnifiedWorkspaceWindow.xaml`, `Services/GeminiLiveVoiceService.cs`, `Services/WinMmAudioIO.cs`, `Services/SettingsService.cs`, `Services/NovaUpdateService.cs`, `.github/workflows/build-windows-release.yml`, `installer/NOVA-Setup.iss`, `build_windows_exe.bat`, `Nova.Core/Nova.Core.csproj`, `WindowsNotchPro/WindowsNotchPro.csproj`, `WindowsNotchPro/app.manifest`, `NovaUpdater/NovaUpdater.csproj`, `NovaUpdater/app.manifest`, `package.json`, `server.ts`, `src/`, `tests/backendApi.test.ts`, `tests/notchServices.test.ts`, `WINDOWS_NOTCH_GUIDE.md`, `UPDATES_AND_RELEASE_GUIDE.md`
- **Reason for Change:** Replace `Win + H` Voice Typing with native Gemini Live Voice, enforce honest WinMM mic diagnostics, use `x-goog-api-key` header auth, route voice tool calls through `NovaToolActionGate` with honest audit statuses, and stop automatic release publishing on ordinary pushes.
- **Features Affected:** Voice input/output, audio lifecycle, settings key lookup, voice tool auditing, CI release pipeline, installer versioning, active version metadata (`5.0.1`).
- **Potential Regressions:** Requires live Windows 10/11 testing for microphone open/disconnect, speaker output, Level-3 modal confirmation, SAPI suppression during live sessions, and upgrade over `v5.0.0`.
- **Tests Executed:** `npm test` (56/56 passed), `npm run lint` (passed), `npm run build` (passed), Python XML/XAML handler/brace/grep checks (passed). `.NET 8` build/xUnit/Inno Setup pending Windows CI.
- **Verification Status:** `BLOCKED` *(pending Windows `.NET 8` CI and hardware runtime verification)*
