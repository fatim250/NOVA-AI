# NOVA Phase 2 — Unified Intelligence Core Architecture Design (Milestone A)

> **Status:** Milestone A (`IMPLEMENTED` locally; pending architecture review and `.NET 8` Windows CI verification).  
> **Scope Gate:** Milestones B–G are intentionally **not started** until these shared contracts and boundaries are reviewed.

---

## 1. Purpose

Phase 2 establishes **one shared intelligence foundation** inside `Nova.Core.Intelligence` (zero external NuGet dependencies, `net8.0`, `<Nullable>enable</Nullable>`).

Desktop chat, live voice, future autonomous tasks, web parity contracts, and future scoped skill integrations (Phase 11 Agensi) will all converge on these canonical contracts rather than duplicating provider selection, conversation context, error handling, or tool-permission logic.

---

## 2. Before vs. After Architecture

### Before (v5.0.1 Baseline)
- `WindowsNotchPro/Services/AiBrainService.cs` manages its own `ChatBubble` history (`MaxHistory = 16`), `HttpClient` timeout (`35s`), and inline provider switching.
- `WindowsNotchPro/Services/GeminiLiveVoiceService.cs` handles live voice independently with `Nova.Core.Voice`.
- `Nova.Core` already provides strong primitives (`NovaProviderRegistry`, `NovaStructuredMemoryStore`, `NovaToolActionGate`, `NovaPermissionEvaluator`, `NovaSecretRedactor`, `NovaPromptInjectionShield`), but lacked a single request/response/streaming/context contract layer tying them together.
- Four types are currently shadowed between `Nova.Core` and `WindowsNotchPro/Services/` (`PrivacyOperatingMode`, `AdaptiveWorkspaceMode`, `NovaCoreOrchestrator`, `NovaEventTopic`) — scheduled for consolidation in Milestones B–F.

### After (Milestone A Contracts + Planned Milestones B–G)
```text
Desktop Chat (WindowsNotchPro) ──┐
Live Voice (GeminiLiveVoice)   ──┤
Web Simulator Parity (TS/API)  ──┼──► IConversationEngine
Autonomous Tasks (Phase 7/8)   ──┤        │
Skill Capability Port (Agensi) ──┘        ├──► IControlledContextManager ──► IMemoryBridge (wraps NovaStructuredMemoryStore)
                                          │
                                          ├──► IUnifiedProviderRouter
                                          │         └──► IIntelligenceProviderAdapter
                                          │                 ├── GeminiAdapter (planned B)
                                          │                 ├── OpenAIAdapter (planned B)
                                          │                 ├── AnthropicAdapter (planned B)
                                          │                 ├── DeepSeekAdapter (planned B)
                                          │                 ├── OpenRouterAdapter (planned B)
                                          │                 └── OllamaAdapter (planned B)
                                          │
                                          └──► Host-Side Tool Gate (existing NovaToolActionGate + NovaPermissionEvaluator)
                                               *Never* delegated to model-supplied approval flags.
```

---

## 3. Milestone A Contracts (`Nova.Core/Intelligence/NovaIntelligenceContracts.cs`)

| Contract | Purpose | Reused Existing `Nova.Core` Types |
| :--- | :--- | :--- |
| `IntelligenceRequest` | Canonical input with `RequestId`, `ConversationId`, prompt, `ConversationContext`, `ProviderSelection`, `IntelligenceTimeoutPolicy`, streaming flag, and available tool names. | `NovaProviderCapabilitiesCatalog` |
| `IntelligenceResponse` | Canonical output with content, finish reason, `ToolCallRequest` list, optional `TokenUsage`, latency, fallback metadata, partial flag, and optional `IntelligenceError`. | — |
| `ConversationContext` + `ConversationMessage` + `ContextItem` + `BoundedConversationView` | Privacy-aware, expiring, permission-checked, relevance-sorted, secret-redacted, bounded context assembly with untrusted-data wrapping. | `PrivacyOperatingMode`, `NovaSecretRedactor`, `NovaPromptInjectionShield` |
| `ProviderCapabilities` + `NovaProviderCapabilitiesCatalog` | Honest capability flags derived directly from `NovaProviderRegistry.Presets` (streaming, tools, image input, audio input, live voice, API key requirement, local-only flag, recommended context budget, limitations summary). | `NovaProviderRegistry`, `NovaProviderPreset` |
| `ProviderSelection` | Explicit provider/model choice, HTTPS / loopback endpoint guard, query-string secret guard, and explicit fallback policy (`FallbackPolicyKind.None`, `AllowImplicitFallback = false` by default). | `NovaProviderRegistry.IsAllowedEndpointUrl`, `HasQueryStringApiKey` |
| `ToolCallRequest` | Model-originated tool request without any approval or bypass fields. | `IntelligenceChannel` |
| `ToolCallResult` | Host-side execution/denial result with risk level, audit status, verification status, duration, and secret-redacted output/error. | `CorePermissionLevel`, `CoreVerificationStatus`, `NovaSecretRedactor` |
| `IntelligenceError` | Structured error with retryability, code, HTTP status, provider/model metadata, request ID, and secret-redacted message. | `NovaProviderErrorKind`, `NovaProviderRegistry.ClassifyHttpError`, `NovaSecretRedactor` |
| `StreamingEvent` | Ordered streaming event envelope (`Started`, `TextDelta`, `ToolCallRequested`, `ToolCallCompleted`, `UsageUpdated`, `Completed`, `Cancelled`, `Error`). | — |
| `IntelligenceTimeoutPolicy` | Explicit request/connect/first-token timeout bounds, linked `CancellationTokenSource` helper, and `MaxToolCallRounds` loop cap. | — |
| Boundary Interfaces | `IIntelligenceProviderAdapter`, `IUnifiedProviderRouter`, `IConversationEngine`, `IControlledContextManager`, `IMemoryBridge`, `ISkillCapabilityPort`. | `MemorySearchHit`, `MemorySaveOutcome`, `StructuredMemoryCategory`, `CorePermissionLevel` |

### Zero-Duplication Rules Enforced
- No duplicate `PrivacyOperatingMode`, `NovaProviderErrorKind`, `CorePermissionLevel`, `CoreVerificationStatus`, or `NovaProviderPreset`.
- No second memory store: `IMemoryBridge` wraps the existing `NovaStructuredMemoryStore`.
- No second permission gate: `ToolCallRequest` has no `UserApproved` or `BypassConfirmation` field; host execution remains gated by `NovaToolActionGate` and `NovaPermissionEvaluator`.
- Zero plaintext secrets in URLs, error details, tool outputs, context items, or system instructions.

---

## 4. Provider Capability & Compatibility Matrix

| Provider | Streaming | Tool Calling | Image Input | Audio Input | Live Voice | API Key | Local Only | Recommended Context Cap | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `Gemini` | Yes | Yes | Yes | Yes | Yes | Required | No | 32,000 chars | Default live voice provider; deprecated model IDs normalized via `NovaProviderRegistry`. |
| `OpenAI` | Yes | Yes | Yes | No | No | Required | No | 24,000 chars | No live bidirectional voice adapter wired. |
| `Anthropic` | Yes | Yes | Yes | No | No | Required | No | 28,000 chars | No live bidirectional voice or audio input adapter wired. |
| `DeepSeek` | Yes | Yes | No | No | No | Required | No | 20,000 chars | Text-only adapter contract. |
| `OpenRouter` | Yes | Yes | No | No | No | Required | No | 20,000 chars | Conservative defaults because upstream routes vary. |
| `Ollama` | Yes | **No** | **No** | **No** | **No** | None | **Yes** | 8,000 chars | Loopback HTTP only (`127.0.0.1`); `MaxToolCallRounds = 0`; longer default timeout (90s) for modest hardware. |

---

## 5. Planned Handoff for Milestones B–G (Do NOT start until Milestone A is reviewed)

| Milestone | Scope | Key Guardrails |
| :--- | :--- | :--- |
| **Milestone B** | Provider router & adapters (`Gemini`, `OpenAI`, `Anthropic`, `DeepSeek`, `OpenRouter`, `Ollama`) implementing `IIntelligenceProviderAdapter` and `IUnifiedProviderRouter`. | Zero silent fallback; preserve DPAPI encrypted keys and existing `AiBrainService` compatibility shim. |
| **Milestone C** | Unified `ConversationEngine` implementing `IConversationEngine`. | Preserve existing conversation persistence format; support cancellation and partial streaming recovery. |
| **Milestone D** | `ControlledContextManager` & `MemoryBridge` wrapping `NovaStructuredMemoryStore`. | Enforce `Private` / `Context` / `Assistant` privacy rules and TTL expiration; no background silent capture. |
| **Milestone E** | Tool orchestration bridge binding `ToolCallRequest` → `NovaToolActionGate` / `NovaPermissionEvaluator` → `ToolCallResult`. | Never weaken L1/L2/L3 approval rules or model bypass detection. |
| **Milestone F** | Desktop (`WindowsNotchPro`), live voice (`GeminiLiveVoiceService`), and web parity contract wiring; consolidate shadowed types. | Do not alter working v5.0.1 UI clipping/voice hotfixes; keep `WindowsNotch/` untouched. |
| **Milestone G** | Full `.NET 8` + TS regression suite, security verification, and documentation closeout. | Do not publish any release automatically. |

---

## 6. Future Skill Integration Boundary (Phase 11 Agensi Readiness)

`ISkillCapabilityPort` and `SkillCapabilityDescriptor` define a deliberately narrow surface for future skill packages:
- Capabilities declare `RequiredPermissionLevel`, `RequiresExplicitApproval`, and `AllowsPrivateDataAccess` (default `false`).
- External skill requests run through the same `IntelligenceRequest`, `ConversationContext`, `ToolCallRequest`, and host-side `NovaToolActionGate` pipeline — never creating a second NOVA brain.
