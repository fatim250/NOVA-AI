# CHANGELOG

All notable changes to NOVA are documented in this file.

- **Released** entries correspond strictly to existing release notes and tags (`v5.0.0` and earlier).
- **Unreleased** entries have **not** been published as a GitHub Release yet.
- Dates are recorded only when known from verified context; historical release dates are omitted rather than invented.

---

## [Unreleased] — 5.0.1 Hotfix & Governance Baseline

### Added
- **Phase 2 Milestone D — Controlled Tool Orchestration (`Nova.Core.Intelligence`)**: Added `ControlledToolOrchestrator : IToolOrchestrator`, `IToolExecutorAdapter`, `IToolApprovalPrompter`, capability discovery with honest unavailable reasons, argument/URL/path/shell-key validation, `NovaToolActionGate` + `NovaModuleRegistry` checks, `NovaPermissionEvaluator` payload-hash approval binding and non-model verification enforcement, secret-redacted audit ledger, `NovaEventBus` emission, pre-execution `BuildPlan(...)`, and `tests/Nova.Core.Tests/NovaToolOrchestratorTests.cs` (`5` xUnit tests).
- **Signature NOVA Eyes & Upgraded Experience (Web + Native WPF Control)**: Added lightweight compositor-only `NovaEyes` (`src/components/nova-ui/NovaEyes.tsx`) and native WPF `NovaEyesControl` (`WindowsNotchPro/Controls/NovaEyesControl.xaml` + `.cs`) supporting all 9 real states (`idle`, `listening`, `thinking`, `responding`, `executing`, `success`, `warning`, `error`, `paused`) with reduced-motion toggle and zero camera/tracking access. Upgraded `NovaCommandCenter` (8-destination nav, honest system status strip, eye state binding), `NovaAiWorkspaceView` (safe JSX code formatting, regenerate response, expandable context/execution details), and `NovaTaskCenterView` (status filter tabs).
- **Phase 2 Milestone C — Unified Conversation Engine & Context Manager**: Added `StructuredMemoryBridge` (wrapping existing `NovaStructuredMemoryStore` with privacy/approval guards), `ControlledContextManager` + conservative `ContextBudgetEstimator` (known/unknown context limits, system-instruction preservation, sensitive metadata exclusion), `UnifiedConversationEngine` (lifecycle, duplicate `RequestId` guard, bounded streaming/cancellation/timeout, partial-response isolation, legacy history import), idempotent untrusted-context wrapping, and `tests/Nova.Core.Tests/NovaConversationEngineTests.cs`. Preserved `AiBrainService`, `GeminiLiveVoiceService`, and existing UI.
- **Phase 2 Milestone B — Unified Provider Router & Adapters**: Added `UnifiedProviderRouter`, `ProviderModelCatalog`, `ModelDiscoveryCache`, `IProviderCredentialResolver`, `IProviderEndpointResolver`, `GeminiProviderAdapter`, `OpenAiProviderAdapter`, `AnthropicProviderAdapter`, `OllamaProviderAdapter` (`Nova.Core/Intelligence/`), `WindowsNotchPro/Services/SettingsCredentialResolver.cs`, and deterministic mock-HTTP tests (`tests/Nova.Core.Tests/NovaProviderRoutingTests.cs`). Preserved `AiBrainService`, `GeminiLiveVoiceService`, and DPAPI-encrypted settings; DeepSeek/OpenRouter adapters and Milestone C conversation engine integration are not started yet.
- **Phase 2 Milestone A — Unified Intelligence Core Contracts**: Added `Nova.Core/Intelligence/NovaIntelligenceContracts.cs` (reusing `NovaProviderRegistry`, `NovaProviderErrorKind`, `CorePermissionLevel`, `CoreVerificationStatus`, `PrivacyOperatingMode`, `NovaSecretRedactor`, and `NovaPromptInjectionShield`), `tests/Nova.Core.Tests/NovaIntelligenceContractsTests.cs`, and `docs/development/PHASE_2_ARCHITECTURE_DESIGN.md`. Milestones B–G are intentionally paused pending review.
- **Documentation & Governance System**: Added `README.md`, `CHANGELOG.md`, `PROJECT_STATUS.md`, `ROADMAP.md`, `ARCHITECTURE.md`, `DECISIONS.md`, `CONTRIBUTING.md`, `AGENTS.md`, `docs/development/PHASE_TRACKER.md`, `docs/development/CHANGE_IMPACT_LOG.md`, `docs/development/RELEASE_CHECKLIST.md`, `scripts/validate-project-docs.py`, and `.github/workflows/validate-docs.yml`.
- **Phase 1 Audit Deliverables**: Added `FEATURE_MATRIX.md`, `SECURITY_MODEL.md`, and `TEST_REPORT.md` documenting verified vs unverified features, shadowing types, and unwired services.
- **Voice Core Contracts**: Added `Nova.Core/Voice/NovaVoiceContracts.cs` (`NovaVoiceState`, `NovaMicFailureKind`, `NovaMicOpenDiagnostic`, `NovaVoiceDiagnostics`, `NovaVoiceStateTracker`, `NovaVoiceSessionCoordinator`).
- **Voice Unit Tests**: Added `tests/Nova.Core.Tests/NovaVoiceTests.cs` covering toggle/duplicate suppression, WinMM mic failure diagnostics, mid-session disconnects, cancellation epochs, key reuse/non-Gemini checks, and honest tool audit classification.
- **Hotfix Docs & Release Notes Draft**: Added `RELEASE_NOTES_v5.0.1.md` and `docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`.

### Changed
- **Native Voice Integration (`WindowsNotchPro/MainWindow.xaml.cs`, `MainWindow.xaml`, `UnifiedWorkspaceWindow.xaml`)**: Connected `CollapsedMicBtn` and `VoiceListenButton` directly to `GeminiLiveVoiceService` (`StartLiveAsync()` / `Stop()`), marshaled events via `Dispatcher.BeginInvoke`, suppressed SAPI TTS while Live Voice is active, drove pill waveforms from PCM RMS level, and routed typed prompts to active live sessions.
- **WinMM Audio & Live Voice Lifecycle (`WinMmAudioIO.cs`, `GeminiLiveVoiceService.cs`)**: Added `waveInGetNumDevs()`, `waveInGetErrorTextW()`, partial-failure cleanup, `WimClose` (`0x3BF`) disconnect handling offloaded from callback thread, bounded `Channel<byte[]>` upload loop, and strict mic/output verification before reporting `Listening`.
- **Settings Key Fallback (`SettingsService.cs`)**: `GetApiKey()` now falls back to `GetApiKeyForProvider(Current.AiProvider)` when `EncryptedApiKeyBase64` is empty.
- **Release Workflow Safety (`.github/workflows/build-windows-release.yml`)**: Ordinary pushes to `main`/`master` build, test, and upload artifacts only; publishing is gated on `refs/tags/v*` or manual `workflow_dispatch` with `publish_release: true`, refuses to overwrite existing release tags, installs Inno Setup 6 if absent, compiles `NOVA-Setup-v<ver>-win-x64.exe`, generates `.sha256` sidecars for both `.zip` and `.exe`, and fails if any advertised asset is missing or empty.
- **Installer Override Support (`installer/NOVA-Setup.iss`)**: Wrapped `MyAppVersion` in `#ifndef MyAppVersion` so CI `/DMyAppVersion=$ver` overrides apply cleanly.
- **Active Version Metadata**: Updated active version references from `5.0.0` to `5.0.1` across `.csproj`, `.manifest`, `package.json`, `server.ts`, `src/`, `build_windows_exe.bat`, `installer/NOVA-Setup.iss`, and guides (preserving `RELEASE_NOTES_v5.0.0.md`).

### Fixed
- **Preview vs Native Windows Desktop Parity (`WindowsNotchPro/`)**: Resolved the mismatch where the React web preview (`src/components/NovaCommandCenter.tsx`) rendered the full 8-section workspace while native `NOVA.exe` only showed a compact notch pill and a 5-tab `UnifiedWorkspaceWindow`. Added shared `WindowsNotchPro/Services/NovaDesktopHostState.cs` wrapping the single `UnifiedProviderRouter` + `UnifiedConversationEngine` + `SettingsCredentialResolver` (with zero duplicate engines or settings stores), upgraded `UnifiedWorkspaceWindow.xaml`/`.cs` (`1180×760`, DPI work-area clamped) to all 8 primary sections (`Home`, `Chat`, `Tasks`, `Memory`, `Skills`, `Voice`, `System`, `Updates`) plus `Providers`, `Audit`, and `Settings` wired to live services with 4 `NovaEyesControl` instances (`WorkspaceNovaEyes`, `HomeHeroNovaEyes` `168×74`, `ChatNovaEyes`, `VoiceHeroNovaEyes`), added `CollapsedWorkspaceBtn` to the Floating Notch pill, wired `TrayIconService` with safe hide-on-close lifecycle, routed conversational prompts through `UnifiedConversationEngine` (falling back to `AiBrainService` for tool calls/non-router providers), and added parity test #58 (`npm test`: `58/58` passed). Version remains `5.0.1`; native Windows WPF build, DPI rendering, and screenshots remain pending Windows CI/hardware.
- **WindowsNotchPro UI Regression — Signature Eyes, Sizing & Readable Controls (`WindowsNotchPro/`)**: Integrated `Controls/NovaEyesControl` directly into `MainWindow.xaml` (`TuckNovaEyes` `62×28`, `CollapsedNovaEyes` `68×32`, `ExpandedNovaEyes` `112×50`) and `UnifiedWorkspaceWindow.xaml` (`WorkspaceNovaEyes` `84×38`), replacing the legacy `2×2.6 DIP` dot ellipses. Upgraded `NovaEyesControl` to a `<Viewbox>` smoked-glass visor (`104×46` virtual) with natural idle blinking, all 9 real states, `ShowFrameProperty`, `ReducedMotionProperty`, and zero camera/tracking access. Wired `ResolveCurrentEyeState()` / `ApplyNovaEyesState()` and `HeaderProviderBadgeText` in `MainWindow.xaml.cs`, restored work-area/DPI-clamped sizing (`CollapsedWidth = 344`, `ExpandedWidth = 620`, `MinExpandedHeightDip = 520`, `ExpandedCardScroll`), upgraded button/input/typography styles in `App.xaml` (`36–42 DIP` heights, `36×36` icon buttons, `13–15 DIP` primary / `11.5–12 DIP` secondary text, `NovaFocusVisualStyle`), fixed a malformed Lock button hex color (`#2A F43F5E` → `#2AF43F5E`), enlarged autonomy timeline/module buttons, enlarged `UnifiedWorkspaceWindow.xaml` (`940×620`, `36 DIP` inputs), and added regression test coverage in `tests/notchServices.test.ts` (`57/57` passing). Version remains `5.0.1`; live Windows WPF build, DPI rendering, and screenshots remain pending Windows CI/hardware.
- **CI Compilation Error (`50762076333`)**: Added missing `using Nova.Core.Security;` in `tests/Nova.Core.Tests/NovaVoiceTests.cs` so `NovaToolActionGate` resolves cleanly.
- **Win+H Voice Typing Bug**: Removed `ToggleWindowsVoiceTyping()` (`VK_LWIN + VK_H`) and unused `keybd_event` import from `WindowsNotchPro/MainWindow.xaml.cs`.

### Security
- **Model Bypass Rejection**: Added `"bypassConfirm"` and `"bypass_confirm"` to `NovaToolActionGate.ModelBypassArgNames` (`Nova.Core/Security/NovaToolActionGate.cs`).
- **Gemini WebSocket Header Auth**: Replaced `?key=` query-string auth in `GeminiLiveVoiceService.cs` with `x-goog-api-key` request header.
- **Honest Voice Tool Auditing**: Wired `GeminiLiveVoiceService.ToolExecutor = ExecuteAiToolAsync` and replaced unconditional `"allowed"` audit logs with `NovaVoiceDiagnostics.ClassifyToolAuditStatus(...)`.

### Removed
- `ToggleWindowsVoiceTyping()` Windows Voice Typing shortcut fallback from `WindowsNotchPro/MainWindow.xaml.cs` (no user features removed; existing legacy services remain preserved).

---

## [5.0.0] — Released (Premium Edition)

Source: [`RELEASE_NOTES_v5.0.0.md`](RELEASE_NOTES_v5.0.0.md)

### Added
- `UnifiedWorkspaceWindow.xaml` / `.xaml.cs` with Fluent dark/light sidebar (`Tasks`, `Memory`, `Providers`, `Audit`, `Settings`).
- Compact smoked-glass collapsed pill (`276` DIP), maximized-window Aurora Voice Orb tuck (`82` DIP, `SetWinEventHook` + 180 ms debounce), collapsible `GlassFinishDrawer`, inline Live Typo-Fix Chip, and notification `Reply`/`Dismiss` actions.

### Changed
- Consolidated version metadata across `Nova.Core`, `WindowsNotchPro` (`NOVA.exe`), `NovaUpdater`, `package.json`, `server.ts`, `installer/NOVA-Setup.iss`, and workflows to `5.0.0`.

### Fixed
- Fixed `v4.6.0` Per-Monitor V2 DPI header clipping and dark square outer frame on `AllowsTransparency="True"` layered WPF windows.

### Known Issues Recorded Post-Release
- Microphone button still invoked Windows Voice Typing (`Win + H`) instead of `GeminiLiveVoiceService`.
- Release workflow silently skipped Inno Setup if `iscc` was absent, shipping `v5.0.0` without the advertised `.exe` installer or its `.sha256` sidecar (see [`docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`](docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md)).

---

## [4.6.0] — Released (The Unified Edition)

Source: [`RELEASE_NOTES_v4.6.0.md`](RELEASE_NOTES_v4.6.0.md)

### Added
- Consolidated `WindowsNotch` and `WindowsNotchPro` into canonical `NOVA.exe` (`%LocalAppData%\NOVA`, `Local\NOVA_Unified_SingleInstance`, `NOVA_Desktop`).
- Added `NovaServiceContainer` and `NovaModuleRegistry` (`Nova.Core/Modules/NovaModuleSystem.cs`).
- Added `NovaLegacyMigrationService` with timestamped backups, plaintext secret stripping, and rollback (`Nova.Core/Migration/NovaLegacyMigrationService.cs`).
- Added `NovaUpdateSecurity.ValidateProductLineage` blocking legacy package overwrites of unified `NOVA.exe`.
- Migrated `WeatherService`, `WritingAssistantService`, `DocumentWriterService`, `ContactsAndMessagingService`, `PhoneLinkService`, and `UserProfileService` into `WindowsNotchPro/Services/`.
- Added `/api/unified/modules` and `/api/unified/migration-status` backend routes.

---

## [4.5.0] — Released (Shared `Nova.Core` Edition)

Source: [`RELEASE_NOTES_v4.5.0.md`](RELEASE_NOTES_v4.5.0.md)

### Added
- Extracted zero-NuGet `Nova.Core` (`Security`, `Orchestration`, `Memory`, `Permissions`, `Providers`, `Updates`, `Companion`, `Platform`).
- Added `tests/Nova.Core.Tests` (xUnit), `tests/backendApi.test.ts`, privacy posture indicators, and `gemini-4-live` default alignment.

### Removed
- Removed 5 dead zero-import React components (`AuditLogView.tsx`, `DesktopSimulator.tsx`, `MemoryBufferView.tsx`, `SecurityVaultModal.tsx`, `SourceCodeView.tsx`).

---

## Earlier Releases (v3.2.0 – v4.4.1)

Historical per-version release notes are preserved verbatim at repository root:
- [`RELEASE_NOTES_v4.4.1.md`](RELEASE_NOTES_v4.4.1.md), [`RELEASE_NOTES_v4.4.0.md`](RELEASE_NOTES_v4.4.0.md)
- [`RELEASE_NOTES_v4.3.0.md`](RELEASE_NOTES_v4.3.0.md), [`RELEASE_NOTES_v4.2.0.md`](RELEASE_NOTES_v4.2.0.md), [`RELEASE_NOTES_v4.1.0.md`](RELEASE_NOTES_v4.1.0.md)
- [`RELEASE_NOTES_v3.9.0.md`](RELEASE_NOTES_v3.9.0.md) through [`RELEASE_NOTES_v3.2.0.md`](RELEASE_NOTES_v3.2.0.md)
