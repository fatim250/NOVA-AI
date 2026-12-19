# NOVA v4.6.0 — The Unified Edition

**Release Tag:** `v4.6.0`  
**Canonical Windows Deliverable:** `NOVA-v4.6.0-win-x64.zip` (`NOVA.exe` + `NovaUpdater.exe`) and `NOVA-Setup-v4.6.0-win-x64.exe` (via `installer/NOVA-Setup.iss`)  
**Previous Release:** `v4.5.0`

## Highlights

1. **One Unified Windows Application (`NOVA.exe`)**
   - `WindowsNotch` and `WindowsNotchPro` are consolidated into one canonical Windows host (`WindowsNotchPro/WindowsNotchPro.csproj`, `AssemblyName=NOVA`, `Product=NOVA`) backed by shared zero-NuGet `Nova.Core` (`net8.0`).
   - One single-instance mutex (`Local\NOVA_Unified_SingleInstance`), one startup registry key (`NOVA_Desktop`), one data directory (`%LocalAppData%\NOVA`), one tray icon, and one update channel.
   - Legacy `WindowsNotch` source files remain preserved (marked in `WindowsNotch/README_LEGACY.md`) until Windows CI runtime parity checks complete.

2. **Modular `Nova.Core` DI & Capability Registry**
   - Added `NovaServiceContainer` (thread-safe singleton/factory dependency injection with deterministic disposal).
   - Added `NovaModuleRegistry` & `INovaModule` (`Nova.Core/Modules/NovaModuleSystem.cs`) managing 14 core & optional modules (`ai_orchestrator`, `permissions_vault`, `voice`, `context_awareness`, `memory`, `messaging`, `clipboard`, `file_shelf`, `media`, `developer_intelligence`, `weather`, `writing_assistant`, `phone_link`, `screen_watcher`) with declared permissions and dependency enforcement.
   - Disabled modules stop background execution cleanly and can never bypass central L1/L2/L3 payload-hash permissions.

3. **Migrated `WindowsNotch` Capabilities into Unified `NOVA`**
   - `WeatherService.cs` — keyless GeoJS/Open-Meteo weather, sun/moon math, 20-min cache, offline fallback.
   - `WritingAssistantService.cs` — inline typo detector, tone parser, prompt-injection-wrapped Gemini rewrite.
   - `DocumentWriterService.cs` — native OOXML `.docx` & safe non-overwriting local writer blocking system/executable paths.
   - `ContactsAndMessagingService.cs` — local contacts/nicknames store (`%LocalAppData%\NOVA\contacts.json`), confirmation drafts, optional Instagram Graph API.
   - `PhoneLinkService.cs` — LAN-only Android companion (`nova-companion-v2`, 5-attempt lockout, 25 MB cap, device revocation).
   - `UserProfileService.cs` — user profile, long-term notes, and 300-turn talk memory complementing `NovaContextIntelligenceService`.

4. **Safe Legacy Data Migration with Backup & Rollback**
   - `NovaLegacyMigrationService` (`Nova.Core/Migration/NovaLegacyMigrationService.cs`) automatically detects `%AppData%\WindowsNotch` and `%LocalAppData%\WindowsNotchPro` on first launch.
   - Creates a timestamped backup under `%LocalAppData%\NOVA\backups\` before writing anything, merges settings (preserving DPAPI-encrypted provider keys without logging secrets), deduplicates approved memories, validates written JSON, writes `migration-v460.json`, and supports `RollbackMigration`.

5. **Unified Updater & Lineage Protection**
   - `NovaUpdater` and `NovaUpdateService` now target canonical product `"NOVA"` → `"NOVA.exe"`.
   - `NovaUpdateSecurity.ValidateProductLineage` explicitly blocks legacy `WindowsNotch` / `WindowsNotchPro` packages from overwriting unified `NOVA.exe`.

6. **Web Simulator & Backend API**
   - Added `/api/unified/modules` (`GET`/`POST` with core & dependency validation) and `/api/unified/migration-status` (`GET` honest web-mode metadata).
   - Updated version badges, source bundle allowlist, and update metadata to `4.6.0`.

## Build & Verification Scope

- Native `.NET 8` / WPF compilation, `dotnet test tests\Nova.Core.Tests\Nova.Core.Tests.csproj`, single-file publishing (`NOVA.exe` + `NovaUpdater.exe`), and Inno Setup packaging run on Windows CI (`windows-latest`) via `.github/workflows/build-windows-release.yml`.
- Local Linux verification covers `npm test`, TypeScript (`tsc --noEmit`), Vite production build (`vite build`), XML/XAML/manifest validation, C# brace balance, duplicate type checking, and live backend HTTP checks.
