# ROADMAP — NOVA Personal Intelligence System

This roadmap governs phased evolution from baseline `v5.0.1` into a modular, secure, testable personal intelligence system. Detailed per-phase tracking lives in [`docs/development/PHASE_TRACKER.md`](docs/development/PHASE_TRACKER.md).

**Sequencing rule:** Do not start Phase 2 until Phase 0 Windows `.NET 8` CI is confirmed green. After baseline restoration, prioritize **Phases 2, 3, 5, and 10** before expanding into additional integrations. Keep Agensi skill packaging (Phase 11) independent from desktop releases.

---

## Priority Overview

| Phase | Name | Priority | Status | Dependencies |
|---|---|---|---|---|
| Phase 0 | Restore Verified Baseline | P0 | `BLOCKED` | Windows `.NET 8` CI run on Phase 0 fixes |
| Phase 1 | Full Feature & Architecture Audit | P0 | `IMPLEMENTED` | None |
| Governance | Documentation & Change Tracking System | P0 | `TESTED` | Phase 1 |
| Phase 2 | Unified Intelligence Core | P1 | `IN_PROGRESS` | Phase 0 green *(Milestone A contracts done; B–G paused for review)* |
| Phase 3 | Layered Memory & Reasoning Pipeline | P1 | `PLANNED` | Phase 2 |
| Phase 4 | Lightweight Event-Driven Awareness | P2 | `PLANNED` | Phase 2, Phase 3 |
| Phase 5 | Reliable Voice Core & `IVoiceProvider` | P1 | `IN_PROGRESS` | Phase 0 green, Windows mic testing |
| Phase 6 | Device & Context Integration Hub | P2 | `PLANNED` | Phase 2, Phase 4 |
| Phase 7 | Bounded Specialist Agents | P2 | `PLANNED` | Phase 2, Phase 3, Phase 9 |
| Phase 8 | Decision Quality & Evidence Grounding | P2 | `PLANNED` | Phase 2, Phase 3 |
| Phase 9 | Practical Reversible Automation | P2 | `PLANNED` | Phase 3, Phase 6 |
| Phase 10 | Unified Premium NOVA Experience | P1 | `PLANNED` | Phase 2, Phase 3, Phase 5 |
| Phase 11 | Agent Skills & Agensi Distribution | P3 | `PLANNED` | Phase 2; independent from desktop releases |
| Phase 12 | Developer Extensibility SDK | P3 | `PLANNED` | Phase 2, Phase 6 |
| Phase 13 | Testing & Release Engineering | P0 (ongoing) | `IN_PROGRESS` | All active phases |
| Phase 14 | Performance & Reliability (i5-6200U / 8 GB) | P1 (ongoing) | `PLANNED` | Phase 4, Phase 5, Phase 10 |

---

## Phase Acceptance Criteria & Evidence

### Phase 0 — Restore a Verified Baseline (`BLOCKED`)
- **Criteria:** `Nova.Core`, `Nova.Core.Tests`, `WindowsNotchPro`, and `NovaUpdater` compile in Release on `windows-latest`; zero xUnit failures; `npm test`, `npm run lint`, and `npm run build` pass; `v5.0.0` remains untouched.
- **Current evidence:** Source fixes done (`using Nova.Core.Security;` in `NovaVoiceTests.cs`, `bypassConfirm`/`bypass_confirm` in `NovaToolActionGate.cs`); local JS/TS checks green (56/56). Pending Windows `.NET 8` CI execution.

### Phase 1 — Full Feature & Architecture Audit (`IMPLEMENTED`)
- **Criteria:** Complete inventory, dependency graph, UI wiring, provider, persistence, security, migration, packaging, missing-feature, and duplicate-code reports recorded without overclaiming implementation.
- **Current evidence:** [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md), [`ARCHITECTURE.md`](ARCHITECTURE.md), [`SECURITY_MODEL.md`](SECURITY_MODEL.md), and [`docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`](docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md).

### Phase 2 — Unified Intelligence Core (`IN_PROGRESS`)
- **Criteria:** Provider-neutral interface in `Nova.Core`; unified provider selection, fallback chain, capability detection, latency/health tracking, structured responses, error recovery without erasing history; resolve shadowed `Nova.Core` ↔ `WindowsNotchPro` types; zero plaintext keys and no unnecessary key re-entry.
- **Current evidence:** Milestones A (contracts & architecture), B (`UnifiedProviderRouter` + Gemini/OpenAI/Anthropic/Ollama adapters + `SettingsCredentialResolver`), and C (`UnifiedConversationEngine`, `ControlledContextManager`, `StructuredMemoryBridge`) are implemented with xUnit tests. Milestones D–G remain `NOT_STARTED` pending review and Windows `.NET 8` CI verification.

### Phase 3 — Layered Memory & Reasoning Pipeline (`PLANNED`)
- **Criteria:** 5-layer memory (conversation, active task, approved preferences, project/workspace, searchable activity) with review/edit/delete/TTL UI; explicit pipeline separating planned, attempted, and verified actions.

### Phase 4 — Lightweight Event-Driven Awareness (`PLANNED`)
- **Criteria:** Event subscriptions with debouncing and rate limits (foreground app, approved notifications, health, task outcomes, voice state, connectivity); pause/disable controls and privacy posture enforcement; no continuous screen/audio capture without explicit authorization.

### Phase 5 — Reliable Voice Core (`IN_PROGRESS`)
- **Criteria:** Native mic button runs Gemini Live Voice (no `Win + H`); `IVoiceProvider` abstraction in `Nova.Core`; verified Windows hardware tests across normal mic, missing key, mic/speaker unavailable, mid-session unplug, rapid toggle, shutdown, API failure, and reconnection; voice tools gated identically to text tools.

### Phase 6 — Device & Context Integration Hub (`PLANNED`)
- **Criteria:** Wire existing dormant services (`ClipboardHistoryService`, `FileShelfService`, `GlobalHotkeyService`, `TrayIconService`, `DocumentWriterService`, `WeatherService`, `PhoneLinkService`, `ContactsAndMessagingService`, `MediaMetadataLyricsService`, `MediaSessionService`, `WindowsUiAutomationService`) behind uniform capability/permission/availability/cancel/audit contracts.

### Phase 7 — Bounded Specialist Agents (`PLANNED`)
- **Criteria:** Research, Developer, Productivity, System Assistant, Writing, and Planning agents under one orchestrator with limited tools, explicit permissions, task budgets, timeouts, cancellation, bounded concurrency, and dependency graph; zero self-granted permissions.

### Phase 8 — Decision Quality & Evidence Grounding (`PLANNED`)
- **Criteria:** Source references where applicable, grounded uncertainty reporting (no invented scores), contradiction detection, context-aware model selection, and explicit reasoning/execution separation.

### Phase 9 — Practical Reversible Automation (`PLANNED`)
- **Criteria:** Preview-before-execution, risk classification, Level-3 confirmation, undo stack strictly for reversible ops, explicit warnings for irreversible ops, task checkpoints, and runtime verification through `NovaToolActionGate`.

### Phase 10 — Unified Premium NOVA Experience (`PLANNED`)
- **Criteria:** Coherent `NOVA.exe` UI with compact notch, Voice Orb, expanded assistant, Task Center, Memory review workspace, AI provider settings, Security & Permission Center, Activity/Audit view, Integrations Hub, and Developer Workspace; every button wired to working logic.

### Phase 11 — Agent Skills & Agensi Distribution (`PLANNED`)
- **Criteria:** Independent skill packages (Developer, Research, Productivity) with `SKILL.md`, compatibility metadata, permissions, tests, and sample workflows; verified Agensi adapter specs before implementation; optional authenticated API with zero embedded credentials and zero exposure of private desktop files.

### Phase 12 — Developer Extensibility SDK (`PLANNED`)
- **Criteria:** Small versioned capability API, plugin manifests, permission declarations, sandboxed lifecycle, and compatibility checks; extensions never inherit unrestricted permissions.

### Phase 13 — Testing & Release Engineering (`IN_PROGRESS`)
- **Criteria:** Layered tests (unit, integration, provider contract, voice lifecycle, security, migration, desktop UI, E2E, packaging, upgrade/rollback); safe tag/manual-only release pipeline with verified ZIP, installer `.exe`, SHA-256 sidecars, and `release-manifest.json`; never overwrite existing tags.

### Phase 14 — Performance & Reliability (`PLANNED`)
- **Criteria:** Recorded startup time, idle CPU/RAM, and task latency targeting Intel Core i5-6200U / 8 GB RAM / integrated GPU / SSD+HDD; lazy-loaded modules, bounded buffers/concurrency, and graceful offline local mode.
