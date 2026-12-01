# Windows Notch Release 1.20.1 / NOVA v3.3.0 (Windows x64)

This release introduces the new **Windows Notch** Dynamic Island desktop assistant (**Release 1.20.1 — GPU-Accelerated Jango Edition**) alongside the updated portable **NOVA v3.3.0** package.

## Highlights

- **Liquid Droplet & Smoked-Glass Dynamic Island**: Fluid droplet intro morphing into a compact always-on-top frosted glass pill (`collapsed`, `peek`, `expanded`, and automatic `hidden` in fullscreen apps).
- **GPU-Accelerated 3D Companion (Jango)**: Hardware-accelerated `BitmapCache` + `CompositionTarget.Rendering` eye tracking, natural blinking, 7 expressive moods (`neutral`, `happy`, `sad`, `sleepy`, `surprised`, `love`, `angry`), music dance, hover/poke/double-click reactions, and speech bubbles.
- **9 Integrated Control Tabs**: `Media` (synchronized karaoke lyrics & live captions), `Apps`, `Shelf` (persistent drag-and-drop), `Control` (power countdowns, local Camera Hand Gestures, local Microphone Clap detection, Healthy Breaks, Privacy Standby `Ctrl+Alt+P`, SHA-256 updater), `Chats`, `Search` (YouTube search + Up-Next queue), `Activity` (Claude Code, Terminal, ChatGPT, Claude, VS Code), `Alerts` (liquid droplet banners), and `To-do` (natural-language reminder parser).
- **Voice AI & Privacy Guarantees**: Echo-safe Gemini Live conversation, media volume ducking during speech, confirm-before-send messaging safety, local `%APPDATA%\WindowsNotch` storage, and automatic lock-screen isolation (`SessionSwitch`).
- **Automated Verification Hooks**: Built-in `--design-qa` screenshot capture and `--smoke-test` startup checks.

## Release Assets

1. **`WindowsNotch-v1.20.1-win-x64.zip`** (+ `.sha256`): Standalone `WindowsNotch.exe`, built `web/` interface, `WINDOWS_NOTCH_GUIDE.md`, and MIT `LICENSE`.
2. **`NOVA-v3.3.0-win-x64.zip`** (+ `.sha256`): Portable `NOVA.exe`, `NotchNative.dll`, `icon.ico`, `python/`, and updated `web/`.

## Quick Start

1. Download **`WindowsNotch-v1.20.1-win-x64.zip`** (or **`NOVA-v3.3.0-win-x64.zip`**) and verify its SHA-256 hash using the accompanying `.sha256` file.
2. Extract the archive and double-click **`WindowsNotch.exe`** (or **`NOVA.exe`**).
