# CHANGE_IMPACT_LOG — Development Change Ledger

Every meaningful change must append a row or entry recording affected files, rationale, regression risks, executed tests, and verification status.

**Strict Status Values:** `NOT_STARTED` | `PLANNED` | `IN_PROGRESS` | `IMPLEMENTED` | `TESTED` | `VERIFIED` | `BLOCKED` | `REGRESSION`

---

## Entries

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
