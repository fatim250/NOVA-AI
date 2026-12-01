# NOVA / WindowsNotch Pro v3.2.0 — Native Windows 10 & 11 (x64)

Ultra-low-RAM native Windows Dynamic Island AI assistant built with **.NET 8 WPF (C# + XAML)**, a **C11 Win32 native engine (`NotchNative.dll`)**, and a **Kotlin companion client**.

## What's New in v3.2.0

1. **Smooth 60fps GPU-Accelerated Rendering & Animations** — `RenderOptions.ProcessRenderMode = RenderMode.Default`, `BitmapCache`, and 60fps `ScaleTransform` / `CubicEase` transitions with low-overhead idle pause.
2. **Live Background Blur** — Win32 `SetWindowCompositionAttribute` (`ACCENT_ENABLE_ACRYLICBLURBEHIND` / `BLURBEHIND`) and Windows 11 `DwmSetWindowAttribute` (`DWMWA_SYSTEMBACKDROP_TYPE`), with translucent brush fallback on unsupported builds or Remote Desktop sessions.
3. **System Media Controls** — Real-time Windows media session lookup (`GlobalSystemMediaTransportControlsSessionManager` + `VK_MEDIA_*` / `SendInput` transport keys) handling absent sessions gracefully.
4. **Multiple Glass Finishes + Automatic Appearance Matching (Persisted)** — `FrostedDark`, `CrystalAcrylic`, `ObsidianMatte`, and `AuroraGlass` plus live Windows Light/Dark/Transparency/High-Contrast auto-matching persisted in `%LOCALAPPDATA%\WindowsNotchPro\settings.json`.
5. **Non-Disruptive Queued Desktop Notifications** — `NotificationService` FIFO queue with deduplication window, pulse entrance, `Dismiss` button, and auto-collapse timer.

## Folder Structure

- `WindowsNotchPro.csproj`, `app.manifest`, `icon.ico`, `App.xaml`, `App.xaml.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs` — Frameless, transparent, always-on-top Per-Monitor V2 DPI WPF overlay with `248x48` idle pill, frosted-glass Bento card, live glass finishes, media bar, notification banner, and two-way voice talk-back.
- `native/notch_native.h`, `native/notch_native.c` — Compiled into `NotchNative.dll` for cubic ease-in-out Win32 `SendInput` mouse control, atomic emergency stop, `LockWorkStation()`, Windows 11 `DwmSetWindowAttribute` rounded corners & backdrop, `SetWindowCompositionAttribute` acrylic blur, `VK_MEDIA_*` transport keys, DPAPI sealing, and SDDL-protected Named Pipes (`\\.\pipe\WindowsNotchUnlock`).
- `native/credential_provider_skeleton.cpp` — Session-0 Winlogon `ICredentialProvider` COM skeleton.
- `Services/` — `NativeInterop.cs`, `BlurHelper.cs`, `MediaController.cs`, `MediaSessionService.cs`, `NotificationService.cs`, `SettingsStore.cs`, `SettingsService.cs`, `SafeFileManager.cs`, `SafeAppManager.cs`, `SecurityVault.cs`, `AuditLogger.cs`, `CommandParser.cs`, `CompanionServer.cs`, plus v3.1.0 AI & desktop services (`AiBrainService.cs`, `GeminiLiveVoiceService.cs`, `TrayIconService.cs`, `GlobalHotkeyService.cs`, `SystemTelemetryService.cs`, `ClipboardHistoryService.cs`, `FileShelfService.cs`).
- `companion/NotchCompanion.kt` — Kotlin companion client for remote commands and 2FA unlock challenges.
- `build.bat` — One-click x64 build producing `NOVA-v3.2.0-win-x64\` and `NOVA-v3.2.0-win-x64.zip`.

## One-Click Build (Windows 10 & 11 x64)

1. Install .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0) and either Visual Studio C++ Build Tools (`cl.exe`) or MinGW-w64 (`gcc.exe`).
2. Run `build.bat` (or `build_windows_exe.bat` from repository root).
3. Launch `NOVA-v3.2.0-win-x64\NOVA.exe`.

## Kotlin Companion Usage

Set `NOTCH_COMPANION_TOKEN` on both the Windows host (before launching `NOVA.exe`) and the Kotlin client device, then compile and run:

```bat
kotlinc companion\NotchCompanion.kt -include-runtime -d NotchCompanion.jar
java -jar NotchCompanion.jar "Open Chrome"
```
