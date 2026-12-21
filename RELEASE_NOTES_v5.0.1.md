# NOVA-AI v5.0.1 — Critical Voice Integration & Release Reliability Hotfix

**Status:** Hotfix prepared (do **not** overwrite `v5.0.0`). Publish only after Windows CI verification succeeds and tag `v5.0.1` is explicitly approved.

## What Was Fixed

### 1. Native NOVA Live Voice Replaces Windows Voice Typing (`Win + H`)
- Removed `ToggleWindowsVoiceTyping()` and `Win + H` simulation from the microphone button (`VoiceListen_Click`) in `WindowsNotchPro/MainWindow.xaml.cs`.
- Integrated `GeminiLiveVoiceService` directly into the `MainWindow` lifecycle (registered in `_serviceContainer`, stopped when the `voice` module is disabled, disposed cleanly on shutdown).
- Clicking **Mic** now toggles NOVA's own hands-free Gemini Live Voice session (`StartLiveAsync()` / `Stop()`).
- All voice callbacks marshal safely onto the WPF UI thread via `Dispatcher.BeginInvoke`, guarded against window shutdown.
- Accurate live states: `Idle`, `Connecting`, `Listening`, `Thinking`, `Speaking`, `Error`, and `Disconnected`.
- Live PCM RMS amplitude drives the pill waveform bars, and live `You:` / `NOVA:` transcripts render inline without requiring Enter between spoken turns.
- Prevented duplicate spoken replies by suppressing local SAPI `SpeakReply()` whenever a Live Voice session is active, and routed typed prompts directly to the live session when connected.

### 2. Reused Encrypted API Key & Clear Non-Gemini Guidance
- `GeminiLiveVoiceService` now resolves the stored Gemini API key via `SettingsService.GetApiKeyForProvider("Gemini")`, reusing existing encrypted keys even when another provider is selected for text chat.
- Fixed `SettingsService.GetApiKey()` fallback to read `EncryptedProviderKeys` when `EncryptedApiKeyBase64` is empty.
- Gemini Live WebSocket authenticates using the `x-goog-api-key` request header (no API key in URLs).
- If a non-Gemini provider is active with a saved Gemini key, NOVA explicitly asks before starting Gemini Live Voice. If no Gemini key is configured or the Voice module is disabled, NOVA explains the issue and suggests typed commands with SAPI fallback — never launching `Win + H`.

### 3. Honest WinMM Microphone & Audio Output Diagnostics
- Added `Nova.Core/Voice/NovaVoiceContracts.cs` (`NovaVoiceState`, `NovaMicOpenDiagnostic`, `NovaVoiceDiagnostics`, `NovaVoiceStateTracker`, `NovaVoiceSessionCoordinator`).
- `PcmAudioRecorder` (`WinMmAudioIO.cs`) now checks `waveInGetNumDevs()`, decodes native errors via `waveInGetErrorTextW()`, handles `UnauthorizedAccessException`, validates `waveInPrepareHeader`/`waveInAddBuffer`/`waveInStart`, cleans up partial handles on failure, and detects mid-session disconnects (`WIM_CLOSE`) without deadlocking the WinMM callback thread.
- `GeminiLiveVoiceService` opens and verifies audio output (24 kHz) and microphone input (16 kHz) **before** transitioning to `Listening` or returning `true`, streams mic chunks over a bounded `Channel<byte[]>`, and supports instant retry without restarting NOVA.

### 4. Secure Voice Tool Execution & Honest Audit Logging
- Wired `GeminiLiveVoiceService.ToolExecutor = ExecuteAiToolAsync` so voice-initiated tool calls flow through `NovaToolActionGate`, `NovaModuleRegistry`, and Level-3 Dispatcher confirmation.
- Replaced unconditional `"allowed"` audit logs with `NovaVoiceDiagnostics.ClassifyToolAuditStatus(...)` (`denied`, `failed`, or `executed`).

### 5. Release Pipeline Safety & Verified Installer Assets
- Updated `.github/workflows/build-windows-release.yml` so ordinary pushes to `main`/`master` build, test, verify, and upload artifacts only — **never** publishing or overwriting releases.
- Release publishing now runs strictly on `refs/tags/v*` or manual `workflow_dispatch` with `publish_release: true`, and fails if the target tag already exists (protecting `v5.0.0`).
- Workflow installs Inno Setup if missing, compiles `NOVA-Setup-v5.0.1-win-x64.exe`, writes SHA-256 sidecars for both `.zip` and `.exe`, updates `release-manifest.json`, and fails if any advertised asset is missing or empty.

## Feature Recovery & Parity Audit
- Full v4.5/v4.6 → v5.0.1 parity matrix recorded in [`docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md`](docs/NOVA_5_0_1_VOICE_AND_PARITY_AUDIT.md).
- No existing services or features were removed. Unwired legacy services (`ClipboardHistoryService`, `FileShelfService`, `GlobalHotkeyService`, `TrayIconService`, `DocumentWriterService`, etc.) are explicitly documented as `Missing UI Wiring` for follow-up recovery.

## Known Limitations
- Full `.NET 8` Windows compilation, xUnit execution, WPF mic hardware verification, and Inno Setup installer packaging require the Windows CI runner or a Windows 10/11 machine (cannot be executed inside a Linux container without the `.NET 8` SDK).
