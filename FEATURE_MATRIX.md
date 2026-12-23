# FEATURE_MATRIX — NOVA Feature Inventory & Status

**Baseline Version:** `5.0.1` (unreleased hotfix metadata; `v5.0.0` remains latest release)  
**Last Updated:** 2026-12-23  
**Related Docs:** [`ARCHITECTURE.md`](ARCHITECTURE.md) | [`SECURITY_MODEL.md`](SECURITY_MODEL.md) | [`PROJECT_STATUS.md`](PROJECT_STATUS.md) | [`docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`](docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md)

> **Strict Status Values:** `NOT_STARTED` | `PLANNED` | `IN_PROGRESS` | `IMPLEMENTED` | `TESTED` | `VERIFIED` | `BLOCKED` | `REGRESSION`  
> Never label a feature `VERIFIED` simply because its code exists or compiles. Never confuse `IMPLEMENTED` (code exists) with `TESTED` (automated tests passed) or `VERIFIED` (automated tests + runtime checks passed).

---

## 1. Feature Inventory

| Feature | Owner / Module | Implementation Status | Test Status | Runtime Verification Status | Known Limitations | Related Source Files |
|---|---|---|---|---|---|---|
| Shared `Nova.Core` zero-NuGet core library | `Nova.Core` | `IMPLEMENTED` | `BLOCKED` | `NOT_STARTED` | xUnit pending Windows `.NET 8` CI (`NovaVoiceTests.cs` import fix applied) | `Nova.Core/Nova.Core.csproj`, 12 `.cs` modules |
| Unified desktop shell (`NOVA.exe`) | `WindowsNotchPro` | `IMPLEMENTED` | `TESTED` | `NOT_STARTED` | XML/XAML 49/49 handlers & TS parity passed; WPF runtime pending | `WindowsNotchPro/App.xaml.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs` |
| Unified Workspace Window (5 tabs) | `WindowsNotchPro` | `IN_PROGRESS` | `TESTED` | `NOT_STARTED` | Missing Memory edit/delete, Integrations Hub, and Developer Workspace tabs | `WindowsNotchPro/UnifiedWorkspaceWindow.xaml`, `UnifiedWorkspaceWindow.xaml.cs` |
| Multi-provider AI routing | `AiBrainService` + `NovaProviderRegistry` | `IMPLEMENTED` | `TESTED` | `NOT_STARTED` | Needs provider health/latency metrics and automated fallback chain (Phase 2 Milestones B–F) | `WindowsNotchPro/Services/AiBrainService.cs`, `Nova.Core/Providers/NovaProviderRegistry.cs` |
| Unified Intelligence Core — Milestone A contracts | `Nova.Core.Intelligence` | `IMPLEMENTED` | `BLOCKED` | `NOT_STARTED` | Contracts & boundary interfaces implemented; Milestones B–G paused pending review; xUnit awaiting Windows `.NET 8` CI | `Nova.Core/Intelligence/NovaIntelligenceContracts.cs`, `tests/Nova.Core.Tests/NovaIntelligenceContractsTests.cs`, `docs/development/PHASE_2_ARCHITECTURE_DESIGN.md` |
| Native Gemini Live Voice (replaces `Win + H`) | `GeminiLiveVoiceService` + `NovaVoiceContracts` | `IMPLEMENTED` | `BLOCKED` | `NOT_STARTED` | `NovaVoiceTests.cs` awaiting Windows CI; hardware mic/speaker tests pending; no `IVoiceProvider` yet | `WindowsNotchPro/Services/GeminiLiveVoiceService.cs`, `WinMmAudioIO.cs`, `Nova.Core/Voice/NovaVoiceContracts.cs` |
| Layered Memory & Activity Store | `NovaMemoryAndActivityStore` + `NovaContextIntelligenceService` | `IN_PROGRESS` | `BLOCKED` | `NOT_STARTED` | Missing full 5-layer review/edit/delete/TTL UI workflows (Phase 3) | `Nova.Core/Memory/NovaMemoryAndActivityStore.cs`, `WindowsNotchPro/Services/NovaContextIntelligenceService.cs` |
| User Profile Service | `UserProfileService` | `IN_PROGRESS` | `NOT_STARTED` | `NOT_STARTED` | Limited editable profile fields in workspace UI | `WindowsNotchPro/Services/UserProfileService.cs` |
| Autonomous Task Center | `NovaAutonomyEngine` | `IMPLEMENTED` | `TESTED` | `NOT_STARTED` | TS parity tested; WPF runtime pending | `WindowsNotchPro/Services/NovaAutonomyEngine.cs` |
| Core Orchestrator & Event Bus | `NovaOrchestrationEngine` + `NovaCoreOrchestratorService` | `IN_PROGRESS` | `BLOCKED` | `NOT_STARTED` | 4 type names shadowed between `Nova.Core` and `WindowsNotchPro/Services/` | `Nova.Core/Orchestration/NovaOrchestrationEngine.cs`, `WindowsNotchPro/Services/NovaCoreOrchestratorService.cs` |
| Fail-closed Permission Gate & Security Vault | `NovaToolActionGate` + `NovaModuleRegistry` + `SecurityVault` | `IMPLEMENTED` | `TESTED` | `NOT_STARTED` | TS static checks passed; `bypassConfirm`/`bypass_confirm` added; `.NET` xUnit & L3 modal runtime pending | `Nova.Core/Security/NovaToolActionGate.cs`, `Nova.Core/Modules/NovaModuleSystem.cs`, `WindowsNotchPro/Services/SecurityVault.cs`, `AuditLogger.cs` |
| Encrypted Settings & Legacy Migration | `SettingsService` + `SettingsStore` + `NovaLegacyMigrationService` | `IMPLEMENTED` | `BLOCKED` | `NOT_STARTED` | v4.5/v4.6/v4.7 fixture xUnit tests pending Windows CI; DPAPI runtime pending | `WindowsNotchPro/Services/SettingsService.cs`, `SettingsStore.cs`, `Nova.Core/Migration/NovaLegacyMigrationService.cs` |
| App & File Management | `SafeAppManager` + `SafeFileManager` + `SystemControlService` | `IMPLEMENTED` | `TESTED` | `NOT_STARTED` | TS parity checks passed; Windows runtime pending | `WindowsNotchPro/Services/SafeAppManager.cs`, `SafeFileManager.cs`, `SystemControlService.cs`, `CommandParser.cs` |
| Media Transport Controls | `MediaController` | `IN_PROGRESS` | `NOT_STARTED` | `NOT_STARTED` | Play/Pause/Prev/Next wired; lyrics/session metadata services unwired | `WindowsNotchPro/Services/MediaController.cs` |
| Audio & Brightness Control | `AudioBrightnessService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | Requires Windows hardware verification | `WindowsNotchPro/Services/AudioBrightnessService.cs` |
| System Telemetry | `SystemTelemetryService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | Requires Windows hardware verification | `WindowsNotchPro/Services/SystemTelemetryService.cs` |
| Notifications Banner (`Reply` / `Dismiss`) | `NotificationService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | No live Windows Action Center listener in unified host | `WindowsNotchPro/Services/NotificationService.cs` |
| Writing Assistant (inline typo fix) | `WritingAssistantService` | `IN_PROGRESS` | `NOT_STARTED` | `NOT_STARTED` | Inline typo chip wired; global rewrite hotkey/modal not wired | `WindowsNotchPro/Services/WritingAssistantService.cs` |
| Weather Service | `WeatherService` | `IN_PROGRESS` | `NOT_STARTED` | `NOT_STARTED` | Background refresh wired on module toggle; no weather readout UI | `WindowsNotchPro/Services/WeatherService.cs` |
| Phone Link, Contacts & Companion Server | `PhoneLinkService` + `ContactsAndMessagingService` + `CompanionServer` | `IN_PROGRESS` | `BLOCKED` | `NOT_STARTED` | No pairing code/device UI or contacts viewer UI; `NovaCompanionRegistry` xUnit pending CI | `WindowsNotchPro/Services/PhoneLinkService.cs`, `ContactsAndMessagingService.cs`, `CompanionServer.cs`, `Nova.Core/Companion/NovaCompanionRegistry.cs` |
| Document Writer (`.docx` / safe writer) | `DocumentWriterService` | `IN_PROGRESS` | `NOT_STARTED` | `NOT_STARTED` | Only `GetNonOverwritingPath` is called by `PhoneLinkService`; writer methods unwired | `WindowsNotchPro/Services/DocumentWriterService.cs` |
| Windows UI Automation | `WindowsUiAutomationService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | Declared & referenced only by unwired services; password field block implemented | `WindowsNotchPro/Services/WindowsUiAutomationService.cs` |
| Clipboard History | `ClipboardHistoryService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | Dormant: not instantiated or wired in `MainWindow` / `UnifiedWorkspaceWindow` | `WindowsNotchPro/Services/ClipboardHistoryService.cs` |
| File Shelf / Drop Zone | `FileShelfService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | Dormant: not instantiated or wired in unified host | `WindowsNotchPro/Services/FileShelfService.cs` |
| Global Hotkeys | `GlobalHotkeyService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | Dormant: not instantiated or wired in unified host | `WindowsNotchPro/Services/GlobalHotkeyService.cs` |
| System Tray Icon | `TrayIconService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | Dormant: not instantiated or wired in unified host | `WindowsNotchPro/Services/TrayIconService.cs` |
| Messaging Intelligence (native) | `NovaMessagingIntelligenceService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | Dormant in `WindowsNotchPro`; web TS engine tested in `notchServices.test.ts` | `WindowsNotchPro/Services/NovaMessagingIntelligenceService.cs`, `src/utils/novaMessagingIntelligence.ts` |
| Media Session & Lyrics Services | `MediaSessionService` + `MediaMetadataLyricsService` | `IMPLEMENTED` | `NOT_STARTED` | `NOT_STARTED` | Dormant: not instantiated or wired in unified host | `WindowsNotchPro/Services/MediaSessionService.cs`, `MediaMetadataLyricsService.cs` |
| Platform Capabilities Probe | `WindowsPlatformCapabilities` | `IMPLEMENTED` | `BLOCKED` | `NOT_STARTED` | Not registered in DI container; core probe xUnit pending Windows CI | `WindowsNotchPro/Services/WindowsPlatformCapabilities.cs`, `Nova.Core/Platform/NovaPlatformAbstractions.cs` |
| Built-in Updater & Bootstrapper | `NovaUpdateService` + `NovaUpdater` | `IMPLEMENTED` | `TESTED` | `NOT_STARTED` | TS/lineage checks passed; live Windows upgrade/rollback pending | `WindowsNotchPro/Services/NovaUpdateService.cs`, `NovaUpdater/Program.cs`, `Nova.Core/Updates/NovaUpdateSecurity.cs` |
| Web Simulator & Express API (38 routes) | `src/` + `server.ts` | `IMPLEMENTED` | `TESTED` | `VERIFIED` | Runs in web mode only (`nativeWindowsExecution: false`) | `src/`, `server.ts`, `tests/notchServices.test.ts`, `tests/backendApi.test.ts` |
| Documentation Governance & Validator | `scripts/validate-project-docs.py` + `validate-docs.yml` | `IMPLEMENTED` | `TESTED` | `NOT_STARTED` | GitHub Actions trigger pending branch push | `scripts/validate-project-docs.py`, `.github/workflows/validate-docs.yml` |
| Specialist Agents Graph (Phase 7) | Planned | `PLANNED` | `NOT_STARTED` | `NOT_STARTED` | Not yet built in `Nova.Core` | See [`ROADMAP.md`](ROADMAP.md) |
| Agent Skills & Agensi Integration (Phase 11) | Planned | `PLANNED` | `NOT_STARTED` | `NOT_STARTED` | Must remain separate from desktop releases | See [`ROADMAP.md`](ROADMAP.md) |
| Developer Extensibility SDK (Phase 12) | Planned | `PLANNED` | `NOT_STARTED` | `NOT_STARTED` | Small versioned capability SDK planned | See [`ROADMAP.md`](ROADMAP.md) |

---

## 2. Preserved Phase 1 Audit Findings

### Duplicate Service Files (`WindowsNotch/` frozen legacy vs `WindowsNotchPro/` unified)
17 filenames appear in both projects (`BlurHelper.cs`, `CommandParser.cs`, `ContactsAndMessagingService.cs`, `DocumentWriterService.cs`, `MediaController.cs`, `NotificationService.cs`, `NovaAutonomyEngine.cs`, `NovaCoreOrchestratorService.cs`, `NovaMessagingIntelligenceService.cs`, `NovaUpdateService.cs`, `PhoneLinkService.cs`, `SafeAppManager.cs`, `SettingsStore.cs`, `WeatherService.cs`, `WindowsPlatformCapabilities.cs`, `WindowsUiAutomationService.cs`, `WritingAssistantService.cs`). Per project rules, `WindowsNotch/` remains frozen until unified parity is verified.

### Shadowed Public Type Names (`Nova.Core` vs `WindowsNotchPro/Services/`)
1. `PrivacyOperatingMode` (`Nova.Core.Memory` vs `WindowsNotchPro.Services`)
2. `AdaptiveWorkspaceMode` (`Nova.Core.Orchestration` vs `WindowsNotchPro.Services`)
3. `NovaCoreOrchestrator` (`Nova.Core.Orchestration` vs `WindowsNotchPro.Services`)
4. `NovaEventTopic` (`Nova.Core.Orchestration` vs `WindowsNotchPro.Services`)

### Unwired Services Preserved in `WindowsNotchPro/Services/`
`ClipboardHistoryService.cs`, `FileShelfService.cs`, `GlobalHotkeyService.cs`, `MediaMetadataLyricsService.cs`, `MediaSessionService.cs`, `NovaMessagingIntelligenceService.cs`, `TrayIconService.cs`, `WindowsPlatformCapabilities.cs`, plus writer methods in `DocumentWriterService.cs` and `WindowsUiAutomationService.cs`.

### Additional Metadata & Legacy References
- `metadata.json` still carries legacy name `"WindowsNotch Pro"` (preserved per workspace constraint).
- `WindowsNotchPro/Services/NativeInterop.cs` retains Credential Provider constants `"WindowsNotchPro_Vault"` and `"\\\\.\\pipe\\WindowsNotchUnlock"`.
- `.github/workflows/verify-p0-windows.yml` still uses display label `"NOVA-AI 4.7 Priority 0"`.
- Detailed historical voice root-cause matrix lives in [`docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`](docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md).
