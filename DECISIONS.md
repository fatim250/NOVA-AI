# DECISIONS — Architecture Decision Records (ADRs)

Decisions are recorded chronologically with honest dates where known. Historical decisions reconstructed from repository artifacts note their source release instead of fabricating dates.

---

## ADR-001 — Extract Zero-NuGet Shared `Nova.Core` Library
- **Date:** Historical (`v4.5.0`, see [`RELEASE_NOTES_v4.5.0.md`](RELEASE_NOTES_v4.5.0.md))
- **Context:** Logic for security, memory, permissions, provider rules, updates, and companion pairing was duplicated across desktop apps.
- **Decision:** Create `Nova.Core` (`net8.0`) with zero external NuGet dependencies so core logic is testable cross-platform via xUnit.
- **Alternatives Considered:** Keeping separate copies per app; adding heavyweight DI/ORM packages.
- **Consequences:** Enables Linux/Windows xUnit coverage and consistent security enforcement; requires keeping Windows-only APIs behind abstractions.

---

## ADR-002 — Consolidate into One Canonical Desktop App (`NOVA.exe`)
- **Date:** Historical (`v4.6.0`, see [`RELEASE_NOTES_v4.6.0.md`](RELEASE_NOTES_v4.6.0.md))
- **Context:** Users faced confusion and fragmented data between `WindowsNotch` (`%AppData%\WindowsNotch`) and `WindowsNotchPro` (`%LocalAppData%\WindowsNotchPro`).
- **Decision:** Consolidate on `WindowsNotchPro/WindowsNotchPro.csproj` building `NOVA.exe` with unified `%LocalAppData%\NOVA`, mutex `Local\NOVA_Unified_SingleInstance`, startup key `NOVA_Desktop`, and lineage-guarded updates. Freeze `WindowsNotch/` as legacy reference rather than deleting it prematurely.
- **Alternatives Considered:** Maintaining two separate desktop apps; deleting `WindowsNotch/` immediately.
- **Consequences:** Single user data directory and updater channel; legacy services require explicit UI recovery tracked in `FEATURE_MATRIX.md`.

---

## ADR-003 — Fail-Closed Permissions and Host-Side `NovaToolActionGate`
- **Date:** Historical (Priority 0 / `v4.7`–`v5.0.0` foundation; updated `2026-12-23`)
- **Context:** AI models (text or voice) must never bypass permission checks or trigger destructive Windows actions without explicit user consent.
- **Decision:** Make `NovaModuleRegistry` fail closed until permissions are explicitly granted. Route every AI tool request through `NovaToolActionGate` with default-deny allowlisting, model-bypass flag rejection (expanded on `2026-12-23` to include `bypassConfirm`/`bypass_confirm`), and Level-3 confirmation.
- **Alternatives Considered:** Trusting model-supplied approval hints; prompt-only safety rules.
- **Consequences:** Stronger host-side enforcement; unknown tools or newly added actions must be registered explicitly.

---

## ADR-004 — Native Gemini Live Voice Replacing `Win + H`
- **Date:** `2026-12-20` (unreleased `v5.0.1`, see [`docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`](docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md))
- **Context:** The microphone button triggered `Win + H` (Windows Voice Typing), while `GeminiLiveVoiceService` sat unwired and ignored mic-open failures.
- **Decision:** Remove `ToggleWindowsVoiceTyping()`, add pure contracts in `Nova.Core/Voice/NovaVoiceContracts.cs`, enforce header-only `x-goog-api-key` auth, verify audio output/input before entering `Listening`, suppress SAPI TTS during active live voice, and reuse stored encrypted Gemini keys across provider switches.
- **Alternatives Considered:** Keeping `Win + H` as a fallback; hiding mic failures behind a generic "connected" badge.
- **Consequences:** Honest failure reporting and real hands-free voice architecture; requires Windows hardware verification before release.

---

## ADR-005 — Safe Tag/Manual-Only Release Publishing & Mandatory Asset Verification
- **Date:** `2026-12-20` (unreleased `v5.0.1`)
- **Context:** Publishing on ordinary pushes to `main`/`master` and skipping missing Inno Setup caused `v5.0.0` to ship without the advertised `.exe` installer.
- **Decision:** Ordinary branch pushes only build, test, verify, and upload artifacts. Release publishing requires `refs/tags/v*` or manual `workflow_dispatch` with `publish_release: true`, fails if the tag already exists, installs Inno Setup if absent, and fails if any of the 5 manifest-listed files is missing or empty.
- **Alternatives Considered:** Auto-releasing from `main`; treating installer creation as best-effort.
- **Consequences:** Prevents accidental release overwrites and broken downloads; releases require explicit human approval.

---

## ADR-006 — Lightweight Stdlib Governance & Documentation Validation
- **Date:** `2026-12-23`
- **Context:** Developers and AI coding agents need reliable, evidence-based visibility into features, blockers, changes, and test status without adding heavyweight build dependencies.
- **Decision:** Maintain root governance docs (`README.md`, `CHANGELOG.md`, `PROJECT_STATUS.md`, `FEATURE_MATRIX.md`, `ROADMAP.md`, `ARCHITECTURE.md`, `SECURITY_MODEL.md`, `TEST_REPORT.md`, `DECISIONS.md`, `CONTRIBUTING.md`, `AGENTS.md`) plus `docs/development/` trackers, validated on PRs/pushes by a zero-dependency Python 3 stdlib script (`scripts/validate-project-docs.py`).
- **Alternatives Considered:** External wiki/SaaS docs; heavy Node/Python documentation frameworks.
- **Consequences:** Docs stay versioned beside code, drift is caught quickly in CI, and no extra runtime dependencies are introduced.

---

## ADR-007 — Phase 2 Unified Intelligence Core Contracts in `Nova.Core.Intelligence` (Milestone A)
- **Date:** `2026-12-23`
- **Context:** Desktop chat (`AiBrainService`), live voice (`GeminiLiveVoiceService`), web simulator parity, future autonomous agents, and future skill integrations (Phase 11 Agensi) need one shared contract layer without duplicating provider catalogs, memory stores, or permission gates.
- **Decision:** Define Milestone A contracts and boundary interfaces in zero-NuGet `Nova.Core/Intelligence/NovaIntelligenceContracts.cs`, reusing `NovaProviderRegistry`, `NovaProviderErrorKind`, `CorePermissionLevel`, `CoreVerificationStatus`, `PrivacyOperatingMode`, `NovaSecretRedactor`, and `NovaPromptInjectionShield`. Keep `ToolCallRequest` free of model-supplied approval flags, disable implicit silent fallback by default, and expose local Ollama limitations explicitly. Pause Milestones B–G until contracts are reviewed.
- **Alternatives Considered:** Rewriting `AiBrainService` directly inside `WindowsNotchPro`; creating a duplicate provider catalog or second memory store; allowing implicit provider fallback across privacy tiers.
- **Consequences:** Clean cross-surface foundation with zero duplication and preserved security boundaries; requires Windows `.NET 8` CI execution before Milestone B wiring begins.

---

## ADR-008 — Unified Conversation Engine, Conservative Context Limits & Single Memory Bridge (Milestone C)
- **Date:** `2026-12-23`
- **Context:** Conversation history, context budgeting, and memory retrieval need one predictable implementation shared across desktop, voice, and web parity without creating a second memory database or risking silent context overflow on modest Windows hardware.
- **Decision:** Implement `StructuredMemoryBridge` directly over `NovaStructuredMemoryStore` (blocking automatic reads/writes in `Private` mode and unapproved entries), `ControlledContextManager` using a conservative 4 chars/token estimator (`IsTokenCountEstimated = true`, explicit `BudgetError` rather than dropping system instructions, conservative cap for unknown model limits, sensitive-label exclusion), and `UnifiedConversationEngine` routing exclusively through `IUnifiedProviderRouter`. Commit turns to conversation history only on clean completion; store partial streamed output separately (`IsPartial = true`).
- **Alternatives Considered:** Auto-saving every chat turn into long-term memory; silently truncating system instructions; creating a separate conversation database in Phase 2; writing directly to providers from the conversation engine.
- **Consequences:** Predictable privacy and history integrity with bounded memory footprint; desktop/voice/web UI call-site cutover stays cleanly deferred until Milestone D–F review and Windows `.NET 8` CI verification.

---

## ADR-009 — Controlled Tool Orchestration & State-Bound Signature Eyes (Milestone D & Visual Identity)
- **Date:** `2026-12-23`
- **Context:** Connecting AI requests to desktop/system tools without weakening security requires a single orchestration gate, and the new visual identity must express real assistant states on modest Windows hardware without camera access or distracting idle loops.
- **Decision:** Implement `ControlledToolOrchestrator` strictly over `NovaToolActionGate`, `NovaModuleRegistry`, `NovaPermissionEvaluator` (payload-hash approval binding and rejection of model self-verification claims), `NovaSecretRedactor`, and `NovaEventBus`. Enforce risk-level floors so adapters cannot downgrade Level-3 actions, reject shell-shaped argument keys and path traversal, and report unavailable capabilities honestly. Ship lightweight compositor-only `NovaEyes` (web SVG) and `NovaEyesControl` (WPF `RenderTransform`) bound to real states (`idle`, `listening`, `thinking`, `responding`, `executing`, `success`, `warning`, `error`, `paused`) with reduced-motion support.
- **Alternatives Considered:** Allowing models to supply approval flags; executing arbitrary shell commands; adding camera-based gaze tracking; heavy WebGL/Lottie eye animations.
- **Consequences:** Zero permission bypass paths, honest capability reporting, low CPU/GPU overhead, and full cross-target state parity; Windows `.NET 8` CI and native host adapter wiring remain pending.
