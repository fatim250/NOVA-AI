# ARCHITECTURE — NOVA System Architecture

**Baseline Version:** `5.0.1` (unreleased hotfix metadata)  
**Last Updated:** 2026-12-23  
**Related Docs:** [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md) | [`SECURITY_MODEL.md`](SECURITY_MODEL.md) | [`DECISIONS.md`](DECISIONS.md) | [`docs/development/PHASE_2_ARCHITECTURE_DESIGN.md`](docs/development/PHASE_2_ARCHITECTURE_DESIGN.md) | [`docs/NOVA_4_6_UNIFIED_ARCHITECTURE.md`](docs/NOVA_4_6_UNIFIED_ARCHITECTURE.md)

---

## 1. High-Level Boundaries

NOVA consists of four distinct boundaries that share concepts without collapsing runtime responsibilities:

1. **Shared Core (`Nova.Core`, `net8.0`, zero external NuGet dependencies)**
   - Cross-platform business logic, security gates, voice state contracts, memory/activity stores, migration engine, provider registry, companion registry, update security, module registry, and DI container.
2. **Windows Desktop Host (`WindowsNotchPro` → `NOVA.exe`, `net8.0-windows10.0.19041.0`)**
   - Single canonical Windows application (`Local\NOVA_Unified_SingleInstance`, `%LocalAppData%\NOVA`).
   - Owns WPF/Win32 UI (`MainWindow`, `UnifiedWorkspaceWindow`), DPAPI secrets, WinMM audio I/O, WinRT media, system telemetry, and host-side action execution.
   - Legacy `WindowsNotch/` (`v4.5.0`) remains frozen in the repository solely as migration/reference material.
3. **Out-of-Process Updater (`NovaUpdater` → `NovaUpdater.exe`, `net8.0-windows`)**
   - Applies staged, SHA-256-verified, lineage-checked `NOVA` packages while `NOVA.exe` is closed.
4. **Web Simulator & Backend API (`src/` + `server.ts`, React 19 / TypeScript / Express 4)**
   - Interactive simulator and HTTP API preview (38 routes). Explicitly reports `nativeWindowsExecution: false` and never replaces the Windows desktop runtime.
5. **Future Independent Agent Skills Boundary (Phase 11, `NOT_STARTED`)**
   - Optional standalone skill packages (Developer, Research, Productivity) for agent marketplaces such as Agensi. Must never turn the full desktop app into a skill or expose private desktop files.

---

## 2. Core Modules (`Nova.Core/`)

| Namespace | File | Responsibilities |
|---|---|---|
| `Nova.Core.Companion` | `NovaCompanionRegistry.cs` | LAN pairing lockout, capability bitmasks, revocation, 25 MB upload cap |
| `Nova.Core.Intelligence` | `NovaIntelligenceContracts.cs`, `NovaProviderRouting.cs`, `GeminiProviderAdapter.cs`, `OpenAiProviderAdapter.cs`, `AnthropicProviderAdapter.cs`, `OllamaProviderAdapter.cs`, `StructuredMemoryBridge.cs`, `ControlledContextManager.cs`, `UnifiedConversationEngine.cs` | Phase 2 Milestone A shared contracts + Milestone B `UnifiedProviderRouter`, `ProviderModelCatalog`, `ModelDiscoveryCache`, `IProviderCredentialResolver`, 4 provider adapters + Milestone C `StructuredMemoryBridge` (wrapping `NovaStructuredMemoryStore`), `ControlledContextManager` (`ContextBudgetEstimator`), and `UnifiedConversationEngine` |
| `Nova.Core.Memory` | `NovaMemoryAndActivityStore.cs` | `NovaStructuredMemoryStore`, `NovaActivityHistoryStore`, `PrivacyOperatingMode` |
| `Nova.Core.Migration` | `NovaLegacyMigrationService.cs` | `NovaUnifiedPaths`, backup, plaintext secret stripping, v470 migration, rollback |
| `Nova.Core.Modules` | `NovaModuleSystem.cs` | `NovaServiceContainer` (DI), fail-closed `NovaModuleRegistry`, `INovaModule` |
| `Nova.Core.Orchestration` | `NovaOrchestrationEngine.cs` | `NovaEventBus`, `DeveloperIntelligenceService`, `AdaptiveWorkspaceEngine`, `NovaCoreOrchestrator` |
| `Nova.Core.Permissions` | `NovaPermissionAndAutonomyContracts.cs` | `CorePermissionLevel` (L1/L2/L3), payload-hash verification, `ValidateRuntimeVerification` |
| `Nova.Core.Platform` | `NovaPlatformAbstractions.cs` | `INovaPlatformCapabilities`, `PlatformCapabilityProbe`, OS mapping |
| `Nova.Core.Providers` | `NovaProviderRegistry.cs` | Provider presets, deprecated model filtering, HTTPS/query-key guard, redacted HTTP errors |
| `Nova.Core.Security` | `NovaSecurityPrimitives.cs`, `NovaToolActionGate.cs` | `NovaSecretRedactor`, `NovaPromptInjectionShield`, `NovaPayloadIntegrity`, `NovaToolActionGate` |
| `Nova.Core.Updates` | `NovaUpdateSecurity.cs` | Trusted hosts, SemVer, Zip-Slip guard, SHA-256, `ValidateProductLineage` |
| `Nova.Core.Voice` | `NovaVoiceContracts.cs` | `NovaVoiceState`, `NovaMicOpenDiagnostic`, `NovaVoiceDiagnostics`, `NovaVoiceStateTracker`, `NovaVoiceSessionCoordinator` |

---

## 3. Desktop Service Dependency Graph

```text
App.xaml.cs (Single-instance mutex)
  └── MainWindow.xaml.cs (NovaServiceContainer + NovaModuleRegistry)
        ├── SettingsService ──► SettingsStore ──► NativeInterop (DPAPI) + NovaLegacyMigrationService
        ├── AuditLogger ──► %LocalAppData%\NOVA\audit.jsonl (NovaSecretRedactor)
        ├── SecurityVault ──► %LocalAppData%\NOVA\vault.bin (DPAPI)
        ├── AiBrainService ──► SettingsService + NovaProviderRegistry + NovaToolActionGate
        ├── SettingsCredentialResolver ──► SettingsService (bridges DPAPI keys into Nova.Core.Intelligence)
        ├── GeminiLiveVoiceService ──► SettingsService + PcmAudioRecorder + PcmAudioPlayer + NovaVoiceStateTracker
        │                              └── ToolExecutor ──► MainWindow.ExecuteAiToolAsync ──► NovaToolActionGate
        ├── NovaAutonomyEngine ──► SafeAppManager + SafeFileManager + AuditLogger
        ├── NovaContextIntelligenceService ──► NovaStructuredMemoryStore + NovaActivityHistoryStore
        ├── NovaCoreOrchestratorService ──► NovaEventBus + AdaptiveWorkspaceEngine + DeveloperIntelligenceService
        ├── SystemControlService / SafeAppManager / SafeFileManager / AudioBrightnessService / SystemTelemetryService
        ├── MediaController / NotificationService / WeatherService / WritingAssistantService
        ├── PhoneLinkService ──► DocumentWriterService.GetNonOverwritingPath + NovaCompanionRegistry
        ├── ContactsAndMessagingService / CompanionServer / UserProfileService
        ├── NovaUpdateService ──► NovaUpdateSecurity ──► NovaUpdater.exe
        └── UnifiedWorkspaceWindow ──► SettingsService, AiBrainService, NovaAutonomyEngine,
                                       NovaContextIntelligenceService, UserProfileService
```

*Known duplication to consolidate in Phase 2–3:* `PrivacyOperatingMode`, `AdaptiveWorkspaceMode`, `NovaCoreOrchestrator`, and `NovaEventTopic` exist in both `Nova.Core` and `WindowsNotchPro/Services/`.

---

## 4. Primary Data Flows

### Text Prompt & Tool Execution
```text
User prompt → MainWindow.ExecuteUserPromptAsync
  → CommandParser (local deterministic commands) OR AiBrainService.AskAsync (header-auth provider call)
  → Tool call request → MainWindow.ExecuteAiToolAsync
    → NovaModuleRegistry.HasRequiredPermission (fail closed)
    → NovaToolActionGate.Evaluate (bypass check + allowlist + L1/L2/L3)
    → Explicit Level-3 Dispatcher confirmation (when required)
    → Host service execution → AuditLogger (redacted JSONL)
```

### Live Voice Session
```text
CollapsedMicBtn / VoiceListenButton → MainWindow.VoiceListen_Click
  → NovaVoiceDiagnostics.CheckLaunchEligibility (Gemini key + voice module check)
  → GeminiLiveVoiceService.StartLiveAsync (x-goog-api-key header WebSocket)
  → PcmAudioPlayer.Open(24 kHz) & PcmAudioRecorder.Open(16 kHz)
  → ONLY on success → NovaVoiceState.Listening
  → Bounded Channel<byte[]> mic upload + ReceiveLoop playback/transcripts
  → Dispatcher.BeginInvoke updates UI state, waveform RMS, and transcripts (SAPI suppressed while active)
  → Voice tool calls → MainWindow.ExecuteAiToolAsync → ClassifyToolAuditStatus (denied/failed/executed)
```

### Startup Migration & Persistence
```text
SettingsService() → NovaLegacyMigrationService.RunIfNeeded(%LocalAppData%\NOVA)
  → Detect %LocalAppData%\WindowsNotchPro and %AppData%\WindowsNotch
  → Timestamped backup under %LocalAppData%\NOVA\backups\
  → Merge settings (preserve DPAPI blobs, strip plaintext secret fields)
  → Copy companion data files without deleting legacy folders
  → Write idempotent migration-v470.json marker (supports RollbackMigration)
```

---

## 5. Provider Integrations

| Provider | Transport | Auth Header | Tool Calling | Live Voice |
|---|---|---|---|---|
| Google Gemini | HTTPS REST + WSS | `x-goog-api-key` | Yes | Yes |
| OpenAI | HTTPS REST | `Authorization: Bearer` | Yes | No |
| Anthropic | HTTPS REST | `x-api-key` | Yes | No |
| DeepSeek | HTTPS REST | `Authorization: Bearer` | Yes | No |
| OpenRouter | HTTPS REST | `Authorization: Bearer` | Yes | No |
| Ollama | Loopback HTTP (`127.0.0.1:11434`) | None | No | No |

---

## 6. Release & Packaging Pipeline

- **Verification CI**: `.github/workflows/verify-p0-windows.yml` (`pull_request`, `workflow_dispatch`, read-only permissions).
- **Documentation CI**: `.github/workflows/validate-docs.yml` (lightweight Python stdlib validator on PRs/pushes, read-only permissions).
- **Release Pipeline**: `.github/workflows/build-windows-release.yml` (builds/tests/verifies assets on pushes without publishing; publishes strictly on `refs/tags/v*` or manual `workflow_dispatch` with `publish_release: true`, blocking tag overwrites).
