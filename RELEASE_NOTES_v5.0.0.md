# NOVA v5.0.0 — Premium Edition

**Release Tag:** `v5.0.0`  
**Canonical Windows Deliverable:** `NOVA-v5.0.0-win-x64.zip` (`NOVA.exe` + `NovaUpdater.exe`) and `NOVA-Setup-v5.0.0-win-x64.exe` (via `installer/NOVA-Setup.iss`)  
**Previous Release:** `v4.6.0`

## Highlights

1. **v4.6.0 Clipping Bug & Dark Outer Frame Fixed (Per-Monitor V2 DPI)**
   - Updated `MainWindow.xaml`, `MainWindow.xaml.cs`, `NativeInterop.cs`, and `BlurHelper.cs` to fix vertical header clipping at 100%, 125%, and 150% DPI scaling (`RowDefinition Height="Auto"`, `UseLayoutRounding="True"`, `TextFormattingMode="Display"`, and `MinHeight="24"` icon button alignment).
   - Replaced mixed WPF-DIP / Win32 pixel resizing with atomic `SetWindowPosPixels(...)` driven by `VisualTreeHelper.GetDpi(this)` and `GetWorkAreaForHwndPixels(hwnd)`.
   - Eliminated the dark square outer frame behind rounded smoked-glass corners by removing rectangular `SetWindowCompositionAttribute` / `DWMWA_SYSTEMBACKDROP_TYPE` blurs on `AllowsTransparency="True"` layered windows and calling `DisableRoundedFrameAndBackdrop(hwnd)` with multi-stop frozen vertical glass & rim `LinearGradientBrush` rendering.

2. **Compact Smoked-Glass Pill & Maximized-Window Aurora Voice Orb Tuck**
   - Redesigned the collapsed notch into a narrow top-center smoked-glass pill (`276` DIP outer width) with a compact **Liquid-Aurora Voice Orb**, eyes indicator, privacy-mode dot (`Private` / `Context` / `Assistant`), and minimal Mic / Expand icons.
   - Added event-driven foreground detection (`SetWinEventHook` + 180 ms debounced evaluation) that smoothly tucks the pill into the compact floating **Aurora Voice Orb** (`82` DIP) whenever a browser or fullscreen app maximizes (`OrbTuckOnMaximize`, default enabled).

3. **Sleek Expanded Droplet Cards & Collapsible Glass Switcher**
   - Narrowed expanded layout to a clean vertical droplet (`452` DIP outer width) with a cleaner header bar.
   - Moved glass finishes (`Frosted`, `Crystal`, `Obsidian`, `Aurora`) into a collapsible `GlassFinishDrawer` so they no longer crowd the main header bar.
   - Added an inline **Live Typo-Fix Chip** in the command input area and compact `Reply` / `Dismiss` actions on notification droplets.

4. **New Fluent Unified Workspace Window**
   - Added `UnifiedWorkspaceWindow.xaml` / `.xaml.cs` with a clean dark/light Windows 11 Fluent sidebar covering **`Tasks`**, **`Memory`**, **`Providers`**, **`Audit`**, and **`Settings`**, wired directly to existing `SettingsService`, `AiBrainService`, `NovaAutonomyEngine`, `NovaContextIntelligenceService`, `UserProfileService`, and redacted `audit.jsonl`.

5. **Version Metadata & Release Alignment (`5.0.0`)**
   - Bumped `Nova.Core`, `WindowsNotchPro` (`NOVA.exe`), `NovaUpdater`, app manifests, `package.json`, `server.ts`, `NOVA_APP_VERSION`, `build_windows_exe.bat`, `installer/NOVA-Setup.iss`, and `.github/workflows/build-windows-release.yml` to **`5.0.0`** (`5.0.0-premium`).
   - Preserves all Priority 0 security, unified storage (`%LocalAppData%\NOVA`), legacy v4.5/v4.6 migration with backup & rollback, and AI provider reliability fixes.

## Build & Verification Scope

- **Windows CI (`windows-latest` via `.github/workflows/build-windows-release.yml`)**: Compiles `Nova.Core`, runs `tests\Nova.Core.Tests`, publishes self-contained single-file `NOVA.exe` and `NovaUpdater.exe`, packages `NOVA-v5.0.0-win-x64.zip` + SHA-256 sidecar + `release-manifest.json`, and publishes GitHub Release `v5.0.0`.
- **Local Verification (Linux workspace)**: Runs `npm test`, `npm run lint` (`tsc --noEmit`), `npm run build` (`vite build`), XML/XAML well-formedness & resource/handler parity checks. Note: native `.NET 8` compilation and Windows runtime verification require Windows CI (not available in the Linux workspace).
