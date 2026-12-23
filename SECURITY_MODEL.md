# SECURITY_MODEL — NOVA Security Architecture

**Baseline Version:** `5.0.1` (unreleased hotfix metadata)  
**Last Updated:** 2026-12-23  
**Related Docs:** [`ARCHITECTURE.md`](ARCHITECTURE.md) | [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md) | [`DECISIONS.md`](DECISIONS.md)

This document describes the **actual enforced security controls** in NOVA, along with known boundaries and remaining hardening work.

## 1. Core Security Principles
1. **Fail closed**: Modules and AI tools are denied by default until explicitly permitted.
2. **User remains authority**: No AI model (text or voice) may bypass permission gates, invent approval flags, or fabricate execution evidence.
3. **Zero plaintext secrets**: API keys and tokens are never stored in plaintext settings, source code, URL query strings, skill packages, or audit logs.
4. **Least privilege**: Desktop executable (`NOVA.exe`) and updater (`NovaUpdater.exe`) both declare `requestedExecutionLevel level="asInvoker"` in `app.manifest`.

## 2. Host-Side Tool Gate (`Nova.Core/Security/NovaToolActionGate.cs`)
Every AI-requested desktop action — whether from typed chat or Gemini Live Voice — passes through `NovaToolActionGate.Evaluate(toolName, args, modulePermissionGranted, explicitUserApproved)`.

- **Model bypass detection**: Rejects requests containing any bypass-shaped argument (`autoApprove`, `auto_approve`, `skipConfirmation`, `skip_confirmation`, `bypassPermission`, `bypass_permission`, `bypassConfirm`, `bypass_confirm`, `bypass`, `userApproved`, `user_approved`, `force`, `overrideGate`, `override_gate`). Note: `bypassConfirm` and `bypass_confirm` were added during Phase 0 after `NovaVoiceTests.cs` caught the gap.
- **Default-deny allowlist**: Unknown tools and unrecognized `power_action` verbs are denied.
- **Risk tiers (`CorePermissionLevel`)**:
  - **Level 1 (Read-only)**: `list_running_apps`, `get_system_stats`, `read_text_file` (still require module permission).
  - **Level 2 (Reversible)**: `open_app`, `focus_app`, `set_volume`, `toggle_mute`, `set_brightness`, `media_control`, `open_settings`, `take_screenshot`, `create_folder`, `open_url` (HTTP/HTTPS only), `web_search`, `set_focus_timer`, `set_keep_awake`, `power_action:cancel_shutdown`, `mouse_action:scroll`, `clipboard_action:get`, non-close `window_action`.
  - **Level 3 (Consequential — requires explicit user confirmation)**: `power_action` (`shutdown`, `restart`, `sleep`, `hibernate`, `empty_recycle_bin`, `lock`, `sign_out`, `logoff`), `lock_pc`, `close_app`, `window_action` (`close_active`/`close`), `delete_folder`, `write_text_file`, `type_text`, `press_hotkey`, non-scroll `mouse_action`, `clipboard_action:set`.

## 3. Module Registry (`Nova.Core/Modules/NovaModuleSystem.cs`)
- `NovaModuleRegistry.HasRequiredPermission(moduleId, permission)` fails closed (`false`) unless explicitly granted via `GrantPermission`.
- Core modules (`IsCore = true`) cannot be disabled.
- Modules with active dependents cannot be disabled until dependents stop first.
- Disabling an optional module stops its background activity.

## 4. Secret Protection & Transport Hygiene
- **Storage**: `SettingsService` seals provider API keys via Windows DPAPI (`NativeInterop.ProtectBytes` / `CryptographicOperations.ZeroMemory`). `SecurityVault` seals `vault.bin` with DPAPI.
- **Migration**: `NovaLegacyMigrationService` strips plaintext secret fields during legacy v4.5/v4.6 migration while preserving DPAPI-encrypted blobs.
- **Transport**:
  - Gemini REST & Live WebSocket authenticate via `x-goog-api-key` header (no `?key=` in URLs).
  - OpenAI / DeepSeek / OpenRouter use `Authorization: Bearer` header.
  - Anthropic uses `x-api-key` header.
  - `NovaProviderRegistry.IsAllowedEndpointUrl` enforces HTTPS (allowing HTTP only on loopback for local Ollama) and rejects query-string credentials.
  - `UnifiedProviderRouter` and the 4 `Nova.Core.Intelligence` adapters (`Gemini`, `OpenAI`, `Anthropic`, `Ollama`) resolve keys via `IProviderCredentialResolver` (`SettingsCredentialResolver` over DPAPI-backed `SettingsService`), never execute tools directly, preserve model bypass arguments verbatim for `NovaToolActionGate`, enforce loopback-only Ollama URLs, and disallow silent fallback across providers or privacy tiers.
- **Redaction**: `NovaSecretRedactor.Redact` strips API keys, bearer tokens, `?key=`, and `&access_token=` from logs, error messages, and prompt blocks.

## 5. Prompt Injection Defense & Evidence Integrity
- `NovaPromptInjectionShield.WrapUntrustedContext` detects override/bypass phrases, redacts secrets, and fences untrusted text with `treat_as_data_only="true"`.
- `NovaPermissionEvaluator.ValidateRuntimeVerification` rejects `llm_claim` / `model` as verified execution evidence; only host-side runtime checks are recorded as verified.
- `NovaVoiceDiagnostics.ClassifyToolAuditStatus` prevents denied or failed voice tool calls from ever being logged as `"executed"` or `"allowed"`.

## 6. Companion & Updater Security
- `NovaCompanionRegistry` enforces pairing-code lockout, scoped capability bitmasks, device revocation, and a 25 MB LAN upload cap.
- `NovaUpdateSecurity` enforces trusted GitHub release hosts, SemVer checks, Zip-Slip path blocking, SHA-256 verification, optional Authenticode signature checks, and product lineage guards (`NOVA` rejects `WindowsNotch`/`WindowsNotchPro` packages).

## 7. Known Security Limitations & Future Work
- `WindowsUiAutomationService` blocks password input fields, but is not yet wired into the unified host UI.
- Third-party plugin sandboxing (Phase 12) and external Agensi authenticated remote API (Phase 11) are `PLANNED` and not yet implemented; they must never expose private desktop files, conversation history, or settings.
- DPAPI protection, Level-3 modal prompts, and WinMM microphone permission handling remain `NOT_STARTED` for `v5.0.1` live Windows 10/11 runtime verification.
- `NativeInterop.cs` retains legacy Credential Provider constants (`"WindowsNotchPro_Vault"`, `"\\\\.\\pipe\\WindowsNotchUnlock"`).
