# NOVA-AI 4.5.0 — Architecture, Deep Repository Audit & Cross-Platform Specification

## Phase 1: Verified Feature Matrix (React Simulator vs WindowsNotch vs WindowsNotchPro)

| Subsystem | React Web Simulator & Express Server | WindowsNotch (.NET 8 WPF) | WindowsNotchPro (.NET 8 WPF, Product: NOVA) |
| :--- | :--- | :--- | :--- |
| **Shared `Nova.Core` Library** | Paralleled by TypeScript engines (`novaCoreArchitecture.ts`, `novaPhase3Engine.ts`, `novaNextGenOrchestrator.ts`) | `<ProjectReference Include="..\Nova.Core\Nova.Core.csproj" />` (zero NuGet deps) | `<ProjectReference Include="..\Nova.Core\Nova.Core.csproj" />` (zero NuGet deps) |
| **Privacy Modes & Prompt Shield** | `PrivacyModeController` (`PRIVATE` / `CONTEXT` / `ASSISTANT`) + `attributeAndSanitizeContext` | `NovaPhase3IntelligenceService` + `ProfileAndMemoryService.SanitizeUntrustedContext` → `NovaPromptInjectionShield` | `NovaContextIntelligenceService` → `NovaPromptInjectionShield` + explicit pill badge |
| **Verified Autonomy & Approvals** | `AutonomyEngine` + L1/L2/L3 canonical SHA-256 payload hashing | `NovaAutonomyEngine` (delegates hashing & secret redaction to `Nova.Core`) | `NovaAutonomyEngine` (delegates hashing & secret redaction to `Nova.Core`) |
| **Searchable 6-Category Memory** | `StructuredMemoryManager.searchEntries()` + Workspace UI search + `POST /api/memory/search` | `ProfileAndMemoryService.SearchStructuredMemories()` + `VerifiedActivityStore` | `NovaContextIntelligenceService.SearchStructuredMemories()` + `VerifiedActivityStore` |
| **AI Providers & Live Voice** | `@google/genai` server proxy (`gemini-4-hydrogen`, `gemini-4-live`, multi-provider routes) | `GeminiLiveService` (`gemini-3.8-live`) + multi-provider REST | `AiBrainService` + `GeminiLiveVoiceService` (`gemini-4-live` normalized via `NovaProviderRegistry`) |
| **Native OS Window/KeepAwake** | Simulated browser desktop stage (honestly reports `nativeWindowsExecution: false`) | `WindowsPlatformCapabilities` (`Win32Native.GetOpenDesktopWindows`, `SetThreadExecutionState`) | `WindowsPlatformCapabilities` (`WindowsUiAutomationService.DiscoverAccessibleWindows`, `SystemTelemetryService`) |
| **Android LAN Companion** | Status disclosure in `DEVICE_INTEGRATION_REGISTRY` | `PhoneLinkService` (`nova-companion-v2`, `NovaCompanionRegistry` lockout/revocation/25 MB cap) | Not bundled (`WindowsNotch`-exclusive LAN Phone Link feature) |
| **Updater (`NovaUpdater`)** | `GET /api/updates/check` + `novaUpdateEngine.ts` (inspects GitHub Releases API) | `NovaUpdateService` + `NovaUpdater.exe` (delegates SemVer/URL/Zip-Slip to `NovaUpdateSecurity`) | `NovaUpdateService` + `NovaUpdater.exe` (delegates SemVer/URL/Zip-Slip to `NovaUpdateSecurity`) |
| **Dead Code Audit (v4.5.0)** | Removed 5 unreferenced legacy TSX views (`AuditLogView`, `DesktopSimulator`, `MemoryBufferView`, `SecurityVaultModal`, `SourceCodeView`) | Duplicate orchestrator/redactor/SemVer logic consolidated into `Nova.Core` | Fixed deprecated `gemini-2.0-flash-exp` fallback & aligned `4.5.0` UI identity |

---

## Phase 2: `Nova.Core` Architecture Boundaries

`Nova.Core` targets `net8.0` with **zero NuGet dependencies** so it builds cleanly on Windows, Linux CI, and future headless services without WPF/Win32 coupling:
- `Nova.Core.Security`: Redaction of API keys/bearer tokens, `<untrusted_context>` prompt-injection wrapping with detection signals, and SHA-256 fixed-time payload verification.
- `Nova.Core.Orchestration`: Bounded typed event bus (`NovaEventBus`), read-only offline repository scanner (`DeveloperIntelligenceService`), and 7-mode workspace adaptation (`AdaptiveWorkspaceEngine`).
- `Nova.Core.Memory`: Searchable weighted 6-category memory (`NovaStructuredMemoryStore`) and verified execution ledger (`NovaActivityHistoryStore`) that rejects model-only hallucinated claims as verified proof.
- `Nova.Core.Permissions`: L1/L2/L3 policy evaluation (`NovaPermissionEvaluator`).
- `Nova.Core.Providers`: Provider descriptors, deprecated model guards, HTTPS validation, and error classification (`NovaProviderRegistry`).
- `Nova.Core.Updates`: SemVer parsing/prerelease sorting, trusted GitHub download host enforcement, Zip-Slip entry check, and release note sanitization (`NovaUpdateSecurity`).
- `Nova.Core.Companion`: LAN pairing PIN lockout, hashed token issuance, scoped capabilities, device revocation, and upload byte validation (`NovaCompanionRegistry`).
- `Nova.Core.Platform`: OS abstraction contract (`INovaPlatformCapabilities`) + Linux capability mapping (`UbuntuMappingTable`).

---

## Phase 5: Android Companion Architecture Foundation (`nova-companion-v2`)

**Honest Implementation Status**:
- **Implemented in Windows/Core (`v4.5.0`)**:
  - `Nova.Core.Companion.NovaCompanionRegistry` + `WindowsNotch.Services.PhoneLinkService` implement protocol `nova-companion-v2`.
  - Brute-force protection: **5 failed PIN attempts trigger a 120-second lockout** (`HTTP 429`) and automatic PIN rotation.
  - Per-device SHA-256 token storage (`Bearer` / `X-Notch-Pair-Key`), granular scopes (`CompanionCapability`: `ReadBattery`, `MirrorNotifications`, `SendFiles`, `SendClipboardLinks`, `RingPhone`), instant device revocation (`/revoke`), and strict **25 MB LAN file upload cap** (`MaxLanUploadBytes`).
- **Not Yet Implemented (`NativeAndroidAppImplemented => false`)**:
  - No native Kotlin/Jetpack Compose Android APK exists in this repository yet. Future Android development connects directly to the LAN discovery UDP port `47621` and HTTP endpoints on `47622` using Android Keystore for the shared pairing secret.

---

## Phase 6: Linux / Ubuntu Foundation Architecture

Implemented in `Nova.Core.Platform.PlatformCapabilityProbe` & `UbuntuMappingTable`:
- On non-Windows hosts (`!OperatingSystem.IsWindows()`), `PlatformCapabilityProbe` returns explicit `PlatformOperationStatus.UnsupportedOnCurrentOs` results instead of stubbing success or invoking Win32 P/Invoke.
- Concrete Ubuntu desktop mapping documented for future native Linux target:
  - Active Window Discovery → GNOME Shell D-Bus / X11 `_NET_ACTIVE_WINDOW` / wlroots foreign-toplevel
  - Ephemeral Window Capture → `xdg-desktop-portal` (`org.freedesktop.portal.ScreenCast` + PipeWire)
  - Media Transport → MPRIS2 D-Bus (`org.mpris.MediaPlayer2.Player`)
  - Notifications & Quick Actions → `org.freedesktop.Notifications` + AT-SPI2
  - Credential Storage → `libsecret` (`org.freedesktop.secrets`)
  - Keep-Awake Inhibition → `org.freedesktop.ScreenSaver` / `systemd-inhibit`
  - Signed Package Updates → `gpg` / `minisign` detached signature + SHA-256 manifest verification

---

## Phase 7: Modest Hardware Optimization Profile (`Intel i5-6200U / 8 GB RAM / AMD Radeon R7 M340`)

1. Eliminated raw `Thread.Sleep` holds on media/app hotkey helpers (`SafeAppManager.cs`, `MediaController.cs`), replacing them with scoped `ManualResetEventSlim.Wait(timeout)`.
2. Bounded in-memory event bus (`maxHistory: 120`), structured memory entries (`120-150`), and dev scanner depth/file limits (`maxDepth: 4`, `maxFiles: 450`, `<= 256 KB` per file) to prevent GC spikes under 8 GB RAM.
3. Enforced `EcoLowCpu` (`backgroundPollingPaused = true`, `continuousScreenPolling = false`) automatically in `Focus`, `Private`, and battery-powered modes so Dual-Core ULV CPUs remain quiet and thermal-cool.
4. Verified native animation budgets avoid continuous software bitmap churn on entry-level GPUs (R7 M340 / HD 520).
