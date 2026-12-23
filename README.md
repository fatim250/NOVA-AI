# NOVA — Personal Intelligence System

NOVA is a privacy-controlled, modular, security-gated desktop intelligence workspace for **Windows 10/11**, built around one canonical **.NET 8 WPF** executable (`NOVA.exe`), a shared zero-NuGet core library (`Nova.Core`), an out-of-process updater (`NovaUpdater.exe`), and a companion **React + TypeScript + Express** web simulator.

> **Current state:** Version metadata is `5.0.1` (unreleased hotfix prepared on top of released `v5.0.0`). See [`PROJECT_STATUS.md`](PROJECT_STATUS.md) and [`TEST_REPORT.md`](TEST_REPORT.md) for verified vs pending checks.

---

## Product Vision

Evolve NOVA into a reliable, transparent, user-controlled personal intelligence system inspired by the practical utility of JARVIS, FRIDAY, E.D.I.T.H., Ultron, Vision, and DUM-E — strictly grounded in realistic, testable software capabilities where the **user remains the final authority**.

**Product Principle:** NOVA must be intelligent enough to help, capable enough to act, disciplined enough to ask permission, transparent enough to explain itself, and reliable enough to earn user trust.

---

## Supported Features (Actual Repository Evidence)

> Exact per-feature implementation, test, and runtime status lives in [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md).

- **Unified Windows Desktop Shell (`WindowsNotchPro` → `NOVA.exe`)**: Compact smoked-glass pill, Per-Monitor V2 DPI layout, maximized-window Aurora Voice Orb tuck, single-instance mutex (`Local\NOVA_Unified_SingleInstance`), and 5-tab `UnifiedWorkspaceWindow` (`Tasks`, `Memory`, `Providers`, `Audit`, `Settings`).
- **Native Gemini Live Voice**: `GeminiLiveVoiceService` + `PcmAudioRecorder`/`PcmAudioPlayer` (`WinMmAudioIO.cs`) + `Nova.Core/Voice/NovaVoiceContracts.cs` wired to the native microphone button (replaces `Win + H` Voice Typing). Uses `x-goog-api-key` header authentication, encrypted key reuse across providers, strict mic-open verification, bounded PCM streaming, epoch guards, and SAPI fallback outside live sessions. *(Windows hardware runtime verification pending.)*
- **Multi-Provider AI Routing**: Google Gemini, OpenAI, Anthropic, DeepSeek, OpenRouter, and local Ollama (`AiBrainService.cs` + `NovaProviderRegistry.cs`) with header-only authentication, HTTPS enforcement (loopback HTTP allowed for Ollama), and redacted error classification.
- **Security & Fail-Closed Permissions**: `NovaModuleRegistry` fails closed until permissions are granted; `NovaToolActionGate` enforces default-deny tool allowlisting, model-bypass rejection (including `bypassConfirm`/`bypass_confirm`), and Level-3 confirmation for destructive/high-impact actions; `NovaSecretRedactor` redacts logs and errors; `NovaPromptInjectionShield` fences untrusted context.
- **Encrypted Settings & Safe Legacy Migration**: DPAPI-protected API keys and `vault.bin` under `%LocalAppData%\NOVA` with atomic writes, backups, and automatic idempotent migration (`NovaLegacyMigrationService`) from legacy `%AppData%\WindowsNotch` and `%LocalAppData%\WindowsNotchPro`.
- **Autonomy, Memory & Core Orchestration**: `NovaAutonomyEngine`, `NovaStructuredMemoryStore`, `NovaActivityHistoryStore`, `NovaEventBus`, `AdaptiveWorkspaceEngine`, and `DeveloperIntelligenceService`.
- **Out-of-Process Updater (`NovaUpdater.exe`)**: HTTPS allowlist, SemVer comparison, Zip-Slip defense, SHA-256 verification, optional Authenticode check, and product lineage protection (`NOVA` blocks legacy `WindowsNotch`/`WindowsNotchPro` overwrites).
- **Web Simulator & Backend API (`src/` + `server.ts`)**: Interactive React/TypeScript preview and 38 Express API routes (`nativeWindowsExecution: false`).

*Honest note on dormant code:* Several services exist in `WindowsNotchPro/Services/` without active UI wiring (`ClipboardHistoryService`, `FileShelfService`, `GlobalHotkeyService`, `TrayIconService`, `MediaSessionService`, `MediaMetadataLyricsService`, `NovaMessagingIntelligenceService`, `WindowsPlatformCapabilities`), and `WindowsNotch/` is preserved as the frozen legacy `v4.5.0` project. See [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md).

---

## Technology Stack

| Layer | Technology |
|---|---|
| Shared Core | C# / .NET 8 (`Nova.Core`, zero external NuGet packages) |
| Desktop Host | .NET 8 WPF + WinForms + WinRT SMTC + Win32/WinMM (`WindowsNotchPro` → `NOVA.exe`, `net8.0-windows10.0.19041.0`) |
| Updater | .NET 8 (`NovaUpdater` → `NovaUpdater.exe`, `net8.0-windows`) |
| Installer | Inno Setup 6+ (`installer/NOVA-Setup.iss`, per-user `PrivilegesRequired=lowest`) |
| Desktop Tests | xUnit (`tests/Nova.Core.Tests`) |
| Web Simulator & API | React 19, TypeScript, Tailwind CSS v4, Vite 8, Express 4 (`src/`, `server.ts`) |
| Web Tests | Node built-in test runner via `tsx --test` (`tests/notchServices.test.ts`, `tests/backendApi.test.ts`) |
| CI / Validation | GitHub Actions (`.github/workflows/`), Python 3 stdlib doc validator (`scripts/validate-project-docs.py`) |

---

## Screenshots

No verified runtime screenshots are committed in this repository (`src/assets/images/` contains wallpapers and album artwork assets only). Screenshots will be added only after capturing genuine Windows 10/11 runtime builds.

---

## Installation & Development

### Web Simulator (Linux / macOS / Windows)

```bash
npm ci          # or: npm install
npm test        # runs TypeScript & backend API tests (56 tests)
npm run lint    # tsc --noEmit
npm run build   # builds Vite production bundle to dist/
npm run dev     # starts Express + Vite dev server on port 3000
```

### Native Windows Desktop (Windows 10/11, .NET 8 SDK required)

```powershell
# Build & test shared core
dotnet build Nova.Core\Nova.Core.csproj -c Release
dotnet test tests\Nova.Core.Tests\Nova.Core.Tests.csproj -c Release

# Build unified desktop app & updater
dotnet build WindowsNotchPro\WindowsNotchPro.csproj -c Release
dotnet build NovaUpdater\NovaUpdater.csproj -c Release

# Package portable ZIP (requires Windows + .NET 8 SDK)
.\build_windows_exe.bat
```

### Documentation Validation (Python 3 stdlib only)

```bash
python3 scripts/validate-project-docs.py
```

---

## Platform & Compatibility Requirements

- **Native Desktop (`NOVA.exe`)**: Windows 10 (1809 / build 17763+) or Windows 11 x64. Hardware microphone required for live voice. Optional cloud API keys (Gemini required for full-duplex Live Voice; OpenAI/Anthropic/DeepSeek/OpenRouter optional; Ollama runs locally).
- **Web Simulator**: Runs on Linux, macOS, and Windows with Node.js 20+. **Cannot** execute native Windows Win32/DPAPI/WinMM operations or compile WPF binaries.
- **Hardware Minimum Consideration**: Target optimization baseline is Intel Core i5-6200U / 8 GB RAM / integrated or entry-level discrete graphics.

---

## Project Documentation Map

| Document | Purpose |
|---|---|
| [`PROJECT_STATUS.md`](PROJECT_STATUS.md) | Current version, phase, blockers, health, and next milestone |
| [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md) | Evidence-based feature inventory using strict status enums |
| [`ROADMAP.md`](ROADMAP.md) | Phases 0–14 priorities, dependencies, and acceptance criteria |
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | System architecture, dependencies, data flow, and boundaries |
| [`SECURITY_MODEL.md`](SECURITY_MODEL.md) | Enforced security controls, permission tiers, and limits |
| [`CHANGELOG.md`](CHANGELOG.md) | Chronological history distinguishing released vs unreleased changes |
| [`TEST_REPORT.md`](TEST_REPORT.md) | Exact test commands, counts, build results, and limitations |
| [`DECISIONS.md`](DECISIONS.md) | Architecture Decision Records (ADRs) |
| [`CONTRIBUTING.md`](CONTRIBUTING.md) | Conventions, testing rules, branch practices, and doc requirements |
| [`AGENTS.md`](AGENTS.md) | Mandatory rules for AI coding agents working on NOVA |
| [`docs/development/PHASE_TRACKER.md`](docs/development/PHASE_TRACKER.md) | Phase-by-phase tracker with status and evidence |
| [`docs/development/CHANGE_IMPACT_LOG.md`](docs/development/CHANGE_IMPACT_LOG.md) | Per-change risk, regression, and verification log |
| [`docs/development/RELEASE_CHECKLIST.md`](docs/development/RELEASE_CHECKLIST.md) | Release gate checklist for packaging, signing, and rollback |

### Historical & Domain Docs Preserved
- [`WINDOWS_NOTCH_GUIDE.md`](WINDOWS_NOTCH_GUIDE.md)
- [`UPDATES_AND_RELEASE_GUIDE.md`](UPDATES_AND_RELEASE_GUIDE.md)
- [`docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`](docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md)
- [`docs/NOVA_4_6_UNIFIED_ARCHITECTURE.md`](docs/NOVA_4_6_UNIFIED_ARCHITECTURE.md)
- [`docs/NOVA_4_5_ARCHITECTURE_AND_AUDIT.md`](docs/NOVA_4_5_ARCHITECTURE_AND_AUDIT.md)
- [`docs/NOVA_INDEPENDENT_ARCHITECTURE.md`](docs/NOVA_INDEPENDENT_ARCHITECTURE.md)
- [`docs/NOVA_NEXT_GENERATION_AUDIT.md`](docs/NOVA_NEXT_GENERATION_AUDIT.md)
- [`docs/MESSAGING_INTELLIGENCE.md`](docs/MESSAGING_INTELLIGENCE.md)
