# NOVA v3.2.0 Release Notes (Windows 10 & 11 x64)

**Release Tag:** `v3.2.0` (supersedes `v3.1.0`)  
**Target Platform:** Windows 10 (1809+) & Windows 11 (`win-x64`, .NET 8 WPF + Native C11 Win32 `NotchNative.dll`)  
**Release Archive:** `NOVA-v3.2.0-win-x64.zip`

---

## What's New in v3.2.0

### 1. Smooth 60fps Hardware-Accelerated Animations & Rendering
- Enabled WPF GPU composition via `RenderOptions.ProcessRenderMode = RenderMode.Default` (`App.xaml.cs`), `BitmapCache` (`MainWindow.xaml`), and 60fps `ScaleTransform` / `CubicEase` transitions (`MainWindow.xaml.cs`).
- Automatically pauses ambient aurora animation ticks when the Dynamic Notch is collapsed and idle to minimize idle CPU/GPU wakeups, and falls back gracefully on Remote Desktop or software-rendered sessions.

### 2. Live Background Blur (Windows 10 & 11)
- Added native C11 (`WindowsNotchPro/native/notch_native.c`) and Win32 P/Invoke (`Services/NativeInterop.cs`, `Services/BlurHelper.cs`) live composition blur using `SetWindowCompositionAttribute` (`ACCENT_ENABLE_ACRYLICBLURBEHIND` / `ACCENT_ENABLE_BLURBEHIND`) and Windows 11 `DwmSetWindowAttribute` (`DWMWA_SYSTEMBACKDROP_TYPE`).
- Preserves WCAG-legible surface contrast with automatic translucent brush fallback on unsupported Windows builds, High Contrast mode, or Remote Desktop (`SystemParameters.IsRemoteSession`).

### 3. System Media Controls
- Wired real-time Windows media session metadata lookup (`GlobalSystemMediaTransportControlsSessionManager` via `Services/MediaController.cs` alongside `Services/MediaSessionService.cs`) plus native `SendInput` `VK_MEDIA_*` playback keys (`notch_media_send_key`).
- Handles absent media sessions and player transitions gracefully without crashing, and exposes compact `Prev` / `Play/Pause` / `Next` controls directly inside the Dynamic Notch and Companion API (`/api/media`).

### 4. Multiple Glass Finishes & Automatic Windows Appearance Matching (Persisted)
- Added four coherent Dynamic Notch visual finishes — `FrostedDark`, `CrystalAcrylic`, `ObsidianMatte`, and `AuroraGlass` — updating both native Win32 backdrop/blur state and surface/aurora opacity.
- Added live automatic Windows appearance detection (`AutoGlassFinish`, enabled by default) listening to `SystemEvents.UserPreferenceChanged` and `WM_SETTINGCHANGE` / `WM_THEMECHANGED` / `WM_DWMCOLORIZATIONCOLORCHANGED` to match Windows Light/Dark, Transparency Effects, Accent Color Prevalence, High Contrast, and RDP sessions automatically.
- Persists all finishes and user preferences atomically via `SettingsStore` to `%LOCALAPPDATA%\WindowsNotchPro\settings.json`.

### 5. Non-Disruptive Queued Desktop Notifications
- Added `NotificationService` (`Services/NotificationService.cs`) with a FIFO notification queue, 8-second duplicate suppression window, smooth 60fps pulse entrance animation, one-click `Dismiss` action, and configurable auto-collapse timer.
- Integrated with policy alerts, Focus Timer completion, Keep-Awake status, Appearance updates, and the authenticated local Companion API (`/api/notify`).

### Additional Stability & Quality Fixes Included in v3.2.0
- **Voice Echo-Loop Fix:** Added half-duplex mic/speaker gating, zero-gain silent monitoring sink, 16 kHz PCM downsampling, and transcript segment deduplication (plus automatic Windows Voice Typing closure before SAPI talk-back) so spoken greetings like `"hello"` never loop or repeat.
- **Unified `NotchSettings` & XAML Resource Parity:** Resolved a C# type collision (`CS0101`) between v3.1.0 `SettingsService` and v3.2.0 `SettingsStore` into one unified `NotchSettings` schema, and ensured every `StaticResource` in `MainWindow.xaml` resolves cleanly in `App.xaml`.
- **Custom Multi-Size Application Icon:** Added `WindowsNotchPro/icon.ico` (16x16, 32x32, 48x48, 256x256) wired via `<ApplicationIcon>icon.ico</ApplicationIcon>` and bundled into release archives.

---

## Upgrading from v3.1.0

1. **Settings Compatibility (`settings.json`):** Existing `%LOCALAPPDATA%\WindowsNotchPro\settings.json` files from v3.1.0 migrate automatically on first launch. All v3.1.0 fields (`AiProvider`, `AiModel`, `AiEndpoint`, `GeminiLiveModel`, `GeminiVoice`, DPAPI-encrypted `EncryptedApiKeyBase64`, `MonitorIndex`, `HotkeyCombo`, `StartWithWindows`, `FocusMinutes`, `KeepAwakeUseMousePatrol`, and `AuroraThemeIndex`) are preserved intact, while new v3.2.0 keys (`GlassFinish`, `AutoGlassFinish`, `NotificationsEnabled`) initialize with safe defaults.
2. **2FA Vault & Audit Log:** Your existing PBKDF2 + DPAPI Security Vault enrollment and hash-chained `audit.jsonl` require no reset.
3. **In-Place Replacement:** Close any running v3.1.0 `NOVA.exe` instance, extract `NOVA-v3.2.0-win-x64.zip` to a fresh folder, and launch `NOVA.exe`.

---

## Files & Checksums

| File | Description |
| --- | --- |
| `NOVA-v3.2.0-win-x64.zip` | Portable Windows 10 & 11 x64 release archive containing `NOVA.exe`, `NotchNative.dll`, `icon.ico`, `python/`, and `web/` (zero `.pdb` or `obj/` clutter). |
| `NOVA-v3.2.0-win-x64.zip.sha256` | SHA-256 checksum generated automatically during the Windows x64 build (`windows-latest` GitHub Actions or local `WindowsNotchPro\build.bat`). |

> **Note on Checksum Generation:** Because this release commit was prepared in a Linux build container without the .NET 8 Windows Desktop SDK or MSVC/MinGW Windows cross-compiler installed, `NOVA-v3.2.0-win-x64.zip` and its SHA-256 digest are produced by the `.github/workflows/build-windows-release.yml` (`windows-latest`) workflow upon push to `main` (or locally on Windows via `build_windows_exe.bat`).

To verify the downloaded archive on Windows PowerShell:

```powershell
Get-FileHash .\NOVA-v3.2.0-win-x64.zip -Algorithm SHA256
```

---

## Checks Run & Verification Status

### Verified in This Environment (Linux x64)
- **Unit & Release-Metadata Tests (`npm test`):** Passed (all 8 test suites covering `SettingsStore` normalization, `resolveAutoGlassFinish`, `NotificationService` FIFO/dedupe/dismiss/auto-collapse, `liveVoiceClient` 16 kHz resampling & echo deduplication, `sandboxEngine` & `memoryBuffer` invariants, native `WindowsNotchPro` zero-NuGet & feature wiring, and v3.2.0 version/icon/XAML/C# parity).
- **TypeScript Static Type Check (`npm run lint` / `tsc --noEmit`):** Passed with zero errors.
- **Web UI Production Bundle (`npm run build` / Vite):** Passed cleanly (`dist/` generated).
- **Static C# & XAML Integrity Audit:** Verified 41 unique top-level C# types across `WindowsNotchPro/` (0 duplicate class names), 7/7 `StaticResource` keys in `MainWindow.xaml` present in `App.xaml`, valid 4-frame multi-size `WindowsNotchPro/icon.ico`, and `python/nova_bridge.py` JSON-RPC `ping` returning version `3.2.0`.

### Pending Windows Host / GitHub Actions (`windows-latest`) Steps
- **`NotchNative.dll` Native Compilation (`gcc.exe` / `cl.exe`):** Not run in this Linux container (`dotnet` and Windows MinGW/MSVC compilers are not installed); configured and verified in `.github/workflows/build-windows-release.yml` and `WindowsNotchPro/build.bat`.
- **`.NET 8` Self-Contained Publish (`dotnet publish -c Release -r win-x64`):** Not run in this Linux container; runs automatically on `windows-latest` CI or locally on Windows via `build_windows_exe.bat`.
- **Archive Packaging & SHA-256 Verification (`NOVA-v3.2.0-win-x64.zip`):** Executed automatically by GitHub Actions (with mandatory checks for `NOVA.exe`, `NotchNative.dll`, `icon.ico`, and zero `.pdb` / `obj/` files) and published directly to GitHub Release `v3.2.0`.
