# Legacy Edition Notice — `WindowsNotch`

As of **NOVA v4.6.0 (The Unified Edition)**, `WindowsNotch` and `WindowsNotchPro` have been consolidated into **one canonical Windows desktop application: `NOVA.exe`**.

- **Official Windows build**: `NOVA-v4.6.0-win-x64.zip` (and `installer/NOVA-Setup.iss`) built from `WindowsNotchPro/WindowsNotchPro.csproj` (`AssemblyName=NOVA`, `Product=NOVA`) backed by shared `Nova.Core`.
- **Why this folder still exists**: Source history is intentionally preserved until full runtime verification on Windows CI confirms feature parity across every migrated capability (`WeatherService`, `WritingAssistantService`, `DocumentWriterService`, `ContactsAndMessagingService`, `PhoneLinkService`, and `UserProfileService`).
- **Safe user migration**: Launching unified `NOVA.exe` automatically detects legacy `%AppData%\WindowsNotch` and `%LocalAppData%\WindowsNotchPro`, creates a timestamped backup under `%LocalAppData%\NOVA\backups\`, merges settings & approved memories, preserves DPAPI-encrypted provider keys, validates the written JSON, and supports rollback on failure.
- **Documentation**: See `../docs/NOVA_4_6_UNIFIED_ARCHITECTURE.md` and `../RELEASE_NOTES_v4.6.0.md`.
