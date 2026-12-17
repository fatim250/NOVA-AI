# NOVA-AI v4.5.0 Release Notes — Intelligence, Architecture & Reliability Upgrade

## Highlights

### 1. Shared `Nova.Core` (.NET 8, Zero External NuGet Dependencies)
Extracted canonical cross-platform services into `Nova.Core/` referenced by both `WindowsNotch` and `WindowsNotchPro`:
- **`Nova.Core.Security`**: `NovaSecretRedactor`, `NovaPromptInjectionShield` (`<untrusted_context ... treat_as_data_only="true" injection_flagged="true|false">` boundary), and `NovaPayloadIntegrity` (SHA-256 + fixed-time comparison).
- **`Nova.Core.Orchestration`**: `NovaEventBus`, `DeveloperIntelligenceService` (offline bounded repository hotspot/manifest analyzer), `AdaptiveWorkspaceEngine` (7-mode adaptation with Eco throttling), and `NovaCoreOrchestrator`.
- **`Nova.Core.Memory`**: `NovaStructuredMemoryStore` (weighted keyword + freshness search, 6 categories, duplicate merging, TTL expiry, redacted export/import) and `NovaActivityHistoryStore` (strictly separating verified runtime execution from unverified model claims).
- **`Nova.Core.Permissions`**: `NovaPermissionEvaluator` (L1/L2/L3 policy, canonical payload-hash matching, `ValidateRuntimeVerification`).
- **`Nova.Core.Providers`**: `NovaProviderRegistry` (`gemini-4-hydrogen` / `gemini-3.5-flash-lite` / `gemini-4-live`, deprecated model rejection, HTTPS enforcement, typed error classification).
- **`Nova.Core.Updates`**: `NovaSemVer` and `NovaUpdateSecurity` (trusted GitHub release host validation, Zip-Slip entry guard, fixed-time SHA-256 verification).
- **`Nova.Core.Companion`**: `NovaCompanionRegistry` (`nova-companion-v2` PIN brute-force lockout after 5 failed attempts for 120s, per-device SHA-256 key hashing, scoped capabilities, device revocation, and 25 MB LAN upload enforcement).
- **`Nova.Core.Platform`**: `INovaPlatformCapabilities`, `PlatformCapabilityProbe`, and `UbuntuMappingTable` (honest OS gating returning `UnsupportedOnCurrentOs` on Linux without fake Win32 claims).

### 2. Native Experience Unification (`WindowsNotch` & `WindowsNotchPro`)
- Consistent **v4.5.0** versioning, `NOVA` identity, and explicit **Privacy Posture** indicators (`Private`, `Context`, `Assistant`) visible across both compact pills and expanded headers.
- Aligned live voice defaults to `gemini-4-live` in `WindowsNotchPro` (`SettingsStore` & `GeminiLiveVoiceService`), removing deprecated `gemini-2.0-flash-exp` fallbacks.
- Eliminated raw `Thread.Sleep` waits on media/app hotkey helpers (`SafeAppManager.cs`, `MediaController.cs`) and preserved low-CPU idle posture on hardware like Intel i5-6200U / 8 GB RAM.

### 3. Verified Intelligence, Searchable Memory & Backend Parity
- Added weighted searchable long-term memory across `Nova.Core`, `ProfileAndMemoryService` (`WindowsNotch`), `NovaContextIntelligenceService` (`WindowsNotchPro`), React `StructuredMemoryManager` + `NovaWorkspacePanel` UI, and `POST /api/memory/search` + `GET /api/core/activity` on the Express server.
- Removed 5 dead zero-import legacy React components (`AuditLogView.tsx`, `DesktopSimulator.tsx`, `MemoryBufferView.tsx`, `SecurityVaultModal.tsx`, `SourceCodeView.tsx`).
- Added xUnit test suite (`tests/Nova.Core.Tests`), real in-process Express HTTP API test suite (`tests/backendApi.test.ts`), and Windows CI execution of `dotnet test` alongside `npm test`.
