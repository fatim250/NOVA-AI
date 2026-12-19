# NOVA v4.6.0 — Unified Architecture, Feature Inventory & Migration Matrix

## 1. Phase 1 — Complete Feature Inventory

### `WindowsNotch` (Legacy Source Preserved)
| Capability | Implementation | Dependencies | Status | Decision |
|---|---|---|---|---|
| Android LAN Companion | `PhoneLinkService.cs` | `Nova.Core.Companion` | Working | **Migrated** to unified host |
| Weather & Astronomy | `WeatherService.cs` | GeoJS, Open-Meteo (keyless) | Working | **Migrated** to unified host |
| Inline Writing & Tone Copilot | `WritingAssistantService.cs` | Win32 `keybd_event`, Gemini REST | Working | **Migrated** to unified host |
| Safe `.docx` Document Writer | `DocumentWriterService.cs` | `System.IO.Compression` | Working | **Migrated** to unified host |
| Local Contacts & Drafts | `ContactsAndMessagingService.cs` | Local JSON, optional IG Graph API | Working | **Migrated** to unified host |
| User Profile & Talk Memory | `ProfileAndMemoryService.cs` | Local JSON | Working | **Migrated** as `UserProfileService.cs` |
| Ephemeral Screen Watcher | `ScreenWatcherService.cs` | Privacy gate | Working | Represented via `NovaContextIntelligenceService` & `screen_watcher` module |
| Browser/CDP Chat Copilot | `BrowserChatCopilot.cs` | Visible browser/CDP | Optional | Preserved in legacy folder pending user-driven CDP opt-in |
| Ambient Scene Renderer | `AmbientSceneRenderer.cs` | WPF Canvas | Experience | Preserved in legacy folder |
| Shared Autonomy/Core/Updates | `NovaAutonomyEngine.cs`, `NovaUpdateService.cs`, etc. | `Nova.Core` | Duplicated | **Unified** into canonical host |

### `WindowsNotchPro` (Canonical Host → `NOVA.exe`)
| Capability | Implementation | Dependencies | Status | Decision |
|---|---|---|---|---|
| System Tray & Global Hotkeys | `TrayIconService.cs`, `GlobalHotkeyService.cs` | WinForms NotifyIcon, Win32 | Working | **Canonical** |
| Clipboard History | `ClipboardHistoryService.cs` | WPF Clipboard | Working | **Canonical** (`clipboard` module) |
| File Shelf | `FileShelfService.cs` | Local JSON | Working | **Canonical** (`file_shelf` module) |
| Media Session & Lyrics | `MediaSessionService.cs`, `MediaMetadataLyricsService.cs` | WinRT SMTC | Working | **Canonical** (`media` module) |
| System Telemetry & Controls | `SystemTelemetryService.cs`, `SystemControlService.cs`, `AudioBrightnessService.cs` | Win32 / WMI | Working | **Canonical** |
| Security Vault & Safe File/App | `SecurityVault.cs`, `SafeFileManager.cs`, `SafeAppManager.cs` | DPAPI, `Nova.Core.Security` | Working | **Canonical** (`permissions_vault` core module) |
| Gemini Live Voice | `GeminiLiveVoiceService.cs`, `WinMmAudioIO.cs` | WebSocket, WinMM | Working | **Canonical** (`voice` module) |
| Multi-Provider AI Brain | `AiBrainService.cs` | `Nova.Core.Providers` | Working | **Canonical** (`ai_orchestrator` core module) |
| Local Companion Server | `CompanionServer.cs` | `127.0.0.1:17420`, Bearer auth | Working | **Canonical** |
| Context & 6-Category Memory | `NovaContextIntelligenceService.cs` | `Nova.Core.Memory` | Working | **Canonical** (`context_awareness` / `memory` modules) |
| Built-in Updater | `NovaUpdateService.cs` | `Nova.Core.Updates`, `NovaUpdater.exe` | Working | **Upgraded** to canonical `"NOVA"` |

---

## 2. Phase 2 — Migration Matrix

| Feature | Original Project | Destination | Dependencies | Migration Status | Verification |
|---|---|---|---|---|---|
| Weather & Sun/Moon | `WindowsNotch/Services/WeatherService.cs` | `WindowsNotchPro/Services/WeatherService.cs` | `HttpClient` | Migrated | Static/XML/C# balance + CI |
| Writing Assistant | `WindowsNotch/Services/WritingAssistantService.cs` | `WindowsNotchPro/Services/WritingAssistantService.cs` | Win32 `keybd_event`, Gemini | Migrated | Static/XML/C# balance + CI |
| `.docx` Document Writer | `WindowsNotch/Services/DocumentWriterService.cs` | `WindowsNotchPro/Services/DocumentWriterService.cs` | `ZipArchive` | Migrated | Static/XML/C# balance + CI |
| Contacts & Drafts | `WindowsNotch/Services/ContactsAndMessagingService.cs` | `WindowsNotchPro/Services/ContactsAndMessagingService.cs` | `PhoneLinkService` | Migrated | Static/XML/C# balance + CI |
| Android Phone Link | `WindowsNotch/Services/PhoneLinkService.cs` | `WindowsNotchPro/Services/PhoneLinkService.cs` | `Nova.Core.Companion` | Migrated | Static/XML/C# balance + CI |
| Profile & Talk Memory | `WindowsNotch/Services/ProfileAndMemoryService.cs` | `WindowsNotchPro/Services/UserProfileService.cs` | `Nova.Core.Security` | Migrated | Static/XML/C# balance + CI |
| DI Container & Modules | New (`v4.6.0`) | `Nova.Core/Modules/NovaModuleSystem.cs` | Zero NuGet | Complete | xUnit + TS mirror tests |
| Legacy Data Migrator | New (`v4.6.0`) | `Nova.Core/Migration/NovaLegacyMigrationService.cs` | Zero NuGet | Complete | xUnit backup/merge/rollback |
| Unified Updater Lineage | `NovaUpdater` + `NovaUpdateService` | `Nova.Core/Updates/NovaUpdateSecurity.cs` | Zero NuGet | Complete | xUnit + TS tests |
| Single Windows Installer | New (`v4.6.0`) | `installer/NOVA-Setup.iss` | Inno Setup 6+ | Complete | CI / manual Windows build |

---

## 3. Unified Lifecycle, Data Safety & Legacy Retirement

- **Executable & Product**: `NOVA.exe` (`Product = "NOVA"`, `AssemblyName = "NOVA"`)
- **Single-Instance Mutex**: `Local\NOVA_Unified_SingleInstance`
- **Data Directory**: `%LocalAppData%\NOVA`
- **Startup Registry Key**: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\NOVA_Desktop`
- **Legacy Sources Detected & Backed Up**: `%AppData%\WindowsNotch` and `%LocalAppData%\WindowsNotchPro`
- **Secret Protection**: Encrypted DPAPI fields (`EncryptedApiKeyBase64`, `EncryptedProviderKeys`) are preserved without decryption or logging; plaintext secret keys are skipped during migration merges.
- **Rollback**: On any migration error, `NovaLegacyMigrationService.RollbackMigration` restores the `unified_before` backup snapshot cleanly.
- **Updater Safety**: `ValidateProductLineage("NOVA", pkg, exe)` blocks legacy `WindowsNotch` / `WindowsNotchPro` packages from overwriting unified `NOVA.exe`.
- **Legacy Folder Policy**: `WindowsNotch` remains in the repository with `WindowsNotch/README_LEGACY.md` marking it superseded until Windows CI runtime parity tests pass.
