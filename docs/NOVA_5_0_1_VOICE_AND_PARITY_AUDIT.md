# NOVA v5.0.1 — Voice Integration, Feature Preservation & Release Audit

**Date:** 2026-12-20  
**Scope:** Hotfix `v5.0.1` targeting unified `NOVA.exe` (`WindowsNotchPro` + `Nova.Core` + `NovaUpdater`) without replacing `v5.0.0`.

## 1. Root-Cause Analysis (P0 Voice Bug)

1. **Microphone button launched Windows Voice Typing (`Win + H`) instead of NOVA's voice engine:**
   - `WindowsNotchPro/MainWindow.xaml` bound both `CollapsedMicBtn` and `VoiceListenButton` to `VoiceListen_Click`.
   - `VoiceListen_Click` invoked `ToggleWindowsVoiceTyping()`, which synthesized `VK_LWIN + VK_H` via `keybd_event`.
   - `WindowsNotchPro/Services/GeminiLiveVoiceService.cs` existed in the repository but was **never instantiated or subscribed** anywhere in `MainWindow.xaml.cs`.
2. **Audio capture failures reported fake "connected" status:**
   - `GeminiLiveVoiceService.ConnectWithModelAsync` called `_recorder.Start(16000)` and ignored the `false` return value — firing `ErrorOccurred` while still invoking `StatusChanged("live")` and returning `true`.
   - `PcmAudioRecorder` did not call `waveInGetNumDevs()`, did not translate `MMRESULT` codes with `waveInGetErrorTextW`, leaked buffers on partial `waveInPrepareHeader`/`waveInAddBuffer` failures, and ignored `WIM_CLOSE` mid-session microphone disconnects.
3. **API key lookup mismatch for non-active providers:**
   - `GeminiLiveVoiceService` called `_settings.GetApiKey()`, which read only `Current.EncryptedApiKeyBase64` (empty or holding a non-Gemini key if another provider was selected) instead of `_settings.GetApiKeyForProvider("Gemini")`.
4. **WebSocket key placement & tool-call audit defect:**
   - `GeminiLiveVoiceService.ConnectWithModelAsync` appended `?key=...` to the WebSocket URI instead of sending `x-goog-api-key` in `ClientWebSocket.Options.SetRequestHeader`.
   - `ExecuteLiveToolCallsAsync` unconditionally logged `"allowed"` even when `ToolExecutor` returned `"Permission denied..."` or `"Tool error:..."`.
5. **Unbounded fire-and-forget mic upload tasks & unguarded lifecycle races:**
   - Every 100 ms mic chunk spawned `_ = Task.Run(...)` without ordering, backpressure, or cancellation tracking.
   - No epoch/generation guard protected against clicking `Mic` twice, stopping during `Connecting`, or stale `PlaybackDrained` / `ReceiveLoop` callbacks after `Stop()` or `Window_Closing`.
6. **Release workflow asset mismatch & accidental overwrite risk:**
   - `.github/workflows/build-windows-release.yml` published on ordinary pushes to `main`/`master` and silently skipped Inno Setup if `iscc` was absent, causing `v5.0.0` to ship without the advertised `.exe` installer or its `.sha256` sidecar.

## 2. New Voice Architecture (v5.0.1)

- **`Nova.Core/Voice/NovaVoiceContracts.cs`** *(new pure zero-NuGet core module)*:
  - Canonical `NovaVoiceState` (`Idle`, `Connecting`, `Listening`, `Thinking`, `Speaking`, `Error`, `Disconnected`), `NovaMicFailureKind`, `NovaMicOpenDiagnostic`, `INovaAudioRecorder`, `INovaAudioPlayer`.
  - `NovaVoiceDiagnostics.DiagnoseWaveInError(...)`, `CheckLaunchEligibility(...)`, and `ClassifyToolAuditStatus(...)`.
  - `NovaVoiceStateTracker` (thread-safe epoch counter rejecting stale callbacks and duplicate sessions) and `NovaVoiceSessionCoordinator` (unit-testable lifecycle coordinator).
- **`WindowsNotchPro/Services/WinMmAudioIO.cs`**:
  - Implements `INovaAudioRecorder` / `INovaAudioPlayer` with `waveInGetNumDevs()`, `waveInGetErrorTextW()`, partial-failure header/buffer cleanup, `WIM_CLOSE` mid-session disconnect detection (offloaded off WinMM callback thread via `Task.Run`), and disposed-state guards in `PcmAudioPlayer`.
- **`WindowsNotchPro/Services/GeminiLiveVoiceService.cs`**:
  - Uses `_settings.GetApiKeyForProvider("Gemini")` (reuses existing DPAPI-encrypted key across provider switches).
  - Authenticates via `x-goog-api-key` WebSocket request header (zero key in URL).
  - Opens & verifies `PcmAudioPlayer` (24 kHz) and `PcmAudioRecorder` (16 kHz) **before** emitting `Listening` or returning `true`; cleans up completely on any failure.
  - Streams mic audio through a bounded `Channel<byte[]>` drained by one ordered loop.
  - Routes tool calls to `ToolExecutor` (`MainWindow.ExecuteAiToolAsync`) and logs honest audit statuses (`denied`, `failed`, `executed`) via `NovaVoiceDiagnostics.ClassifyToolAuditStatus`.
- **`WindowsNotchPro/MainWindow.xaml.cs` & `MainWindow.xaml`**:
  - Removes `ToggleWindowsVoiceTyping()` and `keybd_event` completely.
  - Instantiates and disposes `_liveVoice` in `MainWindow` lifecycle; marshals all events via `Dispatcher.BeginInvoke` guarded by `_isClosing`.
  - Disables SAPI TTS whenever `_liveVoice.IsActive` so there are zero duplicate replies; routes typed prompts into active live voice sessions; keeps SAPI available outside live voice.
  - Handles non-Gemini providers transparently (prompts to use saved Gemini key if present, otherwise explains supported modes without ever launching `Win + H`).
  - Drives `ProWaveScale1..5` from real PCM amplitude, shows live `You:` / `NOVA:` transcripts in `AssistantReplyText`, and displays accurate `Mic` / `Cancel` / `Stop` / `Retry` states.

## 3. Feature-Parity Audit Matrix (v4.5/v4.6 → Unified v5.0.1 `NOVA.exe`)

| Feature | Previous Location (v4.5/v4.6) | Current Location (v5.0.1) | UI Entry Point | Service Implementation | Wiring Status | Test Coverage | Result |
|---|---|---|---|---|---|---|---|
| Gemini & Multi-Provider AI | `WindowsNotchPro/Services/AiBrainService.cs` | `WindowsNotchPro/Services/AiBrainService.cs`, `Nova.Core/Providers/NovaProviderRegistry.cs` | Notch `AI` drawer, `UnifiedWorkspaceWindow` `Providers` tab | `AiBrainService` | Fully wired (`ProAiProviderCombo`, `ProTestConnection_Click`, `ExecuteUserPromptAsync`) | `NovaCoreTests`, `notchServices.test.ts`, `backendApi.test.ts` | **Working** *(native HTTP unverified on Linux)* |
| API-Key Persistence & Migration | `SettingsService.cs`, `SettingsStore.cs`, `NovaLegacyMigrationService.cs` | Same + `SettingsService.GetApiKey()` fallback fix | Notch `AI` drawer, Workspace `Providers` tab | `SettingsService` + `SettingsStore` (DPAPI) | Fully wired; unified `%LocalAppData%\NOVA` | `NovaCoreTests` (v4.5/v4.6/v4.7 fixtures) | **Working** *(DPAPI runtime on Windows CI)* |
| Voice Input & Output (Live + SAPI) | `ToggleWindowsVoiceTyping()` (Win+H) + unused `GeminiLiveVoiceService.cs` | `GeminiLiveVoiceService.cs`, `WinMmAudioIO.cs`, `Nova.Core/Voice/NovaVoiceContracts.cs` | `CollapsedMicBtn`, `VoiceListenButton` | `GeminiLiveVoiceService` + `PcmAudioRecorder` + `PcmAudioPlayer` + SAPI fallback | **Newly wired in v5.0.1** (zero Win+H) | `NovaVoiceTests` *(xUnit)*, `notchServices.test.ts` | **Partially Verified** *(Windows mic/WS runtime check required)* |
| Autonomous Task Center & Workflows | `NovaAutonomyEngine.cs` | `NovaAutonomyEngine.cs`, `UnifiedWorkspaceWindow` | `AutonomyTaskBanner`, Workspace `Tasks` tab | `NovaAutonomyEngine` | Fully wired (`RunWorkflowAsync`, pause/resume/approve/discard) | `NovaCoreTests`, `notchServices.test.ts` | **Working** *(WPF runtime on Windows)* |
| Memory & User Profile | `NovaContextIntelligenceService.cs`, `UserProfileService.cs` | Same | Workspace `Memory` tab | `NovaContextIntelligenceService` + `UserProfileService` | Wired for search/display; no edit/delete UI in Workspace yet | `NovaCoreTests` | **Partially Working** |
| Audit & Security (L1/L2/L3 + Gate) | `AuditLogger.cs`, `NovaToolActionGate.cs`, `SecurityVault.cs` | Same + honest voice tool audit status | Workspace `Audit` tab, Level-3 `MessageBox` confirmation | `NovaToolActionGate`, `NovaModuleRegistry`, `AuditLogger` | Fully wired for AI text & voice tool calls | `NovaCoreTests`, `NovaVoiceTests` | **Working** *(L3 modal runtime on Windows)* |
| App Launching & File Operations | `SafeAppManager.cs`, `SafeFileManager.cs`, `SystemControlService.cs` | Same | Command bar, voice tools | `SafeAppManager`, `SafeFileManager`, `SystemControlService` | Fully wired through `CommandParser` & `ExecuteAiToolAsync` | `NovaCoreTests`, `notchServices.test.ts` | **Working** *(Chrome Local State Step 3 upgrade pending)* |
| Clipboard History | `WindowsNotchPro/Services/ClipboardHistoryService.cs` | Same file exists | **None** in `MainWindow` / `UnifiedWorkspaceWindow` | `ClipboardHistoryService` | Service exists; **not instantiated/wired** (only direct `clipboard_action` tool works) | Static/parity checks only | **Missing UI Wiring** |
| File Shelf / Drop Zone | `WindowsNotch/MainWindow.xaml.cs`, `WindowsNotchPro/Services/FileShelfService.cs` | `WindowsNotchPro/Services/FileShelfService.cs` | **None** in `MainWindow` / `UnifiedWorkspaceWindow` | `FileShelfService` | Service exists; **not instantiated/wired** | Static/parity checks only | **Missing UI Wiring** |
| Todos & Productivity Tools | `WindowsNotch` tabs + `CommandParser` | Focus timer & Keep-Awake in `MainWindow`; no Todo UI | Footer (`Focus`, `Coffee`) | `_focusTimer`, `SetKeepAwake` | Focus/Keep-Awake wired; **Todo list UI missing in unified host** | Partial | **Partially Working** |
| Weather | `WindowsNotch/Services/WeatherService.cs` | `WindowsNotchPro/Services/WeatherService.cs` | **None** (module toggle only) | `_weatherService` | Instantiated & refreshed when module enabled; **no weather UI readout** | Static | **Partially Working** |
| Writing Assistant | `WindowsNotch/Services/WritingAssistantService.cs` | `WindowsNotchPro/Services/WritingAssistantService.cs` | `LiveTypoFixChip` in `MainWindow` | `_writingAssistant.DetectInlineTypos` | Inline typo fix wired; **global hotkey/rewrite modal not wired** | Static | **Partially Working** |
| Phone Link & Messaging | `PhoneLinkService.cs`, `ContactsAndMessagingService.cs`, `NovaMessagingIntelligenceService.cs` | Same files in `WindowsNotchPro/Services/` | Module toggle (`phone_link`) only; `Reply` prefills command box | `_phoneLinkService`, `_contactsService` | PhoneLink starts/stops on toggle; **no pairing code/inbox/contacts UI** | `NovaCoreTests` (`NovaCompanionRegistry`) | **Partially Working** |
| Browser & Screen Context | `NovaContextIntelligenceService.cs`, `WindowsUiAutomationService.cs` | Same files in `WindowsNotchPro/Services/` | Privacy badge & Workspace `Settings` combo | `_contextIntelligence` | Privacy mode wired; **no explicit window-capture picker / OCR UI in Workspace** | `NovaCoreTests` | **Partially Working** |
| Media Controls | `MediaController.cs`, `MediaSessionService.cs`, `MediaMetadataLyricsService.cs` | Same | Footer media transport (`Prev`, `Play/Pause`, `Next`) | `_mediaController` | Transport controls wired; **`MediaMetadataLyricsService` not wired** | Static | **Partially Working** |
| Global Hotkeys & Tray Icon | `GlobalHotkeyService.cs`, `TrayIconService.cs` | Same files in `WindowsNotchPro/Services/` | **None** in `MainWindow` / `App.xaml.cs` | `GlobalHotkeyService`, `TrayIconService` | Files exist; **not instantiated/wired** | Static | **Missing UI Wiring** |
| Notifications | `NotificationService.cs` | `NotificationService.cs` | `NotificationBanner` (`Reply`, `Dismiss`) | `_notificationService` | Fully wired | Static | **Working** |
| Companion Server | `CompanionServer.cs` | `CompanionServer.cs` | Started automatically in `Window_Loaded` | `_companionServer` | Wired (localhost/command sync); no dedicated Companion UI card | `NovaCoreTests` | **Partially Working** |
| Updater & Recovery | `NovaUpdateService.cs`, `NovaUpdater` | Same + `build-windows-release.yml` v5.0.1 fix | `Updates` drawer in `MainWindow` | `NovaUpdateService`, `NovaUpdater.exe` | Fully wired; installer packaging fixed in v5.0.1 | `NovaCoreTests`, `notchServices.test.ts` | **Working** *(installer verified on Windows CI)* |
| Unified Workspace Tabs | New in v5.0.0 | `UnifiedWorkspaceWindow.xaml` / `.xaml.cs` | Header workspace icon button | Tasks, Memory, Providers, Audit, Settings | Fully wired | XML/handler check | **Working** *(WPF runtime on Windows)* |
| Document Writer | `DocumentWriterService.cs` | `WindowsNotchPro/Services/DocumentWriterService.cs` | **None** (not exposed in tool switch) | `DocumentWriterService` | File exists; **not wired to UI or tool switch** | Static | **Missing UI Wiring** |

*Note: Per v5.0.1 scope rules, no existing services or features were deleted. Items marked `Missing UI Wiring` or `Partially Working` are preserved intact and documented honestly for subsequent feature recovery releases.*
